using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class WorldWarRadioMatcherTests
    {
        [Fact]
        public void FindBestTransmissionIndex_PrefersWwrEntityOverVanillaFallbackAndSkipsZeroStrength()
        {
            BeaconStation berlin = BeaconData.Stations[6]; // Deutschlandsender -> ["Radio Berlin", "Radio Wilhelmshaven"]
            var active = new[]
            {
                new GameRadioTransmissionInfo { EntityName = "Radio Wilhelmshaven", Key = "Radio Wilhelmshaven", SignalStrength = 0f, TrackCount = 0 },
                new GameRadioTransmissionInfo { EntityName = "Radio Wilhelmshaven", Key = "Vanilla WHV", SignalStrength = 10f, TrackCount = 5 },
                new GameRadioTransmissionInfo { EntityName = "Radio Berlin", Key = "(DE) RRG - Berlin 1939 August", SignalStrength = 14f, TrackCount = 40 },
                new GameRadioTransmissionInfo { EntityName = "Radio Berlin", Key = "(DE) RRG - Berlin 1939 September", SignalStrength = 14f, TrackCount = 42 }
            };

            int idx = WorldWarRadioMatcher.FindBestTransmissionIndex(berlin, active);
            Assert.Equal(3, idx);
        }

        [Fact]
        public void FindBestTransmissionIndex_FallsBackToVanillaWhenWwrAbsent()
        {
            BeaconStation berlin = BeaconData.Stations[6];
            var active = new[]
            {
                new GameRadioTransmissionInfo { EntityName = "Radio Wilhelmshaven", Key = "Radio Wilhelmshaven", SignalStrength = 12f, TrackCount = 8 }
            };

            Assert.Equal(0, WorldWarRadioMatcher.FindBestTransmissionIndex(berlin, active));
        }

        [Fact]
        public void FindBestTransmissionIndex_ReturnsMinusOneWhenNoPlayableTracks()
        {
            BeaconStation bbc = BeaconData.Stations[5];
            var active = new[]
            {
                new GameRadioTransmissionInfo { EntityName = "Radio London", Key = "Radio London", SignalStrength = 0f, TrackCount = 10 },
                new GameRadioTransmissionInfo { EntityName = "Radio London", Key = "Empty", SignalStrength = 14f, TrackCount = 0 }
            };

            Assert.Equal(-1, WorldWarRadioMatcher.FindBestTransmissionIndex(bbc, active));
        }

        [Fact]
        public void ComputeBroadcastVolume_ScalesByGainVolumeAndTubeAndMutesWhenOffOrSuppressed()
        {
            Assert.Equal(0f, WorldWarRadioMatcher.ComputeBroadcastVolume(0.8f, 1f, 1f, false, false));
            Assert.Equal(0f, WorldWarRadioMatcher.ComputeBroadcastVolume(0.8f, 1f, 1f, true, true));
            Assert.Equal(0f, WorldWarRadioMatcher.ComputeBroadcastVolume(0.005f, 1f, 1f, true, false));

            float full = WorldWarRadioMatcher.ComputeBroadcastVolume(1f, 1f, 1f, true, false);
            float half = WorldWarRadioMatcher.ComputeBroadcastVolume(0.5f, 1f, 1f, true, false);
            float distant = WorldWarRadioMatcher.ComputeBroadcastVolume(0.34f, 1f, 1f, true, false);
            float nearNull = WorldWarRadioMatcher.ComputeBroadcastVolume(0.011f, 1f, 1f, true, false);
            Assert.Equal(WorldWarRadioMatcher.BroadcastVolumeScale, full, 4);
            Assert.True(half > full * 0.5f && half < full,
                "Soft AM AGC should lift mid-strength broadcasts above raw linear gain while staying below full");
            Assert.True(distant > 0.5f && distant < half,
                "Distant broadcast (~0.34 gain) should remain clearly audible");
            Assert.True(nearNull > 0f && nearNull < 0.06f,
                "Volume must ramp continuously from 0 at MinAudibleGain for a clean Peilen null");
        }

        [Fact]
        public void FilterCutoff_WidensWithSignalStrengthInsideT3Passband()
        {
            float weak = WorldWarRadioMatcher.ComputeFilterLowPassCutoffHz(0f);
            float strong = WorldWarRadioMatcher.ComputeFilterLowPassCutoffHz(1f);
            Assert.Equal(WorldWarRadioMatcher.MinLowPassCutoffHz, weak, 2);
            Assert.Equal(WorldWarRadioMatcher.MaxLowPassCutoffHz, strong, 2);
            Assert.True(strong > weak);
        }

        [Fact]
        public void PickNextTrackIndex_AvoidsImmediateRepeatWhenMultipleTracksExist()
        {
            Assert.Equal(-1, WorldWarRadioMatcher.PickNextTrackIndex(0, -1, 0.5));
            Assert.Equal(0, WorldWarRadioMatcher.PickNextTrackIndex(1, 0, 0.5));
            Assert.Equal(1, WorldWarRadioMatcher.PickNextTrackIndex(4, 0, 0.0));
            Assert.Equal(0, WorldWarRadioMatcher.PickNextTrackIndex(4, 3, 0.9));
        }

        [Fact]
        public void FilterTracksForCampaignDate_ExcludesChristmasOutsideDecemberAndPrefersEraTracks()
        {
            var assets = new[]
            {
                "Radio/Germany/Music/1933-1939/TrackA",
                "Radio/Germany/Music/1943/TrackB",
                "Radio/Germany/Music/Christmas/SilentNight"
            };

            string[] sept1939 = WorldWarRadioMatcher.FilterTracksForCampaignDate(
                assets, new System.DateTime(1939, 9, 3));
            Assert.Single(sept1939);
            Assert.Equal("Radio/Germany/Music/1933-1939/TrackA", sept1939[0]);

            string[] dec1943 = WorldWarRadioMatcher.FilterTracksForCampaignDate(
                assets, new System.DateTime(1943, 12, 24));
            Assert.Contains("Radio/Germany/Music/1943/TrackB", dec1943);

            Assert.True(WorldWarRadioMatcher.IsWorldWarRadioTrack("Radio/England/Music/1933-1939/Song"));
            Assert.False(WorldWarRadioMatcher.IsWorldWarRadioTrack("Music/ANW2066_04_Brooklyn-Boogie"));
        }

        [Fact]
        public void FilterTracksForCampaignDate_ParsesArbitraryYearRangesAndEnDashes()
        {
            var assets = new[]
            {
                "Radio/Denmark/Music/1933-1939/EarlySwing.ogg",
                "Radio/Denmark/Music/1940-1945/OccupationEra.ogg",
                "Radio/Denmark/Broadcast/1941\u20131943/MidWarNews.ogg"
            };

            string[] mid1942 = WorldWarRadioMatcher.FilterTracksForCampaignDate(
                assets, new System.DateTime(1942, 6, 15));
            Assert.Equal(2, mid1942.Length);
            Assert.DoesNotContain("Radio/Denmark/Music/1933-1939/EarlySwing.ogg", mid1942);
            Assert.Contains("Radio/Denmark/Music/1940-1945/OccupationEra.ogg", mid1942);
            Assert.Contains("Radio/Denmark/Broadcast/1941\u20131943/MidWarNews.ogg", mid1942);
        }

        [Fact]
        public void ComputeQsbFactor_DeepensForWeakOrNightSignalsAndStaysBounded()
        {
            float minDayStrong = 1f;
            float minNightWeak = 1f;
            for (int i = 0; i < 200; i++)
            {
                double t = i * 0.25;
                float strong = WorldWarRadioMatcher.ComputeQsbFactor(t, 1.0f, false);
                float weak = WorldWarRadioMatcher.ComputeQsbFactor(t, 0.2f, true);
                Assert.InRange(strong, 0.9f, 1.0f);
                Assert.InRange(weak, 0.4f, 1.0f);
                if (strong < minDayStrong) minDayStrong = strong;
                if (weak < minNightWeak) minNightWeak = weak;
            }
            Assert.True(minNightWeak < minDayStrong - 0.25f);
        }

        [Fact]
        public void ComputeListeningGainFactor_DucksOutsideChairAndAvoidsDoubleSpeakerMusic()
        {
            Assert.Equal(1.0f, WorldWarRadioMatcher.ComputeListeningGainFactor(true, true, true), 4);
            Assert.Equal(1.0f, WorldWarRadioMatcher.ComputeListeningGainFactor(true, false, true), 4);
            Assert.Equal(0.35f, WorldWarRadioMatcher.ComputeListeningGainFactor(false, true, false), 4);
            Assert.Equal(0.0f, WorldWarRadioMatcher.ComputeListeningGainFactor(false, true, true), 4);
            Assert.Equal(0.0f, WorldWarRadioMatcher.ComputeListeningGainFactor(false, false, false), 4);
        }
    }
}
