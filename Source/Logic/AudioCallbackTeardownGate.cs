using System;
using System.Diagnostics;
using System.Threading;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Coordinates lock-free audio callback tracking with bounded teardown drain
    /// and deferred one-shot DSP reset when a slow audio callback overruns the wait budget.
    /// Pure C# (net40 BCL compatible), zero allocations in TryEnterCallback/ExitCallback.
    /// </summary>
    internal sealed class AudioCallbackTeardownGate
    {
        private int tearingDown;
        private int activeCallbacks;
        private int cleanupClaimed;
        private Action deferredCleanup;

        internal bool IsTearingDown
        {
            get { return Interlocked.CompareExchange(ref tearingDown, 0, 0) != 0; }
        }

        internal bool TryEnterCallback()
        {
            if (IsTearingDown)
                return false;

            Interlocked.Increment(ref activeCallbacks);
            if (IsTearingDown)
            {
                ExitCallback();
                return false;
            }

            return true;
        }

        internal void ExitCallback()
        {
            int remaining = Interlocked.Decrement(ref activeCallbacks);
            if (remaining == 0 && IsTearingDown)
                TryRunDeferredCleanup();
        }

        internal void BeginTeardown()
        {
            Interlocked.Exchange(ref tearingDown, 1);
        }

        internal bool WaitForDrain(int maxWaitMs)
        {
            if (Interlocked.CompareExchange(ref activeCallbacks, 0, 0) <= 0)
                return true;

            long waitTicks = maxWaitMs > 0
                ? (long)maxWaitMs * Stopwatch.Frequency / 1000L
                : 0L;
            long deadlineTicks = Stopwatch.GetTimestamp() + waitTicks;
            int spinCount = 0;

            while (Stopwatch.GetTimestamp() < deadlineTicks)
            {
                if (Interlocked.CompareExchange(ref activeCallbacks, 0, 0) <= 0)
                    return true;

                Thread.Sleep(spinCount < 32 ? 0 : 1);
                spinCount++;
            }

            return Interlocked.CompareExchange(ref activeCallbacks, 0, 0) <= 0;
        }

        internal bool TryClaimCleanup()
        {
            return Interlocked.CompareExchange(ref cleanupClaimed, 1, 0) == 0;
        }

        internal void ArmDeferredCleanup(Action cleanup)
        {
            if (cleanup == null)
                return;

            Interlocked.Exchange(ref deferredCleanup, cleanup);
            if (Interlocked.CompareExchange(ref activeCallbacks, 0, 0) <= 0)
                TryRunDeferredCleanup();
        }

        private void TryRunDeferredCleanup()
        {
            Action action = Interlocked.CompareExchange(ref deferredCleanup, null, null);
            if (action == null || Interlocked.CompareExchange(ref cleanupClaimed, 1, 0) != 0)
                return;

            Interlocked.Exchange(ref deferredCleanup, null);
            action();
        }
    }
}
