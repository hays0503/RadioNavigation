using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The pointer tooltip of the radio desk. Same type, size, colours and wrapping as the
    /// pointer hint of the Enigma mod, which shares the desk and the screen with it.
    /// </summary>
    internal sealed class DeskTooltip
    {
        private const float MaxWidth = 440f;
        private const float MinWidth = 110f;
        private const float PadX = 10f;
        private const float PadY = 6f;

        private readonly string canvasName;
        private Canvas canvas;
        private RectTransform box;
        private Text label;

        internal DeskTooltip(string canvasName)
        {
            this.canvasName = canvasName;
        }

        /// <param name="clearTop">Top edge in pixels of the buttons under the pointer; the text
        /// goes above them so it never hides a neighbouring button. 0 when there are none.</param>
        internal void Show(Transform parent, string text, Color color, bool centered, float clearTop = 0f)
        {
            EnsureBuilt(parent);
            float scale = OverlayStyle.Scale();
            float padX = PadX * scale;
            float padY = PadY * scale;
            label.text = text;
            label.color = color;
            label.fontSize = OverlayStyle.TextPixels(scale);

            float maxW = Mathf.Min(MaxWidth * scale, Screen.width - 24f);
            float width = Mathf.Clamp(label.preferredWidth + padX * 2f + 4f, MinWidth * scale, maxW);
            // The wrapped height follows from the final text width, not from the previous text.
            label.rectTransform.sizeDelta = new Vector2(width - padX * 2f, 1f);
            float height = Mathf.Max(26f * scale, Mathf.Ceil(label.preferredHeight) + padY * 2f);
            label.rectTransform.anchoredPosition = new Vector2(padX, -padY);
            label.rectTransform.sizeDelta = new Vector2(width - padX * 2f, height - padY * 2f);
            box.sizeDelta = new Vector2(width, height);
            box.position = centered
                ? new Vector3((Screen.width - width) * 0.5f, 60f * scale, 0f)
                : BesidePointer(Input.mousePosition, clearTop, width, height, scale);
            if (!canvas.enabled)
                canvas.enabled = true;
        }

        internal void Hide()
        {
            if (canvas.IsNotNull() && canvas.enabled)
                canvas.enabled = false;
        }

        private static Vector3 BesidePointer(Vector3 pointer, float clearTop, float width, float height, float scale)
        {
            float x = Mathf.Clamp(pointer.x + 16f * scale, 8f, Screen.width - width - 8f);
            float above = clearTop + 6f * scale;
            if (clearTop > 0f && above + height <= Screen.height - 8f)
                return new Vector3(x, above, 0f);
            float y = pointer.y - height - 14f * scale;
            if (y < 8f)
                y = Mathf.Min(Screen.height - height - 8f, pointer.y + 18f * scale);
            return new Vector3(x, y, 0f);
        }

        private void EnsureBuilt(Transform parent)
        {
            if (canvas.IsNotNull())
                return;

            GameObject canvasGo = new GameObject(canvasName, typeof(RectTransform));
            canvasGo.transform.SetParent(parent, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above the desk action bars (10018, 10019), as the Enigma hint is above its guide.
            canvas.sortingOrder = 10050;

            GameObject boxGo = new GameObject("Box", typeof(RectTransform));
            boxGo.transform.SetParent(canvasGo.transform, false);
            box = boxGo.GetComponent<RectTransform>();
            box.anchorMin = Vector2.zero;
            box.anchorMax = Vector2.zero;
            box.pivot = Vector2.zero;
            OverlayStyle.AddPanel(boxGo);

            label = UIElementFactory.CreateLabel(boxGo.transform, "Text", "");
            label.alignment = TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.supportRichText = false;
            label.raycastTarget = false;
        }
    }
}
