using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class DialConfigTests
    {
        [Fact]
        public void Bands_FivePrintedScalesAndTheLongestWave()
        {
            Assert.Equal(6, DialConfig.Bands.Length);
            Assert.Equal(new[] { "I", "II", "III", "IV", "V", "Lä" }, System.Linq.Enumerable.Select(DialConfig.Bands, b => b.Id));
        }

        [Fact]
        public void AngleToFrequency_BelowAngleStart_ReturnsRangeMin()
        {
            Assert.Equal(150f, DialConfig.AngleToFrequency(-10f, 1));
            Assert.Equal(70f, DialConfig.AngleToFrequency(0f, 0));
        }

        [Fact]
        public void AngleToFrequency_AboveAngleEnd_ReturnsRangeMax()
        {
            Assert.Equal(340f, DialConfig.AngleToFrequency(999f, 1));
            Assert.Equal(1600f, DialConfig.AngleToFrequency(500f, 3));
        }

        [Fact]
        public void AngleToFrequency_ExactReferencePoint_ReturnsFrequency()
        {
            Assert.Equal(200f, DialConfig.AngleToFrequency(71.1f, 1), 2);
        }

        [Fact]
        public void AngleToFrequency_InterpolatesBetweenPoints()
        {
            float f = DialConfig.AngleToFrequency(45f, 1);
            Assert.Equal(173.79f, f, 1);
        }

        [Fact]
        public void AngleToFrequency_InvalidBandIndex_NaN()
        {
            Assert.True(float.IsNaN(DialConfig.AngleToFrequency(50f, 99)));
            Assert.True(float.IsNaN(DialConfig.AngleToFrequency(50f, -1)));
        }

        [Theory]
        [InlineData(16.55f, 5, 24)]
        [InlineData(15.22f, 5, 12)]
        [InlineData(302f, 1, 147)]
        public void FrequencyToAngle_IsTheInverseOfTheDial(float kHz, int band, int grad)
        {
            Assert.Equal(band, DialConfig.BandOf(kHz));
            float angle = DialConfig.FrequencyToAngle(kHz, band);
            Assert.Equal(grad, (int)System.Math.Round(angle));
            Assert.Equal(kHz, DialConfig.AngleToFrequency(angle, band), 2);
        }

        [Theory]
        [InlineData(15.22f, 13)]
        [InlineData(16.55f, 26)]
        [InlineData(21.05f, 66)]
        [InlineData(23.08f, 83)]
        [InlineData(33f, 169)]
        public void PointerGrad_IsReadUnderThePointer(float kHz, int grad)
        {
            float angle = DialConfig.FrequencyToAngle(kHz, DialConfig.LaengstwelleIndex);
            Assert.Equal(grad, (int)System.Math.Round(T3PLLa38ControlMath.PointerGrad(angle)));
        }

        [Fact]
        public void BandOf_FrequencyNoBandHas_IsMinusOne()
        {
            Assert.Equal(-1, DialConfig.BandOf(50f));
        }

        [Fact]
        public void FormatFrequency_LongestWave_KeepsTwoDecimals()
        {
            Assert.Equal("16.55 kHz", DialConfig.FormatFrequency(16.55f, DialConfig.LaengstwelleIndex).Replace(',', '.'));
        }

        // Culture note: ToString("F1") is locale-dependent (ru-RU uses ','). Normalize to '.' for stability.
        // Game-side this is a latent issue (see F161 family).
        [Fact]
        public void FormatFrequency_BandI_IsKHzOneDecimal()
        {
            Assert.Equal("kHz", DialConfig.Bands[0].Unit);
            Assert.Equal("129.0 kHz", DialConfig.FormatFrequency(129f, 0).Replace(',', '.'));
        }

        // F161: kHz bands keep one decimal so sub-kHz detail (332.5) is not
        // truncated by Mathf.RoundToInt.
        [Fact]
        public void FormatFrequency_KHzBand_OneDecimal()
        {
            Assert.Equal("266.0 kHz", DialConfig.FormatFrequency(266f, 1).Replace(',', '.'));
            Assert.Equal("173.8 kHz", DialConfig.FormatFrequency(173.79f, 1).Replace(',', '.'));
            Assert.Equal("332.5 kHz", DialConfig.FormatFrequency(332.5f, 1).Replace(',', '.'));
        }

        [Fact]
        public void FormatFrequency_NaN_ReturnsDashes()
        {
            Assert.Equal("---", DialConfig.FormatFrequency(float.NaN, 1));
        }

        // F150: band ranges must not overlap — a frequency maps to one band.
        [Fact]
        public void Bands_DoNotOverlap()
        {
            for (int i = 0; i < DialConfig.Bands.Length; i++)
            {
                for (int j = i + 1; j < DialConfig.Bands.Length; j++)
                {
                    BandConfig a = DialConfig.Bands[i], b = DialConfig.Bands[j];
                    Assert.True(a.RangeMax <= b.RangeMin || b.RangeMax <= a.RangeMin, $"bands {a.Id} and {b.Id} overlap");
                }
            }
        }

        // F151: interpolation between AngleStart and the first reference point.
        [Fact]
        public void AngleToFrequency_BetweenStartAndFirstPoint_Interpolates()
        {
            float f = DialConfig.AngleToFrequency(15f, 3);
            Assert.True(f > 720f && f < 740f, $"expected interpolation, got {f}");
        }

        [Fact]
        public void AngleToFrequency_NaN_ReturnsNaN()
        {
            Assert.True(float.IsNaN(DialConfig.AngleToFrequency(float.NaN, 1)));
        }
    }
}
