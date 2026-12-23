using System;
using UnityEngine;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class SextantOpticsProfileTests
    {
        [Fact]
        public void Grime_OnlyTakesLightAway()
        {
            // Black pixels add nothing, whatever their alpha is: the glass
            // cannot be seen in the dark. It keeps back 1 to 20 % of the light.
            foreach (Color32 pixel in SextantOpticsProfile.GrimePixels())
            {
                Assert.Equal(0, pixel.r + pixel.g + pixel.b);
                Assert.InRange(pixel.a, 2, 51);
            }
        }

        [Fact]
        public void Grime_HasNoStepRingOrHole()
        {
            const int size = SextantOpticsProfile.GrimeTextureSize;
            Color32[] pixels = SextantOpticsProfile.GrimePixels();
            var sum = new double[3];
            var count = new int[3];
            for (int i = 0; i < pixels.Length; i++)
            {
                double x = (i % size + 0.5) / size * 2 - 1;
                double y = (i / size + 0.5) / size * 2 - 1;
                double radius = Math.Sqrt(x * x + y * y);
                if (radius < 0.9)
                {
                    sum[(int)(radius / 0.3)] += pixels[i].a;
                    count[(int)(radius / 0.3)]++;
                }
                if (InSpeck(x, y))
                    continue;
                // The film itself changes by one 8-bit level at most from one
                // texel to the next, so no edge can show.
                if (i % size > 0 && !InSpeck(x - 2.0 / size, y))
                    Assert.InRange(pixels[i].a - pixels[i - 1].a, -1, 1);
                if (i >= size && !InSpeck(x, y - 2.0 / size))
                    Assert.InRange(pixels[i].a - pixels[i - size].a, -1, 1);
            }
            // The middle, the zone around it and the edge are equally dirty.
            double mean = (sum[0] + sum[1] + sum[2]) / (count[0] + count[1] + count[2]);
            for (int zone = 0; zone < 3; zone++)
                Assert.InRange(sum[zone] / count[zone] / mean, 0.85, 1.15);
        }

        [Fact]
        public void Specks_StayOffTheSight()
        {
            float[,] specks = SextantOpticsProfile.Specks;
            for (int i = 0; i < specks.GetLength(0); i++)
            {
                double x = Math.Abs(specks[i, 0]);
                double y = Math.Abs(specks[i, 1]);
                double reach = SoftEdge * specks[i, 2];
                Assert.True(x > reach && y > reach, "speck " + i + " touches a hairline");
                Assert.True(Math.Sqrt(x * x + y * y) - reach > 0.3, "speck " + i + " is near the middle");
                Assert.InRange(specks[i, 2], 0.02f, 0.04f);
            }
        }

        [Fact]
        public void Halves_FadeIntoEachOther()
        {
            // The index picture lies over the horizon picture, so the weights
            // are share and 1 - share. They are mirror images about the middle.
            Assert.Equal(0.5f, SextantOpticsProfile.IndexShare(0.5f), 4);
            for (float side = 0f; side <= 0.5f; side += 0.005f)
            {
                float index = SextantOpticsProfile.IndexShare(0.5f + side);
                float horizon = 1f - SextantOpticsProfile.IndexShare(0.5f - side);
                Assert.InRange(index - horizon, -0.00001f, 0.00001f);
            }
            // Each half is pure beyond the band, and the horizon picture reaches
            // as far as the index picture lets anything through.
            Assert.Equal(0f, SextantOpticsProfile.IndexShare(SextantOpticsProfile.IndexStart));
            Assert.Equal(1f, SextantOpticsProfile.IndexShare(SextantOpticsProfile.HorizonEnd));
            Assert.Equal(1f, SextantOpticsProfile.IndexStart + SextantOpticsProfile.HorizonEnd, 5);
        }

        [Fact]
        public void IndexColumns_DrawTheFade()
        {
            // The GPU joins the columns by straight lines and their alpha is a
            // byte: what it draws must still be the fade.
            const int last = SextantOpticsProfile.IndexColumns - 1;
            Assert.Equal(SextantOpticsProfile.IndexStart, SextantOpticsProfile.IndexColumn(0));
            Assert.Equal(1f, SextantOpticsProfile.IndexColumn(last));
            for (int i = 0; i < last; i++)
            {
                float left = SextantOpticsProfile.IndexColumn(i);
                float right = SextantOpticsProfile.IndexColumn(i + 1);
                Assert.True(right > left);
                for (float t = 0f; t <= 1f; t += 0.125f)
                {
                    float drawn = Mathf.Lerp(Alpha(left), Alpha(right), t) / 255f;
                    float wanted = SextantOpticsProfile.IndexShare(Mathf.Lerp(left, right, t));
                    Assert.InRange(drawn - wanted, -0.015f, 0.015f);
                }
            }
        }

        [Fact]
        public void IndexBeam_IsALittleDarkerAndWarmer()
        {
            Color32 tint = SextantOpticsProfile.IndexTint;
            double red = Linear(tint.r);
            double green = Linear(tint.g);
            double blue = Linear(tint.b);
            Assert.True(red > green && green > blue);
            Assert.InRange(blue, 0.90, 1.0);
            Assert.InRange(0.2126 * red + 0.7152 * green + 0.0722 * blue, 0.90, 0.95);
        }

        // A speck's soft edge ends at this multiple of its radius.
        private const double SoftEdge = 1.5;

        private static bool InSpeck(double x, double y)
        {
            float[,] specks = SextantOpticsProfile.Specks;
            for (int i = 0; i < specks.GetLength(0); i++)
            {
                double dx = x - specks[i, 0];
                double dy = y - specks[i, 1];
                if (Math.Sqrt(dx * dx + dy * dy) < SoftEdge * specks[i, 2])
                    return true;
            }
            return false;
        }

        private static int Alpha(float u)
        {
            return Mathf.RoundToInt(SextantOpticsProfile.IndexShare(u) * 255f);
        }

        private static double Linear(byte srgb)
        {
            return Math.Pow((srgb / 255.0 + 0.055) / 1.055, 2.4);
        }
    }
}
