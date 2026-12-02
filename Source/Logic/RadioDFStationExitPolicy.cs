using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure teardown exit coordinator when leaving the DF station: restores character visibility,
    /// attempts FPP transition with SectionView / FallbackMode cascade if Generic stays active,
    /// safely resolves DOFTarget across torn-down transforms, and unconditionally stops SitAtDirectionFinderAction.
    /// </summary>
    internal static class RadioDFStationExitPolicy
    {
        internal static bool ForceExitTeardown(
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            return ForceExitTeardown(
                restoreDisplayCharacter,
                applyDisplayCharacter,
                isGenericModeActive,
                hasCharacter,
                trySetFppMode,
                trySetSectionViewMode,
                null,
                isSittingAtDfAction,
                stopCurrentAction);
        }

        internal static bool ShouldTriggerAnchorLossExit(bool isSeated, bool hasCameraAnchor)
        {
            return isSeated && !hasCameraAnchor;
        }

        internal static bool EnterStationWithUiGuard(
            Action enterUiMode,
            Action<Exception> onUiModeError,
            Action completeCameraEntry)
        {
            bool uiModeSucceeded = true;
            try
            {
                enterUiMode?.Invoke();
            }
            catch (Exception ex)
            {
                uiModeSucceeded = false;
                onUiModeError?.Invoke(ex);
            }
            finally
            {
                completeCameraEntry?.Invoke();
            }

            return uiModeSucceeded;
        }

        internal static void AbortEntryWithSafeCameraPose(
            Action cacheDofTarget,
            Action detachCameraTargetToFinitePose,
            Action scheduleDeferredExit)
        {
            try
            {
                cacheDofTarget?.Invoke();
            }
            finally
            {
                try
                {
                    detachCameraTargetToFinitePose?.Invoke();
                }
                finally
                {
                    scheduleDeferredExit?.Invoke();
                }
            }
        }

        internal static bool ShouldTriggerUnexpectedControllerExit(
            bool isSeated,
            bool hasCameraAnchor,
            bool hasActiveController,
            bool controllerEnabled,
            bool mainCameraInGenericMode,
            bool isOurExternalController)
        {
            if (!isSeated)
                return false;
            if (!hasCameraAnchor)
                return true;
            if (!hasActiveController || !controllerEnabled)
                return true;
            return !mainCameraInGenericMode || !isOurExternalController;
        }

        internal static bool IsOwnedGenericSessionActive(
            bool mainCameraInGenericMode,
            bool isOurExternalController)
        {
            return mainCameraInGenericMode && isOurExternalController;
        }

        internal static bool IsHealthyTransitionAwayFromProxy(
            bool mainCameraInTransition,
            bool controllerEnabled,
            bool targetModeIsGeneric,
            bool targetExternalControllerIsOurs)
        {
            if (!mainCameraInTransition || !controllerEnabled)
                return false;
            return !targetModeIsGeneric || !targetExternalControllerIsOurs;
        }

        internal static bool ShouldDeferSharedRestoreToHandoff(
            bool fromTeardown,
            bool mainCameraInGenericMode,
            bool isOurExternalController,
            bool isHealthyTransitionAway)
        {
            return fromTeardown
                && IsOwnedGenericSessionActive(mainCameraInGenericMode, isOurExternalController)
                && isHealthyTransitionAway;
        }

        internal static bool ShouldCompleteDeferredHandoffOnStop(
            bool isSeated,
            bool fromTeardown,
            bool pendingHandoffRestore)
        {
            return !isSeated && !fromTeardown && pendingHandoffRestore;
        }

        internal static bool ShouldRestoreCameraFovOnExit(
            bool fromTeardown,
            bool mainCameraInGenericMode,
            bool isOurExternalController)
        {
            if (!fromTeardown)
                return true;
            return IsOwnedGenericSessionActive(mainCameraInGenericMode, isOurExternalController);
        }

        internal static bool ShouldRestoreGameUiOnExit(
            bool fromTeardown,
            bool mainCameraInGenericMode,
            bool isOurExternalController,
            bool isCurrentUiDeviceManualMode)
        {
            if (!fromTeardown)
                return true;
            if (mainCameraInGenericMode)
                return isOurExternalController;
            return isCurrentUiDeviceManualMode;
        }

        internal static bool PrepareFullHudCloseBeforeStop(
            bool isFullInterfaceVisible,
            Action removeCursorFlag,
            Action clearInterfaceShownFlag,
            Action setDeviceManualMode,
            Action<Exception> onUiModeError)
        {
            if (!isFullInterfaceVisible)
                return false;

            try
            {
                removeCursorFlag?.Invoke();
            }
            finally
            {
                clearInterfaceShownFlag?.Invoke();
            }

            try
            {
                setDeviceManualMode?.Invoke();
            }
            catch (Exception ex)
            {
                onUiModeError?.Invoke(ex);
            }

            return true;
        }

        internal static bool CompleteAbortedGenericCleanup(
            bool controllerDisabled,
            bool hasLeftoverMusicModifier,
            Action restoreSceneAndCharacter,
            Action removeMusicModifier,
            Action restorePostProcessing,
            Action restoreInteractionsAndDescriptors)
        {
            if (!controllerDisabled || !hasLeftoverMusicModifier)
                return false;

            try
            {
                restoreSceneAndCharacter?.Invoke();
            }
            finally
            {
                try
                {
                    removeMusicModifier?.Invoke();
                }
                finally
                {
                    try
                    {
                        restorePostProcessing?.Invoke();
                    }
                    finally
                    {
                        restoreInteractionsAndDescriptors?.Invoke();
                    }
                }
            }

            return true;
        }

        internal static bool ShouldReplayPendingTargetMode(
            bool mainCameraInTransition,
            bool hasValidTargetMode,
            bool targetModeIsGeneric,
            bool targetExternalControllerIsOurs)
        {
            if (!mainCameraInTransition || !hasValidTargetMode)
                return false;
            return !targetModeIsGeneric || !targetExternalControllerIsOurs;
        }

        internal static Exception ResolveGuardedUiModeException(
            Exception exception,
            bool guardScopeActive,
            Action<Exception> onSuppressed)
        {
            if (exception == null)
                return null;
            if (!guardScopeActive)
                return exception;
            onSuppressed?.Invoke(exception);
            return null;
        }

        internal static bool ApplyPostExitDescriptorsIfNeeded(
            bool exitedGeneric,
            bool needEnteredFromMapFppDescriptors,
            Action applyEnteredFromMapFppDescriptors)
        {
            if (!exitedGeneric || !needEnteredFromMapFppDescriptors)
                return false;
            applyEnteredFromMapFppDescriptors?.Invoke();
            return true;
        }

        internal static bool ForceExitOrYieldToTransition(
            bool yieldToHealthyTransitionAway,
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Action trySetFreeFlyMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            return ForceExitOrYieldToTransition(
                yieldToHealthyTransitionAway,
                restoreDisplayCharacter,
                applyDisplayCharacter,
                isGenericModeActive,
                hasCharacter,
                null,
                trySetFppMode,
                trySetSectionViewMode,
                trySetFallbackMode,
                trySetFreeFlyMode,
                isSittingAtDfAction,
                stopCurrentAction);
        }

        internal static bool ForceExitOrYieldToTransition(
            bool yieldToHealthyTransitionAway,
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action tryReplayPendingTargetMode,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Action trySetFreeFlyMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            if (yieldToHealthyTransitionAway)
            {
                if (hasCharacter && isSittingAtDfAction != null && isSittingAtDfAction())
                    stopCurrentAction?.Invoke();
                return false;
            }

            return ForceExitTeardown(
                restoreDisplayCharacter,
                applyDisplayCharacter,
                isGenericModeActive,
                hasCharacter,
                tryReplayPendingTargetMode,
                trySetFppMode,
                trySetSectionViewMode,
                trySetFallbackMode,
                trySetFreeFlyMode,
                isSittingAtDfAction,
                stopCurrentAction);
        }

        internal static bool HandleIndependentAnchorLoss(
            ref bool isSeated,
            Action detachCameraTarget,
            Func<bool> tryForceExitCamera,
            Action scheduleDeferredExit)
        {
            return HandleIndependentAnchorLoss(
                ref isSeated,
                detachCameraTarget,
                null,
                tryForceExitCamera,
                scheduleDeferredExit);
        }

        internal static bool HandleIndependentAnchorLoss(
            ref bool isSeated,
            Action detachCameraTarget,
            Action resetLocalState,
            Func<bool> tryForceExitCamera,
            Action scheduleDeferredExit)
        {
            if (!isSeated)
                return false;

            isSeated = false;
            try
            {
                try
                {
                    detachCameraTarget?.Invoke();
                }
                finally
                {
                    resetLocalState?.Invoke();
                }
            }
            finally
            {
                bool exited = tryForceExitCamera != null && tryForceExitCamera();
                if (!exited)
                    scheduleDeferredExit?.Invoke();
            }

            return true;
        }

        internal static void DetachCameraTargetForTeardown(
            Action abortTween,
            Action snapshotCameraPose,
            Action clearTransformTarget)
        {
            try
            {
                abortTween?.Invoke();
            }
            finally
            {
                try
                {
                    snapshotCameraPose?.Invoke();
                }
                finally
                {
                    clearTransformTarget?.Invoke();
                }
            }
        }

        internal static bool ForceExitTeardown(
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            return ForceExitTeardown(
                restoreDisplayCharacter,
                applyDisplayCharacter,
                isGenericModeActive,
                hasCharacter,
                trySetFppMode,
                trySetSectionViewMode,
                trySetFallbackMode,
                null,
                isSittingAtDfAction,
                stopCurrentAction);
        }

        internal static bool ForceExitTeardown(
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Action trySetFreeFlyMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            return ForceExitTeardown(
                restoreDisplayCharacter,
                applyDisplayCharacter,
                isGenericModeActive,
                hasCharacter,
                null,
                trySetFppMode,
                trySetSectionViewMode,
                trySetFallbackMode,
                trySetFreeFlyMode,
                isSittingAtDfAction,
                stopCurrentAction);
        }

        internal static bool ForceExitTeardown(
            bool restoreDisplayCharacter,
            Action applyDisplayCharacter,
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action tryReplayPendingTargetMode,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Action trySetFreeFlyMode,
            Func<bool> isSittingAtDfAction,
            Action stopCurrentAction)
        {
            bool exitedGeneric = false;
            try
            {
                if (restoreDisplayCharacter)
                    applyDisplayCharacter?.Invoke();

                exitedGeneric = TryExitGenericCameraMode(
                    isGenericModeActive,
                    hasCharacter,
                    tryReplayPendingTargetMode,
                    trySetFppMode,
                    trySetSectionViewMode,
                    trySetFallbackMode,
                    trySetFreeFlyMode);
            }
            finally
            {
                if (hasCharacter && isSittingAtDfAction != null && isSittingAtDfAction())
                    stopCurrentAction?.Invoke();
            }

            return exitedGeneric;
        }

        private static bool TryExitGenericCameraMode(
            Func<bool> isGenericModeActive,
            bool hasCharacter,
            Action tryReplayPendingTargetMode,
            Action trySetFppMode,
            Action trySetSectionViewMode,
            Action trySetFallbackMode,
            Action trySetFreeFlyMode)
        {
            if (isGenericModeActive == null || !isGenericModeActive())
                return true;

            TryStepIfStillGeneric(isGenericModeActive, tryReplayPendingTargetMode);

            if (hasCharacter)
                TryStepIfStillGeneric(isGenericModeActive, trySetFppMode);

            TryStepIfStillGeneric(isGenericModeActive, trySetSectionViewMode);
            TryStepIfStillGeneric(isGenericModeActive, trySetFallbackMode);
            TryStepIfStillGeneric(isGenericModeActive, trySetFreeFlyMode);

            return !isGenericModeActive();
        }

        private static void TryStepIfStillGeneric(Func<bool> isGenericModeActive, Action step)
        {
            if (step == null)
                return;
            if (isGenericModeActive())
                step();
        }

        internal static void ResolveSafeDofTarget(
            bool hasAnchor,
            float anchorX,
            float anchorY,
            float anchorZ,
            bool isControllerAlive,
            float ctrlX,
            float ctrlY,
            float ctrlZ,
            ref float lastX,
            ref float lastY,
            ref float lastZ,
            out float outX,
            out float outY,
            out float outZ)
        {
            if (hasAnchor)
            {
                lastX = anchorX;
                lastY = anchorY;
                lastZ = anchorZ;
            }
            else if (isControllerAlive)
            {
                lastX = ctrlX;
                lastY = ctrlY;
                lastZ = ctrlZ;
            }

            outX = lastX;
            outY = lastY;
            outZ = lastZ;
        }
    }
}
