using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Sight-line colour (author decisions 2026-09-22 and 2026-12-23): a thin
    /// BLACK line on the light sky of day and twilight, dim greenish luminous
    /// paint ("светомасса") on the dark sky of night. Pure, no Unity state —
    /// the renderer just assigns the returned colour.
    /// </summary>
    public static class SextantSightLineColor
    {
        /// <summary>Daytime: thin black, slightly transparent.</summary>
        public static readonly Color Day = new Color(0f, 0f, 0f, 0.55f);

        /// <summary>Night: greenish luminous paint, dim enough not to outshine
        /// the stars (0.12 of the light of the first version).</summary>
        public static readonly Color Night = new Color(0.20f, 0.385f, 0.24f, 0.85f);

        /// <summary>
        /// Below this Sun altitude the paint shows, above it the line is black.
        /// The paint is as bright as the twilight sky, so a gradual change would
        /// hide the line for many minutes. Against the sky measured in the game
        /// at -14 degrees both colours stand out equally, so the line changes
        /// there at once; at -12 the paint is still lost in the glow.
        /// </summary>
        public const float PaintBelowSunDeg = -14f;

        /// <summary>Colour for the Sun's altitude in degrees. The line gains
        /// opacity through the game's twilight (TOD_Sky.LerpValue).</summary>
        public static Color For(float sunAltitudeDeg)
        {
            Color color = sunAltitudeDeg > PaintBelowSunDeg ? Day : Night;
            color.a = Mathf.Lerp(Day.a, Night.a, Mathf.InverseLerp(3.5f, -7f, sunAltitudeDeg));
            return color;
        }
    }
}
