using System;
using System.Collections.Generic;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Sandbox.Messages;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Tasks;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compatibility audio bridge between Telefunken T3PLLa38 (E 359 S) and
    /// UBOAT's active <see cref="IRadioTransmissionsRegister"/> broadcasts
    /// (including Steam Workshop mod World War Radio 3342143865 and vanilla
    /// UBOAT radio stations). Plays era-accurate station audio through a
    /// dedicated T3PLLa38 narrow-band AM AudioSource routed into UBOAT's
    /// interior audio mixer, modulated live by tuning, distance/power
    /// propagation, ionospheric QSB fading, DF loop pattern
    /// (Peilen/Seite/Rundempfang), submergence, tube health, receiver volume,
    /// and speaker/camera ducking — without interfering with the ship's
    /// SpeakerSystem or World War Radio's SoundMixer.
    /// </summary>
    public sealed class T3BroadcastAudioBridge : MonoBehaviour
    {
        private const float TransmissionPollIntervalSec = 1.0f;
        private const float RandomEntryOffsetFraction = 0.85f;

        private struct CachedFilteredPlaylist
        {
            public int Year;
            public bool IsDecember;
            public string[] Tracks;
        }

        private SonneController owner;
        private AudioSource broadcastSource;
        private AudioHighPassFilter highPassFilter;
        private AudioLowPassFilter lowPassFilter;
        private IRadioTransmissionsRegister transmissionsRegister;
        private ResourceManager resourceManager;
        private PlayerShip cachedShip;
        private SpeakerSystem cachedSpeakers;
        private Resource<AudioClip> currentTrackResource;

        private GameRadioTransmissionInfo[] cachedInfos = Array.Empty<GameRadioTransmissionInfo>();
        private RadioTransmission[] cachedTransmissions = Array.Empty<RadioTransmission>();
        private readonly Dictionary<string, string[]> wwrFolderCache =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CachedFilteredPlaylist> wwrFilteredCache =
            new Dictionary<string, CachedFilteredPlaylist>(StringComparer.OrdinalIgnoreCase);
        private float pollTimer;

        private int activeStationIndex = -1;
        private string activeTransmissionKey;
        private string[] activeTracks;
        private int activeTrackIndex = -1;
        private string activeTrackName;
        private bool trackLoadPending;
        private bool randomizeNextTrackOffset;
        private bool playbackPaused;
        private int loadGeneration;
        private bool destroyed;
        private float currentQsbFactor = 1f;
        private float currentListeningFactor = 1f;
        private readonly System.Random rng = new System.Random();

        public int ActiveStationIndex => activeStationIndex;
        public string ActiveTransmissionKey => activeTransmissionKey;
        public string ActiveTrackName => activeTrackName;
        public bool IsPlayingExternalClip =>
            broadcastSource.IsNotNull() && broadcastSource.clip.IsNotNull() && broadcastSource.isPlaying;
        public float CurrentVolume => broadcastSource.IsNotNull() ? broadcastSource.volume : 0f;
        public bool HasMixerGroup => broadcastSource.IsNotNull() && broadcastSource.outputAudioMixerGroup.IsNotNull();
        public bool IsPaused => playbackPaused;

        /// <summary>
        /// Copies the current broadcast AudioSource output waveform into a
        /// caller-owned buffer (scaled by live volume) for the debug oscilloscope.
        /// Main-thread only; zero allocations.
        /// </summary>
        public bool TryCopyOutputData(float[] destination)
        {
            if (destination == null || destination.Length == 0 || !IsPlayingExternalClip)
                return false;
            float vol = broadcastSource.volume;
            if (vol <= 0.0001f)
                return false;
            broadcastSource.GetOutputData(destination, 0);
            if (vol < 0.999f)
            {
                for (int i = 0; i < destination.Length; i++)
                    destination[i] *= vol;
            }
            return true;
        }
        public float CurrentQsbFactor => currentQsbFactor;
        public float ListeningFactor => currentListeningFactor;
        public bool IsShipLoudspeakersAudible => IsLoudspeakersAudibleMode(cachedSpeakers);

        internal static T3BroadcastAudioBridge CreateFor(SonneController controller)
        {
            if (controller == null)
                return null;

            GameObject go = new GameObject("T3BroadcastAudio");
            go.transform.SetParent(controller.transform, false);
            T3BroadcastAudioBridge bridge = go.AddComponent<T3BroadcastAudioBridge>();
            bridge.Initialize(controller);
            return bridge;
        }

        private void Initialize(SonneController controller)
        {
            owner = controller;
            broadcastSource = gameObject.AddComponent<AudioSource>();
            broadcastSource.playOnAwake = false;
            broadcastSource.loop = false;
            broadcastSource.spatialBlend = 0f;
            broadcastSource.dopplerLevel = 0f;
            broadcastSource.volume = 0f;

            TryBindAudioMixer();

            highPassFilter = gameObject.AddComponent<AudioHighPassFilter>();
            highPassFilter.cutoffFrequency = WorldWarRadioMatcher.HighPassCutoffHz;
            highPassFilter.highpassResonanceQ = 1.0f;

            lowPassFilter = gameObject.AddComponent<AudioLowPassFilter>();
            lowPassFilter.cutoffFrequency = WorldWarRadioMatcher.MaxLowPassCutoffHz;
            lowPassFilter.lowpassResonanceQ = 1.0f;
        }

        public void OnDestroy()
        {
            destroyed = true;
            loadGeneration++;
            ClearExternalAudioFlags();
            StopAndReleaseClip();
        }

        public void Update()
        {
            if (destroyed || owner == null || Sandbox.Instance == null)
                return;

            StationManager manager = owner.StationManager;
            if (manager == null || manager.Stations == null)
                return;

            ResolveServices();
            if (transmissionsRegister == null || resourceManager == null)
                return;

            TryBindAudioMixer();

            pollTimer -= Time.unscaledDeltaTime;
            if (pollTimer <= 0f)
            {
                pollTimer = TransmissionPollIntervalSec;
                RefreshActiveTransmissions();
            }

            UpdatePlayback(manager);
        }

        private void TryBindAudioMixer()
        {
            if (broadcastSource == null || broadcastSource.outputAudioMixerGroup != null)
                return;
            Globals globals = Globals.Instance;
            if (globals.IsNotNull() && globals.InteriorAudioMixerGroup.IsNotNull())
                broadcastSource.outputAudioMixerGroup = globals.InteriorAudioMixerGroup;
        }

        private void ResolveServices()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            if (framework == null)
                return;

            if (transmissionsRegister == null)
                transmissionsRegister = framework.GetInstance<IRadioTransmissionsRegister>();
            if (resourceManager == null)
                resourceManager = framework.GetInstance<ResourceManager>();

            IPlayerShipProxy proxy = framework.GetInstance<IPlayerShipProxy>();
            PlayerShip liveShip = (proxy?.CurrentShip).OrNull() ?? framework.GetInstance<PlayerShip>();
            if (!ReferenceEquals(liveShip, cachedShip) || cachedShip.IsNull())
            {
                if (cachedShip.IsNotNull() || activeStationIndex >= 0)
                    ResetForSessionChange();
                cachedShip = liveShip;
                cachedSpeakers = null;
            }
            if (cachedSpeakers.IsNull() && cachedShip.IsNotNull())
                cachedSpeakers = cachedShip.GetDevice<SpeakerSystem>();
        }

        private void ResetForSessionChange()
        {
            SilenceAndReset();
            cachedInfos = Array.Empty<GameRadioTransmissionInfo>();
            cachedTransmissions = Array.Empty<RadioTransmission>();
            wwrFilteredCache.Clear();
            pollTimer = 0f;
        }

        private void RefreshActiveTransmissions()
        {
            IReadOnlyList<RadioTransmission> list = transmissionsRegister.ActiveTransmissions;
            int count = list != null ? list.Count : 0;
            if (count == 0)
            {
                cachedInfos = Array.Empty<GameRadioTransmissionInfo>();
                cachedTransmissions = Array.Empty<RadioTransmission>();
                return;
            }

            if (cachedInfos.Length != count)
            {
                cachedInfos = new GameRadioTransmissionInfo[count];
                cachedTransmissions = new RadioTransmission[count];
            }

            for (int i = 0; i < count; i++)
            {
                RadioTransmission t = list[i];
                cachedTransmissions[i] = t;
                cachedInfos[i] = t == null
                    ? default(GameRadioTransmissionInfo)
                    : new GameRadioTransmissionInfo
                    {
                        EntityName = t.Source != null ? t.Source.Name : null,
                        Key = t.Key,
                        SignalStrength = t.SignalStrength,
                        TrackCount = t.Tracks != null ? t.Tracks.Length : 0
                    };
            }
        }

        private void UpdatePlayback(StationManager manager)
        {
            float listeningFactor = ResolveListeningFactor();
            currentListeningFactor = listeningFactor;

            T3AudioPowerSnapshot pwr = RadioPowerBus.ReadPowerSnapshot();
            int domIndex = manager.DominantStationIndex;
            if (!IsBroadcastStationEligible(manager, domIndex))
            {
                SilenceAndReset();
                return;
            }

            StationState state = manager.Stations[domIndex];
            float qsbFactor = WorldWarRadioMatcher.ComputeQsbFactor(
                Time.unscaledTime, state.PropagationFactor, manager.IsNight);
            currentQsbFactor = qsbFactor;

            float baseVolume = WorldWarRadioMatcher.ComputeBroadcastVolume(
                state.Gain,
                owner.OutputVolume,
                pwr.TubeAudioGain,
                pwr.RadioOn,
                owner.IsAudioSuppressedForTimeCompression);
            float volume = baseVolume * qsbFactor * listeningFactor;

            if (volume <= 0f)
            {
                ApplyPausedSilence();
                return;
            }

            string resolvedKey;
            string[] resolvedTracks;
            if (!TryResolveBroadcastPlaylist(domIndex, out resolvedKey, out resolvedTracks))
            {
                SilenceAndReset();
                return;
            }

            ResumeIfPaused();
            EnsureStationPlayback(domIndex, resolvedKey, resolvedTracks);
            ApplyActiveMix(manager, domIndex, state.Gain, volume);
        }

        private float ResolveListeningFactor()
        {
            bool atChair = RadioDirectionFinderController.IsPlayerAtChair;
            MainCamera cam = MainCamera.Instance;
            bool insideBoat = cam.IsNull() || cam.IsInsideBoat;
            return WorldWarRadioMatcher.ComputeListeningGainFactor(atChair, insideBoat, IsShipLoudspeakersAudible);
        }

        private static bool IsLoudspeakersAudibleMode(SpeakerSystem speakers)
        {
            if (speakers.IsNull())
                return false;
            LoudspeakersMode mode = speakers.LoudspeakersMode;
            return mode == LoudspeakersMode.Music
                || mode == LoudspeakersMode.SpeechAngry
                || mode == LoudspeakersMode.SpeechHonor;
        }

        private static bool IsBroadcastStationEligible(StationManager manager, int index)
        {
            return index >= 0
                && index < BeaconData.Stations.Length
                && index < manager.Stations.Length
                && manager.Stations[index].IsBroadcastRdf
                && manager.Stations[index].Gain > WorldWarRadioMatcher.MinAudibleGain;
        }

        private bool TryResolveBroadcastPlaylist(int stationIndex, out string sourceKey, out string[] tracks)
        {
            sourceKey = null;
            tracks = null;

            RadioTransmission matched = FindTransmissionForStation(stationIndex);
            string matchedKey = matched?.Key;
            string[] liveTracks = matched?.Tracks ?? Array.Empty<string>();
            bool hasLiveTracks = liveTracks.Length.IsPositive();
            if (hasLiveTracks && WorldWarRadioMatcher.IsWorldWarRadioTrack(liveTracks[0]))
            {
                sourceKey = matchedKey;
                tracks = liveTracks;
                return true;
            }

            string[] wwrFolderTracks = ResolveWorldWarRadioFolderTracks(BeaconData.Stations[stationIndex])
                ?? Array.Empty<string>();
            if (wwrFolderTracks.Length.IsPositive())
            {
                sourceKey = "WWR:" + BeaconData.Stations[stationIndex].WorldWarRadioFolder;
                tracks = wwrFolderTracks;
                return true;
            }

            if (hasLiveTracks)
            {
                sourceKey = matchedKey;
                tracks = liveTracks;
                return true;
            }

            return false;
        }

        private string[] ResolveWorldWarRadioFolderTracks(BeaconStation station)
        {
            string folder = station.WorldWarRadioFolder;
            if (string.IsNullOrEmpty(folder) || resourceManager == null)
                return null;

            string[] allAssets;
            if (!wwrFolderCache.TryGetValue(folder, out allAssets))
            {
                allAssets = resourceManager.GetAssetsBelow(folder) ?? Array.Empty<string>();
                wwrFolderCache[folder] = allAssets;
            }

            if (allAssets.Length == 0)
                return null;

            DateTime utc = GameTimeResolver.GetUtcNow();
            int year = utc != default(DateTime) ? utc.Year : 0;
            bool isDecember = utc != default(DateTime) && utc.Month == 12;

            CachedFilteredPlaylist cached;
            if (wwrFilteredCache.TryGetValue(folder, out cached)
                && cached.Year == year
                && cached.IsDecember == isDecember
                && cached.Tracks != null)
            {
                return cached.Tracks;
            }

            string[] filtered = WorldWarRadioMatcher.FilterTracksForCampaignDate(allAssets, utc);
            wwrFilteredCache[folder] = new CachedFilteredPlaylist
            {
                Year = year,
                IsDecember = isDecember,
                Tracks = filtered
            };
            return filtered;
        }

        private RadioTransmission FindTransmissionForStation(int stationIndex)
        {
            int matchedIndex = WorldWarRadioMatcher.FindBestTransmissionIndex(
                BeaconData.Stations[stationIndex],
                cachedInfos);
            if (matchedIndex < 0 || matchedIndex >= cachedTransmissions.Length)
                return null;
            return cachedTransmissions[matchedIndex];
        }

        private void EnsureStationPlayback(int stationIndex, string sourceKey, string[] tracks)
        {
            bool changed = stationIndex != activeStationIndex
                || !string.Equals(sourceKey, activeTransmissionKey, StringComparison.Ordinal);

            if (changed)
            {
                ClearExternalAudioFlags();
                StopAndReleaseClip();
                activeStationIndex = stationIndex;
                activeTransmissionKey = sourceKey;
                activeTracks = tracks;
                activeTrackIndex = -1;
                randomizeNextTrackOffset = true;
                RequestNextTrack();
                return;
            }

            if (!trackLoadPending && !playbackPaused && broadcastSource.IsNotNull() && !broadcastSource.isPlaying)
                RequestNextTrack();
        }

        private void RequestNextTrack()
        {
            if (activeTracks == null || activeTracks.Length == 0 || resourceManager == null)
                return;

            int nextIdx = WorldWarRadioMatcher.PickNextTrackIndex(
                activeTracks.Length, activeTrackIndex, rng.NextDouble());
            if (nextIdx < 0 || nextIdx >= activeTracks.Length)
                return;

            string trackPath = activeTracks[nextIdx];
            if (string.IsNullOrEmpty(trackPath))
                return;

            activeTrackIndex = nextIdx;
            activeTrackName = trackPath;
            trackLoadPending = true;
            int expectedGen = ++loadGeneration;

            resourceManager.RetrieveAssetAsync<AudioClip>(
                trackPath,
                this,
                loaded => OnTrackLoaded(loaded, expectedGen));
        }

        private void OnTrackLoaded(Resource<AudioClip> loaded, int expectedGen)
        {
            if (destroyed || expectedGen != loadGeneration || broadcastSource == null)
            {
                loaded.Free();
                return;
            }

            trackLoadPending = false;
            if (!loaded.Valid || loaded.Asset == null)
            {
                loaded.Free();
                return;
            }

            currentTrackResource.Free();
            currentTrackResource = loaded;
            AudioClip clip = loaded.Asset;
            broadcastSource.clip = clip;
            if (randomizeNextTrackOffset && clip.length > 2f)
                broadcastSource.time = (float)(rng.NextDouble() * clip.length * RandomEntryOffsetFraction);
            else
                broadcastSource.time = 0f;
            randomizeNextTrackOffset = false;

            if (ShouldStartTrackPaused())
            {
                broadcastSource.volume = 0f;
                broadcastSource.Play();
                broadcastSource.Pause();
                playbackPaused = true;
                return;
            }

            playbackPaused = false;
            broadcastSource.Play();
        }

        private bool ShouldStartTrackPaused()
        {
            if (playbackPaused || owner.OrNull()?.IsAudioSuppressedForTimeCompression != false)
                return true;
            T3AudioPowerSnapshot pwr = RadioPowerBus.ReadPowerSnapshot();
            if (!pwr.RadioOn || pwr.TubeAudioGain <= 0f)
                return true;
            return ResolveListeningFactor() <= 0f;
        }

        private void ApplyActiveMix(StationManager manager, int stationIndex, float stationGain, float volume)
        {
            bool playing = IsPlayingExternalClip;
            if (broadcastSource != null)
                broadcastSource.volume = volume;
            if (lowPassFilter != null)
                lowPassFilter.cutoffFrequency = WorldWarRadioMatcher.ComputeFilterLowPassCutoffHz(stationGain);
            manager.Stations[stationIndex].HasExternalBroadcastAudio = playing;
        }

        private void ApplyPausedSilence()
        {
            if (broadcastSource != null)
            {
                broadcastSource.volume = 0f;
                if (broadcastSource.isPlaying)
                {
                    broadcastSource.Pause();
                    playbackPaused = true;
                }
            }
            ClearExternalAudioFlags();
        }

        private void ResumeIfPaused()
        {
            if (!playbackPaused || broadcastSource == null)
                return;
            playbackPaused = false;
            if (broadcastSource.clip != null)
                broadcastSource.UnPause();
        }

        private void SilenceAndReset()
        {
            ClearExternalAudioFlags();
            if (activeStationIndex >= 0 || trackLoadPending || currentTrackResource.Valid || playbackPaused)
            {
                loadGeneration++;
                StopAndReleaseClip();
                activeStationIndex = -1;
                activeTransmissionKey = null;
                activeTracks = null;
                activeTrackIndex = -1;
                activeTrackName = null;
                trackLoadPending = false;
                playbackPaused = false;
            }
        }

        private void StopAndReleaseClip()
        {
            if (broadcastSource != null)
            {
                broadcastSource.Stop();
                broadcastSource.clip = null;
                broadcastSource.volume = 0f;
            }
            playbackPaused = false;
            currentTrackResource.Free();
            currentTrackResource = default(Resource<AudioClip>);
        }

        private void ClearExternalAudioFlags()
        {
            StationManager manager = owner.OrNull()?.StationManager;
            if (manager == null || manager.Stations == null)
                return;
            for (int i = 0; i < manager.Stations.Length; i++)
                manager.Stations[i].HasExternalBroadcastAudio = false;
        }
    }
}
