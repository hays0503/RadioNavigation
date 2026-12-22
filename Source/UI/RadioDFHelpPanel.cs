using System;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compact in-game T3PLLa38 / Funkpeil cheat-sheet toggled by H while seated
    /// at the radio direction finder station, plus a subtle corner hint while seated.
    /// Pure text formatting stays testable offline via GetHelpText / GetHintText.
    /// </summary>
    internal sealed class RadioDFHelpPanel
    {
        private const string HintRu = "[H] Справка T3PLLa38";
        private const string HintDe = "[H] Hilfe T3PLLa38";
        private const string HintEn = "[H] T3PLLa38 Help";

        private const string HelpRu =
            "T3PLLa38 / FUNKPEIL — КРАТКАЯ СПРАВКА\n" +
            "\n" +
            "ПИТАНИЕ И ЛАМПЫ\n" +
            "• Ein / Aus — питание приёмника; Post_Erde — заземление (подтянуть при ослаблении).\n" +
            "• Накал H — держите стрелку вольтметра в рабочем секторе (перекал сжигает лампы).\n" +
            "• Cap_Battery — обслуживание батарей (в порту, от дизелей или запчастями); Door_Tubes — замена ламп.\n" +
            "\n" +
            "НАСТРОЙКА И ПРИЁМ (AM / CW / SONNE)\n" +
            "• Диапазоны I–V (75–3600 кГц): Band II (150–360 кГц) — маяки Sonne и ДВ-вещалки (Париж 182, BBC 200).\n" +
            "• Lä — СДВ 15–33 кГц: радиограммы Enigma. Отсчёт по внутренней шкале Grad.\n" +
            "• Rückkopplung (ОС): <50% — чистый приём AM-радио и музыки; ≥55% — генерация тона для CW и Sonne.\n" +
            "\n" +
            "ПЕЛЕНГАЦИЯ (PEILEN) И СТОРОНА (SEITE — СНЯТИЕ 180°)\n" +
            "1. Переключите Rund-Empfang / Peilen → Peilen и Seite / Peilen → Peilen.\n" +
            "2. Крутите штурвал Funkpeil до резкого минимума (провала) сигнала — считайте КУ / ИП.\n" +
            "3. Для снятия неоднозначности 180°:\n" +
            "   a) Откройте верхнюю крышку антенного ввода (Cover_Top_Antenna) — иначе кардиоида не работает!\n" +
            "   b) Переключите Seite / Peilen → Seite.\n" +
            "   c) Выставьте Regler Seite по оптимуму диапазона: I: 6 · II: 10 · III: 13 · IV: 16 · V: 18.\n" +
            "   d) Поверните рамку на ±90° от минимума: где сигнал громче, там истинная сторона цели.\n" +
            "\n" +
            "УПРАВЛЕНИЕ\n" +
            "ЛКМ / Колесо — ручки, шкала и крышки (Ctrl — точно, Shift — быстро) · ПКМ — осмотр\n" +
            "Книга на столе: ЛКМ — взять/листать/главы · ПКМ удерж. — двигать в руках · Колесо — зум · ПКМ / Esc — положить\n" +
            "P — нанести пеленг (LOP) на карту · Shift+P — очистить линии · F8 — осциллограф · H — справка · Esc — встать";

        private const string HelpDe =
            "T3PLLa38 / FUNKPEIL — KURZANLEITUNG\n" +
            "\n" +
            "STROM UND RÖHREN\n" +
            "• Ein / Aus — Empfänger; Post_Erde — Erdungsklemme (bei Lockerung nachziehen).\n" +
            "• Heizung H — Voltmeter im grünen Bereich halten (Überspannung zerstört Röhren).\n" +
            "• Cap_Battery — Batterien warten (im Hafen, über Diesel oder mit Ersatzteilen); Door_Tubes — Röhren wechseln.\n" +
            "\n" +
            "ABSTIMMUNG UND EMPFANG (AM / CW / SONNE)\n" +
            "• Bereiche I–V (75–3600 kHz): Bereich II (150–360 kHz) — Sonne-Funkfeuer und Langwelle (Paris 182, BBC 200).\n" +
            "• Lä — Längstwelle 15–33 kHz: Enigma-Funksprüche. An der inneren Grad-Skala ablesen.\n" +
            "• Rückkopplung: <50% — klarer AM-Empfang; ≥55% — Überlagerungston für CW und Sonne.\n" +
            "\n" +
            "PEILEN UND SEITE (180° BESTIMMEN)\n" +
            "1. Rund-Empfang / Peilen → Peilen und Seite / Peilen → Peilen stellen.\n" +
            "2. Funkpeil-Handrad bis zum scharfen Minimum drehen, Seitenpeilung / rechtweisende Peilung ablesen.\n" +
            "3. Um die 180°-Mehrdeutigkeit aufzulösen:\n" +
            "   a) Obere Antennenklappe (Cover_Top_Antenna) öffnen — sonst keine Seitenbestimmung!\n" +
            "   b) Seite / Peilen → Seite stellen.\n" +
            "   c) Regler Seite auf den Bestwert des Bereichs: I: 6 · II: 10 · III: 13 · IV: 16 · V: 18.\n" +
            "   d) Rahmen um ±90° vom Minimum drehen: Die lautere Seite ist die richtige.\n" +
            "\n" +
            "BEDIENUNG\n" +
            "LMT / Rad — Knöpfe, Skala und Klappen (Strg — fein, Umschalt — schnell) · RMT — umsehen\n" +
            "Buch: LMT — aufnehmen/blättern/Kapitel · RMT halten — bewegen · Rad — Zoom · RMT / Esc — ablegen\n" +
            "P — Peilung (LOP) in die Karte · Umschalt+P — Linien löschen · F8 — Oszilloskop · H — Hilfe · Esc — aufstehen";

        private const string HelpEn =
            "T3PLLa38 / FUNKPEIL — QUICK REFERENCE\n" +
            "\n" +
            "POWER & TUBES\n" +
            "• Ein / Aus — receiver power; Post_Erde — ground post (tighten if loose).\n" +
            "• Heater H — keep voltmeter needle in the green mark (over-voltage burns tubes).\n" +
            "• Cap_Battery — battery/grid service (in port, via diesels, or spare parts); Door_Tubes — replace faulty tubes.\n" +
            "\n" +
            "TUNING & RECEPTION (AM / CW / SONNE)\n" +
            "• Bands I–V (75–3600 kHz): Band II (150–360 kHz) holds Sonne beacons & LW broadcasts (Paris 182, BBC 200).\n" +
            "• Lä — VLF 15–33 kHz: Enigma traffic. Read it on the inner Grad circle.\n" +
            "• Rückkopplung (Regen): <50% — clean AM voice/music; ≥55% — beat oscillation for CW & Sonne.\n" +
            "\n" +
            "DIRECTION FINDING (PEILEN) & 180° SENSE (SEITE)\n" +
            "1. Set Rund-Empfang / Peilen → Peilen and Seite / Peilen → Peilen.\n" +
            "2. Rotate the Funkpeil wheel to find the sharp signal minimum (null) and read RB / TB.\n" +
            "3. To resolve the 180° ambiguity:\n" +
            "   a) Open the top antenna hatch (Cover_Top_Antenna) — cardioid sense requires it!\n" +
            "   b) Switch Seite / Peilen → Seite.\n" +
            "   c) Set Regler Seite to band optimum: I: 6 · II: 10 · III: 13 · IV: 16 · V: 18.\n" +
            "   d) Turn loop ±90° from null: the louder side indicates the true bearing side.\n" +
            "\n" +
            "CONTROLS\n" +
            "LMB / Wheel — knobs, dial & covers (Ctrl — fine, Shift — fast) · RMB — look around\n" +
            "Desk manual: LMB — pick up/flip/TOC · Hold RMB — move in hands · Wheel — zoom · RMB / Esc — put down\n" +
            "P — plot bearing LOP on map · Shift+P — clear lines · F8 — oscilloscope · H — help · Esc — stand up";

        private Canvas rootCanvas;
        private GameObject panelGo;
        private Text panelText;
        private GameObject hintGo;
        private Text hintText;
        private bool isOpen;

        internal bool IsOpen
        {
            get { return isOpen; }
        }

        internal static string GetHelpText(string language)
        {
            return IsRussian(language) ? HelpRu : IsGerman(language) ? HelpDe : HelpEn;
        }

        internal static string GetHintText(string language)
        {
            return IsRussian(language) ? HintRu : IsGerman(language) ? HintDe : HintEn;
        }

        private static bool IsRussian(string language)
        {
            return string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGerman(string language)
        {
            return string.Equals(language, "German", StringComparison.OrdinalIgnoreCase);
        }

        internal void EnsureBuilt(Transform parent)
        {
            if (rootCanvas != null)
                return;

            GameObject canvasGo = new GameObject("RadioNav_DFHelpCanvas", typeof(RectTransform));
            canvasGo.transform.SetParent(parent, false);
            rootCanvas = canvasGo.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 520;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            BuildHintChip(canvasGo.transform);
            BuildHelpOverlay(canvasGo.transform);
            rootCanvas.enabled = false;
        }

        internal void Toggle(string language)
        {
            SetOpen(!isOpen, language);
        }

        internal void SetOpen(bool open, string language)
        {
            isOpen = open;
            if (panelGo == null)
                return;
            if (open && panelText != null)
                panelText.text = GetHelpText(language);
            panelGo.SetActive(open);
        }

        internal void SyncSeatedVisibility(bool seatedVisible, string language)
        {
            if (rootCanvas == null)
                return;

            if (!seatedVisible)
            {
                HideAll();
                return;
            }

            if (!rootCanvas.enabled)
                rootCanvas.enabled = true;

            if (hintGo != null)
            {
                bool showHint = !isOpen;
                if (hintGo.activeSelf != showHint)
                    hintGo.SetActive(showHint);
                if (showHint && hintText != null)
                {
                    string expected = GetHintText(language);
                    if (hintText.text != expected)
                        hintText.text = expected;
                }
            }
        }

        internal void HideAll()
        {
            isOpen = false;
            if (panelGo.IsNotNull() && panelGo.activeSelf)
                panelGo.SetActive(false);
            if (hintGo.IsNotNull() && hintGo.activeSelf)
                hintGo.SetActive(false);
            if (rootCanvas.IsNotNull() && rootCanvas.enabled)
                rootCanvas.enabled = false;
        }

        private void BuildHintChip(Transform canvasTransform)
        {
            hintGo = new GameObject("DFHelpHint", typeof(RectTransform));
            hintGo.transform.SetParent(canvasTransform, false);
            RectTransform rt = hintGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(16f, -16f);
            rt.sizeDelta = new Vector2(196f, 28f);

            Image bg = hintGo.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.07f, 0.08f, 0.72f);
            bg.raycastTarget = false;

            hintText = UIElementFactory.CreateLabel(hintGo.transform, "HintText", HintEn);
            hintText.fontSize = 14;
            hintText.color = new Color(0.92f, 0.88f, 0.72f, 0.92f);
            hintText.alignment = TextAnchor.MiddleCenter;
            hintText.raycastTarget = false;
            RectTransform lrt = hintText.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(8f, 2f);
            lrt.offsetMax = new Vector2(-8f, -2f);
            hintGo.SetActive(false);
        }

        private void BuildHelpOverlay(Transform canvasTransform)
        {
            panelGo = new GameObject("DFHelpPanel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasTransform, false);
            RectTransform rt = panelGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(960f, 520f);

            Image bg = panelGo.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.07f, 0.93f);
            bg.raycastTarget = false;

            panelText = UIElementFactory.CreateLabel(panelGo.transform, "HelpText", HelpEn);
            panelText.fontSize = 16;
            panelText.color = new Color(0.94f, 0.93f, 0.86f, 1f);
            panelText.alignment = TextAnchor.UpperLeft;
            panelText.horizontalOverflow = HorizontalWrapMode.Wrap;
            panelText.verticalOverflow = VerticalWrapMode.Overflow;
            panelText.raycastTarget = false;
            RectTransform trt = panelText.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(28f, 22f);
            trt.offsetMax = new Vector2(-28f, -22f);
            panelGo.SetActive(false);
        }
    }
}
