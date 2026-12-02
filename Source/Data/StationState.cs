namespace UBOAT.Mods.RadioNavigation
{
    public struct StationState
    {
        public bool InBeam;
        public bool IsBroadcastRdf;
        public bool IsNavalCwBeacon;
        public bool IsBbcIntervalFallback;
        public volatile bool HasExternalBroadcastAudio;
        public byte[] CwPatternUnits;
        public bool IsDashSector;
        public int SectorNumber;
        public int TransitionIndex;
        public volatile float Gain;
        public float BeatFrequency;
        public float DetuneOffsetKHz;
        public float DistanceKm;
        public float PropagationFactor;
        public int DotCount;
        public float CurrentBearing;
        public float BearingToBoat;
        public bool HasNavigationBearing;
        public float LastNavigationBearing;
        public float NavigationStartTime;
        public ConsolCycleConfig Config;
        public NavigationPattern Pattern;
    }
}
