using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// FixCardComposer contract: the F-Tafel worksheet card text behind
    /// SextantWorksheet.BuildCard. Extracted so card assembly runs offline
    /// on synthetic observations.
    /// </summary>
    public sealed class FixCardComposerTests
    {
        private static readonly FixCardWords Ru = FixCardWords.For("Russian");

        private static readonly DateTime T0 = new DateTime(2026, 8, 30, 12, 0, 0, DateTimeKind.Utc);

        private static SextantObservation Obs(double hoDeg)
        {
            return RunningFixCalculator.BuildObservation(T0, hoDeg, 50.0, 0.0);
        }

        private static SextantObservation ObsBody(CelestialBody body, double hoDeg)
        {
            return RunningFixCalculator.BuildObservation(T0, hoDeg, 50.0, 0.0, body);
        }

        [Fact]
        public void Compose_NoSights_ShowsTitleAndHint()
        {
            string card = FixCardComposer.Compose(null, null, null, null, 0.0, false, Ru);

            Assert.StartsWith("\u0410\u0421\u0422\u0420\u041E\u041D\u0410\u0412\u0418\u0413\u0410\u0426\u0418\u042F", card);
            Assert.DoesNotContain("\u21161", card);
            Assert.DoesNotContain("\u0394t", card);
        }

        [Fact]
        public void Compose_FirstSight_AwaitsSecond()
        {
            string card = FixCardComposer.Compose(Obs(30.0), null, null, null, 0.0, false, Ru);

            Assert.Contains("\u21161", card);
            Assert.DoesNotContain("\u21162", card);
            Assert.Contains("(I)", card);
        }

        [Fact]
        public void Compose_BothSights_PassesThroughTail()
        {
            string card = FixCardComposer.Compose(Obs(30.0), Obs(32.0), "SEC", "STAT", 0.0, false, Ru);

            Assert.Contains("\u21161", card);
            Assert.Contains("\u21162", card);
            Assert.Contains("SEC", card);
            Assert.Contains("STAT", card);
        }

        [Fact]
        public void Compose_Calibration_ShowsDelta()
        {
            string card = FixCardComposer.Compose(Obs(30.0), null, null, null, 2.5, false, Ru);

            Assert.Contains("\u0394t", card);
            Assert.Contains("2.5", card);
        }

        [Fact]
        public void Compose_AlwaysShowsAssumptionsFooter()
        {
            // v2.2: the game-assumptions note (refraction/parallax/dip) is
            // always on the card so the player knows the model's limits.
            string empty = FixCardComposer.Compose(null, null, null, null, 0.0, false, Ru);
            string full = FixCardComposer.Compose(Obs(30.0), Obs(32.0), "SEC", null, 0.0, false, Ru);

            Assert.Contains("dip", empty);
            Assert.Contains("dip", full);
            Assert.Contains("P: ", full);
        }

        [Fact]
        public void Compose_StarSight_ShowsBodyName()
        {
            SextantObservation vega =
                ObsBody(CelestialBody.Star(91262, "Vega"), 30.0);

            string card = FixCardComposer.Compose(vega, null, null, null, 0.0, false, Ru);

            Assert.Contains("Vega", card);
            Assert.Contains("\u21161", card);
        }

        [Fact]
        public void Compose_MoonSight_ShowsAccuracyFlag()
        {
            SextantObservation moon = ObsBody(CelestialBody.Moon(), 30.0);

            string card = FixCardComposer.Compose(moon, null, null, null, 0.0, false, Ru);

            Assert.Contains("\u041B\u0443\u043D\u0430 \u00B10.1\u00B0", card);
        }

        [Fact]
        public void GeometryAdvice_ContextAware()
        {
            // Two different bodies: pick another azimuth. Same body twice:
            // separate the sights in time. Not shallow -> no advice.
            Assert.Contains("\u043F\u043E \u0430\u0437\u0438\u043C\u0443\u0442\u0443",
                FixCardComposer.GeometryAdvice(10.0, false, Ru));
            Assert.Contains("\u043F\u043E \u0432\u0440\u0435\u043C\u0435\u043D\u0438",
                FixCardComposer.GeometryAdvice(10.0, true, Ru));
            Assert.Null(FixCardComposer.GeometryAdvice(15.0, true, Ru));
        }

        [Fact]
        public void CoincidentMessage_ContextAware()
        {
            Assert.Contains("\u043F\u043E \u0430\u0437\u0438\u043C\u0443\u0442\u0443",
                FixCardComposer.CoincidentMessage(false, Ru));
            Assert.Contains("\u043F\u043E \u0432\u0440\u0435\u043C\u0435\u043D\u0438",
                FixCardComposer.CoincidentMessage(true, Ru));
        }

        [Fact]
        public void ComposeThirdSuggestion_WithName_ShowsNameAndMin()
        {
            string line = FixCardComposer.ComposeThirdSuggestion("Vega", 44.6, Ru);

            Assert.StartsWith(Ru.RecommendThird, line);
            Assert.Contains("Vega", line);
            Assert.Contains("\u043C\u0438\u043D 45\u00B0", line);
        }

        [Fact]
        public void ComposeThirdSuggestion_NoName_GenericFallback()
        {
            Assert.Equal(Ru.RecommendThird,
                FixCardComposer.ComposeThirdSuggestion(null, 0.0, Ru));
            Assert.Equal(Ru.RecommendThird,
                FixCardComposer.ComposeThirdSuggestion("", 12.0, Ru));
        }

        [Fact]
        public void CompactObservation_TwoRowsWithTheEssentials()
        {
            // The third sight is two short rows — the card has to fit the
            // stacked column and stay clear of the angle reading. The full F-Tafel chain stays on №1/№2.
            SextantObservation vega = ObsBody(CelestialBody.Star(91262, "Vega"), 30.0);

            string line = FixCardComposer.ComposeObservationCompact(vega, 3, false, Ru);

            Assert.Equal(2, line.Split('\n').Length);
            Assert.Contains("\u21163", line);
            Assert.Contains("Vega", line);
            Assert.Contains("hb ", line);
            Assert.Contains("h1 ", line);
            Assert.Contains("Az ", line);
            Assert.Contains(" a ", line);
            Assert.Contains("NM", line);
            Assert.DoesNotContain("SHA", line);
            Assert.DoesNotContain("UT", line);
        }

        [Fact]
        public void CompactObservation_IncludesUtWhenAsked()
        {
            string line = FixCardComposer.ComposeObservationCompact(Obs(30.0), 3, true, Ru);
            Assert.Contains("UT 12:00:00 Az ", line);
        }

        [Theory]
        [InlineData("Russian")]
        [InlineData("German")]
        [InlineData("English")]
        public void CompactObservation_RowsStayClearOfTheAngleReading(string language)
        {
            // A row of the card has about 220 units (some 38 characters)
            // before it meets the name under the angle reading.
            SextantObservation obs =
                ObsBody(CelestialBody.Star(677, "Alpheratz"), 30.0);
            string line = FixCardComposer.ComposeObservationCompact(obs, 3, true, FixCardWords.For(language));
            foreach (string row in line.Split('\n'))
                Assert.True(row.Length <= 38, language + " row is " + row.Length + " chars: " + row);
        }

        [Fact]
        public void Compose_CompactMode_TwoRowsPerObservation()
        {
            // 2026-09-22: when the column cannot fit the full blocks the
            // observations collapse to two rows each (the section keeps the
            // geometry/FIX detail).
            string full = FixCardComposer.Compose(Obs(30.0), Obs(32.0), "SEC", null, 0.0, false, Ru);
            string compact = FixCardComposer.Compose(Obs(30.0), Obs(32.0), "SEC", null, 0.0, true, Ru);

            Assert.Contains("SHA", full);
            Assert.DoesNotContain("SHA", compact);
            Assert.Contains("\u21161", compact);
            Assert.Contains("\u21162", compact);
            Assert.Contains("SEC", compact);
            Assert.True(compact.Length < full.Length,
                "compact card must be shorter: " + compact.Length + " vs " + full.Length);
        }

        [Fact]
        public void Texts_AreCompleteInEveryLanguage()
        {
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            foreach (string language in new[] { "Russian", "German", "English" })
            {
                FixCardWords text = FixCardWords.For(language);
                Assert.Equal(language, text.Language);
                foreach (System.Reflection.FieldInfo field in typeof(FixCardWords).GetFields(fields))
                {
                    string value = (string)field.GetValue(text);
                    Assert.False(string.IsNullOrEmpty(value), language + ": " + field.Name);
                    if (language != "Russian")
                        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(value, "[\u0400-\u04FF\u2116]"),
                            language + ": " + field.Name + " has Russian text: " + value);
                }
            }
        }

        [Theory]
        [InlineData("German", "Sonne", "Mond")]
        [InlineData("English", "Sun", "Moon")]
        public void Compose_TranslatedCard_HasNoRussianLeft(string language, string sun, string moon)
        {
            FixCardWords text = FixCardWords.For(language);
            foreach (bool compact in new[] { false, true })
            {
                string card = FixCardComposer.Compose(ObsBody(CelestialBody.Sun(), 30.0), ObsBody(CelestialBody.Moon(), 5.0),
                    "SEC", FixCardComposer.ComposeRecorded(2, text), 2.5, compact, text)
                    + FixCardComposer.ComposeBlockReason(SightBlock.MoonSet, text)
                    + FixCardComposer.ComposeBurst(1.6, 5, 1, text)
                    + FixCardComposer.ComposeIndexError(0.4, text)
                    + FixCardComposer.ComposeTriangle(1, 1, 1, 1, 4, text)
                    + FixCardComposer.ComposeThirdSuggestion("Vega", 44.6, text)
                    + FixCardComposer.CoincidentMessage(true, text) + FixCardComposer.GeometryAdvice(10.0, false, text);

                Assert.Contains(sun, card);
                Assert.Contains(moon, card);
                Assert.DoesNotMatch("[\u0400-\u04FF\u2116]", card);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ManualReduction_MasksHcAzInterceptAndFixSection(bool compact)
        {
            SextantObservation obs = Obs(30.0);
            obs.AzDeg = 191.6;
            obs.InterceptNm = 6.6;

            string card = FixCardComposer.Compose(obs, Obs(32.0), "FIX_SECRET", null, 0.0, compact, Ru, true);
            Assert.Contains(SightLogbookText.ManualPlaceholder, card);
            Assert.DoesNotContain("191.6", card);
            Assert.DoesNotContain("6.6", card);
            Assert.DoesNotContain("FIX_SECRET", card);
        }
    }
}
