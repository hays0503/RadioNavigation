using System;
using System.Collections.Generic;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// SaveHook is the guarded handler every RadioNavigation participant puts on
    /// the game's SavesManager events (through SaveHooks). One participant's
    /// exception must never reach the game, nor stop the handlers after it.
    /// </summary>
    public sealed class SaveHookTests
    {
        private sealed class LegacyOwner
        {
            public int Calls;
            public void OnSavingStarted() { Calls++; }
        }

        [Fact]
        public void FailingParticipant_DoesNotStopTheNextOne()
        {
            int second = 0;
            Action savingStarted = new SaveHook("Broken", "SavingStarted",
                () => { throw new InvalidOperationException("boom"); }).Run;
            savingStarted += new SaveHook("Healthy", "SavingStarted", () => second++).Run;

            savingStarted(); // the game's own invocation: must not throw

            Assert.Equal(1, second);
        }

        [Fact]
        public void LoadedHook_PassesTheQueueAndSwallowsFailures()
        {
            Queue<Action> seen = null;
            var ok = new SaveHook("A", "Loaded", q => seen = q);
            var broken = new SaveHook("B", "Loaded", q => { throw new Exception("x"); });
            var queue = new Queue<Action>();

            ok.RunLoaded(queue);
            broken.RunLoaded(queue);

            Assert.Same(queue, seen);
        }

        [Fact]
        public void RemoveKeyed_DropsOnlyThatKeyAndTheLegacyOwnersHandlers()
        {
            int a = 0, b = 0;
            var legacy = new LegacyOwner();
            Action handlers = new SaveHook("A", "SavingStarted", () => a++).Run;
            handlers += new SaveHook("B", "SavingStarted", () => b++).Run;
            handlers += legacy.OnSavingStarted;

            var kept = (Action)SaveHook.RemoveKeyed(handlers, "A", typeof(LegacyOwner).FullName);
            kept();

            Assert.Equal(0, a);
            Assert.Equal(1, b);
            Assert.Equal(0, legacy.Calls);
        }

        [Fact]
        public void RemoveKeyed_ReturnsTheSameListWhenNothingMatches_AndNullWhenEmptied()
        {
            Action handlers = new SaveHook("A", "SavingStarted", () => { }).Run;
            Assert.Same(handlers, SaveHook.RemoveKeyed(handlers, "Other", null));
            Assert.Null(SaveHook.RemoveKeyed(handlers, "A", null));
            Assert.Null(SaveHook.RemoveKeyed(null, "A", null));
        }

        [Fact]
        public void Enqueue_AtTailRunsAfterStepsQueuedByLaterHandlers()
        {
            var order = new List<string>();
            var queue = new Queue<Action>();
            SaveHook.Enqueue(queue, "Tail", () => order.Add("tail"), atTail: true);
            queue.Enqueue(() => order.Add("game restore")); // a handler subscribed after ours
            SaveHook.Enqueue(queue, "Direct", () => order.Add("direct"), atTail: false);

            while (queue.Count > 0)
                queue.Dequeue()();

            Assert.Equal(new[] { "game restore", "direct", "tail" }, order);
        }

        [Fact]
        public void Enqueue_RunsNowWithoutAQueue_AndAFailingStepDoesNotBreakTheQueue()
        {
            int ran = 0;
            SaveHook.Enqueue(null, "Now", () => ran++, atTail: true);
            Assert.Equal(1, ran);

            var queue = new Queue<Action>();
            SaveHook.Enqueue(queue, "Broken", () => { throw new Exception("restore"); }, atTail: false);
            SaveHook.Enqueue(queue, "Next", () => ran++, atTail: false);
            while (queue.Count > 0)
                queue.Dequeue()();
            Assert.Equal(2, ran);
        }
    }
}
