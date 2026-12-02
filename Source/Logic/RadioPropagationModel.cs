using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure WWII longwave / mediumwave groundwave + night ionospheric skywave
    /// propagation model for broadcast RDF stations on Telefunken T3PLLa38.
    /// Zero Unity dependency; offline unit-tested in RadioPropagationModelTests.
    /// </summary>
    public static class RadioPropagationModel
    {
        private const float LongwaveCutoffKHz = 340f;
        private const float MinPowerKw = 1f;
        private const float FullStrengthRatio = 0.35f;
        private const float LongwaveNightMultiplier = 1.45f;
        private const float MediumwaveNightMultiplier = 2.20f;

        /// <summary>
        /// Computes the maximum usable reception range (km) for a broadcast
        /// transmitter of <paramref name="powerW"/> watts at <paramref name="frequencyKHz"/>.
        /// Longwave (Band II) propagates farther over water by day; mediumwave
        /// (Bands III-IV) has shorter daytime groundwave range and expands
        /// substantially at night via E/F-layer ionospheric skywave.
        /// </summary>
        public static float ComputeMaxRangeKm(int powerW, float frequencyKHz, bool isNight)
        {
            if (powerW <= 0 || float.IsNaN(frequencyKHz) || float.IsInfinity(frequencyKHz) || frequencyKHz <= 0f)
                return 0f;

            double powerKw = Math.Max(MinPowerKw, powerW / 1000.0);
            double baseDayKm;
            double nightFactor;

            if (frequencyKHz <= LongwaveCutoffKHz)
            {
                baseDayKm = 360.0 * Math.Pow(powerKw, 0.26);
                nightFactor = LongwaveNightMultiplier;
            }
            else
            {
                double freqRef = Math.Max(500.0, frequencyKHz);
                baseDayKm = 240.0 * Math.Pow(powerKw, 0.28) * Math.Pow(500.0 / freqRef, 0.35);
                nightFactor = MediumwaveNightMultiplier;
            }

            return (float)(isNight ? baseDayKm * nightFactor : baseDayKm);
        }

        /// <summary>
        /// Computes distance propagation gain [0..1]. Within 35% of max range
        /// returns 1.0 (strong groundwave); between 35% and 100% rolls off
        /// smoothly into static; at or beyond max range returns 0.0.
        /// </summary>
        public static float ComputeDistanceGain(float distanceKm, int powerW, float frequencyKHz, bool isNight)
        {
            if (float.IsNaN(distanceKm) || float.IsInfinity(distanceKm) || distanceKm < 0f)
                return 0f;

            float maxRangeKm = ComputeMaxRangeKm(powerW, frequencyKHz, isNight);
            if (maxRangeKm <= 0f || distanceKm >= maxRangeKm)
                return 0f;

            float ratio = distanceKm / maxRangeKm;
            if (ratio <= FullStrengthRatio)
                return 1f;

            float t = (ratio - FullStrengthRatio) / (1f - FullStrengthRatio);
            float cosine = 0.5f * (1f + (float)Math.Cos(Math.PI * t));
            return Math.Max(0f, Math.Min(1f, cosine));
        }

        /// <summary>
        /// True when <paramref name="zoneIndex"/> is a kHz receiver band (Bands I-V:
        /// 70-3600 kHz on Telefunken T3PLLa38).
        /// </summary>
        public static bool IsBandReceivable(int zoneIndex)
        {
            return zoneIndex >= 0 && zoneIndex < DialConfig.Bands.Length;
        }

        public static bool IsFrequencyInBand(float stationFreqKHz, int zoneIndex)
        {
            if (!IsBandReceivable(zoneIndex) || float.IsNaN(stationFreqKHz) || float.IsInfinity(stationFreqKHz))
                return false;

            BandConfig band = DialConfig.Bands[zoneIndex];
            return stationFreqKHz >= band.RangeMin && stationFreqKHz <= band.RangeMax;
        }

        /// <summary>
        /// True when the station is historically commissioned and not yet
        /// decommissioned on <paramref name="utc"/>. Default/unknown date returns
        /// true so offline tests without a clock keep working.
        /// DirectionalSonne beacons remain available from campaign start.
        /// </summary>
        public static bool IsStationActiveOnDate(BeaconStation station, DateTime utc)
        {
            if (utc == default(DateTime) || station.Role == BeaconStationRole.DirectionalSonne)
                return true;
            if (utc < station.Commissioned)
                return false;
            return !station.Decommissioned.HasValue || utc <= station.Decommissioned.Value;
        }

        /// <summary>
        /// True when <paramref name="utc"/> falls inside the station's daily
        /// UTC operating window and outside any scheduled daily or Wednesday
        /// maintenance window. Default/unknown date returns true so offline
        /// tests without a clock keep working.
        /// </summary>
        public static bool IsStationOnSchedule(BeaconStation station, DateTime utc)
        {
            if (utc == default(DateTime))
                return true;
            if (IsInMaintenanceWindow(station.Schedule, utc))
                return false;
            int start = station.Schedule.DailyStartMinutesUtc;
            int end = station.Schedule.DailyEndMinutesUtc;
            if (start <= 0 && end >= 1440)
                return true;
            if (end <= start)
                return true;
            int minuteOfDay = utc.Hour * 60 + utc.Minute;
            return minuteOfDay >= start && minuteOfDay < end;
        }

        /// <summary>
        /// True when <paramref name="utc"/> falls inside a configured daily or
        /// Wednesday maintenance outage window in <paramref name="schedule"/>.
        /// </summary>
        public static bool IsInMaintenanceWindow(BeaconOperatingSchedule schedule, DateTime utc)
        {
            if (utc == default(DateTime))
                return false;
            int minuteOfDay = utc.Hour * 60 + utc.Minute;
            if (IsMinuteInWindow(minuteOfDay, schedule.DailyMaintenanceStartMinutesUtc, schedule.DailyMaintenanceEndMinutesUtc))
                return true;
            return utc.DayOfWeek == DayOfWeek.Wednesday
                && IsMinuteInWindow(minuteOfDay, schedule.WednesdayMaintenanceStartMinutesUtc, schedule.WednesdayMaintenanceEndMinutesUtc);
        }

        public static bool IsStationOnAir(BeaconStation station, DateTime utc)
        {
            return IsStationActiveOnDate(station, utc) && IsStationOnSchedule(station, utc);
        }

        private static bool IsMinuteInWindow(int minuteOfDay, int startMinutes, int endMinutes)
        {
            return startMinutes >= 0 && endMinutes > startMinutes
                && minuteOfDay >= startMinutes && minuteOfDay < endMinutes;
        }
    }
}
