using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Localized RU/EN/DE labels, hover visibility linger, and screen positioning
    /// for the 5-button Morse notepad action bar.
    /// </summary>
    internal static class NotepadActionBarLabels
    {
        internal const float HoverLingerSec = 0.32f;

        internal static void ResolveButtons(
            string langCode,
            bool isRecording,
            out string recordLabel,
            out string prevLabel,
            out string nextLabel,
            out string tearLabel)
        {
            string unusedHand;
            ResolveButtons(langCode, isRecording, false, out recordLabel, out prevLabel, out nextLabel, out tearLabel, out unusedHand);
        }

        internal static void ResolveButtons(
            string langCode,
            bool isRecording,
            bool inHands,
            out string recordLabel,
            out string prevLabel,
            out string nextLabel,
            out string tearLabel,
            out string handLabel)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
            {
                recordLabel = isRecording ? "■ Остановить запись" : "● Запись Морзе";
                prevLabel = "← Назад";
                nextLabel = "Вперёд →";
                tearLabel = "✕ Вырвать";
                handLabel = inHands ? "↓ На стол" : "↑ В руки";
                return;
            }

            if (norm == "de")
            {
                recordLabel = isRecording ? "■ Aufnahme stoppen" : "● Morse aufzeichnen";
                prevLabel = "← Zurück";
                nextLabel = "Vor →";
                tearLabel = "✕ Abreißen";
                handLabel = inHands ? "↓ Ablegen" : "↑ Nehmen";
                return;
            }

            recordLabel = isRecording ? "■ Stop Recording" : "● Record Morse";
            prevLabel = "← Prev";
            nextLabel = "Next →";
            tearLabel = "✕ Tear Out";
            handLabel = inHands ? "↓ Put Down" : "↑ Pick Up";
        }

        /// <summary>The page buttons while an Enigma radiogram is being written by hand.</summary>
        internal static void ResolveDraftButtons(string langCode, out string prevLabel, out string nextLabel, out string eraseLabel)
        {
            string group = Pick(langCode, "Группа", "Gruppe", "Group");
            prevLabel = "← " + group;
            nextLabel = group + " →";
            eraseLabel = "✕ " + Pick(langCode, "Стереть", "Streichen", "Erase");
        }

        internal static bool IsPageButton(int buttonIndex) => buttonIndex >= 1 && buttonIndex <= 3;

        internal static string FormatDraftTooltip(string langCode, int buttonIndex)
        {
            if (buttonIndex == 1)
                return Pick(langCode, "К предыдущей группе", "Zur vorigen Gruppe", "To the previous group");
            if (buttonIndex == 2)
                return Pick(langCode, "К следующей группе", "Zur nächsten Gruppe", "To the next group");
            return Pick(langCode, "Стереть последнюю точку или тире", "Letzten Punkt oder Strich streichen", "Erase the last dot or dash");
        }

        private static string Pick(string langCode, string ru, string de, string en)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
                return ru;
            return norm == "de" ? de : en;
        }

        internal static string FormatHoverTooltip(string langCode, int pageOneBased, int totalPages, bool isRecording)
        {
            return FormatHoverTooltip(langCode, pageOneBased, totalPages, isRecording, false);
        }

        internal static string FormatHoverTooltip(string langCode, int pageOneBased, int totalPages, bool isRecording, bool inHands)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            string pageFrac = pageOneBased.ToString(CultureInfo.InvariantCulture)
                + "/" + totalPages.ToString(CultureInfo.InvariantCulture);

            if (norm == "ru")
            {
                string prefix = "Блокнот Морзе (лист " + pageFrac + ")"
                    + (isRecording ? " · ЗАПИСЬ" : string.Empty);
                return inHands
                    ? prefix + " · [ПКМ-удерж.: двигать · Колесо: масштаб · ПКМ/Esc: на стол]"
                    : prefix + " · [ЛКМ: взять в руки]";
            }

            if (norm == "de")
            {
                string prefix = "Funk-Notizblock (Blatt " + pageFrac + ")"
                    + (isRecording ? " · AUFNAHME" : string.Empty);
                return inHands
                    ? prefix + " · [RMT halten: verschieben · Rad: Zoom · RMT/Esc: ablegen]"
                    : prefix + " · [LMT: aufnehmen]";
            }

            string enPrefix = "Morse Notepad (sheet " + pageFrac + ")"
                + (isRecording ? " · RECORDING" : string.Empty);
            return inHands
                ? enPrefix + " · [Hold RMB: pan · Wheel: zoom · RMB/Esc: put down]"
                : enPrefix + " · [LMB: pick up]";
        }

        internal static string FormatButtonTooltip(string langCode, int buttonIndex, bool isRecording)
        {
            return FormatButtonTooltip(langCode, buttonIndex, isRecording, false);
        }

        internal static string FormatButtonTooltip(string langCode, int buttonIndex, bool isRecording, bool inHands)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
                return FormatRuButtonTooltip(buttonIndex, isRecording, inHands);
            if (norm == "de")
                return FormatDeButtonTooltip(buttonIndex, isRecording, inHands);
            return FormatEnButtonTooltip(buttonIndex, isRecording, inHands);
        }

        internal static string FormatStopFeedback(string langCode, NotepadStopReason reason)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
                return FormatRuStopFeedback(reason);
            if (norm == "de")
                return FormatDeStopFeedback(reason);
            return FormatEnStopFeedback(reason);
        }

        internal static bool StepHoverVisibility(bool pointerOverNotepadOrBar, float dt, ref float lingerTimer)
        {
            return StepHoverVisibility(false, pointerOverNotepadOrBar, dt, ref lingerTimer);
        }

        internal static bool StepHoverVisibility(bool inHands, bool pointerOverNotepadOrBar, float dt, ref float lingerTimer)
        {
            if (inHands)
            {
                lingerTimer = HoverLingerSec;
                return true;
            }

            if (pointerOverNotepadOrBar)
            {
                lingerTimer = HoverLingerSec;
                return true;
            }

            if (lingerTimer > 0f)
            {
                float step = dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt) ? dt : 0f;
                lingerTimer -= step;
                if (lingerTimer > 0f)
                    return true;
                lingerTimer = 0f;
            }

            return false;
        }

        internal static bool TryComputeBarScreenPosition(
            float anchorX,
            float anchorY,
            float barWidth,
            float barHeight,
            float screenWidth,
            float screenHeight,
            out float barX,
            out float barY)
        {
            barX = 0f;
            barY = 0f;
            if (screenWidth <= 1f || screenHeight <= 1f)
                return false;
            if (anchorX < -80f || anchorX > screenWidth + 80f || anchorY < -80f || anchorY > screenHeight + 80f)
                return false;

            float halfW = barWidth * 0.5f + 12f;
            float halfH = barHeight * 0.5f + 12f;
            barX = ClampRange(anchorX, halfW, Math.Max(halfW, screenWidth - halfW));
            barY = ClampRange(anchorY, halfH, Math.Max(halfH, screenHeight - halfH));
            return true;
        }

        private static string FormatRuButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Остановить запись радиоэфира Морзе"
                        : "Начать запись радиоэфира Морзе на текущий лист";
                case 1:
                    return "Перевернуть лист назад";
                case 2:
                    return "Перевернуть лист вперёд";
                case 3:
                    return "Вырвать текущий лист (удалить)";
                default:
                    return inHands
                        ? "Положить блокнот обратно на стол [ЛКМ / Esc]"
                        : "Взять блокнот в руки для чтения [ЛКМ]";
            }
        }

        private static string FormatDeButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Morse-Aufzeichnung stoppen"
                        : "Morse-Aufzeichnung auf dieses Blatt starten";
                case 1:
                    return "Blatt zurückblättern";
                case 2:
                    return "Blatt vorblättern";
                case 3:
                    return "Aktuelles Blatt abreißen (löschen)";
                default:
                    return inHands
                        ? "Notizblock auf den Tisch legen [LMT / Esc]"
                        : "Notizblock zum Lesen aufnehmen [LMT]";
            }
        }

        private static string FormatEnButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Stop recording live Morse transmission"
                        : "Start recording live Morse onto this sheet";
                case 1:
                    return "Flip sheet backward";
                case 2:
                    return "Flip sheet forward";
                case 3:
                    return "Tear out current sheet (delete)";
                default:
                    return inHands
                        ? "Put notepad back on the desk [LMB / Esc]"
                        : "Pick up notepad to read close-up [LMB]";
            }
        }

        private static string FormatRuStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Запись Морзе остановлена: приёмник выключен";
                case NotepadStopReason.BandChanged:
                    return "Запись Морзе остановлена: сменён диапазон";
                case NotepadStopReason.FrequencyChanged:
                    return "Запись Морзе остановлена: изменена частота";
                case NotepadStopReason.PadFull:
                    return "Блокнот полон (24/24) — вырвите лист для новой записи";
                default:
                    return "Запись Морзе остановлена";
            }
        }

        private static string FormatDeStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Morse-Aufzeichnung gestoppt: Empfänger aus";
                case NotepadStopReason.BandChanged:
                    return "Morse-Aufzeichnung gestoppt: Bereich gewechselt";
                case NotepadStopReason.FrequencyChanged:
                    return "Morse-Aufzeichnung gestoppt: Frequenz geändert";
                case NotepadStopReason.PadFull:
                    return "Notizblock voll (24/24) — Blatt für neue Aufnahme abreißen";
                default:
                    return "Morse-Aufzeichnung gestoppt";
            }
        }

        private static string FormatEnStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Morse recording stopped: receiver turned off";
                case NotepadStopReason.BandChanged:
                    return "Morse recording stopped: band changed";
                case NotepadStopReason.FrequencyChanged:
                    return "Morse recording stopped: frequency changed";
                case NotepadStopReason.PadFull:
                    return "Notepad full (24/24) — tear out a sheet to start recording";
                default:
                    return "Morse recording stopped";
            }
        }

        private static float ClampRange(float value, float min, float max)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }

}
