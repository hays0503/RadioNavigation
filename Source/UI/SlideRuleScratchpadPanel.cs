using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compact dark-brass scratchpad docked beside the MHR1 slide rule while held in hands.
    /// Mirrors the 8 manual pencil rows (δ, t, φ, b, x, y, Az, h) printed on the white sleeve.
    /// Intentionally contains zero digital angle readouts and zero automatic computation.
    /// </summary>
    internal sealed class SlideRuleScratchpadPanel
    {
        private const int FieldCount = SlideRuleScratchpadModel.FieldCount;
        private const float PanelWidth = 236f;
        private const float HeaderHeight = 30f;
        private const float RowHeight = 28f;
        private const float RowGap = 3f;
        private const float FooterHeight = 56f;
        private const float PanelPadX = 12f;

        private static readonly Color PanelBg = OverlayStyle.Panel;
        private static readonly Color PanelBorder = OverlayStyle.Border;
        private static readonly Color RowBgNormal = new Color(0.11f, 0.10f, 0.08f, 0.92f);
        private static readonly Color RowBgHover = new Color(0.22f, 0.18f, 0.11f, 0.96f);
        private static readonly Color RowBgActive = new Color(0.28f, 0.22f, 0.10f, 0.98f);
        private static readonly Color BorderNormal = new Color(0.45f, 0.37f, 0.22f, 0.85f);
        private static readonly Color BorderHover = new Color(0.74f, 0.62f, 0.36f, 0.95f);
        private static readonly Color BorderActive = new Color(0.96f, 0.84f, 0.54f, 1.00f);
        private static readonly Color InkMain = OverlayStyle.Ink;
        private static readonly Color InkMuted = new Color(0.76f, 0.70f, 0.56f, 0.92f);
        private static readonly Color DividerColor = new Color(0.72f, 0.60f, 0.35f, 0.75f);

        private readonly HeldKeyEdge upArrowEdge = new HeldKeyEdge();
        private readonly HeldKeyEdge downArrowEdge = new HeldKeyEdge();

        private Canvas rootCanvas;
        private RectTransform panelRect;
        private Text titleLabel;
        private RectTransform closeBtnRect;
        private Image closeBtnBg;
        private Outline closeBtnOutline;
        private readonly RectTransform[] rowRects = new RectTransform[FieldCount];
        private readonly Image[] rowBgs = new Image[FieldCount];
        private readonly Outline[] rowOutlines = new Outline[FieldCount];
        private readonly Text[] rowTexts = new Text[FieldCount];
        private RectTransform eraseBtnRect;
        private Image eraseBtnBg;
        private Outline eraseBtnOutline;
        private Text eraseBtnLabel;
        private Text hintLabel;

        private bool isVisible;
        private int hoveredRow = -1;
        private bool hoveredClose;
        private bool hoveredErase;

        internal void EnsureBuilt(Transform parent)
        {
            if (rootCanvas.IsNotNull())
                return;

            GameObject canvasGo = new GameObject("RadioNav_SlideRuleScratchpad");
            canvasGo.transform.SetParent(parent, false);
            rootCanvas = canvasGo.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 10019;
            rootCanvas.enabled = false;

            float panelH = HeaderHeight + FieldCount * (RowHeight + RowGap) + FooterHeight;
            panelRect = CreateRect(canvasGo.transform, "Panel", PanelWidth, panelH);
            Image bg = panelRect.gameObject.AddComponent<Image>();
            bg.color = PanelBg;
            bg.raycastTarget = false;
            Outline outline = panelRect.gameObject.AddComponent<Outline>();
            outline.effectColor = PanelBorder;
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            Font font = OverlayStyle.Font();
            BuildHeader(font, panelH);
            BuildRows(font, panelH);
            BuildFooter(font, panelH);
        }

        internal void SyncAndLayout(Transform parent, SlideRuleRig rig, bool allowUi, string langCode)
        {
            if (!allowUi || !rig.IsNotNull() || !rig.IsActiveForReader || !rig.Scratchpad.IsOpen)
            {
                Hide();
                return;
            }

            EnsureBuilt(parent);
            float scale = OverlayStyle.Scale();
            rootCanvas.scaleFactor = scale;
            SlideRuleScratchpadModel model = rig.Scratchpad;

            titleLabel.text = SlideRuleActionBarLabels.ScratchpadTitle(langCode);
            eraseBtnLabel.text = SlideRuleActionBarLabels.ScratchpadEraseLabel(langCode);
            hintLabel.text = SlideRuleActionBarLabels.ScratchpadHint(langCode);

            bool caretOn = Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.5f;
            for (int i = 0; i < FieldCount; i++)
            {
                bool active = model.IsEditing && model.ActiveField == i;
                string val = model.GetValue(i);
                string suffix = active && caretOn ? "|" : string.Empty;
                rowTexts[i].text = val + suffix;
                ApplyVisual(rowBgs[i], rowOutlines[i], active, i == hoveredRow);
            }

            ApplyVisual(closeBtnBg, closeBtnOutline, false, hoveredClose);
            ApplyVisual(eraseBtnBg, eraseBtnOutline, false, hoveredErase);

            float halfW = panelRect.sizeDelta.x * 0.5f * scale;
            float px = Mathf.Clamp(Screen.width * 0.80f, halfW + 16f, Screen.width - halfW - 18f);
            float py = Screen.height * 0.52f;
            panelRect.position = new Vector3(px, py, 0f);
            if (!rootCanvas.enabled)
                rootCanvas.enabled = true;
            isVisible = true;
        }

        internal void SyncArrowEdges()
        {
            upArrowEdge.Synchronize(Input.GetKey(KeyCode.UpArrow));
            downArrowEdge.Synchronize(Input.GetKey(KeyCode.DownArrow));
        }

        internal bool StepKeyboardInput(SlideRuleScratchpadModel model, out bool closedByEsc)
        {
            closedByEsc = false;
            if (model == null || !model.IsEditing)
            {
                SyncArrowEdges();
                return false;
            }

            bool upPressed = upArrowEdge.Advance(Input.GetKey(KeyCode.UpArrow));
            bool downPressed = downArrowEdge.Advance(Input.GetKey(KeyCode.DownArrow));
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                model.StopEditing();
                closedByEsc = true;
                return true;
            }

            if (StepNavigationKeys(model, upPressed, downPressed))
                return true;

            if (Input.GetKeyDown(KeyCode.Backspace))
                model.Backspace();

            string typed = Input.inputString;
            if (!string.IsNullOrEmpty(typed))
                model.ApplyTypedText(typed);
            return true;
        }

        private static bool StepNavigationKeys(SlideRuleScratchpadModel model, bool upPressed, bool downPressed)
        {
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                model.StepField(shift ? -1 : 1);
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || downPressed)
            {
                model.StepField(1);
                return true;
            }
            if (upPressed)
            {
                model.StepField(-1);
                return true;
            }
            return false;
        }

        internal bool TryHandlePointer(
            SlideRuleScratchpadModel model,
            Vector2 mouseScreenPos,
            bool mouseDown,
            string langCode,
            out string tooltip)
        {
            tooltip = null;
            hoveredRow = -1;
            hoveredClose = false;
            hoveredErase = false;
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled || model == null || !model.IsOpen)
                return false;

            if (!RectTransformUtility.RectangleContainsScreenPoint(panelRect, mouseScreenPos, null))
                return false;

            if (HandleHeaderOrFooterPointer(model, mouseScreenPos, mouseDown, langCode, out tooltip))
                return true;

            for (int i = 0; i < FieldCount; i++)
            {
                if (!RectTransformUtility.RectangleContainsScreenPoint(rowRects[i], mouseScreenPos, null))
                    continue;
                hoveredRow = i;
                if (mouseDown)
                {
                    model.SelectField(i);
                    SyncArrowEdges();
                }
                break;
            }
            return true;
        }

        private bool HandleHeaderOrFooterPointer(
            SlideRuleScratchpadModel model,
            Vector2 mouseScreenPos,
            bool mouseDown,
            string langCode,
            out string tooltip)
        {
            tooltip = null;
            if (RectTransformUtility.RectangleContainsScreenPoint(closeBtnRect, mouseScreenPos, null))
            {
                hoveredClose = true;
                if (mouseDown)
                    model.Close();
                return true;
            }
            if (RectTransformUtility.RectangleContainsScreenPoint(eraseBtnRect, mouseScreenPos, null))
            {
                hoveredErase = true;
                tooltip = SlideRuleActionBarLabels.ScratchpadEraseTooltip(langCode);
                if (mouseDown)
                    model.ClearAll();
                return true;
            }
            return false;
        }

        internal void Hide()
        {
            isVisible = false;
            hoveredRow = -1;
            hoveredClose = false;
            hoveredErase = false;
            if (rootCanvas.IsNotNull() && rootCanvas.enabled)
                rootCanvas.enabled = false;
        }

        private void BuildHeader(Font font, float panelH)
        {
            float topY = panelH * 0.5f - HeaderHeight * 0.5f - 2f;
            titleLabel = CreateText(panelRect, "Title", font, 13, FontStyle.Bold, TextAnchor.MiddleLeft, InkMain);
            RectTransform tRect = titleLabel.rectTransform;
            tRect.sizeDelta = new Vector2(PanelWidth - 48f, 22f);
            tRect.anchoredPosition = new Vector2(-12f, topY);

            closeBtnRect = BuildBoxButton(panelRect, "CloseBtn", 22f, 20f, font, "×", out closeBtnBg, out closeBtnOutline, out _);
            closeBtnRect.anchoredPosition = new Vector2(PanelWidth * 0.5f - 18f, topY);
        }

        private void BuildRows(Font font, float panelH)
        {
            float startY = panelH * 0.5f - HeaderHeight - RowHeight * 0.5f - 4f;
            for (int i = 0; i < FieldCount; i++)
            {
                float y = startY - i * (RowHeight + RowGap);
                if (i == FieldCount - 1)
                {
                    RectTransform line = CreateRect(panelRect, "Divider", PanelWidth - PanelPadX * 2f, 1.5f);
                    line.anchoredPosition = new Vector2(0f, y + RowHeight * 0.5f + RowGap * 0.5f);
                    Image lineImg = line.gameObject.AddComponent<Image>();
                    lineImg.color = DividerColor;
                    lineImg.raycastTarget = false;
                }

                Text prefix = CreateText(panelRect, "Prefix_" + i, font, 13, FontStyle.Bold, TextAnchor.MiddleRight, InkMuted);
                prefix.text = SlideRuleScratchpadModel.FieldPrefixes[i];
                RectTransform pRect = prefix.rectTransform;
                pRect.sizeDelta = new Vector2(36f, RowHeight);
                pRect.anchoredPosition = new Vector2(-PanelWidth * 0.5f + PanelPadX + 18f, y);

                RectTransform box = CreateRect(panelRect, "Field_" + i, PanelWidth - PanelPadX * 2f - 44f, RowHeight - 2f);
                box.anchoredPosition = new Vector2(22f, y);
                Image rBg = box.gameObject.AddComponent<Image>();
                rBg.color = RowBgNormal;
                rBg.raycastTarget = false;
                Outline rOutline = box.gameObject.AddComponent<Outline>();
                rOutline.effectColor = BorderNormal;
                rOutline.effectDistance = new Vector2(1f, -1f);

                Text val = CreateText(box, "Value", font, 13, FontStyle.Normal, TextAnchor.MiddleLeft, InkMain);
                RectTransform vRect = val.rectTransform;
                vRect.anchorMin = Vector2.zero;
                vRect.anchorMax = Vector2.one;
                vRect.offsetMin = new Vector2(7f, 1f);
                vRect.offsetMax = new Vector2(-5f, -1f);

                rowRects[i] = box;
                rowBgs[i] = rBg;
                rowOutlines[i] = rOutline;
                rowTexts[i] = val;
            }
        }

        private void BuildFooter(Font font, float panelH)
        {
            float bottomY = -panelH * 0.5f;
            hintLabel = CreateText(panelRect, "Hint", font, 10, FontStyle.Normal, TextAnchor.MiddleCenter, InkMuted);
            RectTransform hRect = hintLabel.rectTransform;
            hRect.sizeDelta = new Vector2(PanelWidth - 16f, 18f);
            hRect.anchoredPosition = new Vector2(0f, bottomY + 42f);

            eraseBtnRect = BuildBoxButton(
                panelRect, "EraseBtn", PanelWidth - PanelPadX * 2f, 24f, font, "Erase",
                out eraseBtnBg, out eraseBtnOutline, out eraseBtnLabel);
            eraseBtnRect.anchoredPosition = new Vector2(0f, bottomY + 18f);
        }

        private static RectTransform BuildBoxButton(
            Transform parent,
            string name,
            float w,
            float h,
            Font font,
            string text,
            out Image bg,
            out Outline outline,
            out Text label)
        {
            RectTransform rect = CreateRect(parent, name, w, h);
            bg = rect.gameObject.AddComponent<Image>();
            bg.color = RowBgNormal;
            bg.raycastTarget = false;
            outline = rect.gameObject.AddComponent<Outline>();
            outline.effectColor = BorderNormal;
            outline.effectDistance = new Vector2(1f, -1f);
            label = CreateText(rect, "Label", font, 12, FontStyle.Bold, TextAnchor.MiddleCenter, InkMain);
            label.text = text;
            RectTransform tRect = label.rectTransform;
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = Vector2.zero;
            tRect.offsetMax = Vector2.zero;
            return rect;
        }

        private static RectTransform CreateRect(Transform parent, string name, float w, float h)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private static Text CreateText(
            Transform parent,
            string name,
            Font font,
            int size,
            FontStyle style,
            TextAnchor align,
            Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Text txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private static void ApplyVisual(Image bg, Outline outline, bool active, bool hovered)
        {
            Color fill = RowBgNormal;
            Color edge = BorderNormal;
            if (active)
            {
                fill = RowBgActive;
                edge = BorderActive;
            }
            else if (hovered)
            {
                fill = RowBgHover;
                edge = BorderHover;
            }
            if (bg.IsNotNull())
                bg.color = fill;
            if (outline.IsNotNull())
                outline.effectColor = edge;
        }
    }
}
