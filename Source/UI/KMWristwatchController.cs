using System;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Rendering;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Controls the left-wrist K.M. Geering wristwatch in FPP mode.
    /// Toggle: plain Open Chronometer Tool (default F7) without Shift.
    /// Shift+F7 remains assigned to U-Jagd-Stoppuhr; outside FPP plain F7 remains vanilla chronometer.
    /// </summary>
    [DefaultExecutionOrder(5000)]
    public sealed class KMWristwatchController : MonoBehaviour
    {
        private const string RunnerName = "RadioNav_KMWristwatch";
        private const string ChronometerAxisPath = "Inputs/Open Chronometer Tool";
        private static readonly KeyCode[] FallbackToggleKeys = { KeyCode.F7 };

        internal static KMWristwatchController Instance { get; private set; }

        private readonly HeldKeyEdge toggleEdge = new HeldKeyEdge();
        private readonly KMWatchWalkAutoStow walkAutoStow = new KMWatchWalkAutoStow();
        private KMWristwatchActor actor;

        private ResourceManager resourceManager;
        private Resource<InputAxis> chronometerResource;
        private GameInput gameInput;
        private GameTime gameTime;
        private IInteractionUI interactionUi;
        private PlayerShipInteriorLighting interiorLighting;
        private MainCamera cachedMain;
        private Camera cachedInteriorCam;

        private bool isHeld;
        private bool inspectZoomHeld;
        private Action pendingTool;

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
                KMWristwatchController found = existing.GetComponent<KMWristwatchController>();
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
            Instance = go.AddComponent<KMWristwatchController>();
            Object.DontDestroyOnLoad(go);
            Debug.Log("[RadioNav][KMWatch] controller ready (F7 in FPP raises left arm & pulls back sleeve)");
        }

        internal static bool ShouldInterceptChronometerKey()
        {
            if (Instance == null)
                return false;
            return Instance.IsFppMode() && KMWristwatchActor.Installed && !Instance.HasForeignBlockades();
        }

        /// <summary>
        /// Lowers a raised wristwatch arm before another handheld tool is drawn. Returns true when the arm is
        /// still on screen: the watch then plays its stow clip and runs <paramref name="takeTool"/> once it is down.
        /// </summary>
        internal static bool LowerBeforeOtherTool(Action takeTool)
        {
            if (Instance == null || Instance.actor == null || !Instance.actor.NeedsUpdate)
                return false;
            if (Instance.isHeld)
                Instance.Stow("other tool");
            Instance.pendingTool = takeTool;
            return true;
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
        }

        public void Update()
        {
            EnsureServices();
            bool togglePressed = toggleEdge.Advance(AnyToggleKeyDown());
            if (togglePressed && !ShiftHeld())
            {
                HandleToggle();
                return;
            }

            EnforceHeldGuards();
            PollWalkAutoStow();
            inspectZoomHeld = isHeld && actor != null && actor.IsHolding && Input.GetMouseButton(1) && !OverGameUi();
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
            DateTime displayTime = gameTime != null ? gameTime.LocalDateTime : DateTime.Now;

            try
            {
                actor.Tick(viewCam, displayTime, Time.unscaledDeltaTime, isInside, sunZenith, lightSet, inspectZoomHeld);
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][KMWatch] pose suspended: " + ex.Message);
                SuspendInternal();
            }

            if (pendingTool != null && !actor.NeedsUpdate)
            {
                Action takeTool = pendingTool;
                pendingTool = null;
                if (!HasForeignBlockades())
                    takeTool();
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
            if (HasForeignBlockades() || !IsFppMode())
                return;
            if (isHeld)
                Stow();
            else
                Take();
        }

        private void Take()
        {
            if (!KMWristwatchActor.Installed)
            {
                Debug.LogWarning("[RadioNav][KMWatch] bundle missing: KMWatch/km_geering_watch");
                return;
            }

            pendingTool = null;
            UJagdStopwatchController.SuspendActiveForOtherTool();
            if (SextantController.Instance != null)
                SextantController.Instance.StowHandheldForOtherTool();
            if (!IsInteractionUiDead())
                interactionUi.Close();

            try
            {
                if (actor == null)
                    actor = new KMWristwatchActor();
                actor.Take();
                walkAutoStow.Reset();
                isHeld = true;
                Debug.Log("[RadioNav][KMWatch] raised");
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][KMWatch] cannot raise: " + ex.Message);
                if (actor != null)
                {
                    actor.Destroy();
                    actor = null;
                }
                isHeld = false;
            }
        }

        private void Stow()
        {
            Stow(null);
        }

        private void Stow(string reason)
        {
            walkAutoStow.Reset();
            inspectZoomHeld = false;
            isHeld = false;
            if (actor != null)
                actor.Stow();
            string suffix = string.IsNullOrEmpty(reason) ? string.Empty : " (" + reason + ")";
            Debug.Log("[RadioNav][KMWatch] lowered" + suffix);
        }

        private void PollWalkAutoStow()
        {
            if (!isHeld || actor == null || !actor.IsHolding)
                return;
            bool walking;
            bool running;
            CPlathFppMotionSampler.Sample(out walking, out running);
            float stepDt = Time.timeScale > 0f ? Time.unscaledDeltaTime : 0f;
            if (walkAutoStow.Step(stepDt, walking, running, true))
                Stow("walking");
        }

        private void SuspendInternal()
        {
            pendingTool = null;
            walkAutoStow.Reset();
            inspectZoomHeld = false;
            isHeld = false;
            if (actor != null)
                actor.Suspend();
        }

        private void EnforceHeldGuards()
        {
            if (!isHeld)
                return;
            if (!Application.isFocused || !IsFppMode())
            {
                SuspendInternal();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape) || HasForeignBlockades())
                Stow("escape");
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
                || interiorLighting == null || IsInteractionUiDead();
        }

        private void OnMainCameraChanged(MainCamera liveMain)
        {
            if (isHeld)
                SuspendInternal();
            cachedMain = liveMain;
            cachedInteriorCam = null;
            interiorLighting = null;
            interactionUi = null;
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
                chronometerResource = resourceManager.RetrieveAsset<InputAxis>(ChronometerAxisPath, this);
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
