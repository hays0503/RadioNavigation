using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure audio synthesis math for the WWII BBC European Service (Droitwich, 200 kHz)
    /// "V for Victory" Morse interval signal (Beethoven's 5th: G-G-G-Eb, · · · —)
    /// over a continuous AM broadcast carrier so RDF Peilen nulling works at any instant.
    /// Zero allocations; safe for Unity's audio thread.
    /// </summary>
    public static class BbcIntervalSignalMath
    {
        public const double CycleDurationSec = 4.20;
        public const float NoteShortHz = 392.00f;  // G4
        public const float NoteLongHz = 311.13f;   // Eb4

        private const double AttackSec = 0.012;
        private const double ReleaseSec = 0.025;

        public static void EvaluateIntervalTone(double cycleTimeSec, out float frequencyHz, out float envelope01)
        {
            double t = NormalizeCycleTime(cycleTimeSec);

            if (TryEvaluatePulse(t, 0.00, 0.18, out envelope01))
            {
                frequencyHz = NoteShortHz;
                return;
            }
            if (TryEvaluatePulse(t, 0.26, 0.44, out envelope01))
            {
                frequencyHz = NoteShortHz;
                return;
            }
            if (TryEvaluatePulse(t, 0.52, 0.70, out envelope01))
            {
                frequencyHz = NoteShortHz;
                return;
            }
            if (TryEvaluateLongPulse(t, 0.80, 1.72, out envelope01))
            {
                frequencyHz = NoteLongHz;
                return;
            }

            frequencyHz = 0f;
            envelope01 = 0f;
        }

        public static double NormalizeCycleTime(double cycleTimeSec)
        {
            if (double.IsNaN(cycleTimeSec) || double.IsInfinity(cycleTimeSec))
                return 0.0;
            double t = cycleTimeSec % CycleDurationSec;
            return t < 0.0 ? t + CycleDurationSec : t;
        }

        private static bool TryEvaluatePulse(double t, double start, double end, out float env)
        {
            if (t < start || t >= end)
            {
                env = 0f;
                return false;
            }

            double dtIn = t - start;
            double dtOut = end - t;
            double attack = dtIn < AttackSec ? dtIn / AttackSec : 1.0;
            double release = dtOut < ReleaseSec ? dtOut / ReleaseSec : 1.0;
            double decay = Math.Exp(-dtIn * 4.5);
            env = (float)(Math.Min(attack, release) * (0.45 + 0.55 * decay));
            return true;
        }

        private static bool TryEvaluateLongPulse(double t, double start, double end, out float env)
        {
            if (t < start || t >= end)
            {
                env = 0f;
                return false;
            }

            double dtIn = t - start;
            double dtOut = end - t;
            double attack = dtIn < AttackSec ? dtIn / AttackSec : 1.0;
            double release = dtOut < 0.08 ? dtOut / 0.08 : 1.0;
            double sustain = 0.28 + 0.72 * Math.Exp(-dtIn * 1.65);
            env = (float)(Math.Min(attack, release) * sustain);
            return true;
        }
    }
}
