using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Forecast line assembly (2026-09-22): the triple replaces the pair and
    /// goes on its own line; the column is 440 units ≈ 70 characters.
    /// </summary>
    public sealed class ForecastLineTextTests
    {
        private static readonly DateTime When = new DateTime(1942, 6, 15, 21, 10, 0, DateTimeKind.Utc);

        [Fact]
        public void PairSegment_MatchesLegacyFormat()
        {
            Assert.Equal("\u041F\u0430\u0440\u0430: Deneb+Kochab (\u0394Az 87\u00B0) \u0432 21:10",
                ForecastLineText.PairSegment("Deneb", "Kochab", 87.4, When));
        }

        [Fact]
        public void TripleSegment_ShowsThreeNamesMinAndTime()
        {
            string s = ForecastLineText.TripleSegment("Deneb", "Kochab", "Schedar", 60.4, When);
            Assert.Contains("Deneb+Kochab+Schedar", s);
            Assert.Contains("\u043C\u0438\u043D 60\u00B0", s);
            Assert.Contains("21:10", s);
        }

        [Fact]
        public void TripleSegment_WorstCaseNames_FitBudget()
        {
            // Three longest navigation-star names; the column is ~70 chars.
            string s = ForecastLineText.TripleSegment("Rigil Kentaurus", "Kaus Australis",
                "Miaplacidus", 60.0, When);
            Assert.True(s.Length <= 70, "triple line is " + s.Length + " chars: " + s);
        }

        [Fact]
        public void Compose_TripleReplacesPair_AndIsOwnLine()
        {
            ForecastLine line = ForecastLineText.Compose("\u041D\u043E\u0447\u044C \u0434\u043E 18:56",
                "T", "P", "A", "B", "C");

            Assert.True(line.HasTriple);
            Assert.Contains("T", line.Text);
            Assert.DoesNotContain("P", line.Text);
            Assert.Contains("\n", line.Text);
            Assert.Equal("A", line.TripleA);
        }

        [Fact]
        public void Compose_PairSharesTheTwilightLine()
        {
            ForecastLine line = ForecastLineText.Compose("\u041D\u043E\u0447\u044C \u0434\u043E 18:56",
                null, "\u041F\u0430\u0440\u0430: A+B", null, null, null);

            Assert.False(line.HasTriple);
            Assert.Equal("\u041D\u043E\u0447\u044C \u0434\u043E 18:56 \u00B7 \u041F\u0430\u0440\u0430: A+B",
                line.Text);
        }

        [Fact]
        public void Compose_NothingFound_IsEmpty()
        {
            ForecastLine line = ForecastLineText.Compose("", null, null, null, null, null);
            Assert.False(line.HasTriple);
            Assert.Equal("", line.Text);
        }

        [Fact]
        public void TwilightSegment_FormatsOrOmits()
        {
            Assert.Equal("\u041D\u043E\u0447\u044C \u0434\u043E 21:10",
                ForecastLineText.TwilightSegment(true, true, When));
            Assert.Equal("", ForecastLineText.TwilightSegment(true, false, When));
        }

        [Fact]
        public void EnglishSegments_UseEnglishLabels()
        {
            Assert.Equal("Night until 21:10", ForecastLineText.TwilightSegment(true, true, When, "English"));
            Assert.Equal("Twilight until 21:10", ForecastLineText.TwilightSegment(false, true, When, "English"));
            Assert.Equal("Pair: Deneb+Kochab (\u0394Az 87\u00B0) at 21:10",
                ForecastLineText.PairSegment("Deneb", "Kochab", 87.4, When, "English"));
            Assert.Equal("Triple: Deneb+Kochab+Schedar (min 60\u00B0) at 21:10",
                ForecastLineText.TripleSegment("Deneb", "Kochab", "Schedar", 60.4, When, "English"));
        }

        [Fact]
        public void GermanSegments_UseGermanLabels()
        {
            Assert.Equal("Nacht bis 21:10", ForecastLineText.TwilightSegment(true, true, When, "German"));
            Assert.Equal("Dämmerung bis 21:10", ForecastLineText.TwilightSegment(false, true, When, "German"));
            Assert.Equal("Paar: Deneb+Kochab (ΔAz 87°) um 21:10",
                ForecastLineText.PairSegment("Deneb", "Kochab", 87.4, When, "German"));
            Assert.Equal("Dreier: Deneb+Kochab+Schedar (min 60°) um 21:10",
                ForecastLineText.TripleSegment("Deneb", "Kochab", "Schedar", 60.4, When, "German"));
        }

        [Theory]
        [InlineData("Russian", "Солнце", "Луна", "Марс")]
        [InlineData("German", "Sonne", "Mond", "Mars")]
        [InlineData("English", "Sun", "Moon", "Mars")]
        public void RecordedBodyNames_FollowTheGameLanguage(string language, string sun, string moon, string mars)
        {
            Assert.Equal(sun, CelestialBody.LocalizeName(CelestialBody.Sun().Name, language));
            Assert.Equal(moon, CelestialBody.LocalizeName(CelestialBody.Moon().Name, language));
            Assert.Equal(mars, CelestialBody.LocalizeName(CelestialBody.Planet(1).Name, language));
            Assert.Equal("Deneb", CelestialBody.LocalizeName("Deneb", language));
            Assert.Null(CelestialBody.LocalizeName(null, language));
        }
    }
}
