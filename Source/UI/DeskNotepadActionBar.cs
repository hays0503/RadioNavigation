using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compact 5-button dark-brass overlay anchored over the 3D Morse notepad:
    /// Row 1: Record / Stop Morse toggle | Pick Up / Put Down toggle.
    /// Row 2: Prev sheet, Next sheet, Tear out (delete) current sheet.
    /// </summary>
    internal sealed class DeskNotepadActionBar
    {
        private const int ButtonCount = 5;
        private static readonly Color BgNormal = OverlayStyle.Panel;
        private static readonly Color BgHover = new Color(0.24f, 0.20f, 0.12f, 0.97f);
        private static readonly Color BgDisabled = new Color(0.06f, 0.07f, 0.08f, 0.62f);
        private static readonly Color BgRecActive = new Color(0.42f, 0.11f, 0.09f, 0.95f);
        private static readonly Color BgRecActiveHover = new Color(0.56f, 0.16f, 0.12f, 0.98f);
        private static readonly Color BgTearHover = new Color(0.44f, 0.12f, 0.10f, 0.97f);
        private static readonly Color BorderNormal = OverlayStyle.Border;
        private static readonly Color BorderHover = new Color(0.96f, 0.84f, 0.54f, 1.00f);
        private static readonly Color BorderDisabled = new Color(0.42f, 0.38f, 0.30f, 0.45f);
        private static readonly Color TextNormal = OverlayStyle.Ink;
        private static readonly Color TextDisabled = new Color(0.55f, 0.52f, 0.46f, 0.75f);

        private Canvas rootCanvas;
        private RectTransform panelRect;
        private readonly RectTransform[] btnRects = new RectTransform[ButtonCount];
        private readonly Image[] btnBgs = new Image[ButtonCount];
        private readonly Outline[] btnOutlines = new Outline[ButtonCount];
        private readonly Text[] btnLabels = new Text[ButtonCount];
        private readonly bool[] btnEnabled = new bool[ButtonCount];
        private bool isVisible;
        private float hoverLinger;

        internal void EnsureBuilt(Transform parent)
        {
            if (rootCanvas.IsNotNull())
                return;

            GameObject canvasGo = new GameObject("RadioNav_DeskNotepadActionBar");
            canvasGo.transform.SetParent(parent, false);
            rootCanvas = canvasGo.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 10019;
            rootCanvas.enabled = false;

            GameObject panelGo = new GameObject("Panel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(0f, 0f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(290f, 66f);

            Font font = OverlayStyle.Font();
            string[] names = { "RecBtn", "PrevBtn", "NextBtn", "TearBtn", "HandBtn" };
            for (int i = 0; i < ButtonCount; i++)
            {
                BuildButton(
                    panelGo.transform,
                    names[i],
                    font,
                    out btnRects[i],
                    out btnBgs[i],
                    out btnOutlines[i],
                    out btnLabels[i]);
            }
        }

        internal void SyncAndLayout(
            Transform parent,
            DeskNotepadRig notepad,
            UnityEngine.Camera cam,
            bool allowUi,
            bool pointerOverNotepad,
            Vector2 mouseScreenPos,
            float dt,
            string langCode)
        {
            if (!allowUi || !notepad.IsNotNull() || !cam.IsNotNull())
            {
                Hide();
                return;
            }

            notepad.ActionBar = this;
            bool inHands = notepad.IsFocusedInHands;
            bool nearBar = isVisible && IsPointNearPanel(mouseScreenPos, 20f);
            if (!NotepadActionBarLabels.StepHoverVisibility(inHands, pointerOverNotepad || nearBar, dt, ref hoverLinger))
            {
                Hide();
                return;
            }

            Vector2 anchorPos;
            if (!notepad.TryGetActionBarScreenPos(cam, out anchorPos))
            {
                Hide();
                return;
            }

            EnsureBuilt(parent);
            ApplyLabelsAndLayout(notepad, langCode, anchorPos);
        }

        internal bool TryHandlePointer(
            DeskNotepadRig notepad,
            Vector2 mouseScreenPos,
            bool mouseDown,
            string langCode,
            out string tooltip)
        {
            tooltip = null;
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled || !notepad.IsNotNull())
                return false;

            ReadAvailableActions(notepad);

            int hoveredIdx = -1;
            for (int i = 0; i < ButtonCount; i++)
            {
                bool hit = RectTransformUtility.RectangleContainsScreenPoint(btnRects[i], mouseScreenPos, null);
                if (hit)
                    hoveredIdx = i;
                ApplyButtonVisual(i, btnEnabled[i], hit, notepad.IsRecording);
            }

            if (hoveredIdx < 0)
                return false;

            tooltip = notepad.EditsManualDraft && NotepadActionBarLabels.IsPageButton(hoveredIdx)
                ? NotepadActionBarLabels.FormatDraftTooltip(langCode, hoveredIdx)
                : NotepadActionBarLabels.FormatButtonTooltip(langCode, hoveredIdx, notepad.IsRecording, notepad.IsFocusedInHands);
            if (mouseDown && btnEnabled[hoveredIdx])
                InvokeButtonAction(notepad, hoveredIdx);
            return true;
        }

        /// <summary>The point is on (or within a few pixels of) a visible button of the bar.</summary>
        internal bool IsPointerOverButtons(Vector2 screenPt)
        {
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled)
                return false;
            const float pad = 4f;
            for (int i = 0; i < ButtonCount; i++)
            {
                RectTransform r = btnRects[i];
                if (!r.IsNotNull())
                    continue;
                Vector3 c = r.position;
                float halfW = r.rect.width * 0.5f * rootCanvas.scaleFactor + pad;
                float halfH = r.rect.height * 0.5f * rootCanvas.scaleFactor + pad;
                if (screenPt.x >= c.x - halfW && screenPt.x <= c.x + halfW && screenPt.y >= c.y - halfH && screenPt.y <= c.y + halfH)
                    return true;
            }
            return false;
        }

        /// <summary>Top edge of the bar in pixels while the pointer is on its buttons, otherwise 0.</summary>
        internal float TopUnderPointer(Vector2 screenPt)
        {
            return IsPointerOverButtons(screenPt)
                ? panelRect.position.y + panelRect.sizeDelta.y * 0.5f * rootCanvas.scaleFactor
                : 0f;
        }

        private void ReadAvailableActions(DeskNotepadRig notepad)
        {
            bool draft = notepad.EditsManualDraft;
            btnEnabled[0] = !notepad.IsAnimating;
            btnEnabled[1] = draft ? notepad.CanCommandDraft('<') : notepad.CanFlipBackward;
            btnEnabled[2] = draft ? notepad.CanCommandDraft('>') : notepad.CanFlipForward;
            btnEnabled[3] = draft || notepad.CanTearCurrent;
            btnEnabled[4] = true;
        }

        internal void Hide()
        {
            isVisible = false;
            hoverLinger = 0f;
            if (rootCanvas.IsNotNull() && rootCanvas.enabled)
                rootCanvas.enabled = false;
        }

        private void ApplyLabelsAndLayout(DeskNotepadRig notepad, string langCode, Vector2 anchorPos)
        {
            // Sizes are overlay units; the canvas turns them into pixels.
            float scale = OverlayStyle.Scale();
            rootCanvas.scaleFactor = scale;
            string recText, prevText, nextText, tearText, handText;
            NotepadActionBarLabels.ResolveButtons(
                langCode, notepad.IsRecording, notepad.IsFocusedInHands,
                out recText, out prevText, out nextText, out tearText, out handText);
            if (notepad.EditsManualDraft)
                NotepadActionBarLabels.ResolveDraftButtons(langCode, out prevText, out nextText, out tearText);

            btnLabels[0].text = recText;
            btnLabels[1].text = prevText;
            btnLabels[2].text = nextText;
            btnLabels[3].text = tearText;
            btnLabels[4].text = handText;

            const float gap = 6f;
            const float btnH = 28f;
            float wRec = Mathf.Clamp(btnLabels[0].preferredWidth + 24f, 148f, 224f);
            float wHand = Mathf.Clamp(btnLabels[4].preferredWidth + 22f, 88f, 132f);
            float row1W = wRec + gap + wHand;

            float wPrev = Mathf.Clamp(btnLabels[1].preferredWidth + 22f, 76f, 118f);
            float wNext = Mathf.Clamp(btnLabels[2].preferredWidth + 22f, 76f, 118f);
            float wTear = Mathf.Clamp(btnLabels[3].preferredWidth + 22f, 82f, 128f);
            float row2W = wPrev + wNext + wTear + gap * 2f;

            float totalW = Mathf.Max(row1W, row2W);
            float totalH = btnH * 2f + gap;
            panelRect.sizeDelta = new Vector2(totalW, totalH);

            float leftEdge = -totalW * 0.5f;
            float row1Y = (btnH + gap) * 0.5f;
            float row2Y = -row1Y;

            // Row 1 (top): Record toggle | Pick Up / Put Down
            float r1Scale = totalW / row1W;
            float swRec = wRec * r1Scale;
            float swHand = totalW - swRec - gap;
            btnRects[0].sizeDelta = new Vector2(swRec, btnH);
            btnRects[0].anchoredPosition = new Vector2(leftEdge + swRec * 0.5f, row1Y);
            btnRects[4].sizeDelta = new Vector2(swHand, btnH);
            btnRects[4].anchoredPosition = new Vector2(leftEdge + swRec + gap + swHand * 0.5f, row1Y);

            // Row 2 (bottom): Prev | Next | Tear
            float r2Scale = totalW / row2W;
            float swPrev = wPrev * r2Scale;
            float swNext = wNext * r2Scale;
            float swTear = totalW - swPrev - swNext - gap * 2f;
            btnRects[1].sizeDelta = new Vector2(swPrev, btnH);
            btnRects[1].anchoredPosition = new Vector2(leftEdge + swPrev * 0.5f, row2Y);
            btnRects[2].sizeDelta = new Vector2(swNext, btnH);
            btnRects[2].anchoredPosition = new Vector2(leftEdge + swPrev + gap + swNext * 0.5f, row2Y);
            btnRects[3].sizeDelta = new Vector2(swTear, btnH);
            btnRects[3].anchoredPosition = new Vector2(leftEdge + swPrev + gap + swNext + gap + swTear * 0.5f, row2Y);

            float barX, barY;
            if (!NotepadActionBarLabels.TryComputeBarScreenPosition(
                    anchorPos.x / scale, anchorPos.y / scale, totalW, totalH, Screen.width / scale, Screen.height / scale, out barX, out barY))
            {
                Hide();
                return;
            }

            panelRect.position = new Vector3(barX * scale, barY * scale, 0f);
            if (!rootCanvas.enabled)
                rootCanvas.enabled = true;
            isVisible = true;
        }

        private void ApplyButtonVisual(int index, bool isEnabled, bool isHovered, bool isRecording)
        {
            if (!isEnabled)
            {
                btnBgs[index].color = BgDisabled;
                btnOutlines[index].effectColor = BorderDisabled;
                btnLabels[index].color = TextDisabled;
                return;
            }

            btnLabels[index].color = TextNormal;
            btnOutlines[index].effectColor = isHovered ? BorderHover : BorderNormal;

            if (index == 0 && isRecording)
            {
                btnBgs[index].color = isHovered ? BgRecActiveHover : BgRecActive;
                return;
            }

            if (index == 3 && isHovered)
            {
                btnBgs[index].color = BgTearHover;
                return;
            }

            btnBgs[index].color = isHovered ? BgHover : BgNormal;
        }

        private static void InvokeButtonAction(DeskNotepadRig notepad, int index)
        {
            switch (index)
            {
                case 0:
                    notepad.ToggleRecording();
                    break;
                case 1:
                    if (notepad.EditsManualDraft) notepad.CommandDraft('<');
                    else notepad.FlipBackward();
                    break;
                case 2:
                    if (notepad.EditsManualDraft) notepad.CommandDraft('>');
                    else notepad.FlipForward();
                    break;
                case 3:
                    if (notepad.EditsManualDraft) notepad.CommandDraft('\b');
                    else notepad.TearCurrentPage();
                    break;
                default:
                    notepad.ToggleHandFocus();
                    break;
            }
        }

        private bool IsPointNearPanel(Vector2 screenPt, float padPx)
        {
            if (!panelRect.IsNotNull())
                return false;
            Vector3 center = panelRect.position;
            float halfW = panelRect.sizeDelta.x * 0.5f * rootCanvas.scaleFactor + padPx;
            float halfH = panelRect.sizeDelta.y * 0.5f * rootCanvas.scaleFactor + padPx;
            return screenPt.x >= center.x - halfW && screenPt.x <= center.x + halfW
                && screenPt.y >= center.y - halfH && screenPt.y <= center.y + halfH;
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

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            RectTransform txtRect = txtGo.AddComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(6f, 2f);
            txtRect.offsetMax = new Vector2(-6f, -2f);

            label = txtGo.AddComponent<Text>();
            label.font = font;
            label.fontSize = 13;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.color = TextNormal;
            label.raycastTarget = false;
        }
    }
}
