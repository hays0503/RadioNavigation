using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DWS.Common.Characters;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using DWS.Common.Tweening;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Actions;
using UBOAT.Game.Scene.Characters.Activators;
using UBOAT.Game.Scene.Characters.Navigation;
using UBOAT.Game.Scene.Interactions;
using UBOAT.Game.Scene.Selectables;
using UBOAT.Game.UI;
using UnityEngine;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    internal sealed class RadioDFCameraAnchorGuard : MonoBehaviour
    {
        private RadioDirectionFinderController owner;

        internal void Bind(RadioDirectionFinderController targetOwner)
        {
            owner = targetOwner;
        }

        internal void Detach()
        {
            owner = null;
        }

        public void OnDisable()
        {
            NotifyOwner();
        }

        public void OnDestroy()
        {
            NotifyOwner();
        }

        private void NotifyOwner()
        {
            RadioDirectionFinderController target = owner;
            owner = null;
            if (target == null)
                return;
            target.HandleCameraAnchorLost();
        }
    }

    /// <summary>
    /// External camera controller backing the seated radio direction finder station.
    /// Keeps cursor hidden for free mouse-look around the radio corner and exits cleanly on Esc.
    /// Exposed to GenericCameraController via a tiny runtime IExternalController proxy so the
    /// mod does not take a compile-time dependency on postprocessingv1.
    /// </summary>
    public sealed class RadioDirectionFinderController : MonoBehaviour
    {
        private const string ExternalInterfaceName = "UBOAT.Game.Scene.Camera.ExternalControllers.IExternalController";

        private static Type proxyType;
        private static bool proxyBuildAttempted;

        private Transform cameraAnchor;
        private Transform dofTargetAnchor;
        private Quaternion baseLocalRotation = Quaternion.identity;
        private T3PLLa38Rig receiverRig;
        private ResourceLink<InputAxis> horizontalLookAxis;
        private ResourceLink<InputAxis> verticalLookAxis;
        private UnityEngine.Camera cachedMainCamera;
        private object externalProxy;
        private float yawDeg;
        private float pitchDeg;
        private float targetFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private float currentFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private float restoredFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private static RadioDirectionFinderController seatedInstance;
        internal static bool IsPlayerAtChair => seatedInstance.IsNotNull() && seatedInstance.isSeated;

        private bool hasRestoredFov;
        private bool isSeated;
        private bool pendingHandoffRestore;
        private bool rmbLooking;
        private T3ControlKind hoveredKind;
        private T3ControlKind activeDragKind;
        private float lastMouseX;
        private Canvas tooltipCanvas;
        private RectTransform tooltipBox;
        private UnityEngine.UI.Text tooltipLabel;
        private GameUI.Mode previousUiMode;
        private readonly RaycastHit[] rayHits = new RaycastHit[24];
        private RadioDFCrewVisibility<PlayableCharacter, Renderer> crewVisibility;
        private GenericCameraController activeController;
        private PlayableCharacter activeOperator;
        private float crewPollTimer;
        private Vector3 lastValidDofTarget;
        private FloatTween activeCameraTween;
        private RadioDFCameraAnchorGuard anchorGuard;
        private readonly GamePlayerPositionProvider positionProvider = new GamePlayerPositionProvider();
        private readonly HeldKeyEdge plotKeyEdge = new HeldKeyEdge();
        private float hotkeyFeedbackTimer;
        private string hotkeyFeedbackText;

        private const int InteriorLayerMask = 1 << 23;

        public UnityEngine.Camera MainCamera
        {
            get { return cachedMainCamera.IsNotNull() ? cachedMainCamera : UnityEngine.Camera.main; }
        }

        public Vector3 DOFTarget
        {
            get
            {
                if (!this.IsNotNull())
                    return lastValidDofTarget;

                bool hasAnchor = dofTargetAnchor.IsNotNull();
                Vector3 anchorPos = hasAnchor ? dofTargetAnchor.position : Vector3.zero;
                Vector3 selfPos = transform.position;
                float outX, outY, outZ;
                float lx = lastValidDofTarget.x;
                float ly = lastValidDofTarget.y;
                float lz = lastValidDofTarget.z;
                RadioDFStationExitPolicy.ResolveSafeDofTarget(
                    hasAnchor, anchorPos.x, anchorPos.y, anchorPos.z,
                    true, selfPos.x, selfPos.y, selfPos.z,
                    ref lx, ref ly, ref lz,
                    out outX, out outY, out outZ);
                lastValidDofTarget = new Vector3(lx, ly, lz);
                return new Vector3(outX, outY, outZ);
            }
        }

        public bool Interior
        {
            get { return true; }
        }

        internal bool HasReceiverRig
        {
            get { return receiverRig.IsNotNull(); }
        }

        private bool IsAnchorActiveInHierarchy()
        {
            if (cameraAnchor == null)
                return false;
            return cameraAnchor.gameObject.activeInHierarchy;
        }

        internal bool HasCameraAnchor
        {
            get
            {
                return RadioDFPoseMath.IsCameraAnchorUsable(cameraAnchor != null, IsAnchorActiveInHierarchy());
            }
        }

        internal bool IsSeatReady
        {
            get
            {
                if (!this.IsNotNull())
                    return false;
                return RadioDFPoseMath.IsSeatUsable(true, isActiveAndEnabled, cameraAnchor != null, IsAnchorActiveInHierarchy());
            }
        }

        internal static bool IsKnownDfExternalProxy(object externalController)
        {
            if (externalController == null || proxyType == null)
                return false;
            return externalController.GetType() == proxyType;
        }

        internal object ExternalControllerProxy
        {
            get
            {
                if (externalProxy == null)
                    externalProxy = CreateExternalProxy(this);
                return externalProxy;
            }
        }

        internal void Configure(Transform camAnchor, Transform dofAnchor, Quaternion initialLocalRotation, T3PLLa38Rig rig)
        {
            DetachAnchorGuard();
            cameraAnchor = camAnchor;
            dofTargetAnchor = dofAnchor;
            baseLocalRotation = initialLocalRotation;
            receiverRig = rig;
            AttachAnchorGuard(camAnchor);
            CacheCurrentDofTarget();
        }

        private void AttachAnchorGuard(Transform camAnchor)
        {
            if (camAnchor == null)
                return;
            RadioDFCameraAnchorGuard guard = camAnchor.gameObject.GetComponent<RadioDFCameraAnchorGuard>();
            if (guard == null)
            {
                anchorGuard = camAnchor.gameObject.AddComponent<RadioDFCameraAnchorGuard>();
                anchorGuard.Bind(this);
                return;
            }
            guard.Bind(this);
            anchorGuard = guard;
        }

        private void EnsureAnchorGuardBound()
        {
            if (cameraAnchor == null)
                return;
            if (anchorGuard == null)
            {
                AttachAnchorGuard(cameraAnchor);
                return;
            }
            anchorGuard.Bind(this);
        }

        private void DetachAnchorGuard()
        {
            if (anchorGuard == null)
                return;
            anchorGuard.Detach();
            anchorGuard = null;
        }

        internal void AttachReceiverRig(T3PLLa38Rig rig)
        {
            receiverRig = rig;
            if (!isSeated || rig == null)
                return;
            rig.SetCollidersEnabled(true);
        }

        public bool CanBeUsedByCharacter(PlayableCharacter character)
        {
            return character.IsNotNull() && IsSeatReady;
        }

        public void StartController(GenericCameraController controller)
        {
            Transform anchor = cameraAnchor;
            if (!IsSeatReady || anchor == null)
            {
                PlayableCharacter pendingChar = controller != null ? controller.Character : null;
                RadioDFStationExitPolicy.AbortEntryWithSafeCameraPose(
                    CacheCurrentDofTarget,
                    () => DetachCameraTargetForTeardown(controller),
                    () => RadioDirectionFinderInstaller.ScheduleDeferredCameraExit(externalProxy, controller, pendingChar));
                return;
            }

            RadioDirectionFinderInstaller.ClearDeferredCameraExit();
            EnsureCrewVisibility();
            CacheCurrentDofTarget();
            cachedMainCamera = ResolveRaycastCamera(controller);
            EnsureLookAxes();
            yawDeg = 0f;
            pitchDeg = 0f;
            isSeated = true;
            seatedInstance = this;
            pendingHandoffRestore = false;
            rmbLooking = false;
            plotKeyEdge.Synchronize(Input.GetKey(KeyCode.P));
            hoveredKind = T3ControlKind.None;
            activeDragKind = T3ControlKind.None;
            activeController = controller;
            activeOperator = controller != null ? controller.Character : null;
            crewPollTimer = 0.25f;

            UnityEngine.Camera fovCam = ResolvePrimaryCamera(controller);
            hasRestoredFov = fovCam != null;
            restoredFovDeg = fovCam != null ? fovCam.fieldOfView : RadioDFPoseMath.MaxZoomFovDeg;
            targetFovDeg = RadioDFPoseMath.ClampZoomFov(restoredFovDeg);
            currentFovDeg = targetFovDeg;
            WriteCameraFov(controller);

            anchor.localRotation = baseLocalRotation;
            EnsureAnchorGuardBound();
            receiverRig?.SetCollidersEnabled(true);
            RefreshObstructingCrew();
            DetachCameraTargetForTeardown(controller);

            GameUI gameUI = GetService<GameUI>();
            RecordPreviousUiMode(gameUI);
            RadioDFStationExitPolicy.EnterStationWithUiGuard(
                () => RestoreGameUiMode(gameUI, GameUI.Mode.DeviceManualMode),
                LogUiEntryError,
                () => CompleteStationCameraEntry(controller));
        }

        private void RecordPreviousUiMode(GameUI gameUI)
        {
            if (gameUI == null)
                return;
            if (gameUI.CurrentMode != GameUI.Mode.DeviceManualMode
                && gameUI.CurrentMode != GameUI.Mode.FullscreenUI
                && gameUI.CurrentMode != GameUI.Mode.FullscreenHighBarUI)
            {
                previousUiMode = gameUI.CurrentMode;
            }
        }

        private static void LogUiEntryError(Exception ex)
        {
            if (ex == null)
                return;
            Debug.LogWarning("[RadioNav][DF] GameUI.SetMode(DeviceManualMode) failed during entry: " + ex.Message);
        }

        private void CompleteStationCameraEntry(GenericCameraController controller)
        {
            Transform anchor = cameraAnchor;
            if (!isSeated || !IsSeatReady || anchor == null)
                return;

            CursorManager cursorManager = GetService<CursorManager>();
            cursorManager?.AddCursorVisibilityFlag(this);

            if (controller == null)
                return;

            controller.DisplayCharacter = false;
            AbortActiveCameraTween();
            activeCameraTween = controller.TweenCameraTo(anchor, 0.35f);
        }

        public void Update()
        {
            CheckPendingHandoffRestoreFallback();
            if (ShouldExitUnexpectedly(activeController))
                HandleCameraAnchorLost();
        }

        private void CheckPendingHandoffRestoreFallback()
        {
            if (isSeated || !pendingHandoffRestore)
                return;

            GameMainCamera mainCam = ResolveMainCamera(activeController);
            if (!IsProxyOwningGenericCamera(mainCam, externalProxy))
            {
                pendingHandoffRestore = false;
                hasRestoredFov = false;
                return;
            }

            GenericCameraController genericCtrl = ResolveGenericController(mainCam, activeController);
            if (!IsControllerEnabled(genericCtrl))
                CompleteDeferredHandoffRestore(genericCtrl);
        }

        private static GenericCameraController ResolveGenericController(
            GameMainCamera mainCam,
            GenericCameraController fallbackController)
        {
            if (mainCam != null)
            {
                GenericCameraController fromCam = mainCam.GenericController;
                if (fromCam != null)
                    return fromCam;
            }
            return fallbackController;
        }

        internal void HandleCameraAnchorLost()
        {
            if (!isSeated)
                return;
            ExitStationState(activeController, true, true);
        }

        public void UpdateController(GenericCameraController controller)
        {
            if (!isSeated || !this.IsNotNull() || controller == null)
                return;
            if (ShouldExitUnexpectedly(controller))
            {
                ExitStationState(controller, true, true);
                return;
            }

            CacheCurrentDofTarget();

            controller.MainCamera?.DisruptZoom();

            crewPollTimer -= Time.unscaledDeltaTime;
            if (crewPollTimer <= 0f)
            {
                crewPollTimer = 0.25f;
                RefreshObstructingCrew();
            }

            UpdateLookMode();
            float scroll = Input.GetAxis("Mouse ScrollWheel");

            if (rmbLooking)
            {
                HideTooltip();
                StepCameraLook(controller);
                if (!controller.IsFullInterfaceVisible)
                    StepWheelZoom(scroll);
                AdvanceZoomSmoothing(controller);
                return;
            }

            if (hotkeyFeedbackTimer > 0f)
            {
                hotkeyFeedbackTimer -= Time.unscaledDeltaTime;
                if (hotkeyFeedbackTimer <= 0f)
                {
                    hotkeyFeedbackTimer = 0f;
                    hotkeyFeedbackText = null;
                }
            }

            HandleControlInteraction(controller);
            HandleChartPlotHotkey(controller);
            RadioBearingLopMapLines.Shared.TryFlushPending();
            if ((hoveredKind == T3ControlKind.None || T3PLLa38ControlMath.GetTubeIndex(hoveredKind) >= 0)
                && activeDragKind == T3ControlKind.None
                && !controller.IsFullInterfaceVisible)
            {
                StepWheelZoom(scroll);
            }
            AdvanceZoomSmoothing(controller);
            UpdateControllerTooltip();
        }

        public void LateUpdateController(GenericCameraController controller)
        {
            if (!isSeated || controller == null)
                return;

            WriteCameraFov(controller);
        }

        private void UpdateLookMode()
        {
            bool wantLook = Input.GetMouseButton(1) && activeDragKind == T3ControlKind.None;
            if (wantLook == rmbLooking)
                return;

            rmbLooking = wantLook;
            CursorManager cursorManager = GetService<CursorManager>();
            if (cursorManager == null)
                return;

            if (rmbLooking)
            {
                cursorManager.SetDefaultCursor();
                cursorManager.RemoveCursorVisibilityFlag(this);
            }
            else
            {
                cursorManager.AddCursorVisibilityFlag(this);
            }
        }

        private void StepCameraLook(GenericCameraController controller)
        {
            if (!CanLookAround(controller))
                return;

            EnsureLookAxes();
            float deltaH = ReadAxisValue(horizontalLookAxis);
            float deltaV = ReadAxisValue(verticalLookAxis);
            if (deltaH == 0f && deltaV == 0f)
                return;

            float sensitivity = RadioDFPoseMath.ComputeZoomScaledLookSensitivity(GetLookSensitivity(), currentFovDeg);
            bool invert = GetInvertMouse();
            RadioDFPoseMath.StepLookAngles(yawDeg, pitchDeg, deltaH, deltaV, sensitivity, invert, out yawDeg, out pitchDeg);
            cameraAnchor.localRotation = baseLocalRotation * Quaternion.Euler(pitchDeg, yawDeg, 0f);
        }

        private void HandleControlInteraction(GenericCameraController controller)
        {
            CursorManager cursorManager = GetService<CursorManager>();
            if (controller.IsFullInterfaceVisible || receiverRig == null)
            {
                hoveredKind = T3ControlKind.None;
                activeDragKind = T3ControlKind.None;
                cursorManager?.SetDefaultCursor();
                return;
            }

            if (activeDragKind != T3ControlKind.None)
            {
                UpdateActiveDrag(cursorManager);
                return;
            }

            UnityEngine.Camera cam = ResolveRaycastCamera(controller);
            if (cam == null)
                return;

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (!TryPickControlHit(ray, out hoveredKind))
            {
                hoveredKind = T3ControlKind.None;
                cursorManager?.SetDefaultCursor();
                return;
            }

            int hoveredTube = T3PLLa38ControlMath.GetTubeIndex(hoveredKind);
            if (hoveredTube >= 0 && !receiverRig.IsTubeFaulty(hoveredTube))
                cursorManager?.SetDefaultCursor();
            else
                cursorManager?.SetHoverCursor();

            ProcessHoveredInput();
        }

        private void HandleChartPlotHotkey(GenericCameraController controller)
        {
            bool pDown = Input.GetKey(KeyCode.P);
            if (controller.IsFullInterfaceVisible || receiverRig == null)
            {
                plotKeyEdge.Synchronize(pDown);
                return;
            }
            if (!plotKeyEdge.Advance(pDown))
                return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
                return;

            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            ExecutePlotBearingAction(shift);
        }

        public string ExecutePlotBearingAction(bool clear)
        {
            if (receiverRig == null)
                return null;

            string lang = ResolveCurrentLanguage();
            if (clear)
            {
                int cleared = RadioBearingLopMapLines.Shared.ClearAll();
                receiverRig.PlayPlotFeedbackSound();
                string msg = RadioBearingLopPlot.FormatClearedFeedback(cleared, lang);
                ShowHotkeyFeedback(msg);
                return msg;
            }

            float lat, lon;
            DateTime utc = GameTimeResolver.GetUtcNow();
            BeaconStationRole stationRole;
            string beaconName = ResolveAudibleBeaconName(out stationRole);
            double rayLengthKm = ResolveLopRayLengthKm(stationRole);
            RadioBearingLopSegment plotted;
            if (!positionProvider.TryGetPosition(out lat, out lon)
                || !RadioBearingLopMapLines.Shared.TryPlot(
                    lat, lon, receiverRig.CurrentTrueBearingDeg,
                    receiverRig.CurrentFrequencyKHz, receiverRig.BandIndex, rayLengthKm, utc, beaconName, out plotted))
            {
                string unavailable = RadioBearingLopPlot.FormatUnavailableFeedback(lang);
                ShowHotkeyFeedback(unavailable);
                return unavailable;
            }

            receiverRig.PlayPlotFeedbackSound();
            string feedback = RadioBearingLopPlot.FormatPlottedFeedback(
                plotted.TrueBearingDeg, plotted.FrequencyKHz, plotted.BandIndex, plotted.BeaconName, lang);
            ShowHotkeyFeedback(feedback);
            return feedback;
        }

        private static double ResolveLopRayLengthKm(BeaconStationRole role)
        {
            if (role == BeaconStationRole.BroadcastRdf)
                return RadioBearingLopPlot.BroadcastRayLengthKm;
            if (role == BeaconStationRole.NavalCwBeacon || role == BeaconStationRole.RadioBeaconOnly)
                return RadioBearingLopPlot.NavalCwRayLengthKm;
            return RadioBearingLopPlot.DefaultRayLengthKm;
        }

        private string ResolveAudibleBeaconName(out BeaconStationRole stationRole)
        {
            stationRole = BeaconStationRole.DirectionalSonne;
            if (receiverRig?.PowerOn != true)
                return null;
            SonneController sonne = SonneController.Instance;
            if (sonne == null)
                return null;
            int idx = sonne.DominantStationIndex;
            if (idx < 0 || idx >= BeaconData.Stations.Length)
                return null;
            stationRole = BeaconData.Stations[idx].Role;
            return BeaconData.Stations[idx].Name;
        }

        private void ShowHotkeyFeedback(string message)
        {
            hotkeyFeedbackText = message;
            hotkeyFeedbackTimer = 3.0f;
        }

        private void StepWheelZoom(float scroll)
        {
            if (Mathf.Abs(scroll) > 0.001f)
                targetFovDeg = RadioDFPoseMath.StepZoomFov(targetFovDeg, scroll);
        }

        private void AdvanceZoomSmoothing(GenericCameraController controller)
        {
            if (Mathf.Abs(currentFovDeg - targetFovDeg) < 0.02f)
                currentFovDeg = targetFovDeg;
            else
                currentFovDeg = Mathf.Lerp(currentFovDeg, targetFovDeg, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));

            WriteCameraFov(controller);
        }

        private void WriteCameraFov(GenericCameraController controller)
        {
            SetCameraFov(controller, currentFovDeg);
        }

        private void SetCameraFov(GenericCameraController controller, float fovDeg)
        {
            UnityEngine.Camera primary = ResolvePrimaryCamera(controller);
            if (primary != null)
                primary.fieldOfView = fovDeg;

            UnityEngine.Camera interior = ResolveRaycastCamera(controller);
            if (interior != null && interior != primary)
                interior.fieldOfView = fovDeg;
        }

        private UnityEngine.Camera ResolvePrimaryCamera(GenericCameraController controller)
        {
            GameMainCamera mainCam = controller != null ? controller.MainCamera : GameMainCamera.Instance;
            return mainCam?.Camera ?? UnityEngine.Camera.main;
        }

        private UnityEngine.Camera ResolveRaycastCamera(GenericCameraController controller)
        {
            GameMainCamera mainCam = controller != null ? controller.MainCamera : GameMainCamera.Instance;
            UnityEngine.Camera fallbackCam = cachedMainCamera != null ? cachedMainCamera : UnityEngine.Camera.main;
            return mainCam?.InteriorCamera?.Camera ?? fallbackCam;
        }

        private bool TryPickControlHit(Ray ray, out T3ControlKind kind)
        {
            kind = T3ControlKind.None;
            int count = Physics.RaycastNonAlloc(ray, rayHits, 4.0f, InteriorLayerMask);
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = rayHits[i];
                T3ControlKind cand;
                if (hit.collider == null || !receiverRig.TryResolveControl(hit.collider, out cand))
                    continue;
                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    kind = cand;
                }
            }
            return kind != T3ControlKind.None;
        }

        private void UpdateActiveDrag(CursorManager cursorManager)
        {
            if (!Input.GetMouseButton(0))
            {
                activeDragKind = T3ControlKind.None;
                cursorManager?.SetDefaultCursor();
                return;
            }

            float curX = Input.mousePosition.x;
            float delta = (curX - lastMouseX) / Mathf.Max(400f, Screen.height);
            lastMouseX = curX;
            if (Mathf.Abs(delta) > 0.0001f)
            {
                float speedMul = ReadModifierSpeedMultiplier();
                receiverRig.AdjustContinuous(activeDragKind, delta * 1.8f * speedMul, false);
            }
        }

        private void ProcessHoveredInput()
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (T3PLLa38ControlMath.IsContinuousControl(hoveredKind))
                {
                    activeDragKind = hoveredKind;
                    lastMouseX = Input.mousePosition.x;
                }
                else
                {
                    receiverRig.ClickOrStepControl(hoveredKind, 1);
                }
            }

            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (Mathf.Abs(scroll) > 0.001f)
            {
                if (T3PLLa38ControlMath.IsContinuousControl(hoveredKind))
                {
                    float speedMul = ReadModifierSpeedMultiplier();
                    receiverRig.AdjustContinuous(hoveredKind, scroll * 0.45f * speedMul, true);
                }
                else
                {
                    receiverRig.ClickOrStepControl(hoveredKind, scroll > 0f ? 1 : -1);
                }
            }
        }

        private static float ReadModifierSpeedMultiplier()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            return T3PLLa38DfMath.ComputeInputSpeedMultiplier(ctrl, shift);
        }

        private void UpdateControllerTooltip()
        {
            string text;
            Color textColor;
            bool centered;
            if (!TryResolveTooltipContent(out text, out textColor, out centered))
            {
                HideTooltip();
                return;
            }

            EnsureTooltipUi();
            tooltipLabel.text = text;
            tooltipLabel.color = textColor;
            float w = Mathf.Clamp(tooltipLabel.preferredWidth + 20f, 120f, 560f);
            tooltipBox.sizeDelta = new Vector2(w, 28f);
            tooltipBox.position = ComputeTooltipScreenPos(w, centered);
            if (!tooltipCanvas.enabled)
                tooltipCanvas.enabled = true;
        }

        private bool TryResolveTooltipContent(out string text, out Color textColor, out bool centered)
        {
            text = null;
            textColor = new Color(1f, 0.94f, 0.78f);
            centered = false;
            if (!isSeated || rmbLooking || receiverRig == null)
                return false;

            T3ControlKind shown = activeDragKind != T3ControlKind.None ? activeDragKind : hoveredKind;
            if (shown == T3ControlKind.None)
            {
                if (hotkeyFeedbackTimer <= 0f || string.IsNullOrEmpty(hotkeyFeedbackText))
                    return false;
                text = hotkeyFeedbackText;
                centered = true;
                return true;
            }

            text = receiverRig.FormatReadout(shown, ResolveCurrentLanguage());
            if (string.IsNullOrEmpty(text))
                return false;
            if (shown == T3ControlKind.GroundPost && !receiverRig.IsGroundConnected)
                textColor = new Color(1f, 0.45f, 0.35f);
            return true;
        }

        private static Vector3 ComputeTooltipScreenPos(float width, bool centered)
        {
            if (centered)
                return new Vector3(Mathf.Clamp((Screen.width - width) * 0.5f, 8f, Screen.width - width - 8f), 84f, 0f);
            float x = Mathf.Clamp(Input.mousePosition.x + 18f, 8f, Screen.width - width - 8f);
            float y = Mathf.Clamp(Input.mousePosition.y - 36f, 8f, Screen.height - 36f);
            return new Vector3(x, y, 0f);
        }

        private static string ResolveCurrentLanguage()
        {
            ILocale loc = GetService<ILocale>();
            if (loc != null && !string.IsNullOrEmpty(loc.Language))
                return loc.Language;
            Locale concrete = GetService<Locale>();
            if (concrete != null && !string.IsNullOrEmpty(concrete.Language))
                return concrete.Language;
            return RadioLocale.GetCurrentLanguage();
        }

        private void HideTooltip()
        {
            if (tooltipCanvas?.enabled == true)
                tooltipCanvas.enabled = false;
        }

        private void EnsureTooltipUi()
        {
            if (tooltipCanvas != null)
                return;

            GameObject canvasGo = new GameObject("T3TooltipCanvas", typeof(RectTransform));
            canvasGo.transform.SetParent(transform, false);
            tooltipCanvas = canvasGo.AddComponent<Canvas>();
            tooltipCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            tooltipCanvas.sortingOrder = 500;

            GameObject boxGo = new GameObject("Box", typeof(RectTransform));
            boxGo.transform.SetParent(canvasGo.transform, false);
            tooltipBox = boxGo.GetComponent<RectTransform>();
            tooltipBox.anchorMin = Vector2.zero;
            tooltipBox.anchorMax = Vector2.zero;
            tooltipBox.pivot = Vector2.zero;
            tooltipBox.sizeDelta = new Vector2(220f, 28f);

            UnityEngine.UI.Image bg = boxGo.AddComponent<UnityEngine.UI.Image>();
            bg.color = new Color(0.06f, 0.07f, 0.08f, 0.86f);
            bg.raycastTarget = false;

            tooltipLabel = UIElementFactory.CreateLabel(boxGo.transform, "Text", "");
            tooltipLabel.fontSize = 14;
            tooltipLabel.color = new Color(1f, 0.94f, 0.78f);
            tooltipLabel.alignment = TextAnchor.MiddleLeft;
            tooltipLabel.raycastTarget = false;
            RectTransform lrt = tooltipLabel.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(10f, 2f);
            lrt.offsetMax = new Vector2(-10f, -2f);
        }

        public bool OnUserExitRequest()
        {
            return true;
        }

        internal void LeaveBeforeSaving()
        {
            if (!isSeated)
                return;

            // The game also serializes the camera and the crew's action queue.
            // Both can reference the runtime-only station and slot while seated.
            GenericCameraController controller = activeController;
            PlayableCharacter character = ResolveExitingCharacter(controller, IsStillOurExternalController(controller));
            bool exited = TryForceExitGameCamera(externalProxy, controller, character, false, false);
            if (!exited)
                throw new InvalidOperationException("[RadioNav][DF Save] Cannot release the radio station before saving.");
            ExitStationState(controller, false, true);
        }

        public void StopController(GenericCameraController controller, CameraModeDescriptor nextModeDescriptor)
        {
            ExitStationState(controller ?? activeController, false, nextModeDescriptor.Mode != CameraMode.FPP);
        }

        public void OnDisable()
        {
            CheckPendingHandoffRestoreFallback();
            ExitStationState(activeController, true, true);
        }

        public void OnDestroy()
        {
            DetachAnchorGuard();
            CheckPendingHandoffRestoreFallback();
            ExitStationState(activeController, true, true);
        }

        private void ExitStationState(GenericCameraController controller, bool fromTeardown, bool stopCharacterAction)
        {
            CacheCurrentDofTarget();
            crewVisibility?.RestoreAll();
            if (!isSeated)
            {
                if (RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(isSeated, fromTeardown, pendingHandoffRestore))
                    CompleteDeferredHandoffRestore(controller);
                activeOperator = null;
                activeController = null;
                return;
            }

            bool ownsGenericSession = IsStillOurExternalController(controller);
            PlayableCharacter character = ResolveExitingCharacter(controller, ownsGenericSession);
            if (fromTeardown)
            {
                object ownedProxy = externalProxy;
                RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                    ref isSeated,
                    () => DetachCameraTargetForTeardown(controller),
                    () => ResetSeatedStateForExit(controller, true),
                    () => TryForceExitGameCamera(ownedProxy, controller, character, true),
                    () => RadioDirectionFinderInstaller.ScheduleDeferredCameraExit(
                        ownedProxy,
                        controller,
                        character,
                        () => CompletePendingHandoffRestoreIfStillNeeded(controller)));
            }
            else
            {
                isSeated = false;
                ResetSeatedStateForExit(controller, false);
                AbortActiveCameraTween();
                if (stopCharacterAction && IsSittingAtDfAction(character))
                    TryStopCharacterAction(character);
            }

            activeOperator = null;
            activeController = null;
            if (ReferenceEquals(seatedInstance, this))
                seatedInstance = null;
        }

        private PlayableCharacter ResolveExitingCharacter(GenericCameraController controller, bool ownsGenericSession)
        {
            if (ownsGenericSession && controller != null)
            {
                PlayableCharacter ctrlChar = controller.Character;
                if (ctrlChar != null)
                    return ctrlChar;
            }
            return activeOperator;
        }

        private void ResetSeatedStateForExit(GenericCameraController controller, bool fromTeardown)
        {
            rmbLooking = false;
            hoveredKind = T3ControlKind.None;
            activeDragKind = T3ControlKind.None;
            HideTooltip();
            receiverRig?.SetCollidersEnabled(false);

            RestoreSharedCameraAndUiOnExit(controller, fromTeardown);

            if (cameraAnchor != null)
                cameraAnchor.localRotation = baseLocalRotation;
        }

        private void RestoreSharedCameraAndUiOnExit(GenericCameraController controller, bool fromTeardown)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            bool inGeneric = IsMainCameraInGenericMode(mainCam);
            bool isOurs = IsStillOurExternalController(controller);
            bool healthyTransitionAway = IsHealthyTransitionAwayFromProxy(mainCam, externalProxy);

            pendingHandoffRestore = RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(
                fromTeardown,
                inGeneric,
                isOurs,
                healthyTransitionAway);

            bool restoreSharedCamera = RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(
                fromTeardown,
                inGeneric,
                isOurs);

            if (hasRestoredFov)
            {
                if (restoreSharedCamera)
                    SetCameraFov(controller, restoredFovDeg);
                hasRestoredFov = false;
            }

            CursorManager cursorManager = GetService<CursorManager>();
            if (cursorManager != null)
            {
                if (restoreSharedCamera)
                    cursorManager.SetDefaultCursor();
                cursorManager.RemoveCursorVisibilityFlag(this);
            }

            GameUI gameUI = GetService<GameUI>();
            if (gameUI != null)
            {
                bool restoreUi = RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                    fromTeardown,
                    inGeneric,
                    isOurs,
                    gameUI.CurrentMode == GameUI.Mode.DeviceManualMode);
                if (restoreUi)
                {
                    GameUI.Mode restoreUiMode = previousUiMode;
                    TryRunCameraStep(() => RestoreGameUiMode(gameUI, restoreUiMode), "GameUI.SetMode", true);
                }
            }
        }

        private void CompletePendingHandoffRestoreIfStillNeeded(GenericCameraController controller)
        {
            if (!pendingHandoffRestore)
                return;
            CompleteDeferredHandoffRestore(controller);
        }

        private void CompleteDeferredHandoffRestore(GenericCameraController controller)
        {
            pendingHandoffRestore = false;

            GameMainCamera mainCam = ResolveMainCamera(controller);
            GenericCameraController genericCtrl = ResolveGenericController(mainCam, controller);
            if (genericCtrl != null)
            {
                if (!genericCtrl.Enabled)
                    RadioDFStopControllerPatch.CompleteAbortedGenericCleanup(genericCtrl);
            }

            if (hasRestoredFov)
            {
                SetCameraFov(controller, restoredFovDeg);
                hasRestoredFov = false;
            }

            CursorManager cursorManager = GetService<CursorManager>();
            if (cursorManager != null)
            {
                cursorManager.SetDefaultCursor();
                cursorManager.RemoveCursorVisibilityFlag(this);
            }

            GameUI gameUI = GetService<GameUI>();
            if (gameUI != null)
            {
                GameUI.Mode restoreUiMode = previousUiMode;
                TryRunCameraStep(() => RestoreGameUiMode(gameUI, restoreUiMode), "GameUI.SetMode", true);
            }
        }

        private bool ShouldExitUnexpectedly(GenericCameraController controller)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            return RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                isSeated,
                HasCameraAnchor,
                controller != null,
                IsControllerEnabled(controller),
                IsMainCameraInGenericMode(mainCam),
                IsStillOurExternalController(controller));
        }

        private static bool IsControllerEnabled(GenericCameraController controller)
        {
            if (controller == null)
                return false;
            return controller.Enabled;
        }

        private bool IsStillOurExternalController(GenericCameraController controller)
        {
            if (controller == null)
                return false;
            if (externalProxy == null)
                return false;
            return ReferenceEquals(controller.ExternalController, externalProxy);
        }

        internal static bool IsProxyOwningGenericCamera(GameMainCamera mainCam, object expectedExternalProxy)
        {
            if (mainCam == null)
                return false;
            if (expectedExternalProxy == null)
                return false;
            GenericCameraController genericCtrl = mainCam.GenericController;
            if (genericCtrl == null)
                return false;
            CameraModeDescriptor currentDesc = mainCam.CurrentModeDescriptor;
            bool inGeneric = currentDesc.Mode == CameraMode.Generic;
            object activeExt = (object)currentDesc.ExternalController ?? genericCtrl.ExternalController;
            bool isOurs = ReferenceEquals(activeExt, expectedExternalProxy);
            return RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, isOurs);
        }

        internal static bool IsHealthyTransitionAwayFromProxy(GameMainCamera mainCam, object expectedExternalProxy)
        {
            if (mainCam == null)
                return false;
            if (expectedExternalProxy == null)
                return false;
            GenericCameraController genericCtrl = mainCam.GenericController;
            bool ctrlEnabled = IsControllerEnabled(genericCtrl);
            CameraModeDescriptor targetDesc = mainCam.TransitionTargetModeDescriptor;
            bool targetIsGeneric = targetDesc.Mode == CameraMode.Generic;
            bool targetIsOurs = ReferenceEquals(targetDesc.ExternalController, expectedExternalProxy);
            return RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                mainCam.IsInTransition,
                ctrlEnabled,
                targetIsGeneric,
                targetIsOurs);
        }

        private static GameMainCamera ResolveMainCamera(GenericCameraController controller)
        {
            if (controller != null)
            {
                GameMainCamera fromCtrl = controller.MainCamera;
                if (fromCtrl != null)
                    return fromCtrl;
            }
            return GameMainCamera.Instance;
        }

        private static void RestoreGameUiMode(GameUI gameUI, GameUI.Mode mode)
        {
            if (gameUI == null)
                return;
            gameUI.SetMode(mode);
        }

        private void AbortActiveCameraTween()
        {
            if (activeCameraTween != null)
            {
                activeCameraTween.Abort();
                activeCameraTween = null;
            }
        }

        private void DetachCameraTargetForTeardown(GenericCameraController controller)
        {
            RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                AbortActiveCameraTween,
                () => TryRunCameraStep(() => SnapshotCameraPoseForDetach(controller), "MoveCameraTo(pose)", true),
                () => TryRunCameraStep(() => ClearCameraTransformTarget(controller), "MoveCameraTo(null)", true));
        }

        private void SnapshotCameraPoseForDetach(GenericCameraController controller)
        {
            if (controller == null)
                return;
            if (!IsStillOurExternalController(controller))
                return;
            Vector3 pos;
            Quaternion rot;
            ResolveSafeFallbackCameraPose(controller, out pos, out rot);
            controller.MoveCameraTo(pos, rot);
        }

        private void ResolveSafeFallbackCameraPose(GenericCameraController controller, out Vector3 pos, out Quaternion rot)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            if (mainCam != null)
            {
                Transform camTr = mainCam.transform;
                pos = camTr.position;
                rot = camTr.rotation;
                if (RadioDFPoseMath.IsFinitePose(pos.x, pos.y, pos.z, rot.x, rot.y, rot.z, rot.w))
                    return;
            }

            if (this.IsNotNull())
            {
                pos = transform.position;
                rot = transform.rotation;
                if (RadioDFPoseMath.IsFinitePose(pos.x, pos.y, pos.z, rot.x, rot.y, rot.z, rot.w))
                    return;
            }

            pos = Vector3.zero;
            rot = Quaternion.identity;
        }

        private void ClearCameraTransformTarget(GenericCameraController controller)
        {
            if (controller == null)
                return;
            if (!IsStillOurExternalController(controller))
                return;
            controller.MoveCameraTo((Transform)null);
        }

        private void CacheCurrentDofTarget()
        {
            if (this.IsNotNull())
                lastValidDofTarget = DOFTarget;
        }

        internal static bool TryForceExitGameCamera(
            object expectedExternalProxy,
            GenericCameraController controller,
            PlayableCharacter character,
            bool logDeferredWarning = true,
            bool allowYieldToTransition = true)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            GenericCameraController genericCtrl = ResolveGenericController(mainCam, controller);
            bool ownsGeneric = IsProxyOwningGenericCamera(mainCam, expectedExternalProxy);
            bool ctrlEnabled = IsControllerEnabled(genericCtrl);
            bool needPostReplayFppDescriptors = ownsGeneric
                && !ctrlEnabled
                && RadioDFStopControllerPatch.ShouldRestoreEnteredFromMapFppDescriptors(genericCtrl);
            if (ownsGeneric && !ctrlEnabled)
                RadioDFStopControllerPatch.CompleteAbortedGenericCleanup(genericCtrl);

            bool healthyTransitionAway = allowYieldToTransition
                && ownsGeneric
                && IsHealthyTransitionAwayFromProxy(mainCam, expectedExternalProxy);
            bool canRestoreDisplay = ownsGeneric && ctrlEnabled;
            bool hasChar = character != null;

            bool exited = RadioDFStationExitPolicy.ForceExitOrYieldToTransition(
                healthyTransitionAway,
                canRestoreDisplay,
                () => TryRunCameraStep(() => RestoreDisplayCharacter(genericCtrl), "DisplayCharacter", logDeferredWarning),
                () => IsProxyOwningGenericCamera(mainCam, expectedExternalProxy),
                hasChar,
                () => TryRunCameraStep(() => TryReplayPendingTargetMode(mainCam, expectedExternalProxy), "ReplayPendingTargetMode", logDeferredWarning),
                () => TryRunCameraStep(() => TrySetFppMode(mainCam, character), "SetFPPController", logDeferredWarning),
                () => TryRunCameraStep(() => TrySetSectionViewMode(mainCam), "SetMode(SectionView)", logDeferredWarning),
                () => TryRunCameraStep(() => TrySetFallbackDescriptor(mainCam), "SetMode(Fallback)", logDeferredWarning),
                () => TryRunCameraStep(() => TrySetFreeFlyMode(mainCam), "SetMode(FreeFly)", logDeferredWarning),
                () => IsSittingAtDfAction(character),
                () => TryRunCameraStep(() => TryStopCharacterAction(character), "StopCurrentAction", logDeferredWarning));

            RadioDFStationExitPolicy.ApplyPostExitDescriptorsIfNeeded(
                exited,
                needPostReplayFppDescriptors,
                () => TryRunCameraStep(
                    () => RadioDFStopControllerPatch.ApplyEnteredFromMapFppDescriptors(mainCam),
                    "EnteredFromMapDescriptors",
                    logDeferredWarning));

            if (!exited && logDeferredWarning && !healthyTransitionAway)
                Debug.LogWarning("[RadioNav][DF] Camera remained in Generic mode during teardown; scheduled deferred exit retry.");
            return exited;
        }

        private static void TryReplayPendingTargetMode(GameMainCamera mainCam, object expectedExternalProxy)
        {
            if (mainCam == null)
                return;

            CameraModeDescriptor targetDesc = mainCam.TransitionTargetModeDescriptor;
            bool validTarget = IsValidReplayTargetDescriptor(targetDesc, expectedExternalProxy);
            bool targetIsGeneric = targetDesc.Mode == CameraMode.Generic;
            bool targetIsOurs = ReferenceEquals(targetDesc.ExternalController, expectedExternalProxy);
            if (!RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(
                    mainCam.IsInTransition, validTarget, targetIsGeneric, targetIsOurs))
            {
                return;
            }

            if (targetDesc.Mode == CameraMode.FPP)
            {
                bool stopCurrentAction = RadioDFStopControllerPatch.ReadPendingFppStopCurrentActionFlag(mainCam);
                mainCam.SetFPPController(targetDesc.Character, CameraTransitionType.Instant, stopCurrentAction);
                return;
            }

            mainCam.SetMode(targetDesc, CameraTransitionType.Instant);
        }

        private static bool IsValidReplayTargetDescriptor(CameraModeDescriptor targetDesc, object expectedExternalProxy)
        {
            switch (targetDesc.Mode)
            {
                case CameraMode.Map:
                case CameraMode.SectionView:
                case CameraMode.FreeFly:
                case CameraMode.Dialogue:
                case CameraMode.FPP:
                case CameraMode.TPP:
                    return true;
                case CameraMode.Generic:
                    return IsValidForeignGenericTarget(targetDesc, expectedExternalProxy);
                default:
                    return false;
            }
        }

        private static bool IsValidForeignGenericTarget(CameraModeDescriptor targetDesc, object expectedExternalProxy)
        {
            if (targetDesc.ExternalController == null || targetDesc.Character == null)
                return false;
            return !ReferenceEquals(targetDesc.ExternalController, expectedExternalProxy);
        }

        private static void TryRunCameraStep(Action step, string stepName, bool logAlways)
        {
            try
            {
                step?.Invoke();
            }
            catch (Exception ex)
            {
                if (logAlways || WarnOnce.ShouldLog("RadioDirectionFinderController.ExitStep." + stepName))
                    Debug.LogWarning("[RadioNav][DF] " + stepName + " failed during exit: " + ex.Message);
            }
        }

        private static void RestoreDisplayCharacter(GenericCameraController controller)
        {
            if (controller == null)
                return;
            if (controller.Enabled)
                controller.DisplayCharacter = true;
        }

        private static bool IsMainCameraInGenericMode(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return false;
            return mainCam.CurrentMode == CameraMode.Generic;
        }

        private static void TrySetFppMode(GameMainCamera mainCam, PlayableCharacter character)
        {
            if (mainCam == null || character == null)
                return;
            mainCam.SetFPPController(character, CameraTransitionType.Instant, true);
        }

        private static void TrySetSectionViewMode(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return;
            mainCam.SetMode(CameraMode.SectionView, CameraTransitionType.Instant);
        }

        private static void TrySetFallbackDescriptor(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return;
            CameraModeDescriptor fb = mainCam.FallbackModeDescriptor;
            if (fb.Mode != CameraMode.Generic)
                mainCam.SetMode(fb, CameraTransitionType.Instant);
        }

        private static void TrySetFreeFlyMode(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return;
            if (mainCam.CurrentMode == CameraMode.Generic)
                mainCam.SetMode(CameraMode.FreeFly, CameraTransitionType.Instant);
        }

        private static bool IsSittingAtDfAction(PlayableCharacter character)
        {
            if (character == null)
                return false;
            return character.Action is SitAtDirectionFinderAction;
        }

        private static void TryStopCharacterAction(PlayableCharacter character)
        {
            if (character == null)
                return;
            character.StopCurrentAction();
        }

        private void EnsureCrewVisibility()
        {
            if (crewVisibility != null)
                return;
            crewVisibility = new RadioDFCrewVisibility<PlayableCharacter, Renderer>(
                IsCharacterAlive,
                IsRendererAlive,
                CollectCharacterRenderers,
                GetRendererEnabled,
                SetRendererEnabled,
                SubscribeCharacterRenderers,
                UnsubscribeCharacterRenderers);
        }

        private void RefreshObstructingCrew()
        {
            if (cameraAnchor == null)
                return;

            EnsureCrewVisibility();
            Vector3 camPos = cameraAnchor.position;
            Transform radioRoom = cameraAnchor.parent;
            crewVisibility.Prune(activeOperator, ch => IsCrewObstructing(ch, camPos, radioRoom, true));

            PlayerCrew crew = GetService<PlayerCrew>();
            PlayableCharacter[] chars = crew?.Characters;
            if (!crew.IsNotNull() || chars == null)
                return;

            HideNewlyObstructingCrew(chars, camPos, radioRoom);
        }

        private void HideNewlyObstructingCrew(PlayableCharacter[] chars, Vector3 camPos, Transform radioRoom)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                PlayableCharacter ch = chars[i];
                if (!ch.IsNotNull()
                    || ReferenceEquals(ch, activeOperator)
                    || crewVisibility.IsHidden(ch)
                    || !IsCrewObstructing(ch, camPos, radioRoom, false))
                    continue;

                crewVisibility.HideCharacter(ch);
            }
        }

        private static bool IsCrewObstructing(
            PlayableCharacter ch,
            Vector3 camPos,
            Transform radioRoom,
            bool currentlyHidden)
        {
            InteractableSlot slot = ch.InteractableSlot;
            bool occupiesRadioSlot = slot.IsNotNull() && radioRoom != null && slot.transform.IsChildOf(radioRoom);
            Vector3 charPos = ch.transform.position;
            return RadioDFPoseMath.ShouldHideObstructingCrew(
                camPos.x, camPos.y, camPos.z,
                charPos.x, charPos.y, charPos.z,
                occupiesRadioSlot, currentlyHidden);
        }

        private void OnHiddenCharacterRenderersChanged(Character changed)
        {
            if (changed is PlayableCharacter pc && pc.IsNotNull())
                crewVisibility?.HandleRenderersChanged(pc);
        }

        private static bool IsCharacterAlive(PlayableCharacter ch)
        {
            return ch.IsNotNull();
        }

        private static bool IsRendererAlive(Renderer r)
        {
            return r.IsNotNull();
        }

        private static void CollectCharacterRenderers(PlayableCharacter ch, List<Renderer> buffer)
        {
            ch.GetComponentsInChildren(true, buffer);
        }

        private static bool GetRendererEnabled(Renderer r)
        {
            return r.enabled;
        }

        private static void SetRendererEnabled(Renderer r, bool enabledState)
        {
            r.enabled = enabledState;
        }

        private void SubscribeCharacterRenderers(PlayableCharacter ch)
        {
            ch.RenderersChanged -= OnHiddenCharacterRenderersChanged;
            ch.RenderersChanged += OnHiddenCharacterRenderersChanged;
        }

        private void UnsubscribeCharacterRenderers(PlayableCharacter ch)
        {
            ch.RenderersChanged -= OnHiddenCharacterRenderersChanged;
        }

        private void EnsureLookAxes()
        {
            if (horizontalLookAxis == null)
                horizontalLookAxis = new ResourceLink<InputAxis>("Inputs/Horizontal Look");
            if (verticalLookAxis == null)
                verticalLookAxis = new ResourceLink<InputAxis>("Inputs/Vertical Look");
        }

        private static bool CanLookAround(GenericCameraController controller)
        {
            if (controller.IsFullInterfaceVisible)
                return false;

            GameInput gameInput = GetService<GameInput>();
            if (gameInput != null)
            {
                if (gameInput.HasActiveBlockades())
                    return false;
            }

            CursorManager cursorManager = GetService<CursorManager>();
            if (cursorManager != null)
            {
                if (!cursorManager.CursorHidden)
                    return false;
            }

            return true;
        }

        private static T GetService<T>() where T : class
        {
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<T>() : null;
        }

        private static float ReadAxisValue(ResourceLink<InputAxis> axisLink)
        {
            if (axisLink == null)
                return 0f;
            InputAxis asset = axisLink.Asset;
            return asset != null ? asset.Value : 0f;
        }

        private static float GetLookSensitivity()
        {
            UserSettings userSettings = GetService<UserSettings>();
            if (userSettings == null)
                return 1f;
            ControlSettings settings = userSettings.ControlSettings;
            if (settings == null)
                return 1f;
            return settings.cameraLookSensitivity;
        }

        private static bool GetInvertMouse()
        {
            UserSettings userSettings = GetService<UserSettings>();
            if (userSettings == null)
                return false;
            ControlSettings settings = userSettings.ControlSettings;
            if (settings == null)
                return false;
            return settings.invertMouse;
        }

        private static object CreateExternalProxy(RadioDirectionFinderController controller)
        {
            Type type = EnsureProxyType();
            return type != null ? System.Activator.CreateInstance(type, new object[] { controller }) : null;
        }

        private static Type EnsureProxyType()
        {
            if (proxyBuildAttempted)
                return proxyType;
            proxyBuildAttempted = true;

            Type ifaceType = typeof(MainCamera).Assembly.GetType(ExternalInterfaceName, false);
            if (ifaceType == null)
                return null;

            string suffix = Guid.NewGuid().ToString("N");
            AssemblyBuilder asm = AppDomain.CurrentDomain.DefineDynamicAssembly(
                new AssemblyName("RadioDFProxyAsm_" + suffix), AssemblyBuilderAccess.Run);
            ModuleBuilder mod = asm.DefineDynamicModule("RadioDFProxyMod");
            TypeBuilder tb = mod.DefineType(
                "RadioDFExternalProxy_" + suffix,
                TypeAttributes.Public | TypeAttributes.Sealed,
                typeof(object),
                new Type[] { ifaceType });

            FieldBuilder targetField = tb.DefineField(
                "target",
                typeof(RadioDirectionFinderController),
                FieldAttributes.Private | FieldAttributes.InitOnly);

            EmitConstructor(tb, targetField);
            EmitInterfaceMethods(tb, ifaceType, targetField);
            proxyType = tb.CreateType();
            return proxyType;
        }

        private static void EmitConstructor(TypeBuilder tb, FieldBuilder targetField)
        {
            ConstructorBuilder ctor = tb.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new Type[] { typeof(RadioDirectionFinderController) });
            ConstructorInfo objCtor = typeof(object).GetConstructor(Type.EmptyTypes);

            ILGenerator il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            if (objCtor != null)
                il.Emit(OpCodes.Call, objCtor);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, targetField);
            il.Emit(OpCodes.Ret);
        }

        private static void EmitInterfaceMethods(TypeBuilder tb, Type ifaceType, FieldBuilder targetField)
        {
            MethodInfo[] own = ifaceType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < own.Length; i++)
                EmitMethodForwarder(tb, own[i], targetField);

            Type[] parents = ifaceType.GetInterfaces();
            for (int i = 0; i < parents.Length; i++)
            {
                MethodInfo[] parentMethods = parents[i].GetMethods(BindingFlags.Public | BindingFlags.Instance);
                for (int j = 0; j < parentMethods.Length; j++)
                    EmitMethodForwarder(tb, parentMethods[j], targetField);
            }
        }

        private static void EmitMethodForwarder(TypeBuilder tb, MethodInfo ifaceMethod, FieldBuilder targetField)
        {
            const MethodAttributes attrs =
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot | MethodAttributes.HideBySig;
            MethodBuilder mb = tb.DefineMethod(ifaceMethod.Name, attrs);
            GenericTypeParameterBuilder[] genParams = DefineGenericArgsIfNeeded(mb, ifaceMethod);

            ParameterInfo[] pars = ifaceMethod.GetParameters();
            Type[] paramTypes = new Type[pars.Length];
            for (int i = 0; i < pars.Length; i++)
                paramTypes[i] = SubstituteGenericArgs(pars[i].ParameterType, genParams);

            Type returnType = SubstituteGenericArgs(ifaceMethod.ReturnType, genParams);
            mb.SetReturnType(returnType);
            mb.SetParameters(paramTypes);

            ILGenerator il = mb.GetILGenerator();
            if (ifaceMethod.Name == "get_PostProcessingProfile" || genParams != null)
            {
                EmitDefaultReturn(il, returnType);
                tb.DefineMethodOverride(mb, ifaceMethod);
                return;
            }

            MethodInfo impl = typeof(RadioDirectionFinderController).GetMethod(
                ifaceMethod.Name, BindingFlags.Public | BindingFlags.Instance, null, paramTypes, null);

            if (impl != null)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, targetField);
                for (int i = 0; i < paramTypes.Length; i++)
                    EmitLdarg(il, i + 1);
                il.Emit(OpCodes.Callvirt, impl);
                il.Emit(OpCodes.Ret);
            }
            else
            {
                EmitDefaultReturn(il, returnType);
            }

            tb.DefineMethodOverride(mb, ifaceMethod);
        }

        private static GenericTypeParameterBuilder[] DefineGenericArgsIfNeeded(MethodBuilder mb, MethodInfo ifaceMethod)
        {
            if (!ifaceMethod.IsGenericMethodDefinition)
                return null;
            Type[] origArgs = ifaceMethod.GetGenericArguments();
            string[] names = new string[origArgs.Length];
            for (int i = 0; i < origArgs.Length; i++)
                names[i] = origArgs[i].Name;
            return mb.DefineGenericParameters(names);
        }

        private static Type SubstituteGenericArgs(Type type, GenericTypeParameterBuilder[] genParams)
        {
            if (genParams == null)
                return type;
            if (type.IsGenericParameter)
                return genParams[type.GenericParameterPosition];
            if (type.IsArray)
                return SubstituteGenericArgs(type.GetElementType(), genParams).MakeArrayType();
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                Type[] args = type.GetGenericArguments();
                for (int i = 0; i < args.Length; i++)
                    args[i] = SubstituteGenericArgs(args[i], genParams);
                return type.GetGenericTypeDefinition().MakeGenericType(args);
            }
            return type;
        }

        private static void EmitLdarg(ILGenerator il, int index)
        {
            if (index == 1)
                il.Emit(OpCodes.Ldarg_1);
            else if (index == 2)
                il.Emit(OpCodes.Ldarg_2);
            else if (index == 3)
                il.Emit(OpCodes.Ldarg_3);
            else
                il.Emit(OpCodes.Ldarg_S, (byte)index);
        }

        private static void EmitDefaultReturn(ILGenerator il, Type returnType)
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ret);
                return;
            }
            if (returnType == typeof(bool))
            {
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                return;
            }
            LocalBuilder loc = il.DeclareLocal(returnType);
            il.Emit(OpCodes.Ldloca, loc);
            il.Emit(OpCodes.Initobj, returnType);
            il.Emit(OpCodes.Ldloc, loc);
            il.Emit(OpCodes.Ret);
        }

        public static string ProbeAimAtStool()
        {
            RadioDirectionFinderController ctrl = FindObjectOfType<RadioDirectionFinderController>();
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null)
                return "missing-controller-or-cam";
            if (cam.FPPController == null)
                return "missing-fpp";

            PlayableCharacter ch = cam.FPPController.Character;
            if (ch == null)
                return "no-fpp-character";

            Vector3 stoolWorld = ctrl.transform.position + new Vector3(0f, 0.42f, 0f);
            Vector3 toChar = ch.transform.position - ctrl.transform.position;
            toChar.y = 0f;
            if (toChar.sqrMagnitude < 0.45f)
            {
                Vector3 backSpot = ctrl.transform.position + new Vector3(-0.35f, 0f, 0.55f);
                NavMeshNavigator nav = ch.Navigator;
                if (nav.IsNotNull())
                    nav.Warp(backSpot, LayerLookupMode.Auto);
                ch.transform.position = backSpot;
            }

            Vector3 headPos = ch.transform.position + new Vector3(0f, 1.48f, 0f);
            Vector3 localDir = ch.transform.InverseTransformDirection((stoolWorld - headPos).normalized);
            float yaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 65f);

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo fx = typeof(FPPCameraController).GetField("fppX", flags);
            FieldInfo fy = typeof(FPPCameraController).GetField("fppY", flags);
            fx?.SetValue(cam.FPPController, yaw);
            fy?.SetValue(cam.FPPController, pitch);

            RaycastSelectable sel = ctrl.GetComponent<RaycastSelectable>();
            RaycastSelectable hov = RaycastSelectable.hoveredSelectable;
            string hovered = hov != null ? hov.name : "null";
            return string.Format("aimed yaw={0:F1} pitch={1:F1} sel={2} hovered={3}", yaw, pitch, sel != null, hovered);
        }

        public static string ProbeEnterStation()
        {
            try
            {
                RadioDirectionFinderActivator activator = FindObjectOfType<RadioDirectionFinderActivator>();
                GameMainCamera cam = GameMainCamera.Instance;
                if (activator == null || cam == null)
                    return "missing-activator-or-cam";
                if (cam.FPPController == null)
                    return "missing-fpp";

                PlayableCharacter ch = cam.FPPController.Character;
                if (ch == null)
                    return "no-character";

                var template = new SitAtDirectionFinderAction(activator);
                ActionStateData state = template.GetState(activator, ch, false, true, default(ActionContext));
                if (state.ActionState != ActionState.Enabled)
                    return "state=" + state.ActionState;

                CharacterAction instance = template.Duplicate(activator);
                instance.IsDirectPlayerOrder = true;
                instance.AddCharacter(ch);
                if (instance.Stage != CharacterActionStage.Completed && ch.ActionQueue != null)
                    ch.ActionQueue.ResetAndAddPreStarted(instance);
                UBOAT.Game.Core.AI.AIBehaviour topBehaviour = ch.Ai?.GetActiveBehaviour<UBOAT.Game.Core.AI.AIBehaviour>();
                string topAct = topBehaviour != null ? topBehaviour.GetType().Name : "none";
                return string.Format(
                    "entered cam={0} prev={1} targ={2} int={3} slot={4} res={5} act={6} topAi={7}",
                    cam.CurrentMode, cam.PreviousMode, cam.TransitionTargetMode,
                    ch.IsInteracting,
                    ch.InteractableSlot != null ? ch.InteractableSlot.name : "null",
                    ch.ReservedSlot != null ? ch.ReservedSlot.name : "null",
                    ch.Action != null ? ch.Action.GetType().Name : "null",
                    topAct);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return "EX:" + ex.GetType().Name + ":" + ex.Message;
            }
        }

        public static string ProbeLookDelta(float deltaYaw, float deltaPitch)
        {
            RadioDirectionFinderController ctrl = FindObjectOfType<RadioDirectionFinderController>();
            if (ctrl == null)
                return "missing-controller";
            if (ctrl.cameraAnchor == null)
                return "missing-anchor";

            RadioDFPoseMath.StepLookAngles(
                ctrl.yawDeg, ctrl.pitchDeg, deltaYaw, deltaPitch, 1f, false, out ctrl.yawDeg, out ctrl.pitchDeg);
            ctrl.cameraAnchor.localRotation = ctrl.baseLocalRotation * Quaternion.Euler(ctrl.pitchDeg, ctrl.yawDeg, 0f);
            return string.Format("yaw={0:F1} pitch={1:F1}", ctrl.yawDeg, ctrl.pitchDeg);
        }

        public static string ProbeRequestExit()
        {
            RadioDirectionFinderController ctrl = FindObjectOfType<RadioDirectionFinderController>();
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null)
                return "missing-controller-or-cam";
            if (cam.GenericController == null)
                return "not-in-generic";

            ctrl.OnUserExitRequest();

            PlayableCharacter ch = cam.GenericController.Character;
            cam.SetFPPController(ch, CameraTransitionType.FadeInOut, true);
            return "exited";
        }

    }
}
