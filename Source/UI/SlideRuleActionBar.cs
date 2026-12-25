using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Compact dark-brass button bar shown along the bottom edge while the MHR1 slide rule is
    /// held in hands: Overview, Window I, Window II, Clamp, and Stow back into the wooden case.
    /// Intentionally shows zero digital angle or calculation readouts.
    /// </summary>
    internal sealed class SlideRuleActionBar
    {
        private const int ButtonCount = 5;
        private const float BarBottomY = 44f;
        private const float ButtonHeight = 30f;
        private const float ButtonGap = 6f;

        private static readonly Color BgNormal = OverlayStyle.Panel;
        private static readonly Color BgHover = new Color(0.24f, 0.20f, 0.12f, 0.96f);
        private static readonly Color BgActive = new Color(0.30f, 0.23f, 0.10f, 0.96f);
        private static readonly Color BorderNormal = OverlayStyle.Border;
        private static readonly Color BorderHover = new Color(0.96f, 0.84f, 0.54f, 1.00f);
        private static readonly Color BorderActive = new Color(0.88f, 0.72f, 0.36f, 1.00f);
        private static readonly Color TextNormal = OverlayStyle.Ink;

        private Canvas rootCanvas;
        private RectTransform barRect;
        private readonly RectTransform[] btnRects = new RectTransform[ButtonCount];
        private readonly Image[] btnBgs = new Image[ButtonCount];
        private readonly Outline[] btnOutlines = new Outline[ButtonCount];
        private readonly Text[] btnLabels = new Text[ButtonCount];
        private bool isVisible;

        internal void EnsureBuilt(Transform parent)
        {
            if (rootCanvas.IsNotNull())
                return;

            GameObject canvasGo = new GameObject("RadioNav_SlideRuleActionBar");
            canvasGo.transform.SetParent(parent, false);
            rootCanvas = canvasGo.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 10018;
            rootCanvas.enabled = false;

            GameObject barGo = new GameObject("Bar");
            barGo.transform.SetParent(canvasGo.transform, false);
            barRect = barGo.AddComponent<RectTransform>();
            barRect.anchorMin = Vector2.zero;
            barRect.anchorMax = Vector2.zero;
            barRect.pivot = new Vector2(0.5f, 0.5f);
            barRect.sizeDelta = new Vector2(460f, 34f);

            Font font = OverlayStyle.Font();
            for (int i = 0; i < ButtonCount; i++)
                BuildButton(barGo.transform, "Btn_" + i, font, i);
        }

        internal void SyncAndLayout(Transform parent, SlideRuleRig rig, bool allowUi, string langCode)
        {
            if (!allowUi || !rig.IsNotNull() || !rig.IsActiveForReader)
            {
                Hide();
                return;
            }

            EnsureBuilt(parent);
            float scale = OverlayStyle.Scale();
            rootCanvas.scaleFactor = scale;

            float totalW = 0f;
            float[] widths = new float[ButtonCount];
            for (int i = 0; i < ButtonCount; i++)
            {
                btnLabels[i].text = SlideRuleActionBarLabels.ButtonLabel(langCode, i);
                widths[i] = Mathf.Clamp(btnLabels[i].preferredWidth + 24f, 76f, 132f);
                totalW += widths[i];
                if (i > 0)
                    totalW += ButtonGap;
            }

            barRect.sizeDelta = new Vector2(totalW, 34f);
            float cursorX = -totalW * 0.5f;
            for (int i = 0; i < ButtonCount; i++)
            {
                btnRects[i].sizeDelta = new Vector2(widths[i], ButtonHeight);
                btnRects[i].anchoredPosition = new Vector2(cursorX + widths[i] * 0.5f, 0f);
                cursorX += widths[i] + ButtonGap;
                ApplyButtonVisual(i, IsButtonActive(rig, i), false);
            }

            barRect.position = new Vector3(Screen.width * 0.5f, BarBottomY * scale, 0f);
            if (!rootCanvas.enabled)
                rootCanvas.enabled = true;
            isVisible = true;
        }

        internal bool TryHandlePointer(
            SlideRuleRig rig,
            Vector2 mouseScreenPos,
            bool mouseDown,
            string langCode,
            out string tooltip)
        {
            tooltip = null;
            if (!isVisible || !rootCanvas.IsNotNull() || !rootCanvas.enabled || !rig.IsNotNull())
                return false;

            int hitIndex = -1;
            for (int i = 0; i < ButtonCount; i++)
            {
                bool hovered = RectTransformUtility.RectangleContainsScreenPoint(btnRects[i], mouseScreenPos, null);
                ApplyButtonVisual(i, IsButtonActive(rig, i), hovered);
                if (hovered)
                    hitIndex = i;
            }

            if (hitIndex < 0)
                return false;

            tooltip = SlideRuleActionBarLabels.ButtonTooltip(langCode, hitIndex, rig.Locked);
            if (mouseDown)
                InvokeButton(rig, hitIndex);
            return true;
        }

        internal void Hide()
        {
            isVisible = false;
            if (rootCanvas.IsNotNull() && rootCanvas.enabled)
                rootCanvas.enabled = false;
        }

        private static bool IsButtonActive(SlideRuleRig rig, int index)
        {
            if (index == 0) return rig.ViewFocus == SlideRuleViewFocus.Overview;
            if (index == 1) return rig.ViewFocus == SlideRuleViewFocus.WindowI;
            if (index == 2) return rig.ViewFocus == SlideRuleViewFocus.WindowII;
            if (index == 3) return rig.Locked;
            return false;
        }

        private static void InvokeButton(SlideRuleRig rig, int index)
        {
            if (index == 0) rig.SetFocus(SlideRuleViewFocus.Overview);
            else if (index == 1) rig.SetFocus(SlideRuleViewFocus.WindowI);
            else if (index == 2) rig.SetFocus(SlideRuleViewFocus.WindowII);
            else if (index == 3) rig.ToggleLock();
            else if (index == 4) rig.ReturnToCase();
        }

        private void ApplyButtonVisual(int index, bool active, bool hovered)
        {
            Color bg = BgNormal;
            Color border = BorderNormal;
            if (hovered)
            {
                bg = BgHover;
                border = BorderHover;
            }
            else if (active)
            {
                bg = BgActive;
                border = BorderActive;
            }
            if (btnBgs[index].IsNotNull())
                btnBgs[index].color = bg;
            if (btnOutlines[index].IsNotNull())
                btnOutlines[index].effectColor = border;
        }

        private void BuildButton(Transform parent, string name, Font font, int index)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);

            Image bg = go.AddComponent<Image>();
            bg.color = BgNormal;
            bg.raycastTarget = false;

            Outline outline = go.AddComponent<Outline>();
            outline.effectColor = BorderNormal;
            outline.effectDistance = new Vector2(1f, -1f);

            GameObject textGo = new GameObject("Label");
            textGo.transform.SetParent(go.transform, false);
            RectTransform tRect = textGo.AddComponent<RectTransform>();
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = new Vector2(6f, 2f);
            tRect.offsetMax = new Vector2(-6f, -2f);

            Text label = textGo.AddComponent<Text>();
            label.font = font;
            label.fontSize = 13;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = TextNormal;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            btnRects[index] = rect;
            btnBgs[index] = bg;
            btnOutlines[index] = outline;
            btnLabels[index] = label;
        }
    }
}
