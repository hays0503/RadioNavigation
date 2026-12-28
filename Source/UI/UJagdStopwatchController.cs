using System;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Rendering;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Selectables;
using UBOAT.Game.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Controls the handheld 3D U-Jagd-Stoppuhr in FPP mode.
    /// Toggle: Shift + Open Chronometer Tool (default F7).
    /// While held: LMB = Start/Stop, RMB = Reset.
    /// </summary>
    [DefaultExecutionOrder(5000)]
    public sealed class UJagdStopwatchController : MonoBehaviour
    {
        private const string RunnerName = "RadioNav_UJagdStopwatch";
        private const string ChronometerAxisPath = "Inputs/Open Chronometer Tool";
        private static readonly KeyCode[] FallbackToggleKeys = { KeyCode.F7 };

        internal static UJagdStopwatchController Instance { get; private set; }

        private readonly UJagdStopwatchState state = new UJagdStopwatchState();
        private readonly HeldKeyEdge toggleEdge = new HeldKeyEdge();
        private readonly HeldKeyEdge lmbEdge = new HeldKeyEdge();
        private readonly HeldKeyEdge rmbEdge = new HeldKeyEdge();
        private UJagdStopwatchActor actor;

        private ResourceManager resourceManager;
        private Resource<InputAxis> chronometerResource;
        private GameInput gameInput;
        private GameTime gameTime;
        private CursorManager cursorManager;
        private SelectablesRaycaster worldRaycaster;
        private IInteractionUI interactionUi;
        private PlayerShipInteriorLighting interiorLighting;
        private MainCamera cachedMain;
        private Camera cachedInteriorCam;

        private bool isHeld;
        private bool worldSuppressed;

        internal static void ResetForReload()
        {
            if (Instance != null)
                Instance.SuspendInternal();
            Instance = null;
        }

        internal static void EnsureRunning()
        {
            if (Instance != null)
                return;
            GameObject existing = GameObject.Find(RunnerName);
            if (existing != null)
            {
                UJagdStopwatchController found = existing.GetComponent<UJagdStopwatchController>();
                if (found != null)
                {
                    Instance = found;
                    return;
                }
                existing.SetActive(false);
                Object.Destroy(existing);
            }

            GameObject go = new GameObject(RunnerName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            Instance = go.AddComponent<UJagdStopwatchController>();
            Object.DontDestroyOnLoad(go);
            Debug.Log("[RadioNav][UJagd] controller ready (Shift+Chronometer key, LMB start/stop, RMB reset)");
        }

        internal static void SuspendActiveForOtherTool()
        {
            if (Instance != null)
                Instance.SuspendInternal();
        }

        public void Awake()
        {
            Instance = this;
            ResolveServices();
            ResolveChronometerKeys();
        }

        public void OnEnable()
        {
            toggleEdge.Synchronize(AnyToggleKeyDown());
            lmbEdge.Synchronize(Input.GetMouseButton(0));
            rmbEdge.Synchronize(Input.GetMouseButton(1));
        }

        public void Update()
        {
            EnsureServices();
            double gameDt = ComputeGameDeltaSeconds();
            state.Step(gameDt, Time.unscaledDeltaTime);

            bool togglePressed = toggleEdge.Advance(AnyToggleKeyDown());
            bool lmbPressed = lmbEdge.Advance(Input.GetMouseButton(0));
            bool rmbPressed = rmbEdge.Advance(Input.GetMouseButton(1));

            if (togglePressed && ShiftHeld())
            {
                HandleToggle();
                return;
            }

            if (!isHeld)
                return;

            if (!CanStayHeld())
            {
                SuspendInternal();
                return;
            }

            HandleHeldMouse(lmbPressed, rmbPressed);
        }

        public void LateUpdate()
        {
            if (actor == null || !actor.NeedsUpdate)
                return;
            if (!IsFppMode())
            {
                SuspendInternal();
                return;
            }

            Camera viewCam = ResolveActiveViewCamera();
            if (viewCam == null)
            {
                SuspendInternal();
                return;
            }

            bool isInside = cachedMain != null && cachedMain.IsInsideBoat;
            double sunZenith = SkyVisibilityResolver.GetSunZenithDeg();
            int lightSet = interiorLighting != null ? (int)interiorLighting.DominantPreset : 0;

            try
            {
                actor.Tick(viewCam, state, Time.unscaledDeltaTime, isInside, sunZenith, lightSet);
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][UJagd] pose suspended: " + ex.Message);
                SuspendInternal();
            }
        }

        public void OnApplicationFocus(bool focused)
        {
            if (!focused)
                SuspendInternal();
        }

        public void OnDisable()
        {
            SuspendInternal();
        }

        public void OnDestroy()
        {
            SuspendInternal();
            if (chronometerResource.Valid)
                chronometerResource.Free();
            if (actor != null)
            {
                actor.Destroy();
                actor = null;
            }
            if (Instance == this)
                Instance = null;
        }

        private void HandleToggle()
        {
            if (HasForeignBlockades())
                return;
            if (isHeld)
                Stow();
            else
                Take();
        }

        private void HandleHeldMouse(bool lmbPressed, bool rmbPressed)
        {
            bool canOperate = cursorManager != null ? cursorManager.CursorHidden : !OverGameUi();
            if (!canOperate || actor == null || !actor.CanClick)
                return;

            if (lmbPressed)
            {
                bool running = state.ToggleStartStop();
                actor.TriggerClick(false);
                Debug.Log("[RadioNav][UJagd] " + (running ? "start" : "stop") + " t=" + state.ElapsedSeconds.ToString("F2"));
            }
            else if (rmbPressed)
            {
                state.TriggerReset();
                actor.TriggerClick(true);
                Debug.Log("[RadioNav][UJagd] reset");
            }
        }

        private void Take()
        {
            if (!IsFppMode() || !UJagdStopwatchActor.Installed)
            {
                if (!UJagdStopwatchActor.Installed)
                    Debug.LogWarning("[RadioNav][UJagd] bundle missing: UJagd/ujagd_stoppuhr");
                return;
            }

            if (KMWristwatchController.LowerBeforeOtherTool(Take))
                return;
            if (SextantController.Instance != null)
                SextantController.Instance.StowHandheldForOtherTool();
            if (!IsInteractionUiDead())
                interactionUi.Close();

            try
            {
                if (actor == null)
                    actor = new UJagdStopwatchActor();
                actor.Take();
                isHeld = true;
                SetWorldPointerSuppressed(true);
                Debug.Log("[RadioNav][UJagd] taken");
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][UJagd] cannot take: " + ex.Message);
                if (actor != null)
                {
                    actor.Destroy();
                    actor = null;
                }
                isHeld = false;
                SetWorldPointerSuppressed(false);
            }
        }

        private void Stow()
        {
            isHeld = false;
            SetWorldPointerSuppressed(false);
            if (actor != null)
                actor.Stow();
            Debug.Log("[RadioNav][UJagd] stowed");
        }

        private void SuspendInternal()
        {
            isHeld = false;
            SetWorldPointerSuppressed(false);
            if (actor != null)
                actor.Suspend();
        }

        private void SetWorldPointerSuppressed(bool suppress)
        {
            if (suppress)
            {
                if (worldRaycaster != null && worldRaycaster.enabled)
                {
                    worldRaycaster.enabled = false;
                    worldSuppressed = true;
                }
                return;
            }

            if (!worldSuppressed)
                return;
            worldSuppressed = false;
            if (worldRaycaster != null)
                worldRaycaster.enabled = true;
        }

        private double ComputeGameDeltaSeconds()
        {
            if (gameTime == null || gameTime.Paused)
                return 0.0;
            return Time.deltaTime * gameTime.ArtificialTimeScale;
        }

        private bool CanStayHeld()
        {
            return Application.isFocused && IsFppMode() && !HasForeignBlockades();
        }

        private bool IsFppMode()
        {
            if (cachedMain == null)
                cachedMain = MainCamera.Instance;
            return cachedMain != null && cachedMain.CurrentMode == CameraMode.FPP;
        }

        private Camera ResolveActiveViewCamera()
        {
            Camera exterior;
            if (!CameraResolver.TryResolve(out exterior))
                return null;
            MainCamera liveMain = MainCamera.Instance;
            if (liveMain != cachedMain)
                OnMainCameraChanged(liveMain);
            if (cachedMain == null || !cachedMain.IsInsideBoat)
                return exterior;
            if (cachedInteriorCam == null)
            {
                InteriorCamera interior = cachedMain.InteriorCamera;
                cachedInteriorCam = interior != null ? interior.Camera : null;
            }
            return cachedInteriorCam;
        }

        private void EnsureServices()
        {
            MainCamera liveMain = MainCamera.Instance;
            if (liveMain != cachedMain)
                OnMainCameraChanged(liveMain);
            if (NeedsServiceResolve())
                ResolveServices();
            if (!chronometerResource.Valid && resourceManager != null)
                ResolveChronometerKeys();
        }

        private bool NeedsServiceResolve()
        {
            return gameInput == null || gameTime == null || resourceManager == null
                || worldRaycaster == null || cursorManager == null
                || interiorLighting == null || IsInteractionUiDead();
        }

        private void OnMainCameraChanged(MainCamera liveMain)
        {
            if (isHeld)
                SuspendInternal();
            cachedMain = liveMain;
            cachedInteriorCam = null;
            worldRaycaster = null;
            interiorLighting = null;
            interactionUi = null;
            worldSuppressed = false;
        }

        private bool IsInteractionUiDead()
        {
            return interactionUi == null || (interactionUi as Object) == null;
        }

        private void ResolveServices()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            if (framework == null)
                return;
            if (resourceManager == null)
                resourceManager = framework.GetInstance<ResourceManager>();
            if (gameInput == null)
                gameInput = framework.GetInstance<GameInput>();
            if (gameTime == null)
                gameTime = framework.GetInstance<GameTime>();
            if (cursorManager == null)
                cursorManager = framework.GetInstance<CursorManager>();
            if (worldRaycaster == null)
                worldRaycaster = framework.GetInstance<SelectablesRaycaster>();
            if (IsInteractionUiDead())
                interactionUi = framework.GetInstance<IInteractionUI>();
            if (interiorLighting == null)
                interiorLighting = framework.GetInstance<PlayerShipInteriorLighting>();
            if (cachedMain == null)
                cachedMain = MainCamera.Instance;
        }

        private void ResolveChronometerKeys()
        {
            if (resourceManager != null && !chronometerResource.Valid)
            {
                chronometerResource = resourceManager.RetrieveAsset<InputAxis>(ChronometerAxisPath, this);
            }
        }

        private bool AnyToggleKeyDown()
        {
            InputAxis axis = chronometerResource.Valid ? chronometerResource.Asset : null;
            KeyCode[] keys = axis != null && axis.PositiveKeys != null && axis.PositiveKeys.Length > 0
                ? axis.PositiveKeys
                : FallbackToggleKeys;
            for (int i = 0; i < keys.Length; i++)
            {
                if (Input.GetKey(keys[i]))
                    return true;
            }
            return false;
        }

        private bool HasForeignBlockades()
        {
            if (gameInput != null && gameInput.HasActiveBlockades())
                return true;
            EventSystem events = EventSystem.current;
            GameObject selected = events != null ? events.currentSelectedGameObject : null;
            if (selected == null)
                return false;
            InputField legacy = selected.GetComponent<InputField>();
            if (legacy != null && legacy.isFocused)
                return true;
            TMPro.TMP_InputField tmp = selected.GetComponent<TMPro.TMP_InputField>();
            return tmp != null && tmp.isFocused;
        }

        private static bool OverGameUi()
        {
            EventSystem events = EventSystem.current;
            if (events == null)
                return false;
            GameInputModule module = events.currentInputModule as GameInputModule;
            return module != null ? module.IsPointerOverGUI() : events.IsPointerOverGameObject();
        }

        private static bool ShiftHeld()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }
    }
}
