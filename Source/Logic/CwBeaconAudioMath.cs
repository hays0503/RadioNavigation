using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Zero-allocation A1 CW (Morse telegraphy) beacon signal synthesis math for
    /// WWII naval coast stations (Band I 70-150 kHz and Band III 340-720 kHz).
    /// Pattern arrays are built once on startup via <see cref="BuildUnitPattern"/>;
    /// the audio thread only calls <see cref="EvaluateEnvelope"/> with zero GC.
    /// </summary>
    public static class CwBeaconAudioMath
    {
        public const float DefaultDotDurationSec = 0.075f;
        private const float EdgeRampFraction = 0.12f;
        private const int HomingDashUnits = 32;
        private const int PreHomingGapUnits = 7;
        private const int PostHomingGapUnits = 14;

        public static string BuildMessage(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign))
                return "VVV K";
            return "VVV DE " + callsign.Trim().ToUpperInvariant() + " K";
        }

        /// <summary>
        /// Precomputes a repeating dot-unit key pattern (1 = carrier on, 0 = off)
        /// for <paramref name="message"/> followed by a long DF homing dash so
        /// the operator can accurately null the Peilrahmen loop.
        /// </summary>
        public static byte[] BuildUnitPattern(string message)
        {
            string text = string.IsNullOrWhiteSpace(message) ? "VVV K" : message.Trim();
            var units = new List<byte>(256);
            bool prevWasChar = false;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ')
                {
                    if (prevWasChar)
                    {
                        AppendUnits(units, 0, 7);
                        prevWasChar = false;
                    }
                    continue;
                }

                string morse = MorseAlphabet.GetMorse(ch);
                if (string.IsNullOrEmpty(morse))
                    continue;

                if (prevWasChar)
                    AppendUnits(units, 0, 3);

                AppendMorseCharacter(units, morse);
                prevWasChar = true;
            }

            AppendUnits(units, 0, PreHomingGapUnits);
            AppendUnits(units, 1, HomingDashUnits);
            AppendUnits(units, 0, PostHomingGapUnits);
            return units.ToArray();
        }

        /// <summary>
        /// Evaluates a smooth clickless [0..1] CW key envelope at <paramref name="cycleTimeSec"/>.
        /// Pure arithmetic, zero allocations, safe on the Unity audio thread.
        /// </summary>
        public static float EvaluateEnvelope(byte[] units, double cycleTimeSec, float dotDurationSec)
        {
            if (units == null || units.Length == 0 || dotDurationSec <= 0f
                || double.IsNaN(cycleTimeSec) || double.IsInfinity(cycleTimeSec))
            {
                return 0f;
            }

            int len = units.Length;
            double totalSec = len * (double)dotDurationSec;
            double wrapped = cycleTimeSec % totalSec;
            if (wrapped < 0.0)
                wrapped += totalSec;

            double pos = wrapped / dotDurationSec;
            int idx = (int)pos;
            if (idx >= len)
                idx = len - 1;

            if (units[idx] == 0)
                return 0f;

            float frac = (float)(pos - idx);
            bool prevOn = units[idx == 0 ? len - 1 : idx - 1] != 0;
            bool nextOn = units[idx == len - 1 ? 0 : idx + 1] != 0;

            if (!prevOn && frac < EdgeRampFraction)
                return 0.5f * (1f - (float)Math.Cos(Math.PI * (frac / EdgeRampFraction)));

            if (!nextOn && frac > 1f - EdgeRampFraction)
                return 0.5f * (1f - (float)Math.Cos(Math.PI * ((1f - frac) / EdgeRampFraction)));

            return 1f;
        }

        private static void AppendMorseCharacter(List<byte> units, string morse)
        {
            for (int m = 0; m < morse.Length; m++)
            {
                if (m > 0)
                    units.Add(0);
                if (morse[m] == '-')
                    AppendUnits(units, 1, 3);
                else
                    units.Add(1);
            }
        }

        private static void AppendUnits(List<byte> units, byte value, int count)
        {
            for (int i = 0; i < count; i++)
                units.Add(value);
        }
    }
}
