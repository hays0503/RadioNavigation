using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Player-visible text for the route notices. Kept separate from the
    /// runtime so the wording and the ETA rounding are unit-tested.
    /// </summary>
    internal static class CurrentRouteNoticeText
    {
        internal const string Unreachable = "Течение: курс не удерживается, снос с линии";
        internal const string UnreachableEn = "Current: unable to hold course, drifting off track";

        internal static string UnreachableFor(string language)
        {
            return IsRussian(language) ? Unreachable : UnreachableEn;
        }

        internal static string Corrected(float etaSeconds)
        {
            return Corrected(etaSeconds, "Russian");
        }

        internal static string Corrected(float etaSeconds, string language)
        {
            int minutes = Minutes(etaSeconds);
            if (IsRussian(language))
            {
                if (minutes == 0)
                    return "Течение: поправка курса возобновлена";
                return "Течение: поправка курса возобновлена, до точки ~"
                    + minutes + " мин";
            }
            if (minutes == 0)
                return "Current: course correction resumed";
            return "Current: course correction resumed, ETA ~"
                + minutes + " min";
        }

        internal static int Minutes(float seconds)
        {
            double minutes = Math.Round(seconds / 60.0);
            return seconds > 0f && minutes <= int.MaxValue ? Math.Max(1, (int)minutes) : 0;
        }

        private static bool IsRussian(string language)
        {
            return string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
        }
    }
}
