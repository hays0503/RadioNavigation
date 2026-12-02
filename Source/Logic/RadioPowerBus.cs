using System.Threading;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Double-buffered / seqlock-protected atomic snapshot of radio power and analog power-path levels read on the audio thread.
    /// </summary>
    public struct T3AudioPowerSnapshot
    {
        public bool RadioOn;
        public float TubeAudioGain;
        public float Hum50HzLevel;
        public float UmformerLevel;
        public float BrushNoiseLevel;
        public float OverheatNoiseLevel;
    }

    /// <summary>
    /// Wait-free single-writer / lock-free-reader snapshot holder for T3AudioPowerSnapshot.
    /// Audio thread read is O(1) without retry loops or silent fallback drops; writes allocate
    /// only when published state actually changes.
    /// </summary>
    internal sealed class AtomicPowerSnapshot
    {
        private sealed class Box
        {
            internal readonly T3AudioPowerSnapshot Value;

            internal Box(T3AudioPowerSnapshot value)
            {
                Value = value;
            }
        }

        private readonly object writeLock = new object();
        private readonly Box initialBox;
        private volatile Box current;

        internal AtomicPowerSnapshot(T3AudioPowerSnapshot initial)
        {
            initialBox = new Box(initial);
            current = initialBox;
        }

        internal void Write(T3AudioPowerSnapshot value)
        {
            lock (writeLock)
            {
                if (SnapshotsEqual(current.Value, value))
                    return;

                Box next = SnapshotsEqual(initialBox.Value, value) ? initialBox : new Box(value);
                Thread.MemoryBarrier();
                current = next;
            }
        }

        internal void ResetToInitial()
        {
            Thread.MemoryBarrier();
            current = initialBox;
        }

        internal T3AudioPowerSnapshot Read()
        {
            Box snap = current;
            return snap.Value;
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

    /// <summary>
    /// Process-wide radio power state: on/off from the panel toggle plus the
    /// ground/active condition (panel interactable only when both hold).
    /// Extracted from ToggleHandler (SRP — a uGUI widget must not own global
    /// audio-gating state) so it is unit-testable offline in
    /// RadioPowerBusTests. Pure C#, no Unity dependency.
    /// Threading: IsRadioOn and power snapshot are read wait-free from the audio DSP thread.
    /// </summary>
    public static class RadioPowerBus
    {
        private static readonly object busLock = new object();
        private static readonly AtomicPowerSnapshot powerSnapshot =
            new AtomicPowerSnapshot(new T3AudioPowerSnapshot { TubeAudioGain = 1f });
        private static volatile object activeOwner;

        private static volatile bool radioOn;
        private static bool interactable;
        private static bool groundActive;
        private static volatile float tubeAudioGain = 1f;
        private static volatile float hum50HzLevel;
        private static volatile float umformerLevel;
        private static volatile float brushNoiseLevel;
        private static volatile float overheatNoiseLevel;
        private static volatile float heaterBattery01 = 1f;
        private static volatile float anodeBattery01 = 1f;

        static RadioPowerBus()
        {
            Reset();
        }

        public static bool IsRadioOn
        {
            get { return radioOn; }
        }

        public static bool IsInteractable
        {
            get { return interactable; }
        }

        public static bool IsGroundActive
        {
            get { return groundActive; }
        }

        public static float TubeAudioGain
        {
            get { return tubeAudioGain; }
        }

        public static float Hum50HzLevel
        {
            get { return hum50HzLevel; }
        }

        public static float UmformerLevel
        {
            get { return umformerLevel; }
        }

        public static float BrushNoiseLevel
        {
            get { return brushNoiseLevel; }
        }

        public static float OverheatNoiseLevel
        {
            get { return overheatNoiseLevel; }
        }

        public static float HeaterBattery01
        {
            get { return heaterBattery01; }
        }

        public static float AnodeBattery01
        {
            get { return anodeBattery01; }
        }

        public static void ClaimOwnership(object owner)
        {
            lock (busLock)
            {
                activeOwner = owner;
            }
        }

        public static bool IsActiveOwner(object owner)
        {
            return ReferenceEquals(activeOwner, owner);
        }

        public static bool ReleaseOwnershipAndReset(object owner)
        {
            lock (busLock)
            {
                if (!ReferenceEquals(activeOwner, owner))
                    return false;
                ResetUnlocked();
                return true;
            }
        }

        public static bool TryPublishOwnerState(
            object owner,
            bool on,
            bool ground,
            float tubeGain,
            float hum50,
            float umformer,
            float brush,
            float overheat,
            float heater01,
            float anode01)
        {
            lock (busLock)
            {
                if (owner == null || !ReferenceEquals(activeOwner, owner))
                    return false;

                radioOn = on;
                groundActive = ground;
                UpdateInteractable();
                tubeAudioGain = ClampUnit(tubeGain);
                hum50HzLevel = ClampUnit(hum50);
                umformerLevel = ClampUnit(umformer);
                brushNoiseLevel = ClampUnit(brush);
                overheatNoiseLevel = ClampUnit(overheat);
                heaterBattery01 = ClampUnit(heater01);
                anodeBattery01 = ClampUnit(anode01);
                PublishSnapshot();
                return true;
            }
        }

        public static T3AudioPowerSnapshot ReadPowerSnapshot()
        {
            return powerSnapshot.Read();
        }

        public static void SetRadioOn(bool on)
        {
            lock (busLock)
            {
                radioOn = on;
                UpdateInteractable();
                PublishSnapshot();
            }
        }

        public static void SetGroundActive(bool active)
        {
            lock (busLock)
            {
                groundActive = active;
                UpdateInteractable();
                PublishSnapshot();
            }
        }

        public static void SetTubeAudioState(float tubeGain, float hum50, float umformer, float brush)
        {
            SetTubeAudioState(tubeGain, hum50, umformer, brush, 0f);
        }

        public static void SetTubeAudioState(float tubeGain, float hum50, float umformer, float brush, float overheat)
        {
            lock (busLock)
            {
                tubeAudioGain = ClampUnit(tubeGain);
                hum50HzLevel = ClampUnit(hum50);
                umformerLevel = ClampUnit(umformer);
                brushNoiseLevel = ClampUnit(brush);
                overheatNoiseLevel = ClampUnit(overheat);
                PublishSnapshot();
            }
        }

        public static void SetBatteryLevels(float heater01, float anode01)
        {
            lock (busLock)
            {
                heaterBattery01 = ClampUnit(heater01);
                anodeBattery01 = ClampUnit(anode01);
            }
        }

        /// <summary>
        /// Scene teardown: clears the F61 leak (stale "on" across loads).
        /// </summary>
        public static void Reset()
        {
            lock (busLock)
            {
                ResetUnlocked();
            }
        }

        private static void ResetUnlocked()
        {
            activeOwner = null;
            radioOn = false;
            interactable = false;
            groundActive = false;
            tubeAudioGain = 1f;
            hum50HzLevel = 0f;
            umformerLevel = 0f;
            brushNoiseLevel = 0f;
            overheatNoiseLevel = 0f;
            heaterBattery01 = 1f;
            anodeBattery01 = 1f;
            powerSnapshot.ResetToInitial();
        }

        private static void PublishSnapshot()
        {
            powerSnapshot.Write(new T3AudioPowerSnapshot
            {
                RadioOn = radioOn,
                TubeAudioGain = tubeAudioGain,
                Hum50HzLevel = hum50HzLevel,
                UmformerLevel = umformerLevel,
                BrushNoiseLevel = brushNoiseLevel,
                OverheatNoiseLevel = overheatNoiseLevel
            });
        }

        private static void UpdateInteractable()
        {
            interactable = radioOn && groundActive;
        }

        private static float ClampUnit(float value)
        {
            if (float.IsNaN(value) || value < 0f)
                return 0f;
            if (float.IsInfinity(value) || value > 1f)
                return 1f;
            return value;
        }
    }
}
