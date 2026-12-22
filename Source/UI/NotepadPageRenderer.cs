using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// High-resolution (1024x1440) 1939 Kriegsmarine U-boat radio notepad rasterizer.
    /// Composites pre-baked aged parchment forms (Books/morse-notepad/compiled/sheet_*.jpg)
    /// with an anti-aliased vintage typewriter font atlas and hand-drawn 2B graphite Morse marks,
    /// falling back cleanly to a procedural parchment if disk assets are unavailable.
    /// </summary>
    internal sealed class NotepadPageRenderer
    {
        internal const int TexWidth = 1024;
        internal const int TexHeight = 1440;

        private const int LeftMorseX = 112;
        private const int RightMorseX = 972;
        private const int FirstMorseRowY = 342;
        private const int RowStepPx = 64;
        private const int SessionTextX = 150;
        private const int SessionTextY = 250;
        private const int PageNumTextY = 186;
        private const int FooterCountsY = 1254;
        private const int FooterDecodedY = 1318;

        private const int CharAdvancePx = GraphiteAtlasText.CharAdvancePx;

        private static readonly Color32 FallbackPaperBase = new Color32(194, 182, 154, 255);
        private static readonly Color32 FallbackRuleColor = new Color32(114, 118, 112, 255);
        private static readonly Color32 GraphiteDark = new Color32(28, 25, 22, 255);
        private static readonly Color32 GraphiteSoft = new Color32(62, 56, 48, 255);
        private static readonly Color32 RecStampRed = new Color32(154, 34, 28, 255);

        private readonly string compiledAssetDir;
        private readonly Dictionary<string, Color32[]> sheetTemplates = new Dictionary<string, Color32[]>(StringComparer.Ordinal);
        private readonly Color32[] fallbackPaperBuffer;
        private readonly Color32[] workBuffer;
        private readonly GraphiteAtlasText atlas;

        internal NotepadPageRenderer(string assetDir = null)
        {
            compiledAssetDir = assetDir;
            fallbackPaperBuffer = new Color32[TexWidth * TexHeight];
            workBuffer = new Color32[TexWidth * TexHeight];
            BakeFallbackPaper();
            atlas = GraphiteAtlasText.TryLoad(compiledAssetDir);
        }

        internal void RenderPage(
            Texture2D target,
            NotepadPage page,
            int pageOneBased,
            int totalPages,
            bool isRecording,
            string langCode = "en")
        {
            if (target == null)
                return;

            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            Color32[] template = ResolveSheetTemplate(norm);
            Array.Copy(template, workBuffer, workBuffer.Length);

            DrawPageNumber(norm, pageOneBased, totalPages);
            if (page != null)
            {
                DrawSessionHeader(page, isRecording, norm);
                if (page.TelegramCopy != null) DrawTelegramCopy(page, norm);
                else
                {
                    DrawMorseLines(page);
                    DrawFooter(page, isRecording, norm);
                }
            }

            target.SetPixels32(workBuffer);
            target.Apply(true, false);
        }

        private void DrawTelegramCopy(NotepadPage page, string langCode)
        {
            string ink = page.TelegramCopy;
            if(page.TelegramGrouped)
            {
                string[] groups=ink.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                for(int row=0;row*5<groups.Length && row<14;row++)
                {
                    int offset=row*5;
                    string line=string.Join(" ",groups,offset,Math.Min(5,groups.Length-offset));
                    DrawAtlasText(LeftMorseX,FirstMorseRowY+row*RowStepPx-16,line,GraphiteDark,.91f,RightMorseX);
                }
                return;
            }
            for (int row = 0; row * 20 < ink.Length && row < 14; row++)
            {
                int n = Math.Min(20, ink.Length - row * 20);
                var line = new System.Text.StringBuilder(25);
                for (int i = 0; i < n; i++)
                {
                    if (i > 0 && i % 4 == 0) line.Append(' ');
                    line.Append(ink[row * 20 + i]);
                }
                DrawAtlasText(LeftMorseX, FirstMorseRowY + row * RowStepPx - 16,
                    line.ToString(), GraphiteDark, .91f, RightMorseX);
            }
            if (!string.IsNullOrEmpty(page.TelegramMark))
            {
                int dot, dash, df, dec;
                ResolveFooterLayoutX(langCode, out dot, out dash, out df, out dec);
                DrawAtlasText(dec, FooterDecodedY, page.TelegramMark, GraphiteDark, .85f, RightMorseX);
            }
        }

        internal static void ComputeCursorUv(NotepadPage page, out float u, out float v)
        {
            if (page?.TelegramCopy != null)
            {
                int count = Math.Min(279, page.TelegramCopy.Length), idx = count % 20;
                float x = LeftMorseX + (idx + idx / 4) * CharAdvancePx;
                float y = FirstMorseRowY + count / 20 * RowStepPx;
                u = Mathf.Clamp01(x / TexWidth);
                v = Mathf.Clamp01(1f - y / TexHeight);
                return;
            }
            int row = page != null ? page.CursorLineIndex : 0;
            int col = page != null ? page.CursorColumnIndex : 0;
            if (row < 0)
                row = 0;
            if (row >= NotepadPage.MaxLinesPerPage)
                row = NotepadPage.MaxLinesPerPage - 1;
            if (col < 0)
                col = 0;
            if (col > NotepadPage.MaxColsPerLine)
                col = NotepadPage.MaxColsPerLine;

            float cellW = (float)(RightMorseX - LeftMorseX) / NotepadPage.MaxColsPerLine;
            float pxX = LeftMorseX + col * cellW + cellW * 0.45f;
            float pxYFromTop = FirstMorseRowY + row * RowStepPx - 2f;

            u = Mathf.Clamp01(pxX / TexWidth);
            v = Mathf.Clamp01(1f - pxYFromTop / TexHeight);
        }

        private Color32[] ResolveSheetTemplate(string normLang)
        {
            Color32[] cached;
            if (sheetTemplates.TryGetValue(normLang, out cached))
                return cached;

            Color32[] loaded = TryLoadSheetPixels("sheet_" + normLang + ".jpg");
            if (loaded == null && normLang != "en")
                loaded = TryLoadSheetPixels("sheet_en.jpg");

            Color32[] chosen = loaded ?? fallbackPaperBuffer;
            sheetTemplates[normLang] = chosen;
            return chosen;
        }

        private Color32[] TryLoadSheetPixels(string fileName)
        {
            if (string.IsNullOrEmpty(compiledAssetDir))
                return null;

            string path = Path.Combine(compiledAssetDir, fileName);
            if (!File.Exists(path))
                return null;

            Texture2D tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!tmp.LoadImage(File.ReadAllBytes(path)))
                    return null;
                if (tmp.width != TexWidth || tmp.height != TexHeight)
                    return null;
                return tmp.GetPixels32();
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

        private void DrawPageNumber(string normLang, int pageOneBased, int totalPages)
        {
            string frac = pageOneBased.ToString(CultureInfo.InvariantCulture)
                + "/" + totalPages.ToString(CultureInfo.InvariantCulture);
            int x = ResolvePageNumX(normLang);
            DrawAtlasText(x, PageNumTextY, frac, GraphiteDark, 0.88f, 972);
        }

        private void DrawSessionHeader(NotepadPage page, bool isRecording, string normLang)
        {
            if (!string.IsNullOrEmpty(page.HeaderLine))
                DrawAtlasText(SessionTextX, SessionTextY, page.HeaderLine.ToUpperInvariant(), GraphiteDark, 0.86f, 800);

            if (!isRecording)
                return;

            string recTag = ResolveRecTag(normLang);
            int textW = recTag.Length * CharAdvancePx;
            int textX = 966 - textW;
            DrawGraphiteDisc(textX - 18, SessionTextY + 22, 8.5f, RecStampRed, 0.88f);
            DrawAtlasText(textX, SessionTextY, recTag, RecStampRed, 0.90f, 976);
        }

        private static int ResolvePageNumX(string normLang)
        {
            if (normLang == "ru")
                return 842;
            if (normLang == "de")
                return 830;
            return 834;
        }

        private static string ResolveRecTag(string normLang)
        {
            if (normLang == "ru")
                return "\u0417\u0410\u041F";
            if (normLang == "de")
                return "AUFN";
            return "REC";
        }

        private void DrawMorseLines(NotepadPage page)
        {
            IReadOnlyList<string> lines = page.Lines;
            float cellW = (float)(RightMorseX - LeftMorseX) / NotepadPage.MaxColsPerLine;

            for (int r = 0; r < lines.Count && r < NotepadPage.MaxLinesPerPage; r++)
            {
                string rowText = lines[r];
                int baseY = FirstMorseRowY + r * RowStepPx - 2;

                for (int c = 0; c < rowText.Length && c < NotepadPage.MaxColsPerLine; c++)
                {
                    char sym = rowText[c];
                    if (sym == ' ')
                        continue;

                    int cx = LeftMorseX + (int)(c * cellW + cellW * 0.5f);
                    int seed = r * 97 + c * 31;
                    int jitterY = (seed % 5) - 2;
                    DrawMorseGlyph(sym, cx, baseY + jitterY, seed);
                }
            }
        }

        private void DrawMorseGlyph(char sym, int cx, int cy, int seed)
        {
            if (sym == '.')
            {
                DrawGraphiteDisc(cx, cy, 8.2f, GraphiteDark, 0.92f);
                return;
            }
            if (sym == '-')
            {
                float slant = ((seed % 3) - 1) * 0.9f;
                DrawGraphiteStroke(cx - 12, cy - slant, cx + 12, cy + slant, 3.8f, GraphiteDark, 0.90f);
                return;
            }
            if (sym == '=')
            {
                DrawGraphiteStroke(cx - 14, cy - 1f, cx + 14, cy - 1f, 4.6f, GraphiteDark, 0.94f);
                DrawGraphiteStroke(cx - 13, cy + 5.5f, cx + 13, cy + 5.5f, 1.5f, GraphiteSoft, 0.65f);
                return;
            }
            if (sym == '/')
            {
                DrawGraphiteStroke(cx - 6, cy + 12, cx + 6, cy - 12, 2.2f, GraphiteSoft, 0.80f);
            }
        }

        private void DrawFooter(NotepadPage page, bool isRecording, string normLang)
        {
            int dotX, dashX, dfX, decX;
            ResolveFooterLayoutX(normLang, out dotX, out dashX, out dfX, out decX);

            DrawAtlasText(dotX, FooterCountsY, page.DotCount.ToString(CultureInfo.InvariantCulture), GraphiteDark, 0.90f, dashX - 24);
            DrawAtlasText(dashX, FooterCountsY, page.DashCount.ToString(CultureInfo.InvariantCulture), GraphiteDark, 0.90f, dfX - 24);
            string dfText = page.LongDashCount > 0 ? page.LongDashCount.ToString(CultureInfo.InvariantCulture) : "-";
            DrawAtlasText(dfX, FooterCountsY, dfText, GraphiteDark, 0.86f, 968);

            if (!string.IsNullOrEmpty(page.DecodedHint))
            {
                DrawAtlasText(decX, FooterDecodedY, page.DecodedHint.ToUpperInvariant(), GraphiteDark, 0.90f, 968);
                return;
            }

            if (isRecording)
            {
                string listening = ResolveListeningText(normLang, page.HeaderLine?.EndsWith(" QTC", StringComparison.Ordinal) == true);
                DrawAtlasText(decX, FooterDecodedY, listening, GraphiteSoft, 0.78f, 968);
            }
        }

        private static void ResolveFooterLayoutX(string normLang, out int dotX, out int dashX, out int dfX, out int decX)
        {
            if (normLang == "ru")
            {
                dotX = 170; dashX = 434; dfX = 738; decX = 274;
                return;
            }
            if (normLang == "de")
            {
                dotX = 176; dashX = 472; dfX = 754; decX = 222;
                return;
            }
            dotX = 148; dashX = 454; dfX = 738; decX = 210;
        }

        private static string ResolveListeningText(string normLang, bool telegram)
        {
            if (telegram)
            {
                if (normLang == "ru") return "\u041F\u0420\u0418\u0401\u041C \u041C\u041E\u0420\u0417\u0415 / QTC...";
                if (normLang == "de") return "EMPFANG CW / QTC...";
                return "LISTENING CW / QTC...";
            }
            if (normLang == "ru")
                return "\u041F\u0420\u0418\u0401\u041C \u041C\u041E\u0420\u0417\u0415 / SONNE...";
            if (normLang == "de")
                return "EMPFANG CW / SONNE...";
            return "LISTENING CW / SONNE...";
        }

        private void DrawAtlasText(int startX, int topY, string text, Color32 color, float opacity, int maxRightX)
        {
            atlas?.DrawText(workBuffer, TexWidth, TexHeight, startX, topY, text, color, opacity, maxRightX);
        }

        private void DrawGraphiteDisc(float cx, float cy, float radius, Color32 color, float maxOpacity)
        {
            int minX = Math.Max(0, (int)Math.Floor(cx - radius - 2f));
            int maxX = Math.Min(TexWidth - 1, (int)Math.Ceiling(cx + radius + 2f));
            int minY = Math.Max(0, (int)Math.Floor(cy - radius - 2f));
            int maxY = Math.Min(TexHeight - 1, (int)Math.Ceiling(cy + radius + 2f));

            for (int y = minY; y <= maxY; y++)
            {
                int rowOff = (TexHeight - 1 - y) * TexWidth;
                float dy = (y - cy) * 1.06f;
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - cx;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist >= radius + 1.4f)
                        continue;

                    float edge = Clamp01((radius + 1.4f - dist) / 2.2f);
                    float tooth = 0.74f + (((x * 73 ^ y * 29) & 15) / 15f) * 0.26f;
                    BlendPixelAtIndex(rowOff + x, color, edge * maxOpacity * tooth);
                }
            }
        }

        private void DrawGraphiteStroke(float x0, float y0, float x1, float y1, float halfWidth, Color32 color, float maxOpacity)
        {
            float pad = halfWidth + 2f;
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - pad));
            int maxX = Math.Min(TexWidth - 1, (int)Math.Ceiling(Math.Max(x0, x1) + pad));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - pad));
            int maxY = Math.Min(TexHeight - 1, (int)Math.Ceiling(Math.Max(y0, y1) + pad));

            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSq = vx * vx + vy * vy;
            if (lenSq < 0.001f)
            {
                DrawGraphiteDisc(x0, y0, halfWidth, color, maxOpacity);
                return;
            }

            for (int y = minY; y <= maxY; y++)
            {
                int rowOff = (TexHeight - 1 - y) * TexWidth;
                for (int x = minX; x <= maxX; x++)
                {
                    float proj = Clamp01(((x - x0) * vx + (y - y0) * vy) / lenSq);
                    float px = x0 + proj * vx;
                    float py = y0 + proj * vy;
                    float dx = x - px;
                    float dy = y - py;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist >= halfWidth + 1.3f)
                        continue;

                    float edge = Clamp01((halfWidth + 1.3f - dist) / 2.0f);
                    float tooth = 0.76f + (((x * 53 ^ y * 19) & 15) / 15f) * 0.24f;
                    BlendPixelAtIndex(rowOff + x, color, edge * maxOpacity * tooth);
                }
            }
        }

        private void BlendPixelAtIndex(int idx, Color32 src, float alpha)
        {
            GraphiteAtlasText.Blend(workBuffer, idx, src, alpha);
        }

        private void BakeFallbackPaper()
        {
            for (int y = 0; y < TexHeight; y++)
            {
                int rowOff = y * TexWidth;
                for (int x = 0; x < TexWidth; x++)
                {
                    int grain = (((x * 73856093) ^ (y * 19349663)) & 15) - 8;
                    fallbackPaperBuffer[rowOff + x] = new Color32(
                        ClampByte(FallbackPaperBase.r + grain),
                        ClampByte(FallbackPaperBase.g + grain),
                        ClampByte(FallbackPaperBase.b + grain),
                        255);
                }
            }

            for (int r = 0; r < NotepadPage.MaxLinesPerPage; r++)
            {
                int lineY = FirstMorseRowY + r * RowStepPx + 20;
                int rowOff = (TexHeight - 1 - lineY) * TexWidth;
                for (int x = 40; x < TexWidth - 40; x++)
                    fallbackPaperBuffer[rowOff + x] = FallbackRuleColor;
            }
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f)
                return 0f;
            if (value >= 1f)
                return 1f;
            return value;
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
