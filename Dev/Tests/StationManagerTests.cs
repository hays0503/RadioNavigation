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

        private static double ComputeRms(float[] samples)
        {
            double sum = 0.0;
            for (int i = 0; i < samples.Length; i++)
                sum += samples[i] * samples[i];
            return Math.Sqrt(sum / samples.Length);
        }
    }
}
