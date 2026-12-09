using System;
using System.Threading;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    // F01/F29: ProcessAudio runs on the Unity audio thread and must not
    // mutate shared state. The scheduler/keyer state machine is advanced on
    // the main thread via UpdateStations; the audio thread only reads
    // volatile flags (MorseKeyer.KeyOn/IsActive) and generates samples.
    public class AudioSynthesisEngine
    {
        /// <summary>Offline/test fallback. The live engine never uses this
        /// constant for DSP; see <see cref="DeviceSampleRate"/>.</summary>
        public const int SampleRate = 44100;
        private const float TickIntervalSeconds = 0.05f; // 50 ms per logical tick
        private static int deviceSampleRate;
        private static bool deviceSampleRateResolved;

        /// <summary>
        /// F234: the game runs at 48000 Hz on the live machine, while the DSP
        /// constants were written against 44100. Sampling at the wrong rate
        /// shifts every oscillator/filter by 48000/44100 (+146.7 cents).
        /// Resolve once on the main thread; an invalid/unavailable device value
        /// falls back to the offline constant so unit tests remain deterministic.
        /// </summary>
        public static int DeviceSampleRate
        {
            get
            {
                if (!deviceSampleRateResolved)
                {
                    int rate = 0;
                    try
                    {
                        rate = AudioSettings.outputSampleRate;
                    }
                    catch (Exception)
                    {
                        rate = 0;
                    }
                    deviceSampleRate = rate > 0 ? rate : SampleRate;
                    deviceSampleRateResolved = true;
                }
                return deviceSampleRate;
            }
        }

        private readonly Atmosphere atmosphere;
        private readonly ReceiverDsp dsp;
        private readonly int sampleRate;
        // F94: double accumulator — float drift over hours of gameplay could
        // shift the 50 ms tick tempo.
        private double tickAccumulator;
        // Main-thread writes (volume knob & receiver electrics), audio-thread reads
        // (ProcessAudio multiplies every sample) — wait-free reference-swapped snapshot, zero allocations on read.
        private volatile float outputVolume = 1f;
        private volatile float listeningGain = 1f;
        private readonly AtomicPowerSnapshot powerSnapshot =
            new AtomicPowerSnapshot(new T3AudioPowerSnapshot { TubeAudioGain = 1f });
        private volatile float bandAmbientLevel;
        private volatile float bandLpAlpha;
        private volatile float bandHighHissMix;
        private volatile float bandCrackleProb;
        private volatile float bandCrackleAmp;
        private double hum50Phase;
        private double umformerPhase;
        private double bbcCycleTimeSec;
        private double bbcTonePhase;
        private long cwElapsedFrames;
        private long cwElapsedFramesSnapshot;
        private uint brushLcg = 0x12345678u;
        private uint overheatLcg = 0x5EED1234u;
        private uint bandLcg = 0x9E3779B9u;
        private float bandLpState;
        private float bandPrevWhite;

        public float OutputVolume
        {
            get => outputVolume;
            set
            {
                if (!float.IsNaN(value) && !float.IsInfinity(value))
                    outputVolume = Mathf.Clamp(value, 0f, 1f);
            }
        }

        public float ListeningGain
        {
            get => listeningGain;
            set
            {
                if (!float.IsNaN(value) && !float.IsInfinity(value))
                    listeningGain = Mathf.Clamp(value, 0f, 1f);
            }
        }

        public double CurrentCwCycleTimeSec
        {
            get
            {
                double sr = sampleRate > 0 ? sampleRate : SampleRate;
                return Interlocked.Read(ref cwElapsedFramesSnapshot) / sr;
            }
        }

        public void SetPowerPathState(float tubeGain, float hum50Hz, float umformer, float brushNoise)
        {
            SetPowerPathState(tubeGain, hum50Hz, umformer, brushNoise, 0f);
        }

        public void SetPowerPathState(float tubeGain, float hum50Hz, float umformer, float brushNoise, float overheatNoise)
        {
            powerSnapshot.Write(new T3AudioPowerSnapshot
            {
                RadioOn = true,
                TubeAudioGain = ClampFiniteUnit(tubeGain),
                Hum50HzLevel = ClampFiniteUnit(hum50Hz),
                UmformerLevel = ClampFiniteUnit(umformer),
                BrushNoiseLevel = ClampFiniteUnit(brushNoise),
                OverheatNoiseLevel = ClampFiniteUnit(overheatNoise)
            });
        }

        private T3AudioPowerSnapshot ReadLocalPowerSnapshot()
        {
            return powerSnapshot.Read();
        }

        public void SetBandAtmosphere(int bandIndex, bool enabled)
        {
            if (!enabled)
            {
                bandAmbientLevel = 0f;
                return;
            }

            T3BandNoiseProfile p = T3PLLa38DfMath.ComputeBandNoiseProfile(bandIndex);
            float sr = sampleRate > 0 ? sampleRate : SampleRate;
            float alpha = p.LowPassCutoffHz / (p.LowPassCutoffHz + sr / (2f * (float)Math.PI));
            bandLpAlpha = Mathf.Clamp01(alpha);
            bandAmbientLevel = ClampFiniteUnit(p.AmbientLevel);
            bandHighHissMix = ClampFiniteUnit(p.HighHissMix);
            bandCrackleProb = Mathf.Clamp(p.CrackleProbability, 0f, 0.05f);
            bandCrackleAmp = ClampFiniteUnit(p.CrackleAmplitude);
        }

        // F115: clear accumulated DSP state (QSB phase, AGC gain, filter
        // state) when the controller is destroyed; a recreated engine must
        // start from a clean state.
        // Accepted race (audited 2026-09-04): Reset runs on the main thread
        // while the audio thread may be inside Atmosphere.Apply. rng itself
        // is only touched from Apply (audio thread, single caller — grep
        // verified), so the generator is race-free; the worst interleaving
        // is one Gaussian sample recomputed after hasCachedGaussian flips —
        // inaudible. Locking the audio path would cost more than the bug.
        public void Reset()
        {
            atmosphere.Reset();
            dsp.Reset();
            tickAccumulator = 0.0;
            powerSnapshot.ResetToInitial();
            bandAmbientLevel = 0f;
            bandLpAlpha = 0f;
            bandHighHissMix = 0f;
            bandCrackleProb = 0f;
            bandCrackleAmp = 0f;
            hum50Phase = 0.0;
            umformerPhase = 0.0;
            bbcCycleTimeSec = 0.0;
            bbcTonePhase = 0.0;
            cwElapsedFrames = 0L;
            Interlocked.Exchange(ref cwElapsedFramesSnapshot, 0L);
            brushLcg = 0x12345678u;
            overheatLcg = 0x5EED1234u;
            bandLcg = 0x9E3779B9u;
            bandLpState = 0f;
            bandPrevWhite = 0f;
        }

        // Main-thread write (ApplyFeedback), audio-thread read (UpdateCarrierPitch
        // runs main-thread, but QualityFactor feeds gains read by ProcessAudio) — volatile.
        private volatile float qualityFactor = Constants.QualityFactorBase;
        private float feedback;

        public float QualityFactor
        {
            get => qualityFactor;
            private set => qualityFactor = value;
        }
        public float Feedback { get => feedback; private set => feedback = value; }
        public Atmosphere Atmosphere => atmosphere;
        public ReceiverDsp Dsp => dsp;

        public AudioSynthesisEngine()
            : this(Environment.TickCount)
        {
        }

        /// <summary>Test seam: the atmosphere noise is seeded with the wall
        /// clock in production (Environment.TickCount), which made the offline
        /// render goldens flaky — a fixed seed makes the burst deterministic.</summary>
        public AudioSynthesisEngine(int atmosphereSeed)
        {
            atmosphere = new Atmosphere(atmosphereSeed);
            sampleRate = DeviceSampleRate;
            dsp = new ReceiverDsp(sampleRate);
        }

        public void ApplyFeedback(float angle)
        {
            Feedback = SpinnerScale.ToUnit(angle);

            QualityFactor = Constants.QualityFactorBase + Feedback * Feedback * Constants.QualityFactorFeedbackPerUnit;
            atmosphere.NoiseFloor = Mathf.Lerp(0.004f, 0.0005f, Feedback);
            atmosphere.ImpulseProbability = Mathf.Lerp(0.002f, 0.0002f, Feedback);

            dsp.WhistleLevel = Mathf.Clamp01((Feedback - 0.75f) / 0.2f);
        }

        // Main thread: advance the scheduler/keyer state machines at 50 ms
        // logical ticks. radioOn gate (F132): no simulation while the radio is
        // off. currentTime stamps NavigationStartTime on the PreNavPause ->
        // Navigation transition (F13 design: never Time.time on the audio
        // thread; here everything already runs on the main thread).
        public void UpdateStations(float deltaSeconds, float currentTime, StationState[] stations, StationScheduler[] schedulers, MorseKeyer[] keyers, CarrierGenerator[] carriers, bool radioOn)
        {
            if (!radioOn || deltaSeconds <= 0f || float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds))
                return;

            tickAccumulator += deltaSeconds;
            int fleet = SimulationFleetCount(stations, schedulers, keyers, carriers);
            while (tickAccumulator >= TickIntervalSeconds)
            {
                tickAccumulator -= TickIntervalSeconds;

                for (int s = 0; s < fleet; s++)
                {
                    if (!ShouldStepSonneScheduler(stations[s]))
                        continue;

                    StepStationTick(ref stations[s], schedulers[s], keyers[s], carriers[s], currentTime);
                }
            }
        }

        private static bool ShouldStepSonneScheduler(StationState station)
        {
            return !station.IsBroadcastRdf
                && !station.IsNavalCwBeacon
                && !station.Gain.IsNegligible(0.001f);
        }

        private void StepStationTick(
            ref StationState station,
            StationScheduler sched,
            MorseKeyer keyer,
            CarrierGenerator carrier,
            float currentTime)
        {
            var phaseBefore = sched.CurrentPhase;
            if (!keyer.IsActive)
            {
                bool phaseChanged = false;
                var consolPattern = sched.GetCurrentConsolPattern();
                if (consolPattern == null)
                    phaseChanged = AdvanceIdleSequence(sched, keyer, station.Config, phaseChanged);
                else if (consolPattern.Length.IsPositive())
                    keyer.LoadConsol(consolPattern, sched, station.Config);
                else
                    phaseChanged = AdvanceIdleSequence(sched, keyer, station.Config, phaseChanged);

                // F98: exactly one scheduler tick per logical tick.
                if (!phaseChanged)
                    sched.Tick();
            }
            else
            {
                keyer.Advance();
            }

            ApplyCarrierPitch(carrier, station, keyer);

            if (phaseBefore == StationScheduler.Phase.PreNavPause &&
                sched.CurrentPhase == StationScheduler.Phase.Navigation)
            {
                station.NavigationStartTime = currentTime;
            }
        }

        // Pitch-split: dot/dash tones sit above/below the station beat so the
        // elements are distinguishable by pitch, not only duration; equisignal
        // stays on the base beat. Main-thread only, and element boundaries are
        // tick-aligned so the switch never lands mid-tone. Stations without a
        // BeatFrequency keep whatever carrier frequency was set manually.
        internal static void ApplyCarrierPitch(CarrierGenerator carrier, StationState station, MorseKeyer keyer)
        {
            if (carrier == null)
                return;
            float beat = station.BeatFrequency;
            if (beat.IsNegligible(0.001f))
                return;
            if (keyer == null)
            {
                carrier.Frequency = beat;
                return;
            }
            if (!keyer.KeyOn || keyer.IsTone)
                carrier.Frequency = beat;
            else if (keyer.CurrentElementIsDash)
                carrier.Frequency = beat - Constants.DashPitchOffsetHz;
            else
                carrier.Frequency = beat + Constants.DotPitchOffsetHz;
        }

        // Audio thread: read-only. Only volatile MorseKeyer flags are sampled;
        // no scheduler/keyer mutations, no UnityEngine API. Entry guards: any
        // throw here kills the whole audio graph, so null/ragged inputs bail
        // out silently instead (one Math.Min outside the loop, zero allocs).
        // Usable fleet length: null arrays count as empty, ragged arrays
        // (partial teardown) clamp to the shortest so the loop can never
        // index out of range.
        private static int SilencedFleetCount(StationState[] stations, MorseKeyer[] keyers, CarrierGenerator[] carriers)
        {
            if (stations.IsNull() || keyers.IsNull() || carriers.IsNull())
                return 0;
            return Math.Min(stations.Length, Math.Min(keyers.Length, carriers.Length));
        }

        // Same clamp for the main-thread simulation (schedulers included).
        private static int SimulationFleetCount(StationState[] stations, StationScheduler[] schedulers, MorseKeyer[] keyers, CarrierGenerator[] carriers)
        {
            if (stations.IsNull() || schedulers.IsNull() || keyers.IsNull() || carriers.IsNull())
                return 0;
            return Math.Min(stations.Length, Math.Min(schedulers.Length, Math.Min(keyers.Length, carriers.Length)));
        }

        /// <summary>
        /// Idle-keyer sequence handling: a pending sequence is loaded, a
        /// zero-length sequence finishes the phase. Extracted so the caller
        /// keeps explicit null guards (PVS V3080) without a conditional-access
        /// diagnostic (RCS1146).
        /// </summary>
        private bool AdvanceIdleSequence(StationScheduler sched, MorseKeyer keyer,
            ConsolCycleConfig config, bool phaseChanged)
        {
            var seq = sched.GetCurrentSequence();
            if (seq == null)
                return phaseChanged;
            if (seq.ElementCount.IsZero())
            {
                sched.OnSequenceFinished();
                return true;
            }
            keyer.Load(seq, sched, config);
            return phaseChanged;
        }

        public void ProcessAudio(float[] data, int channels, StationState[] stations, MorseKeyer[] keyers, CarrierGenerator[] carriers, bool radioOn, int currentZoneIndex, int sonneZoneIndex)
        {
            T3AudioPowerSnapshot powerState = ReadLocalPowerSnapshot();
            powerState.RadioOn = radioOn;
            ProcessAudio(data, channels, stations, keyers, carriers, powerState, radioOn, currentZoneIndex, sonneZoneIndex);
        }

        public void ProcessAudio(
            float[] data,
            int channels,
            StationState[] stations,
            MorseKeyer[] keyers,
            CarrierGenerator[] carriers,
            T3AudioPowerSnapshot powerState,
            bool audioEnabled,
            int currentZoneIndex,
            int sonneZoneIndex)
        {
            if (data.IsNull() || data.Length.IsZero() || channels.IsNonPositive())
                return;

            // An empty fleet means teardown — silence, not a DSP-processed
            // noise floor on a zero sample
            // (verified by ProcessAudio_RaggedFleet_ClampsToShortest).
            int count = SilencedFleetCount(stations, keyers, carriers);
            if (count.IsZero() || !audioEnabled)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            // Consol beacons sound only on the Sonne band; broadcast RDF and naval
            // CW stations sound across all kHz bands (I-V) whenever they have gain;
            // receiver power/Erde/overheat interference stays audible across all bands.
            bool inSonneZone = currentZoneIndex == sonneZoneIndex;
            bool mixStations = inSonneZone
                || (RadioPropagationModel.IsBandReceivable(currentZoneIndex)
                    && HasAudibleBandStation(stations, count));
            int frames = data.Length - data.Length % channels;
            float tGain = powerState.TubeAudioGain;
            float masterGain = outputVolume * listeningGain;
            if (masterGain <= 0.0001f)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            for (int i = 0; i < frames; i += channels)
            {
                float sample = mixStations
                    ? MixSonneSample(stations, keyers, carriers, count, inSonneZone)
                    : 0f;

                sample *= tGain;
                if (tGain > 0.001f)
                {
                    sample += GenerateBandEtherSample(inSonneZone) * tGain;
                    sample += GeneratePowerNoiseSample(powerState);
                }

                for (int c = 0; c < channels; c++)
                    data[i + c] = sample * masterGain;
            }
            Interlocked.Exchange(ref cwElapsedFramesSnapshot, cwElapsedFrames);
        }

        private static bool HasAudibleBandStation(StationState[] stations, int count)
        {
            for (int s = 0; s < count; s++)
            {
                if ((stations[s].IsBroadcastRdf || stations[s].IsNavalCwBeacon)
                    && !stations[s].Gain.IsNegligible(0.001f))
                    return true;
            }
            return false;
        }

        private float MixSonneSample(
            StationState[] stations,
            MorseKeyer[] keyers,
            CarrierGenerator[] carriers,
            int count,
            bool inSonneZone)
        {
            cwElapsedFrames++;

            float sample = 0f;
            float externalBroadcastCarrier = 0f;
            for (int s = 0; s < count; s++)
            {
                float gain = stations[s].Gain;
                if (gain.IsNegligible(0.001f))
                    continue;
                if (IsExternalBroadcastActive(stations[s]) && gain > externalBroadcastCarrier)
                    externalBroadcastCarrier = gain;
                sample += gain * SampleStation(stations[s], keyers[s], carriers[s], inSonneZone);
            }

            sample = atmosphere.Apply(sample, sampleRate);
            return dsp.Process(sample, sampleRate, externalBroadcastCarrier);
        }

        private static bool IsExternalBroadcastActive(StationState station)
        {
            return station.IsBroadcastRdf && station.HasExternalBroadcastAudio;
        }

        private float SampleStation(
            StationState station,
            MorseKeyer keyer,
            CarrierGenerator carrier,
            bool inSonneZone)
        {
            if (station.IsBroadcastRdf)
                return SampleBroadcastStation(station, carrier);
            if (station.IsNavalCwBeacon)
                return SampleNavalCwStation(station, carrier);
            if (!inSonneZone)
                return 0f;
            float tone = carrier.NextSample();
            if (!keyer.KeyOn)
                return 0f;
            return (keyer.CurrentElementIsDash ? Constants.DashGainBoost : 1f) * tone;
        }

        private float SampleNavalCwStation(StationState station, CarrierGenerator carrier)
        {
            float tone = carrier.NextSample();
            double sr = sampleRate > 0 ? sampleRate : SampleRate;
            double elapsedSec = cwElapsedFrames / sr;
            float env = CwBeaconAudioMath.EvaluateEnvelope(
                station.CwPatternUnits, elapsedSec, CwBeaconAudioMath.DefaultDotDurationSec);
            return 0.72f * env * tone;
        }

        private float SampleBroadcastStation(StationState station, CarrierGenerator carrier)
        {
            if (station.HasExternalBroadcastAudio)
            {
                float sample = carrier.NextSample();
                float detune = station.DetuneOffsetKHz;
                if (detune <= 0.35f)
                    return 0f;
                float whistle = Math.Min(1f, (detune - 0.35f) / 2.5f);
                return 0.045f * whistle * sample;
            }
            if (station.IsBbcIntervalFallback)
                return SampleBroadcastRdf(carrier);
            return 0.35f * carrier.NextSample();
        }

        private float SampleBroadcastRdf(CarrierGenerator carrier)
        {
            double invSr = sampleRate > 0 ? 1.0 / sampleRate : 1.0 / SampleRate;
            bbcCycleTimeSec += invSr;
            if (bbcCycleTimeSec >= BbcIntervalSignalMath.CycleDurationSec)
                bbcCycleTimeSec -= BbcIntervalSignalMath.CycleDurationSec;

            float toneHz;
            float env;
            BbcIntervalSignalMath.EvaluateIntervalTone(bbcCycleTimeSec, out toneHz, out env);
            float chime = 0f;
            if (toneHz > 0f && env > 0f)
            {
                double twoPi = 2.0 * Math.PI;
                bbcTonePhase += twoPi * toneHz * invSr;
                if (bbcTonePhase >= twoPi)
                    bbcTonePhase -= twoPi;
                chime = env * (0.78f * (float)Math.Sin(bbcTonePhase) + 0.22f * (float)Math.Sin(2.0 * bbcTonePhase));
            }
            return 0.42f * carrier.NextSample() + 0.58f * chime;
        }

        private float GenerateBandEtherSample(bool inSonneZone)
        {
            float level = bandAmbientLevel;
            if (level <= 0f)
                return 0f;

            bandLcg = bandLcg * 1664525u + 1013904223u;
            float u01 = ((bandLcg >> 8) & 0x00FFFFFFu) / 16777216f;
            float white = u01 * 2f - 1f;

            bandLpState += bandLpAlpha * (white - bandLpState);
            float high = 0.5f * (white - bandPrevWhite);
            bandPrevWhite = white;

            float colored = bandLpState * (1f - 0.5f * bandHighHissMix) + high * bandHighHissMix;
            float outSample = colored * level;

            if (bandCrackleProb > 0f)
            {
                bandLcg = bandLcg * 1664525u + 1013904223u;
                float uPop = ((bandLcg >> 8) & 0x00FFFFFFu) / 16777216f;
                if (uPop < bandCrackleProb)
                    outSample += bandCrackleAmp * (uPop / bandCrackleProb - 0.5f);
            }

            return inSonneZone ? outSample * 0.35f : outSample;
        }

        private float GeneratePowerNoiseSample(T3AudioPowerSnapshot p)
        {
            float hum = p.Hum50HzLevel;
            float umf = p.UmformerLevel;
            float brush = p.BrushNoiseLevel;
            float overheat = p.OverheatNoiseLevel;
            if (hum <= 0f && umf <= 0f && brush <= 0f && overheat <= 0f)
                return 0f;

            double twoPi = 2.0 * Math.PI;
            float noise = 0f;
            if (hum > 0f)
            {
                hum50Phase += twoPi * 50.0 / sampleRate;
                if (hum50Phase >= twoPi)
                    hum50Phase -= twoPi;
                noise += hum * (0.3f * (float)Math.Sin(hum50Phase) + 0.7f * (float)Math.Sin(2.0 * hum50Phase));
            }
            if (umf > 0f)
            {
                umformerPhase += twoPi * 460.0 / sampleRate;
                if (umformerPhase >= twoPi)
                    umformerPhase -= twoPi;
                noise += umf * (float)Math.Sin(umformerPhase);
            }
            if (brush > 0f)
                noise += SampleBrushImpulse(brush);
            if (overheat > 0f)
                noise += SampleOverheatHiss(overheat);
            return noise;
        }

        private float SampleBrushImpulse(float brush)
        {
            brushLcg = brushLcg * 1664525u + 1013904223u;
            if ((brushLcg & 0x0Fu) != 0u)
                return 0f;
            float sign = ((brushLcg >> 16) & 1u) == 0u ? 1f : -1f;
            float mag = ((brushLcg >> 20) & 0xFFu) / 255f;
            return brush * sign * mag;
        }

        private float SampleOverheatHiss(float overheat)
        {
            overheatLcg = overheatLcg * 1664525u + 1013904223u;
            if ((overheatLcg & 0x03u) != 0u)
                return 0f;
            float sign = ((overheatLcg >> 16) & 1u) == 0u ? 1f : -1f;
            float mag = ((overheatLcg >> 20) & 0xFFu) / 255f;
            return overheat * 0.65f * sign * mag;
        }

        private static float ClampFiniteUnit(float value)
        {
            if (float.IsNaN(value) || value < 0f)
                return 0f;
            if (float.IsInfinity(value) || value > 1f)
                return 1f;
            return value;
        }
    }
}
