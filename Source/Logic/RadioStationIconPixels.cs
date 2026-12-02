using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure RGBA pixel rasterizers (white-on-transparent anti-aliased masks) for
    /// distinct map-marker silhouettes so Broadcast (open radio mast + waves) and
    /// Naval CW (diamond telegraph mast) stations are immediately distinguishable
    /// from the ringed golden Elektra-Sonne icon by shape as well as colour.
    /// Zero Unity dependency; unit-tested offline in C# 7.0.
    /// </summary>
    public static class RadioStationIconPixels
    {
        public const int DefaultSize = 64;

        /// <summary>
        /// Builds a white-on-transparent RGBA32 byte buffer (length = size * size * 4)
        /// depicting a lattice broadcast mast with radiating left/right wave arcs
        /// and NO outer navigation ring.
        /// </summary>
        public static byte[] BuildBroadcastTowerRgba(int size)
        {
            int s = size > 8 ? size : DefaultSize;
            byte[] rgba = new byte[s * s * 4];
            float inv = 1f / s;

            for (int py = 0; py < s; py++)
            {
                // Normalized coords in [-1, 1], +y = up (matches Unity Texture2D bottom-to-top)
                float ny = ((py + 0.5f) * inv) * 2f - 1f;
                for (int px = 0; px < s; px++)
                {
                    float nx = ((px + 0.5f) * inv) * 2f - 1f;
                    float alpha = EvaluateBroadcastAlpha(nx, ny);
                    WriteWhitePixel(rgba, (py * s + px) * 4, alpha);
                }
            }
            return rgba;
        }

        /// <summary>
        /// Builds a white-on-transparent RGBA32 byte buffer depicting a naval CW
        /// telegraph diamond frame with vertical mast and central emitter dot.
        /// </summary>
        public static byte[] BuildNavalCwRgba(int size)
        {
            int s = size > 8 ? size : DefaultSize;
            byte[] rgba = new byte[s * s * 4];
            float inv = 1f / s;

            for (int py = 0; py < s; py++)
            {
                float ny = ((py + 0.5f) * inv) * 2f - 1f;
                for (int px = 0; px < s; px++)
                {
                    float nx = ((px + 0.5f) * inv) * 2f - 1f;
                    float alpha = EvaluateNavalCwAlpha(nx, ny);
                    WriteWhitePixel(rgba, (py * s + px) * 4, alpha);
                }
            }
            return rgba;
        }

        private static float EvaluateBroadcastAlpha(float x, float y)
        {
            float d = DistanceToSegment(x, y, 0f, 0.42f, -0.30f, -0.68f);
            d = Math.Min(d, DistanceToSegment(x, y, 0f, 0.42f, 0.30f, -0.68f));
            d = Math.Min(d, DistanceToSegment(x, y, -0.34f, -0.68f, 0.34f, -0.68f));
            d = Math.Min(d, DistanceToSegment(x, y, -0.13f, -0.05f, 0.13f, -0.05f));
            d = Math.Min(d, DistanceToSegment(x, y, -0.22f, -0.38f, 0.22f, -0.38f));

            float alpha = StrokeAlpha(d, 0.055f);
            float tipDist = (float)Math.Sqrt(x * x + (y - 0.46f) * (y - 0.46f));
            alpha = Math.Max(alpha, StrokeAlpha(tipDist, 0.095f));

            // Two symmetric broadcast wave arcs around the top emitter (0, 0.46)
            float arcAlpha = EvaluateWaveArcs(x, y - 0.46f);
            return Math.Max(alpha, arcAlpha);
        }

        private static float EvaluateWaveArcs(float dx, float dy)
        {
            float r = (float)Math.Sqrt(dx * dx + dy * dy);
            float ax = Math.Abs(dx);
            if (r < 0.18f || ax < r * 0.55f)
                return 0f;

            float dInner = Math.Abs(r - 0.30f);
            float dOuter = Math.Abs(r - 0.52f);
            float best = Math.Min(dInner, dOuter);
            return StrokeAlpha(best, 0.048f);
        }

        private static float EvaluateNavalCwAlpha(float x, float y)
        {
            // Crisp rotated diamond border (L1 norm = 0.72)
            float diamond = Math.Abs(x) + Math.Abs(y);
            float dBorder = Math.Abs(diamond - 0.74f) * 0.7071f;
            float alpha = StrokeAlpha(dBorder, 0.055f);

            // Inner vertical antenna + horizontal cross-bar + Morse dot-dash emblem
            float dMast = DistanceToSegment(x, y, 0f, -0.42f, 0f, 0.44f);
            float dBar = DistanceToSegment(x, y, -0.24f, 0.12f, 0.24f, 0.12f);
            float dDash = DistanceToSegment(x, y, -0.20f, -0.20f, 0.20f, -0.20f);
            float d = Math.Min(dMast, Math.Min(dBar, dDash));
            alpha = Math.Max(alpha, StrokeAlpha(d, 0.050f));

            float tip = (float)Math.Sqrt(x * x + (y - 0.44f) * (y - 0.44f));
            return Math.Max(alpha, StrokeAlpha(tip, 0.085f));
        }

        private static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax;
            float aby = by - ay;
            float lenSq = abx * abx + aby * aby;
            float t = lenSq > 1e-6f ? ((px - ax) * abx + (py - ay) * aby) / lenSq : 0f;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            float dx = px - (ax + t * abx);
            float dy = py - (ay + t * aby);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float StrokeAlpha(float distance, float halfWidth)
        {
            const float feather = 0.035f;
            if (distance <= halfWidth)
                return 1f;
            if (distance >= halfWidth + feather)
                return 0f;
            return 1f - (distance - halfWidth) / feather;
        }

        private static void WriteWhitePixel(byte[] rgba, int offset, float alpha)
        {
            byte a;
            if (alpha <= 0f)
                a = 0;
            else if (alpha >= 1f)
                a = 255;
            else
                a = (byte)Math.Round(alpha * 255f);
            rgba[offset] = 255;
            rgba[offset + 1] = 255;
            rgba[offset + 2] = 255;
            rgba[offset + 3] = a;
        }
    }
}
