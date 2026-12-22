using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The operator's handwriting (Books/morse-notepad/compiled/font_atlas.png, 16x8 cells of 32x48,
    /// the same hand as on the Enigma cipher form) blitted as soft graphite onto a raw Color32 canvas. Shared by the radio notepad and the
    /// observation logbook. Degree and minute signs are not in the atlas and are drawn as pencil
    /// marks so angles can be written as on paper.
    /// </summary>
    internal sealed class GraphiteAtlasText
    {
        internal const int CellW = 32;
        internal const int CellH = 48;
        internal const int CharAdvancePx = 22;
        internal const string FontAtlasFileName = "font_atlas.png";

        private const int AtlasCols = 16;
        private const int AtlasRows = 8;
        private const int DegreeAdvancePx = 13;
        private const int MinuteAdvancePx = 9;
        private const string AtlasCharset =
            " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
            + "АБВГДЕЁЖЗИЙКЛМНОП"
            + "РСТУФХЦЧШЩЪЫЬЭЮЯ"
            + "ÄÖÜ:.-/()+=,·!?";

        private static readonly Dictionary<char, int> AtlasLookup = BuildAtlasLookup();

        private readonly byte[] atlasAlpha;
        private readonly int atlasWidth;
        private readonly int atlasHeight;

        private GraphiteAtlasText(byte[] alpha, int width, int height)
        {
            atlasAlpha = alpha;
            atlasWidth = width;
            atlasHeight = height;
        }

        /// <summary>Loads the atlas from a folder; null when the file is missing or malformed.</summary>
        internal static GraphiteAtlasText TryLoad(string assetDir)
        {
            if (string.IsNullOrEmpty(assetDir))
                return null;
            string path = Path.Combine(assetDir, FontAtlasFileName);
            if (!File.Exists(path))
                return null;

            Texture2D tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!tmp.LoadImage(File.ReadAllBytes(path)))
                    return null;
                if (tmp.width != AtlasCols * CellW || tmp.height != AtlasRows * CellH)
                    return null;
                Color32[] pixels = tmp.GetPixels32();
                byte[] alpha = new byte[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                    alpha[i] = pixels[i].a;
                return new GraphiteAtlasText(alpha, tmp.width, tmp.height);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                Object.Destroy(tmp);
            }
        }

        /// <summary>Pixel width that <see cref="DrawText"/> advances for this text.</summary>
        internal static int MeasureText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return 0;
            int w = 0;
            for (int i = 0; i < text.Length; i++)
                w += Advance(text[i]);
            return w;
        }

        /// <summary>
        /// Draws text with its cell top at <paramref name="topY"/> (y from the canvas top)
        /// on a canvas whose rows run bottom-up, as Texture2D.GetPixels32 returns them.
        /// Characters past <paramref name="maxRightX"/> are clipped; unknown characters leave a gap.
        /// </summary>
        internal void DrawText(Color32[] canvas, int width, int height,
            int startX, int topY, string text, Color32 color, float opacity, int maxRightX)
        {
            if (string.IsNullOrEmpty(text) || canvas == null)
                return;

            int x = startX;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                int adv = Advance(ch);
                if (x + adv > maxRightX)
                    break;
                if (ch == '°')
                {
                    DrawRing(canvas, width, height, x + 6f, topY + 13f, 4.2f, color, opacity);
                }
                else if (ch == '′' || ch == '\'')
                {
                    DrawStroke(canvas, width, height, x + 6f, topY + 8f, x + 3f, topY + 19f, 1.5f, color, opacity);
                }
                else
                {
                    int glyphIdx;
                    if (AtlasLookup.TryGetValue(char.ToUpperInvariant(ch), out glyphIdx))
                        BlitGlyph(canvas, width, height, x, topY, glyphIdx, color, opacity);
                }
                x += adv;
            }
        }

        internal static void Blend(Color32[] canvas, int idx, Color32 src, float alpha)
        {
            if (alpha <= 0.002f)
                return;
            if (alpha > 1f)
                alpha = 1f;
            Color32 dst = canvas[idx];
            float inv = 1f - alpha;
            canvas[idx] = new Color32(
                ClampByte(dst.r * inv + src.r * alpha),
                ClampByte(dst.g * inv + src.g * alpha),
                ClampByte(dst.b * inv + src.b * alpha),
                255);
        }

        private static int Advance(char ch)
        {
            if (ch == '°')
                return DegreeAdvancePx;
            if (ch == '′' || ch == '\'')
                return MinuteAdvancePx;
            return CharAdvancePx;
        }

        private void BlitGlyph(Color32[] canvas, int width, int height,
            int destX, int destTopY, int glyphIdx, Color32 color, float opacity)
        {
            int col = glyphIdx % AtlasCols;
            int row = glyphIdx / AtlasCols;
            int srcX0 = col * CellW;
            int srcTopY0 = row * CellH;

            for (int gy = 0; gy < CellH; gy++)
            {
                int dy = destTopY + gy;
                if (dy < 0 || dy >= height)
                    continue;
                int srcTexY = atlasHeight - 1 - (srcTopY0 + gy);
                int srcRowOff = srcTexY * atlasWidth + srcX0;
                int dstRowOff = (height - 1 - dy) * width;

                for (int gx = 0; gx < CellW; gx++)
                {
                    byte a = atlasAlpha[srcRowOff + gx];
                    if (a == 0)
                        continue;
                    int dx = destX + gx;
                    if (dx < 0 || dx >= width)
                        continue;

                    // Subtle paper-fiber modulation makes written characters look inked into rag paper
                    float grain = 0.88f + (((dx * 37 ^ dy * 17) & 7) / 7f) * 0.12f;
                    Blend(canvas, dstRowOff + dx, color, (a / 255f) * opacity * grain);
                }
            }
        }

        private static void DrawRing(Color32[] canvas, int width, int height,
            float cx, float cy, float radius, Color32 color, float opacity)
        {
            int minX = Math.Max(0, (int)(cx - radius - 3f));
            int maxX = Math.Min(width - 1, (int)(cx + radius + 3f));
            int minY = Math.Max(0, (int)(cy - radius - 3f));
            int maxY = Math.Min(height - 1, (int)(cy + radius + 3f));
            for (int y = minY; y <= maxY; y++)
            {
                int rowOff = (height - 1 - y) * width;
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float d = Math.Abs((float)Math.Sqrt(dx * dx + dy * dy) - radius);
                    if (d < 1.9f)
                        Blend(canvas, rowOff + x, color, (1.9f - d) / 1.9f * opacity);
                }
            }
        }

        private static void DrawStroke(Color32[] canvas, int width, int height,
            float x0, float y0, float x1, float y1, float halfWidth, Color32 color, float opacity)
        {
            float pad = halfWidth + 2f;
            int minX = Math.Max(0, (int)(Math.Min(x0, x1) - pad));
            int maxX = Math.Min(width - 1, (int)(Math.Max(x0, x1) + pad));
            int minY = Math.Max(0, (int)(Math.Min(y0, y1) - pad));
            int maxY = Math.Min(height - 1, (int)(Math.Max(y0, y1) + pad));
            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSq = vx * vx + vy * vy;
            for (int y = minY; y <= maxY; y++)
            {
                int rowOff = (height - 1 - y) * width;
                for (int x = minX; x <= maxX; x++)
                {
                    float t = Math.Max(0f, Math.Min(1f, ((x - x0) * vx + (y - y0) * vy) / lenSq));
                    float dx = x - (x0 + t * vx);
                    float dy = y - (y0 + t * vy);
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d < halfWidth + 1.2f)
                        Blend(canvas, rowOff + x, color, Math.Min(1f, (halfWidth + 1.2f - d) / 1.6f) * opacity);
                }
            }
        }

        private static Dictionary<char, int> BuildAtlasLookup()
        {
            var map = new Dictionary<char, int>(AtlasCharset.Length);
            for (int i = 0; i < AtlasCharset.Length; i++)
            {
                char ch = AtlasCharset[i];
                if (!map.ContainsKey(ch))
                    map[ch] = i;
            }
            return map;
        }

        private static byte ClampByte(float value)
        {
            if (value <= 0f)
                return 0;
            if (value >= 255f)
                return 255;
            return (byte)value;
        }
    }
}
