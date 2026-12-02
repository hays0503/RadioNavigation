using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class RadioPropagationModelTests
    {
        [Fact]
        public void HigherPower_ProducesLongerRange()
        {
            float range60Kw = RadioPropagationModel.ComputeMaxRangeKm(60000, 200f, false);
            float range150Kw = RadioPropagationModel.ComputeMaxRangeKm(150000, 200f, false);
            float range500Kw = RadioPropagationModel.ComputeMaxRangeKm(500000, 200f, false);

            Assert.True(range60Kw > 800f);
            Assert.True(range150Kw > range60Kw);
            Assert.True(range500Kw > range150Kw);
        }

        [Fact]
        public void NightSkywave_ExtendsRangeEspeciallyOnMediumwave()
        {
            float lwDay = RadioPropagationModel.ComputeMaxRangeKm(150000, 200f, false);
            float lwNight = RadioPropagationModel.ComputeMaxRangeKm(150000, 200f, true);
            float mwDay = RadioPropagationModel.ComputeMaxRangeKm(100000, 713f, false);
            float mwNight = RadioPropagationModel.ComputeMaxRangeKm(100000, 713f, true);

            Assert.True(lwNight > lwDay);
            Assert.True(mwNight > mwDay * 2.0f);
            Assert.True(lwDay > mwDay);
        }

        [Fact]
        public void DistanceGain_FullNearTransmitter_SmoothRolloff_ZeroBeyondMaxRange()
        {
            float maxKm = RadioPropagationModel.ComputeMaxRangeKm(150000, 200f, false);
            Assert.Equal(1f, RadioPropagationModel.ComputeDistanceGain(100f, 150000, 200f, false), 4);

            float mid = RadioPropagationModel.ComputeDistanceGain(maxKm * 0.65f, 150000, 200f, false);
            float far = RadioPropagationModel.ComputeDistanceGain(maxKm * 0.90f, 150000, 200f, false);
            Assert.InRange(mid, 0.2f, 0.95f);
            Assert.InRange(far, 0.001f, mid);

            Assert.Equal(0f, RadioPropagationModel.ComputeDistanceGain(maxKm, 150000, 200f, false));
            Assert.Equal(0f, RadioPropagationModel.ComputeDistanceGain(maxKm + 500f, 150000, 200f, false));
        }

        [Fact]
        public void InvalidInputs_ReturnZero()
        {
            Assert.Equal(0f, RadioPropagationModel.ComputeMaxRangeKm(0, 200f, false));
            Assert.Equal(0f, RadioPropagationModel.ComputeMaxRangeKm(150000, 0f, false));
            Assert.Equal(0f, RadioPropagationModel.ComputeMaxRangeKm(150000, float.NaN, false));
            Assert.Equal(0f, RadioPropagationModel.ComputeDistanceGain(-10f, 150000, 200f, false));
            Assert.Equal(0f, RadioPropagationModel.ComputeDistanceGain(float.NaN, 150000, 200f, false));
        }

        [Fact]
        public void BandCoverage_AcceptsAllFiveT3KhzBandsAndRejectsOutOfRange()
        {
            Assert.False(RadioPropagationModel.IsBandReceivable(-1));
            Assert.True(RadioPropagationModel.IsBandReceivable(0));
            Assert.True(RadioPropagationModel.IsBandReceivable(1));
            Assert.True(RadioPropagationModel.IsBandReceivable(2));
            Assert.True(RadioPropagationModel.IsBandReceivable(3));
            Assert.True(RadioPropagationModel.IsBandReceivable(4));
            Assert.False(RadioPropagationModel.IsBandReceivable(5));

            Assert.True(RadioPropagationModel.IsFrequencyInBand(129f, 0));
            Assert.False(RadioPropagationModel.IsFrequencyInBand(129f, 1));
            Assert.True(RadioPropagationModel.IsFrequencyInBand(200f, 1));
            Assert.False(RadioPropagationModel.IsFrequencyInBand(200f, 2));
            Assert.True(RadioPropagationModel.IsFrequencyInBand(713f, 2));
            Assert.True(RadioPropagationModel.IsFrequencyInBand(880f, 3));
        }

        [Fact]
        public void IsStationOnSchedule_RespectsDailyOperatingWindow()
        {
            BeaconStation bbc = BeaconData.Stations[5]; // 24/7
            Assert.True(RadioPropagationModel.IsStationOnSchedule(bbc, new System.DateTime(1941, 6, 1, 2, 30, 0)));

            BeaconStation hilversum = BeaconData.Stations[9]; // 05:00-23:00 UTC
            Assert.Equal("Hilversum (AVRO)", hilversum.Name);
            Assert.False(RadioPropagationModel.IsStationOnSchedule(hilversum, new System.DateTime(1941, 6, 1, 2, 30, 0)));
            Assert.True(RadioPropagationModel.IsStationOnSchedule(hilversum, new System.DateTime(1941, 6, 1, 14, 0, 0)));
            Assert.False(RadioPropagationModel.IsStationOnSchedule(hilversum, new System.DateTime(1941, 6, 1, 23, 30, 0)));
        }

        [Fact]
        public void IsInMaintenanceWindow_EnforcesDailyAndWednesdayOutagesForSonneBeacons()
        {
            BeaconStation bushmills = BeaconData.Stations[0]; // Daily 16:00-16:15 UTC, Wed 11:00-12:00 UTC
            Assert.Equal("Bushmills", bushmills.Name);
            // 1941-06-04 is Wednesday
            Assert.True(RadioPropagationModel.IsInMaintenanceWindow(bushmills.Schedule, new System.DateTime(1941, 6, 4, 11, 30, 0)));
            Assert.False(RadioPropagationModel.IsStationOnSchedule(bushmills, new System.DateTime(1941, 6, 4, 11, 30, 0)));
            // 1941-06-05 is Thursday: 11:30 UTC is active, 16:05 UTC is daily maintenance
            Assert.False(RadioPropagationModel.IsInMaintenanceWindow(bushmills.Schedule, new System.DateTime(1941, 6, 5, 11, 30, 0)));
            Assert.True(RadioPropagationModel.IsStationOnSchedule(bushmills, new System.DateTime(1941, 6, 5, 11, 30, 0)));
            Assert.True(RadioPropagationModel.IsInMaintenanceWindow(bushmills.Schedule, new System.DateTime(1941, 6, 5, 16, 5, 0)));
            Assert.False(RadioPropagationModel.IsStationOnSchedule(bushmills, new System.DateTime(1941, 6, 5, 16, 5, 0)));
        }

        [Fact]
        public void IsStationActiveOnDate_RespectsCommissionedAndDecommissionedDates()
        {
            BeaconStation warsaw = BeaconData.Stations[11]; // Polskie Radio Raszyn, decommissioned 1939-09-07
            Assert.Equal("Polskie Radio Raszyn", warsaw.Name);
            Assert.True(RadioPropagationModel.IsStationActiveOnDate(warsaw, default(System.DateTime)));
            Assert.True(RadioPropagationModel.IsStationActiveOnDate(warsaw, new System.DateTime(1939, 9, 3)));
            Assert.False(RadioPropagationModel.IsStationActiveOnDate(warsaw, new System.DateTime(1939, 9, 10)));
            Assert.False(RadioPropagationModel.IsStationActiveOnDate(warsaw, new System.DateTime(1930, 1, 1)));
        }
    }
}
