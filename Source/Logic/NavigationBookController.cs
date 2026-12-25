using System;
using System.Collections.Generic;
using System.Reflection;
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
    internal sealed class NavBookCameraAnchorGuard : MonoBehaviour
    {
        private NavigationBookController owner;

        internal void Bind(NavigationBookController targetOwner)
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
            NavigationBookController target = owner;
            owner = null;
            if (target == null)
                return;
            target.HandleCameraAnchorLost();
        }
    }

    /// <summary>
    /// External camera controller backing the interactive 3D celestial navigation manual
    /// (M.Dv. Nr. 655 / F-Tafel VIII) mounted on PlayerShip's Navigation Table.
    /// Exposed to GenericCameraController via ExternalCameraProxyFactory so
    /// RadioDFStopControllerPatch automatically protects every transition and handoff.
    /// </summary>
    public sealed class NavigationBookController : MonoBehaviour
    {
        private Transform cameraAnchor;
        private Transform dofTargetAnchor;
        private Quaternion baseLocalRotation = Quaternion.identity;
        private DeskBookRig deskBook;
        private SlideRuleRig slideRule;
        private bool isSlideRuleSeat;
        private NavigationTableBook tableBook;
        private SightLogbookPainter logbookPainter;
        /// <summary>Book the pointer, action bar, pan and zoom act on: this station's own volume or a companion.</summary>
        private DeskBookRig focusBook;
        /// <summary>The other volumes on the same table, openable without leaving this station.</summary>
        private readonly List<NavigationBookController> tableCompanions = new List<NavigationBookController>();
        private Collider seatCollider;
        private ResourceLink<InputAxis> horizontalLookAxis;
        private ResourceLink<InputAxis> verticalLookAxis;
        private UnityEngine.Camera cachedMainCamera;
        private object externalProxy;

        private float yawDeg;
        private float pitchDeg;
        private float targetFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private float currentFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private float restoredFovDeg = RadioDFPoseMath.MaxZoomFovDeg;
        private bool hasRestoredFov;

        private readonly ReadingNearClipLease nearClipLease = new ReadingNearClipLease();
        private bool isReading;
        private bool pendingHandoffRestore;
        private bool rmbLooking;

        private readonly DeskTooltip tooltip = new DeskTooltip("NavBookTooltipCanvas");
        private GameUI.Mode previousUiMode;
        private RadioDFCrewVisibility<PlayableCharacter, Renderer> crewVisibility;
        private GenericCameraController activeController;
        private PlayableCharacter activeOperator;
        private PlayableCharacter mapSuspendedOperator;
        private float crewPollTimer;
        private Vector3 lastValidDofTarget;
        private FloatTween activeCameraTween;
        private NavBookCameraAnchorGuard anchorGuard;
        private readonly DeskBookActionBar bookActionBar = new DeskBookActionBar();
        private readonly SlideRuleActionBar slideRuleActionBar = new SlideRuleActionBar();
        private readonly BookRmbDragTracker bookRmbDrag = new BookRmbDragTracker();
        private readonly BookRmbDragTracker slideRuleRmbDrag = new BookRmbDragTracker();
        private readonly DeskLampTapTracker<DeskLampRig> lampTap = new DeskLampTapTracker<DeskLampRig>();
        private DeskLampRig hoveredLamp;
        private readonly NavigationTableDesk tableDesk = new NavigationTableDesk();
        /// <summary>Key 4 is shared with the sextant's lens, so every reader of it samples the edge.</summary>
        private readonly HeldKeyEdge fourthBookKeyEdge = new HeldKeyEdge();
        private SelectablesRaycaster suppressedWorldRaycaster;
        private string hoveredBookTooltip;
        private bool isPointerOverBook;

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

        /// <summary>Which Navigation Table volume this station opens (drives the action label).</summary>
        internal NavigationTableBook TableBook
        {
            get { return tableBook; }
        }

        internal bool IsSlideRuleSeat
        {
            get { return isSlideRuleSeat; }
        }

        internal bool HasCameraAnchor
        {
            get { return RadioDFPoseMath.IsCameraAnchorUsable(cameraAnchor != null, IsAnchorActiveInHierarchy()); }
        }

        internal bool IsStationReady
        {
            get
            {
                bool targetReady = isSlideRuleSeat ? slideRule.IsNotNull() : deskBook.IsNotNull();
                if (!this.IsNotNull() || !targetReady)
                    return false;
                return RadioDFPoseMath.IsSeatUsable(true, isActiveAndEnabled, cameraAnchor != null, IsAnchorActiveInHierarchy());
            }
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

        internal void Configure(
            Transform camAnchor,
            Transform dofAnchor,
            Quaternion initialLocalRotation,
            DeskBookRig book,
            Collider fppClickCollider,
            NavigationTableBook which)
        {
            DetachAnchorGuard();
            isSlideRuleSeat = false;
            tableBook = which;
            logbookPainter = which == NavigationTableBook.Logbook ? SightLogbookPainter.Attach(book) : null;
            cameraAnchor = camAnchor;
            dofTargetAnchor = dofAnchor;
            baseLocalRotation = initialLocalRotation;
            deskBook = book;
            if (book.IsNotNull())
                book.SwitchHotkey = NavigationTableBookMath.GetBookHotkey(which);
            seatCollider = fppClickCollider;
            AttachAnchorGuard(camAnchor);
            CacheCurrentDofTarget();
        }

        internal void ConfigureSlideRuleSeat(
            Transform camAnchor,
            Transform dofAnchor,
            Quaternion initialLocalRotation,
            SlideRuleRig rig,
            Collider fppClickCollider)
        {
            DetachAnchorGuard();
            isSlideRuleSeat = true;
            slideRule = rig;
            deskBook = null;
            logbookPainter = null;
            cameraAnchor = camAnchor;
            dofTargetAnchor = dofAnchor;
            baseLocalRotation = initialLocalRotation;
            seatCollider = fppClickCollider;
            AttachAnchorGuard(camAnchor);
            CacheCurrentDofTarget();
        }

        public bool CanBeUsedByCharacter(PlayableCharacter character)
        {
            return character.IsNotNull() && IsStationReady;
        }

        public void StartController(GenericCameraController controller)
        {
            Transform anchor = cameraAnchor;
            if (!IsStationReady || anchor == null)
            {
                PlayableCharacter pendingChar = controller != null ? controller.Character : null;
                RadioDFStationExitPolicy.AbortEntryWithSafeCameraPose(
                    CacheCurrentDofTarget,
                    () => DetachCameraTargetForTeardown(controller),
                    () => NavigationBookInstaller.ScheduleDeferredCameraExit(externalProxy, controller, pendingChar));
                return;
            }

            NavigationBookInstaller.ClearDeferredCameraExit();
            EnsureCrewVisibility();
            CacheCurrentDofTarget();
            cachedMainCamera = ResolveRaycastCamera(controller);
            EnsureLookAxes();
            yawDeg = 0f;
            pitchDeg = 0f;
            isReading = true;
            pendingHandoffRestore = false;
            rmbLooking = false;
            bookRmbDrag.Reset();
            slideRuleRmbDrag.Reset();
            activeController = controller;
            activeOperator = controller != null ? controller.Character : null;
            mapSuspendedOperator = null;
            crewPollTimer = 0.25f;

            UnityEngine.Camera fovCam = ResolvePrimaryCamera(controller);
            hasRestoredFov = fovCam != null;
            restoredFovDeg = fovCam != null ? fovCam.fieldOfView : RadioDFPoseMath.MaxZoomFovDeg;
            targetFovDeg = RadioDFPoseMath.ClampZoomFov(restoredFovDeg);
            currentFovDeg = targetFovDeg;
            WriteCameraFov(controller);

            anchor.localRotation = baseLocalRotation;
            EnsureAnchorGuardBound();
            SetSeatColliderEnabled(false);
            RefreshObstructingCrew();
            DetachCameraTargetForTeardown(controller);

            GameUI gameUI = GetService<GameUI>();
            RecordPreviousUiMode(gameUI);
            RadioDFStationExitPolicy.EnterStationWithUiGuard(
                () => RestoreGameUiMode(gameUI, GameUI.Mode.DeviceManualMode),
                LogUiEntryError,
                () => CompleteStationCameraEntry(controller));
        }

        public void Update()
        {
            CheckPendingHandoffRestoreFallback();
            if (ShouldExitUnexpectedly(activeController))
                HandleCameraAnchorLost();
        }

        internal void HandleCameraAnchorLost()
        {
            if (!isReading)
                return;
            ExitStationState(activeController, true, true);
        }

        public void UpdateController(GenericCameraController controller)
        {
            if (!isReading || !this.IsNotNull() || controller == null)
                return;
            if (ShouldExitUnexpectedly(controller))
            {
                ExitStationState(controller, true, true);
                return;
            }

            CacheCurrentDofTarget();
            controller.MainCamera.OrNull()?.DisruptZoom();
            TickCrewVisibilityPoll();

            UnityEngine.Camera rayCam = ResolveRaycastCamera(controller);
            StepLampTap();
            UpdateLookMode(rayCam, controller.IsFullInterfaceVisible);
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (rmbLooking)
            {
                // Books still animate (an evicted spread keeps closing) while the camera looks around.
                StepTableBooks(rayCam);
                HideTooltip();
                bookActionBar.Hide();
                slideRuleActionBar.Hide();
                StepCameraLook(controller);
                if (!controller.IsFullInterfaceVisible)
                    StepWheelZoom(scroll);
                AdvanceZoomSmoothing(controller);
                return;
            }

            HandleBookInteraction(controller);
            StepTableBooks(rayCam);
            SyncBookActionBar(controller, rayCam);
            HandleReadingWheelScroll(controller, scroll);
            AdvanceZoomSmoothing(controller);
            UpdateControllerTooltip();
        }

        public void LateUpdateController(GenericCameraController controller)
        {
            if (!isReading || controller == null)
                return;
            WriteCameraFov(controller);
        }

        public bool OnUserExitRequest()
        {
            return true;
        }

        internal void LeaveBeforeSaving()
        {
            if (!isReading)
            {
                ClearMapSuspendedSession(true);
                return;
            }

            GenericCameraController controller = activeController;
            PlayableCharacter character = ResolveExitingCharacter(controller, IsStillOurExternalController(controller));
            bool exited = RadioDirectionFinderController.TryForceExitGameCamera(externalProxy, controller, character, false, false);
            if (!exited)
                throw new InvalidOperationException("[RadioNav][AstroBook Save] Cannot release the navigation book station before saving.");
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
            if (isMap && IsReadingNavBookAction(suspendedForMap))
                mapSuspendedOperator = suspendedForMap;
            else
                mapSuspendedOperator = null;
        }

        public void OnDisable()
        {
            CheckPendingHandoffRestoreFallback();
            ExitStationState(activeController, true, true);
            ClearMapSuspendedSession(true);
            SuppressWorldPointer(false);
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
            SuppressWorldPointer(false);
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

        private bool IsBookFocused()
        {
            return focusBook.IsNotNull() && focusBook.IsReadingOrTransitioning;
        }

        private bool IsSlideRuleActive()
        {
            return slideRule.IsNotNull() && slideRule.IsActiveForReader;
        }

        /// <summary>Refreshes per-volume decorations (the logbook's graphite values) before it opens.</summary>
        private void PrepareBookForOpening()
        {
            logbookPainter?.Refresh();
        }

        private void CollectTableCompanions()
        {
            tableCompanions.Clear();
            NavigationBookController[] all = FindObjectsOfType<NavigationBookController>();
            for (int i = 0; i < all.Length; i++)
            {
                NavigationBookController other = all[i];
                if (ReferenceEquals(other, this) || !other.deskBook.IsNotNull() || other.transform.parent != transform.parent)
                    continue;
                tableCompanions.Add(other);
            }
            if (!slideRule.IsNotNull() && transform.parent != null)
                slideRule = transform.parent.GetComponentInChildren<SlideRuleRig>(true);
            tableDesk.Clear();
            if (deskBook.IsNotNull())
                tableDesk.Add(deskBook);
            for (int i = 0; i < tableCompanions.Count; i++)
                tableDesk.Add(tableCompanions[i].deskBook);
        }

        private void StepTableBooks(UnityEngine.Camera rayCam)
        {
            float dt = Time.unscaledDeltaTime;
            tableDesk.Step();
            if (deskBook.IsNotNull())
                deskBook.StepBook(dt, rayCam);
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                DeskBookRig book = tableCompanions[i].IsNotNull() ? tableCompanions[i].deskBook : null;
                if (book.IsNotNull())
                    book.StepBook(dt, rayCam);
            }
            if (slideRule.IsNotNull())
                slideRule.StepRule(dt, rayCam);
        }

        /// <summary>Puts every volume back where it lay (and open or closed) when the station was last left.</summary>
        private void RestoreTableLayout()
        {
            if (deskBook.IsNotNull())
                deskBook.RestoreDeskLayout();
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                if (tableCompanions[i].IsNotNull() && tableCompanions[i].deskBook.IsNotNull())
                    tableCompanions[i].deskBook.RestoreDeskLayout();
            }
        }

        private NavigationBookController FindTableOwner(NavigationTableBook wanted)
        {
            if (!isSlideRuleSeat && tableBook == wanted && deskBook.IsNotNull())
                return this;
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                NavigationBookController c = tableCompanions[i];
                if (c.IsNotNull() && c.tableBook == wanted && c.deskBook.IsNotNull())
                    return c;
            }
            return null;
        }

        /// <summary>
        /// Brings a table volume into hands from wherever it is: opens it from the pile onto a spot,
        /// or picks its spread up from the desk (the book in hands is laid down first).
        /// </summary>
        private bool SwitchToTableBook(NavigationTableBook wanted)
        {
            NavigationBookController owner = FindTableOwner(wanted);
            if (owner == null)
                return false;
            DeskBookRig book = owner.deskBook;
            if (book.IsRestingClosed)
            {
                OpenFromPile(book, owner);
                return true;
            }
            if (!book.IsLyingOpenOnDesk)
                return false;
            if (!ReferenceEquals(book, focusBook))
                LayDownFocusBook();
            FocusDeskSpread(book);
            return book.PickUpOpenFromDesk();
        }

        private static bool IsFourthBookKeyDown()
        {
            return Input.GetKey(KeyCode.Alpha4) || Input.GetKey(KeyCode.Keypad4);
        }

        private int ReadBookHotkeyDigit()
        {
            if (fourthBookKeyEdge.Advance(IsFourthBookKeyDown()))
                return 4;
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
                return 1;
            if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
                return 2;
            if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
                return 3;
            return 0;
        }

        private void ResetTableBooks()
        {
            if (deskBook.IsNotNull())
                deskBook.ReturnToPileRememberingLayout();
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                DeskBookRig book = tableCompanions[i].IsNotNull() ? tableCompanions[i].deskBook : null;
                if (book.IsNotNull())
                    book.ReturnToPileRememberingLayout();
            }
            if (slideRule.IsNotNull())
                slideRule.ForceStowImmediate();
            tableCompanions.Clear();
            tableDesk.Clear();
            focusBook = deskBook;
        }

        /// <summary>Nearest book (own or companion) under the ray, or null.</summary>
        private DeskBookRig PickTableBook(Ray ray, out NavigationBookController owner)
        {
            owner = null;
            DeskBookRig best = null;
            float bestDist = float.MaxValue;
            float d;
            if (deskBook.IsNotNull() && deskBook.TryRaycastDistance(ray, out d) && d < bestDist)
            {
                best = deskBook;
                bestDist = d;
                owner = this;
            }
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                NavigationBookController c = tableCompanions[i];
                if (!c.IsNotNull() || !c.deskBook.IsNotNull() || !c.deskBook.TryRaycastDistance(ray, out d) || d >= bestDist)
                    continue;
                best = c.deskBook;
                bestDist = d;
                owner = c;
            }
            if (best != null && IsHiddenByOtherBook(ray, best, bestDist))
            {
                owner = null;
                return null;
            }
            return best;
        }

        /// <summary>True when a volume out of the pile (e.g. the spread in hands) sits in front of the hit.</summary>
        private bool IsHiddenByOtherBook(Ray ray, DeskBookRig hit, float hitDist)
        {
            if (BlocksBefore(deskBook, ray, hit, hitDist))
                return true;
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                if (tableCompanions[i].IsNotNull() && BlocksBefore(tableCompanions[i].deskBook, ray, hit, hitDist))
                    return true;
            }
            return false;
        }

        private static bool BlocksBefore(DeskBookRig book, Ray ray, DeskBookRig hit, float hitDist)
        {
            float d;
            return book != null && !ReferenceEquals(book, hit)
                && book.TryOccluderDistance(ray, out d) && d < hitDist - 0.002f;
        }

        /// <summary>
        /// Puts the book in hands down on its desk spot (or back on the pile while it is still
        /// opening/closing), so only one volume is ever held.
        /// </summary>
        private void LayDownFocusBook()
        {
            if (!focusBook.IsNotNull() || !focusBook.IsReadingOrTransitioning)
                return;
            if (focusBook.IsOpenInteractive)
                focusBook.PlaceOpenOnDesk();
            else
                focusBook.RequestClose();
        }

        /// <summary>
        /// Takes a closed volume from the desk into hands and opens it; it will lie on its own place
        /// (a free default place, or wherever the reader dragged its spread) - other spreads stay open.
        /// </summary>
        private void OpenFromPile(DeskBookRig book, NavigationBookController owner)
        {
            LayDownFocusBook();
            tableDesk.PrepareOpenSpot(book);
            owner.PrepareBookForOpening();
            book.PickUpAndOpen();
            focusBook = book;
        }

        private bool IsAnchorActiveInHierarchy()
        {
            if (cameraAnchor == null)
                return false;
            return cameraAnchor.gameObject.activeInHierarchy;
        }

        private void SetSeatColliderEnabled(bool enabledState)
        {
            if (seatCollider.IsNotNull())
                seatCollider.enabled = enabledState;
            SuppressWorldPointer(!enabledState);
        }

        /// <summary>
        /// While a book is read, the game's world raycaster would still see the Navigation Table
        /// under the desk book and the action-bar buttons: a click there also fired the vanilla
        /// "take the navigation station" action, which ended the reading session. Disabled
        /// raycasters emit no hover or click (same approach as CPlathReadPointer).
        /// </summary>
        private void SuppressWorldPointer(bool suppress)
        {
            if (suppress)
            {
                SelectablesRaycaster world = GetService<SelectablesRaycaster>();
                if (world != null && world.enabled)
                {
                    world.enabled = false;
                    suppressedWorldRaycaster = world;
                }
                return;
            }
            if (suppressedWorldRaycaster.IsNotNull())
                suppressedWorldRaycaster.enabled = true;
            suppressedWorldRaycaster = null;
        }

        private void AttachAnchorGuard(Transform camAnchor)
        {
            if (camAnchor == null)
                return;
            NavBookCameraAnchorGuard guard = camAnchor.gameObject.GetComponent<NavBookCameraAnchorGuard>();
            if (guard == null)
            {
                anchorGuard = camAnchor.gameObject.AddComponent<NavBookCameraAnchorGuard>();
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
                AttachAnchorGuard(cameraAnchor);
            else
                anchorGuard.Bind(this);
        }

        private void DetachAnchorGuard()
        {
            if (anchorGuard == null)
                return;
            anchorGuard.Detach();
            anchorGuard = null;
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
            if (ex != null)
                Debug.LogWarning("[RadioNav][AstroBook] GameUI.SetMode(DeviceManualMode) failed during entry: " + ex.Message);
        }

        private void CompleteStationCameraEntry(GenericCameraController controller)
        {
            Transform anchor = cameraAnchor;
            if (!isReading || !IsStationReady || anchor == null)
                return;

            AddCursorVisibilitySafe(GetService<CursorManager>());
            CollectTableCompanions();
            RestoreTableLayout();
            fourthBookKeyEdge.Synchronize(IsFourthBookKeyDown());
            focusBook = deskBook;
            if (isSlideRuleSeat && slideRule.IsNotNull())
                slideRule.TakeFromCase();
            else if (deskBook.IsNotNull())
                SwitchToTableBook(tableBook);

            if (controller == null)
                return;

            controller.DisplayCharacter = false;
            AbortActiveCameraTween();
            activeCameraTween = controller.TweenCameraTo(anchor, 0.35f);
        }

        private void UpdateLookMode(UnityEngine.Camera rayCam, bool fullInterface)
        {
            if (IsSlideRuleActive())
            {
                tableDesk.EndDrag();
                bookRmbDrag.Reset();
                ReleaseRmbLookIfActive();
                UpdateSlideRuleRmbDrag();
                return;
            }
            slideRuleRmbDrag.Reset();
            if (IsBookFocused())
            {
                tableDesk.EndDrag();
                ReleaseRmbLookIfActive();
                UpdateFocusedBookRmbDrag();
                return;
            }

            bookRmbDrag.Reset();
            if (UpdateDeskDrag(rayCam, fullInterface))
                return;
            bool wantLook = Input.GetMouseButton(1);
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

        private void ReleaseRmbLookIfActive()
        {
            if (!rmbLooking)
                return;
            rmbLooking = false;
            AddCursorVisibilitySafe(GetService<CursorManager>());
        }

        private void UpdateSlideRuleRmbDrag()
        {
            Vector3 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(1))
                slideRuleRmbDrag.Begin(mouse.x, mouse.y);

            if (Input.GetMouseButton(1))
            {
                float dx;
                float dy;
                if (slideRuleRmbDrag.Move(mouse.x, mouse.y, out dx, out dy) && slideRule.IsNotNull())
                    slideRule.PanInHands(dx, dy, Screen.height, currentFovDeg);
                return;
            }

            bool quickClick;
            if (slideRuleRmbDrag.End(out quickClick) && quickClick && slideRule.IsNotNull())
                slideRule.ReturnToCase();
        }

        /// <summary>
        /// RMB held over a book lying on the desk carries it across the tabletop; true while a book
        /// is carried (RMB elsewhere keeps looking around).
        /// </summary>
        private bool UpdateDeskDrag(UnityEngine.Camera rayCam, bool fullInterface)
        {
            if (tableDesk.IsDragging)
            {
                if (!Input.GetMouseButton(1) || rayCam == null)
                {
                    tableDesk.EndDrag();
                    return false;
                }
                tableDesk.UpdateDrag(rayCam.ScreenPointToRay(Input.mousePosition));
                return true;
            }
            if (rmbLooking || fullInterface || rayCam == null || !Input.GetMouseButtonDown(1))
                return false;
            Ray ray = rayCam.ScreenPointToRay(Input.mousePosition);
            NavigationBookController owner;
            DeskBookRig hit = PickTableBook(ray, out owner);
            if (hit == null || !tableDesk.TryBeginDrag(hit, ray))
                return false;
            hit.ClearHoverHighlight();
            return true;
        }

        private void UpdateFocusedBookRmbDrag()
        {
            Vector3 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(1))
                bookRmbDrag.Begin(mouse.x, mouse.y);

            if (Input.GetMouseButton(1))
            {
                float dx, dy;
                if (bookRmbDrag.Move(mouse.x, mouse.y, out dx, out dy) && focusBook.IsNotNull())
                {
                    focusBook.PanInHands(dx, dy, Screen.height, currentFovDeg);
                    focusBook.ClearHoverHighlight();
                }
                return;
            }

            bool quickClick;
            if (bookRmbDrag.End(out quickClick) && quickClick && focusBook.IsNotNull())
                focusBook.RequestClose();
        }

        /// <summary>RMB is moving a book: across the desk, or the one in hands.</summary>
        private bool IsRmbCarryingBook()
        {
            return tableDesk.IsDragging
                || (IsBookFocused() && bookRmbDrag.IsHeld)
                || (IsSlideRuleActive() && slideRuleRmbDrag.IsHeld);
        }

        private void HandleBookInteraction(GenericCameraController controller)
        {
            HandleBookPointer(controller, Input.mousePosition, Input.GetMouseButtonDown(0));
        }

        private void HandleBookPointer(GenericCameraController controller, Vector3 mouse, bool click)
        {
            CursorManager cursorManager = GetService<CursorManager>();
            hoveredBookTooltip = null;
            isPointerOverBook = false;
            hoveredLamp = null;
            if (!focusBook.IsNotNull())
                focusBook = deskBook;
            if (controller.IsFullInterfaceVisible)
            {
                fourthBookKeyEdge.Synchronize(IsFourthBookKeyDown());
                slideRuleActionBar.Hide();
                SetCursorDefaultSafe(cursorManager);
                return;
            }

            HandleTableHotkeys();
            if (HandleSlideRulePointerIfActive(controller, mouse, click, cursorManager))
                return;
            if (focusBook == null)
            {
                HandleCaseHoverWithoutFocus(controller, mouse, click, cursorManager);
                return;
            }

            if (IsRmbCarryingBook())
            {
                focusBook.ClearHoverHighlight();
                SetCursorHoverSafe(cursorManager);
                return;
            }

            string tip;
            if (bookActionBar.TryHandlePointer(focusBook, mouse, click, out tip))
            {
                isPointerOverBook = true;
                hoveredBookTooltip = tip;
                focusBook.ClearHoverHighlight();
                SetCursorHoverSafe(cursorManager);
                return;
            }

            UnityEngine.Camera cam = ResolveRaycastCamera(controller);
            if (cam == null)
                return;

            HandleDeskWorldRaycast(cam, mouse, click, cursorManager);
        }

        private void HandleDeskWorldRaycast(UnityEngine.Camera cam, Vector3 mouse, bool click, CursorManager cursorManager)
        {
            Ray ray = cam.ScreenPointToRay(mouse);
            NavigationBookController owner;
            DeskBookRig hovered = PickHoveredTableBook(ray, out owner);
            if (TryHoverClosedCase(ray, hovered, click, cursorManager))
                return;
            if (TryHoverLamp(ray, hovered, click, cursorManager))
                return;
            string tip;
            if (hovered != null && hovered.TryHover(ray, out tip))
            {
                isPointerOverBook = true;
                hoveredBookTooltip = tip;
                SetCursorHoverSafe(cursorManager);
                if (click)
                    ClickTableBook(hovered, owner, ray);
                return;
            }

            focusBook.ClearHoverHighlight();
            SetCursorDefaultSafe(cursorManager);
            if (click && IsBookFocused() && !focusBook.IsOpeningToReader)
                focusBook.RequestClose();
        }

        private void HandleTableHotkeys()
        {
            NavigationTableBook hotkeyBook;
            if (NavigationTableBookMath.TryGetBookForHotkey(ReadBookHotkeyDigit(), out hotkeyBook))
            {
                if (IsSlideRuleActive())
                    slideRule.ReturnToCase();
                SwitchToTableBook(hotkeyBook);
                return;
            }
            if (Input.GetKeyDown(KeyCode.Alpha5) || Input.GetKeyDown(KeyCode.Keypad5))
                ToggleSlideRuleHotkey();
        }

        private void ToggleSlideRuleHotkey()
        {
            if (!slideRule.IsNotNull())
                return;
            if (slideRule.IsActiveForReader)
            {
                slideRule.ReturnToCase();
                return;
            }
            LayDownFocusBook();
            slideRule.TakeFromCase();
        }

        private bool HandleSlideRulePointerIfActive(
            GenericCameraController controller,
            Vector3 mouse,
            bool click,
            CursorManager cursorManager)
        {
            if (!IsSlideRuleActive())
                return false;
            ClearOtherHighlights(null);
            if (Input.GetKeyDown(KeyCode.L) && slideRule.IsInHand)
                slideRule.ToggleLock();
            if (slideRuleRmbDrag.IsHeld)
            {
                SetCursorHoverSafe(cursorManager);
                return true;
            }
            string lang = BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage());
            string tip;
            if (slideRuleActionBar.TryHandlePointer(slideRule, mouse, click, lang, out tip))
            {
                hoveredBookTooltip = tip;
                SetCursorHoverSafe(cursorManager);
                return true;
            }
            UnityEngine.Camera cam = ResolveRaycastCamera(controller);
            if (cam != null && slideRule.TryHandleInHandPointer(
                cam.ScreenPointToRay(mouse), mouse, click, Input.GetMouseButton(0), Input.GetMouseButtonUp(0), lang, out tip))
            {
                hoveredBookTooltip = tip;
                SetCursorHoverSafe(cursorManager);
                return true;
            }
            SetCursorDefaultSafe(cursorManager);
            return true;
        }

        private void HandleCaseHoverWithoutFocus(
            GenericCameraController controller,
            Vector3 mouse,
            bool click,
            CursorManager cursorManager)
        {
            UnityEngine.Camera cam = ResolveRaycastCamera(controller);
            if (cam == null || !TryHoverClosedCase(cam.ScreenPointToRay(mouse), null, click, cursorManager))
                SetCursorDefaultSafe(cursorManager);
        }

        private bool TryHoverClosedCase(Ray ray, DeskBookRig hoveredBook, bool click, CursorManager cursorManager)
        {
            if (IsBookFocused() || !slideRule.IsNotNull())
                return false;
            string lang = BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage());
            float caseDist;
            string tip;
            if (!slideRule.TryHoverClosedCase(ray, lang, out caseDist, out tip))
                return false;
            float bookDist;
            if (hoveredBook != null && hoveredBook.TryRaycastDistance(ray, out bookDist) && bookDist < caseDist)
                return false;
            ClearOtherHighlights(null);
            hoveredBookTooltip = tip;
            SetCursorHoverSafe(cursorManager);
            if (click)
            {
                LayDownFocusBook();
                slideRule.TakeFromCase();
            }
            return true;
        }

        /// <summary>RMB tap on the wall lamp swings it aside or back (a longer hold keeps looking around).</summary>
        private void StepLampTap()
        {
            DeskLampRig tapped = lampTap.Step(hoveredLamp, Input.GetMouseButtonDown(1), Input.GetMouseButtonUp(1), Time.unscaledTime);
            // Only flips a bool, so a lamp destroyed mid-press is harmless here.
            tapped.OrNull()?.ToggleStowed();
        }

        /// <summary>Wall lamp under the pointer (unless a book is nearer or in hands): LMB switches it.</summary>
        private bool TryHoverLamp(Ray ray, DeskBookRig hoveredBook, bool click, CursorManager cursorManager)
        {
            if (IsBookFocused())
                return false;
            float lampDist;
            DeskLampRig lamp = DeskLampRig.Pick(ray, out lampDist);
            float bookDist;
            if (lamp == null || (hoveredBook.IsNotNull() && hoveredBook.TryRaycastDistance(ray, out bookDist) && bookDist < lampDist))
                return false;
            if (hoveredBook.IsNotNull())
                hoveredBook.ClearHoverHighlight();
            hoveredLamp = lamp;
            hoveredBookTooltip = lamp.Tooltip(BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage()));
            SetCursorHoverSafe(cursorManager);
            if (click)
                lamp.ToggleLight();
            return true;
        }

        private DeskBookRig PickHoveredTableBook(Ray ray, out NavigationBookController owner)
        {
            DeskBookRig hovered = PickTableBook(ray, out owner);
            ClearOtherHighlights(hovered);
            // A spread lying on the desk becomes the focus on hover (its action bar follows the
            // pointer) unless another volume is in hands.
            if (hovered != null && !ReferenceEquals(hovered, focusBook) && hovered.IsLyingOpenOnDesk && !IsBookFocused())
                FocusDeskSpread(hovered);
            return hovered;
        }

        private void ClickTableBook(DeskBookRig hovered, NavigationBookController owner, Ray ray)
        {
            if (ReferenceEquals(hovered, focusBook) && !hovered.IsRestingClosed)
            {
                hovered.TryClick(ray);
                return;
            }
            if (hovered.IsRestingClosed)
            {
                OpenFromPile(hovered, owner);
                return;
            }
            if (hovered.IsLyingOpenOnDesk)
            {
                LayDownFocusBook();
                FocusDeskSpread(hovered);
                hovered.TryClick(ray);
            }
        }

        /// <summary>Makes a spread lying on the desk the focus (its action bar follows it).</summary>
        private void FocusDeskSpread(DeskBookRig spread)
        {
            focusBook = spread;
        }

        private void ClearOtherHighlights(DeskBookRig keep)
        {
            if (deskBook.IsNotNull() && !ReferenceEquals(deskBook, keep))
                deskBook.ClearHoverHighlight();
            for (int i = 0; i < tableCompanions.Count; i++)
            {
                DeskBookRig book = tableCompanions[i].IsNotNull() ? tableCompanions[i].deskBook : null;
                if (book.IsNotNull() && !ReferenceEquals(book, keep))
                    book.ClearHoverHighlight();
            }
        }

        private void SyncBookActionBar(GenericCameraController controller, UnityEngine.Camera rayCam)
        {
            if (IsSlideRuleActive())
            {
                bookActionBar.Hide();
                bool allowRuleUi = isReading && !slideRuleRmbDrag.IsHeld && !controller.IsFullInterfaceVisible;
                string lang = BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage());
                slideRuleActionBar.SyncAndLayout(transform, slideRule, allowRuleUi, lang);
                return;
            }
            slideRuleActionBar.Hide();
            bool allowUi = isReading && !bookRmbDrag.IsHeld && !controller.IsFullInterfaceVisible;
            bookActionBar.SyncAndLayout(
                transform,
                focusBook,
                rayCam,
                allowUi,
                isPointerOverBook,
                Input.mousePosition,
                Time.unscaledDeltaTime);
        }

        private void HandleReadingWheelScroll(GenericCameraController controller, float scroll)
        {
            if (controller.IsFullInterfaceVisible)
                return;
            if (IsSlideRuleActive())
            {
                slideRule.AdjustReadingZoom(scroll);
                return;
            }
            if (IsBookFocused())
            {
                focusBook.AdjustReadingZoom(scroll);
                return;
            }
            StepWheelZoom(scroll);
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
            nearClipLease.Lease(ResolvePrimaryCamera(controller));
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
            return (mainCam.OrNull()?.Camera).OrNull() ?? UnityEngine.Camera.main;
        }

        private UnityEngine.Camera ResolveRaycastCamera(GenericCameraController controller)
        {
            GameMainCamera mainCam = controller != null ? controller.MainCamera : GameMainCamera.Instance;
            UnityEngine.Camera fallbackCam = cachedMainCamera != null ? cachedMainCamera : UnityEngine.Camera.main;
            return (mainCam.OrNull()?.InteriorCamera.OrNull()?.Camera).OrNull() ?? fallbackCam;
        }

        private void UpdateControllerTooltip()
        {
            if (!isReading || rmbLooking || string.IsNullOrEmpty(hoveredBookTooltip))
            {
                HideTooltip();
                return;
            }

            tooltip.Show(transform, hoveredBookTooltip, OverlayStyle.Ink, false);
        }

        private void HideTooltip()
        {
            tooltip.Hide();
        }

        private void ExitStationState(GenericCameraController controller, bool fromTeardown, bool stopCharacterAction)
        {
            CacheCurrentDofTarget();
            crewVisibility?.RestoreAll();
            if (!isReading)
            {
                if (RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(isReading, fromTeardown, pendingHandoffRestore))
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
                    ref isReading,
                    () => DetachCameraTargetForTeardown(controller),
                    () => ResetReadingStateForExit(controller, true),
                    () => RadioDirectionFinderController.TryForceExitGameCamera(ownedProxy, controller, character, true),
                    () => NavigationBookInstaller.ScheduleDeferredCameraExit(
                        ownedProxy,
                        controller,
                        character,
                        () => CompletePendingHandoffRestoreIfStillNeeded(controller)));
            }
            else
            {
                isReading = false;
                ResetReadingStateForExit(controller, false);
                AbortActiveCameraTween();
                if (stopCharacterAction && IsReadingNavBookAction(character))
                    character.StopCurrentAction();
            }

            activeOperator = null;
            activeController = null;
        }

        private void ResetReadingStateForExit(GenericCameraController controller, bool fromTeardown)
        {
            rmbLooking = false;
            bookRmbDrag.Reset();
            slideRuleRmbDrag.Reset();
            hoveredBookTooltip = null;
            isPointerOverBook = false;
            HideTooltip();
            bookActionBar.Hide();
            slideRuleActionBar.Hide();
            ResetTableBooks();
            SetSeatColliderEnabled(true);

            RestoreSharedCameraAndUiOnExit(controller, fromTeardown);

            if (cameraAnchor != null)
                cameraAnchor.localRotation = baseLocalRotation;
        }

        private void RestoreSharedCameraAndUiOnExit(GenericCameraController controller, bool fromTeardown)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            bool inGeneric = IsMainCameraInGenericMode(mainCam);
            bool isOurs = IsStillOurExternalController(controller);
            bool healthyTransitionAway = RadioDirectionFinderController.IsHealthyTransitionAwayFromProxy(mainCam, externalProxy);

            pendingHandoffRestore = RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(
                fromTeardown, inGeneric, isOurs, healthyTransitionAway);
            bool restoreSharedCamera = RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(
                fromTeardown, inGeneric, isOurs);

            if (hasRestoredFov)
            {
                if (restoreSharedCamera)
                    SetCameraFov(controller, restoredFovDeg);
                hasRestoredFov = false;
                nearClipLease.Release();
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
                    fromTeardown, inGeneric, isOurs, gameUI.CurrentMode == GameUI.Mode.DeviceManualMode);
                if (restoreUi)
                {
                    GameUI.Mode restoreUiMode = previousUiMode;
                    TryRunStep(() => RestoreGameUiMode(gameUI, restoreUiMode), "GameUI.SetMode");
                }
            }
        }

        private void CheckPendingHandoffRestoreFallback()
        {
            if (isReading || !pendingHandoffRestore)
                return;

            GameMainCamera mainCam = ResolveMainCamera(activeController);
            if (!RadioDirectionFinderController.IsProxyOwningGenericCamera(mainCam, externalProxy))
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

        private void CompletePendingHandoffRestoreIfStillNeeded(GenericCameraController controller)
        {
            if (pendingHandoffRestore)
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
                nearClipLease.Release();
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
                TryRunStep(() => RestoreGameUiMode(gameUI, restoreUiMode), "GameUI.SetMode");
            }
        }

        private void ClearMapSuspendedSession(bool clearMapDescriptor)
        {
            PlayableCharacter suspended = mapSuspendedOperator;
            mapSuspendedOperator = null;
            if (IsReadingNavBookAction(suspended))
                suspended.StopCurrentAction();

            if (!clearMapDescriptor || externalProxy == null)
                return;

            GameMainCamera mainCam = GameMainCamera.Instance;
            if (mainCam.IsNull() || mainCam.MapController == null)
                return;

            CameraModeDescriptor? prev = mainCam.MapController.PreviousCameraModeDescriptor;
            if (prev.HasValue && ReferenceEquals(prev.Value.ExternalController, externalProxy))
                mainCam.MapController.PreviousCameraModeDescriptor = null;
        }

        private bool ShouldExitUnexpectedly(GenericCameraController controller)
        {
            GameMainCamera mainCam = ResolveMainCamera(controller);
            return RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                isReading,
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

        private static bool IsMainCameraInGenericMode(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return false;
            return mainCam.CurrentMode == CameraMode.Generic;
        }

        private bool IsStillOurExternalController(GenericCameraController controller)
        {
            if (controller == null)
                return false;
            if (externalProxy == null)
                return false;
            return ReferenceEquals(controller.ExternalController, externalProxy);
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

        private void DetachCameraTargetForTeardown(GenericCameraController controller)
        {
            RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                AbortActiveCameraTween,
                () => TryRunStep(() => SnapshotCameraPoseForDetach(controller), "MoveCameraTo(pose)"),
                () => TryRunStep(() => ClearCameraTransformTarget(controller), "MoveCameraTo(null)"));
        }

        private void SnapshotCameraPoseForDetach(GenericCameraController controller)
        {
            if (controller == null || !IsStillOurExternalController(controller))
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
            if (controller != null && IsStillOurExternalController(controller))
                controller.MoveCameraTo((Transform)null);
        }

        private void AbortActiveCameraTween()
        {
            if (activeCameraTween != null)
            {
                activeCameraTween.Abort();
                activeCameraTween = null;
            }
        }

        private void CacheCurrentDofTarget()
        {
            if (this.IsNotNull())
                lastValidDofTarget = DOFTarget;
        }

        private void TickCrewVisibilityPoll()
        {
            crewPollTimer -= Time.unscaledDeltaTime;
            if (crewPollTimer > 0f)
                return;
            crewPollTimer = 0.25f;
            RefreshObstructingCrew();
        }

        private void EnsureCrewVisibility()
        {
            if (crewVisibility != null)
                return;
            crewVisibility = new RadioDFCrewVisibility<PlayableCharacter, Renderer>(
                ch => ch.IsNotNull(),
                r => r.IsNotNull(),
                (ch, buf) => ch.GetComponentsInChildren(true, buf),
                r => r.enabled,
                (r, en) => r.enabled = en,
                SubscribeCharacterRenderers,
                UnsubscribeCharacterRenderers);
        }

        private void RefreshObstructingCrew()
        {
            if (cameraAnchor == null)
                return;

            EnsureCrewVisibility();
            Vector3 camPos = cameraAnchor.position;
            Transform navTable = cameraAnchor.parent;
            crewVisibility.Prune(activeOperator, ch => IsCrewObstructing(ch, camPos, navTable, true));

            PlayerCrew crew = GetService<PlayerCrew>();
            PlayableCharacter[] chars = crew.OrNull()?.Characters;
            if (!crew.IsNotNull() || chars == null)
                return;

            for (int i = 0; i < chars.Length; i++)
            {
                PlayableCharacter ch = chars[i];
                if (!ch.IsNotNull()
                    || ReferenceEquals(ch, activeOperator)
                    || crewVisibility.IsHidden(ch)
                    || !IsCrewObstructing(ch, camPos, navTable, false))
                    continue;
                crewVisibility.HideCharacter(ch);
            }
        }

        private static bool IsCrewObstructing(
            PlayableCharacter ch,
            Vector3 camPos,
            Transform navTable,
            bool currentlyHidden)
        {
            InteractableSlot slot = ch.InteractableSlot;
            bool occupiesTableSlot = slot.IsNotNull() && navTable != null && slot.transform.IsChildOf(navTable);
            Vector3 charPos = ch.transform.position;
            return RadioDFPoseMath.ShouldHideObstructingCrew(
                camPos.x, camPos.y, camPos.z,
                charPos.x, charPos.y, charPos.z,
                occupiesTableSlot, currentlyHidden);
        }

        private void OnHiddenCharacterRenderersChanged(Character changed)
        {
            if (changed is PlayableCharacter pc && pc.IsNotNull())
                crewVisibility?.HandleRenderersChanged(pc);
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

        private static float ReadAxisValue(ResourceLink<InputAxis> axisLink)
        {
            if (axisLink == null)
                return 0f;
            InputAxis asset = axisLink.Asset;
            return asset != null ? asset.Value : 0f;
        }

        private static float GetLookSensitivity()
        {
            ControlSettings settings = GetService<UserSettings>().OrNull()?.ControlSettings;
            return settings != null ? settings.cameraLookSensitivity : 1f;
        }

        private static bool GetInvertMouse()
        {
            ControlSettings settings = GetService<UserSettings>().OrNull()?.ControlSettings;
            if (settings == null)
                return false;
            return settings.invertMouse;
        }

        private void AddCursorVisibilitySafe(CursorManager cursorManager)
        {
            if (cursorManager == null)
                return;
            cursorManager.AddCursorVisibilityFlag(this);
        }

        private static void SetCursorHoverSafe(CursorManager cursorManager)
        {
            if (cursorManager == null)
                return;
            cursorManager.SetHoverCursor();
        }

        private static void SetCursorDefaultSafe(CursorManager cursorManager)
        {
            if (cursorManager == null)
                return;
            cursorManager.SetDefaultCursor();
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

        private static GenericCameraController ResolveGenericController(
            GameMainCamera mainCam,
            GenericCameraController fallback)
        {
            if (mainCam != null)
            {
                GenericCameraController fromCam = mainCam.GenericController;
                if (fromCam != null)
                    return fromCam;
            }
            return fallback;
        }

        private static void RestoreGameUiMode(GameUI gameUI, GameUI.Mode mode)
        {
            if (gameUI == null)
                return;
            gameUI.SetMode(mode);
        }

        private static bool IsReadingNavBookAction(PlayableCharacter character)
        {
            if (character == null)
                return false;
            return character.Action is ReadNavigationBookAction;
        }

        private static void TryRunStep(Action step, string stepName)
        {
            try
            {
                step?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[RadioNav][AstroBook] " + stepName + " failed during exit: " + ex.Message);
            }
        }

        private static T GetService<T>() where T : class
        {
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<T>() : null;
        }

        /// <summary>
        /// Two stations share the Navigation Table (manual + almanac): returns the one being read,
        /// else the M.Dv. Nr. 655 station, else any.
        /// </summary>
        internal static NavigationBookController FindPreferred()
        {
            NavigationBookController[] all = FindObjectsOfType<NavigationBookController>();
            NavigationBookController fallback = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].isReading)
                    return all[i];
                if (fallback == null || all[i].tableBook == NavigationTableBook.AstroManual)
                    fallback = all[i];
            }
            return fallback;
        }

        public static string ProbeAimAtBook()
        {
            NavigationBookController ctrl = FindPreferred();
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null || cam.FPPController == null)
                return "missing-controller-or-fpp";

            PlayableCharacter ch = cam.FPPController.Character;
            if (ch == null)
                return "no-fpp-character";

            Vector3 targetWorld = ctrl.transform.position + new Vector3(0f, 0.03f, 0f);
            Vector3 standWorld = ctrl.transform.parent != null
                ? ctrl.transform.parent.TransformPoint(new Vector3(0.42f, -1.33f, ctrl.transform.localPosition.z))
                : ctrl.transform.position + new Vector3(0.55f, -0.88f, 0f);
            NavMeshNavigator nav = ch.Navigator;
            if (nav.IsNotNull())
                nav.Warp(standWorld, LayerLookupMode.Auto);
            ch.transform.position = standWorld;

            Vector3 headPos = ch.transform.position + new Vector3(0f, 1.48f, 0f);
            Vector3 localDir = ch.transform.InverseTransformDirection((targetWorld - headPos).normalized);
            float yaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 65f);

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo fx = typeof(FPPCameraController).GetField("fppX", flags);
            FieldInfo fy = typeof(FPPCameraController).GetField("fppY", flags);
            fx?.SetValue(cam.FPPController, yaw);
            fy?.SetValue(cam.FPPController, pitch);

            RaycastSelectable hov = RaycastSelectable.hoveredSelectable;
            return string.Format("aimed yaw={0:F1} pitch={1:F1} hovered={2}", yaw, pitch, hov != null ? hov.name : "null");
        }

        public static string ProbeEnterStation()
        {
            NavigationBookController[] all = FindObjectsOfType<NavigationBookController>();
            NavigationBookActivator activator = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].isSlideRuleSeat)
                {
                    activator = all[i].GetComponent<NavigationBookActivator>();
                    if (activator != null)
                        break;
                }
            }
            return ActivateSeatProbe(activator);
        }

        public static string ProbeEnterSlideRule()
        {
            NavigationBookController[] all = FindObjectsOfType<NavigationBookController>();
            NavigationBookActivator activator = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].isSlideRuleSeat)
                {
                    activator = all[i].GetComponent<NavigationBookActivator>();
                    break;
                }
            }
            return ActivateSeatProbe(activator);
        }

        public static string ProbeSlideRuleAction(string action)
        {
            NavigationBookController ctrl = FindPreferred();
            SlideRuleRig rig = ctrl != null && ctrl.slideRule.IsNotNull() ? ctrl.slideRule : FindObjectOfType<SlideRuleRig>();
            return rig != null ? rig.ProbeAction(action) : "missing-rule";
        }

        private static string ActivateSeatProbe(NavigationBookActivator activator)
        {
            GameMainCamera cam = GameMainCamera.Instance;
            if (activator == null || cam == null || cam.FPPController == null)
                return "missing-activator-or-fpp";
            PlayableCharacter ch = cam.FPPController.Character;
            if (ch == null)
                return "no-character";

            ReadNavigationBookAction template = new ReadNavigationBookAction(activator);
            ActionStateData state = template.GetState(activator, ch, false, true, default(ActionContext));
            if (state.ActionState != ActionState.Enabled)
                return "state=" + state.ActionState;

            CharacterAction instance = template.Duplicate(activator);
            instance.IsDirectPlayerOrder = true;
            instance.AddCharacter(ch);
            if (instance.Stage != CharacterActionStage.Completed && ch.ActionQueue != null)
                ch.ActionQueue.ResetAndAddPreStarted(instance);
            return "entered mode=" + cam.CurrentMode + " target=" + cam.TransitionTargetMode;
        }

        public static string ProbeBookAction(string action)
        {
            NavigationBookController ctrl = FindPreferred();
            if (ctrl == null)
                return "missing-book";
            // Acts on the volume the action bar drives (the focus may be another table book).
            DeskBookRig target = ctrl.focusBook != null ? ctrl.focusBook : ctrl.deskBook;
            if (!target.IsNotNull())
                return "missing-book";
            return target.ProbeAction(action);
        }

        /// <summary>
        /// Live probe for the multi-book desk: from the station being read, brings another table volume
        /// into hands through the same path as its digit hotkey (from the pile or off the desk).
        /// <paramref name="which"/> is a <see cref="NavigationTableBook"/> name.
        /// </summary>
        public static string ProbeOpenTableBook(string which)
        {
            NavigationTableBook wanted;
            if (!TryParseTableBook(which, out wanted))
                return "bad-book";
            NavigationBookController reader = FindPreferred();
            if (reader == null || !reader.isReading)
                return "not-reading";
            NavigationBookController owner = reader.FindTableOwner(wanted);
            if (owner == null)
                return "missing-companion";
            if (!reader.SwitchToTableBook(wanted))
                return "busy";
            return "focus=" + owner.tableBook + DescribeDeskSpots(reader);
        }

        private static bool TryParseTableBook(string which, out NavigationTableBook book)
        {
            book = NavigationTableBook.AstroManual;
            if (string.IsNullOrEmpty(which))
                return false;
            try
            {
                book = (NavigationTableBook)Enum.Parse(typeof(NavigationTableBook), which, true);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string DescribeDeskSpots(NavigationBookController reader)
        {
            string s = DescribeDeskBook(reader);
            for (int i = 0; i < reader.tableCompanions.Count; i++)
            {
                NavigationBookController c = reader.tableCompanions[i];
                if (c.IsNotNull() && c.deskBook.IsNotNull())
                    s += DescribeDeskBook(c);
            }
            return s;
        }

        private static string DescribeDeskBook(NavigationBookController c)
        {
            Vector3 p = c.deskBook.transform.localPosition;
            return " " + c.tableBook + ":" + c.deskBook.State
                + "@" + p.x.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + "," + p.y.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + "," + p.z.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + "#" + c.deskBook.StackOrder;
        }

        /// <summary>
        /// Probe: runs the reader's pointer path (hover, optional LMB click) at a point of the named
        /// volume - <paramref name="u"/> across the spread (-1 left edge .. 1 right edge),
        /// <paramref name="v"/> along the page (-1 bottom .. 1 top) - as if the mouse were there.
        /// </summary>
        public static string ProbePointerAtBook(string which, float u, float v, bool click)
        {
            NavigationTableBook wanted;
            if (!TryParseTableBook(which, out wanted))
                return "bad-book";
            NavigationBookController reader = FindPreferred();
            if (reader == null || !reader.isReading || reader.activeController == null)
                return "not-reading";
            NavigationBookController owner = reader.FindTableOwner(wanted);
            UnityEngine.Camera cam = reader.ResolveRaycastCamera(reader.activeController);
            if (owner == null || cam == null)
                return "missing";
            Vector3 screen = cam.WorldToScreenPoint(owner.deskBook.GetSpreadPoint(u, v));
            reader.HandleBookPointer(reader.activeController, screen, click);
            return "screen=" + Mathf.RoundToInt(screen.x) + "," + Mathf.RoundToInt(screen.y)
                + " over=" + reader.isPointerOverBook + " tip=" + reader.hoveredBookTooltip
                + " focus=" + (reader.focusBook != null ? reader.focusBook.name : "-")
                + " spread=" + owner.deskBook.CurrentSpread + DescribeDeskSpots(reader);
        }

        /// <summary>Probe: points the reading pointer at the navigation table lamp (optionally clicks).</summary>
        public static string ProbePointerAtLamp(bool click)
        {
            NavigationBookController reader = FindPreferred();
            if (reader == null || !reader.isReading || reader.activeController == null)
                return "not-reading";
            DeskLampRig lamp = DeskLampRig.Find("nav");
            UnityEngine.Camera cam = reader.ResolveRaycastCamera(reader.activeController);
            if (lamp == null || cam == null)
                return "missing";
            Vector3 screen = cam.WorldToScreenPoint(lamp.WorldCenter);
            reader.HandleBookPointer(reader.activeController, screen, click);
            return "screen=" + Mathf.RoundToInt(screen.x) + "," + Mathf.RoundToInt(screen.y)
                + " tip=" + reader.hoveredBookTooltip + " lit=" + lamp.IsLit + " stowed=" + lamp.IsStowed;
        }

        /// <summary>Probe: drags the named lying volume so its pivot moves by (dx, dz) metres in table space.</summary>
        public static string ProbeDragTableBook(string which, float dx, float dz)
        {
            NavigationTableBook wanted;
            if (!TryParseTableBook(which, out wanted))
                return "bad-book";
            NavigationBookController reader = FindPreferred();
            if (reader == null || !reader.isReading)
                return "not-reading";
            NavigationBookController owner = reader.FindTableOwner(wanted);
            if (owner == null || owner.deskBook == null || !owner.deskBook.CanDragOnDesk)
                return "not-draggable";
            owner.deskBook.SetDragged(true);
            owner.deskBook.MoveDeskPivot(owner.deskBook.DeskPivotLocal + new Vector3(dx, 0f, dz));
            owner.deskBook.SetDragged(false);
            return "ok" + DescribeDeskSpots(reader);
        }

        public static string ProbeRequestExit()
        {
            NavigationBookController ctrl = FindPreferred();
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null || cam.GenericController == null)
                return "not-in-generic";

            ctrl.OnUserExitRequest();
            PlayableCharacter ch = cam.GenericController.Character;
            cam.SetFPPController(ch, CameraTransitionType.FadeInOut, true);
            return "exited";
        }
    }
}
