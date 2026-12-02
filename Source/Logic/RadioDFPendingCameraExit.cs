using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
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
