using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Picks the player-visible variant by UBOAT's language name; every other language reads English.</summary>
    internal static class GameText
    {
        internal static T Pick<T>(string language, T russian, T german, T english)
        {
            if (IsRussian(language))
                return russian;
            return IsGerman(language) ? german : english;
        }

        internal static bool IsRussian(string language)
        {
            return string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGerman(string language)
        {
            return string.Equals(language, "German", StringComparison.OrdinalIgnoreCase);
        }
    }
}
