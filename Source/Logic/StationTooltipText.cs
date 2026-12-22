using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure formatter for the station map-marker tooltip (unit-tested, no
    /// Unity types). Hover shows the station name; the pinned tooltip adds
    /// the callsign/frequency/power line, country/role line, and live
    /// range/schedule/maintenance line, localized to Russian, German or English.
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

        private static readonly Dictionary<string, string> GermanCountries =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "UK", "Großbritannien" },
                { "Germany", "Deutschland" },
                { "France", "Frankreich" },
                { "Norway", "Norwegen" },
                { "Spain", "Spanien" },
                { "USSR", "UdSSR" },
                { "Netherlands", "Niederlande" },
                { "Sweden", "Schweden" },
                { "Poland", "Polen" },
                { "Denmark", "Dänemark" },
                { "Ireland", "Irland" },
                { "Greece", "Griechenland" },
                { "Italy", "Italien" },
                { "Finland", "Finnland" },
                { "Cuba", "Kuba" }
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
                ? FormatPowerKw(station.PowerW, language)
                : null;

            string signalLine = JoinNonEmpty(" · ",
                callsign,
                frequencyKHz.HasValue ? FormatFrequencyKhz(frequencyKHz.Value, language) : null,
                powerText);

            string originLine = JoinNonEmpty(" · ",
                FormatCountry(station.Country, language),
                RoleLabel(station.Role, language));

            string statusLine = FormatStatusLine(
                station, frequencyKHz, distanceKm, hasPosition, isNight, campaignUtc, language);

            return JoinNonEmpty("\n", name, signalLine, originLine, statusLine);
        }

        private static string FormatStatusLine(
            BeaconStation station,
            float? frequencyKHz,
            float distanceKm,
            bool hasPosition,
            bool isNight,
            DateTime campaignUtc,
            string language)
        {
            string offAir = FormatOffAirReason(station, campaignUtc, language);
            if (offAir != null)
                return offAir;

            if (!UsesRangeStatus(station.Role) || !frequencyKHz.HasValue || !IsValidDistance(hasPosition, distanceKm))
                return null;

            return FormatRangeMetrics(station.PowerW, frequencyKHz.Value, distanceKm, isNight, language);
        }

        private static string FormatOffAirReason(BeaconStation station, DateTime campaignUtc, string language)
        {
            if (campaignUtc == default(DateTime))
                return null;
            if (!RadioPropagationModel.IsStationActiveOnDate(station, campaignUtc))
                return GameText.Pick(language, "Не в эфире", "Nicht auf Sendung", "Off air");
            if (RadioPropagationModel.IsInMaintenanceWindow(station.Schedule, campaignUtc))
                return GameText.Pick(language, "Профилактика", "Wartung", "Maintenance");
            if (!RadioPropagationModel.IsStationOnSchedule(station, campaignUtc))
                return GameText.Pick(language, "Не в эфире (расписание)", "Nicht auf Sendung (Sendeplan)", "Off air (schedule)");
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
            string language)
        {
            float maxRangeKm = RadioPropagationModel.ComputeMaxRangeKm(powerW, frequencyKHz, isNight);
            if (maxRangeKm <= 0f)
                return null;

            int maxInt = (int)Math.Round(maxRangeKm);
            string status = FormatRangeLabel(distanceKm < maxRangeKm, language);
            string rangePrefix = GameText.Pick(language, " · дальность вещания до ", " · Sendereichweite bis ", " · broadcast range up to ");
            string unit = GameText.Pick(language, " км", " km", " km");
            string suffix = FormatNightSuffix(isNight, language);
            return status + rangePrefix
                + maxInt.ToString(CultureInfo.InvariantCulture) + unit + suffix;
        }

        private static string FormatRangeLabel(bool inRange, string language)
        {
            return inRange
                ? GameText.Pick(language, "В зоне приёма", "In Reichweite", "In range")
                : GameText.Pick(language, "Вне зоны приёма", "Außer Reichweite", "Out of range");
        }

        private static string FormatNightSuffix(bool isNight, string language)
        {
            if (!isNight)
                return string.Empty;
            return GameText.Pick(language, " (ночь)", " (Nacht)", " (night)");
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

        private static string FormatCountry(string country, string language)
        {
            Dictionary<string, string> countries = GameText.Pick(language, RussianCountries, GermanCountries, null);
            if (countries == null || string.IsNullOrWhiteSpace(country))
                return country;
            string translated;
            return countries.TryGetValue(country.Trim(), out translated) ? translated : country;
        }

        private static string RoleLabel(BeaconStationRole role, string language)
        {
            if (role == BeaconStationRole.DirectionalSonne)
                return GameText.Pick(language, "Направленный маяк Sonne", "Richtfunkfeuer Sonne", "Directional Sonne");
            if (role == BeaconStationRole.BroadcastRdf)
                return GameText.Pick(language, "Вещание (пеленг)", "Rundfunk (Peilung)", "Broadcast (DF)");
            if (role == BeaconStationRole.NavalCwBeacon)
                return GameText.Pick(language, "Морской CW (пеленг)", "Marine-CW (Peilung)", "Naval CW (DF)");
            return GameText.Pick(language, "Радиомаяк", "Funkfeuer", "Radio beacon");
        }

        private static string FormatFrequencyKhz(float khz, string language)
        {
            bool whole = khz == Math.Floor(khz);
            string digits = whole
                ? khz.ToString("F0", CultureInfo.InvariantCulture)
                : khz.ToString("F1", CultureInfo.InvariantCulture);
            return digits + GameText.Pick(language, " кГц", " kHz", " kHz");
        }

        private static string FormatPowerKw(int powerW, string language)
        {
            float kw = powerW / 1000f;
            bool whole = kw == Math.Floor(kw);
            string digits = whole
                ? kw.ToString("F0", CultureInfo.InvariantCulture)
                : kw.ToString("F1", CultureInfo.InvariantCulture);
            return digits + GameText.Pick(language, " кВт", " kW", " kW");
        }
    }
}
