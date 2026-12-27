using System;
using DWS.Common.Resources;
using DWS.Common.Tweening;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Effects;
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
    public sealed partial class RadioDirectionFinderController : MonoBehaviour
    {
        private Transform cameraAnchor;
        private Transform dofTargetAnchor;
        private Quaternion baseLocalRotation = Quaternion.identity;
        private Quaternion radioRotation;
        private Vector3 radioEyeOffset;
        private Vector3 radioFocusOffset;
        private bool nextViewEnigma;
        private Transform seatAnimationOrigin;
        private Vector3 radioSeatOrigin;
        private Quaternion radioSeatRotation;

        internal void OrientSeatFor(bool forEnigma)
        {
            Transform stool = transform.parent;
            if (stool == null) return;
            if (seatAnimationOrigin == null)
            {
                seatAnimationOrigin = stool.Find("RadioDFAnimOrigin");
                if (seatAnimationOrigin == null) return;
                radioSeatOrigin = seatAnimationOrigin.localPosition;
                radioSeatRotation = seatAnimationOrigin.localRotation;
            }
            seatAnimationOrigin.localPosition = radioSeatOrigin;
            seatAnimationOrigin.localRotation = radioSeatRotation;
            Transform target = forEnigma ? EnigmaTarget : null;
            if (target == null) return;
            Vector3 flat = Vector3.ProjectOnPlane(target.position - stool.position, stool.up);
            if (flat.sqrMagnitude < .001f) return;
            seatAnimationOrigin.rotation = Quaternion.LookRotation(flat, stool.up);
            seatAnimationOrigin.position = stool.position - flat.normalized * .30f;
        }

        private bool enigmaView;

        internal Transform EnigmaTarget
        {
            get
            {
                Transform radio = transform.parent == null ? null : transform.parent.parent;
                return EnigmaBridge.FindSeatFocus(radio);
            }
        }

        public bool IsEnigmaView => isSeated && enigmaView && EnigmaTarget != null;
        public bool ReadingEnigmaBook => enigmaView && IsBookFocused();

        internal bool SelectDeskView(bool forEnigma)
        {
            if (forEnigma && EnigmaTarget == null) return false;
            nextViewEnigma = forEnigma;
            return true;
        }

        private void SetDeskPose(bool atEnigma)
        {
            cameraAnchor.localPosition = radioEyeOffset;
            if (dofTargetAnchor != null) dofTargetAnchor.localPosition = radioFocusOffset;
            baseLocalRotation = radioRotation;
            Transform target = atEnigma ? EnigmaTarget : null;
            enigmaView = target != null;
            if (target == null) return;
            // Keep the eye on the stool, not above the machine. The radio desk brings the controls to the operator.
            Transform stool = transform.parent;
            // Both stools share the same books and last open spread.
            Transform radio = stool.parent.Find("Radio.") ?? stool.parent;
            AttachDeskBook(radio.Find(DeskBookRig.ElektraSonneObjectName)?.GetComponent<DeskBookRig>());
            AttachOkmDeskBook(radio.Find(DeskBookRig.OkmBookObjectName)?.GetComponent<DeskBookRig>());
            Vector3 toward = Vector3.ProjectOnPlane(target.position-stool.position,target.up);
            if(toward.sqrMagnitude>.001f)
                cameraAnchor.position = stool.position + target.up * 1.115f + toward.normalized * .035f;
            Transform parent = cameraAnchor.parent;
            Quaternion look = Quaternion.LookRotation(target.position - cameraAnchor.position, target.up);
            baseLocalRotation = parent != null ? Quaternion.Inverse(parent.rotation) * look : look;
            if (dofTargetAnchor != null) dofTargetAnchor.position = target.position;
        }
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
        internal static RadioDirectionFinderController SeatedForSave => IsPlayerAtChair ? seatedInstance : null;
        internal static bool IsPlayerAtChair => seatedInstance.IsNotNull() && seatedInstance.isSeated;
        /// <summary>Seated and looking at the Enigma desk: the only place the
        /// Enigma mod accepts its desk keys (F7 sheet, F9 notebook, ...).</summary>
        internal static bool IsPlayerAtEnigma => IsPlayerAtChair && seatedInstance.IsEnigmaView;

        private bool hasRestoredFov;
        private readonly ReadingNearClipLease nearClipLease = new ReadingNearClipLease();
        private bool isSeated;
        private bool pendingHandoffRestore;
        private bool rmbLooking;
        private T3ControlKind hoveredKind;
        private T3ControlKind activeDragKind;
        private float lastMouseX;
        private readonly DeskTooltip tooltip = new DeskTooltip("T3TooltipCanvas");
        private GameUI.Mode previousUiMode;
        private readonly RaycastHit[] rayHits = new RaycastHit[24];
        private RadioDFCrewVisibility<PlayableCharacter, Renderer> crewVisibility;
        private GenericCameraController activeController;
        private PlayableCharacter activeOperator;
        private PlayableCharacter mapSuspendedOperator;
        private float crewPollTimer;
        private Vector3 lastValidDofTarget;
        private FloatTween activeCameraTween;
        private RadioDFCameraAnchorGuard anchorGuard;
        private readonly GamePlayerPositionProvider positionProvider = new GamePlayerPositionProvider();
        private readonly HeldKeyEdge plotKeyEdge = new HeldKeyEdge();
        private readonly HeldKeyEdge helpKeyEdge = new HeldKeyEdge();
        private readonly RadioDFHelpPanel dfHelpPanel = new RadioDFHelpPanel();
        private readonly DeskBookActionBar bookActionBar = new DeskBookActionBar();
        private readonly DeskNotepadActionBar notepadActionBar = new DeskNotepadActionBar();
        private readonly BookRmbDragTracker bookRmbDrag = new BookRmbDragTracker();
        private readonly DeskLampTapTracker<DeskLampRig> lampTap = new DeskLampTapTracker<DeskLampRig>();
        private DeskLampRig hoveredLamp;
        private DeskBookRig deskBook;
        private DeskBookRig navigationDeskBook;
        private DeskBookRig okmDeskBook;
        private DeskNotepadRig deskNotepad;
        private string hoveredBookTooltip;
        private bool isPointerOverBook;
        private bool isPointerOverNotepad;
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
            return ExternalCameraProxyFactory.IsKnownProxy(externalController);
        }

        internal object ExternalControllerProxy
        {
            get
            {
                if (externalProxy == null)
                    externalProxy = ExternalCameraProxyFactory.CreateProxy(this);
                return externalProxy;
            }
        }

        internal void Configure(Transform camAnchor, Transform dofAnchor, Quaternion initialLocalRotation, T3PLLa38Rig rig)
        {
            DetachAnchorGuard();
            cameraAnchor = camAnchor;
            dofTargetAnchor = dofAnchor;
            baseLocalRotation = radioRotation = initialLocalRotation;
            radioEyeOffset = camAnchor.localPosition;
            if (dofAnchor != null) radioFocusOffset = dofAnchor.localPosition;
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

        private void ClearSeatGlow()
        {
            RaycastSelectable sel = GetComponent<RaycastSelectable>();
            if (sel.IsNotNull())
                sel.DisableGlow(true);
            HighlightEffect hl = GetComponent<HighlightEffect>();
            if (hl.IsNotNull() && hl.enabled)
            {
                hl.Disable(true);
                hl.enabled = false;
            }
        }

        internal void AttachReceiverRig(T3PLLa38Rig rig)
        {
            receiverRig = rig;
            if (deskNotepad.IsNotNull())
                deskNotepad.AttachControllerCallbacks(rig, ShowHotkeyFeedback);
            if (!isSeated || rig == null)
                return;
            rig.SetCollidersEnabled(true);
        }

        internal void AttachDeskBook(DeskBookRig book)
        {
            deskBook = navigationDeskBook = book;
        }

        internal void AttachOkmDeskBook(DeskBookRig book)
        {
            okmDeskBook = book;
            if (deskBook == null)
                deskBook = book;
        }

        internal void AttachDeskNotepad(DeskNotepadRig notepad)
        {
            deskNotepad = notepad;
            if (deskNotepad.IsNotNull())
                deskNotepad.AttachControllerCallbacks(receiverRig, ShowHotkeyFeedback);
        }

        private bool IsBookFocused()
        {
            return deskBook.IsNotNull() && deskBook.IsReadingOrTransitioning;
        }

        private bool IsNotepadFocused()
        {
            return deskNotepad.IsNotNull() && deskNotepad.IsReadingOrTransitioning;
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
            SetDeskPose(nextViewEnigma || enigmaView);
            nextViewEnigma = false;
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
            bookRmbDrag.Reset();
            plotKeyEdge.Synchronize(Input.GetKey(KeyCode.P));
            helpKeyEdge.Synchronize(Input.GetKey(KeyCode.H));
            dfHelpPanel.EnsureBuilt(transform);
            dfHelpPanel.SetOpen(false, ResolveCurrentLanguage());
            hoveredKind = T3ControlKind.None;
            activeDragKind = T3ControlKind.None;
            activeController = controller;
            activeOperator = controller != null ? controller.Character : null;
            mapSuspendedOperator = null;
            crewPollTimer = 0.25f;

            UnityEngine.Camera fovCam = ResolvePrimaryCamera(controller);
            hasRestoredFov = fovCam != null;
            restoredFovDeg = fovCam != null ? fovCam.fieldOfView : RadioDFPoseMath.MaxZoomFovDeg;
            targetFovDeg = enigmaView ? 54f : RadioDFPoseMath.ClampZoomFov(restoredFovDeg);
            currentFovDeg = targetFovDeg;
            WriteCameraFov(controller);

            anchor.localRotation = baseLocalRotation;
            EnsureAnchorGuardBound();
            ClearSeatGlow();
            receiverRig.OrNull()?.SetCollidersEnabled(true);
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

            AddCursorVisibilitySafe(GetService<CursorManager>());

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
                nearClipLease.Release();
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

            controller.MainCamera.OrNull()?.DisruptZoom();
            TickCrewVisibilityPoll();

            StepLampTap();
            UpdateLookMode();
            float scroll = ReadSeatWheel();

            if (rmbLooking)
            {
                HideTooltip();
                dfHelpPanel.HideAll();
                bookActionBar.Hide();
                notepadActionBar.Hide();
                StepCameraLook(controller);
                if (!controller.IsFullInterfaceVisible)
                    StepWheelZoom(scroll);
                AdvanceZoomSmoothing(controller);
                return;
            }

            TickHotkeyFeedbackTimer();

            if (enigmaView && !IsBookFocused())
            {
                HideTooltip();
                bookActionBar.Hide();
                notepadActionBar.Hide();
                if (deskNotepad.IsNotNull())
                    deskNotepad.StepHandPose(Time.unscaledDeltaTime, ResolveRaycastCamera(controller));
                HandleSeatedWheelScroll(controller, scroll);
                AdvanceZoomSmoothing(controller);
                return;
            }
            HandleControlInteraction(controller);
            UnityEngine.Camera rayCam = ResolveRaycastCamera(controller);
            if (navigationDeskBook.IsNotNull())
                navigationDeskBook.StepBook(Time.unscaledDeltaTime, rayCam);
            if (okmDeskBook.IsNotNull())
                okmDeskBook.StepBook(Time.unscaledDeltaTime, rayCam);
            if (deskNotepad.IsNotNull())
                deskNotepad.StepHandPose(Time.unscaledDeltaTime, rayCam);
            SyncDeskActionBars(controller, rayCam);
            if (!enigmaView)
            {
                HandleChartPlotHotkey(controller);
                HandleHelpHotkey(controller);
                RadioBearingLopMapLines.Shared.TryFlushPending();
            }
            HandleSeatedWheelScroll(controller, scroll);
            AdvanceZoomSmoothing(controller);
            UpdateControllerTooltip();
        }

        /// <summary>This frame's wheel for the seat camera: zero while the Enigma desk uses the
        /// wheel itself (key book, form, hovered rotor). Stops an in-flight zoom too, and no
        /// scroll is queued for when the desk releases the wheel.</summary>
        private float ReadSeatWheel()
        {
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (enigmaView && !IsBookFocused() && !IsNotepadFocused() &&
                (Mathf.Abs(scroll) > 0.001f || currentFovDeg != targetFovDeg) && EnigmaBridge.IsWheelCaptured())
            {
                targetFovDeg = currentFovDeg;
                return 0f;
            }
            return scroll;
        }

        private void SyncDeskActionBars(GenericCameraController controller, UnityEngine.Camera rayCam)
        {
            bool allowDeskUi = isSeated && !bookRmbDrag.IsHeld && !controller.IsFullInterfaceVisible;
            bookActionBar.SyncAndLayout(
                transform,
                deskBook,
                rayCam,
                allowDeskUi && !IsNotepadFocused(),
                isPointerOverBook,
                Input.mousePosition,
                Time.unscaledDeltaTime);
            notepadActionBar.SyncAndLayout(
                transform,
                deskNotepad,
                rayCam,
                allowDeskUi && !IsBookFocused(),
                isPointerOverNotepad,
                Input.mousePosition,
                Time.unscaledDeltaTime,
                ResolveCurrentLanguage());
        }

        private void TickCrewVisibilityPoll()
        {
            crewPollTimer -= Time.unscaledDeltaTime;
            if (crewPollTimer > 0f)
                return;
            crewPollTimer = 0.25f;
            RefreshObstructingCrew();
        }

        private void TickHotkeyFeedbackTimer()
        {
            if (hotkeyFeedbackTimer <= 0f)
                return;
            hotkeyFeedbackTimer -= Time.unscaledDeltaTime;
            if (hotkeyFeedbackTimer > 0f)
                return;
            hotkeyFeedbackTimer = 0f;
            hotkeyFeedbackText = null;
        }

        private void HandleSeatedWheelScroll(GenericCameraController controller, float scroll)
        {
            if (controller.IsFullInterfaceVisible)
                return;
            if (IsNotepadFocused())
            {
                deskNotepad.AdjustReadingZoom(scroll);
                return;
            }
            if (IsBookFocused())
            {
                deskBook.AdjustReadingZoom(scroll);
                return;
            }
            if ((hoveredKind == T3ControlKind.None || T3PLLa38ControlMath.GetTubeIndex(hoveredKind) >= 0)
                && activeDragKind == T3ControlKind.None)
            {
                StepWheelZoom(scroll);
            }
        }

        public void LateUpdateController(GenericCameraController controller)
        {
            if (!isSeated || controller == null)
                return;

            WriteCameraFov(controller);
        }

        public bool OnUserExitRequest()
        {
            if (IsNotepadFocused())
            {
                deskNotepad.RequestPutDown();
                return false;
            }
            if (IsBookFocused())
            {
                deskBook.RequestClose();
                return false;
            }
            return true;
        }

        internal void LeaveBeforeSaving()
        {
            if (!isSeated)
            {
                ClearMapSuspendedSession(true);
                return;
            }

            // The game also serializes the camera and the crew's action queue.
            // Both can reference the runtime-only station and slot while seated.
            GenericCameraController controller = activeController;
            PlayableCharacter character = ResolveExitingCharacter(controller, IsStillOurExternalController(controller));
            bool exited = TryForceExitGameCamera(externalProxy, controller, character, false, false);
            if (!exited)
                throw new InvalidOperationException("[RadioNav][DF Save] Cannot release the radio station before saving.");
            ExitStationState(controller, false, true);
            ClearMapSuspendedSession(true);
        }

        public void StopController(GenericCameraController controller, CameraModeDescriptor nextModeDescriptor)
        {
            GenericCameraController resolvedController = controller ?? activeController;
            bool isFpp = nextModeDescriptor.Mode == CameraMode.FPP;
            bool isMap = nextModeDescriptor.Mode == CameraMode.Map;
            PlayableCharacter suspendedForMap = isMap
                ? ResolveExitingCharacter(resolvedController, IsStillOurExternalController(resolvedController))
                : null;
            bool stopAction = RadioDFStationExitPolicy.ShouldStopCharacterActionOnModeExit(isFpp, isMap);
            ExitStationState(resolvedController, false, stopAction);
            if (isMap && IsSittingAtDfAction(suspendedForMap))
                mapSuspendedOperator = suspendedForMap;
            else
                mapSuspendedOperator = null;
        }

        public void OnDisable()
        {
            CheckPendingHandoffRestoreFallback();
            ExitStationState(activeController, true, true);
            ClearMapSuspendedSession(true);
            nearClipLease.Release();
            ReleaseCursorVisibilityFlag();
        }

        // A seated save load tears the station down without running the camera exit. CursorManager
        // outlives the scene, so a flag left by a destroyed station keeps the cursor visible and
        // disables right-mouse look for the rest of the session.
        private void ReleaseCursorVisibilityFlag()
        {
            GetService<CursorManager>()?.RemoveCursorVisibilityFlag(this);
        }

        public void OnDestroy()
        {
            DetachAnchorGuard();
            CheckPendingHandoffRestoreFallback();
            ExitStationState(activeController, true, true);
            ClearMapSuspendedSession(true);
            nearClipLease.Release();
            ReleaseCursorVisibilityFlag();
        }

        internal bool IsOperatorSuspendedForMap(PlayableCharacter character)
        {
            return character.IsNotNull()
                && mapSuspendedOperator.IsNotNull()
                && ReferenceEquals(mapSuspendedOperator, character);
        }

        internal void ClearMapSuspendedOperator(PlayableCharacter character)
        {
            if (character.IsNotNull() && ReferenceEquals(mapSuspendedOperator, character))
                mapSuspendedOperator = null;
        }

        private void ClearMapSuspendedSession(bool clearMapDescriptor)
        {
            PlayableCharacter suspended = mapSuspendedOperator;
            mapSuspendedOperator = null;
            if (IsSittingAtDfAction(suspended))
                TryStopCharacterAction(suspended);

            if (!clearMapDescriptor || externalProxy == null)
                return;

            GameMainCamera mainCam = GameMainCamera.Instance;
            if (mainCam.IsNull() || mainCam.MapController == null)
                return;

            CameraModeDescriptor? prev = mainCam.MapController.PreviousCameraModeDescriptor;
            if (prev.HasValue && ReferenceEquals(prev.Value.ExternalController, externalProxy))
                mainCam.MapController.PreviousCameraModeDescriptor = null;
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
    }
}
