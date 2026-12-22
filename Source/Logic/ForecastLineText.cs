using System;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Assembled forecast line plus the triple membership (the readout
    /// marks those rows with a star).</summary>
    internal struct ForecastLine
    {
        public string Text;
        public bool HasTriple;
        public string TripleA;
        public string TripleB;
        public string TripleC;
    }

    /// <summary>
    /// Bodies-readout forecast line (2026-09-22): the twilight boundary plus
    /// the best PAIR or, when a triple exists, the best TRIPLE — never both.
    /// The column is 440 units (≈70 characters at font 11) and does not wrap,
    /// so the triple goes on its own line. Pure, no Unity — unit-tested offline.
    /// </summary>
    internal static class ForecastLineText
    {
        /// <summary>"Пара: A+B (ΔAz 87°) в 21:10" (or English equivalent).</summary>
        public static string PairSegment(string a, string b, double sepDeg, DateTime whenUtc)
        {
            return PairSegment(a, b, sepDeg, whenUtc, "Russian");
        }

        public static string PairSegment(string a, string b, double sepDeg, DateTime whenUtc, string language)
        {
            return GameText.Pick(language, "Пара", "Paar", "Pair") + ": " + a + "+" + b + " (ΔAz "
                + Math.Round(sepDeg).ToString("F0", CultureInfo.InvariantCulture) + "\u00B0) "
                + GameText.Pick(language, "в", "um", "at") + " " + whenUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>"Тройка: A+B+C (мин 60°) в 21:10" (or English equivalent).</summary>
        public static string TripleSegment(string a, string b, string c, double minSepDeg,
            DateTime whenUtc)
        {
            return TripleSegment(a, b, c, minSepDeg, whenUtc, "Russian");
        }

        public static string TripleSegment(string a, string b, string c, double minSepDeg,
            DateTime whenUtc, string language)
        {
            return GameText.Pick(language, "Тройка", "Dreier", "Triple") + ": " + a + "+" + b + "+" + c + " (" + GameText.Pick(language, "мин", "min", "min") + " "
                + Math.Round(minSepDeg).ToString("F0", CultureInfo.InvariantCulture) + "\u00B0) "
                + GameText.Pick(language, "в", "um", "at") + " " + whenUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>Twilight prefix ("Ночь до 18:56" / "Night until 18:56"), or "" when unknown.</summary>
        public static string TwilightSegment(bool night, bool found, DateTime boundaryUtc)
        {
            return TwilightSegment(night, found, boundaryUtc, "Russian");
        }

        public static string TwilightSegment(bool night, bool found, DateTime boundaryUtc, string language)
        {
            if (!found)
                return "";
            string phase = night
                ? GameText.Pick(language, "Ночь", "Nacht", "Night")
                : GameText.Pick(language, "Сумерки", "Dämmerung", "Twilight");
            return phase + " " + GameText.Pick(language, "до", "bis", "until") + " "
                + boundaryUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Assembles the forecast line. A triple always replaces the pair (the
        /// column cannot hold both) and sits on its own line; otherwise the
        /// twilight and the pair share one line with the " · " glue.
        /// </summary>
        public static ForecastLine Compose(string twilight, string triple, string pair,
            string tripleA, string tripleB, string tripleC)
        {
            var line = new ForecastLine();
            bool hasTriple = !string.IsNullOrEmpty(triple);
            line.HasTriple = hasTriple;
            line.TripleA = tripleA;
            line.TripleB = tripleB;
            line.TripleC = tripleC;

            if (hasTriple)
            {
                line.Text = string.IsNullOrEmpty(twilight) ? triple : twilight + "\n" + triple;
                return line;
            }

            if (string.IsNullOrEmpty(pair))
            {
                line.Text = twilight ?? "";
                return line;
            }

            line.Text = string.IsNullOrEmpty(twilight) ? pair : twilight + " \u00B7 " + pair;
            return line;
        }
    }
}
