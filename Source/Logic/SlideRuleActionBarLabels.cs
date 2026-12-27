namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Localized RU/DE/EN labels and tooltips for the MHR1 slide rule action bar and part hit zones.
    /// Intentionally contains zero digital angle or calculation readouts.
    /// </summary>
    internal static class SlideRuleActionBarLabels
    {
        internal const int ButtonCount = 8;

        internal static string ButtonLabel(string langCode, int index)
        {
            if (langCode == "ru")
                return Pick(index, "Общий", "Окно I", "Окно II", "Зажим", "Сложить", "На стол", "В футляр", "Заметки");
            if (langCode == "de")
                return Pick(index, "Gesamt", "Fenster I", "Fenster II", "Klemme", "Null", "Tisch", "Etui", "Notizen");
            return Pick(index, "Overview", "Window I", "Window II", "Clamp", "Zero", "Desk", "Stow", "Notes");
        }

        internal static string ButtonTooltip(string langCode, int index, bool locked)
        {
            if (langCode == "ru")
            {
                if (index == 3)
                    return locked ? "Отпустить зажим цилиндра [ЛКМ / L]" : "Зажать внутренний цилиндр [ЛКМ / L]";
                return Pick(index,
                    "Общий вид линейки [ЛКМ / Q]",
                    "Приблизить окно шкалы I [ЛКМ / W]",
                    "Приблизить окно шкалы II [ЛКМ / E]",
                    string.Empty,
                    "Сложить цилиндры до упора [ЛКМ / R]",
                    "Положить линейку на стол, сохранив шкалы [ЛКМ / 5 / Esc]",
                    "Сложить и убрать линейку в футляр [ЛКМ]",
                    "Поле заметок на корпусе MHR1 [ЛКМ / T]");
            }
            if (langCode == "de")
            {
                if (index == 3)
                    return locked ? "Zylinderklemme lösen [LMT / L]" : "Innenzylinder klemmen [LMT / L]";
                return Pick(index,
                    "Gesamtansicht [LMT / Q]",
                    "Fenster I heranzoomen [LMT / W]",
                    "Fenster II heranzoomen [LMT / E]",
                    string.Empty,
                    "Zylinder zusammenschieben [LMT / R]",
                    "Rechenschieber mit Einstellung ablegen [LMT / 5 / Esc]",
                    "Zusammenschieben und ins Etui legen [LMT]",
                    "Notizfeld am MHR1-Gehäuse [LMT / T]");
            }
            if (index == 3)
                return locked ? "Release cylinder clamp [LMB / L]" : "Clamp inner cylinder [LMB / L]";
            return Pick(index,
                "Overview of slide rule [LMB / Q]",
                "Zoom to Window I [LMB / W]",
                "Zoom to Window II [LMB / E]",
                string.Empty,
                "Fold cylinders to zero [LMB / R]",
                "Set rule on desk keeping scales [LMB / 5 / Esc]",
                "Fold and stow rule in case [LMB]",
                "MHR1 sleeve scratchpad [LMB / T]");
        }

        internal static string ScratchpadTitle(string langCode)
        {
            if (langCode == "ru") return "Поле заметок MHR1";
            if (langCode == "de") return "Notizfeld MHR1";
            return "MHR1 Scratchpad";
        }

        internal static string ScratchpadEraseLabel(string langCode)
        {
            if (langCode == "ru") return "Стереть";
            if (langCode == "de") return "Löschen";
            return "Erase";
        }

        internal static string ScratchpadEraseTooltip(string langCode)
        {
            if (langCode == "ru") return "Стереть все записи на корпусе [ЛКМ]";
            if (langCode == "de") return "Alle Notizen am Gehäuse löschen [LMT]";
            return "Erase all sleeve notes [LMB]";
        }

        internal static string ScratchpadHint(string langCode)
        {
            if (langCode == "ru") return "* → °  •  Tab/Ввод ↓  •  Esc";
            if (langCode == "de") return "* → °  •  Tab/Eingabe ↓  •  Esc";
            return "* → °  •  Tab / Enter ↓  •  Esc";
        }

        internal static string ClosedCaseTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Открыть футляр MHR1 [ЛКМ / 5]";
            if (langCode == "de")
                return "MHR1-Etui öffnen [LMT / 5]";
            return "Open MHR1 case [LMB / 5]";
        }

        internal static string RestingRuleTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Взять линейку MHR1 в руки [ЛКМ / 5]";
            if (langCode == "de")
                return "MHR1-Rechenschieber aufnehmen [LMT / 5]";
            return "Pick up MHR1 slide rule [LMB / 5]";
        }

        internal static string OpenCaseTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Сложить и убрать MHR1 в футляр [ЛКМ]";
            if (langCode == "de")
                return "MHR1 zusammenschieben und ins Etui legen [LMT]";
            return "Fold and stow MHR1 in case [LMB]";
        }

        internal static string OuterCursorTooltip(string langCode)
        {
            if (langCode == "ru")
                return "Шкала I: ЛКМ — спираль, F — свободно, Ctrl — точно, Shift — быстро, ←/→ — шаг";
            if (langCode == "de")
                return "Skala I: LMT — Spirale, F — frei, Strg — fein, Shift — schnell, ←/→ — Schritt";
            return "Scale I: LMB — spiral, F — free, Ctrl — fine, Shift — fast, ←/→ — step";
        }

        internal static string InnerTubeTooltip(string langCode, bool locked)
        {
            if (langCode == "ru")
                return locked
                    ? "Внутренний цилиндр зажат [L — отпустить]"
                    : "Шкала II: ЛКМ — спираль, F — свободно, Ctrl — точно, Shift — быстро, ←/→ — шаг";
            if (langCode == "de")
                return locked
                    ? "Innenzylinder geklemmt [L — lösen]"
                    : "Skala II: LMT — Spirale, F — frei, Strg — fein, Shift — schnell, ←/→ — Schritt";
            return locked
                ? "Inner cylinder clamped [L to release]"
                : "Scale II: LMB — spiral, F — free, Ctrl — fine, Shift — fast, ←/→ — step";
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
                return "Корпус MHR1 (ПКМ — сдвиг, СКМ — Окно I/II)";
            if (langCode == "de")
                return "MHR1-Gehäuse (RMT — verschieben, MMT — Fenster I/II)";
            return "MHR1 body (RMB — pan, MMB — Window I/II)";
        }

        private static string Pick(int index, string s0, string s1, string s2, string s3, string s4, string s5, string s6, string s7)
        {
            switch (index)
            {
                case 0: return s0;
                case 1: return s1;
                case 2: return s2;
                case 3: return s3;
                case 4: return s4;
                case 5: return s5;
                case 6: return s6;
                default: return s7;
            }
        }
    }

    /// <summary>
    /// Manual pencil scratchpad matching the 8 printed rows on the MHR1 white sleeve Notizfeld.
    /// Zero digital readouts, zero coupling to SlideRuleKinematics.
    /// </summary>
    internal sealed class SlideRuleScratchpadModel
    {
        internal const int FieldCount = 8;
        internal const int MaxFieldLength = 14;
        internal static readonly string[] FieldPrefixes = { "δ =", "t =", "φ =", "b =", "x =", "y =", "Az =", "h =" };

        private readonly string[] values = { "", "", "", "", "", "", "", "" };
        private bool isOpen;
        private int activeField = -1;
        private int revision;

        internal bool IsOpen
        {
            get { return isOpen; }
        }

        internal int ActiveField
        {
            get { return activeField; }
        }

        internal bool IsEditing
        {
            get { return isOpen && activeField >= 0; }
        }

        internal int Revision
        {
            get { return revision; }
        }

        internal bool HasAnyText
        {
            get
            {
                for (int i = 0; i < FieldCount; i++)
                {
                    if (values[i].Length > 0)
                        return true;
                }
                return false;
            }
        }

        internal string GetValue(int index)
        {
            if (index < 0 || index >= FieldCount)
                return string.Empty;
            return values[index];
        }

        internal void ToggleOpen()
        {
            if (isOpen)
                Close();
            else
                Open(0);
        }

        internal void Open(int selectField = -1)
        {
            isOpen = true;
            activeField = selectField >= 0 && selectField < FieldCount ? selectField : -1;
        }

        internal void Close()
        {
            isOpen = false;
            activeField = -1;
        }

        internal void SelectField(int index)
        {
            if (index < 0 || index >= FieldCount)
            {
                activeField = -1;
                return;
            }
            isOpen = true;
            activeField = index;
        }

        internal void StopEditing()
        {
            activeField = -1;
        }

        internal void StepField(int delta)
        {
            if (!isOpen)
                return;
            int current = activeField < 0 ? 0 : activeField;
            int next = (current + delta) % FieldCount;
            if (next < 0)
                next += FieldCount;
            activeField = next;
        }

        internal bool ApplyTypedText(string input)
        {
            if (!IsEditing || string.IsNullOrEmpty(input))
                return false;
            string current = values[activeField];
            bool changed = false;
            for (int i = 0; i < input.Length && current.Length < MaxFieldLength; i++)
            {
                char mapped = NormalizeChar(input[i]);
                if (mapped == '\0')
                    continue;
                current += mapped;
                changed = true;
            }
            if (!changed)
                return false;
            values[activeField] = current;
            revision++;
            return true;
        }

        internal bool Backspace()
        {
            if (!IsEditing)
                return false;
            string current = values[activeField];
            if (current.Length == 0)
                return false;
            values[activeField] = current.Substring(0, current.Length - 1);
            revision++;
            return true;
        }

        internal bool ClearAll()
        {
            bool changed = false;
            for (int i = 0; i < FieldCount; i++)
            {
                if (values[i].Length == 0)
                    continue;
                values[i] = string.Empty;
                changed = true;
            }
            if (changed)
                revision++;
            return changed;
        }

        private static char NormalizeChar(char raw)
        {
            if (raw == '*')
                return '°';
            return IsAllowedChar(raw) ? raw : '\0';
        }

        private const string AllowedSymbols = "ЁёÄÖÜäöü.,+-/: '′°";

        private static bool IsAllowedChar(char ch)
        {
            if (ch >= '0' && ch <= '9') return true;
            if (ch >= 'A' && ch <= 'Z') return true;
            if (ch >= 'a' && ch <= 'z') return true;
            if (ch >= 'А' && ch <= 'я') return true;
            return AllowedSymbols.IndexOf(ch) >= 0;
        }
    }
}
