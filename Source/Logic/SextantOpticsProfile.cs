using System;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The optics between the two PIP pictures and the eye, as pure functions:
    /// the fade between the halves (uv of the render targets) and the grime on
    /// the glass (x, y in -1..1 over the whole ocular, y up).
    /// </summary>
    public static class SextantOpticsProfile
    {
        /// <summary>
        /// The edge of the silvering on the horizon glass stands far inside the
        /// eye's near point. It is no sharp cut: from here to
        /// <see cref="HorizonEnd"/>, 4 % of the diameter to each side of the
        /// middle, the direct and the reflected picture fade into each other.
        /// </summary>
        public const float IndexStart = 0.46f;

        /// <summary>From here on the index picture stands alone.</summary>
        public const float HorizonEnd = 0.54f;

        /// <summary>Vertex columns of the index picture: nine across the fade,
        /// the last one at the rim.</summary>
        public const int IndexColumns = 10;

        /// <summary>What the index beam's two mirrors leave of the light (sRGB):
        /// about 96 % of the red, 93 % of the green, 90 % of the blue.</summary>
        public static readonly Color32 IndexTint = new Color32(250, 247, 244, 255);

        public const int GrimeTextureSize = 256;

        // Share of the light the film keeps back: wiped clean and at its worst.
        private const float FilmMin = 0.01f;
        private const float FilmMax = 0.08f;

        // Specks: x, y, radius, absorption. They lie on the glass right before
        // the eye, so they are soft discs. None near the middle or on a hairline.
        internal static readonly float[,] Specks =
        {
            { -0.47f, 0.36f, 0.034f, 0.11f },
            { 0.31f, 0.55f, 0.024f, 0.09f },
            { 0.58f, -0.24f, 0.040f, 0.08f },
            { -0.22f, -0.52f, 0.028f, 0.12f },
            { -0.66f, -0.17f, 0.024f, 0.09f },
            { 0.45f, 0.20f, 0.022f, 0.08f },
            { 0.17f, -0.71f, 0.030f, 0.07f }
        };

        /// <summary>uv of one vertex column of the index picture.</summary>
        public static float IndexColumn(int index)
        {
            return index < IndexColumns - 1
                ? IndexStart + (HorizonEnd - IndexStart) * index / (IndexColumns - 2)
                : 1f;
        }

        /// <summary>Weight of the index picture at this uv. It is drawn over the
        /// horizon picture, which keeps the rest.</summary>
        public static float IndexShare(float u)
        {
            return Smooth(IndexStart, HorizonEnd, u);
        }

        /// <summary>
        /// The grime texture. Real dirt on glass only takes light away, so the
        /// pixels are black and all of the grime is in alpha: it shows against a
        /// bright sky and disappears in the dark.
        /// </summary>
        public static Color32[] GrimePixels()
        {
            var pixels = new Color32[GrimeTextureSize * GrimeTextureSize];
            for (int y = 0; y < GrimeTextureSize; y++)
            {
                for (int x = 0; x < GrimeTextureSize; x++)
                {
                    float absorption = GrimeAbsorption(
                        (x + 0.5f) / GrimeTextureSize * 2f - 1f,
                        (y + 0.5f) / GrimeTextureSize * 2f - 1f);
                    pixels[y * GrimeTextureSize + x] =
                        new Color32(0, 0, 0, (byte)Mathf.RoundToInt(absorption * 255f));
                }
            }
            return pixels;
        }

        /// <summary>Share of the light the glass keeps back at one point.</summary>
        public static float GrimeAbsorption(float x, float y)
        {
            // Broad unevenness and the streaks of the last wipe across it.
            float along = x * 0.81f + y * 0.58f;
            float across = y * 0.81f - x * 0.58f;
            float smear = 0.6f * Noise(x * 2f, y * 2f, 11)
                + 0.4f * Noise(along * 2f, across * 5.5f, 12);
            float clear = 1f - Mathf.Lerp(FilmMin, FilmMax, Smooth(0.2f, 0.8f, smear));
            for (int i = 0; i < Specks.GetLength(0); i++)
            {
                float dx = x - Specks[i, 0];
                float dy = y - Specks[i, 1];
                float distance = Mathf.Sqrt(dx * dx + dy * dy) / Specks[i, 2];
                clear *= 1f - Specks[i, 3] * (1f - Smooth(0.5f, 1.5f, distance));
            }
            return 1f - clear;
        }

        // Smooth noise in 0..1 with one hash value per lattice point.
        private static float Noise(float x, float y, int seed)
        {
            int column = (int)Math.Floor(x);
            int row = (int)Math.Floor(y);
            float u = Smooth(0f, 1f, x - column);
            float lower = Mathf.Lerp(Hash01(column, row, seed), Hash01(column + 1, row, seed), u);
            float upper = Mathf.Lerp(Hash01(column, row + 1, seed), Hash01(column + 1, row + 1, seed), u);
            return Mathf.Lerp(lower, upper, Smooth(0f, 1f, y - row));
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                n = (n ^ (n >> 13)) * 1274126177u;
                n ^= n >> 16;
                return (n & 0x00ffffff) / 16777215f;
            }
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = (x - a) / (b - a);
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }
    }
}
