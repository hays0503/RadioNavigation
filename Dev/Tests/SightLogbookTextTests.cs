using System;
using System.IO;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class SightLogbookTextTests
    {
        private static SextantObservation SampleSun()
        {
            return new SextantObservation
            {
                Utc = new DateTime(1942, 6, 15, 14, 37, 0, DateTimeKind.Utc),
                BodyKind = CelestialBodyKind.Sun,
                HoDeg = 52.29,
                DrLatDeg = 51 + 40.0 / 60,
                DrLonDeg = -25.0,
                GhaBodyDeg = 39 + 12.1 / 60,
                DecDeg = 22 + 39.9 / 60,
                LhaDeg = 14 + 12.1 / 60,
                HcDeg = 52 + 10.8 / 60,
                AzDeg = 191.6,
                InterceptNm = 6.6
            };
        }

        [Theory]
        [InlineData("ru", "СОЛНЦЕ", "ЛУНА")]
        [InlineData("de", "SONNE", "MOND")]
        [InlineData("en", "SUN", "MOON")]
        public void HandwrittenBodyMatchesTheFormLanguage(string language, string sun, string moon)
        {
            SextantObservation sight = SampleSun();
            var state = new SextantSaveSnapshot { Observation1 = sight };
            int page = SightLogbookText.FirstObservationPage;
            Assert.Equal(sun, SightLogbookText.RowsForPage(page, state, language)[2]);
            sight.BodyKind = CelestialBodyKind.Moon;
            Assert.Equal(moon, SightLogbookText.RowsForPage(page, state, language)[2]);
        }

        [Fact]
        public void ObservationRows_FollowPrintedFormOrder()
        {
            string[] rows = SightLogbookText.ObservationRows(SampleSun());
            Assert.Equal(SightLogbookText.ObservationRowCount, rows.Length);
            Assert.Equal("1942-06-15", rows[0]);
            Assert.Equal("14:37:00 UTC", rows[1]);
            Assert.Equal("52°17.4′", rows[3]);
            Assert.Equal("51°40.0′ N", rows[4]);
            Assert.Equal("025°00.0′ W", rows[5]);
            Assert.Equal("+22°39.9′", rows[7]);
            Assert.Equal("191.6°", rows[10]);
            Assert.Equal("+6.6", rows[11]);
        }

        [Fact]
        public void RowsForPage_MapsObservationsAndFixToTheirForms()
        {
            SextantSaveSnapshot state = new SextantSaveSnapshot { Observation1 = SampleSun() };
            Assert.NotNull(SightLogbookText.RowsForPage(SightLogbookText.FirstObservationPage, state));
            // Unrecorded sights and an unpublished fix leave their forms blank.
            Assert.Null(SightLogbookText.RowsForPage(SightLogbookText.FirstObservationPage + 1, state));
            Assert.Null(SightLogbookText.RowsForPage(SightLogbookText.FixPage, state));
            Assert.Null(SightLogbookText.RowsForPage(0, state));

            state.FixPublished = true;
            state.FixLatDeg = 51.5;
            state.FixLonDeg = -24.75;
            state.FixErrorNm = 2.34;
            state.FixCrossingDeg = 64.0;
            string[] fix = SightLogbookText.RowsForPage(SightLogbookText.FixPage, state);
            Assert.Equal(SightLogbookText.FixRowCount, fix.Length);
            Assert.Equal("51°30.0′ N", fix[0]);
            Assert.Equal("024°45.0′ W", fix[1]);
            Assert.Equal("2.3", fix[2]);
            Assert.Equal("1", fix[4]);
        }

        [Fact]
        public void ManualReduction_MasksHcAzInterceptAndFixWhileKeepingInputs()
        {
            var state = new SextantSaveSnapshot
            {
                Observation1 = SampleSun(),
                FixPublished = true,
                FixLatDeg = 51.5,
                FixLonDeg = -24.75,
                FixErrorNm = 2.34,
                FixCrossingDeg = 64.0
            };

            string[] obs = SightLogbookText.RowsForPage(SightLogbookText.FirstObservationPage, state, "ru", true);
            Assert.Equal("52°17.4′", obs[3]);
            Assert.Equal("51°40.0′ N", obs[4]);
            Assert.Equal("+22°39.9′", obs[7]);
            Assert.Equal(SightLogbookText.ManualPlaceholder, obs[9]);
            Assert.Equal(SightLogbookText.ManualPlaceholder, obs[10]);
            Assert.Equal(SightLogbookText.ManualPlaceholder, obs[11]);

            string[] fix = SightLogbookText.RowsForPage(SightLogbookText.FixPage, state, "ru", true);
            Assert.Equal("-", fix[0]);
            Assert.Equal("-", fix[1]);
            Assert.Equal("-", fix[2]);
            Assert.Equal("-", fix[3]);
            Assert.Equal("1", fix[4]);
        }

        [Fact]
        public void ManualReduction_SuppressesAndRestoresWorksheetLopPlot()
        {
            const string key = SightLogbookText.ManualReductionPrefsKey;
            int prior = UnityEngine.PlayerPrefs.GetInt(key, 0);
            try
            {
                UnityEngine.PlayerPrefs.SetInt(key, 1);
                var ws = new SextantWorksheet(new FixedPositionProvider());
                SextantLopSegment[] lastPlot = null;
                ws.LopPlotChanged = segs => lastPlot = segs;
                ws.RestoreState(new SextantSaveSnapshot { Observation1 = SampleSun() });

                ws.SyncManualReductionPlot();
                Assert.NotNull(lastPlot);
                Assert.Empty(lastPlot);

                UnityEngine.PlayerPrefs.SetInt(key, 0);
                ws.SyncManualReductionPlot();
                Assert.NotNull(lastPlot);
                Assert.NotEmpty(lastPlot);
            }
            finally
            {
                UnityEngine.PlayerPrefs.SetInt(key, prior);
            }
        }

        private sealed class FixedPositionProvider : IPlayerPositionProvider
        {
            public bool TryGetPosition(out float lat, out float lon)
            {
                lat = 51.6667f;
                lon = -25.0f;
                return true;
            }
        }

        [Fact]
        public void Angle_RoundsMinutesWithoutSixtyAndHandlesNaN()
        {
            Assert.Equal("10°00.0′", SightLogbookText.Angle(9.99999, false));
            Assert.Equal("-0°30.0′", SightLogbookText.Angle(-0.5, true));
            Assert.Equal("-", SightLogbookText.Angle(double.NaN, false));
            Assert.Equal("179°59.9′ E", SightLogbookText.Longitude(179.999));
            Assert.Equal("010°00.0′ E", SightLogbookText.Longitude(9.99999));
            Assert.Equal("100°00.0′ W", SightLogbookText.Longitude(-99.99999));
            Assert.Equal("180°00.0′ W", SightLogbookText.Longitude(-179.99999));
            Assert.Equal("-", SightLogbookText.Intercept(double.PositiveInfinity));
        }

        [Fact]
        public void CompiledLogbook_FormsHaveRowsForEveryPaintedValue()
        {
            string dir = TestPaths.SearchStart;
            string book = null;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string cand = Path.Combine(dir, "Books", "sight-logbook");
                if (Directory.Exists(cand)) { book = cand; break; }
                dir = Path.GetDirectoryName(dir);
            }
            Assert.NotNull(book);
            foreach (string lang in new[] { "ru", "de", "en" })
            {
                string loc = File.ReadAllText(Path.Combine(book, "locales", lang + ".json"));
                // The painter writes ObservationRowCount / FixRowCount values; the printed form must
                // carry the same number of labelled lines (one JSON string per label).
                Assert.Equal(SightLogbookText.ObservationRowCount, CountArray(loc, "\"obs.rows\""));
                Assert.Equal(SightLogbookText.FixRowCount, CountArray(loc, "\"fix.rows\""));
                for (int p = SightLogbookText.FirstObservationPage; p <= SightLogbookText.FixPage; p++)
                    Assert.True(File.Exists(Path.Combine(book, "compiled", lang, "p" + p.ToString("D2") + ".jpg")));
            }
        }

        private static int CountArray(string json, string key)
        {
            int start = json.IndexOf('[', json.IndexOf(key, StringComparison.Ordinal));
            int end = json.IndexOf(']', start);
            int quotes = 0;
            for (int i = start; i < end; i++)
            {
                if (json[i] == '"' && json[i - 1] != '\\')
                    quotes++;
            }
            return quotes / 2;
        }
    }
}
