using System;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure formatter for the station map-marker tooltip (unit-tested, no
    /// Unity types). Hover shows the station name; the pinned tooltip adds
    /// the callsign/frequency line and the country/role line, omitting any
    /// line whose data is missing. Frequency digits are invariant-cultured
    /// so a RU OS locale cannot produce a decimal comma on the map.
    /// </summary>
    public static class StationTooltipText
    {
        public static string Hover(BeaconStation station)
        {
            return station.Name ?? string.Empty;
        }

        public static string Pinned(BeaconStation station)
        {
            return Pinned(station, 0f, false, false, default(DateTime));
        }

        public static string Pinned(
            BeaconStation station,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc)
        {
            string name = station.Name ?? string.Empty;

            string callsign = null;
            float? frequencyKHz = null;
            if (station.History.IsNotNull() && station.History.Length.IsPositive())
            {
                callsign = station.History[0].Callsign;
                frequencyKHz = station.History[0].FrequencyKHz;
            }

            bool showsPowerAndRange = station.Role == BeaconStationRole.BroadcastRdf
                || station.Role == BeaconStationRole.NavalCwBeacon;
            string powerText = showsPowerAndRange && station.PowerW > 0
                ? FormatPowerKw(station.PowerW)
                : null;

            string signalLine = JoinNonEmpty(" · ",
                callsign,
                frequencyKHz.HasValue ? FormatFrequencyKhz(frequencyKHz.Value) : null,
                powerText);

            string originLine = JoinNonEmpty(" · ",
                station.Country,
                RoleLabel(station.Role));

            string rangeLine = FormatRangeLine(
                station, frequencyKHz, distanceKm, hasPosition, isNight, campaignUtc);

            return JoinNonEmpty("\n", name, signalLine, originLine, rangeLine);
        }

        private static string FormatRangeLine(
            BeaconStation station,
            float? frequencyKHz,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc)
        {
            bool usesRange = station.Role == BeaconStationRole.BroadcastRdf
                || station.Role == BeaconStationRole.NavalCwBeacon;
            if (!usesRange || !frequencyKHz.HasValue)
                return null;

            if (campaignUtc != default(DateTime))
            {
                if (!RadioPropagationModel.IsStationActiveOnDate(station, campaignUtc))
                    return "Off air";
                if (!RadioPropagationModel.IsStationOnSchedule(station, campaignUtc))
                    return "Off air (schedule)";
            }

            if (!hasPosition || float.IsNaN(distanceKm) || float.IsInfinity(distanceKm) || distanceKm < 0f)
                return null;

            float maxRangeKm = RadioPropagationModel.ComputeMaxRangeKm(
                station.PowerW, frequencyKHz.Value, isNight);
            if (maxRangeKm <= 0f)
                return null;

            int distInt = (int)Math.Round(distanceKm);
            int maxInt = (int)Math.Round(maxRangeKm);
            string status = distanceKm < maxRangeKm ? "In range" : "Out of range";
            string suffix = isNight ? " (night)" : string.Empty;
            return status + " · "
                + distInt.ToString(CultureInfo.InvariantCulture) + " / "
                + maxInt.ToString(CultureInfo.InvariantCulture) + " km" + suffix;
        }

        private static string JoinNonEmpty(string separator, params string[] parts)
        {
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]))
                    parts[count++] = parts[i];
            }

            if (count == 0)
                return string.Empty;

            string result = parts[0];
            for (int i = 1; i < count; i++)
                result += separator + parts[i];
            return result;
        }

        private static string RoleLabel(BeaconStationRole role)
        {
            if (role == BeaconStationRole.DirectionalSonne)
                return "Directional Sonne";
            if (role == BeaconStationRole.BroadcastRdf)
                return "Broadcast (DF)";
            if (role == BeaconStationRole.NavalCwBeacon)
                return "Naval CW (DF)";
            return "Radio beacon";
        }

        private static string FormatFrequencyKhz(float khz)
        {
            bool whole = khz == Math.Floor(khz);
            string digits = whole
                ? khz.ToString("F0", CultureInfo.InvariantCulture)
                : khz.ToString("F1", CultureInfo.InvariantCulture);
            return digits + " kHz";
        }

        private static string FormatPowerKw(int powerW)
        {
            float kw = powerW / 1000f;
            bool whole = kw == Math.Floor(kw);
            string digits = whole
                ? kw.ToString("F0", CultureInfo.InvariantCulture)
                : kw.ToString("F1", CultureInfo.InvariantCulture);
            return digits + " kW";
        }
    }
}
