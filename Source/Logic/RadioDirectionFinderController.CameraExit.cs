using System;
using System.Collections.Generic;
using DWS.Common.Characters;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Interactions;
using UBOAT.Game.UI;
using UnityEngine;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class RadioDirectionFinderController
    {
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
            bookRmbDrag.Reset();
            hoveredKind = T3ControlKind.None;
            activeDragKind = T3ControlKind.None;
            hoveredBookTooltip = null;
            isPointerOverBook = false;
            isPointerOverNotepad = false;
            HideTooltip();
            dfHelpPanel.HideAll();
            bookActionBar.Hide();
            notepadActionBar.Hide();
            if (deskNotepad.IsNotNull())
                deskNotepad.ResetToDeskImmediate();
            if (navigationDeskBook.IsNotNull())
                navigationDeskBook.ResetToDeskImmediate();
            if (okmDeskBook.IsNotNull())
                okmDeskBook.ResetToDeskImmediate();
            receiverRig.OrNull()?.SetCollidersEnabled(false);

            RestoreSharedCameraAndUiOnExit(controller, fromTeardown);

            // Keep the last valid eye position until the external camera has finished detaching.
            nextViewEnigma = false;
            enigmaView = false;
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

        internal static bool IsSittingAtDfAction(PlayableCharacter character)
        {
            if (character == null)
                return false;
            return character.Action is SitAtDirectionFinderAction
                || character.Action is ReadNavigationBookAction;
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
            PlayableCharacter[] chars = crew.OrNull()?.Characters;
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
    }
}
