using System;

namespace UBOAT.Mods.RadioNavigation
{
    public enum BeaconStationRole : byte
    {
        DirectionalSonne = 0,
        RadioBeaconOnly = 1,
        BroadcastRdf = 2,
        NavalCwBeacon = 3
    }

    public struct BeaconOperatingSchedule
    {
        public int DailyStartMinutesUtc;
        public int DailyEndMinutesUtc;
        public int DailyMaintenanceStartMinutesUtc;
        public int DailyMaintenanceEndMinutesUtc;
        public int WednesdayMaintenanceStartMinutesUtc;
        public int WednesdayMaintenanceEndMinutesUtc;

    }

    public struct BeaconHistoryEntry
    {
        public DateTime? From;
        public DateTime? To;
        public string Callsign;
        public float? FrequencyKHz;
    }

    public struct BeaconStation
    {
        public string Name;
        public string Country;
        public double Latitude;
        public double Longitude;
        public DateTime Commissioned;
        public DateTime? Decommissioned;
        public int PowerW;
        public BeaconStationRole Role;
        public float BeamHeadingDegTrue;
        public float NormalBearingForwardDegTrue;
        public float NormalBearingBackwardDegTrue;
        public float BeamHalfWidthDeg;
        public int CycleDurationSeconds;
        public float BaseAngle;
        public BeaconOperatingSchedule Schedule;
        public BeaconHistoryEntry[] History;
        /// <summary>
        /// Matching UBOAT SandboxEntity names (World War Radio mod 3342143865
        /// and vanilla UBOAT fallbacks) whose active <c>RadioTransmission</c>
        /// tracks can be received through the T3PLLa38 audio bridge.
        /// </summary>
        public string[] GameRadioEntityNames;
        /// <summary>
        /// Asset folder root inside Steam Workshop mod World War Radio (3342143865),
        /// e.g. <c>Radio/England</c>, used to stream era-matched WWR tracks even on
        /// saves created before WWR spawned its Sandbox entities.
        /// </summary>
        public string WorldWarRadioFolder;
    }

    public static class BeaconData
    {
        // Historical CAP 59 Appendix I set. Later/post-war stations are not
        // part of the real Sonne profile and are intentionally excluded.
        public static readonly BeaconStation[] Stations =
        {
            new BeaconStation
            {
                Name = "Bushmills",
                Country = "UK",
                Latitude = 55.205556,
                Longitude = -6.467222,
                Commissioned = new DateTime(1940, 1, 1),
                Decommissioned = null,
                PowerW = 1500,
                Role = BeaconStationRole.DirectionalSonne,
                BeamHeadingDegTrue = 310.2f,
                NormalBearingForwardDegTrue = 130.2f,
                NormalBearingBackwardDegTrue = 310.2f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 40,
                BaseAngle = 310.2f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 0,
                    DailyEndMinutesUtc = 1440,
                    DailyMaintenanceStartMinutesUtc = 960,
                    DailyMaintenanceEndMinutesUtc = 975,
                    WednesdayMaintenanceStartMinutesUtc = 660,
                    WednesdayMaintenanceEndMinutesUtc = 720
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = new DateTime(1940, 1, 1),
                        Callsign = "MWN",
                        FrequencyKHz = 266.0f
                    }
                }
            },
            new BeaconStation
            {
                Name = "Quimper/Ploneis",
                Country = "France",
                Latitude = 48.018333,
                Longitude = -4.215000,
                Commissioned = new DateTime(1940, 1, 1),
                Decommissioned = null,
                PowerW = 1500,
                Role = BeaconStationRole.DirectionalSonne,
                BeamHeadingDegTrue = 286.2f,
                NormalBearingForwardDegTrue = 106.2f,
                NormalBearingBackwardDegTrue = 286.2f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 40,
                BaseAngle = 286.2f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 0,
                    DailyEndMinutesUtc = 1440,
                    DailyMaintenanceStartMinutesUtc = 450,
                    DailyMaintenanceEndMinutesUtc = 465,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = new DateTime(1940, 1, 1),
                        Callsign = "FRQ",
                        FrequencyKHz = 257.0f
                    }
                }
            },
            new BeaconStation
            {
                Name = "Stavanger",
                Country = "Norway",
                Latitude = 58.625278,
                Longitude = 5.630278,
                Commissioned = new DateTime(1940, 1, 1),
                Decommissioned = null,
                PowerW = 1500,
                Role = BeaconStationRole.DirectionalSonne,
                BeamHeadingDegTrue = 247f,
                NormalBearingForwardDegTrue = 67f,
                NormalBearingBackwardDegTrue = 247f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 60,
                BaseAngle = 247f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 0,
                    DailyEndMinutesUtc = 1440,
                    DailyMaintenanceStartMinutesUtc = -1,
                    DailyMaintenanceEndMinutesUtc = -1,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = new DateTime(1940, 1, 1),
                        Callsign = "LEC",
                        FrequencyKHz = 319.0f
                    }
                }
            },
            new BeaconStation
            {
                Name = "Lugo",
                Country = "Spain",
                Latitude = 43.248056,
                Longitude = -7.482222,
                Commissioned = new DateTime(1942, 1, 1),
                Decommissioned = null,
                PowerW = 1500,
                Role = BeaconStationRole.DirectionalSonne,
                BeamHeadingDegTrue = 270f,
                NormalBearingForwardDegTrue = 90f,
                NormalBearingBackwardDegTrue = 270f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 60,
                BaseAngle = 270f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 0,
                    DailyEndMinutesUtc = 1440,
                    DailyMaintenanceStartMinutesUtc = -1,
                    DailyMaintenanceEndMinutesUtc = -1,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = new DateTime(1942, 1, 1),
                        Callsign = "LG",
                        FrequencyKHz = 285.0f
                    }
                }
            },
            new BeaconStation
            {
                Name = "Seville",
                Country = "Spain",
                Latitude = 37.521667,
                Longitude = -6.030000,
                Commissioned = new DateTime(1940, 1, 1),
                Decommissioned = null,
                PowerW = 1500,
                Role = BeaconStationRole.RadioBeaconOnly,
                BeamHeadingDegTrue = 261f,
                NormalBearingForwardDegTrue = 81f,
                NormalBearingBackwardDegTrue = 261f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 60,
                BaseAngle = 261f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 360,
                    DailyEndMinutesUtc = 1200,
                    DailyMaintenanceStartMinutesUtc = -1,
                    DailyMaintenanceEndMinutesUtc = -1,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = new DateTime(1940, 1, 1),
                        Callsign = "SL",
                        FrequencyKHz = 315.0f
                    }
                }
            },
            CreateBroadcast(
                "BBC Droitwich", "UK", 52.295833, -2.106111, new DateTime(1934, 9, 6),
                150000, "BBC", 200.0f, new[] { "Radio London" }, "Radio/England"),
            CreateBroadcast(
                "Deutschlandsender", "Germany", 51.716667, 13.266667, new DateTime(1939, 5, 1),
                500000, "RRG", 191.0f, new[] { "Radio Berlin", "Radio Wilhelmshaven" }, "Radio/Germany"),
            CreateBroadcast(
                "Radio Paris", "France", 47.283333, 2.200000, new DateTime(1939, 1, 1),
                120000, "RN", 182.0f, new[] { "Radio Paris", "Radio La Rochelle" }, "Radio/France"),
            CreateBroadcast(
                "Radio Moscow (RV-1)", "USSR", 55.750000, 37.620000, new DateTime(1933, 5, 1),
                500000, "RV1", 172.0f, new[] { "Radio Moscow" }, "Radio/Russia"),
            CreateBroadcast(
                "Hilversum (AVRO)", "Netherlands", 52.173000, 5.818000, new DateTime(1935, 1, 1),
                120000, "AVR", 160.0f, new[] { "Radio Amsterdam" }, "Radio/Netherlands", null, 300, 1380),
            CreateBroadcast(
                "Radiotjanst Motala", "Sweden", 58.545000, 15.040000, new DateTime(1935, 1, 1),
                150000, "RT", 216.0f, new[] { "Radio Stockholm" }, "Radio/Sweden", null, 300, 1380),
            CreateBroadcast(
                "Polskie Radio Raszyn", "Poland", 52.075000, 20.946000, new DateTime(1931, 5, 24),
                120000, "PR", 224.0f, new[] { "Radio Warsaw" }, "Radio/Poland",
                new DateTime(1939, 9, 7), 300, 1380),
            CreateBroadcast(
                "Kalundborg (SR)", "Denmark", 55.676000, 11.069000, new DateTime(1927, 8, 29),
                60000, "SR", 240.0f, new[] { "Radio Copenhagen" }, "Radio/Denmark", null, 300, 1380),
            CreateBroadcast(
                "Radio Athlone", "Ireland", 53.423000, -7.940000, new DateTime(1933, 2, 6),
                100000, "RE", 565.0f, new[] { "Radio Dublin" }, "Radio/Ireland", null, 300, 1380),
            CreateBroadcast(
                "EIR Athens", "Greece", 38.000000, 23.730000, new DateTime(1938, 3, 25),
                15000, "EIR", 601.0f, new[] { "Radio Athens" }, "Radio/Greece", null, 300, 1380),
            CreateBroadcast(
                "ENR Lisbon", "Portugal", 38.740000, -9.140000, new DateTime(1935, 8, 1),
                20000, "ENR", 629.0f, new[] { "Radio Lisbon" }, "Radio/Portugal", null, 300, 1380),
            CreateBroadcast(
                "EIAR Roma I", "Italy", 41.900000, 12.500000, new DateTime(1930, 1, 1),
                100000, "EIA", 713.0f, new[] { "Radio Rome" }, "Radio/Italy", null, 300, 1380),
            CreateBroadcast(
                "RNE Madrid", "Spain", 40.420000, -3.700000, new DateTime(1937, 1, 19),
                120000, "RNE", 760.0f, new[] { "Radio Madrid", "Radio Gibraltar" }, "Radio/Spain", null, 300, 1380),
            CreateBroadcast(
                "NRK Oslo", "Norway", 59.910000, 10.760000, new DateTime(1933, 7, 1),
                60000, "NRK", 850.0f, new[] { "Radio Oslo" }, "Radio/Norway", null, 300, 1380),
            CreateBroadcast(
                "CBS New York (WABC)", "USA", 40.713000, -74.006000, new DateTime(1931, 1, 1),
                50000, "CBS", 880.0f, new[] { "Radio New York" }, "Radio/USA"),
            CreateBroadcast(
                "YLE Helsinki", "Finland", 60.190000, 24.950000, new DateTime(1935, 1, 1),
                40000, "YLE", 895.0f, new[] { "Radio Helsinki" }, "Radio/Finland", null, 300, 1380),
            CreateBroadcast(
                "RHC Havana", "Cuba", 23.110000, -82.360000, new DateTime(1933, 3, 12),
                25000, "RHC", 950.0f, new[] { "Radio Havana" }, "Radio/Cuba", null, 300, 1380),
            CreateBroadcast(
                "NHK Tokyo", "Japan", 35.650000, 139.840000, new DateTime(1937, 12, 1),
                150000, "NHK", 1020.0f, new[] { "Radio Tokyo" }, "Radio/Japan", null, 300, 1380),
            // Historical WWII Naval CW coast & base telegraph beacons (Bands I & III)
            CreateNavalCw(
                "Norddeich Radio", "Germany", 53.609000, 7.162000, new DateTime(1939, 1, 1),
                40000, "DAN", 129.0f),
            CreateNavalCw(
                "Admiralty Cleethorpes", "UK", 53.550000, -0.020000, new DateTime(1939, 1, 1),
                30000, "GYA", 108.0f),
            CreateNavalCw(
                "Nauen (DFW)", "Germany", 52.648000, 12.910000, new DateTime(1939, 1, 1),
                100000, "DFW", 138.8f),
            CreateNavalCw(
                "Bergen Naval Base", "Norway", 60.391000, 5.322000, new DateTime(1940, 4, 15),
                20000, "DBG", 118.0f, new DateTime(1945, 5, 8)),
            CreateNavalCw(
                "Narvik Naval Base", "Norway", 68.439000, 17.427000, new DateTime(1940, 5, 1),
                20000, "DNV", 114.0f, new DateTime(1945, 5, 8)),
            CreateNavalCw(
                "Brest Naval Base", "France", 48.383000, -4.495000, new DateTime(1940, 6, 25),
                20000, "DBR", 385.0f, new DateTime(1944, 9, 18)),
            CreateNavalCw(
                "Lorient Naval Base", "France", 47.730000, -3.370000, new DateTime(1940, 6, 25),
                20000, "DLO", 415.0f, new DateTime(1945, 5, 10)),
            CreateNavalCw(
                "St. Nazaire Naval Base", "France", 47.276000, -2.202000, new DateTime(1940, 6, 25),
                20000, "DSN", 435.0f, new DateTime(1945, 5, 11)),
            CreateNavalCw(
                "Trondheim Naval Base", "Norway", 63.438000, 10.415000, new DateTime(1940, 4, 15),
                20000, "DTH", 395.0f, new DateTime(1945, 5, 8))
        };

        private static BeaconStation CreateBroadcast(
            string name,
            string country,
            double latitude,
            double longitude,
            DateTime commissioned,
            int powerW,
            string callsign,
            float frequencyKHz,
            string[] gameRadioEntityNames,
            string worldWarRadioFolder,
            DateTime? decommissioned = null,
            int dailyStartMinutesUtc = 0,
            int dailyEndMinutesUtc = 1440)
        {
            return new BeaconStation
            {
                Name = name,
                Country = country,
                Latitude = latitude,
                Longitude = longitude,
                Commissioned = commissioned,
                Decommissioned = decommissioned,
                PowerW = powerW,
                Role = BeaconStationRole.BroadcastRdf,
                BeamHeadingDegTrue = 0f,
                NormalBearingForwardDegTrue = 0f,
                NormalBearingBackwardDegTrue = 180f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 60,
                BaseAngle = 0f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = dailyStartMinutesUtc,
                    DailyEndMinutesUtc = dailyEndMinutesUtc,
                    DailyMaintenanceStartMinutesUtc = -1,
                    DailyMaintenanceEndMinutesUtc = -1,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = commissioned,
                        Callsign = callsign,
                        FrequencyKHz = frequencyKHz
                    }
                },
                GameRadioEntityNames = gameRadioEntityNames,
                WorldWarRadioFolder = worldWarRadioFolder
            };
        }

        private static BeaconStation CreateNavalCw(
            string name,
            string country,
            double latitude,
            double longitude,
            DateTime commissioned,
            int powerW,
            string callsign,
            float frequencyKHz,
            DateTime? decommissioned = null)
        {
            return new BeaconStation
            {
                Name = name,
                Country = country,
                Latitude = latitude,
                Longitude = longitude,
                Commissioned = commissioned,
                Decommissioned = decommissioned,
                PowerW = powerW,
                Role = BeaconStationRole.NavalCwBeacon,
                BeamHeadingDegTrue = 0f,
                NormalBearingForwardDegTrue = 0f,
                NormalBearingBackwardDegTrue = 180f,
                BeamHalfWidthDeg = 90f,
                CycleDurationSeconds = 60,
                BaseAngle = 0f,
                Schedule = new BeaconOperatingSchedule
                {
                    DailyStartMinutesUtc = 0,
                    DailyEndMinutesUtc = 1440,
                    DailyMaintenanceStartMinutesUtc = -1,
                    DailyMaintenanceEndMinutesUtc = -1,
                    WednesdayMaintenanceStartMinutesUtc = -1,
                    WednesdayMaintenanceEndMinutesUtc = -1
                },
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        From = commissioned,
                        Callsign = callsign,
                        FrequencyKHz = frequencyKHz
                    }
                }
            };
        }
    }
}
