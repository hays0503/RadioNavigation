using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Localized RU/DE/EN printed labels rendered directly onto the notepad paper sheet.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    internal static class NotepadSheetStrings
    {
        internal static string NormalizeLanguageCode(string langCode)
        {
            if (string.IsNullOrEmpty(langCode))
                return "en";
            if (IsRussianCode(langCode))
                return "ru";
            if (IsGermanCode(langCode))
                return "de";
            return "en";
        }

        private static bool IsRussianCode(string langCode)
        {
            return string.Equals(langCode, "Russian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(langCode, "ru", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("ru-", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("ru_", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGermanCode(string langCode)
        {
            return string.Equals(langCode, "German", StringComparison.OrdinalIgnoreCase)
                || string.Equals(langCode, "de", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("de-", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("de_", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FrequencyUnit(string langCode)
        {
            return NormalizeLanguageCode(langCode) == "ru" ? "КГЦ" : "KHZ";
        }

        internal static void ResolveSheetLabels(
            string langCode,
            int pageOneBased,
            int totalPages,
            int dotCount,
            int dashCount,
            int longDashCount,
            out string title,
            out string sheetTag,
            out string recTag,
            out string countsLine,
            out string decodedPrefix,
            out string listeningLine)
        {
            string norm = NormalizeLanguageCode(langCode);
            string frac = pageOneBased.ToString(CultureInfo.InvariantCulture)
                + "/" + totalPages.ToString(CultureInfo.InvariantCulture);
            string dStr = dotCount.ToString(CultureInfo.InvariantCulture);
            string sStr = dashCount.ToString(CultureInfo.InvariantCulture);
            string lStr = longDashCount.ToString(CultureInfo.InvariantCulture);

            if (norm == "ru")
            {
                title = "РАДИОБЛОКНОТ";
                sheetTag = "ЛИСТ " + frac;
                recTag = "ЗАП";
                countsLine = "ТОЧ:" + dStr + "  ТИРЕ:" + sStr + (longDashCount > 0 ? "  ПЛ:" + lStr : string.Empty);
                decodedPrefix = "ТЕКСТ: ";
                listeningLine = "ПРИЁМ МОРЗЕ / SONNE...";
                return;
            }

            if (norm == "de")
            {
                title = "FUNK-NOTIZBLOCK";
                sheetTag = "BLATT " + frac;
                recTag = "AUFN";
                countsLine = "PKT:" + dStr + "  STR:" + sStr + (longDashCount > 0 ? "  PEIL:" + lStr : string.Empty);
                decodedPrefix = "TEXT: ";
                listeningLine = "EMPFANG CW / SONNE...";
                return;
            }

            title = "RADIO NOTEPAD";
            sheetTag = "SHEET " + frac;
            recTag = "REC";
            countsLine = "DOT:" + dStr + "  DASH:" + sStr + (longDashCount > 0 ? "  DF:" + lStr : string.Empty);
            decodedPrefix = "TXT: ";
            listeningLine = "LISTENING CW / SONNE...";
        }
    }

}
