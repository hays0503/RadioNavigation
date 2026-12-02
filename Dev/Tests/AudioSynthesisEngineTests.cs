using System.Linq;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    // F01/F29: scheduler/keyer state machine must run on the main thread
    // (UpdateStations); ProcessAudio is read-only (only samples KeyOn).
    // F98: exactly one scheduler tick per logical tick (no double tick).
    // F132: no simulation while the radio is off.
    public class AudioSynthesisEngineTests
    {
        private static AudioSynthesisEngine CreateEngine()
        {
            return new AudioSynthesisEngine();
        }

        [Fact]
        public void DeviceSampleRate_FallsBackToOfflineDefaultWhenUnavailable()
        {
            // The test stub reports zero (no Unity audio device). Production
            // uses AudioSettings.outputSampleRate; the offline contract remains
            // deterministic for all render/golden tests.
            Assert.Equal(AudioSynthesisEngine.SampleRate,
                AudioSynthesisEngine.DeviceSampleRate);
        }

        private static StationState[] CreateStation(float gain)
        {
            var stations = new StationState[1];
            stations[0].Gain = gain;
            return stations;
        }

        private static StationScheduler CreateSchedulerInPreNavPause()
        {
            var sched = new StationScheduler("TEST")
            {
                Config = ConsolCycleConfig.Cycle120s // PreNavPauseMs = 3000 -> 60 ticks
            };
            sched.Tick();
            sched.OnSequenceFinished();
            Assert.Equal(StationScheduler.Phase.PreNavPause, sched.CurrentPhase);
            return sched;
        }

        // F13 (superseded design): NavigationStartTime is stamped on the main
        // thread when the scheduler crosses PreNavPause -> Navigation.
        [Fact]
        public void UpdateStations_PreNavTransition_StampsNavigationStartTime()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { CreateSchedulerInPreNavPause() };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            // 3.05 s = 61 logical ticks with margin; exactly 60 ticks would
            // sit on the float/double rounding boundary (F94) and could
            // deliver only 59.
            engine.UpdateStations(3.05f, 123.45f, stations, schedulers, keyers, carriers, true);

            Assert.Equal(StationScheduler.Phase.Navigation, schedulers[0].CurrentPhase);
            Assert.Equal(123.45f, stations[0].NavigationStartTime);
        }

        // F98: PreNavPause (60 ticks) must not expire early due to double ticking.
        [Fact]
        public void UpdateStations_PreNavPause_LastsFullSixtyTicks()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { CreateSchedulerInPreNavPause() };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(59 * 0.05f, 1f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.PreNavPause, schedulers[0].CurrentPhase);

            engine.UpdateStations(1 * 0.05f, 2f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.Navigation, schedulers[0].CurrentPhase);
        }

        // F98: Pause expires in exactly one tick (constructor leaves 1 tick).
        [Fact]
        public void UpdateStations_SingleTick_PauseEntersCallsign()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { new StationScheduler("TEST") };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(0.05f, 1f, stations, schedulers, keyers, carriers, true);

            Assert.Equal(StationScheduler.Phase.Callsign, schedulers[0].CurrentPhase);
        }

        // F132: radio off вЂ” scheduler state machine must not advance.
        [Fact]
        public void UpdateStations_RadioOff_KeepsSchedulerPaused()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { new StationScheduler("TEST") };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(10f, 1f, stations, schedulers, keyers, carriers, false);

            Assert.Equal(StationScheduler.Phase.Pause, schedulers[0].CurrentPhase);

            engine.UpdateStations(0.05f, 2f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.Callsign, schedulers[0].CurrentPhase);
        }

        // F132 + F01: radio off вЂ” audio buffer must be silent, not stale data.
        [Fact]
        public void ProcessAudio_RadioOff_ClearsBuffer()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            var data = Enumerable.Repeat(0.5f, 1024).ToArray();

            engine.ProcessAudio(data, 1, stations, keyers, carriers, false, 0, 0);

            Assert.All(data, sample => Assert.Equal(0f, sample));
        }

        [Fact]
        public void ProcessAudio_WrongZone_ClearsBuffer()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            var data = Enumerable.Repeat(0.5f, 1024).ToArray();

            engine.ProcessAudio(data, 1, stations, keyers, carriers, true, 1, 0);

            Assert.All(data, sample => Assert.Equal(0f, sample));
        }

        // F01: with the key on, ProcessAudio produces a non-silent buffer.
        [Fact]
        public void ProcessAudio_KeyOn_ProducesSignal()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { new StationScheduler("TEST") };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            // Tick 1: Pause -> Callsign. Tick 2: the callsign sequence is loaded
            // and the keyer starts the first element.
            engine.UpdateStations(0.1f, 1f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.Callsign, schedulers[0].CurrentPhase);
            Assert.True(keyers[0].KeyOn, "after loading the callsign the first element must be keyed on");

            var data = new float[512];
            engine.ProcessAudio(data, 1, stations, keyers, carriers, true, 0, 0);

            Assert.True(data.Any(sample => sample != 0f), "keyed signal must not be silent");
        }

        // F71: time compression (x2/x32) suppresses audio even while the keyer
        // is mid-element — OnAudioFilterRead passes radioOn=false in that state,
        // so an actively keyed tone must still render as a zeroed buffer.
        [Fact]
        public void ProcessAudio_TimeCompressionSuppressesActiveTone()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { new StationScheduler("TEST") };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            // Drive into an actively keyed element (same as
            // ProcessAudio_KeyOn_ProducesSignal).
            engine.UpdateStations(0.1f, 1f, stations, schedulers, keyers, carriers, true);
            Assert.True(keyers[0].KeyOn, "precondition: keyer must be mid-element");

            var data = Enumerable.Repeat(0.5f, 1024).ToArray();
            engine.ProcessAudio(data, 1, stations, keyers, carriers, false, 0, 0);

            Assert.All(data, sample => Assert.Equal(0f, sample));
        }

        // F71: pause (timeScale == 0) delivers zero delta time, so the scheduler
        // and keyer state machine must not advance — the current tone freezes
        // instead of running away or skipping elements.
        [Fact]
        public void UpdateStations_ZeroDelta_FreezesStateMachine()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { new StationScheduler("TEST") };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            // Establish a known state: one tick moves Pause -> Callsign.
            engine.UpdateStations(0.05f, 1f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.Callsign, schedulers[0].CurrentPhase);
            bool keyOnBefore = keyers[0].KeyOn;

            // Simulate many paused frames: delta 0 must not advance anything.
            for (int i = 0; i < 100; i++)
                engine.UpdateStations(0f, 1f, stations, schedulers, keyers, carriers, true);

            Assert.Equal(StationScheduler.Phase.Callsign, schedulers[0].CurrentPhase);
            Assert.Equal(keyOnBefore, keyers[0].KeyOn);
        }

        // Pitch-split: with a BeatFrequency set, the carrier target must move
        // above the beat for dots and below it for dashes; equisignal and
        // silence stay on the beat. Stations without BeatFrequency are not
        // touched (ProcessAudio_KeyOn_ProducesSignal covers that path).
        [Fact]
        public void UpdateStations_CarrierPitch_FollowsDashDotSplit()
        {
            var engine = CreateEngine();
            var stations = new StationState[1];
            stations[0].Gain = 1f;
            stations[0].BeatFrequency = 600f;
            stations[0].Config = ConsolCycleConfig.Cycle120s;

            var pattern = new[] { NavigationElementType.Dot, NavigationElementType.Dash };
            var scheduler = new StationScheduler("")
            {
                Config = ConsolCycleConfig.Cycle120s,
                Navigation = SonneSignalGenerator.ToNavigationPattern(pattern),
                CurrentConsolPattern = pattern
            };

            var schedulers = new[] { scheduler };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            // Empty callsign (F87) starts in PreNavPause; drive out of it into
            // Navigation where the consol pattern loads and keys a Dot first.
            bool sawDotPitch = false;
            bool sawBeatDuringSilence = false;
            bool sawDashPitch = false;
            for (int tick = 0; tick < 80; tick++)
            {
                engine.UpdateStations(0.05f, tick * 0.05f + 1f, stations, schedulers, keyers, carriers, true);
                float f = carriers[0].Frequency;
                if (f == 600f + Constants.DotPitchOffsetHz) sawDotPitch = true;
                if (f == 600f && !keyers[0].KeyOn) sawBeatDuringSilence = true;
                if (f == 600f - Constants.DashPitchOffsetHz) sawDashPitch = true;
            }

            Assert.True(sawDotPitch, "dot element must key the carrier above the beat");
            Assert.True(sawBeatDuringSilence, "silence must return the carrier to the beat");
            Assert.True(sawDashPitch, "dash element must key the carrier below the beat");
        }

        [Fact]
        public void OutputVolume_ClampsToUnit()
        {
            var engine = CreateEngine();
            engine.OutputVolume = 2f;
            Assert.Equal(1f, engine.OutputVolume);
            engine.OutputVolume = -0.5f;
            Assert.Equal(0f, engine.OutputVolume);
            engine.OutputVolume = 0.7f;
            Assert.Equal(0.7f, engine.OutputVolume);
        }

        [Fact]
        public void ProcessAudio_NullInputs_NoThrow()
        {
            var engine = CreateEngine();
            engine.ProcessAudio(null, 2, null, null, null, true, 1, 1);
            engine.ProcessAudio(new float[8], 0, null, null, null, true, 1, 1);
        }

        [Fact]
        public void ProcessAudio_RaggedTail_StopsBeforePartialFrame()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            float[] data = { 9f, 9f, 9f, 9f, 9f, 9f, 9f };

            engine.ProcessAudio(data, 2, stations, keyers, carriers, true, 1, 1);

            Assert.Equal(9f, data[6]);
        }

        [Fact]
        public void UpdateStations_RaggedArrays_NoThrow()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(0.05f, 0f, stations, new StationScheduler[0], keyers, carriers, true);
            engine.UpdateStations(0.05f, 0f, null, null, null, null, true);
        }

        [Fact]
        public void ProcessAudio_RaggedFleet_ClampsToShortest()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new MorseKeyer[1];
            var carriers = new CarrierGenerator[0]; // ragged: zero carriers

            float[] data = new float[8];
            engine.ProcessAudio(data, 1, stations, keyers, carriers, true, 1, 1);

            // Zero-length carriers => zero stations processed => silence.
            Assert.All(data, s => Assert.Equal(0f, s));
        }

        [Fact]
        public void Reset_ClearsAccumulatedState()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var schedulers = new[] { CreateSchedulerInPreNavPause() };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            engine.UpdateStations(1f, 1f, stations, schedulers, keyers, carriers, true);

            engine.Reset();

            Assert.Equal(1f, engine.OutputVolume);
        }

        [Fact]
        public void ApplyFeedback_MapsAngle()
        {
            var engine = CreateEngine();
            engine.ApplyFeedback(70f);
            Assert.Equal(0.5f, engine.Feedback);
            Assert.Equal(20f + 0.25f * 180f, engine.QualityFactor);

            engine.ApplyFeedback(140f);
            Assert.Equal(1f, engine.Feedback);
            Assert.Equal(200f, engine.QualityFactor);
        }

        [Fact]
        public void UpdateStations_EmptyNavigationSequence_SkipsToPostNav()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var scheduler = CreateSchedulerInPreNavPause();
            for (int i = 0; i < 60; i++)
                scheduler.Tick();
            Assert.Equal(StationScheduler.Phase.Navigation, scheduler.CurrentPhase);
            scheduler.Navigation = new NavigationPattern(new Group[0], 8);
            scheduler.CurrentConsolPattern = null;
            var schedulers = new[] { scheduler };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(0.05f, 1f, stations, schedulers, keyers, carriers, true);

            Assert.Equal(StationScheduler.Phase.PostNavSilence, scheduler.CurrentPhase);
        }

        [Fact]
        public void OutputVolumeAndUpdateStations_RejectNaNAndInfinity()
        {
            var engine = CreateEngine();
            engine.OutputVolume = 0.7f;
            engine.OutputVolume = float.NaN;
            engine.OutputVolume = float.PositiveInfinity;
            Assert.Equal(0.7f, engine.OutputVolume);

            var stations = CreateStation(1f);
            var scheduler = CreateSchedulerInPreNavPause();
            var schedulers = new[] { scheduler };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.UpdateStations(float.NaN, 1f, stations, schedulers, keyers, carriers, true);
            engine.UpdateStations(float.PositiveInfinity, 1f, stations, schedulers, keyers, carriers, true);
            engine.UpdateStations(0.05f, 1f, stations, schedulers, keyers, carriers, true);
            Assert.Equal(StationScheduler.Phase.PreNavPause, scheduler.CurrentPhase);
        }

        [Fact]
        public void ProcessAudio_PowerPathGainAndMainsNoise_AffectOutputWithoutBreakingDefault()
        {
            var engine = CreateEngine();
            var stations = CreateStation(0f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };

            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);
            float[] cleanData = new float[1024];
            engine.ProcessAudio(cleanData, 1, stations, keyers, carriers, true, 1, 1);
            double cleanRms = ComputeRms(cleanData);

            engine.SetPowerPathState(1f, 0.25f, 0f, 0f, 0f);
            float[] humData = new float[1024];
            engine.ProcessAudio(humData, 1, stations, keyers, carriers, true, 1, 1);
            double humRms = ComputeRms(humData);
            Assert.True(humRms > 0.10 && humRms > cleanRms * 5.0);

            engine.SetPowerPathState(0f, 0.25f, 0.15f, 0.15f, 0.15f);
            float[] mutedData = new float[256];
            engine.ProcessAudio(mutedData, 1, stations, keyers, carriers, true, 1, 1);
            Assert.All(mutedData, s => Assert.Equal(0f, s));

            // Non-Sonne bands must still carry power/Erde/overheat receiver noise when powered on.
            engine.SetPowerPathState(1f, 0f, 0.15f, 0f, 0.15f);
            float[] nonSonneNoise = new float[512];
            engine.ProcessAudio(nonSonneNoise, 1, stations, keyers, carriers, true, 2, 1);
            double nonSonneRms = ComputeRms(nonSonneNoise);
            Assert.True(nonSonneRms > 0.08);
        }

        [Fact]
        public void ProcessAudio_BandAtmosphere_ProducesDistinctEtherAcrossBandsOneToFive()
        {
            var engine = CreateEngine();
            var stations = CreateStation(0f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            engine.SetPowerPathState(1f, 0f, 0f, 0f, 0f);

            engine.SetBandAtmosphere(0, true);
            float[] band1 = new float[2048];
            engine.ProcessAudio(band1, 1, stations, keyers, carriers, true, 0, 1);
            double band1Rms = ComputeRms(band1);
            double band1HighDelta = ComputeMeanAbsDelta(band1);

            engine.SetBandAtmosphere(4, true);
            float[] band5 = new float[2048];
            engine.ProcessAudio(band5, 1, stations, keyers, carriers, true, 4, 1);
            double band5Rms = ComputeRms(band5);
            double band5HighDelta = ComputeMeanAbsDelta(band5);

            Assert.True(band1Rms > 0.002, "Band I should have audible LW ether");
            Assert.True(band5Rms > 0.003, "Band V should have audible SW ether");
            Assert.True(band5HighDelta / band5Rms > band1HighDelta / band1Rms,
                "Band V SW ether must have relatively brighter high-frequency hiss than Band I VLF");

            engine.SetBandAtmosphere(4, false);
            float[] disabled = new float[512];
            engine.ProcessAudio(disabled, 1, stations, keyers, carriers, true, 4, 1);
            Assert.All(disabled, s => Assert.Equal(0f, s));
        }

        [Fact]
        public void ProcessAudio_CoherentPowerOnTransition_StaysSilentWhileColdThenRises()
        {
            var engine = CreateEngine();
            var stations = CreateStation(1f);
            var keyers = new[] { new MorseKeyer() };
            keyers[0].LoadConsol(new[] { NavigationElementType.Dash });
            keyers[0].Advance();
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.DeviceSampleRate) };
            carriers[0].Frequency = 750f;

            RadioPowerBus.Reset();
            var owner = new object();
            RadioPowerBus.ClaimOwnership(owner);

            // Cold EIN: coherent snapshot guarantees zero burst even on the first callback frame.
            RadioPowerBus.TryPublishOwnerState(owner, true, true, 0f, 0f, 0f, 0f, 0f, 1f, 1f);
            T3AudioPowerSnapshot cold = RadioPowerBus.ReadPowerSnapshot();
            float[] coldBuf = new float[512];
            engine.ProcessAudio(coldBuf, 1, stations, keyers, carriers, cold, cold.RadioOn, 1, 1);
            Assert.All(coldBuf, s => Assert.Equal(0f, s));

            // Warmed up: signal rises immediately through the same coherent snapshot API.
            RadioPowerBus.TryPublishOwnerState(owner, true, true, 1f, 0f, 0f, 0f, 0f, 1f, 1f);
            T3AudioPowerSnapshot warm = RadioPowerBus.ReadPowerSnapshot();
            float[] warmBuf = new float[512];
            engine.ProcessAudio(warmBuf, 1, stations, keyers, carriers, warm, warm.RadioOn, 1, 1);
            Assert.True(ComputeRms(warmBuf) > 0.01);

            RadioPowerBus.ReleaseOwnershipAndReset(owner);
        }

        [Fact]
        public void ProcessAudio_PowerNoiseSpectra_SeparateShoreMainsAndSeaUmformer()
        {
            var engine = CreateEngine();
            var stations = CreateStation(0f);
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.DeviceSampleRate) };
            int sr = AudioSynthesisEngine.DeviceSampleRate;

            var portMains = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 1f,
                Hum50HzLevel = 0.25f
            };
            float[] portBuf = new float[4096];
            engine.ProcessAudio(portBuf, 1, stations, keyers, carriers, portMains, true, 1, 1);
            double port50 = MeasureToneMagnitude(portBuf, sr, 50.0);
            double port100 = MeasureToneMagnitude(portBuf, sr, 100.0);
            double port460 = MeasureToneMagnitude(portBuf, sr, 460.0);
            Assert.True(port100 > port50 * 1.5, "Port mains should carry strong 100 Hz harmonic over 50 Hz");
            Assert.True(port100 > port460 * 5.0, "Port mains should not inject sea 460 Hz umformer tone");

            var seaUmformer = new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = 1f,
                UmformerLevel = 0.25f
            };
            float[] seaBuf = new float[4096];
            engine.ProcessAudio(seaBuf, 1, stations, keyers, carriers, seaUmformer, true, 1, 1);
            double sea50 = MeasureToneMagnitude(seaBuf, sr, 50.0);
            double sea100 = MeasureToneMagnitude(seaBuf, sr, 100.0);
            double sea460 = MeasureToneMagnitude(seaBuf, sr, 460.0);
            Assert.True(sea460 > sea50 * 5.0 && sea460 > sea100 * 5.0,
                "Sea diesel/umformer noise must peak at 460 Hz with zero shore 50/100 Hz hum");
        }

        private static double MeasureToneMagnitude(float[] samples, int sampleRate, double toneHz)
        {
            double re = 0.0;
            double im = 0.0;
            double step = 2.0 * System.Math.PI * toneHz / sampleRate;
            for (int i = 0; i < samples.Length; i++)
            {
                double ang = step * i;
                re += samples[i] * System.Math.Cos(ang);
                im += samples[i] * System.Math.Sin(ang);
            }
            return System.Math.Sqrt(re * re + im * im) / samples.Length;
        }

        private static double ComputeRms(float[] samples)
        {
            double sum = 0.0;
            for (int i = 0; i < samples.Length; i++)
                sum += samples[i] * samples[i];
            return System.Math.Sqrt(sum / samples.Length);
        }

        private static double ComputeMeanAbsDelta(float[] samples)
        {
            double sum = 0.0;
            for (int i = 1; i < samples.Length; i++)
                sum += System.Math.Abs(samples[i] - samples[i - 1]);
            return sum / (samples.Length - 1);
        }
    }
}
