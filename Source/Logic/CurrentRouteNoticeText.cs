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
        internal const string UnreachableDe = "Strömung: Kurs nicht zu halten, Boot treibt von der Kurslinie ab";
        internal const string UnreachableEn = "Current: unable to hold course, drifting off track";

        internal static string UnreachableFor(string language)
        {
            return GameText.Pick(language, Unreachable, UnreachableDe, UnreachableEn);
        }

        internal static string Corrected(float etaSeconds)
        {
            return Corrected(etaSeconds, "Russian");
        }

        internal static string Corrected(float etaSeconds, string language)
        {
            int minutes = Minutes(etaSeconds);
            string resumed = GameText.Pick(
                language,
                "Течение: поправка курса возобновлена",
                "Strömung: Kurskorrektur wieder aufgenommen",
                "Current: course correction resumed");
            if (minutes == 0)
                return resumed;
            return resumed + GameText.Pick(language, ", до точки ~", ", Ankunft in ~", ", ETA ~")
                + minutes + GameText.Pick(language, " мин", " min", " min");
        }

        internal static int Minutes(float seconds)
        {
            double minutes = Math.Round(seconds / 60.0);
            return seconds > 0f && minutes <= int.MaxValue ? Math.Max(1, (int)minutes) : 0;
        }
    }
}
