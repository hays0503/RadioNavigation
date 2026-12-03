using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Lightweight value projection of a game <c>RadioTransmission</c> so
    /// World War Radio (Workshop 3342143865) and vanilla UBOAT station matching
    /// can be unit-tested completely offline in C# 7.0.
    /// </summary>
    public struct GameRadioTransmissionInfo
    {
        public string EntityName;
        public string Key;
        public float SignalStrength;
        public int TrackCount;
    }

    /// <summary>
    /// Pure matching, volume mixing, T3PLLa38 narrow-band AM filter curve, and
    /// track selection helpers for the World War Radio compatibility bridge.
    /// </summary>
    public static class WorldWarRadioMatcher
    {
        public const float MinAudibleGain = 0.01f;
        public const float BroadcastVolumeScale = 1.0f;
        public const float HighPassCutoffHz = 300f;
        public const float MinLowPassCutoffHz = 1650f;
        public const float MaxLowPassCutoffHz = 2800f;

        /// <summary>
        /// Returns the index in <paramref name="active"/> of the best matching
        /// active radio transmission for <paramref name="station"/>, or -1 if
        /// none has playable tracks and positive signal strength.
        /// Respects <see cref="BeaconStation.GameRadioEntityNames"/> priority
        /// order (so World War Radio entities take precedence over vanilla
        /// fallbacks) and prefers the latest active entry when multiple match.
        /// </summary>
        public static int FindBestTransmissionIndex(
            BeaconStation station,
            GameRadioTransmissionInfo[] active)
        {
            string[] candidates = station.GameRadioEntityNames;
            if (candidates == null || candidates.Length == 0 || active == null || active.Length == 0)
                return -1;

            for (int c = 0; c < candidates.Length; c++)
            {
                string target = candidates[c];
                if (string.IsNullOrWhiteSpace(target))
                    continue;

                int matched = FindLastMatching(active, target);
                if (matched >= 0)
                    return matched;
            }
            return -1;
        }

        private static int FindLastMatching(GameRadioTransmissionInfo[] active, string target)
        {
            for (int i = active.Length - 1; i >= 0; i--)
            {
                if (active[i].TrackCount <= 0 || active[i].SignalStrength <= 0f)
                    continue;
                if (MatchesTarget(active[i], target))
                    return i;
            }
            return -1;
        }

        private static bool MatchesTarget(GameRadioTransmissionInfo info, string target)
        {
            return string.Equals(info.EntityName, target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(info.Key, target, StringComparison.OrdinalIgnoreCase);
        }

        public static float ComputeBroadcastVolume(
            float stationGain,
            float outputVolume,
            float tubeAudioGain,
            bool radioOn,
            bool suppressed)
        {
            if (!radioOn || suppressed)
                return 0f;
            if (!IsFinite(stationGain) || !IsFinite(outputVolume) || !IsFinite(tubeAudioGain))
                return 0f;
            if (stationGain <= MinAudibleGain || outputVolume <= 0f || tubeAudioGain <= 0f)
                return 0f;

            float agcGain = ComputeBroadcastAgcGain(stationGain);
            float raw = agcGain * outputVolume * tubeAudioGain * BroadcastVolumeScale;
            return Clamp01(raw);
        }

        /// <summary>
        /// Soft AM receiver AGC compression for external broadcast tracks:
        /// continuous from 0 at <see cref="MinAudibleGain"/> to 1 at full carrier
        /// strength, matching perceived loudness to the DSP CW/Sonne channel
        /// while keeping distance rolloff, QSB fading, and DF Peilen nulls intact.
        /// </summary>
        public static float ComputeBroadcastAgcGain(float stationGain)
        {
            if (!IsFinite(stationGain) || stationGain <= MinAudibleGain)
                return 0f;
            float clamped = Clamp01(stationGain);
            float normalized = (clamped - MinAudibleGain) / (1f - MinAudibleGain);
            return (float)Math.Sqrt(normalized);
        }

        public static float ComputeFilterLowPassCutoffHz(float stationGain)
        {
            float clamped = IsFinite(stationGain) ? Clamp01(stationGain) : 0f;
            return MinLowPassCutoffHz + (MaxLowPassCutoffHz - MinLowPassCutoffHz) * clamped;
        }

        public static int PickNextTrackIndex(int trackCount, int previousIndex, double randomUnit01)
        {
            if (trackCount <= 0)
                return -1;
            if (trackCount == 1)
                return 0;

            double u = double.IsNaN(randomUnit01) || double.IsInfinity(randomUnit01)
                ? 0.0
                : Math.Max(0.0, Math.Min(0.999999, randomUnit01));

            int picked = (int)(u * trackCount);
            if (picked == previousIndex)
                picked = (picked + 1) % trackCount;
            return picked;
        }

        public static bool IsWorldWarRadioTrack(string trackPath)
        {
            return !string.IsNullOrEmpty(trackPath)
                && trackPath.IndexOf("Radio/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Filters World War Radio asset paths for the active campaign date:
        /// excludes Christmas playlists outside December, and prefers tracks
        /// matching the campaign year (or pre-war 1933-1939 / 1933-1945 folders).
        /// Falls back to the full non-Christmas list when no year match exists.
        /// </summary>
        public static string[] FilterTracksForCampaignDate(string[] allAssets, DateTime utc)
        {
            if (allAssets == null || allAssets.Length == 0)
                return Array.Empty<string>();

            bool isDecember = utc != default(DateTime) && utc.Month == 12;
            int year = utc != default(DateTime) ? utc.Year : 0;

            var nonSeasonal = new System.Collections.Generic.List<string>(allAssets.Length);
            var yearMatched = new System.Collections.Generic.List<string>(allAssets.Length);

            for (int i = 0; i < allAssets.Length; i++)
            {
                string path = allAssets[i];
                if (string.IsNullOrEmpty(path))
                    continue;
                if (!isDecember && path.IndexOf("Christmas", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                nonSeasonal.Add(path);
                if (year > 0 && MatchesCampaignYear(path, year))
                    yearMatched.Add(path);
            }

            if (yearMatched.Count > 0)
                return yearMatched.ToArray();
            return nonSeasonal.Count > 0 ? nonSeasonal.ToArray() : allAssets;
        }

        public static float ComputeQsbFactor(double timeSec, float propagationFactor, bool isNight)
        {
            if (double.IsNaN(timeSec) || double.IsInfinity(timeSec))
                return 1f;
            float prop = IsFinite(propagationFactor) ? Clamp01(propagationFactor) : 1f;
            float weakness = 1f - prop;
            float depth = 0.04f + weakness * 0.34f + (isNight ? 0.14f : 0f);
            if (depth > 0.52f)
                depth = 0.52f;

            double wave = 0.62 * Math.Sin(2.0 * Math.PI * 0.11 * timeSec)
                + 0.38 * Math.Sin(2.0 * Math.PI * 0.047 * timeSec + 1.3);
            float factor = 1f - depth * 0.5f * (1f - (float)wave);
            return Clamp01(factor);
        }

        public static float ComputeListeningGainFactor(
            bool atDfChair,
            bool insideBoat,
            bool shipLoudspeakersPlayingMusic)
        {
            if (atDfChair)
                return 1f;
            if (!insideBoat || shipLoudspeakersPlayingMusic)
                return 0f;
            return 0.35f;
        }

        private static bool MatchesCampaignYear(string path, int year)
        {
            if (string.IsNullOrEmpty(path) || year < 1900)
                return false;

            int len = path.Length;
            for (int i = 0; i <= len - 4; i++)
            {
                int firstYear;
                if (!TryParseFourDigitYear(path, i, out firstYear))
                    continue;

                if (i + 9 <= len && IsRangeDash(path[i + 4]))
                {
                    int secondYear;
                    if (TryParseFourDigitYear(path, i + 5, out secondYear) && secondYear >= firstYear)
                    {
                        if (year >= firstYear && year <= secondYear)
                            return true;
                        i += 8;
                        continue;
                    }
                }

                if (firstYear == year)
                    return true;
            }
            return false;
        }

        private static bool IsRangeDash(char ch)
        {
            return ch == '-' || ch == '\u2013' || ch == '\u2014';
        }

        private static bool TryParseFourDigitYear(string text, int start, out int year)
        {
            year = 0;
            if (start < 0 || start + 4 > text.Length)
                return false;
            if (start > 0 && char.IsDigit(text[start - 1]))
                return false;
            if (start + 4 < text.Length && char.IsDigit(text[start + 4]))
                return false;

            int value = 0;
            for (int j = 0; j < 4; j++)
            {
                char c = text[start + j];
                if (c < '0' || c > '9')
                    return false;
                value = value * 10 + (c - '0');
            }
            if (value < 1920 || value > 1960)
                return false;
            year = value;
            return true;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
                return 0f;
            return value > 1f ? 1f : value;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
