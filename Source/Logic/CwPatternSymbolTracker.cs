using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    internal sealed class CwPatternSymbolTracker
    {
        private static readonly Dictionary<string, char> ReverseMorse = BuildReverseMorse();

        private byte[] trackedPattern;
        private long lastAbsoluteUnit = -1L;
        private bool awaitingInitialSilence;
        private int onRunUnits;
        private int offRunUnits;
        private bool sawAnyTone;
        private readonly StringBuilder currentLetter = new StringBuilder(8);
        private readonly StringBuilder decodedLine = new StringBuilder(48);
        private string cachedDecodedLine = string.Empty;
        private int decodedVersion;

        private readonly bool finiteTelegram;
        internal CwPatternSymbolTracker(bool finiteTelegram = false)
        {
            this.finiteTelegram = finiteTelegram;
        }

        internal void FinishTelegram()
        {
            // The finite feed includes a full trailing silence. Never guess incomplete characters.
            if (finiteTelegram && onRunUnits == 0 && offRunUnits >= 3)
                FlushCurrentLetter();
        }

        internal string DecodedLine { get { return cachedDecodedLine; } }
        internal int DecodedVersion { get { return decodedVersion; } }

        internal void Reset()
        {
            trackedPattern = null;
            lastAbsoluteUnit = -1L;
            awaitingInitialSilence = false;
            onRunUnits = 0;
            offRunUnits = 0;
            sawAnyTone = false;
            currentLetter.Clear();
            decodedLine.Clear();
            if (cachedDecodedLine.Length > 0)
            {
                cachedDecodedLine = string.Empty;
                decodedVersion++;
            }
        }

        internal void Step(byte[] units, double elapsedTimeSec, float dotDurationSec, List<char> outputSymbols)
        {
            if (!IsValidStepInput(units, elapsedTimeSec, dotDurationSec, outputSymbols))
                return;

            int len = units.Length;
            long absUnit = (long)Math.Floor(elapsedTimeSec / dotDurationSec);
            if (!ReferenceEquals(trackedPattern, units) || lastAbsoluteUnit < 0L || absUnit < lastAbsoluteUnit)
            {
                AcquireSync(units, absUnit);
                return;
            }

            long delta = absUnit - lastAbsoluteUnit;
            if (delta <= 0L)
                return;

            long maxStep = (long)len * 2L;
            if (delta > maxStep)
            {
                AcquireSync(units, absUnit);
                return;
            }

            for (long step = 1L; step <= delta; step++)
            {
                int u = (int)((lastAbsoluteUnit + step) % len);
                ProcessUnit(units[u] != 0, outputSymbols);
            }

            lastAbsoluteUnit = absUnit;
        }

        private void AcquireSync(byte[] units, long absUnit)
        {
            Reset();
            trackedPattern = units;
            lastAbsoluteUnit = absUnit;
            awaitingInitialSilence = units[(int)(absUnit % units.Length)] != 0;
        }

        private static bool IsValidStepInput(byte[] units, double elapsedTimeSec, float dotDurationSec, List<char> outputSymbols)
        {
            if (units == null || units.Length == 0 || dotDurationSec <= 0f || outputSymbols == null)
                return false;
            return !double.IsNaN(elapsedTimeSec) && !double.IsInfinity(elapsedTimeSec) && elapsedTimeSec >= 0.0;
        }

        private void ProcessUnit(bool keyOn, List<char> output)
        {
            if (awaitingInitialSilence)
            {
                if (!keyOn)
                    awaitingInitialSilence = false;
                return;
            }

            if (keyOn)
            {
                FlushSilenceIfPending(output);
                onRunUnits++;
                return;
            }

            FlushToneIfPending(output);
            if (sawAnyTone)
                offRunUnits++;
        }

        private void FlushToneIfPending(List<char> output)
        {
            if (onRunUnits <= 0)
                return;

            sawAnyTone = true;
            if (onRunUnits >= 7)
            {
                FlushCurrentLetter();
                output.Add('=');
            }
            else if (onRunUnits >= 2)
            {
                output.Add('-');
                currentLetter.Append('-');
            }
            else
            {
                output.Add('.');
                currentLetter.Append('.');
            }

            onRunUnits = 0;
        }

        private void FlushSilenceIfPending(List<char> output)
        {
            if (offRunUnits <= 0)
                return;

            if (offRunUnits >= 6)
            {
                FlushCurrentLetter();
                AppendDecodedSpace();
                output.Add('/');
                output.Add(' ');
            }
            else if (offRunUnits >= 2)
            {
                FlushCurrentLetter();
                output.Add(' ');
            }

            offRunUnits = 0;
        }

        private void FlushCurrentLetter()
        {
            if (currentLetter.Length == 0)
                return;

            char decoded;
            if (ReverseMorse.TryGetValue(currentLetter.ToString(), out decoded))
            {
                if (!finiteTelegram && decodedLine.Length >= 30)
                    decodedLine.Remove(0, decodedLine.Length - 22);
                decodedLine.Append(decoded);
                cachedDecodedLine = decodedLine.ToString().Trim();
                decodedVersion++;
            }
            currentLetter.Clear();
        }

        private void AppendDecodedSpace()
        {
            if (decodedLine.Length > 0 && decodedLine[decodedLine.Length - 1] != ' ')
                decodedLine.Append(' ');
        }

        private static Dictionary<string, char> BuildReverseMorse()
        {
            Dictionary<string, char> map = new Dictionary<string, char>(40, StringComparer.Ordinal);
            for (char c = 'A'; c <= 'Z'; c++)
            {
                string m = MorseAlphabet.GetMorse(c);
                if (!string.IsNullOrEmpty(m))
                    map[m] = c;
            }
            for (char d = '0'; d <= '9'; d++)
            {
                string m = MorseAlphabet.GetMorse(d);
                if (!string.IsNullOrEmpty(m))
                    map[m] = d;
            }
            return map;
        }
    }

}
