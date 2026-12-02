using System;
using System.Threading;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Radio power bus contract: the global on/off + ground/active state
    /// must live outside the ToggleHandler MonoBehaviour (SRP — a UI widget
    /// must not own process-wide audio gating state read from the audio
    /// thread). Pins the truth table and the F61 scene-load reset.
    /// </summary>
    public sealed class RadioPowerBusTests
    {
        [Fact]
        public void RadioOn_GroundActive_Interactable()
        {
            RadioPowerBus.Reset();
            RadioPowerBus.SetRadioOn(true);
            RadioPowerBus.SetGroundActive(true);

            Assert.True(RadioPowerBus.IsRadioOn);
            Assert.True(RadioPowerBus.IsInteractable);
        }

        [Fact]
        public void RadioOn_GroundInactive_NotInteractable()
        {
            RadioPowerBus.Reset();
            RadioPowerBus.SetRadioOn(true);
            RadioPowerBus.SetGroundActive(false);

            Assert.True(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.IsInteractable);
        }

        [Fact]
        public void RadioOff_NeverInteractable()
        {
            RadioPowerBus.Reset();
            RadioPowerBus.SetGroundActive(true);
            RadioPowerBus.SetRadioOn(false);

            Assert.False(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.IsInteractable);
            Assert.Equal(1f, RadioPowerBus.TubeAudioGain, 4);
            Assert.Equal(1f, RadioPowerBus.HeaterBattery01, 4);
            Assert.Equal(1f, RadioPowerBus.AnodeBattery01, 4);
            Assert.Equal(0f, RadioPowerBus.Hum50HzLevel, 4);
            Assert.Equal(0f, RadioPowerBus.UmformerLevel, 4);
            Assert.Equal(0f, RadioPowerBus.BrushNoiseLevel, 4);
        }

        [Fact]
        public void RadioOff_StaysOffWhenGroundToggles()
        {
            RadioPowerBus.Reset();
            RadioPowerBus.SetRadioOn(false);
            RadioPowerBus.SetGroundActive(true);
            RadioPowerBus.SetGroundActive(false);

            Assert.False(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.IsInteractable);
            Assert.Equal(1f, RadioPowerBus.TubeAudioGain, 4);
            Assert.Equal(1f, RadioPowerBus.HeaterBattery01, 4);
            Assert.Equal(1f, RadioPowerBus.AnodeBattery01, 4);
            Assert.Equal(0f, RadioPowerBus.Hum50HzLevel, 4);
            Assert.Equal(0f, RadioPowerBus.UmformerLevel, 4);
            Assert.Equal(0f, RadioPowerBus.BrushNoiseLevel, 4);
        }

        [Fact]
        public void Reset_ClearsAllState()
        {
            RadioPowerBus.SetRadioOn(true);
            RadioPowerBus.SetGroundActive(true);

            RadioPowerBus.Reset();

            Assert.False(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.IsInteractable);
            Assert.Equal(1f, RadioPowerBus.TubeAudioGain, 4);
            Assert.Equal(1f, RadioPowerBus.HeaterBattery01, 4);
            Assert.Equal(1f, RadioPowerBus.AnodeBattery01, 4);
            Assert.Equal(0f, RadioPowerBus.Hum50HzLevel, 4);
            Assert.Equal(0f, RadioPowerBus.UmformerLevel, 4);
            Assert.Equal(0f, RadioPowerBus.BrushNoiseLevel, 4);
            Assert.Equal(0f, RadioPowerBus.OverheatNoiseLevel, 4);
        }

        [Fact]
        public void TubeAudioAndBatteryState_UpdateAndResetCleanly()
        {
            RadioPowerBus.Reset();
            RadioPowerBus.SetTubeAudioState(0.65f, 0.04f, 0.02f, 0.01f, 0.03f);
            RadioPowerBus.SetBatteryLevels(0.7f, 0.85f);

            Assert.Equal(0.65f, RadioPowerBus.TubeAudioGain, 3);
            Assert.Equal(0.04f, RadioPowerBus.Hum50HzLevel, 3);
            Assert.Equal(0.02f, RadioPowerBus.UmformerLevel, 3);
            Assert.Equal(0.01f, RadioPowerBus.BrushNoiseLevel, 3);
            Assert.Equal(0.03f, RadioPowerBus.OverheatNoiseLevel, 3);
            Assert.Equal(0.7f, RadioPowerBus.HeaterBattery01, 3);
            Assert.Equal(0.85f, RadioPowerBus.AnodeBattery01, 3);

            RadioPowerBus.Reset();
            Assert.Equal(1f, RadioPowerBus.TubeAudioGain, 4);
            Assert.Equal(0f, RadioPowerBus.Hum50HzLevel, 4);
            Assert.Equal(0f, RadioPowerBus.OverheatNoiseLevel, 4);
            Assert.Equal(1f, RadioPowerBus.HeaterBattery01, 4);
            Assert.Equal(1f, RadioPowerBus.AnodeBattery01, 4);
        }

        [Fact]
        public void OwnerReplacement_PreventsStaleOwnerFromResettingOrOverwritingBus()
        {
            RadioPowerBus.Reset();
            var oldRig = new object();
            var newRig = new object();

            RadioPowerBus.ClaimOwnership(oldRig);
            Assert.True(RadioPowerBus.TryPublishOwnerState(
                oldRig, true, true, 0.8f, 0f, 0f, 0f, 0f, 0.9f, 0.9f));

            // Single-frame rig swap: new rig initializes before old rig's deferred OnDestroy runs.
            RadioPowerBus.ClaimOwnership(newRig);
            Assert.True(RadioPowerBus.TryPublishOwnerState(
                newRig, true, true, 0.5f, 0f, 0.01f, 0f, 0f, 0.7f, 0.8f));

            Assert.False(RadioPowerBus.IsActiveOwner(oldRig));
            Assert.True(RadioPowerBus.IsActiveOwner(newRig));
            Assert.False(RadioPowerBus.TryPublishOwnerState(
                oldRig, false, false, 0f, 0f, 0f, 0f, 0f, 0f, 0f));
            Assert.False(RadioPowerBus.ReleaseOwnershipAndReset(oldRig));

            T3AudioPowerSnapshot snap = RadioPowerBus.ReadPowerSnapshot();
            Assert.True(RadioPowerBus.IsRadioOn);
            Assert.True(snap.RadioOn);
            Assert.Equal(0.5f, snap.TubeAudioGain, 4);
            Assert.Equal(0.01f, snap.UmformerLevel, 4);
            Assert.Equal(0.7f, RadioPowerBus.HeaterBattery01, 4);
            Assert.Equal(0.8f, RadioPowerBus.AnodeBattery01, 4);

            Assert.True(RadioPowerBus.ReleaseOwnershipAndReset(newRig));
            Assert.False(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.ReadPowerSnapshot().RadioOn);

            // Once Reset clears ownership, a stale pre-reset owner must NOT re-publish without ClaimOwnership.
            Assert.False(RadioPowerBus.TryPublishOwnerState(
                newRig, true, true, 0.9f, 0f, 0f, 0f, 0f, 0.9f, 0.9f));
            Assert.False(RadioPowerBus.TryPublishOwnerState(
                oldRig, true, true, 0.9f, 0f, 0f, 0f, 0f, 0.9f, 0.9f));
            Assert.False(RadioPowerBus.IsRadioOn);
            Assert.False(RadioPowerBus.ReadPowerSnapshot().RadioOn);
        }

        [Fact]
        public void AtomicPowerSnapshot_ConcurrentWriterAndReset_NeverReturnsTornOrFallbackSnapshot()
        {
            var profileA = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.25f,
                Hum50HzLevel = 0.10f,
                UmformerLevel = 0.20f,
                BrushNoiseLevel = 0.30f,
                OverheatNoiseLevel = 0.40f
            };
            var profileB = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.75f,
                Hum50HzLevel = 0.50f,
                UmformerLevel = 0.60f,
                BrushNoiseLevel = 0.70f,
                OverheatNoiseLevel = 0.80f
            };
            var resetState = new T3AudioPowerSnapshot { TubeAudioGain = 1.0f };

            var snapshot = new AtomicPowerSnapshot(resetState);
            var startGate = new ManualResetEventSlim(false);
            int writerDone = 0;

            var writer = new Thread(() =>
            {
                startGate.Wait();
                for (int i = 0; i < 60000; i++)
                {
                    if ((i & 31) == 0)
                        snapshot.Write(resetState);
                    else if ((i & 1) == 0)
                        snapshot.Write(profileA);
                    else
                        snapshot.Write(profileB);
                }
                Interlocked.Exchange(ref writerDone, 1);
            });
            writer.IsBackground = true;
            writer.Start();

            int validA = 0;
            int validB = 0;
            int validReset = 0;
            startGate.Set();

            int totalReads = 0;
            while (Interlocked.CompareExchange(ref writerDone, 0, 0) == 0 || totalReads < 80000)
            {
                T3AudioPowerSnapshot snap = snapshot.Read();
                totalReads++;
                if (SnapshotsEqual(snap, profileA))
                    validA++;
                else if (SnapshotsEqual(snap, profileB))
                    validB++;
                else if (SnapshotsEqual(snap, resetState))
                    validReset++;
                else
                    Assert.Fail(string.Format(
                        "Torn or unexpected snapshot observed: On={0}, Gain={1}, Hum={2}, Umf={3}, Brush={4}, Over={5}",
                        snap.RadioOn, snap.TubeAudioGain, snap.Hum50HzLevel, snap.UmformerLevel,
                        snap.BrushNoiseLevel, snap.OverheatNoiseLevel));
            }

            writer.Join(5000);
            Assert.True(validA > 100 && validB > 100 && validReset > 10,
                string.Format("Insufficient concurrent observations: A={0}, B={1}, Reset={2}",
                    validA, validB, validReset));
        }

        [Fact]
        public void AudioCallbackTeardownGate_HandlesDrainedTimeoutDeferredAndRaceCleanly()
        {
            // Normal path: callback exited before BeginTeardown -> WaitForDrain succeeds immediately.
            var normalGate = new AudioCallbackTeardownGate();
            Assert.True(normalGate.TryEnterCallback());
            normalGate.ExitCallback();
            normalGate.BeginTeardown();
            Assert.False(normalGate.TryEnterCallback());
            Assert.True(normalGate.WaitForDrain(50));
            Assert.True(normalGate.TryClaimCleanup());

            // Slow callback path: WaitForDrain times out -> cleanup deferred until ExitCallback runs.
            var slowGate = new AudioCallbackTeardownGate();
            var entered = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            int cleanupRuns = 0;

            var audioThread = new Thread(() =>
            {
                if (slowGate.TryEnterCallback())
                {
                    entered.Set();
                    release.Wait(5000);
                    slowGate.ExitCallback();
                }
            });
            audioThread.IsBackground = true;
            audioThread.Start();
            Assert.True(entered.Wait(2000));

            slowGate.BeginTeardown();
            Assert.False(slowGate.WaitForDrain(15));
            slowGate.ArmDeferredCleanup(() => Interlocked.Increment(ref cleanupRuns));
            Assert.Equal(0, Volatile.Read(ref cleanupRuns));

            release.Set();
            Assert.True(audioThread.Join(2000));
            Assert.Equal(1, Volatile.Read(ref cleanupRuns));

            // Raced exit between WaitForDrain timeout and ArmDeferredCleanup still executes cleanup once.
            var raceGate = new AudioCallbackTeardownGate();
            int raceRuns = 0;
            Assert.True(raceGate.TryEnterCallback());
            raceGate.BeginTeardown();
            Assert.False(raceGate.WaitForDrain(0));
            raceGate.ExitCallback();
            raceGate.ArmDeferredCleanup(() => Interlocked.Increment(ref raceRuns));
            raceGate.ArmDeferredCleanup(() => Interlocked.Increment(ref raceRuns));
            Assert.Equal(1, raceRuns);
        }

        [Fact]
        public void RadioPowerBus_ConcurrentTryPublishAndReset_NeverReturnsTornSnapshot()
        {
            RadioPowerBus.Reset();
            var owner = new object();
            RadioPowerBus.ClaimOwnership(owner);

            var expectedA = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.35f,
                Hum50HzLevel = 0.12f,
                UmformerLevel = 0.24f,
                BrushNoiseLevel = 0.36f,
                OverheatNoiseLevel = 0.48f
            };
            var expectedB = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.85f,
                Hum50HzLevel = 0.62f,
                UmformerLevel = 0.44f,
                BrushNoiseLevel = 0.28f,
                OverheatNoiseLevel = 0.14f
            };
            var expectedReset = new T3AudioPowerSnapshot { TubeAudioGain = 1.0f };

            var gate = new ManualResetEventSlim(false);
            int done = 0;
            var ownerB = new object();
            var expectedOwnerB = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.60f,
                Hum50HzLevel = 0.05f,
                UmformerLevel = 0.15f,
                BrushNoiseLevel = 0.25f,
                OverheatNoiseLevel = 0.35f
            };

            var writerA = new Thread(() =>
            {
                gate.Wait();
                for (int i = 0; i < 30000; i++)
                {
                    if ((i & 1) == 0)
                    {
                        RadioPowerBus.TryPublishOwnerState(
                            owner, true, true, 0.35f, 0.12f, 0.24f, 0.36f, 0.48f, 0.9f, 0.9f);
                    }
                    else
                    {
                        RadioPowerBus.TryPublishOwnerState(
                            owner, true, true, 0.85f, 0.62f, 0.44f, 0.28f, 0.14f, 0.7f, 0.7f);
                    }
                }
                Interlocked.Increment(ref done);
            });
            writerA.IsBackground = true;

            // Second concurrent mutator cycles Reset <-> ownerB <-> owner to stress multi-writer locking + owner handoff.
            var writerB = new Thread(() =>
            {
                gate.Wait();
                for (int i = 0; i < 15000; i++)
                {
                    RadioPowerBus.Reset();
                    if ((i & 3) == 0)
                    {
                        RadioPowerBus.ClaimOwnership(ownerB);
                        RadioPowerBus.TryPublishOwnerState(
                            ownerB, true, true, 0.60f, 0.05f, 0.15f, 0.25f, 0.35f, 0.8f, 0.8f);
                    }
                    else
                    {
                        RadioPowerBus.ClaimOwnership(owner);
                    }
                }
                Interlocked.Increment(ref done);
            });
            writerB.IsBackground = true;

            writerA.Start();
            writerB.Start();

            int seenA = 0;
            int seenB = 0;
            int seenOwnerB = 0;
            int seenReset = 0;
            gate.Set();

            int reads = 0;
            while (Interlocked.CompareExchange(ref done, 0, 0) < 2 || reads < 60000)
            {
                T3AudioPowerSnapshot snap = RadioPowerBus.ReadPowerSnapshot();
                reads++;
                if (SnapshotsEqual(snap, expectedA))
                    seenA++;
                else if (SnapshotsEqual(snap, expectedB))
                    seenB++;
                else if (SnapshotsEqual(snap, expectedOwnerB))
                    seenOwnerB++;
                else if (SnapshotsEqual(snap, expectedReset))
                    seenReset++;
                else
                    Assert.Fail("Torn or unexpected RadioPowerBus snapshot observed under concurrent Reset/TryPublishOwnerState.");
            }

            writerA.Join(5000);
            writerB.Join(5000);
            RadioPowerBus.Reset();
            Assert.True(seenA > 10 && seenB > 10 && seenOwnerB > 5 && seenReset > 5,
                string.Format("Expected concurrent observations across A/B/OwnerB/Reset, got A={0}, B={1}, OwnerB={2}, Reset={3}",
                    seenA, seenB, seenOwnerB, seenReset));
        }

        [Fact]
        public void AudioSynthesisEngine_Reset_AllocatesZeroBytesAfterPowerStateChange()
        {
            var initial = new T3AudioPowerSnapshot { TubeAudioGain = 1f };
            var changed = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 0.4f,
                Hum50HzLevel = 0.2f,
                UmformerLevel = 0.1f,
                BrushNoiseLevel = 0.05f,
                OverheatNoiseLevel = 0.03f
            };

            var snap = new AtomicPowerSnapshot(initial);
            snap.Write(changed);
            snap.ResetToInitial();
            snap.Write(changed);

            var engine = new AudioSynthesisEngine(12345);
            engine.SetPowerPathState(0.4f, 0.2f, 0.1f, 0.05f, 0.03f);
            engine.Reset();
            engine.SetPowerPathState(0.4f, 0.2f, 0.1f, 0.05f, 0.03f);

            long beforeSnap = GC.GetAllocatedBytesForCurrentThread();
            snap.ResetToInitial();
            long allocSnap = GC.GetAllocatedBytesForCurrentThread() - beforeSnap;

            long beforeEngine = GC.GetAllocatedBytesForCurrentThread();
            engine.Reset();
            long allocEngine = GC.GetAllocatedBytesForCurrentThread() - beforeEngine;

            Assert.Equal(0L, allocSnap);
            Assert.Equal(0L, allocEngine);

            T3AudioPowerSnapshot after = snap.Read();
            Assert.False(after.RadioOn);
            Assert.Equal(1f, after.TubeAudioGain, 4);
            Assert.Equal(0f, after.Hum50HzLevel, 4);
            Assert.Equal(0f, after.UmformerLevel, 4);
            Assert.Equal(0f, after.BrushNoiseLevel, 4);
            Assert.Equal(0f, after.OverheatNoiseLevel, 4);
        }

        private static bool SnapshotsEqual(T3AudioPowerSnapshot a, T3AudioPowerSnapshot b)
        {
            return a.RadioOn == b.RadioOn
                && a.TubeAudioGain == b.TubeAudioGain
                && a.Hum50HzLevel == b.Hum50HzLevel
                && a.UmformerLevel == b.UmformerLevel
                && a.BrushNoiseLevel == b.BrushNoiseLevel
                && a.OverheatNoiseLevel == b.OverheatNoiseLevel;
        }
    }
}
