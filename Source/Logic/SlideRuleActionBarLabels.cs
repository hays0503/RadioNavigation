namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Localized RU/DE/EN labels and tooltips for the MHR1 slide rule action bar and part hit zones.
    /// Intentionally contains zero digital angle or calculation readouts.
    /// </summary>
    internal static class SlideRuleActionBarLabels
    {
        internal static string ButtonLabel(string langCode, int index)
        {
            if (langCode == "ru")
                return Pick(index, "Общий", "Окно I", "Окно II", "Зажим", "В футляр");
            if (langCode == "de")
                return Pick(index, "Gesamt", "Fenster I", "Fenster II", "Klemme", "Ins Etui");
            return Pick(index, "Overview", "Window I", "Window II", "Clamp", "Stow");
        }

        internal static string ButtonTooltip(string langCode, int index, bool locked)
        {
            if (langCode == "ru")
            {
                if (index == 3)
                    return locked ? "Отпустить зажим цилиндра [ЛКМ / L]" : "Зажать внутренний цилиндр [ЛКМ / L]";
                return Pick(index,
                    "Общий вид линейки [ЛКМ]",
                    "Приблизить окно шкалы I [ЛКМ]",
                    "Приблизить окно шкалы II [ЛКМ]",
                    string.Empty,
                    "Сложить и убрать линейку в футляр [ЛКМ / Esc]");
            }
            if (langCode == "de")
            {
                if (index == 3)
                    return locked ? "Zylinderklemme lösen [LMT / L]" : "Innenzylinder klemmen [LMT / L]";
                return Pick(index,
                    "Gesamtansicht [LMT]",
                    "Fenster I heranzoomen [LMT]",
                    "Fenster II heranzoomen [LMT]",
                    string.Empty,
                    "Zusammenschieben und ins Etui legen [LMT / Esc]");
            }
            if (index == 3)
                return locked ? "Release cylinder clamp [LMB / L]" : "Clamp inner cylinder [LMB / L]";
            return Pick(index,
                "Overview of slide rule [LMB]",
                "Zoom to Window I [LMB]",
                "Zoom to Window II [LMB]",
                string.Empty,
                "Fold and stow rule in case [LMB / Esc]");
        }

        internal static string ClosedCaseTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Открыть футляр MHR1 [ЛКМ / 5]";
            if (langCode == "de")
                return "MHR1-Etui öffnen [LMT / 5]";
            return "Open MHR1 case [LMB / 5]";
        }

        internal static string OuterCursorTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Шкала I: ЛКМ — вдоль спирали, Alt — свободно, Ctrl — точно";
            if (langCode == "de")
                return "Skala I: LMT — Spirale, Alt — frei, Strg — fein";
            return "Scale I: LMB — spiral, Alt — free, Ctrl — fine";
        }

        internal static string InnerTubeTooltip(string langCode, bool locked)
        {
            if (langCode == "ru")
                return locked
                    ? "Внутренний цилиндр зажат [L — отпустить]"
                    : "Шкала II: ЛКМ — вдоль спирали, Alt — свободно, Ctrl — точно";
            if (langCode == "de")
                return locked
                    ? "Innenzylinder geklemmt [L — lösen]"
                    : "Skala II: LMT — Spirale, Alt — frei, Strg — fein";
            return locked
                ? "Inner cylinder clamped [L to release]"
                : "Scale II: LMB — spiral, Alt — free, Ctrl — fine";
        }

        internal static string LockingKnobTooltip(string langCode, bool locked)
        {
            if (langCode == "ru")
                return locked ? "Зажим (зажат) [ЛКМ / L]" : "Зажим (отпущен) [ЛКМ / L]";
            if (langCode == "de")
                return locked ? "Klemme (fest) [LMT / L]" : "Klemme (lose) [LMT / L]";
            return locked ? "Clamp (locked) [LMB / L]" : "Clamp (released) [LMB / L]";
        }

        internal static string BaseGripTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Корпус MHR1 (ПКМ — сдвиг)";
            if (langCode == "de")
                return "MHR1-Gehäuse (RMT — verschieben)";
            return "MHR1 body (RMB — pan)";
        }

        private static string Pick(int index, string s0, string s1, string s2, string s3, string s4)
        {
            switch (index)
            {
                case 0: return s0;
                case 1: return s1;
                case 2: return s2;
                case 3: return s3;
                default: return s4;
            }
        }
    }
}
