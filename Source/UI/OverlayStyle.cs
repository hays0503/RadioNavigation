using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// One look for everything the mod writes over the picture: typeface, size and colours.
    /// The values are those of the Enigma mod (FunkraumHoverPopup, FunkraumGuide): both mods
    /// label the same radio desk.
    /// </summary>
    internal static class OverlayStyle
    {
        internal static readonly Color Panel = new Color(0.065f, 0.082f, 0.074f, 0.92f);
        internal static readonly Color Border = new Color(0.62f, 0.52f, 0.34f, 0.72f);
        internal static readonly Color Ink = new Color(0.965f, 0.943f, 0.835f, 1f);

        /// <summary>Text size on the 1920x1080 reference canvases, equal to TextPixels there.</summary>
        internal const int ReferenceTextSize = 19;

        private const float TextUnits = 13.5f;
        private static readonly string[] FontNames = { "Segoe UI", "Arial", "Liberation Sans", "DejaVu Sans" };
        // The hand of the notepad and the sight logbook (Tools/build-notepad-assets.py).
        private static readonly string[] PencilNames = { "Segoe Print", "Segoe UI", "Arial", "Liberation Sans", "DejaVu Sans" };
        private static Font font;
        private static Font pencil;

        /// <summary>
        /// Legacy UI.Text font. An OS font, because TMP dynamic font assets did not pull Cyrillic
        /// glyphs from it (in-game 2026-08-26); the built-in font only stands in for a missing one.
        /// </summary>
        internal static Font Font()
        {
            if (font.IsNull())
                font = Load(FontNames);
            return font;
        }

        /// <summary>The navigator's handwriting, for what is written down rather than printed.</summary>
        internal static Font Pencil()
        {
            if (pencil.IsNull())
                pencil = Load(PencilNames);
            return pencil;
        }

        /// <summary>Text.lineSpacing that gives a 1.15 em line pitch whatever the typeface's own.</summary>
        internal static float LineSpacing(Font typeface)
        {
            return typeface.lineHeight > 0 ? 1.15f * typeface.fontSize / typeface.lineHeight : 1f;
        }

        private static Font Load(string[] names)
        {
            Font loaded = UnityEngine.Font.CreateDynamicFontFromOSFont(names, 16);
            if (loaded.IsNull())
            {
                Debug.LogWarning("[RadioNav] no OS font for the overlay, falling back to the built-in font");
                loaded = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            return loaded;
        }

        /// <summary>Screen pixels per overlay unit: 1.42 at 1080p, 1.89 at 1440p, 2.2 at 4K.</summary>
        internal static float Scale()
        {
            return Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 760f), 0.75f, 2.2f);
        }

        internal static int TextPixels(float scale)
        {
            return Mathf.RoundToInt(TextUnits * scale);
        }

        /// <summary>Gives a rect the dark panel with the thin brass outline.</summary>
        internal static void AddPanel(GameObject target)
        {
            Image fill = target.AddComponent<Image>();
            fill.color = Panel;
            fill.raycastTarget = false;
            Outline outline = target.AddComponent<Outline>();
            outline.effectColor = Border;
            outline.effectDistance = new Vector2(1f, -1f);
        }
    }
}
