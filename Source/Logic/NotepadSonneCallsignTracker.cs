using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Dedicated notepad-local Elektra-Sonne callsign decoder fed strictly by
    /// audible elements that passed the notepad's own mute/chair gate, so
    /// callsigns received during silence never leak from the shared decoder.
    /// </summary>
    internal sealed class NotepadSonneCallsignTracker
    {
        private readonly StringBuilder callsignMorse = new StringBuilder(16);
        private int trackedStationIndex = -1;
        private string cachedCallsign = string.Empty;
        private int decodedVersion;

        internal string DecodedCallsign { get { return cachedCallsign; } }
        internal int DecodedVersion { get { return decodedVersion; } }
        internal int TrackedStationIndex { get { return trackedStationIndex; } }

        internal void Reset()
        {
            callsignMorse.Clear();
            trackedStationIndex = -1;
            if (cachedCallsign.Length > 0)
            {
                cachedCallsign = string.Empty;
                decodedVersion++;
            }
        }

        internal void ClearPendingMorse()
        {
            callsignMorse.Clear();
        }

        internal void ClearPendingForStation(int stationIndex)
        {
            if (stationIndex == trackedStationIndex)
                callsignMorse.Clear();
        }

        internal void EnforceDominanceAndAudibility(bool isEffectivelyAudible, int currentDominantStationIndex)
        {
            if (trackedStationIndex < 0)
                return;
            if (!isEffectivelyAudible || currentDominantStationIndex != trackedStationIndex)
                callsignMorse.Clear();
        }

        internal void OnAudibleElement(int stationIndex, NavigationElementType elemType, bool isCallsign, string expectedCallsign)
        {
            if (stationIndex != trackedStationIndex)
            {
                callsignMorse.Clear();
                trackedStationIndex = stationIndex;
            }

            if (isCallsign)
            {
                if (elemType == NavigationElementType.Dot)
                    callsignMorse.Append('.');
                else if (elemType == NavigationElementType.Dash)
                    callsignMorse.Append('-');
            }
            else if (callsignMorse.Length > 0)
            {
                TryDecodeBuffer(expectedCallsign);
            }
        }

        internal void OnAudibleSequenceFinished(int stationIndex, string expectedCallsign)
        {
            if (stationIndex != trackedStationIndex)
            {
                callsignMorse.Clear();
                trackedStationIndex = stationIndex;
                return;
            }

            if (callsignMorse.Length > 0)
                TryDecodeBuffer(expectedCallsign);
        }

        private void TryDecodeBuffer(string expectedCallsign)
        {
            if (string.IsNullOrEmpty(expectedCallsign))
            {
                callsignMorse.Clear();
                return;
            }

            int expectedLen = MorseDecoder.ExpectedLength(expectedCallsign);
            if (callsignMorse.Length == expectedLen && expectedLen > 0)
            {
                string decoded = MorseDecoder.Decode(expectedCallsign, callsignMorse);
                if (!string.IsNullOrEmpty(decoded))
                {
                    cachedCallsign = decoded;
                    decodedVersion++;
                }
            }

            callsignMorse.Clear();
        }
    }

}
