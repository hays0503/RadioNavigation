using System;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Station fleet state + tuning/navigation behind SonneController (P5.6
    /// slice SC-2, F02). The controller keeps Unity lifecycle, audio I/O,
    /// tuning state and the position-feed polling; fleet arrays, gain
    /// selection, navigation, position and diagnostics live here. The array
    /// instances are shared by reference (built once by StationFleet), so
    /// the audio thread keeps reading the same instances through the
    /// Stations/Keyers/Carriers properties. Main-thread writes only here;
    /// the audio thread only reads. Pure C# apart from Time/Debug.
    /// </summary>
    public sealed class StationManager
    {
        public StationState[] Stations { get; }

        public StationScheduler[] Schedulers { get; }

        public MorseKeyer[] Keyers { get; }

        public CarrierGenerator[] Carriers { get; }

        public int DominantStationIndex { get; private set; } = -1;

        public int StationCount => Stations != null ? Stations.Length : 0;

        public bool HasPosition => positionAvailable;

        public float PlayerLatitude => playerLatitude;

        public float PlayerLongitude => playerLongitude;

        public bool IsNight => isNight;

        public DateTime CampaignUtc => campaignUtc;

        private float playerLatitude;
        private float playerLongitude;
        private bool positionAvailable;
        private bool isNight;
        private DateTime campaignUtc;
        private bool bearingDiagnosticsLogged;
        private float lastBearingLogLatitude;
        private float lastBearingLogLongitude;

        public void SetNightState(bool night)
        {
            isNight = night;
        }

        public void SetCampaignTime(DateTime utc)
        {
            campaignUtc = utc;
        }

        public StationManager(StationFleet fleet)
        {
            if (fleet == null)
                throw new ArgumentNullException("fleet");
            Stations = fleet.States;
            Schedulers = fleet.Schedulers;
            Keyers = fleet.Keyers;
            Carriers = fleet.Carriers;
        }

        public void UpdatePosition(float latitude, float longitude)
        {
            if (!IsFinite(latitude) || !IsFinite(longitude))
            {
                positionAvailable = false;
                return;
            }

            playerLatitude = latitude;
            playerLongitude = longitude;
            positionAvailable = true;
            UpdateNavigation();
        }

        public void UpdateGains(bool inZone, float frequencyKHz, float qualityFactor, Action dominantChanged)
        {
            UpdateGains(inZone ? 1 : -1, frequencyKHz, qualityFactor, T3PLLa38DfSnapshot.DefaultOmni, dominantChanged);
        }

        public void UpdateGains(
            bool inZone,
            float frequencyKHz,
            float qualityFactor,
            T3PLLa38DfSnapshot dfState,
            Action dominantChanged)
        {
            UpdateGains(inZone ? 1 : -1, frequencyKHz, qualityFactor, dfState, dominantChanged);
        }

        public void UpdateGains(
            int zoneIndex,
            float frequencyKHz,
            float qualityFactor,
            T3PLLa38DfSnapshot dfState,
            Action dominantChanged)
        {
            if (!RadioPropagationModel.IsBandReceivable(zoneIndex))
            {
                SilenceAllStations(dominantChanged);
                return;
            }

            // F09/F58: zero or NaN carrier frequency must not enter the gain
            // math (division by zero / NaN ratio). Silence all stations
            // instead of leaving stale gains behind.
            float f = frequencyKHz * 1000f;
            if (frequencyKHz <= 0f || !IsFinite(f))
            {
                SilenceAllStations(dominantChanged);
                return;
            }

            UpdateStationGainsLoop(zoneIndex, frequencyKHz, qualityFactor, dfState, dominantChanged);
        }

        private void SilenceAllStations(Action dominantChanged)
        {
            for (int i = 0; i < Stations.Length; i++)
                Stations[i].Gain = 0f;
            ClearDominantStation(dominantChanged);
        }

        private void UpdateStationGainsLoop(
            int zoneIndex,
            float frequencyKHz,
            float qualityFactor,
            T3PLLa38DfSnapshot dfState,
            Action dominantChanged)
        {
            var beaconStations = BeaconData.Stations;
            float maxGain = 0f;
            int maxIndex = -1;

            for (int i = 0; i < beaconStations.Length; i++)
            {
                float gain = EvaluateStationGain(beaconStations[i], i, zoneIndex, frequencyKHz, qualityFactor, dfState);
                Stations[i].Gain = gain;
                if (gain > maxGain)
                {
                    maxGain = gain;
                    maxIndex = i;
                }
            }

            if (maxGain.IsSignificant(0.01f))
            {
                if (maxIndex != DominantStationIndex && dominantChanged != null)
                    dominantChanged();
                DominantStationIndex = maxIndex;
            }
            else
            {
                ClearDominantStation(dominantChanged);
            }
        }

        private float EvaluateStationGain(
            BeaconStation station,
            int index,
            int zoneIndex,
            float frequencyKHz,
            float qualityFactor,
            T3PLLa38DfSnapshot dfState)
        {
            if (!IsRoleReceivableInZone(station.Role, zoneIndex))
                return 0f;

            BeaconHistoryEntry[] history = station.History;
            if (history.IsNull() || history.Length == 0 || !history[0].FrequencyKHz.HasValue)
                return 0f;

            float stationFreqKHz = history[0].FrequencyKHz.Value;
            if (!RadioPropagationModel.IsFrequencyInBand(stationFreqKHz, zoneIndex))
                return 0f;

            if (!RadioPropagationModel.IsStationOnAir(station, campaignUtc))
            {
                Stations[index].PropagationFactor = 0f;
                return 0f;
            }

            float propagationGain = ResolvePropagationGain(station, index, stationFreqKHz);
            if (propagationGain <= 0f)
                return 0f;

            float carrierGain = ComputeStationCarrierGain(station.Role, frequencyKHz, stationFreqKHz, qualityFactor);
            float dfGain = ResolveDfGain(index, dfState);

            float offset = frequencyKHz - stationFreqKHz;
            Stations[index].DetuneOffsetKHz = Math.Abs(offset);
            Stations[index].BeatFrequency = StationGainModel.ComputeBeatFrequency(offset);
            AudioSynthesisEngine.ApplyCarrierPitch(Carriers[index], Stations[index], Keyers[index]);
            return carrierGain * dfGain * propagationGain;
        }

        private static float ComputeStationCarrierGain(
            BeaconStationRole role,
            float tunedKHz,
            float stationFreqKHz,
            float qualityFactor)
        {
            if (role == BeaconStationRole.BroadcastRdf
                || role == BeaconStationRole.NavalCwBeacon
                || role == BeaconStationRole.RadioBeaconOnly)
            {
                // Two-stage superheterodyne IF selectivity rejects adjacent Lucerne
                // broadcast channels (9 kHz) and closely spaced CW coast stations.
                float singleStage = StationGainModel.ComputeGain(tunedKHz, stationFreqKHz, qualityFactor * 4f);
                return singleStage * singleStage;
            }
            return StationGainModel.ComputeGain(tunedKHz, stationFreqKHz, qualityFactor);
        }

        private static bool IsRoleReceivableInZone(BeaconStationRole role, int zoneIndex)
        {
            if (role == BeaconStationRole.DirectionalSonne)
                return zoneIndex == 1;
            return (role == BeaconStationRole.BroadcastRdf
                    || role == BeaconStationRole.NavalCwBeacon
                    || role == BeaconStationRole.RadioBeaconOnly)
                && RadioPropagationModel.IsBandReceivable(zoneIndex);
        }

        private float ResolvePropagationGain(BeaconStation station, int index, float stationFreqKHz)
        {
            bool usesDistanceModel = station.Role == BeaconStationRole.BroadcastRdf
                || station.Role == BeaconStationRole.NavalCwBeacon
                || station.Role == BeaconStationRole.RadioBeaconOnly;
            if (!usesDistanceModel || !positionAvailable)
            {
                Stations[index].PropagationFactor = 1f;
                return 1f;
            }

            float distanceKm = GeoMath.HaversineKm(
                playerLatitude, playerLongitude,
                (float)station.Latitude, (float)station.Longitude);
            float propGain = RadioPropagationModel.ComputeDistanceGain(
                distanceKm, station.PowerW, stationFreqKHz, isNight);
            Stations[index].DistanceKm = distanceKm;
            Stations[index].PropagationFactor = propGain;
            return propGain;
        }

        private float ResolveDfGain(int index, T3PLLa38DfSnapshot dfState)
        {
            if (positionAvailable)
                return T3PLLa38DfMath.ComputeDfGain(dfState, Stations[index].CurrentBearing);
            float aerialGain = T3PLLa38DfMath.ComputeSnapshotAerialGainFactor(dfState);
            return (dfState.RundEmpfangOn ? 1f : 0.5f) * aerialGain;
        }

        private void ClearDominantStation(Action dominantChanged)
        {
            if (DominantStationIndex >= 0 && dominantChanged != null)
                dominantChanged();
            DominantStationIndex = -1;
        }

        public void UpdateNavigation()
        {
            var beaconStations = BeaconData.Stations;

            for (int i = 0; i < beaconStations.Length; i++)
            {
                StationNavigator.UpdateStation(
                    ref Stations[i], beaconStations[i],
                    playerLatitude, playerLongitude, Schedulers[i]);
            }

            LogBearingDiagnostics(beaconStations);
        }

        public StationDiagnostics GetStationDiagnostics(int index)
        {
            if (IsInvalidStationIndex(index))
                return new StationDiagnostics();

            var s = Stations[index];
            var station = BeaconData.Stations[index];
            StationCallsignResolver.TryGet(station, out string callsign);

            float elapsed = 0f;
            if (IsStationNavigating(index))
                elapsed = Math.Max(0f, Time.time - s.NavigationStartTime);

            return StationDiagnosticsReport.Build(
                station, callsign, s, Schedulers[index].CurrentPhase, elapsed);
        }

        public bool IsDominantAudible(int index, bool inZone)
        {
            return inZone
                && !Stations[index].Gain.IsNegligible(0.001f)
                && index == DominantStationIndex;
        }

        private void LogBearingDiagnostics(BeaconStation[] beaconStations)
        {
            // F221: the report is a diagnostic, not an error — gate it so it
            // does not flood Player.log at ~5 Hz while cruising.
            if (!RadioNavDiagnostics.IsVerboseLogEnabled())
                return;

            if (!positionAvailable
                || (bearingDiagnosticsLogged
                    && Math.Abs(playerLatitude - lastBearingLogLatitude) < 0.00001f
                    && Math.Abs(playerLongitude - lastBearingLogLongitude) < 0.00001f))
                return;

            foreach (string line in BearingDiagnostics.BuildLines(
                playerLatitude, playerLongitude, beaconStations, Stations))
            {
                Debug.Log(line);
            }

            lastBearingLogLatitude = playerLatitude;
            lastBearingLogLongitude = playerLongitude;
            bearingDiagnosticsLogged = true;
        }

        private bool IsInvalidStationIndex(int index) =>
            Stations.IsNull() || index.IsNegative() || index >= Stations.Length;

        private bool IsStationNavigating(int index) =>
            Schedulers[index].CurrentPhase == StationScheduler.Phase.Navigation
            && Stations[index].NavigationStartTime.IsPositive();

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
