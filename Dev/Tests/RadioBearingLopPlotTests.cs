using System;
using UBOAT.Mods.RadioNavigation;
using Xunit;

namespace RadioNavigation.Tests
{
    public sealed class RadioBearingLopPlotTests
    {
        [Fact]
        public void TryBuildSegment_ProjectsExactMapBearingAndRejectsBadInputs()
        {
            RadioBearingLopSegment seg;
            Assert.True(RadioBearingLopPlot.TryBuildSegment(
                2, 54.0f, 6.0f, 38.0f, 318.5f, 1, 220.0, out seg));

            Assert.Equal(2, seg.Slot);
            Assert.Equal(38.0f, seg.TrueBearingDeg, 4);
            float computedMapAngle = GeoMath.MapBearingDeg(
                (float)seg.OriginLat, (float)seg.OriginLon,
                (float)seg.EndLat, (float)seg.EndLon);
            Assert.Equal(38.0f, computedMapAngle, 1);

            Assert.False(RadioBearingLopPlot.TryBuildSegment(-1, 54f, 6f, 0f, 300f, 1, 220.0, out _));
            Assert.False(RadioBearingLopPlot.TryBuildSegment(8, 54f, 6f, 0f, 300f, 1, 220.0, out _));
            Assert.False(RadioBearingLopPlot.TryBuildSegment(0, float.NaN, 6f, 0f, 300f, 1, 220.0, out _));
            Assert.False(RadioBearingLopPlot.TryBuildSegment(0, 54f, 6f, 0f, 300f, 1, 0.0, out _));
        }

        [Fact]
        public void EndpointKeysAndLineOwnership_RoundTripStrictly()
        {
            string keyA = RadioBearingLopPlot.EndpointKey(5, false);
            string keyB = RadioBearingLopPlot.EndpointKey(5, true);
            Assert.Equal("RadioNav RDFLOP 5:A", keyA);
            Assert.Equal("RadioNav RDFLOP 5:B", keyB);

            Assert.True(RadioBearingLopPlot.TryKey(keyA, out int slotA, out bool endA));
            Assert.Equal(5, slotA);
            Assert.False(endA);

            Assert.True(RadioBearingLopPlot.OwnsEndpoint(keyB));
            Assert.True(RadioBearingLopPlot.OwnsLine(keyA, keyB));
            Assert.False(RadioBearingLopPlot.OwnsLine(keyA, keyA));
            Assert.False(RadioBearingLopPlot.OwnsLine(keyA, RadioBearingLopPlot.EndpointKey(4, true)));
            Assert.False(RadioBearingLopPlot.TryKey("RadioNav LOP 0:A", out _, out _));
            Assert.False(RadioBearingLopPlot.TryKey("RadioNav RDFLOP 99:A", out _, out _));
        }

        [Fact]
        public void FormatFeedback_FormatsPlottedClearedAndUnavailableInRuAndEn()
        {
            string ruPlot = RadioBearingLopPlot.FormatPlottedFeedback(47.4f, 318.5f, 1, "Russian");
            string enPlot = RadioBearingLopPlot.FormatPlottedFeedback(47.4f, 318.5f, 1, "English");
            Assert.Contains("047", ruPlot);
            Assert.Contains("047", enPlot);
            Assert.Contains("318.5", enPlot);

            Assert.Contains("3", RadioBearingLopPlot.FormatClearedFeedback(3, "English"));
            Assert.Contains("нет", RadioBearingLopPlot.FormatClearedFeedback(0, "Russian"));
            Assert.NotEmpty(RadioBearingLopPlot.FormatUnavailableFeedback("English"));
        }

        [Fact]
        public void FormatMapPointLabel_AddsTimeAndBeaconOnlyWhenPresent()
        {
            var utc = new DateTime(1943, 5, 4, 12, 5, 0, DateTimeKind.Utc);

            Assert.Equal("047\u00B0 12:05 Norddeich",
                RadioBearingLopPlot.FormatMapPointLabel(47.4f, utc, " Norddeich ", "English"));
            Assert.Equal("047\u00B0 12:05",
                RadioBearingLopPlot.FormatMapPointLabel(47.4f, utc, "   ", "Russian"));
            Assert.Equal("047\u00B0",
                RadioBearingLopPlot.FormatMapPointLabel(47.4f, default(DateTime), null, "English"));
            Assert.DoesNotContain("RDFLOP",
                RadioBearingLopPlot.FormatMapPointLabel(47.4f, utc, "Norddeich", "English"));
        }

        [Fact]
        public void FormatMapPointLabel_NormalizesWrappedBearingsToThreeDigits()
        {
            Assert.Equal("000\u00B0",
                RadioBearingLopPlot.FormatMapPointLabel(359.6f, default(DateTime), null, "English"));
            Assert.Equal("000\u00B0",
                RadioBearingLopPlot.FormatMapPointLabel(360f, default(DateTime), null, "English"));
            Assert.Equal("359\u00B0",
                RadioBearingLopPlot.FormatMapPointLabel(-1f, default(DateTime), null, "English"));
            Assert.Equal("006\u00B0",
                RadioBearingLopPlot.FormatMapPointLabel(5.5f, default(DateTime), null, "English"));
        }

        [Fact]
        public void TryBuildSegment_CarriesUtcAndBeaconAndFeedbackNamesTheStation()
        {
            var utc = new DateTime(1943, 5, 4, 12, 5, 0, DateTimeKind.Utc);
            RadioBearingLopSegment named;
            Assert.True(RadioBearingLopPlot.TryBuildSegment(
                3, 54.0f, 6.0f, 47.0f, 318.5f, 1, 220.0, utc, " Norddeich ", out named));
            Assert.Equal(3, named.Slot);
            Assert.Equal(utc, named.Utc);
            Assert.Equal("Norddeich", named.BeaconName);
            Assert.Equal(47.0f, named.TrueBearingDeg, 4);
            Assert.Equal(318.5f, named.FrequencyKHz, 3);

            string en = RadioBearingLopPlot.FormatPlottedFeedback(
                named.TrueBearingDeg, named.FrequencyKHz, named.BandIndex, named.BeaconName, "English");
            Assert.Contains("047", en);
            Assert.Contains("Norddeich, ", en);
            Assert.Contains("318.5", en);

            string ru = RadioBearingLopPlot.FormatPlottedFeedback(
                named.TrueBearingDeg, named.FrequencyKHz, named.BandIndex, named.BeaconName, "Russian");
            Assert.Contains("Пеленг", ru);
            Assert.Contains("Norddeich, ", ru);
        }

        [Fact]
        public void TryBuildSegment_KeepsLegacyOverloadAnonymous()
        {
            RadioBearingLopSegment plain;
            Assert.True(RadioBearingLopPlot.TryBuildSegment(
                4, 54.0f, 6.0f, 47.0f, 318.5f, 1, 220.0, out plain));
            Assert.Equal(default(DateTime), plain.Utc);
            Assert.Null(plain.BeaconName);

            string en = RadioBearingLopPlot.FormatPlottedFeedback(
                plain.TrueBearingDeg, plain.FrequencyKHz, plain.BandIndex, "English");
            Assert.Contains("047", en);
            Assert.DoesNotContain(", ", en);
            Assert.Equal(en, RadioBearingLopPlot.FormatPlottedFeedback(
                plain.TrueBearingDeg, plain.FrequencyKHz, plain.BandIndex, null, "English"));
        }
    }
}
