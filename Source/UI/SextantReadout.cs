using System;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Reading-column text behind SextantController (P5.4 slice 4d, SRP):
    /// arc readout with an emit-only-on-change latch, shade-filter label
    /// assembly and the other captions around the ocular, in the game's
    /// language. Optical transmission belongs to SextantShadeFilter;
    /// the decisions live here and run offline in SextantReadoutTests.
    /// Pure C#.
    /// </summary>
    public sealed class SextantReadout
    {
        private double lastFormattedArc = double.MinValue;

        public void Reset()
        {
            lastFormattedArc = double.MinValue;
        }

        public bool TryUpdateArc(double arcAngle, bool force, out string text)
        {
            double q = SextantArc.Quantize(arcAngle);
            if (!force && Math.Abs(q - lastFormattedArc) <= 1e-9)
            {
                text = null;
                return false;
            }
            lastFormattedArc = q;
            text = SextantArc.Format(q);
            return true;
        }

        public static string FormatFilters(int leftCount, int rightCount, string language)
        {
            if (leftCount <= 0 && rightCount <= 0)
                return "";
            StringBuilder sb = new StringBuilder(GameText.Pick(language, "ФИЛЬТР ", "FILTER ", "SHADE "));
            if (leftCount > 0)
                sb.Append(GameText.Pick(language, "Л", "L", "L")).Append(leftCount).Append(" ");
            if (rightCount > 0)
                sb.Append(GameText.Pick(language, "П", "R", "R")).Append(rightCount);
            return sb.ToString().TrimEnd();
        }

        /// <summary>Lens state: empty while the glass is swung out.</summary>
        public static string FormatLens(bool lensOn, float lengthDeg, string language)
        {
            if (!lensOn)
                return "";
            return GameText.Pick(language, "Линза ", "Linse ", "Lens ") + lengthDeg.ToString("0.00",
                System.Globalization.CultureInfo.InvariantCulture) + "\u00B0";
        }

        /// <summary>Filters plus the lens, one above the other: on one line the
        /// caption ran into the sight card.</summary>
        public static string FormatFiltersAndLens(int leftCount, int rightCount,
            bool lensOn, float lengthDeg, string language)
        {
            string filters = FormatFilters(leftCount, rightCount, language);
            string lens = FormatLens(lensOn, lengthDeg, language);
            if (filters.Length == 0)
                return lens;
            return lens.Length == 0 ? filters : filters + "\n" + lens;
        }

        /// <summary>Warning under the ocular while the glare hurts the eyes.</summary>
        public static string PainMessage(string language)
        {
            return GameText.Pick(language,
                "НЕ МОГУ, ГЛАЗАМ БОЛЬНО — УСТАНОВИТЕ ФИЛЬТР",
                "ZU HELL, DIE AUGEN SCHMERZEN — FILTER EINSETZEN",
                "TOO BRIGHT, MY EYES HURT — SET A SHADE");
        }

        /// <summary>Name-line hint while time compression freezes identification.</summary>
        public static string TimeCompressionHint(string language)
        {
            return GameText.Pick(language, "Ускорение >×4", "Zeitraffer >×4", "Time ×4+ — no sights");
        }

        /// <summary>Name-line hint while the hold builds: "Name 1.2/2.5s".</summary>
        public static string PendingHint(string bodyName, float heldSeconds, string language)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1:F1}/2.5{2}", bodyName, heldSeconds, GameText.Pick(language, "с", "s", "s"));
        }
    }
}
