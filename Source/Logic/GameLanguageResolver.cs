using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Data;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Unified game-language lookup for runtime UI callers: queries UBOAT's
    /// injected <see cref="ILocale"/> and <see cref="Locale"/> singletons first,
    /// then falls back to <see cref="RadioLocale.GetCurrentLanguage"/>.
    /// </summary>
    internal static class GameLanguageResolver
    {
        internal static string GetCurrentLanguage()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            ILocale loc = framework?.GetInstance<ILocale>();
            if (loc != null && !string.IsNullOrEmpty(loc.Language))
                return loc.Language;

            Locale concrete = framework?.GetInstance<Locale>();
            if (concrete != null && !string.IsNullOrEmpty(concrete.Language))
                return concrete.Language;

            return RadioLocale.GetCurrentLanguage();
        }
    }
}
