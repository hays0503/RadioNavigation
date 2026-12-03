using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class StationManagerTests
    {
        private static StationManager Create()
        {
            var fleet = new StationFleet((i, e, c) => { }, i => { });
            return new StationManager(fleet);
        }

        private static float[] TwoDistinctSonneFreqs()
        {
            var freqs = new System.Collections.Generic.List<float>();
            foreach (var station in BeaconData.Stations)
            {
                if (station.Role != BeaconStationRole.DirectionalSonne
                    || station.History == null
                    || station.History.Length == 0
                    || !station.History[0].FrequencyKHz.HasValue)
                    continue;
                float f = station.History[0].FrequencyKHz.Value;
                if (!freqs.Contains(f))
                    freqs.Add(f);
                if (freqs.Count == 2)
                    break;
            }
            if (freqs.Count < 2)
                throw new InvalidOperationException("need two distinct Sonne frequencies");
            return freqs.ToArray();
        }

        [Fact]
        public void UpdateGains_OutOfZone_ZeroesGains()
        {
            StationManager manager = Create();
            float freq = TwoDistinctSonneFreqs()[0];
            manager.UpdateGains(true, freq, 20f, null);

            manager.UpdateGains(false, freq, 20f, null);

            Assert.Equal(-1, manager.DominantStationIndex);
            foreach (StationState state in manager.Stations)
                Assert.Equal(0f, state.Gain);
        }

        [Fact]
        public void UpdateGains_Tuned_DominantSelected()
        {
            StationManager manager = Create();

            manager.UpdateGains(true, TwoDistinctSonneFreqs()[0], 20f, null);

            Assert.True(manager.DominantStationIndex >= 0);
            Assert.True(manager.Stations[manager.DominantStationIndex].Gain > 0f);
        }

        [Fact]
        public void UpdateGains_DominantChange_FiresCallback()
        {
            StationManager manager = Create();
            float[] freqs = TwoDistinctSonneFreqs();
            int fires = 0;
            Action onChange = () => fires++;

            manager.UpdateGains(true, freqs[0], 20f, onChange);
            int firstDom = manager.DominantStationIndex;
            Assert.Equal(1, fires);
            manager.UpdateGains(true, freqs[0], 20f, onChange);
            Assert.Equal(1, fires);
            manager.UpdateGains(true, freqs[1], 20f, onChange);
            Assert.NotEqual(firstDom, manager.DominantStationIndex);
            Assert.Equal(2, fires);
        }

        [Fact]
        public void IsDominantAudible_Gating()
        {
            StationManager manager = Create();
            float freq = TwoDistinctSonneFreqs()[0];

            Assert.False(manager.IsDominantAudible(0, true));

            manager.UpdateGains(true, freq, 20f, null);
            int dom = manager.DominantStationIndex;

            Assert.True(manager.IsDominantAudible(dom, true));
            Assert.False(manager.IsDominantAudible(dom, false));
        }

        [Fact]
        public void GetStationDiagnostics_InvalidIndex_Default()
        {
            StationManager manager = Create();

            Assert.Equal(default(StationDiagnostics), manager.GetStationDiagnostics(-1));
            Assert.Equal(default(StationDiagnostics), manager.GetStationDiagnostics(999));
        }

        [Fact]
        public void UpdatePosition_NaN_Rejected()
        {
            StationManager manager = Create();

            manager.UpdatePosition(float.NaN, 0f);

            Assert.False(manager.HasPosition);

            manager.UpdatePosition(50f, 0f);

            Assert.True(manager.HasPosition);
            Assert.Equal(50f, manager.PlayerLatitude);
        }

        [Fact]
        public void UpdateGains_PreservesActiveKeyerPitchSplit_AndFiresDominantChangedWhenCleared()
        {
            StationManager manager = Create();
            float freq = TwoDistinctSonneFreqs()[0];

            int changed = 0;
            manager.UpdateGains(true, freq, 20f, () => changed++);
            Assert.Equal(1, changed);
            int dom = manager.DominantStationIndex;
            Assert.True(dom >= 0);

            // Simulate active Morse dot/dash keyer state and verify UpdateGains preserves ±150 Hz pitch offset.
            manager.Keyers[dom].LoadConsol(new[] { NavigationElementType.Dash });
            manager.UpdateGains(true, freq, 20f, () => changed++);
            Assert.Equal(manager.Stations[dom].BeatFrequency - Constants.DashPitchOffsetHz,
                manager.Carriers[dom].Frequency, 2);

            // Tuning out of zone / off-station clears DominantStationIndex and notifies decoder.Clear.
            manager.UpdateGains(false, freq, 20f, () => changed++);
            Assert.Equal(-1, manager.DominantStationIndex);
            Assert.Equal(2, changed);
        }

        [Fact]
        public void UpdateGains_StowingLoopClearsCarrierAndRaisingItRestoresReception()
        {
            var manager = Create();
            float freq = TwoDistinctSonneFreqs()[0];
            var state = T3PLLa38DfSnapshot.DefaultOmni;

            manager.UpdateGains(true, freq, 20f, state, null);
            int stationIndex = manager.DominantStationIndex;
            Assert.True(stationIndex >= 0);
            float surfaceGain = manager.Stations[stationIndex].Gain;

            state.LoopSubmergenceLoss01 = 0.75f;
            manager.UpdateGains(true, freq, 20f, state, null);
            Assert.Equal(surfaceGain * 0.25f, manager.Stations[stationIndex].Gain, 5);

            state.LoopSubmergenceLoss01 = 1f;
            manager.UpdateGains(true, freq, 20f, state, null);
            Assert.Equal(0f, manager.Stations[stationIndex].Gain);
            Assert.Equal(-1, manager.DominantStationIndex);

            state.LoopSubmergenceLoss01 = 0f;
            manager.UpdateGains(true, freq, 20f, state, null);
            Assert.Equal(surfaceGain, manager.Stations[stationIndex].Gain, 5);
        }

        [Fact]
        public void UpdateGains_DfPeilen_NullsGainAlongStationBearing()
        {
            StationManager manager = Create();
            manager.UpdatePosition(48.0f, -6.0f);
            float freq = TwoDistinctSonneFreqs()[0];

            manager.UpdateGains(true, freq, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            int dom = manager.DominantStationIndex;
            Assert.True(dom >= 0);
            float omniGain = manager.Stations[dom].Gain;
            Assert.True(omniGain > 0f);

            float brg = manager.Stations[dom].CurrentBearing;
            float compDeg = (T3PLLa38DfMath.ComputeTargetTrubung(brg, 1) / 0.35f) * T3PLLa38ControlMath.ReglerPeilenMaxDeg;
            var alignedPeilen = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = false,
                ReglerPeilenDeg = compDeg,
                ReglerSeiteDeg = 60f,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = brg,
                ShipCourseDeg = 0f
            };

            manager.UpdateGains(true, freq, 20f, alignedPeilen, null);
            Assert.True(manager.Stations[dom].Gain < omniGain * 0.05f, "Aligned Peilen should null station gain");
        }

        [Fact]
        public void RdfToAudioPipeline_ProducesAudiblePeilenNullAndSeiteFrontBackContrast()
        {
            StationManager manager = Create();
            manager.UpdatePosition(48.0f, -6.0f);
            float freq = TwoDistinctSonneFreqs()[0];

            manager.UpdateGains(true, freq, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            int dom = manager.DominantStationIndex;
            Assert.True(dom >= 0);

            float brg = manager.Stations[dom].CurrentBearing;
            float compDeg = (T3PLLa38DfMath.ComputeTargetTrubung(brg, 1) / 0.35f) * T3PLLa38ControlMath.ReglerPeilenMaxDeg;

            var engine = new AudioSynthesisEngine(42);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(1, false);
            manager.Keyers[dom].LoadConsol(new[] { NavigationElementType.Dash });
            manager.Keyers[dom].Advance();

            var peilenNull = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = false,
                ReglerPeilenDeg = compDeg,
                ReglerSeiteDeg = 60f,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = brg,
                ShipCourseDeg = 0f
            };
            manager.UpdateGains(true, freq, 20f, peilenNull, null);
            float[] nullBuf = new float[1024];
            engine.ProcessAudio(nullBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            var peilenBroad = peilenNull;
            peilenBroad.LoopRelativeDeg = T3PLLa38DfMath.Normalize360(brg + 90f);
            manager.UpdateGains(true, freq, 20f, peilenBroad, null);
            float[] broadBuf = new float[1024];
            engine.ProcessAudio(broadBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            double nullRms = ComputeRms(nullBuf);
            double broadRms = ComputeRms(broadBuf);
            Assert.True(broadRms > 0.01 && nullRms < broadRms * 0.10,
                "Audible DSP output must drop sharply in Peilen null vs broadside");

            // Cardioid (Seite): front bearing vs reciprocal 180 deg must show strong front-to-back audio contrast.
            float optSeiteDeg = ((T3PLLa38DfMath.ComputeOptimalSeiteScale(1) - 1f) / 19f) * T3PLLa38ControlMath.ReglerSeiteMaxDeg;
            var seiteFront = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = true,
                ReglerPeilenDeg = 0f,
                ReglerSeiteDeg = optSeiteDeg,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = brg,
                ShipCourseDeg = 0f
            };
            manager.UpdateGains(true, freq, 20f, seiteFront, null);
            float[] frontBuf = new float[1024];
            engine.ProcessAudio(frontBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            var seiteBack = seiteFront;
            seiteBack.LoopRelativeDeg = T3PLLa38DfMath.Normalize360(brg + 180f);
            manager.UpdateGains(true, freq, 20f, seiteBack, null);
            float[] backBuf = new float[1024];
            engine.ProcessAudio(backBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            double frontRms = ComputeRms(frontBuf);
            double backRms = ComputeRms(backBuf);
            Assert.True(frontRms > backRms * 5.0,
                "Seite cardioid must produce much stronger audio toward station than 180 deg reciprocal");
        }

        [Fact]
        public void BbcDroitwich_200kHz_IsReceivedProducesAudioAndNullsOnPeilen()
        {
            StationManager manager = Create();
            manager.UpdatePosition(54.0f, 3.0f);

            manager.UpdateGains(true, 200f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            int dom = manager.DominantStationIndex;
            Assert.Equal(5, dom);
            Assert.Equal("BBC Droitwich", BeaconData.Stations[dom].Name);
            Assert.True(manager.Stations[dom].IsBroadcastRdf);
            float omniGain = manager.Stations[dom].Gain;
            Assert.True(omniGain > 0.9f);

            float brg = manager.Stations[dom].CurrentBearing;
            float compDeg = (T3PLLa38DfMath.ComputeTargetTrubung(brg, 1) / 0.35f) * T3PLLa38ControlMath.ReglerPeilenMaxDeg;

            var engine = new AudioSynthesisEngine(7);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(1, false);

            var peilenNull = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = false,
                ReglerPeilenDeg = compDeg,
                ReglerSeiteDeg = 60f,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = brg,
                ShipCourseDeg = 0f
            };
            manager.UpdateGains(true, 200f, 20f, peilenNull, null);
            float[] nullBuf = new float[2048];
            engine.ProcessAudio(nullBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            var peilenBroad = peilenNull;
            peilenBroad.LoopRelativeDeg = T3PLLa38DfMath.Normalize360(brg + 90f);
            manager.UpdateGains(true, 200f, 20f, peilenBroad, null);
            float[] broadBuf = new float[2048];
            engine.ProcessAudio(broadBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            double nullRms = ComputeRms(nullBuf);
            double broadRms = ComputeRms(broadBuf);
            Assert.True(broadRms > 0.01 && nullRms < broadRms * 0.10,
                "BBC 200 kHz broadcast must produce audible signal and drop sharply in Peilen null");
        }

        [Fact]
        public void BroadcastPropagation_EnforcesRangeLimitAndMultiBandReception()
        {
            StationManager manager = Create();
            // North Sea: Berlin (191 kHz LW, 500 kW) is close & strong;
            // New York (880 kHz MW, 50 kW) is ~5600 km away -> completely out of range.
            manager.UpdatePosition(55.0f, 5.0f);
            manager.SetNightState(false);

            manager.UpdateGains(1, 191f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal("Deutschlandsender", BeaconData.Stations[manager.DominantStationIndex].Name);
            Assert.True(manager.Stations[manager.DominantStationIndex].Gain > 0.7f);

            manager.UpdateGains(3, 880f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(-1, manager.DominantStationIndex);
            Assert.Equal(0f, manager.Stations[19].Gain);

            // Sail off New York coast: CBS New York (880 kHz, Band IV) now comes in strong!
            manager.UpdatePosition(40.5f, -72.0f);
            manager.UpdateGains(3, 880f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(19, manager.DominantStationIndex);
            Assert.Equal("CBS New York (WABC)", BeaconData.Stations[19].Name);
            Assert.True(manager.Stations[19].Gain > 0.9f);

            // Band IV audio synthesis produces sound for the MW broadcast without leaking Sonne.
            var engine = new AudioSynthesisEngine(11);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(3, false);
            float[] mwBuf = new float[1024];
            engine.ProcessAudio(mwBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 3, 1);
            Assert.True(ComputeRms(mwBuf) > 0.01);
        }

        [Fact]
        public void BroadcastNightSkywave_ExtendsMediumwaveReception()
        {
            StationManager manager = Create();
            // ~950 km from NRK Oslo (59.91, 10.76, 60 kW, 850 kHz):
            // daytime max range ~630 km -> out of range; night max range ~1385 km -> audible.
            manager.UpdatePosition(52.0f, 4.0f);
            manager.SetNightState(false);
            manager.UpdateGains(3, 850f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(0f, manager.Stations[18].Gain);

            manager.SetNightState(true);
            manager.UpdateGains(3, 850f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.True(manager.Stations[18].Gain > 0.1f);
            Assert.Equal(18, manager.DominantStationIndex);
        }

        [Fact]
        public void ExternalBroadcastAudio_EliminatesOnChannelBfoWhine()
        {
            StationManager manager = Create();
            manager.UpdatePosition(54.0f, 3.0f);
            manager.UpdateGains(1, 200f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(5, manager.DominantStationIndex);
            manager.Stations[5].HasExternalBroadcastAudio = true;

            // Compare dead-on 200 kHz (full fleet intact, no manual zeroing of Sonne)
            // against a zero-carrier baseline using the same RNG seed.
            var baselineEngine = new AudioSynthesisEngine(17);
            baselineEngine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            baselineEngine.SetBandAtmosphere(1, false);
            var zeroStations = (StationState[])manager.Stations.Clone();
            zeroStations[5].Gain = 0f;
            float[] silenceRef = new float[4096];
            baselineEngine.ProcessAudio(silenceRef, 1, zeroStations, manager.Keyers, manager.Carriers, true, 1, 1);

            var engine = new AudioSynthesisEngine(17);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(1, false);
            float[] onChannel = new float[4096];
            engine.ProcessAudio(onChannel, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            double silenceRms = ComputeRms(silenceRef);
            double onChannelRms = ComputeRms(onChannel);
            Assert.True(onChannelRms <= silenceRms + 1e-6,
                "Tuned external broadcast must not emit BFO whine and should quiet DSP noise via AGC");

            // Slightly off-frequency (1.5 kHz detune) emits a faint AM heterodyne whistle above the noise floor.
            manager.Stations[5].DetuneOffsetKHz = 1.5f;
            var detuneEngine = new AudioSynthesisEngine(17);
            detuneEngine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            detuneEngine.SetBandAtmosphere(1, false);
            float[] detuned = new float[4096];
            detuneEngine.ProcessAudio(detuned, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            double detunedRms = ComputeRms(detuned);
            Assert.True(detunedRms > onChannelRms * 2.0,
                "Detuned broadcast should produce audible AM heterodyne feedback above quieted noise floor");
        }

        [Theory]
        [InlineData(182f, 7, 20f)]
        [InlineData(182f, 7, 200f)]
        [InlineData(200f, 5, 20f)]
        [InlineData(200f, 5, 200f)]
        public void BandTwoBroadcast_FullActiveSonneFleet_ZeroSonneMorseLeakage(
            float broadcastFreqKHz,
            int expectedStationIndex,
            float qualityFactor)
        {
            StationManager manager = Create();
            // Mid-Atlantic position matching live patrol (~1346 km from Paris, night)
            manager.UpdatePosition(48.25f, -15.74f);
            manager.SetNightState(true);
            manager.SetCampaignTime(new DateTime(1941, 11, 5, 1, 30, 0));

            manager.UpdateGains(1, broadcastFreqKHz, qualityFactor, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(expectedStationIndex, manager.DominantStationIndex);
            Assert.True(manager.Stations[expectedStationIndex].Gain > 0.1f);

            // Key ALL 4 DirectionalSonne beacons ON simultaneously (worst-case interference).
            for (int i = 0; i < 4; i++)
            {
                Assert.True(manager.Stations[i].Gain < 0.001f,
                    "Sonne beacon " + BeaconData.Stations[i].Name + " leaked gain=" + manager.Stations[i].Gain
                    + " at " + broadcastFreqKHz + " kHz (Q=" + qualityFactor + ")");
                manager.Keyers[i].LoadConsol(new[] { NavigationElementType.Dash });
                manager.Keyers[i].Advance();
                Assert.True(manager.Keyers[i].KeyOn);
            }

            manager.Stations[expectedStationIndex].HasExternalBroadcastAudio = true;

            // Compare DSP output with active keyed Sonne beacons vs a fleet with all Sonne gains zeroed:
            // must be bit-for-bit identical (zero Morse bleed) and quieted by external carrier AGC.
            for (int i = 0; i < manager.Carriers.Length; i++)
                manager.Carriers[i].Reset();
            var engineLive = new AudioSynthesisEngine(99);
            engineLive.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engineLive.SetBandAtmosphere(1, false);
            float[] liveBuf = new float[8192];
            engineLive.ProcessAudio(liveBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);

            for (int i = 0; i < manager.Carriers.Length; i++)
                manager.Carriers[i].Reset();
            var cleanStations = (StationState[])manager.Stations.Clone();
            for (int i = 0; i < 4; i++)
                cleanStations[i].Gain = 0f;
            var engineClean = new AudioSynthesisEngine(99);
            engineClean.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engineClean.SetBandAtmosphere(1, false);
            float[] cleanBuf = new float[8192];
            engineClean.ProcessAudio(cleanBuf, 1, cleanStations, manager.Keyers, manager.Carriers, true, 1, 1);

            double maxDiff = 0.0;
            for (int i = 0; i < liveBuf.Length; i++)
                maxDiff = Math.Max(maxDiff, Math.Abs(liveBuf[i] - cleanBuf[i]));
            Assert.True(maxDiff < 1e-6, "Active Sonne beacons must not leak into Band II broadcast audio; maxDiff=" + maxDiff);
            Assert.True(ComputeRms(liveBuf) < 0.02, "Quieted DSP noise floor on active broadcast must stay low");
        }

        [Fact]
        public void PolskieRadioRaszyn_GoesOffAirAfterHistoricalDestructionDate()
        {
            StationManager manager = Create();
            manager.UpdatePosition(54.5f, 18.0f);
            manager.SetCampaignTime(new DateTime(1939, 9, 3, 12, 0, 0));
            manager.UpdateGains(1, 224f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(11, manager.DominantStationIndex);
            Assert.True(manager.Stations[11].Gain > 0.9f);

            // Late-night off-schedule window silences civilian broadcaster
            manager.SetCampaignTime(new DateTime(1939, 9, 3, 2, 0, 0));
            manager.UpdateGains(1, 224f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(0f, manager.Stations[11].Gain);

            manager.SetCampaignTime(new DateTime(1939, 9, 10, 12, 0, 0));
            manager.UpdateGains(1, 224f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(0f, manager.Stations[11].Gain);
        }

        [Fact]
        public void NavalCwBandI_NorddeichDan129kHz_ProducesMorseAudioAndNullsOnPeilen()
        {
            StationManager manager = Create();
            manager.UpdatePosition(54.5f, 5.0f);
            manager.SetCampaignTime(new DateTime(1941, 6, 1, 12, 0, 0));

            manager.UpdateGains(0, 129f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            int dom = manager.DominantStationIndex;
            Assert.Equal(23, dom);
            Assert.Equal("Norddeich Radio", BeaconData.Stations[dom].Name);
            Assert.True(manager.Stations[dom].IsNavalCwBeacon);
            Assert.NotNull(manager.Stations[dom].CwPatternUnits);
            Assert.True(manager.Stations[dom].Gain > 0.9f);

            var engine = new AudioSynthesisEngine(23);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(0, false);

            // Render a burst covering the first Morse mark (~100 ms) — audible A1 tone
            float[] cwBuf = new float[4096];
            engine.ProcessAudio(cwBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 0, 1);
            double broadRms = ComputeRms(cwBuf);
            Assert.True(broadRms > 0.01, "Band I Naval CW must produce audible Morse tone");

            // ListeningGain = 0 (map/exterior camera gating) must mute engine completely
            engine.ListeningGain = 0f;
            float[] mutedBuf = new float[512];
            engine.ProcessAudio(mutedBuf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 0, 1);
            Assert.Equal(0.0, ComputeRms(mutedBuf), 6);

            // Peilen aligned with Norddeich bearing nulls gain sharply
            float brg = manager.Stations[dom].CurrentBearing;
            float compDeg = (T3PLLa38DfMath.ComputeTargetTrubung(brg, 0) / 0.35f) * T3PLLa38ControlMath.ReglerPeilenMaxDeg;
            var peilenNull = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = false,
                ReglerPeilenDeg = compDeg,
                ReglerSeiteDeg = 60f,
                CoverAntennaOpen = true,
                BandIndex = 0,
                LoopRelativeDeg = brg,
                ShipCourseDeg = 0f
            };
            manager.UpdateGains(0, 129f, 20f, peilenNull, null);
            Assert.True(manager.Stations[dom].Gain < 0.05f, "Peilen along Norddeich bearing must null Band I CW gain");
        }

        [Fact]
        public void SevilleRadioBeaconOnly_315kHz_IsReceivableWithinScheduleAndProducesCwAudio()
        {
            StationManager manager = Create();
            // Near Gulf of Cadiz (~130 km from Seville 37.52, -6.03)
            manager.UpdatePosition(36.8f, -7.2f);
            // Daytime operating window 06:00-20:00 UTC
            manager.SetCampaignTime(new DateTime(1941, 6, 1, 12, 0, 0));

            manager.UpdateGains(1, 315f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(4, manager.DominantStationIndex);
            Assert.Equal("Seville", BeaconData.Stations[4].Name);
            Assert.True(manager.Stations[4].IsNavalCwBeacon);
            Assert.NotNull(manager.Stations[4].CwPatternUnits);
            Assert.True(manager.Stations[4].Gain > 0.8f);

            var engine = new AudioSynthesisEngine(31);
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            engine.SetBandAtmosphere(1, false);
            float[] buf = new float[4096];
            engine.ProcessAudio(buf, 1, manager.Stations, manager.Keyers, manager.Carriers, true, 1, 1);
            Assert.True(ComputeRms(buf) > 0.01, "Seville 315 kHz beacon must produce audible CW Morse tone");

            // Outside Seville's 06:00-20:00 UTC schedule -> off air
            manager.SetCampaignTime(new DateTime(1941, 6, 1, 22, 0, 0));
            manager.UpdateGains(1, 315f, 20f, T3PLLa38DfSnapshot.DefaultOmni, null);
            Assert.Equal(0f, manager.Stations[4].Gain);
        }

        private static double ComputeRms(float[] samples)
        {
            double sum = 0.0;
            for (int i = 0; i < samples.Length; i++)
                sum += samples[i] * samples[i];
            return Math.Sqrt(sum / samples.Length);
        }
    }
}
