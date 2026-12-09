using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Environment;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Sextant device (SEXTANT_PLAN v1.2). Z toggles a modal overlay (Shift+Z
    /// belongs to the constellation toggle): dark veil over the live view,
    /// circular ocular split in two halves. The left half is a fixed-horizon
    /// PIP camera (pitch 0), the right half is a second PIP camera pitched to
    /// the arc angle (0-130). Both cameras use the game's own periscope render
    /// pattern (AttachedCameras + SRP passes), so sky/sea/stars are drawn by
    /// the game's shaders and the mod only changes the angle.
    /// Shade filters 1/2/3, gaussian glare with pain hysteresis, star/sun
    /// identification after a 5 s hold.
    /// Layout is resolution-independent: own overlay canvas + CanvasScaler
    /// (1920x1080 reference, match height), SEXTANT_PLAN §13.
    /// </summary>
    // Game view-camera LateUpdates run at the default/low execution orders.
    // Run after them so the ocular PIPs use this frame's gaze, but before the
    // interior pose followers at order 10000.
    [DefaultExecutionOrder(5000)]
    public sealed partial class SextantController : MonoBehaviour
    {
        private const string LogPrefix = "[RadioNav][Sextant]";

        // Arc input step math + fine-drum repeat live in SextantArcInput
        // (extracted, P5.4 slice 4b); the controller keeps key polling.
        private readonly SextantArcInput arcInput = new SextantArcInput();
        private readonly HeldKeyEdge zEdge = new HeldKeyEdge();
        private readonly HeldKeyEdge pEdge = new HeldKeyEdge();
        // Vector telemetry lives in SextantVectorLog (extracted).
        private readonly SextantVectorLog vectorLog = new SextantVectorLog();
        // Ocular zoom steps live in SextantZoom (extracted, P5.4 slice 4a).
        private readonly SextantZoom zoom = new SextantZoom();
        // Key polling lives in SextantInputPoller, glare/pain in
        // SextantGlareCoordinator (extracted); the controller keeps host
        // services (arc field, filters, logs, telemetry).


        /// <summary>True while the overlay is up; ConstellationMesh gates Z on it (§7.4).</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Live device instance for the MCP probe (set in Awake).</summary>
        internal static SextantController Instance { get; private set; }

        private bool openPoseLogPending;
        // Explicit probe session, never inferred from an empty/non-empty series.
        // It keeps ordinary Z/open calibration intact while render checks cannot
        // record/reset sights, calibrate the instrument or extend its course track.
        private bool renderOnlyProbe;
        private bool sightOnlyProbe;

        /// <summary>
        /// True when the camera is one of the two sextant PIP halves. Used by
        /// PipCloneCameraPatch to keep the PIP render pass at a single GBuffer
        /// writer (§16.21).
        /// </summary>
        public static bool IsPipCamera(Camera camera)
        {
            if (camera == null || Instance == null)
                return false;
            return camera == Instance.pipFactory.LeftCamera
                || camera == Instance.pipFactory.RightCamera;
        }

        internal double arcAngle;
        private int leftFilterCount;
        private int rightFilterCount;
        private SextantInputPoller inputPoller;
        private readonly SextantLuneOverlay lune = new SextantLuneOverlay();
        private readonly SextantGlareCoordinator glare = new SextantGlareCoordinator();
        // Reading-column text lives in SextantReadout (extracted, P5.4
        // slice 4d); the controller applies Text/color.
        private readonly SextantReadout readout = new SextantReadout();
        // RT pixel probe lives in SextantRenderCheck (extracted).
        private readonly SextantRenderCheck renderCheck = new SextantRenderCheck();
        // Star/sun identification cycle lives in SextantStarId (extracted).
        private readonly SextantStarId starId = new SextantStarId();

        private Camera viewCamera;
        private MainCamera gameMainCamera;
        private GameInput gameInput;

        // Game sun access for SUNDRIFT diagnostics lives in SextantGameSun
        // (extracted): TOD_Sky is read via cached reflection there.
        private readonly SextantGameSun gameSun = new SextantGameSun();

        // PIP camera lifecycle (creation/attach/teardown) lives in
        // SextantPipFactory (extracted, P5.4 slice 4a); the controller keeps
        // pose, input and readout. Water renders only for cameras listed on
        // the main camera's AdditionalCameraData (periscope pattern).
        private readonly SextantPipFactory pipFactory = new SextantPipFactory();
        private RawImage leftViewImage;
        private RawImage rightViewImage;

        // 1:1 mirror of the main camera's rendering stack lives in
        // SextantEffectMirror (extracted); mirror sources live in the PIP
        // factory, refreshed from the pose each frame.
        private readonly SextantEffectMirror effectMirror = new SextantEffectMirror();

        private GameObject canvasRoot;
        private GameObject helpPanel;
        private Image filterDimLeftImage;
        private Image filterDimRightImage;
        private Image glareImage;
        /// <summary>Overlay DTO (sight lines + aiming window live here).</summary>
        private SextantOverlay.Result overlayResult;
        // Last UI scale / screen size applied to the overlay (PollUiScale).
        private float appliedUiScale = -1f;
        private int appliedScreenWidth;
        private int appliedScreenHeight;
        /// <summary>Debug aim readout (RadioNav.DebugAim): a separate line under
        /// the aiming window, so the identification line stays clean and the
        /// top-left F-Tafel card cannot collide with it (2026-09-22).</summary>
        private Text debugAimText;
        private Text angleText;
        private Text zoomText;
        private Text nameText;
        private Text painText;
        private Text filterText;
        // Sun/bodies readout lives in SextantBodiesReadout (extracted).
        private SextantBodiesReadout bodiesReadout;
        private Texture2D ringTexture;
        private Texture2D circleMaskTexture;
        private Texture2D eyecupTexture;
        private Texture2D opticsGrimeTexture;
        private Texture2D opticsMoteTexture;
        private System.Collections.Generic.List<Sprite> ownedSprites;

        // Cached delegates for the per-frame input poller: method-group
        // conversions would allocate a new delegate each frame.
        private Action<float, bool> logArcInputDelegate;
        private Action<int, bool> setFiltersDelegate;
        private Action toggleLensDelegate;
        private Action zoomInDelegate;
        private Action zoomOutDelegate;
        private Action resetArcDelegate;
        private Action manualRenderDelegate;
        private Action<float> sunDriftLogDelegate;
        private Action painStarIdResetDelegate;

        // PPv2 bloom-cut volumes live in SextantBloomCut (extracted).
        private readonly SextantBloomCut bloomCut = new SextantBloomCut();

        private readonly IPlayerPositionProvider positionProvider = new GamePlayerPositionProvider();

        // Running-fix worksheet state (v1.9) lives in SextantWorksheet
        // (extracted): sights, card text, course/speed track sampler.
        private SextantWorksheet worksheet;

        /// <summary>Current running-fix series (observation logbook, Books/sight-logbook).</summary>
        internal SextantSaveSnapshot CaptureSeriesState()
        {
            return worksheet != null ? worksheet.CaptureState() : null;
        }

        // SUNDRIFT calibration lifecycle lives in SunCalibrator
        // (extracted, P5.4 slice 4c): solved on open, persisted, applied
        // to all worksheet ephemeris.
        private readonly SunCalibrator calibrator = new SunCalibrator();
        private readonly SextantSolarOptics solarOptics = new SextantSolarOptics();

        private void Awake()
        {
            Instance = this;
            string bookDirectory = System.IO.Path.Combine(Application.persistentDataPath, "Mods", "RadioNavigation");
            worksheet = new SextantWorksheet(positionProvider, text => WriteSightBook(bookDirectory, text),
                System.IO.File.Exists(System.IO.Path.Combine(bookDirectory, SightBookFileWriter.FileName)));
            BindLopMap();
            bodiesReadout = new SextantBodiesReadout(positionProvider);
            inputPoller = new SextantInputPoller(arcInput, worksheet, starId);
            // The poller asks at the key press what the disc looked like then.
            inputPoller.SunDiscSightingProvider = CaptureSunDiscSighting;
            logArcInputDelegate = LogArcInputVector;
            setFiltersDelegate = SetFilters;
            toggleLensDelegate = ToggleLens;
            zoomInDelegate = ZoomIn;
            zoomOutDelegate = ZoomOut;
            resetArcDelegate = ResetArc;
            manualRenderDelegate = () => vectorLog.OnManualRender(arcAngle);
            sunDriftLogDelegate = LogSunDrift;
            painStarIdResetDelegate = starId.Reset;
            calibrator.Load();
            // Pending campaign state takes precedence over the device's
            // global calibration when a saved series is still in progress.
            SextantSavePersistence.Bind(worksheet);
        }

        private static void WriteSightBook(string directory, string text)
        {
            string path, error;
            if (!SightBookFileWriter.TryWrite(directory, text, out path, out error)
                && WarnOnce.ShouldLog("SightBook.Write"))
                Debug.LogWarning(LogPrefix + " sight-book write failed: " + error);
        }

        private void OnEnable()
        {
            SynchronizeInputEdges();
        }

        private void SynchronizeInputEdges()
        {
            zEdge.Synchronize(Input.GetKey(KeyCode.Z));
            pEdge.Synchronize(Input.GetKey(KeyCode.P));
            if (inputPoller != null)
                inputPoller.SynchronizeEdges();
        }

        [Inject] private static ResourceManager resourceManager = null;
        // Game UI scale source (2026-09-22): the overlay matches the HUD's
        // apparent size, exactly like CanvasUserSettings does for the game's
        // own canvases. Null in tests/headless — UiScale() falls back to 1.
        [Inject] private static UserSettings userSettings = null;

        /// <summary>Game UI scale (0.5…4, default 1); 1 when unavailable.
        /// Internal since 2026-09-22: ConstellationMesh sizes the ocular line
        /// width from the on-screen ocular height (600 units × uiScale).</summary>
        internal static float UiScale()
        {
            if (userSettings == null || userSettings.ControlSettings == null)
                return 1f;
            float scale = userSettings.ControlSettings.uiScale;
            if (scale <= 0f || float.IsNaN(scale))
                return 1f;
            return scale;
        }

        /// <summary>Live ocular zoom divisor (SextantZoom steps 1…6; 1 when
        /// closed/headless). ConstellationMesh needs it to convert the main
        /// camera FOV into the ocular FOV without touching the PIP cameras.</summary>
        internal static float CurrentFovDivisor
        {
            get { return Instance != null ? Instance.zoom.FovDivisor : 1f; }
        }

        /// <summary>Live ocular side in canvas units (2026-11-04): the built
        /// overlay's size, or the policy default when closed/headless.
        /// ConstellationMesh and the cone box derive from it.</summary>
        internal static float OcularSizeUnits()
        {
            if (Instance != null && Instance.overlayResult != null
                && Instance.overlayResult.OcularSizeUnits > 0f)
            {
                return Instance.overlayResult.OcularSizeUnits;
            }
            return SextantOcularSize.UnitsForScreen(Screen.width, Screen.height, UiScale(),
                SextantOcularSize.DefaultFraction, SextantOverlayLayout.SideColumnsUnits);
        }

        /// <summary>
        /// Live UI-scale/resolution reaction (2026-09-22): PgUp/PgDn reach the
        /// game even with the sextant open (its input-blockade check runs
        /// after the scale handling), and the overlay's layout space is the
        /// screen divided by the scale — so both must be re-applied. Checked
        /// every frame (three cheap compares; the settings field read and the
        /// two Screen getters allocate nothing), so the sextant follows the
        /// HUD with no visible lag; the expensive re-layout only runs on an
        /// actual change, and the card is re-bound/invalidated by BindCard
        /// itself (it compares its inputs).
        /// </summary>
        private void PollUiScale()
        {
            if (overlayResult == null)
                return;

            float scale = UiScale();
            if (Mathf.Approximately(scale, appliedUiScale)
                && Screen.width == appliedScreenWidth
                && Screen.height == appliedScreenHeight)
            {
                return;
            }

            bool scaleChanged = !Mathf.Approximately(scale, appliedUiScale);
            appliedUiScale = scale;
            appliedScreenWidth = Screen.width;
            appliedScreenHeight = Screen.height;
            SextantOverlay.ApplyScale(overlayResult, scale);
            worksheet.BindCard(overlayResult.FixCardText,
                overlayResult.FixCardAvailableUnits, overlayResult.FixCardBaseFontSize);
            // The bodies block refits its font to the new room immediately
            // (the uncapped star list may run into the game's bottom UI).
            bodiesReadout.Invalidate();
            if (scaleChanged)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[RadioNav][Sextant] UISCALE applied={0:F2} screen={1}x{2} cardUnits={3:F0}",
                    scale, Screen.width, Screen.height, overlayResult.FixCardAvailableUnits));
            }
        }

        private void Update()
        {
            if (!renderOnlyProbe)
                UpdateLopMap(Time.unscaledDeltaTime);
            // Sample before the open/closed branch and before Close() can
            // return early. Only the action is mode-gated; held state is not.
            bool zPressed = zEdge.Advance(Input.GetKey(KeyCode.Z));
            bool pPressed = pEdge.Advance(Input.GetKey(KeyCode.P));
            bool shiftHeld = ShiftHeld();
            inputPoller.SampleEdges(IsOpen || heldModel.IsHeld);
            if (PollHandheldInput(zPressed && !shiftHeld))
                return;

            if (IsOpen)
            {
                // Shift+Z while open does nothing: constellations are gated by
                // IsOpen, and the device must not close on their combo.
                if (zPressed && !shiftHeld)
                {
                    Close();
                    return;
                }
                inputPoller.PollArc(Time.unscaledDeltaTime, ref arcAngle, shiftHeld, logArcInputDelegate);
                inputPoller.PollYawTrim(Time.unscaledDeltaTime, shiftHeld);
                PollDeviceFilters();
                if (!Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
                    inputPoller.PollLens(toggleLensDelegate);
                inputPoller.PollZoom(zoomInDelegate, zoomOutDelegate, resetArcDelegate);
                renderCheck.Update(Time.unscaledDeltaTime, arcAngle, pipFactory.LeftRt, pipFactory.RightRt);
                UpdateGlare(Time.unscaledDeltaTime);
                UpdateStarId(Time.unscaledDeltaTime);
                UpdateSightLines();
                UpdateOpticsMotes();
                UpdateReadout(false);
                UpdateBodiesReadout(Time.unscaledDeltaTime);
                UpdateMoonParity(Time.unscaledDeltaTime);
                if (!renderOnlyProbe)
                {
                    inputPoller.PollFix(arcAngle, sightOnlyProbe);
                    if (!sightOnlyProbe)
                        inputPoller.PollIndexError(arcAngle);
                }
                if (pPressed)
                    ToggleHelp();
                if (!renderOnlyProbe)
                    worksheet.UpdateCourseSampler(Time.unscaledDeltaTime);
                PollUiScale();
                worksheet.UpdatePanel(Time.unscaledDeltaTime);
            }
        }

        private void LateUpdate()
        {
            UpdateHeldModelPose();
            if (!IsOpen)
                return;

            // FPPCameraController.LateUpdate writes the final head/camera pose
            // after Update. The old Update-time sample therefore left both PIPs
            // one frame behind the visible gaze during mouse turns. This
            // controller's order (5000) keeps the PIP pose late, while the
            // interior helpers (10000) apply their corrections afterwards.
            UpdatePipPose();
            UpdateTableSun();
            UpdateEyeShadow(Time.unscaledDeltaTime);

            if (openPoseLogPending)
            {
                openPoseLogPending = false;
                LogVectorState("open");
            }
            else if (vectorLog.OnViewRotate(viewCamera))
            {
                LogVectorState("rotate");
            }
        }

        private void OnDestroy()
        {
            heldModel.Destroy();
            SextantSavePersistence.Unbind(worksheet);
            if (Instance == this)
                Instance = null;
            if (IsOpen && gameInput != null)
                gameInput.RemoveBlockade(this);
            SextantPipPose.RestoreProbeViewCamera(viewCamera);
            pipFactory.Destroy();
            SextantPipPose.Reset();
            SextantPipPose.ClearTestAim();
            IsOpen = false;
            StarsMesh.Shielded = false;
            SunDiscRenderer.Active = false;
            SunDiscRenderer.ResetDirection();
            CameraResolver.UnfreezeRadius();

            DestroyOwnedOverlayAssets();
            renderCheck.Destroy();
        }

        private void DestroyOwnedOverlayAssets()
        {
            if (canvasRoot != null) Destroy(canvasRoot);
            if (overlayResult != null && overlayResult.OwnsOpaqueViewMaterial && overlayResult.OpaqueViewMaterial != null)
            {
                Destroy(overlayResult.OpaqueViewMaterial);
                overlayResult.OpaqueViewMaterial = null;
            }
            bloomCut.Destroy();
            if (ringTexture != null) Destroy(ringTexture);
            if (circleMaskTexture != null) Destroy(circleMaskTexture);
            if (eyecupTexture != null) Destroy(eyecupTexture);
            if (opticsGrimeTexture != null) Destroy(opticsGrimeTexture);
            if (opticsMoteTexture != null) Destroy(opticsMoteTexture);
            if (ownedSprites != null)
            {
                for (int i = 0; i < ownedSprites.Count; i++)
                {
                    if (ownedSprites[i] != null)
                        Destroy(ownedSprites[i]);
                }
                ownedSprites.Clear();
            }
        }

        // ---- open / close -------------------------------------------------

        private void TryOpen()
        {
            if (!PrepareOpen())
                return;

            calibrator.Solve(positionProvider, gameSun, worksheet);
            renderOnlyProbe = false;
            sightOnlyProbe = false;
            FinishOpen();
        }

        // Shared rendering preparation has NO calibration or sight/course writes.
        // Keep Solve only in the ordinary opening, not behind a caller flag in
        // this helper: a render probe must never enter it, even on an empty save.
        private bool PrepareOpen()
        {
            if (!CanOpen())
                return false;
            EnsureOverlay();
            pipFactory.Ensure(viewCamera, zoom.FovDivisor, leftViewImage, rightViewImage,
                effectMirror, bloomCut, this, UiScale());
            return true;
        }

        private void FinishOpen()
        {
            ResetReadingState();

            AttachAndConfigureCameras();
            UpdateTableSun();

            UpdateFilterLabel();
            UpdateFilterDim();
            if (painText != null) painText.enabled = false;
            UpdateReadout(true);
            UpdateZoomLabel();
            Debug.Log(LogPrefix + " opened (two-camera split ocular)"
                + (renderOnlyProbe ? " render-only probe; calibration and worksheet actions blocked" : "")
                + (sightOnlyProbe ? " sight-only probe; calibration and series reset blocked" : ""));
        }

        private bool CanOpen()
        {
            if (!IsLiveViewMode())
            {
                Debug.Log(LogPrefix + " Z ignored outside live view (mode=" + CurrentModeName() + ")");
                return false;
            }
            if (!CameraResolver.TryResolve(out viewCamera) || viewCamera == null)
            {
                Debug.Log(LogPrefix + " Z ignored - no rendering camera");
                return false;
            }
            if (gameInput == null && InjectionFramework.Instance.IsNotNull())
                gameInput = InjectionFramework.Instance.GetInstance<GameInput>();
            if (gameInput == null)
            {
                Debug.LogWarning(LogPrefix + " GameInput not available - cannot open");
                return false;
            }
            return true;
        }

        private void ResetReadingState()
        {
            // arcAngle is intentionally NOT reset here: the reading must
            // survive close/open cycles (explicit reset = R key / 0° button).
            leftFilterCount = 0;
            rightFilterCount = 0;
            starId.Reset();
            glare.ResetPain();
            readout.Reset();
            worksheet.InvalidateCard();
            bodiesReadout.Invalidate();
            gameSun.ResetDriftTimer(); // force the first SUNDRIFT line on open
            renderCheck.ResetForOpen();
            SunDiscRenderer.RandomizeDisc(); // fresh sunspot pattern per open
            SunDiscRenderer.Active = false;
            gameSun.ResetMoonDiagTimer();
            if (helpPanel != null)
                helpPanel.SetActive(false);
        }

        /// <summary>P key: show/hide the on-screen F-Tafel legend.</summary>
        private void ToggleHelp()
        {
            if (helpPanel == null)
                return;
            bool show = !helpPanel.activeSelf;
            if (show)
                SextantHelpPanel.RefreshLanguage(helpPanel);
            helpPanel.SetActive(show);
            Debug.Log(LogPrefix + " help " + (show ? "shown" : "hidden"));
        }

        private void AttachAndConfigureCameras()
        {
            gameInput.AddBlockade(this);
            canvasRoot.SetActive(true);
            pipFactory.ResumeRendering();
            // Clear only the two PIP histories before their first SRP render.
            // They must render once: an attached + enabled camera renders twice,
            // so a reset on the first pass alone cannot protect the final image.
            // The main view and its temporal history are deliberately untouched.
            SextantPipPose.ResetPipTemporalEffects(pipFactory);
            int attachedCount = pipFactory.AttachedCount();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} ATTACH water={1} attached={2} leftEn={3} rightEn={4} fov={5:F1} pipFov={6:F1}",
                LogPrefix, pipFactory.WaterAttached, attachedCount,
                pipFactory.LeftCamera != null && pipFactory.LeftCamera.enabled,
                pipFactory.RightCamera != null && pipFactory.RightCamera.enabled,
                viewCamera != null ? viewCamera.fieldOfView : 0f,
                viewCamera != null ? viewCamera.fieldOfView / zoom.FovDivisor : 0f));
            // Fresh filters each session: the first pose in LateUpdate snaps
            // instead of gliding from the pose frozen at Close (swarm review 2026-11-04).
            SextantPipPose.ResetFilters();
            openPoseLogPending = true;
            IsOpen = true;
            SunDiscRenderer.Active = true;
            UpdateGlare(0f);
            // Freeze the sky-shell radius (P7): the PIP mirrors its far clip
            // every frame, so a live radius would make the stars jump mid-sight.
            CameraResolver.FreezeRadius(viewCamera);
            // Bloom-cut is always-on while open (512x512 PIP: halos + NaN
            // black blocks from the 1080p-tuned bloom) - arm it on the open
            // edge, otherwise it would wait for the first filter keypress.
            bloomCut.Update(IsOpen, leftFilterCount, rightFilterCount);
        }

        /// <summary>
        /// Vector telemetry (extracted to SextantVectorLog): gathers the
        /// sun reads and delegates the full state dump.
        /// </summary>
        private void LogVectorState(string trigger)
        {
            Vector3 ownDir, gameDir;
            float ownAlt, ownAz, gameAlt;
            bool ownOk = TryGetOwnSun(out ownDir, out ownAlt, out ownAz);
            bool gameOk = TryGetGameSun(out gameDir, out gameAlt);
            vectorLog.Log(trigger, pipFactory.LeftCamera, pipFactory.RightCamera, viewCamera, arcAngle,
                ownOk, ownDir, ownAlt, ownAz, gameOk, gameDir, gameAlt);
        }

        private void Close()
        {
            if (!IsOpen)
                return;

            SextantPipPose.RestoreProbeViewCamera(viewCamera);
            IsOpen = false;
            renderOnlyProbe = false;
            sightOnlyProbe = false;
            openPoseLogPending = false;
            SextantPipPose.ClearTestAim();
            // A closed sextant must never show a stale crescent.
            lune.Reset();
            // The sky shell may breathe again (P7), and the shade filters no
            // longer shield the lookout's dark adaptation (P4).
            StarsMesh.Shielded = false;
            SunDiscRenderer.Active = false;
            SunDiscRenderer.ResetDirection();
            CameraResolver.UnfreezeRadius();
            StarsMesh.Shielded = false;
            if (gameInput != null)
                gameInput.RemoveBlockade(this);
            // The disposable Phase-0 fixture is also on Default so Main Camera
            // can serve as the unchanged-route control. Hide it when the
            // sextant closes, while retaining one configured component per PIP
            // for a clean reopen without duplicate effects.
            pipFactory.SuspendSternspreizPhase0();
            // The lens has no render-scope registration: disabling the effect
            // components is enough, and the scene image returns to the pipeline.
            pipFactory.SuspendLens();
            pipFactory.Detach();
            pipFactory.InteriorMirror.SetEnabled(false);
            SunDiscRenderer.Active = false;
            SunDiscRenderer.ResetDirection();
            bloomCut.Hide();
            if (pipFactory.LeftCamera != null)
                pipFactory.LeftCamera.enabled = false;
            if (pipFactory.RightCamera != null)
                pipFactory.RightCamera.enabled = false;
            if (canvasRoot != null)
                canvasRoot.SetActive(false);
            if (helpPanel != null)
                helpPanel.SetActive(false);
            Debug.Log(LogPrefix + " closed");
        }


        // §13.4 camera gate: sextant exists only in live deck views.
        private bool IsLiveViewMode()
        {
            if (gameMainCamera == null)
                gameMainCamera = FindObjectOfType<MainCamera>();
            if (gameMainCamera == null)
                return false;
            string mode = gameMainCamera.CurrentMode.ToString();
            return mode == "SectionView" || mode == "FPP";
        }

        private string CurrentModeName()
        {
            if (gameMainCamera == null)
                gameMainCamera = FindObjectOfType<MainCamera>();
            return gameMainCamera != null ? gameMainCamera.CurrentMode.ToString() : "no-camera";
        }

        private static bool ShiftHeld()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

    }
}
