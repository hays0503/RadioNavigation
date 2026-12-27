using System;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compact dark-brass button bar anchored to the center spine edge of an open 3D manual.
    /// In hands: single centered button lays the book open on the desk.
    /// Lying open on desk: side-by-side buttons pick the open book back up or close it on the desk.
    /// The sight logbook adds a toggle that masks computed Hc/Az/a for manual MHR1 reduction.
    /// </summary>
    internal sealed class DeskBookActionBar
    {
        private static readonly Color BgNormal = OverlayStyle.Panel;
        private static readonly Color BgHover = new Color(0.24f, 0.20f, 0.12f, 0.96f);
        private static readonly Color BgActive = new Color(0.30f, 0.23f, 0.10f, 0.96f);
        private static readonly Color BorderNormal = OverlayStyle.Border;
        private static readonly Color BorderHover = new Color(0.96f, 0.84f, 0.54f, 1.00f);
        private static readonly Color BorderActive = new Color(0.88f, 0.72f, 0.36f, 1.00f);
        private static readonly Color TextNormal = OverlayStyle.Ink;

        private Canvas rootCanvas;
        private RectTransform barRect;
        private RectTransform primaryRect;
        private Image primaryBg;
        private Outline primaryOutline;
        private Text primaryLabel;
        private RectTransform secondaryRect;
        private Image secondaryBg;
        private Outline secondaryOutline;
        private Text secondaryLabel;
        private RectTransform manualRect;
        private Image manualBg;
        private Outline manualOutline;
        private Text manualLabel;
        private bool isVisible;
        private bool showingDeskMode;
        private bool showingManualToggle;
        private float deskHoverLinger;

        internal void EnsureBuilt(Transform parent)
        {
            if (rootCanvas.IsNotNull())
                return;

            GameObject canvasGo = new GameObject("RadioNav_DeskBookActionBar");
            canvasGo.transform.SetParent(parent, false);
            rootCanvas = canvasGo.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 10018;
            rootCanvas.enabled = false;

            GameObject barGo = new GameObject("Bar");
            barGo.transform.SetParent(canvasGo.transform, false);
            barRect = barGo.AddComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(0f, 0f);
            barRect.pivot = new Vector2(0.5f, 0.5f);
            barRect.sizeDelta = new Vector2(260f, 34f);

            Font font = OverlayStyle.Font();
            BuildButton(barGo.transform, "PrimaryBtn", font, out primaryRect, out primaryBg, out primaryOutline, out primaryLabel);
            BuildButton(barGo.transform, "SecondaryBtn", font, out secondaryRect, out secondaryBg, out secondaryOutline, out secondaryLabel);
            BuildButton(barGo.transform, "ManualBtn", font, out manualRect, out manualBg, out manualOutline, out manualLabel);
        }

        internal void SyncAndLayout(
            Transform parent,
            DeskBookRig book,
            UnityEngine.Camera cam,
            bool allowUi,
            bool pointerOverBook,
            Vector2 mouseScreenPos,
            float dt)
        {
            if (!allowUi || !book.IsNotNull() || !cam.IsNotNull() || !book.IsOpenInteractive)
            {
                Hide();
                return;
            }

            bool onDesk = book.IsLyingOpenOnDesk;
            bool pointerNearBar = isVisible && IsPointNearBar(mouseScreenPos, 18f);
            if (!BookActionBarLabels.StepHoverVisibility(onDesk, pointerOverBook || pointerNearBar, dt, ref deskHoverLinger))
            {
                Hide();
                return;
            }

            Vector2 anchorScreenPos;
            if (!book.TryGetSpineButtonScreenPos(cam, out anchorScreenPos))
            {
                Hide();
                return;
            }

            EnsureBuilt(parent);
            showingDeskMode = onDesk;
            showingManualToggle = book.name == DeskBookRig.LogbookObjectName;
            ApplyLabelsAndLayout(book.ActiveLangCode, onDesk, anchorScreenPos);
        }

        private void ApplyLabelsAndLayout(string langCode, bool onDesk, Vector2 anchorScreenPos)
        {
            // Sizes are overlay units; the canvas turns them into pixels.
            float scale = OverlayStyle.Scale();
            rootCanvas.scaleFactor = scale;
            string primaryText;
            string secondaryText;
            BookActionBarLabels.Resolve(langCode, onDesk, out primaryText, out secondaryText);
            primaryLabel.text = primaryText;

            bool hasSecondary = !string.IsNullOrEmpty(secondaryText);
            secondaryRect.gameObject.SetActive(hasSecondary);
            if (hasSecondary)
                secondaryLabel.text = secondaryText;

            bool manualOn = SightLogbookPainter.IsManualReductionEnabled();
            manualRect.gameObject.SetActive(showingManualToggle);
            if (showingManualToggle)
                manualLabel.text = FormatManualLabel(langCode, manualOn);

            LayoutButtons(hasSecondary, showingManualToggle);

            float barX;
            float barY;
            if (!BookActionBarLabels.TryComputeBarScreenPosition(
                    anchorScreenPos.x / scale,
                    anchorScreenPos.y / scale,
                    barRect.sizeDelta.x,
                    Screen.width / scale,
                    Screen.height / scale,
                    onDesk,
                    out barX,
                    out barY))
            {
                Hide();
                return;
            }
            barRect.position = new Vector3(barX * scale, barY * scale, 0f);

            if (!rootCanvas.enabled)
                rootCanvas.enabled = true;
            isVisible = true;
        }

        private void LayoutButtons(bool hasSecondary, bool hasManual)
        {
            const float gap = 8f;
            float pWidth = Mathf.Clamp(primaryLabel.preferredWidth + 28f, 108f, 210f);
            float sWidth = hasSecondary ? Mathf.Clamp(secondaryLabel.preferredWidth + 26f, 92f, 180f) : 0f;
            float mWidth = hasManual ? Mathf.Clamp(manualLabel.preferredWidth + 24f, 106f, 190f) : 0f;

            float totalW = pWidth
                + (hasSecondary ? gap + sWidth : 0f)
                + (hasManual ? gap + mWidth : 0f);
            barRect.sizeDelta = new Vector2(totalW, 32f);

            float cursorX = -totalW * 0.5f;
            PlaceButton(primaryRect, pWidth, ref cursorX, gap);
            if (hasSecondary)
                PlaceButton(secondaryRect, sWidth, ref cursorX, gap);
            if (hasManual)
                PlaceButton(manualRect, mWidth, ref cursorX, gap);
        }

        private static void PlaceButton(RectTransform rect, float width, ref float cursorX, float gap)
        {
            rect.sizeDelta = new Vector2(width, 30f);
            rect.anchoredPosition = new Vector2(cursorX + width * 0.5f, 0f);
            cursorX += width + gap;
        }

        private bool IsPointNearBar(Vector2 screenPt, float padPx)
        {
            if (!barRect.IsNotNull())
                return false;
            Vector3 center = barRect.position;
            float halfW = barRect.sizeDelta.x * 0.5f * rootCanvas.scaleFactor + padPx;
            float halfH = barRect.sizeDelta.y * 0.5f * rootCanvas.scaleFactor + padPx;
            return screenPt.x >= center.x - halfW && screenPt.x <= center.x + halfW
                && screenPt.y >= center.y - halfH && screenPt.y <= center.y + halfH;
        }

        internal float TopUnderPointer(Vector2 screenPt)
        {
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled || !barRect.IsNotNull())
                return 0f;
            if (IsHitPad(primaryRect, screenPt, 4f)
                || IsHitPad(secondaryRect, screenPt, 4f)
                || IsHitPad(manualRect, screenPt, 4f))
            {
                return barRect.position.y + barRect.sizeDelta.y * 0.5f * rootCanvas.scaleFactor;
            }
            return 0f;
        }

        private bool IsHitPad(RectTransform rect, Vector2 screenPt, float pad)
        {
            if (!rect.IsNotNull() || !rect.gameObject.activeSelf)
                return false;
            Vector3 c = rect.position;
            float halfW = rect.rect.width * 0.5f * rootCanvas.scaleFactor + pad;
            float halfH = rect.rect.height * 0.5f * rootCanvas.scaleFactor + pad;
            return screenPt.x >= c.x - halfW && screenPt.x <= c.x + halfW
                && screenPt.y >= c.y - halfH && screenPt.y <= c.y + halfH;
        }

        internal bool TryHandlePointer(
            DeskBookRig book,
            Vector2 mouseScreenPos,
            bool mouseDown,
            out string tooltip,
            Action onManualToggle = null)
        {
            tooltip = null;
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled || !book.IsNotNull())
                return false;

            bool hoverPrimary = RectTransformUtility.RectangleContainsScreenPoint(primaryRect, mouseScreenPos, null);
            bool hoverSecondary = secondaryRect.gameObject.activeSelf
                && RectTransformUtility.RectangleContainsScreenPoint(secondaryRect, mouseScreenPos, null);
            bool hoverManual = manualRect.gameObject.activeSelf
                && RectTransformUtility.RectangleContainsScreenPoint(manualRect, mouseScreenPos, null);

            ApplyButtonHighlight(primaryBg, primaryOutline, hoverPrimary, false);
            ApplyButtonHighlight(secondaryBg, secondaryOutline, hoverSecondary, false);
            bool manualOn = SightLogbookPainter.IsManualReductionEnabled();
            ApplyButtonHighlight(manualBg, manualOutline, hoverManual, manualOn);

            if (hoverPrimary)
            {
                tooltip = FormatActionTooltip(book.ActiveLangCode, showingDeskMode ? 1 : 0);
                if (mouseDown)
                    InvokeBookButton(book, showingDeskMode);
                return true;
            }

            if (hoverSecondary)
            {
                tooltip = FormatActionTooltip(book.ActiveLangCode, 2);
                if (mouseDown)
                    book.CloseOnDesk();
                return true;
            }

            if (hoverManual)
            {
                if (mouseDown)
                {
                    manualOn = !manualOn;
                    SightLogbookPainter.SetManualReductionEnabled(manualOn);
                    onManualToggle?.Invoke();
                    manualLabel.text = FormatManualLabel(book.ActiveLangCode, manualOn);
                    ApplyButtonHighlight(manualBg, manualOutline, true, manualOn);
                }
                tooltip = FormatManualTooltip(book.ActiveLangCode, manualOn);
                return true;
            }

            return false;
        }

        private static void InvokeBookButton(DeskBookRig book, bool deskMode)
        {
            if (deskMode)
                book.PickUpOpenFromDesk();
            else
                book.PlaceOpenOnDesk();
        }

        internal void Hide()
        {
            isVisible = false;
            deskHoverLinger = 0f;
            if (rootCanvas.IsNotNull() && rootCanvas.enabled)
                rootCanvas.enabled = false;
        }

        private static void BuildButton(
            Transform parent,
            string name,
            Font font,
            out RectTransform rect,
            out Image bg,
            out Outline outline,
            out Text label)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);

            bg = go.AddComponent<Image>();
            bg.color = BgNormal;
            bg.raycastTarget = false;

            outline = go.AddComponent<Outline>();
            outline.effectColor = BorderNormal;
            outline.effectDistance = new Vector2(1f, -1f);

            GameObject textGo = new GameObject("Label");
            textGo.transform.SetParent(go.transform, false);
            RectTransform tRect = textGo.AddComponent<RectTransform>();
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = new Vector2(6f, 2f);
            tRect.offsetMax = new Vector2(-6f, -2f);

            label = textGo.AddComponent<Text>();
            label.font = font;
            label.fontSize = 13;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = TextNormal;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
        }

        private static void ApplyButtonHighlight(Image bg, Outline outline, bool hovered, bool active)
        {
            Color fill = BgNormal;
            Color edge = BorderNormal;
            if (hovered)
            {
                fill = BgHover;
                edge = BorderHover;
            }
            else if (active)
            {
                fill = BgActive;
                edge = BorderActive;
            }
            if (bg.IsNotNull())
                bg.color = fill;
            if (outline.IsNotNull())
                outline.effectColor = edge;
        }

        private static string FormatActionTooltip(string langCode, int kind)
        {
            if (langCode == "ru")
            {
                if (kind == 0) return "Положить книгу на стол развёрнутой [ЛКМ]";
                if (kind == 1) return "Взять развёрнутую книгу в руки [ЛКМ]";
                return "Закрыть книгу на столе [ЛКМ]";
            }
            if (langCode == "de")
            {
                if (kind == 0) return "Buch aufgeschlagen auf den Tisch legen [LMT]";
                if (kind == 1) return "Aufgeschlagenes Buch aufnehmen [LMT]";
                return "Buch auf dem Tisch schließen [LMT]";
            }
            if (kind == 0) return "Lay book open on the desk [LMB]";
            if (kind == 1) return "Pick up open book [LMB]";
            return "Close book on the desk [LMB]";
        }

        private static string FormatManualLabel(string langCode, bool manualOn)
        {
            if (langCode == "ru")
                return manualOn ? "Авто Hc/Az" : "Ручной Hc/Az";
            if (langCode == "de")
                return manualOn ? "Auto Hc/Az" : "Manuell Hc/Az";
            return manualOn ? "Auto Hc/Az" : "Manual Hc/Az";
        }

        private static string FormatManualTooltip(string langCode, bool manualOn)
        {
            if (langCode == "ru")
            {
                return manualOn
                    ? "Показать Hc, Az, a, линии LOP и FIX в журнале и на карте [ЛКМ]"
                    : "Скрыть Hc, Az, a, линии LOP и FIX для расчёта на MHR1 [ЛКМ]";
            }
            if (langCode == "de")
            {
                return manualOn
                    ? "Hc, Az, a, LOP-Linien und FIX in Buch und Karte zeigen [LMT]"
                    : "Hc, Az, a, LOP-Linien und FIX für MHR1-Rechnung ausblenden [LMT]";
            }
            return manualOn
                ? "Show Hc, Az, a, LOP lines and FIX in logbook and map [LMB]"
                : "Hide Hc, Az, a, LOP lines and FIX to reduce with MHR1 [LMB]";
        }
    }
}
