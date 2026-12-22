using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class SextantReadoutTests
    {
        [Fact]
        public void TryUpdateArc_FirstCall_Emits()
        {
            var readout = new SextantReadout();

            string text;
            Assert.True(readout.TryUpdateArc(45.5, false, out text));
            Assert.Equal(SextantArc.Format(SextantArc.Quantize(45.5)), text);
        }

        [Fact]
        public void TryUpdateArc_SameValue_Suppressed()
        {
            var readout = new SextantReadout();
            string unused;
            readout.TryUpdateArc(45.5, false, out unused);

            string text;
            Assert.False(readout.TryUpdateArc(45.5, false, out text));
            Assert.Null(text);
        }

        [Fact]
        public void TryUpdateArc_Force_Reemits()
        {
            var readout = new SextantReadout();
            string unused;
            readout.TryUpdateArc(45.5, false, out unused);

            string text;
            Assert.True(readout.TryUpdateArc(45.5, true, out text));
        }

        [Fact]
        public void Reset_Rearms()
        {
            var readout = new SextantReadout();
            string unused;
            readout.TryUpdateArc(45.5, false, out unused);
            readout.Reset();

            string text;
            Assert.True(readout.TryUpdateArc(45.5, false, out text));
        }

        [Fact]
        public void FormatFilters_Empty_ReturnsEmpty()
        {
            Assert.Equal("", SextantReadout.FormatFilters(0, 0, "Russian"));
            Assert.Equal("", SextantReadout.FormatFilters(-1, 0, "Russian"));
        }

        [Fact]
        public void FormatFilters_BothSides()
        {
            string text = SextantReadout.FormatFilters(2, 1, "Russian");

            Assert.Contains("2", text);
            Assert.Contains("1", text);
            Assert.DoesNotContain("  ", text);
        }

        [Fact]
        public void FormatLens_Off_ReturnsEmpty()
        {
            Assert.Equal("", SextantReadout.FormatLens(false, 0.35f, "Russian"));
        }

        [Fact]
        public void FormatLens_On_ShowsLength()
        {
            string text = SextantReadout.FormatLens(true, 0.35f, "Russian");

            Assert.Contains("0.35", text);
        }

        [Fact]
        public void FormatFiltersAndLens_LensOnly_EqualsLens()
        {
            Assert.Equal(SextantReadout.FormatLens(true, 0.35f, "Russian"),
                SextantReadout.FormatFiltersAndLens(0, 0, true, 0.35f, "Russian"));
        }

        [Fact]
        public void FormatFiltersAndLens_FiltersOnly_EqualsFilters()
        {
            Assert.Equal(SextantReadout.FormatFilters(1, 0, "Russian"),
                SextantReadout.FormatFiltersAndLens(1, 0, false, 0.35f, "Russian"));
        }

        [Fact]
        public void FormatFiltersAndLens_Both_ContainsFilterAndLens()
        {
            string text = SextantReadout.FormatFiltersAndLens(1, 2, true, 0.35f, "Russian");

            Assert.Contains(SextantReadout.FormatFilters(1, 2, "Russian"), text);
            Assert.Contains(SextantReadout.FormatLens(true, 0.35f, "Russian"), text);
        }

        [Theory]
        [InlineData("Russian", "ФИЛЬТР Л2 П2\nЛинза 0.35°", "НЕ МОГУ, ГЛАЗАМ БОЛЬНО — УСТАНОВИТЕ ФИЛЬТР",
            "Ускорение >×4", "Луна 1.2/2.5с")]
        [InlineData("German", "FILTER L2 R2\nLinse 0.35°", "ZU HELL, DIE AUGEN SCHMERZEN — FILTER EINSETZEN",
            "Zeitraffer >×4", "Mond 1.2/2.5s")]
        [InlineData("English", "SHADE L2 R2\nLens 0.35°", "TOO BRIGHT, MY EYES HURT — SET A SHADE",
            "Time ×4+ — no sights", "Moon 1.2/2.5s")]
        public void Captions_FollowTheLanguage(string language, string filters, string pain,
            string compression, string pending)
        {
            string[] captions =
            {
                SextantReadout.FormatFiltersAndLens(2, 2, true, 0.35f, language),
                SextantReadout.PainMessage(language),
                SextantReadout.TimeCompressionHint(language),
                SextantReadout.PendingHint(CelestialBody.Moon().NameFor(language), 1.2f, language)
            };

            Assert.Equal(new[] { filters, pain, compression, pending }, captions);
            string all = string.Concat(captions) + BodySelection.OutOfConeSuffix(language);
            Assert.Equal(language == "Russian",
                System.Text.RegularExpressions.Regex.IsMatch(all, "\\p{IsCyrillic}"));
        }
    }
}
