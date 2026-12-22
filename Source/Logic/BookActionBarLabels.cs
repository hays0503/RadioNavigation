using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    internal static class BookActionBarLabels
    {
        internal const float DeskHoverLingerSec = 0.25f;

        internal static bool StepHoverVisibility(
            bool onDesk,
            bool pointerOverBookOrBar,
            float dt,
            ref float lingerTimer)
        {
            if (!onDesk)
            {
                lingerTimer = 0f;
                return true;
            }
            if (pointerOverBookOrBar)
            {
                lingerTimer = DeskHoverLingerSec;
                return true;
            }
            if (lingerTimer > 0f)
            {
                lingerTimer = Math.Max(0f, lingerTimer - Math.Max(0f, dt));
                return lingerTimer > 0f;
            }
            return false;
        }

        internal static void Resolve(string langCode, bool onDesk, out string primary, out string secondary)
        {
            if (langCode == "ru")
            {
                primary = onDesk ? "В руки" : "На стол";
                secondary = onDesk ? "Закрыть" : null;
                return;
            }
            if (langCode == "de")
            {
                primary = onDesk ? "Aufnehmen" : "Offen ablegen";
                secondary = onDesk ? "Schließen" : null;
                return;
            }
            primary = onDesk ? "Pick up" : "Lay on desk";
            secondary = onDesk ? "Close" : null;
        }

        /// <summary>
        /// Computes on-screen bar placement. When the book lies open on the desk,
        /// returns false as soon as its spine anchor leaves the viewport instead of clamping to screen edges.
        /// </summary>
        internal static bool TryComputeBarScreenPosition(
            float anchorX,
            float anchorY,
            float barWidth,
            float screenWidth,
            float screenHeight,
            bool onDesk,
            out float outX,
            out float outY)
        {
            outX = 0f;
            outY = 0f;
            if (screenWidth <= 1f || screenHeight <= 1f)
                return false;

            if (onDesk)
            {
                const float marginX = 24f;
                const float marginY = 12f;
                if (anchorX < marginX || anchorX > screenWidth - marginX
                    || anchorY < marginY || anchorY > screenHeight - marginY)
                {
                    return false;
                }
            }

            float halfW = barWidth * 0.5f + 12f;
            float maxX = Math.Max(halfW, screenWidth - halfW);
            float maxY = Math.Max(28f, screenHeight - 46f);
            outX = Clamp(anchorX, halfW, maxX);
            outY = Clamp(anchorY, 28f, maxY);
            return true;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

}
