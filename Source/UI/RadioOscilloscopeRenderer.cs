using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure-C# RGBA32 rasterizer for the T3PLLa38 debug oscilloscope screen.
    /// Produces a dark navy coordinate grid with solid major lines (+20/+10/0/-10/-20 dBm),
    /// dashed intermediate horizontal lines (+/-15, +/-5), vertical division lines,
    /// and a smooth anti-aliased glowing cyan-blue waveform trace.
    ///
    /// Zero UnityEngine dependencies and zero per-frame allocations: the static
    /// grid backdrop is baked once and copied into the working RGBA byte buffer
    /// before rasterizing the live curve.
    /// </summary>
    public sealed class RadioOscilloscopeRenderer
    {
        public const int DefaultWidth = 512;
        public const int DefaultHeight = 256;

        public const int VerticalDivisions = 10;
        public const int HorizontalMajorDivisions = 4; // +20, +10, 0, -10, -20
        public const float VerticalMarginFraction = 0.09f; // matches top/bottom breathing room

        // Palette matched to the dark-navy oscilloscope reference
        private const byte BgR = 6;
        private const byte BgG = 17;
        private const byte BgB = 29;

        private const byte AxisR = 38;
        private const byte AxisG = 72;
        private const byte AxisB = 104;

        private const byte MajorGridR = 23;
        private const byte MajorGridG = 48;
        private const byte MajorGridB = 73;

        private const byte ZeroLineR = 32;
        private const byte ZeroLineG = 64;
        private const byte ZeroLineB = 96;

        private const byte DashGridR = 19;
        private const byte DashGridG = 41;
        private const byte DashGridB = 64;

        private const float TraceCoreR = 116f;
        private const float TraceCoreG = 198f;
        private const float TraceCoreB = 244f;

        private const float TraceGlowR = 46f;
        private const float TraceGlowG = 132f;
        private const float TraceGlowB = 196f;

        private const float CoreHalfWidthPx = 1.15f;
        private const float GlowRadiusPx = 3.4f;
        private const int DashOnPx = 6;
        private const int DashPeriodPx = 11;

        private readonly int width;
        private readonly int height;
        private readonly byte[] gridBackdrop;
        private readonly byte[] frameBuffer;
        private readonly float[] columnMin;
        private readonly float[] columnMax;
        private readonly float[] columnMid;

        public int Width { get { return width; } }
        public int Height { get { return height; } }

        /// <summary>Working RGBA32 pixel buffer (bottom-to-top row order for Unity Texture2D).</summary>
        public byte[] FrameBuffer { get { return frameBuffer; } }

        public RadioOscilloscopeRenderer(int width = DefaultWidth, int height = DefaultHeight)
        {
            this.width = Math.Max(64, width);
            this.height = Math.Max(64, height);
            int byteCount = this.width * this.height * 4;
            gridBackdrop = new byte[byteCount];
            frameBuffer = new byte[byteCount];
            columnMin = new float[this.width];
            columnMax = new float[this.width];
            columnMid = new float[this.width];
            BakeGridBackdrop();
            Array.Copy(gridBackdrop, frameBuffer, byteCount);
        }

        /// <summary>
        /// Normalized vertical screen fraction [0..1] (0 = bottom, 1 = top) for a
        /// bipolar signal value in [-1..+1] (-20 dBm .. +20 dBm).
        /// </summary>
        public static float ValueToNormalizedY(float normalizedValue)
        {
            float clamped = normalizedValue;
            if (float.IsNaN(clamped) || float.IsInfinity(clamped))
                clamped = 0f;
            else if (clamped > 1.15f)
                clamped = 1.15f;
            else if (clamped < -1.15f)
                clamped = -1.15f;

            float span = 1.0f - 2.0f * VerticalMarginFraction;
            return 0.5f + clamped * (span * 0.5f);
        }

        /// <summary>
        /// Rasterizes a live waveform window into <see cref="FrameBuffer"/>.
        /// <paramref name="verticalGain"/> scales the input samples so ±1.0 maps to ±20 dBm.
        /// </summary>
        public void RenderWaveform(float[] samples, int startIndex, int sampleCount, float verticalGain)
        {
            Array.Copy(gridBackdrop, frameBuffer, gridBackdrop.Length);

            if (samples == null || sampleCount <= 1 || startIndex < 0 || startIndex + sampleCount > samples.Length)
            {
                DrawFlatZeroLine();
                return;
            }

            float gain = float.IsNaN(verticalGain) || float.IsInfinity(verticalGain) || verticalGain <= 0f
                ? 1f
                : verticalGain;

            int plotLeft = 1;
            int plotWidth = width - plotLeft;
            if (plotWidth < 2)
                return;

            // Smooth waveform mode when sample count is near screen width;
            // min/max envelope + midpoint when heavily decimated (long timebase).
            if (sampleCount <= plotWidth * 2)
            {
                RenderInterpolatedCurve(samples, startIndex, sampleCount, gain, plotLeft, plotWidth);
            }
            else
            {
                RenderDecimatedEnvelope(samples, startIndex, sampleCount, gain, plotLeft, plotWidth);
            }
        }

        private void DrawFlatZeroLine()
        {
            float cy = ValueToNormalizedY(0f) * (height - 1);
            DrawAntiAliasedSegment(1f, cy, width - 1f, cy);
        }

        private void RenderInterpolatedCurve(
            float[] samples, int startIndex, int sampleCount, float gain, int plotLeft, int plotWidth)
        {
            float xScale = (float)(plotWidth - 1) / (sampleCount - 1);
            float prevX = plotLeft;
            float prevY = SampleToPixelY(samples[startIndex] * gain);

            for (int i = 1; i < sampleCount; i++)
            {
                float x = plotLeft + i * xScale;
                float y = SampleToPixelY(samples[startIndex + i] * gain);
                DrawAntiAliasedSegment(prevX, prevY, x, y);
                prevX = x;
                prevY = y;
            }
        }

        private void RenderDecimatedEnvelope(
            float[] samples, int startIndex, int sampleCount, float gain, int plotLeft, int plotWidth)
        {
            double samplesPerCol = (double)sampleCount / plotWidth;
            for (int col = 0; col < plotWidth; col++)
            {
                int s0 = startIndex + (int)(col * samplesPerCol);
                int s1 = startIndex + (int)((col + 1) * samplesPerCol);
                if (s1 <= s0)
                    s1 = s0 + 1;
                if (s1 > startIndex + sampleCount)
                    s1 = startIndex + sampleCount;

                float lo = float.MaxValue;
                float hi = float.MinValue;
                for (int s = s0; s < s1; s++)
                {
                    float v = samples[s] * gain;
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                }

                columnMin[col] = SampleToPixelY(lo);
                columnMax[col] = SampleToPixelY(hi);
                columnMid[col] = 0.5f * (columnMin[col] + columnMax[col]);
            }

            for (int col = 0; col < plotWidth; col++)
            {
                float x = plotLeft + col;
                float yLo = columnMin[col];
                float yHi = columnMax[col];
                if (Math.Abs(yHi - yLo) > 0.5f)
                    DrawAntiAliasedSegment(x, yLo, x, yHi);
                if (col > 0)
                    DrawAntiAliasedSegment(x - 1f, columnMid[col - 1], x, columnMid[col]);
            }
        }

        private float SampleToPixelY(float scaledSample)
        {
            return ValueToNormalizedY(scaledSample) * (height - 1);
        }

        private void DrawAntiAliasedSegment(float x0, float y0, float x1, float y1)
        {
            int pad = (int)Math.Ceiling(GlowRadiusPx) + 1;
            int minX = Math.Max(1, (int)Math.Floor(Math.Min(x0, x1)) - pad);
            int maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, x1)) + pad);
            int minY = Math.Max(1, (int)Math.Floor(Math.Min(y0, y1)) - pad);
            int maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, y1)) + pad);

            float dx = x1 - x0;
            float dy = y1 - y0;
            float lenSq = dx * dx + dy * dy;
            float invLenSq = lenSq > 1e-6f ? 1f / lenSq : 0f;

            for (int py = minY; py <= maxY; py++)
            {
                int rowOffset = py * width * 4;
                for (int px = minX; px <= maxX; px++)
                {
                    float dist = PointToSegmentDistance(px, py, x0, y0, dx, dy, invLenSq);
                    if (dist >= GlowRadiusPx)
                        continue;

                    BlendTracePixel(rowOffset + px * 4, dist);
                }
            }
        }

        private static float PointToSegmentDistance(
            float px, float py, float x0, float y0, float dx, float dy, float invLenSq)
        {
            float t = invLenSq > 0f ? ((px - x0) * dx + (py - y0) * dy) * invLenSq : 0f;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            float cx = x0 + t * dx;
            float cy = y0 + t * dy;
            float ex = px - cx;
            float ey = py - cy;
            return (float)Math.Sqrt(ex * ex + ey * ey);
        }

        private void BlendTracePixel(int offset, float dist)
        {
            // Core anti-aliased stroke + soft phosphor glow falloff
            float coreAlpha = 0f;
            if (dist <= CoreHalfWidthPx + 1f)
            {
                coreAlpha = Clamp01(1f - (dist - CoreHalfWidthPx));
                coreAlpha = coreAlpha * coreAlpha * (3f - 2f * coreAlpha);
            }

            float glowNorm = 1f - dist / GlowRadiusPx;
            float glowAlpha = glowNorm * glowNorm * 0.42f;

            float bgR = gridBackdrop[offset];
            float bgG = gridBackdrop[offset + 1];
            float bgB = gridBackdrop[offset + 2];

            // Max-composite against the static backdrop so overlapping segment
            // joints never double-brighten and the phosphor glow stays uniform.
            float outR = bgR + TraceGlowR * glowAlpha;
            float outG = bgG + TraceGlowG * glowAlpha;
            float outB = bgB + TraceGlowB * glowAlpha;

            if (coreAlpha > 0f)
            {
                outR = Math.Max(outR, bgR + (TraceCoreR - bgR) * coreAlpha);
                outG = Math.Max(outG, bgG + (TraceCoreG - bgG) * coreAlpha);
                outB = Math.Max(outB, bgB + (TraceCoreB - bgB) * coreAlpha);
            }

            byte r = ClampByte(outR);
            byte g = ClampByte(outG);
            byte b = ClampByte(outB);
            if (r > frameBuffer[offset]) frameBuffer[offset] = r;
            if (g > frameBuffer[offset + 1]) frameBuffer[offset + 1] = g;
            if (b > frameBuffer[offset + 2]) frameBuffer[offset + 2] = b;
            frameBuffer[offset + 3] = 255;
        }

        private void BakeGridBackdrop()
        {
            for (int i = 0; i < gridBackdrop.Length; i += 4)
            {
                gridBackdrop[i] = BgR;
                gridBackdrop[i + 1] = BgG;
                gridBackdrop[i + 2] = BgB;
                gridBackdrop[i + 3] = 255;
            }

            // Vertical solid grid lines
            for (int col = 1; col < VerticalDivisions; col++)
            {
                int x = (int)Math.Round((double)col * (width - 1) / VerticalDivisions);
                DrawVerticalLine(x, MajorGridR, MajorGridG, MajorGridB);
            }

            // Horizontal dashed intermediate lines (+15, +5, -5, -15 dBm)
            float[] halfLevels = { 0.75f, 0.25f, -0.25f, -0.75f };
            for (int i = 0; i < halfLevels.Length; i++)
            {
                int y = (int)Math.Round(ValueToNormalizedY(halfLevels[i]) * (height - 1));
                DrawHorizontalLine(y, DashGridR, DashGridG, DashGridB, true);
            }

            // Horizontal solid major lines (+20, +10, 0, -10, -20 dBm)
            float[] majorLevels = { 1.0f, 0.5f, 0.0f, -0.5f, -1.0f };
            for (int i = 0; i < majorLevels.Length; i++)
            {
                int y = (int)Math.Round(ValueToNormalizedY(majorLevels[i]) * (height - 1));
                bool isZero = Math.Abs(majorLevels[i]) < 0.01f;
                DrawHorizontalLine(
                    y,
                    isZero ? ZeroLineR : MajorGridR,
                    isZero ? ZeroLineG : MajorGridG,
                    isZero ? ZeroLineB : MajorGridB,
                    false);
            }

            // Left Y-axis and bottom X-axis borders (matches reference image)
            DrawVerticalLine(0, AxisR, AxisG, AxisB);
            DrawHorizontalLine(0, AxisR, AxisG, AxisB, false);
        }

        private void DrawVerticalLine(int x, byte r, byte g, byte b)
        {
            if (x < 0 || x >= width)
                return;
            for (int y = 0; y < height; y++)
                SetBackdropPixel(x, y, r, g, b);
        }

        private void DrawHorizontalLine(int y, byte r, byte g, byte b, bool dashed)
        {
            if (y < 0 || y >= height)
                return;
            for (int x = 0; x < width; x++)
            {
                if (dashed && (x % DashPeriodPx) >= DashOnPx)
                    continue;
                SetBackdropPixel(x, y, r, g, b);
            }
        }

        private void SetBackdropPixel(int x, int y, byte r, byte g, byte b)
        {
            int idx = (y * width + x) * 4;
            gridBackdrop[idx] = r;
            gridBackdrop[idx + 1] = g;
            gridBackdrop[idx + 2] = b;
            gridBackdrop[idx + 3] = 255;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)(v + 0.5f);
        }
    }
}
