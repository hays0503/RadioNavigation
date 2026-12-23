using System;
using UnityEngine;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>Sight-line colour: black on the light sky of day and twilight,
    /// dim luminous paint on the night sky, and visible all the way between.</summary>
    public sealed class SextantSightLineColorTests
    {
        [Fact]
        public void Day_IsThinBlack()
        {
            Assert.Equal(new Color(0f, 0f, 0f, 0.55f), SextantSightLineColor.For(20f));
        }

        [Fact]
        public void Night_LooksLikeTheChosenPicture()
        {
            // Author's choice 2026-12-23 (option 3): the line is 46,91,58 on a
            // sky of 3,13,21. The first version was 130,237,147.
            Color paint = SextantSightLineColor.For(-30f);
            Assert.InRange(OnScreen(paint.r, paint.a, 3), 44, 48);
            Assert.InRange(OnScreen(paint.g, paint.a, 13), 89, 93);
            Assert.InRange(OnScreen(paint.b, paint.a, 21), 55, 60);
        }

        // Sky behind the lines in game pictures (Stage22, Stage25, Stage27),
        // sRGB: near the horizon and high up. At -4 and -8 degrees the stars are
        // shot; at -13 and -14 the darkest and the brightest sky on both sides
        // of the change of colour.
        [Theory]
        [InlineData(16f, 202, 208, 210)]
        [InlineData(16f, 100, 126, 155)]
        [InlineData(-4f, 189, 142, 120)]
        [InlineData(-4f, 92, 98, 115)]
        [InlineData(-4f, 55, 65, 79)]
        [InlineData(-8f, 161, 103, 94)]
        [InlineData(-8f, 65, 72, 90)]
        [InlineData(-8f, 45, 52, 63)]
        [InlineData(-13f, 19, 26, 40)]
        [InlineData(-13f, 109, 57, 48)]
        [InlineData(-14f, 22, 27, 40)]
        [InlineData(-14f, 95, 55, 47)]
        [InlineData(-40f, 4, 14, 23)]
        [InlineData(-40f, 2, 8, 13)]
        public void Line_StandsOutAgainstTheMeasuredSky(float sunAltitude, int r, int g, int b)
        {
            double contrast = Contrast(SextantSightLineColor.For(sunAltitude), Luminance(r, g, b));
            Assert.True(Math.Abs(contrast) > 7.0, "contrast " + contrast);
        }

        [Fact]
        public void Twilight_ChangesTheColourOnceAndAtOnce()
        {
            int changes = 0;
            Color last = SextantSightLineColor.For(5f);
            for (int i = 1; i <= 2300; i++)
            {
                Color now = SextantSightLineColor.For(5f - i * 0.01f);
                Assert.True(now.a >= last.a, "the line must not fade while the sky darkens");
                if (now.r != last.r || now.g != last.g || now.b != last.b)
                    changes++;
                last = now;
            }
            Assert.Equal(1, changes);
            Assert.Equal(SextantSightLineColor.Night, last);
        }

        // The canvas blends in linear light.
        private static double Linear(double srgb)
        {
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        private static double OnScreen(float line, float alpha, int sky)
        {
            double light = alpha * Linear(line) + (1.0 - alpha) * Linear(sky / 255.0);
            return 255.0 * (1.055 * Math.Pow(light, 1.0 / 2.4) - 0.055);
        }

        private static double Luminance(double r, double g, double b)
        {
            return 0.2126 * Linear(r / 255.0) + 0.7152 * Linear(g / 255.0) + 0.0722 * Linear(b / 255.0);
        }

        /// <summary>Difference in CIE lightness between the line and the sky.</summary>
        private static double Contrast(Color line, double sky)
        {
            double paint = Luminance(line.r * 255.0, line.g * 255.0, line.b * 255.0);
            return Lightness(line.a * paint + (1.0 - line.a) * sky) - Lightness(sky);
        }

        private static double Lightness(double y)
        {
            return y > 0.008856 ? 116.0 * Math.Pow(y, 1.0 / 3.0) - 16.0 : 903.3 * y;
        }
    }
}
