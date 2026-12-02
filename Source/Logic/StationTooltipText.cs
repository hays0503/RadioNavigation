using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure formatter for the station map-marker tooltip (unit-tested, no
    /// Unity types). Hover shows the station name; the pinned tooltip adds
    /// the callsign/frequency/power line, country/role line, and live
    /// range/schedule/maintenance line, localized to Russian or English.
    /// Frequency digits are invariant-cultured so a RU OS locale cannot
    /// produce a decimal comma on the map.
    /// </summary>
    public static class StationTooltipText
    {
        private static readonly Dictionary<string, string> RussianCountries =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "UK", "Великобритания" },
                { "Germany", "Германия" },
                { "France", "Франция" },
                { "Norway", "Норвегия" },
                { "Spain", "Испания" },
                { "USSR", "СССР" },
                { "Netherlands", "Нидерланды" },
                { "Sweden", "Швеция" },
                { "Poland", "Польша" },
                { "Denmark", "Дания" },
                { "Ireland", "Ирландия" },
                { "Greece", "Греция" },
                { "Portugal", "Португалия" },
                { "Italy", "Италия" },
                { "USA", "США" },
                { "Finland", "Финляндия" },
                { "Cuba", "Куба" },
                { "Japan", "Япония" }
            };
        public static string Hover(BeaconStation station)
        {
            return station.Name ?? string.Empty;
        }

        public static string Pinned(BeaconStation station)
        {
            return Pinned(station, 0f, false, false, default(DateTime), "English");
        }

        public static string Pinned(
            BeaconStation station,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc)
        {
            return Pinned(station, distanceKm, hasPosition, isNight, campaignUtc, "English");
        }

        public static string Pinned(
            BeaconStation station,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc,
            string language)
        {
            bool ru = IsRussian(language);
            string name = station.Name ?? string.Empty;

            string callsign = null;
            float? frequencyKHz = null;
            if (station.History.IsNotNull() && station.History.Length.IsPositive())
            {
                callsign = station.History[0].Callsign;
                frequencyKHz = station.History[0].FrequencyKHz;
            }

            bool showsPowerAndRange = station.Role == BeaconStationRole.BroadcastRdf
                || station.Role == BeaconStationRole.NavalCwBeacon
                || station.Role == BeaconStationRole.RadioBeaconOnly;
            string powerText = showsPowerAndRange && station.PowerW > 0
                ? FormatPowerKw(station.PowerW, ru)
                : null;

            string signalLine = JoinNonEmpty(" · ",
                callsign,
                frequencyKHz.HasValue ? FormatFrequencyKhz(frequencyKHz.Value, ru) : null,
                powerText);

            string originLine = JoinNonEmpty(" · ",
                FormatCountry(station.Country, ru),
                RoleLabel(station.Role, ru));

            string statusLine = FormatStatusLine(
                station, frequencyKHz, distanceKm, hasPosition, isNight, campaignUtc, ru);

            return JoinNonEmpty("\n", name, signalLine, originLine, statusLine);
        }

        private static string FormatStatusLine(
            BeaconStation station,
            float? frequencyKHz,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc,
            bool ru)
        {
            string offAir = FormatOffAirReason(station, campaignUtc, ru);
            if (offAir != null)
                return offAir;

            if (!UsesRangeStatus(station.Role) || !frequencyKHz.HasValue || !IsValidDistance(hasPosition, distanceKm))
                return null;

            return FormatRangeMetrics(station.PowerW, frequencyKHz.Value, distanceKm, isNight, ru);
        }

        private static string FormatOffAirReason(BeaconStation station, DateTime campaignUtc, bool ru)
        {
            if (campaignUtc == default(DateTime))
                return null;
            if (!RadioPropagationModel.IsStationActiveOnDate(station, campaignUtc))
                return ru ? "Не в эфире" : "Off air";
            if (RadioPropagationModel.IsInMaintenanceWindow(station.Schedule, campaignUtc))
                return ru ? "Профилактика" : "Maintenance";
            if (!RadioPropagationModel.IsStationOnSchedule(station, campaignUtc))
                return ru ? "Не в эфире (расписание)" : "Off air (schedule)";
            return null;
        }

        private static bool UsesRangeStatus(BeaconStationRole role)
        {
            return role == BeaconStationRole.BroadcastRdf
                || role == BeaconStationRole.NavalCwBeacon
                || role == BeaconStationRole.RadioBeaconOnly;
        }

        private static bool IsValidDistance(bool hasPosition, float distanceKm)
        {
            return hasPosition
                && !float.IsNaN(distanceKm)
                && !float.IsInfinity(distanceKm)
                && distanceKm >= 0f;
        }

        private static string FormatRangeMetrics(
            int powerW,
            float frequencyKHz,
            float distanceKm,
            bool isNight,
            bool ru)
        {
            float maxRangeKm = RadioPropagationModel.ComputeMaxRangeKm(powerW, frequencyKHz, isNight);
            if (maxRangeKm <= 0f)
                return null;

            int maxInt = (int)Math.Round(maxRangeKm);
            string status = FormatRangeLabel(distanceKm < maxRangeKm, ru);
            string rangePrefix = ru ? " · дальность вещания до " : " · broadcast range up to ";
            string unit = ru ? " км" : " km";
            string suffix = FormatNightSuffix(isNight, ru);
            return status + rangePrefix
                + maxInt.ToString(CultureInfo.InvariantCulture) + unit + suffix;
        }

        private static string FormatRangeLabel(bool inRange, bool ru)
        {
            if (ru)
                return inRange ? "В зоне приёма" : "Вне зоны приёма";
            return inRange ? "In range" : "Out of range";
        }

        private static string FormatNightSuffix(bool isNight, bool ru)
        {
            if (!isNight)
                return string.Empty;
            return ru ? " (ночь)" : " (night)";
        }

        private static bool IsRussian(string language)
        {
            return string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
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

        private static string FormatCountry(string country, bool ru)
        {
            if (!ru || string.IsNullOrWhiteSpace(country))
                return country;
            string translated;
            return RussianCountries.TryGetValue(country.Trim(), out translated) ? translated : country;
        }

        private static string RoleLabel(BeaconStationRole role, bool ru)
        {
            if (role == BeaconStationRole.DirectionalSonne)
                return ru ? "Направленный маяк Sonne" : "Directional Sonne";
            if (role == BeaconStationRole.BroadcastRdf)
                return ru ? "Вещание (пеленг)" : "Broadcast (DF)";
            if (role == BeaconStationRole.NavalCwBeacon)
                return ru ? "Морской CW (пеленг)" : "Naval CW (DF)";
            return ru ? "Радиомаяк" : "Radio beacon";
        }

        private static string FormatFrequencyKhz(float khz, bool ru)
        {
            bool whole = khz == Math.Floor(khz);
            string digits = whole
                ? khz.ToString("F0", CultureInfo.InvariantCulture)
                : khz.ToString("F1", CultureInfo.InvariantCulture);
            return digits + (ru ? " кГц" : " kHz");
        }

        private static string FormatPowerKw(int powerW, bool ru)
        {
            float kw = powerW / 1000f;
            bool whole = kw == Math.Floor(kw);
            string digits = whole
                ? kw.ToString("F0", CultureInfo.InvariantCulture)
                : kw.ToString("F1", CultureInfo.InvariantCulture);
            return digits + (ru ? " кВт" : " kW");
        }
    }
}
