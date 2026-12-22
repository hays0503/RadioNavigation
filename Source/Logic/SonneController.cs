using System;
using System.IO;
using System.Threading;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Environment;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    [RequireComponent(typeof(AudioSource))]
    public class SonneController : MonoBehaviour
    {
        private const int SonneZoneIndex = 1;
        private const float TimeCompressionThreshold = 1.01f;
        private const int AudioDrainTimeoutMs = 50;

        private static AudioClip silentClip;

        // Station fleet state + tuning/navigation live in StationManager
        // (extracted, P5.6 slice SC-2); the fleet object stays here for
        // Awake build / OnDestroy unwire. Array instances are shared by
        // reference — the audio thread reads the same instances.
        private StationFleet fleet;
        private StationManager stationManager;
        private AudioSynthesisEngine audioEngine;
        private T3BroadcastAudioBridge broadcastBridge;
        private readonly RadioOscilloscopeBuffer oscilloscopeTap = new RadioOscilloscopeBuffer();
        private RadioOscilloscopeOverlay oscilloscopeOverlay;

        public static SonneController Instance { get; private set; }
        public T3BroadcastAudioBridge BroadcastBridge => broadcastBridge;
        public RadioOscilloscopeOverlay Oscilloscope => oscilloscopeOverlay;
        public double CurrentCwCycleTimeSec => audioEngine != null ? audioEngine.CurrentCwCycleTimeSec : 0.0;

        internal event Action<int, NavigationElementType, bool, bool> MorseElementAudible;
        internal event Action<int, bool> MorseSequenceCompleted;

        private float currentFrequencyKHz;
        // Main-thread writes (UpdateTuning), audio-thread read
        // (OnAudioFilterRead) — volatile.
        private volatile int currentZoneIndex;
        private bool positionProviderFailureLogged;
        private readonly IPlayerPositionProvider positionProvider = new GamePlayerPositionProvider();
        // F178: cached so OnDestroy does not re-query the component graph.
        private AudioSource cachedAudioSource;
        // Fast-forward must not amplify a live radio signal into noise. Pause
        // intentionally leaves this false: the current tone keeps sounding
        // while scheduler ticks stop with Time.timeScale == 0.
        private volatile bool suppressAudioForTimeCompression;
        // F89/F115 race guard: tracks active OnAudioFilterRead calls and
        // defers DSP Reset if a slow callback overruns the bounded teardown wait.
        private readonly AudioCallbackTeardownGate teardownGate = new AudioCallbackTeardownGate();
        // Set by the audio thread on the first synthesis exception (0/1 for
        // Interlocked): later callbacks output silence instead of rethrowing.
        private int audioFaulted;
        // The audio thread only stores the exception (no allocation there,
        // RN0007); Update logs it on the main thread.
        private Exception audioFault;

        // Dominant-station decoding lives in SignalDecoder (extracted,
        // P5.6 slice SC-1); the controller keeps the gate inputs.
        private readonly SignalDecoder decoder = new SignalDecoder();

        private float navUpdateTimer;
        private float tuningUpdateTimer;
        private T3PLLa38DfSnapshot dfState = T3PLLa38DfSnapshot.DefaultOmni;
        private Weather cachedWeather;
        private const float NavUpdateInterval = 0.2f;
        private const float TuningUpdateInterval = 0.016f;
        private const float PositionLogInterval = 10f;
        private float positionLogTimer;

        private static AudioClip EnsureSilentClip()
        {
            if (silentClip == null)
            {
                silentClip = AudioClip.Create(
                    "SonneSilent", AudioSynthesisEngine.DeviceSampleRate * 2, 1,
                    AudioSynthesisEngine.DeviceSampleRate, false);
                silentClip.hideFlags = HideFlags.DontSave;
            }
            return silentClip;
        }

        private void Awake()
        {
            Instance = this;
            suppressAudioForTimeCompression = IsTimeCompressed(Time.timeScale);
            audioEngine = new AudioSynthesisEngine();

            string tableDirectory = ModPaths.Combine("Source", "Data");
            if (!SonneBeam.Initialize(tableDirectory))
                Debug.LogError("[RadioNav][SONNE] Failed to load bearing tables: " + SonneBeam.LastLoadError);

            fleet = new StationFleet(OnStationElementCompleted, OnStationSequenceFinished);
            stationManager = new StationManager(fleet);

            cachedAudioSource = GetComponent<AudioSource>();
            var audio = cachedAudioSource;
            audio.clip = EnsureSilentClip();
            audio.loop = true;
            TryBindAudioMixer();
            audio.Play();

            audioEngine.OutputVolume = 1f;
            broadcastBridge = T3BroadcastAudioBridge.CreateFor(this);
            oscilloscopeOverlay = RadioOscilloscopeOverlay.CreateFor(this, oscilloscopeTap);
        }

        public bool HasAudioMixerGroup =>
            cachedAudioSource.IsNotNull() && cachedAudioSource.outputAudioMixerGroup.IsNotNull();

        public float ListeningGain => audioEngine != null ? audioEngine.ListeningGain : 1f;

        private void TryBindAudioMixer()
        {
            if (cachedAudioSource.IsNull() || cachedAudioSource.outputAudioMixerGroup.IsNotNull())
                return;
            Globals globals = Globals.Instance;
            if (globals.IsNotNull() && globals.InteriorAudioMixerGroup.IsNotNull())
                cachedAudioSource.outputAudioMixerGroup = globals.InteriorAudioMixerGroup;
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(Instance, this))
                Instance = null;

            // Flag first: the audio thread may be inside OnAudioFilterRead
            // right now (F89/F115).
            teardownGate.BeginTeardown();

            // F89: stop the audio source so OnAudioFilterRead cannot run on a
            // partially-destroyed object during teardown.
            if (cachedAudioSource.IsNotNull())
                cachedAudioSource.Stop();

            if (fleet.IsNotNull())
                fleet.Unwire();

            if (teardownGate.WaitForDrain(AudioDrainTimeoutMs) && teardownGate.TryClaimCleanup())
            {
                ResetAudioEngineSafe();
                return;
            }

            Debug.LogWarning("[RadioNav][SONNE] Audio callback still active after drain timeout; deferring DSP reset.");
            teardownGate.ArmDeferredCleanup(ResetAudioEngineSafe);
        }

        private void ResetAudioEngineSafe()
        {
            // F115: clear accumulated DSP/Atmosphere state so a recreated
            // controller does not inherit QSB phase / AGC gain / filter state.
            audioEngine?.Reset();
        }

        private void OnStationElementCompleted(int stationIndex, NavigationElementType elemType, bool isCallsign)
        {
            bool dominant = stationManager.IsDominantAudible(stationIndex, IsInSonneZone);
            decoder.AddElement(elemType, isCallsign, BeaconData.Stations[stationIndex], dominant);
            MorseElementAudible?.Invoke(stationIndex, elemType, isCallsign, dominant);
        }

        private void OnStationSequenceFinished(int stationIndex)
        {
            bool dominant = stationManager.IsDominantAudible(stationIndex, IsInSonneZone);
            decoder.FinishSequence(BeaconData.Stations[stationIndex], dominant);
            MorseSequenceCompleted?.Invoke(stationIndex, dominant);
        }

        public string GetSignalRichText()
        {
            return decoder.RichText;
        }

        public void ClearSignalBuffer()
        {
            decoder.Clear();
        }

        public string GetDecodedText()
        {
            return decoder.DecodedText;
        }

        // Probe diagnostic: callsign-typed char count in the transcript.
        public int DecoderCallsignChars()
        {
            return decoder.CountCallsignChars();
        }

        /// <summary>
        /// Counts dots in the current emission window (at most 20 characters).
        /// This is not the CAP observer count from the 60-character cycle.
        /// Recv can be much smaller than CAP count and is zero during callsign phase by design.
        /// </summary>
        public int GetReceivedNavigationDotCount()
        {
            return decoder.CountDots();
        }

        /// <summary>
        /// Counts dashes in the current emission window (at most 20 characters).
        /// This is not the CAP observer count from the 60-character cycle.
        /// Recv can be much smaller than CAP count and is zero during callsign phase by design.
        /// </summary>
        public int GetReceivedNavigationDashCount()
        {
            return decoder.CountDashes();
        }

        public float CurrentFrequencyKHz => currentFrequencyKHz;
        public int CurrentZoneIndex => currentZoneIndex;

        public void OnFrequencyChanged(float frequencyKHz, int zoneIndex)
        {
            ClearSignalBuffer();
            UpdateTuning(frequencyKHz, zoneIndex);
        }

        public void SetVolumeSpinnerAngle(float spinnerAngle)
        {
            if (audioEngine != null)
                audioEngine.OutputVolume = SpinnerScale.ToUnit(spinnerAngle);
        }

        public void SetFeedbackSpinnerAngle(float spinnerAngle)
        {
            if (audioEngine == null)
                return;
            audioEngine.ApplyFeedback(spinnerAngle);
            UpdateStationGains();
        }

        public void UpdateTuning(float frequencyKHz, int zoneIndex)
        {
            currentFrequencyKHz = frequencyKHz;
            currentZoneIndex = zoneIndex;
            audioEngine?.SetBandAtmosphere(zoneIndex, T3PLLa38Rig.Instance != null);
            UpdateStationGains();
        }

        public void SetDfState(T3PLLa38DfSnapshot state)
        {
            dfState = state;
            UpdateStationGains();
        }

        public int StationCount => stationManager != null ? stationManager.StationCount : 0;
        public int DominantStationIndex => stationManager != null ? stationManager.DominantStationIndex : -1;
        public float OutputVolume => audioEngine != null ? audioEngine.OutputVolume : 1f;
        public bool IsAudioSuppressedForTimeCompression => suppressAudioForTimeCompression;

        public StationManager StationManager => stationManager;

        private void Update()
        {
            Exception fault = Interlocked.Exchange(ref audioFault, null);
            if (fault != null)
                Debug.LogError("[RadioNav][SONNE] audio synthesis failed, radio audio muted for this session: " + fault);
            // Campaign sandbox not loaded (menu / early port load): the ship's
            // SandboxEntity.Position is still the new-game default and GameTime
            // is uninitialized — polling here would log garbage positions.
            if (Sandbox.Instance == null)
                return;

            suppressAudioForTimeCompression = IsTimeCompressed(Time.timeScale);
            TryBindAudioMixer();
            SyncListeningGain();

            // Poll the position feed; UpdatePosition is invoked on significant
            // movement (threshold ~11 m). Without a feed diagnostics stay stale.
            float posLat, posLon;
            if (positionProvider.IsNotNull() && positionProvider.TryGetPosition(out posLat, out posLon))
            {
                positionLogTimer += Time.unscaledDeltaTime;
                if (positionLogTimer >= PositionLogInterval)
                {
                    positionLogTimer = 0f;
                    if (RadioNavDiagnostics.IsVerboseLogEnabled())
                        Debug.Log(PositionFeed.FormatLogLine(posLat, posLon, GameTimeResolver.GetUtcNow()));
                }

                if (!stationManager.HasPosition
                    || PositionFeed.HasMoved(posLat, posLon, stationManager.PlayerLatitude, stationManager.PlayerLongitude))
                {
                    stationManager.UpdatePosition(posLat, posLon);
                }
            }
            else if (!positionProviderFailureLogged)
            {
                Debug.LogWarning("[RadioNav][POSITION] player position unavailable; bearing diagnostics will remain stale");
                positionProviderFailureLogged = true;
            }

            tuningUpdateTimer += Time.unscaledDeltaTime;
            if (tuningUpdateTimer >= TuningUpdateInterval)
            {
                tuningUpdateTimer = 0f;
                UpdateStationGains();
            }

            navUpdateTimer += Time.unscaledDeltaTime;
            if (navUpdateTimer >= NavUpdateInterval)
            {
                navUpdateTimer = 0f;
                SyncNightPropagationState();
                if (stationManager.HasPosition)
                    stationManager.UpdateNavigation();
            }

            // F01/F29: the scheduler/keyer state machine runs on the main
            // thread; the audio thread only samples the volatile KeyOn flag.
            T3AudioPowerSnapshot pwr = RadioPowerBus.ReadPowerSnapshot();
            audioEngine.SetPowerPathState(
                pwr.TubeAudioGain,
                pwr.Hum50HzLevel,
                pwr.UmformerLevel,
                pwr.BrushNoiseLevel,
                pwr.OverheatNoiseLevel);
            audioEngine.SetBandAtmosphere(currentZoneIndex, T3PLLa38Rig.Instance != null);
            audioEngine.UpdateStations(Time.deltaTime, Time.time, stationManager.Stations,
                stationManager.Schedulers, stationManager.Keyers, stationManager.Carriers,
                pwr.RadioOn);
        }

        private void SyncListeningGain()
        {
            if (audioEngine == null)
                return;
            bool atChair = RadioDirectionFinderController.IsPlayerAtChair;
            MainCamera cam = MainCamera.Instance;
            bool insideBoat = cam.IsNull() || cam.IsInsideBoat;
            bool speakersAudible = broadcastBridge.IsNotNull()
                && broadcastBridge.IsShipLoudspeakersAudible;
            audioEngine.ListeningGain = WorldWarRadioMatcher.ComputeListeningGainFactor(
                atChair, insideBoat, speakersAudible);
        }

        private void SyncNightPropagationState()
        {
            if (cachedWeather == null)
                cachedWeather = InjectionFramework.Instance?.GetInstance<Weather>();
            bool isNight = cachedWeather.IsNotNull() && cachedWeather.IsNight;
            stationManager.SetNightState(isNight);
            stationManager.SetCampaignTime(GameTimeResolver.GetUtcNow());
        }

        private void UpdateStationGains()
        {
            stationManager.UpdateGains(currentZoneIndex, currentFrequencyKHz,
                audioEngine.QualityFactor, dfState, decoder.Clear);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            // Audio-thread entry guards: any throw here kills the whole
            // audio graph. During teardown bail out before touching DSP/fleet.
            if (data.IsNull() || channels.IsNonPositive() || !teardownGate.TryEnterCallback())
                return;

            try
            {
                if (audioFaulted != 0)
                {
                    Array.Clear(data, 0, data.Length);
                    return;
                }
                T3AudioPowerSnapshot pwr = RadioPowerBus.ReadPowerSnapshot();
                bool audioEnabled = pwr.RadioOn && !suppressAudioForTimeCompression;
                audioEngine.ProcessAudio(
                    data, channels, stationManager.Stations, stationManager.Keyers,
                    stationManager.Carriers, pwr, audioEnabled, currentZoneIndex, SonneZoneIndex);
                oscilloscopeTap.PushInterleaved(data, channels);
            }
            catch (Exception e)
            {
                // An exception thrown back into Unity would be logged for every
                // buffer (tens per second) while the radio keeps failing. Keep
                // the first one for Update to log, then output silence for the
                // rest of this controller.
                Array.Clear(data, 0, data.Length);
                if (Interlocked.Exchange(ref audioFaulted, 1) == 0)
                    Interlocked.Exchange(ref audioFault, e);
            }
            finally
            {
                teardownGate.ExitCallback();
            }
        }

        public bool IsInSonneZone => currentZoneIndex == SonneZoneIndex;

        private static bool IsTimeCompressed(float timeScale) =>
            timeScale > TimeCompressionThreshold;
    }
}
