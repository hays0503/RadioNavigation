using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    internal struct BookTocEntry
    {
        public string ChapterId;
        public string Label;
        public int TargetSpread;
        public float UMin;
        public float VMin;
        public float UMax;
        public float VMax;

        internal bool ContainsUv(float u, float v)
        {
            return u >= UMin && u <= UMax && v >= VMin && v <= VMax;
        }
    }


    internal sealed class BookMetadata
    {
        public string BookId;
        public string Language;
        public string Title;
        public int PageCount;
        public int SpreadCount;
        public int TocPageIndex;
        public readonly List<BookTocEntry> TocEntries = new List<BookTocEntry>();

        internal int FindTocEntryAtUv(int pageIndex, float u, float v)
        {
            if (pageIndex != TocPageIndex)
                return -1;
            for (int i = 0; i < TocEntries.Count; i++)
            {
                if (TocEntries[i].ContainsUv(u, v))
                    return i;
            }
            return -1;
        }
    }


    /// <summary>
    /// Self-contained parser for compiled Books/&lt;id&gt;/compiled/&lt;lang&gt;/meta.json
    /// supporting objects, arrays, strings, and numbers without external JSON deps.
    /// </summary>
    internal static class BookMetadataParser
    {
        internal static BookMetadata Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;

            int pos = 0;
            if (!(ParseValue(json, ref pos) is Dictionary<string, object> root))
                return null;

            BookMetadata meta = new BookMetadata
            {
                BookId = ReadString(root, "bookId"),
                Language = ReadString(root, "language"),
                Title = ReadString(root, "title"),
                PageCount = ReadInt(root, "pageCount", 2),
                SpreadCount = ReadInt(root, "spreadCount", 1),
                TocPageIndex = ReadInt(root, "tocPageIndex", -1)
            };

            List<object> entries = root.ContainsKey("tocEntries") ? root["tocEntries"] as List<object> : null;
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!(entries[i] is Dictionary<string, object> item))
                        continue;
                    meta.TocEntries.Add(new BookTocEntry
                    {
                        ChapterId = ReadString(item, "chapterId"),
                        Label = ReadString(item, "label"),
                        TargetSpread = ReadInt(item, "targetSpread", 0),
                        UMin = ReadFloat(item, "uMin"),
                        VMin = ReadFloat(item, "vMin"),
                        UMax = ReadFloat(item, "uMax"),
                        VMax = ReadFloat(item, "vMax")
                    });
                }
            }
            return meta;
        }

        private static object ParseValue(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length)
                return null;
            char ch = s[pos];
            if (ch == '{') return ParseObject(s, ref pos);
            if (ch == '[') return ParseArray(s, ref pos);
            if (ch == '"') return ParseString(s, ref pos);
            if (TryParseLiteral(s, ref pos, "true")) return true;
            if (TryParseLiteral(s, ref pos, "false")) return false;
            if (TryParseLiteral(s, ref pos, "null")) return null;
            return ParseNumber(s, ref pos);
        }

        /// <summary>Consumes a JSON literal. Without this a true/false/null
        /// value stopped the enclosing object and silently dropped every key
        /// after it.</summary>
        private static bool TryParseLiteral(string s, ref int pos, string literal)
        {
            if (string.CompareOrdinal(s, pos, literal, 0, literal.Length) != 0)
                return false;
            pos += literal.Length;
            return true;
        }

        private static Dictionary<string, object> ParseObject(string s, ref int pos)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
            pos++;
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == '}')
            {
                pos++;
                return dict;
            }
            while (pos < s.Length)
            {
                SkipWs(s, ref pos);
                string key = ParseString(s, ref pos);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ':')
                    pos++;
                dict[key] = ParseValue(s, ref pos);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ',')
                {
                    pos++;
                    continue;
                }
                if (pos < s.Length && s[pos] == '}')
                    pos++;
                break;
            }
            return dict;
        }

        private static List<object> ParseArray(string s, ref int pos)
        {
            List<object> list = new List<object>();
            pos++;
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == ']')
            {
                pos++;
                return list;
            }
            while (pos < s.Length)
            {
                list.Add(ParseValue(s, ref pos));
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ',')
                {
                    pos++;
                    continue;
                }
                if (pos < s.Length && s[pos] == ']')
                    pos++;
                break;
            }
            return list;
        }

        private static string ParseString(string s, ref int pos)
        {
            if (pos >= s.Length || s[pos] != '"')
                return string.Empty;
            pos++;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '"')
                    return sb.ToString();
                if (c == '\\' && pos < s.Length)
                    sb.Append(ParseEscape(s, ref pos));
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static char ParseEscape(string s, ref int pos)
        {
            char esc = s[pos++];
            if (esc == 'n') return '\n';
            if (esc == 'r') return '\r';
            if (esc == 't') return '\t';
            if (esc == 'u' && pos + 4 <= s.Length)
            {
                string hex = s.Substring(pos, 4);
                pos += 4;
                int code;
                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                    return (char)code;
            }
            return esc;
        }

        private static double ParseNumber(string s, ref int pos)
        {
            int start = pos;
            while (pos < s.Length && IsNumberChar(s[pos]))
                pos++;
            double val;
            string token = s.Substring(start, pos - start);
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out val) ? val : 0.0;
        }

        private static bool IsNumberChar(char c)
        {
            return (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E';
        }

        private static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                pos++;
        }

        private static string ReadString(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict.TryGetValue(key, out val) && val != null ? Convert.ToString(val, CultureInfo.InvariantCulture) : string.Empty;
        }

        // Numbers arrive as double; a quoted number is accepted, anything else
        // (text, bool, object) falls back instead of throwing FormatException.
        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            double value;
            if (!TryReadNumber(dict, key, out value) || value < int.MinValue || value > int.MaxValue)
                return fallback;
            return (int)Math.Round(value);
        }

        private static float ReadFloat(Dictionary<string, object> dict, string key)
        {
            double value;
            return TryReadNumber(dict, key, out value) ? (float)value : 0f;
        }

        private static bool TryReadNumber(Dictionary<string, object> dict, string key, out double value)
        {
            value = 0.0;
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
                return false;
            if (val is double d)
                value = d;
            else if (!(val is string text)
                || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return false;
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

}
