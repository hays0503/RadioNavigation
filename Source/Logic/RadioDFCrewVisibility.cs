using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Tracks temporarily hidden obstructing crew renderers while seated at the DF station,
    /// keeping renderer lists synchronized across dynamic equipment swaps and guaranteeing idempotent restore.
    /// Zero UnityEngine dependency; offline-testable in RadioNavigation.Tests.
    /// </summary>
    internal sealed class RadioDFCrewVisibility<TChar, TRenderer>
        where TChar : class
        where TRenderer : class
    {
        private sealed class HiddenEntry
        {
            public TChar Character;
            public readonly List<TRenderer> Renderers = new List<TRenderer>();
            public readonly List<bool> PreviousEnabled = new List<bool>();
        }

        private readonly List<HiddenEntry> entries = new List<HiddenEntry>();
        private readonly Func<TChar, bool> isCharAlive;
        private readonly Func<TRenderer, bool> isRendererAlive;
        private readonly Action<TChar, List<TRenderer>> collectRenderers;
        private readonly Func<TRenderer, bool> getEnabled;
        private readonly Action<TRenderer, bool> setEnabled;
        private readonly Action<TChar> subscribeChanged;
        private readonly Action<TChar> unsubscribeChanged;

        private readonly List<TRenderer> rendererScratch = new List<TRenderer>();

        internal RadioDFCrewVisibility(
            Func<TChar, bool> isCharAlive,
            Func<TRenderer, bool> isRendererAlive,
            Action<TChar, List<TRenderer>> collectRenderers,
            Func<TRenderer, bool> getEnabled,
            Action<TRenderer, bool> setEnabled,
            Action<TChar> subscribeChanged,
            Action<TChar> unsubscribeChanged)
        {
            this.isCharAlive = isCharAlive;
            this.isRendererAlive = isRendererAlive;
            this.collectRenderers = collectRenderers;
            this.getEnabled = getEnabled;
            this.setEnabled = setEnabled;
            this.subscribeChanged = subscribeChanged;
            this.unsubscribeChanged = unsubscribeChanged;
        }

        internal int HiddenCount
        {
            get { return entries.Count; }
        }

        internal bool IsHidden(TChar ch)
        {
            return FindEntryIndex(ch) >= 0;
        }

        internal void HideCharacter(TChar ch)
        {
            if (!IsAliveChar(ch) || FindEntryIndex(ch) >= 0)
                return;

            HiddenEntry entry = new HiddenEntry { Character = ch };
            subscribeChanged?.Invoke(ch);
            CollectAndHideMissingRenderers(entry);

            if (entry.Renderers.Count > 0)
                entries.Add(entry);
            else
                unsubscribeChanged?.Invoke(ch);
        }

        internal void HandleRenderersChanged(TChar ch)
        {
            int idx = FindEntryIndex(ch);
            if (idx < 0 || !IsAliveChar(ch))
                return;
            CollectAndHideMissingRenderers(entries[idx]);
        }

        internal void Prune(TChar excludedChar, Func<TChar, bool> shouldKeepHidden)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                TChar ch = entries[i].Character;
                bool keep = IsAliveChar(ch)
                    && !ReferenceEquals(ch, excludedChar)
                    && (shouldKeepHidden == null || shouldKeepHidden(ch));
                if (!keep)
                {
                    RestoreEntry(entries[i]);
                    entries.RemoveAt(i);
                }
            }
        }

        internal void RestoreAll()
        {
            for (int i = 0; i < entries.Count; i++)
                RestoreEntry(entries[i]);
            entries.Clear();
        }

        private void CollectAndHideMissingRenderers(HiddenEntry entry)
        {
            if (collectRenderers == null)
                return;
            rendererScratch.Clear();
            collectRenderers(entry.Character, rendererScratch);

            for (int i = 0; i < rendererScratch.Count; i++)
            {
                TRenderer r = rendererScratch[i];
                if (!IsAliveRenderer(r) || ContainsRef(entry.Renderers, r))
                    continue;
                bool prev = getEnabled != null && getEnabled(r);
                entry.Renderers.Add(r);
                entry.PreviousEnabled.Add(prev);
                setEnabled?.Invoke(r, false);
            }
        }

        private void RestoreEntry(HiddenEntry entry)
        {
            if (IsAliveChar(entry.Character))
                unsubscribeChanged?.Invoke(entry.Character);
            for (int i = 0; i < entry.Renderers.Count; i++)
            {
                TRenderer r = entry.Renderers[i];
                if (IsAliveRenderer(r))
                    setEnabled?.Invoke(r, entry.PreviousEnabled[i]);
            }
        }

        private int FindEntryIndex(TChar ch)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i].Character, ch))
                    return i;
            }
            return -1;
        }

        private bool IsAliveChar(TChar ch)
        {
            return ch != null && (isCharAlive == null || isCharAlive(ch));
        }

        private bool IsAliveRenderer(TRenderer r)
        {
            return r != null && (isRendererAlive == null || isRendererAlive(r));
        }

        private static bool ContainsRef(List<TRenderer> list, TRenderer target)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                    return true;
            }
            return false;
        }
    }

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

    /// <summary>
    /// Tracks a pending GenericCameraController exit across frames when teardown falls inside
    /// a transient MainCamera blockade (such as save loading), retrying on subsequent updates.
    /// Zero UnityEngine dependency; offline-testable in RadioNavigation.Tests.
    /// </summary>
    internal sealed class RadioDFPendingCameraExit<TProxy, TController, TChar>
        where TProxy : class
        where TController : class
        where TChar : class
    {
        private bool armed;
        private TProxy proxy;
        private TController controller;
        private TChar character;
        private bool hasAttemptedRetry;
        private float nextRetryTime;
        private bool hasTransitionPauseStart;
        private float transitionPauseStartTime;
        private Action onAbortedHandoffRestore;

        internal bool IsArmed
        {
            get { return armed; }
        }

        internal TProxy ActiveProxy
        {
            get { return armed ? proxy : null; }
        }

        internal void Arm(TProxy targetProxy, TController targetController, TChar targetCharacter)
        {
            Arm(targetProxy, targetController, targetCharacter, null);
        }

        internal void Arm(
            TProxy targetProxy,
            TController targetController,
            TChar targetCharacter,
            Action abortedHandoffRestore)
        {
            armed = true;
            proxy = targetProxy;
            controller = targetController;
            character = targetCharacter;
            hasAttemptedRetry = false;
            nextRetryTime = 0f;
            hasTransitionPauseStart = false;
            transitionPauseStartTime = 0f;
            onAbortedHandoffRestore = abortedHandoffRestore;
        }

        internal void Clear()
        {
            armed = false;
            proxy = null;
            controller = null;
            character = null;
            hasAttemptedRetry = false;
            nextRetryTime = 0f;
            hasTransitionPauseStart = false;
            transitionPauseStartTime = 0f;
            onAbortedHandoffRestore = null;
        }

        internal bool Step(
            Func<TProxy, bool> isProxyStillActiveInGeneric,
            Func<TController, TChar, bool> retryForceExit)
        {
            return Step(isProxyStillActiveInGeneric, null, retryForceExit, 0f, 0f);
        }

        internal bool Step(
            Func<TProxy, bool> isProxyStillActiveInGeneric,
            Func<bool> isTransitionBlocked,
            Func<TController, TChar, bool> retryForceExit,
            float nowSeconds,
            float retryIntervalSeconds)
        {
            return Step(
                isProxyStillActiveInGeneric,
                isTransitionBlocked,
                null,
                retryForceExit,
                nowSeconds,
                retryIntervalSeconds,
                0f);
        }

        internal bool Step(
            Func<TProxy, bool> isProxyStillActiveInGeneric,
            Func<bool> isSaveLoading,
            Func<bool> isHealthyTransitionAway,
            Func<TController, TChar, bool> retryForceExit,
            float nowSeconds,
            float retryIntervalSeconds,
            float maxTransitionPauseSeconds)
        {
            return Step(
                isProxyStillActiveInGeneric,
                null,
                isSaveLoading,
                isHealthyTransitionAway,
                retryForceExit,
                nowSeconds,
                retryIntervalSeconds,
                maxTransitionPauseSeconds);
        }

        internal bool Step(
            Func<TProxy, bool> isProxyStillActiveInGeneric,
            Func<TController, bool> isControllerEnabled,
            Func<bool> isSaveLoading,
            Func<bool> isHealthyTransitionAway,
            Func<TController, TChar, bool> retryForceExit,
            float nowSeconds,
            float retryIntervalSeconds,
            float maxTransitionPauseSeconds)
        {
            if (!armed)
                return false;

            if (isProxyStillActiveInGeneric == null || !isProxyStillActiveInGeneric(proxy))
            {
                Clear();
                return true;
            }

            RunAbortedHandoffRestoreIfNeeded(isControllerEnabled);

            if (isSaveLoading != null && isSaveLoading())
                return false;

            if (ShouldPauseForTransition(isHealthyTransitionAway, nowSeconds, maxTransitionPauseSeconds))
                return false;

            if (hasAttemptedRetry && nowSeconds < nextRetryTime)
                return false;

            if (retryForceExit != null && retryForceExit(controller, character))
            {
                Clear();
                return true;
            }

            hasAttemptedRetry = true;
            nextRetryTime = nowSeconds + (retryIntervalSeconds > 0f ? retryIntervalSeconds : 0f);
            return false;
        }

        private void RunAbortedHandoffRestoreIfNeeded(Func<TController, bool> isControllerEnabled)
        {
            if (onAbortedHandoffRestore == null)
                return;
            if (isControllerEnabled == null || isControllerEnabled(controller))
                return;
            Action restore = onAbortedHandoffRestore;
            onAbortedHandoffRestore = null;
            restore();
        }

        private bool ShouldPauseForTransition(
            Func<bool> isHealthyTransitionAway,
            float nowSeconds,
            float maxTransitionPauseSeconds)
        {
            if (isHealthyTransitionAway == null || !isHealthyTransitionAway())
            {
                hasTransitionPauseStart = false;
                return false;
            }

            if (!hasTransitionPauseStart)
            {
                hasTransitionPauseStart = true;
                transitionPauseStartTime = nowSeconds;
            }

            float elapsed = nowSeconds - transitionPauseStartTime;
            return maxTransitionPauseSeconds > 0f && elapsed >= 0f && elapsed < maxTransitionPauseSeconds;
        }
    }

    /// <summary>
    /// Scopes GameUI.SetMode exception isolation to active DF camera teardown and the
    /// exact MainCamera.OnFaded / async LoadingTask token transition initiated from DF.
    /// Zero UnityEngine dependency; offline-testable in RadioNavigation.Tests.
    /// </summary>
    internal sealed class RadioDFTransitionUiGuard
    {
        internal struct OnFadedFrame
        {
            public bool IsDfTransition;
            public bool PreviousOnFadedIsDf;
            public bool PreviousConsumed;
            public int PreviousUiGuardScopeDepth;
            public int PreviousDirectFppSetCharacterDepth;
            public GameUiSetModeProbe PreviousTopGameUiSetModeProbe;
            public object PriorToken;
        }

        internal struct DirectFppSwapFrame
        {
            public bool Entered;
            public int PreviousUiGuardScopeDepth;
            public GameUiSetModeProbe PreviousTopGameUiSetModeProbe;
        }

        internal sealed class GameUiSetModeProbe
        {
            public GameUiSetModeProbe PreviousProbe;
            public Action Sentinel { get; set; }
            public bool ArmedForIsolation;
            public bool ReachedModeChanged;
        }

        private int uiGuardScopeDepth;
        private bool currentOnFadedIsDf;
        private bool startConsumedInActiveOnFaded;
        private int directFppSetCharacterDepth;
        private GameUiSetModeProbe topGameUiSetModeProbe;
        private int activeGameUiSetModeProbeCount;
        private readonly List<Exception> propagatedInnerUiExceptions = new List<Exception>();
        private object pendingDfStartToken;
        private object lastCompletedOnFadedToken;

        internal bool IsUiGuardActive
        {
            get { return uiGuardScopeDepth > 0; }
        }

        internal bool HasPendingDfStartToken
        {
            get { return pendingDfStartToken != null; }
        }

        internal OnFadedFrame BeginMainCameraOnFaded(
            bool currentIsDf,
            bool targetIsDf,
            object currentModeChangeToken)
        {
            pendingDfStartToken = null;
            bool isDfTransition = currentIsDf || targetIsDf;
            OnFadedFrame frame = new OnFadedFrame
            {
                IsDfTransition = isDfTransition,
                PreviousOnFadedIsDf = currentOnFadedIsDf,
                PreviousConsumed = startConsumedInActiveOnFaded,
                PreviousUiGuardScopeDepth = uiGuardScopeDepth,
                PreviousDirectFppSetCharacterDepth = directFppSetCharacterDepth,
                PreviousTopGameUiSetModeProbe = topGameUiSetModeProbe,
                PriorToken = currentModeChangeToken
            };

            currentOnFadedIsDf = isDfTransition;
            startConsumedInActiveOnFaded = false;
            uiGuardScopeDepth = 0;
            directFppSetCharacterDepth = 0;
            topGameUiSetModeProbe = null;
            return frame;
        }

        internal void EndMainCameraOnFaded(
            OnFadedFrame frame,
            bool threwException,
            object currentModeChangeToken,
            Exception exception = null)
        {
            bool consumed = startConsumedInActiveOnFaded;
            object previousCompletedToken = lastCompletedOnFadedToken;

            currentOnFadedIsDf = frame.PreviousOnFadedIsDf;
            startConsumedInActiveOnFaded = frame.PreviousConsumed;
            uiGuardScopeDepth = frame.PreviousUiGuardScopeDepth;
            directFppSetCharacterDepth = frame.PreviousDirectFppSetCharacterDepth;
            topGameUiSetModeProbe = frame.PreviousTopGameUiSetModeProbe;
            lastCompletedOnFadedToken = currentModeChangeToken;
            RecordPropagatedInnerException(exception);

            if (frame.IsDfTransition
                && !threwException
                && !consumed
                && currentModeChangeToken != null
                && !ReferenceEquals(currentModeChangeToken, frame.PriorToken)
                && !ReferenceEquals(currentModeChangeToken, previousCompletedToken))
            {
                pendingDfStartToken = currentModeChangeToken;
            }
        }

        internal DirectFppSwapFrame BeginDirectFppSetCharacter(bool isFppBeingEnabled)
        {
            if (isFppBeingEnabled)
                return default(DirectFppSwapFrame);

            DirectFppSwapFrame frame = new DirectFppSwapFrame
            {
                Entered = true,
                PreviousUiGuardScopeDepth = uiGuardScopeDepth,
                PreviousTopGameUiSetModeProbe = topGameUiSetModeProbe
            };
            uiGuardScopeDepth = 0;
            topGameUiSetModeProbe = null;
            directFppSetCharacterDepth++;
            return frame;
        }

        internal void EndDirectFppSetCharacter(DirectFppSwapFrame frame, Exception exception = null)
        {
            if (!frame.Entered)
                return;
            if (directFppSetCharacterDepth > 0)
                directFppSetCharacterDepth--;
            uiGuardScopeDepth = frame.PreviousUiGuardScopeDepth;
            topGameUiSetModeProbe = frame.PreviousTopGameUiSetModeProbe;
            RecordPropagatedInnerException(exception);
        }

        internal bool BeginGenericStop(bool isOurDfExternalController)
        {
            if (!isOurDfExternalController)
                return false;
            uiGuardScopeDepth++;
            return true;
        }

        internal bool BeginControllerStart(bool isCurrentExternalDf, object currentModeChangeToken)
        {
            if (directFppSetCharacterDepth > 0)
                return false;

            bool guard = false;
            if (currentOnFadedIsDf)
            {
                startConsumedInActiveOnFaded = true;
                guard = true;
            }
            else if (pendingDfStartToken != null)
            {
                bool tokenMatches = currentModeChangeToken != null
                    && ReferenceEquals(pendingDfStartToken, currentModeChangeToken);
                pendingDfStartToken = null;
                guard = tokenMatches;
            }

            if (isCurrentExternalDf)
                guard = true;

            if (!guard)
                return false;

            uiGuardScopeDepth++;
            return true;
        }

        internal void EndScopedGuard(bool entered)
        {
            if (entered && uiGuardScopeDepth > 0)
                uiGuardScopeDepth--;
        }

        internal GameUiSetModeProbe BeginGameUiSetMode(bool trackModeChangedEntry)
        {
            bool active = uiGuardScopeDepth > 0;
            if (!active && topGameUiSetModeProbe == null)
                return null;

            GameUiSetModeProbe probe = new GameUiSetModeProbe
            {
                PreviousProbe = topGameUiSetModeProbe,
                ArmedForIsolation = active,
                ReachedModeChanged = active && !trackModeChangedEntry
            };
            topGameUiSetModeProbe = probe;
            activeGameUiSetModeProbeCount++;
            return probe;
        }

        internal void MarkGameUiModeChangedEntered(GameUiSetModeProbe probe)
        {
            if (probe != null && ReferenceEquals(topGameUiSetModeProbe, probe))
                probe.ReachedModeChanged = true;
        }

        internal Exception EndGameUiSetMode(
            GameUiSetModeProbe probe,
            Exception exception,
            Action<Exception> onSuppressed)
        {
            bool allowSuppress = false;
            if (probe != null)
            {
                if (ReferenceEquals(topGameUiSetModeProbe, probe))
                    topGameUiSetModeProbe = probe.PreviousProbe;
                if (activeGameUiSetModeProbeCount > 0)
                    activeGameUiSetModeProbeCount--;
                allowSuppress = uiGuardScopeDepth > 0
                    && probe.ArmedForIsolation
                    && probe.ReachedModeChanged
                    && !IsPropagatedInnerException(exception);
            }

            Exception result = RadioDFStationExitPolicy.ResolveGuardedUiModeException(
                exception,
                allowSuppress,
                onSuppressed);

            if (activeGameUiSetModeProbeCount == 0)
                propagatedInnerUiExceptions.Clear();
            else
                RecordPropagatedInnerException(result);

            return result;
        }

        private void RecordPropagatedInnerException(Exception exception)
        {
            if (exception == null || activeGameUiSetModeProbeCount <= 0)
                return;
            for (int i = 0; i < propagatedInnerUiExceptions.Count; i++)
            {
                if (ReferenceEquals(propagatedInnerUiExceptions[i], exception))
                    return;
            }
            propagatedInnerUiExceptions.Add(exception);
        }

        private bool IsPropagatedInnerException(Exception exception)
        {
            if (exception == null || propagatedInnerUiExceptions.Count == 0)
                return false;
            return MatchesPropagatedTree(exception, 0);
        }

        private bool MatchesPropagatedTree(Exception current, int depth)
        {
            if (current == null || depth > 16)
                return false;
            for (int i = 0; i < propagatedInnerUiExceptions.Count; i++)
            {
                if (ReferenceEquals(current, propagatedInnerUiExceptions[i]))
                    return true;
            }

            if (current is AggregateException aggregate)
            {
                IList<Exception> innerList = aggregate.InnerExceptions;
                for (int i = 0; i < innerList.Count; i++)
                {
                    if (MatchesPropagatedTree(innerList[i], depth + 1))
                        return true;
                }
                return false;
            }

            return MatchesPropagatedTree(current.InnerException, depth + 1);
        }
    }
}
