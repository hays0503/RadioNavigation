using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Tooltip text for the station map markers (StationMapMarker hover and
    /// pinned states). Lines with missing data must be omitted; frequency
    /// digits must be invariant-cultured (no decimal comma on RU locales).
    /// </summary>
    public sealed class StationTooltipTextTests
    {
        private static BeaconStation Station(
            string name = "Bushmills",
            string country = "UK",
            string callsign = "MWN",
            float? frequencyKHz = 266f,
            BeaconStationRole role = BeaconStationRole.DirectionalSonne)
        {
            return new BeaconStation
            {
                Name = name,
                Country = country,
                Role = role,
                History = new[]
                {
                    new BeaconHistoryEntry
                    {
                        Callsign = callsign,
                        FrequencyKHz = frequencyKHz
                    }
                }
            };
        }

        [Fact]
        public void Hover_ReturnsNameOnly()
        {
            Assert.Equal("Bushmills", StationTooltipText.Hover(Station()));
        }

        [Fact]
        public void Hover_NullName_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, StationTooltipText.Hover(Station(name: null)));
        }

        [Fact]
        public void Pinned_FullData_ThreeLines()
        {
            string text = StationTooltipText.Pinned(Station());
            Assert.Equal("Bushmills\nMWN · 266 kHz\nUK · Directional Sonne", text);
        }

        [Fact]
        public void Pinned_RadioBeaconOnly_RoleLabel()
        {
            string text = StationTooltipText.Pinned(Station(role: BeaconStationRole.RadioBeaconOnly));
            Assert.Contains("Radio beacon", text);
        }

        [Fact]
        public void Pinned_BbcDroitwich_ShowsCallsignFrequencyPowerAndBroadcastRole()
        {
            string text = StationTooltipText.Pinned(BeaconData.Stations[5]);
            Assert.Equal("BBC Droitwich\nBBC · 200 kHz · 150 kW\nUK · Broadcast (DF)", text);
        }

        [Fact]
        public void Pinned_BroadcastAndNavalCwWithPosition_ShowsRangeScheduleAndOffAir()
        {
            string inRange = StationTooltipText.Pinned(
                BeaconData.Stations[5], 580f, true, false, new System.DateTime(1939, 9, 3, 12, 0, 0));
            Assert.Contains("In range · broadcast range up to ", inRange);
            Assert.DoesNotContain("580", inRange);

            string outRange = StationTooltipText.Pinned(
                BeaconData.Stations[15], 2130f, true, true, new System.DateTime(1939, 9, 3, 21, 0, 0));
            Assert.Contains("Out of range · broadcast range up to ", outRange);
            Assert.DoesNotContain("2130", outRange);
            Assert.Contains("(night)", outRange);

            string offSchedule = StationTooltipText.Pinned(
                BeaconData.Stations[9], 300f, true, true, new System.DateTime(1941, 6, 1, 2, 0, 0));
            Assert.EndsWith("\nOff air (schedule)", offSchedule);

            string offAir = StationTooltipText.Pinned(
                BeaconData.Stations[11], 600f, true, false, new System.DateTime(1939, 9, 10, 12, 0, 0));
            Assert.EndsWith("\nOff air", offAir);

            string navalCw = StationTooltipText.Pinned(
                BeaconData.Stations[23], 180f, true, false, new System.DateTime(1941, 6, 1, 12, 0, 0));
            Assert.Contains("Norddeich Radio", navalCw);
            Assert.Contains("DAN · 129 kHz · 40 kW", navalCw);
            Assert.Contains("Germany · Naval CW (DF)", navalCw);
            Assert.Contains("In range · broadcast range up to ", navalCw);
            Assert.DoesNotContain("180", navalCw);
        }

        [Fact]
        public void Pinned_RussianLocalization_TranslatesRolesUnitsRangeScheduleAndMaintenance()
        {
            string bbcRu = StationTooltipText.Pinned(
                BeaconData.Stations[5], 580f, true, true, new System.DateTime(1941, 6, 1, 22, 0, 0), "Russian");
            Assert.Contains("BBC · 200 кГц · 150 кВт", bbcRu);
            Assert.Contains("Великобритания · Вещание (пеленг)", bbcRu);
            Assert.Contains("В зоне приёма · дальность вещания до ", bbcRu);
            Assert.DoesNotContain("580", bbcRu);
            Assert.Contains("км (ночь)", bbcRu);

            string cwRu = StationTooltipText.Pinned(
                BeaconData.Stations[23], 180f, true, false, new System.DateTime(1941, 6, 1, 12, 0, 0), "Russian");
            Assert.Contains("Германия · Морской CW (пеленг)", cwRu);

            string maintRu = StationTooltipText.Pinned(
                BeaconData.Stations[0], 300f, true, false, new System.DateTime(1941, 6, 5, 16, 5, 0), "Russian");
            Assert.Contains("Великобритания · Направленный маяк Sonne", maintRu);
            Assert.EndsWith("\nПрофилактика", maintRu);

            string schedRu = StationTooltipText.Pinned(
                BeaconData.Stations[9], 300f, true, true, new System.DateTime(1941, 6, 1, 2, 0, 0), "Russian");
            Assert.Contains("Нидерланды · Вещание (пеленг)", schedRu);
            Assert.EndsWith("\nНе в эфире (расписание)", schedRu);

            string sevilleRu = StationTooltipText.Pinned(
                BeaconData.Stations[4], 150f, true, false, new System.DateTime(1941, 6, 1, 12, 0, 0), "Russian");
            Assert.Contains("SL · 315 кГц · 1.5 кВт", sevilleRu);
            Assert.Contains("Испания · Радиомаяк", sevilleRu);
            Assert.Contains("В зоне приёма · дальность вещания до ", sevilleRu);
            Assert.DoesNotContain("150", sevilleRu);
        }

        [Fact]
        public void Pinned_FractionalFrequency_OneDecimal()
        {
            string text = StationTooltipText.Pinned(Station(frequencyKHz: 257.5f));
            Assert.Contains("257.5 kHz", text);
        }

        [Fact]
        public void Pinned_NoCallsign_OmitsCallsignKeepsFrequency()
        {
            string text = StationTooltipText.Pinned(Station(callsign: null));
            Assert.Equal("Bushmills\n266 kHz\nUK · Directional Sonne", text);
        }

        [Fact]
        public void Pinned_NoFrequency_OmitsFrequencyKeepsCallsign()
        {
            string text = StationTooltipText.Pinned(Station(frequencyKHz: null));
            Assert.Equal("Bushmills\nMWN\nUK · Directional Sonne", text);
        }

        [Fact]
        public void Pinned_NoHistory_SignalLineOmitted()
        {
            BeaconStation station = Station();
            station.History = null;
            Assert.Equal("Bushmills\nUK · Directional Sonne", StationTooltipText.Pinned(station));
        }

        [Fact]
        public void Pinned_NoCountry_RoleLineKeepsRole()
        {
            string text = StationTooltipText.Pinned(Station(country: null));
            Assert.Equal("Bushmills\nMWN · 266 kHz\nDirectional Sonne", text);
        }

        [Fact]
        public void Pinned_EmptyHistoryEntry_AllLinesStillFormed()
        {
            BeaconStation station = Station();
            station.History = new[] { new BeaconHistoryEntry { Callsign = null, FrequencyKHz = null } };
            Assert.Equal("Bushmills\nUK · Directional Sonne", StationTooltipText.Pinned(station));
        }

        [Fact]
        public void Pinned_GermanLocalization_TranslatesCountryRoleRangeAndSchedule()
        {
            string bbc = StationTooltipText.Pinned(
                BeaconData.Stations[5], 580f, true, true, new System.DateTime(1941, 6, 1, 22, 0, 0), "German");
            Assert.Contains("BBC · 200 kHz · 150 kW", bbc);
            Assert.Contains("Großbritannien · Rundfunk (Peilung)", bbc);
            Assert.Contains("In Reichweite · Sendereichweite bis ", bbc);
            Assert.Contains("km (Nacht)", bbc);

            string maintenance = StationTooltipText.Pinned(
                BeaconData.Stations[0], 300f, true, false, new System.DateTime(1941, 6, 5, 16, 5, 0), "German");
            Assert.Contains("Richtfunkfeuer Sonne", maintenance);
            Assert.EndsWith("\nWartung", maintenance);

            string schedule = StationTooltipText.Pinned(
                BeaconData.Stations[9], 300f, true, true, new System.DateTime(1941, 6, 1, 2, 0, 0), "German");
            Assert.Contains("Niederlande · Rundfunk (Peilung)", schedule);
            Assert.EndsWith("\nNicht auf Sendung (Sendeplan)", schedule);
        }
    }
}
