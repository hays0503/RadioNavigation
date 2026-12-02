using System;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    public struct RadioBearingLopSegment
    {
        public int Slot;
        public double OriginLat;
        public double OriginLon;
        public double EndLat;
        public double EndLon;
        public float TrueBearingDeg;
        public float FrequencyKHz;
        public int BandIndex;
        /// <summary>Observation time; <see cref="DateTime.MinValue"/> when the
        /// caller did not supply one (chart label then omits the clock).</summary>
        public DateTime Utc;
        /// <summary>Station name for the chart label; null/empty when the
        /// caller did not resolve a station.</summary>
        public string BeaconName;
    }

    /// <summary>
    /// Pure geometry, key naming, slot ring selection, and localized HUD feedback
    /// for plotting T3PLLa38 RDF true bearings onto UBOAT's navigation chart.
    /// Zero UnityEngine dependency; offline testable in C# 7.0.
    /// </summary>
    public static class RadioBearingLopPlot
    {
        public const int MaxLines = 8;
        public const double DefaultRayLengthKm = 220.0;
        public const double NavalCwRayLengthKm = 500.0;
        public const double BroadcastRayLengthKm = 750.0;

        private const double KmPerMapDegree = 111.3198888888889;
        private const double MaxMapLatitudeDeg = 85.0;
        private const double MaxMapLongitudeDeg = 179.9;
        private const string EndpointPrefix = "RadioNav RDFLOP ";

        public static bool TryBuildSegment(
            int slot,
            float originLat,
            float originLon,
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            double rayLengthKm,
            out RadioBearingLopSegment segment)
        {
            return TryBuildSegment(
                slot, originLat, originLon, trueBearingDeg, frequencyKHz, bandIndex,
                rayLengthKm, default(DateTime), null, out segment);
        }

        public static bool TryBuildSegment(
            int slot,
            float originLat,
            float originLon,
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            double rayLengthKm,
            DateTime utc,
            string beaconName,
            out RadioBearingLopSegment segment)
        {
            segment = default(RadioBearingLopSegment);
            if (slot < 0 || slot >= MaxLines || !IsFinite(originLat) || !IsFinite(originLon)
                || !IsFinite(trueBearingDeg) || double.IsNaN(rayLengthKm) || double.IsInfinity(rayLengthKm) || rayLengthKm <= 0.0)
                return false;
            if (Math.Abs(originLat) > MaxMapLatitudeDeg || Math.Abs(originLon) > 180f)
                return false;

            float bearing = Normalize360(trueBearingDeg);
            double rad = bearing * (Math.PI / 180.0);
            double deltaDeg = rayLengthKm / KmPerMapDegree;
            double endLat = ClampDouble(originLat + deltaDeg * Math.Cos(rad), -MaxMapLatitudeDeg, MaxMapLatitudeDeg);
            double endLon = ClampDouble(originLon + deltaDeg * Math.Sin(rad), -MaxMapLongitudeDeg, MaxMapLongitudeDeg);

            segment = new RadioBearingLopSegment
            {
                Slot = slot,
                OriginLat = originLat,
                OriginLon = originLon,
                EndLat = endLat,
                EndLon = endLon,
                TrueBearingDeg = bearing,
                FrequencyKHz = IsFinite(frequencyKHz) ? frequencyKHz : 0f,
                BandIndex = bandIndex,
                Utc = utc,
                BeaconName = string.IsNullOrWhiteSpace(beaconName) ? null : beaconName.Trim()
            };
            return true;
        }

        public static string EndpointKey(int slot, bool end)
        {
            return EndpointPrefix
                + slot.ToString(CultureInfo.InvariantCulture)
                + (end ? ":B" : ":A");
        }

        public static bool TryKey(string key, out int slot, out bool end)
        {
            slot = 0;
            end = false;
            if (key?.StartsWith(EndpointPrefix, StringComparison.Ordinal) != true)
                return false;

            int colon = key.IndexOf(':', EndpointPrefix.Length);
            if (colon <= EndpointPrefix.Length || colon != key.Length - 2)
                return false;

            char suffix = key[key.Length - 1];
            if (suffix != 'A' && suffix != 'B')
                return false;

            string slotPart = key.Substring(EndpointPrefix.Length, colon - EndpointPrefix.Length);
            if (!int.TryParse(slotPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
                return false;
            if (slot < 0 || slot >= MaxLines)
                return false;

            end = suffix == 'B';
            return true;
        }

        public static bool OwnsEndpoint(string key)
        {
            int slot;
            bool end;
            return TryKey(key, out slot, out end);
        }

        public static bool OwnsLine(string first, string second)
        {
            int s1, s2;
            bool e1, e2;
            return TryKey(first, out s1, out e1)
                && TryKey(second, out s2, out e2)
                && s1 == s2
                && e1 != e2;
        }

        /// <summary>Short label for an owned chart endpoint, e.g.
        /// <c>047° 12:05 Norddeich</c>. The label is deliberately
        /// language-neutral (the chart has no room for a localized sentence)
        /// and never leaks the reserved <c>RadioNav RDFLOP</c> key.</summary>
        public static string FormatMapPointLabel(
            float trueBearingDeg,
            DateTime utc,
            string beaconName,
            string language)
        {
            _ = language; // kept for symmetry with the HUD feedback formatters
            string label = FormatBearing3(trueBearingDeg);
            if (utc != default(DateTime))
                label = label + " " + utc.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(beaconName))
                label = label + " " + beaconName.Trim();
            return label;
        }

        public static string FormatPlottedFeedback(float trueBearingDeg, float frequencyKHz, int bandIndex, string language)
        {
            return FormatPlottedFeedback(trueBearingDeg, frequencyKHz, bandIndex, null, language);
        }

        public static string FormatPlottedFeedback(
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            string beaconName,
            string language)
        {
            bool ru = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
            string brg = FormatBearing3(trueBearingDeg);
            string station = string.IsNullOrWhiteSpace(beaconName) ? string.Empty : beaconName.Trim() + ", ";
            string freq = DialConfig.FormatFrequency(frequencyKHz, bandIndex);
            return ru
                ? "Пеленг на карту: ИП " + brg + " (" + station + freq + ")"
                : "Bearing plotted: " + brg + " (" + station + freq + ")";
        }

        public static string FormatClearedFeedback(int removedCount, string language)
        {
            bool ru = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
            if (removedCount <= 0)
                return ru ? "Радиопеленгов на карте нет" : "No RDF bearings on chart";
            return ru
                ? "Удалены линии пеленга: " + removedCount.ToString(CultureInfo.InvariantCulture)
                : "Cleared RDF bearings: " + removedCount.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatUnavailableFeedback(string language)
        {
            bool ru = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
            return ru ? "Координаты корабля недоступны" : "Ship position unavailable";
        }

        private static string FormatBearing3(float trueBearingDeg)
        {
            if (!IsFinite(trueBearingDeg))
                return "000\u00B0";

            // Round first, then fold: 359.6 must render as 000, not 360.
            long rounded = (long)Math.Round((decimal)Normalize360(trueBearingDeg), MidpointRounding.AwayFromZero);
            return (rounded % 360).ToString("000", CultureInfo.InvariantCulture) + "\u00B0";
        }

        private static float Normalize360(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static double ClampDouble(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
