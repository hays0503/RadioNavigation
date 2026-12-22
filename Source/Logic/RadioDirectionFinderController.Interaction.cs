using System;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.UI;
using UnityEngine;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class RadioDirectionFinderController
    {
        private void UpdateLookMode()
        {
            if (IsBookFocused() || IsNotepadFocused())
            {
                if (rmbLooking)
                {
                    rmbLooking = false;
                    AddCursorVisibilitySafe(GetService<CursorManager>());
                }
                UpdateFocusedItemRmbDrag();
                return;
            }

            bookRmbDrag.Reset();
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

        private void UpdateFocusedItemRmbDrag()
        {
            Vector3 mouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(1))
                bookRmbDrag.Begin(mouse.x, mouse.y);

            if (Input.GetMouseButton(1))
            {
                float dx, dy;
                if (bookRmbDrag.Move(mouse.x, mouse.y, out dx, out dy))
                    ApplyFocusedItemPan(dx, dy);
                return;
            }

            bool quickClick;
            if (bookRmbDrag.End(out quickClick) && quickClick)
                PutDownFocusedItem();
        }

        private void ApplyFocusedItemPan(float dx, float dy)
        {
            if (IsNotepadFocused())
            {
                deskNotepad.PanInHands(dx, dy, Screen.height, currentFovDeg);
                return;
            }
            if (deskBook.IsNotNull())
            {
                deskBook.PanInHands(dx, dy, Screen.height, currentFovDeg);
                deskBook.ClearHoverHighlight();
            }
        }

        private void PutDownFocusedItem()
        {
            if (IsNotepadFocused())
            {
                deskNotepad.RequestPutDown();
                return;
            }
            if (deskBook.IsNotNull())
                deskBook.RequestClose();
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
            hoveredBookTooltip = null;
            isPointerOverBook = false;
            isPointerOverNotepad = false;
            hoveredLamp = null;
            if (controller.IsFullInterfaceVisible || (receiverRig == null && !IsBookFocused()))
            {
                hoveredKind = T3ControlKind.None;
                activeDragKind = T3ControlKind.None;
                SetCursorDefaultSafe(cursorManager);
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
            if (TryHandleDeskOverlays(cursorManager))
                return;
            if (TryHandleFocusedBookModal(ray, cursorManager))
                return;
            if (TryHandleFocusedNotepadModal(ray, cursorManager))
                return;

            HandleNearestDeskOrControlHit(ray, cursorManager);
        }

        private bool TryHandleDeskOverlays(CursorManager cursorManager)
        {
            if ((IsBookFocused() || IsNotepadFocused()) && bookRmbDrag.IsHeld)
            {
                hoveredKind = T3ControlKind.None;
                hoveredBookTooltip = null;
                if (deskBook.IsNotNull())
                    deskBook.ClearHoverHighlight();
                SetCursorHoverSafe(cursorManager);
                return true;
            }

            bool click = Input.GetMouseButtonDown(0);
            string tip;

            // Dispatch screen-space overlays strictly by canvas sortingOrder (notepad 10019 > book 10018).
            if (deskNotepad.IsNotNull() && !IsBookFocused()
                && notepadActionBar.TryHandlePointer(deskNotepad, Input.mousePosition, click, ResolveCurrentLanguage(), out tip))
            {
                isPointerOverNotepad = true;
                hoveredKind = T3ControlKind.None;
                hoveredBookTooltip = tip;
                if (deskBook.IsNotNull())
                    deskBook.ClearHoverHighlight();
                SetCursorHoverSafe(cursorManager);
                return true;
            }

            if (deskBook.IsNotNull() && !IsNotepadFocused()
                && bookActionBar.TryHandlePointer(deskBook, Input.mousePosition, click, out tip))
            {
                isPointerOverBook = true;
                hoveredKind = T3ControlKind.None;
                hoveredBookTooltip = tip;
                deskBook.ClearHoverHighlight();
                SetCursorHoverSafe(cursorManager);
                return true;
            }

            return false;
        }

        private bool TryHandleFocusedNotepadModal(Ray ray, CursorManager cursorManager)
        {
            if (!IsNotepadFocused())
                return false;

            if (deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();

            string padTip;
            float unusedDist;
            if (deskNotepad.TryHover(ray, ResolveCurrentLanguage(), out padTip, out unusedDist))
            {
                isPointerOverNotepad = true;
                hoveredKind = T3ControlKind.None;
                hoveredBookTooltip = padTip;
                SetCursorHoverSafe(cursorManager);
                return true;
            }

            hoveredKind = T3ControlKind.None;
            SetCursorDefaultSafe(cursorManager);
            if (Input.GetMouseButtonDown(0))
                deskNotepad.RequestPutDown();
            return true;
        }

        private bool TryHandleFocusedBookModal(Ray ray, CursorManager cursorManager)
        {
            if (!deskBook.IsNotNull() || !deskBook.IsReadingOrTransitioning)
                return false;

            string bookTip;
            if (deskBook.TryHover(ray, out bookTip))
            {
                isPointerOverBook = true;
                hoveredKind = T3ControlKind.None;
                hoveredBookTooltip = bookTip;
                SetCursorHoverSafe(cursorManager);
                if (Input.GetMouseButtonDown(0))
                    deskBook.TryClick(ray);
                return true;
            }

            hoveredKind = T3ControlKind.None;
            SetCursorDefaultSafe(cursorManager);
            if (Input.GetMouseButtonDown(0) && !deskBook.IsOpeningToReader)
                deskBook.RequestClose();
            return true;
        }

        private void HandleNearestDeskOrControlHit(Ray ray, CursorManager cursorManager)
        {
            float bookDist;
            DeskBookRig candidateBook = PickClosestDeskBook(ray, out bookDist);
            bool hitBook = candidateBook != null;

            string padTip = null;
            float padDist = float.MaxValue;
            bool hitPad = deskNotepad.IsNotNull()
                && deskNotepad.TryHover(ray, ResolveCurrentLanguage(), out padTip, out padDist);

            T3ControlKind ctrlKind;
            float ctrlDist;
            bool hitCtrl = TryPickControlHit(ray, out ctrlKind, out ctrlDist);

            float nearestOther = Math.Min(hitBook ? bookDist : float.MaxValue,
                Math.Min(hitPad ? padDist : float.MaxValue, hitCtrl ? ctrlDist : float.MaxValue));
            if (TryApplyLampHit(ray, nearestOther, cursorManager))
                return;

            if (hitBook && bookDist <= padDist && bookDist <= ctrlDist && TryApplyDeskBookHit(candidateBook, ray, cursorManager))
                return;

            if (hitPad && padDist <= ctrlDist)
            {
                ApplyDeskNotepadHit(padTip, cursorManager);
                return;
            }

            if (hitCtrl)
            {
                ApplyControlHit(ctrlKind, cursorManager);
                return;
            }

            ClearWorldHover(cursorManager);
        }

        /// <summary>RMB tap on the wall lamp swings it aside or back (a longer hold keeps looking around).</summary>
        private void StepLampTap()
        {
            DeskLampRig tapped = lampTap.Step(hoveredLamp, Input.GetMouseButtonDown(1), Input.GetMouseButtonUp(1), Time.unscaledTime);
            // Only flips a bool, so a lamp destroyed mid-press is harmless here.
            tapped.OrNull()?.ToggleStowed();
        }

        /// <summary>Wall lamp nearer than any desk item or control: LMB switches it.</summary>
        private bool TryApplyLampHit(Ray ray, float nearestOther, CursorManager cursorManager)
        {
            float lampDist;
            DeskLampRig lamp = DeskLampRig.Pick(ray, out lampDist);
            if (lamp == null || lampDist >= nearestOther)
                return false;
            if (deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();
            hoveredKind = T3ControlKind.None;
            hoveredLamp = lamp;
            hoveredBookTooltip = lamp.Tooltip(BookNavigationState.ResolveLanguageCode(ResolveCurrentLanguage()));
            SetCursorHoverSafe(cursorManager);
            if (Input.GetMouseButtonDown(0))
                lamp.ToggleLight();
            return true;
        }

        private DeskBookRig PickClosestDeskBook(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            DeskBookRig closest = null;
            float candidateDistance;
            if (navigationDeskBook.IsNotNull() && navigationDeskBook.TryRaycastDistance(ray, out candidateDistance))
            {
                closest = navigationDeskBook;
                distance = candidateDistance;
            }
            if (okmDeskBook.IsNotNull() && okmDeskBook.TryRaycastDistance(ray, out candidateDistance) && candidateDistance < distance)
            {
                closest = okmDeskBook;
                distance = candidateDistance;
            }
            return closest;
        }

        // The receiver end of a Type II desk is out of reach from the cipher stool.
        public bool OpenEnigmaBook(bool receiver)
        {
            if (!enigmaView || !isSeated || IsBookFocused()) return false;
            var target = receiver ? navigationDeskBook : okmDeskBook;
            if (!target.IsNotNull() || !target.PickUpAndOpen()) return false;
            deskBook = target;
            deskBook.AdjustReadingZoom(-.2f);
            return true;
        }

        // Called only after the cipher desk has ruled out a hit on the machine or its paperwork.
        public string PointEnigmaBook(Ray ray, bool click)
        {
            if (!enigmaView || !isSeated || IsBookFocused()) return null;
            DeskBookRig target = PickClosestDeskBook(ray, out _);
            if (target == null || !target.TryHover(ray, out string tip)) return null;
            if (click && target.TryClick(ray))
            {
                deskBook = target;
                // Fit the bottom of the spread within the cipher seat's narrower view.
                deskBook.AdjustReadingZoom(-.2f);
            }
            return tip;
        }

        private bool TryApplyDeskBookHit(DeskBookRig target, Ray ray, CursorManager cursorManager)
        {
            if (target == null) return false;
            if (deskBook != target && deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();
            string bookTip;
            if (!target.TryHover(ray, out bookTip))
                return false;
            deskBook = target;

            isPointerOverBook = true;
            hoveredKind = T3ControlKind.None;
            hoveredBookTooltip = bookTip;
            SetCursorHoverSafe(cursorManager);
            if (Input.GetMouseButtonDown(0))
                deskBook.TryClick(ray);
            return true;
        }

        private void ApplyDeskNotepadHit(string padTip, CursorManager cursorManager)
        {
            if (deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();
            isPointerOverNotepad = true;
            hoveredKind = T3ControlKind.None;
            hoveredBookTooltip = padTip;
            SetCursorHoverSafe(cursorManager);
            if (Input.GetMouseButtonDown(0))
                deskNotepad.RequestPickUp();
        }

        private void ApplyControlHit(T3ControlKind ctrlKind, CursorManager cursorManager)
        {
            if (deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();
            hoveredKind = ctrlKind;
            int hoveredTube = T3PLLa38ControlMath.GetTubeIndex(hoveredKind);
            if (hoveredTube >= 0 && !receiverRig.IsTubeFaulty(hoveredTube))
                SetCursorDefaultSafe(cursorManager);
            else
                SetCursorHoverSafe(cursorManager);
            ProcessHoveredInput();
        }

        private void ClearWorldHover(CursorManager cursorManager)
        {
            hoveredKind = T3ControlKind.None;
            if (deskBook.IsNotNull())
                deskBook.ClearHoverHighlight();
            SetCursorDefaultSafe(cursorManager);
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

        private void HandleHelpHotkey(GenericCameraController controller)
        {
            bool hDown = Input.GetKey(KeyCode.H);
            bool allowUi = isSeated && !rmbLooking && !controller.IsFullInterfaceVisible;
            string lang = ResolveCurrentLanguage();
            dfHelpPanel.SyncSeatedVisibility(allowUi, lang);
            if (!allowUi)
            {
                helpKeyEdge.Synchronize(hDown);
                return;
            }
            if (!helpKeyEdge.Advance(hDown))
                return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)
                || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                return;

            dfHelpPanel.Toggle(lang);
            dfHelpPanel.SyncSeatedVisibility(true, lang);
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
            if (receiverRig.OrNull()?.PowerOn != true)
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

        private bool TryPickControlHit(Ray ray, out T3ControlKind kind, out float bestDist)
        {
            kind = T3ControlKind.None;
            int count = Physics.RaycastNonAlloc(ray, rayHits, 4.0f, InteriorLayerMask);
            bestDist = float.MaxValue;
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
                SetCursorDefaultSafe(cursorManager);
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
            float maxW = Mathf.Max(560f, Screen.width - 40f);
            float w = Mathf.Clamp(tooltipLabel.preferredWidth + 24f, 120f, maxW);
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

            if (!string.IsNullOrEmpty(hoveredBookTooltip))
            {
                text = hoveredBookTooltip;
                return true;
            }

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
            else if (shown == T3ControlKind.SeitePeilen && receiverRig.IsSeiteMissingTopAntenna)
                textColor = new Color(1f, 0.72f, 0.32f);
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
            return GameLanguageResolver.GetCurrentLanguage();
        }

        private void HideTooltip()
        {
            if (tooltipCanvas.OrNull()?.enabled == true)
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
            if (gameInput != null && gameInput.HasActiveBlockades() &&
                !IsOnlyEnigmaKeyboardCapture(controller, gameInput))
                return false;

            CursorManager cursorManager = GetService<CursorManager>();
            if (cursorManager != null)
            {
                if (!cursorManager.CursorHidden)
                    return false;
            }

            return true;
        }


        private static bool IsOnlyEnigmaKeyboardCapture(GenericCameraController controller, GameInput gameInput)
        {
            if (!IsPlayerAtEnigma || !seatedInstance.IsStillOurExternalController(controller))
                return false;

            object owner = EnigmaBridge.GetDeskCameraBlockadeOwner();
            if (owner == null || gameInput.HasActiveBlockadesExcept(owner))
                return false;

            // HasActiveBlockadesExcept checks owners, not text focus.
            var events = UnityEngine.EventSystems.EventSystem.current;
            var selected = events != null ? events.currentSelectedGameObject : null;
            if (selected == null)
                return true;

            var tmp = selected.GetComponent<TMPro.TMP_InputField>();
            var legacy = selected.GetComponent<UnityEngine.UI.InputField>();
            return (tmp == null || !tmp.isFocused) && (legacy == null || !legacy.isFocused);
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
    }
}
