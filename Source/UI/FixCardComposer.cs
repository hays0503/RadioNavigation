using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// F-Tafel worksheet card assembly behind SextantWorksheet.BuildCard.
    /// Extracted (SRP — card text is not worksheet state logic) so the
    /// title/status/calibration/sight/section composition runs offline in
    /// FixCardComposerTests. Pure C#, no Unity dependency.
    /// v2.2: body-aware sights (Sun/Moon/star), a per-sight accuracy flag
    /// for the low-precision Moon, a low-altitude caution and a game-
    /// assumptions footer (refraction/parallax/dip are not modelled).
    /// </summary>
    internal static class FixCardComposer
    {
        /// <summary>Advice under a shallow crossing angle, or null when the
        /// geometry is not shallow. Waiting only helps when both sights are the
        /// SAME body; with two bodies the navigator must pick another azimuth.</summary>
        public static string GeometryAdvice(double crossDeg, bool sameBody, FixCardWords text)
        {
            if (crossDeg >= 15.0)
                return null;
            return "<15\u00B0: " + Advice(sameBody, text);
        }

        /// <summary>Third-sight suggestion (change D): the generic advice, plus
        /// the recommended body and the smallest crossing angle to the two
        /// recorded sights when a name is available. The worksheet passes its
        /// frozen snapshot values, so this never reads the clock.</summary>
        public static string ComposeThirdSuggestion(string name, double minSeparationDeg, FixCardWords text)
        {
            if (string.IsNullOrEmpty(name))
                return text.RecommendThird;
            return text.RecommendThird + " \u2014 " + name + " (" + text.AtLeast + " "
                + System.Math.Round(minSeparationDeg).ToString("F0", CultureInfo.InvariantCulture)
                + "\u00B0)";
        }

        /// <summary>P6 cocked-hat block: the centre radius with the author's
        /// grade (≤3 NM good, 3–6 fair, &gt;6 rough), the triangle sides and
        /// its area. The radius is the visible "how good is this fix" number.</summary>
        public static string ComposeTriangle(double sideANm, double sideBNm, double sideCNm,
            double areaNm2, double radiusNm, FixCardWords text)
        {
            string grade;
            if (radiusNm <= 3.0)
                grade = text.Good;
            else if (radiusNm <= 6.0)
                grade = text.Fair;
            else
                grade = text.Rough;

            var sb = new StringBuilder(96);
            sb.Append(text.Triangle).Append(" R ")
              .Append(Format1(radiusNm)).Append(" NM \u2014 ").Append(grade);
            sb.Append('\n').Append(text.Sides).Append(' ')
              .Append(Format1(sideANm)).Append('/')
              .Append(Format1(sideBNm)).Append('/')
              .Append(Format1(sideCNm)).Append(" NM");
            sb.Append('\n').Append(text.Area).Append(' ')
              .Append(Format1(areaNm2)).Append(" NM\u00B2");
            return sb.ToString();
        }

        /// <summary>Instrument index error line (P6): "ИП +0.4′".</summary>
        public static string ComposeIndexError(double indexErrorArcMin, FixCardWords text)
        {
            string sign = indexErrorArcMin >= 0.0 ? "+" : "\u2212";
            return text.IndexError + " " + sign
                + Format1(System.Math.Abs(indexErrorArcMin)) + "\u2032";
        }

        /// <summary>Refusal line for a blocked sight (P6): "ОТКЛОНЕНО: низко
        /// (&lt;10°)" etc. Empty for SightBlock.None.</summary>
        public static string ComposeBlockReason(SightBlock block, FixCardWords text)
        {
            switch (block)
            {
                case SightBlock.Low: return text.Rejected + ": " + text.BlockLow;
                case SightBlock.Daylight: return text.Rejected + ": " + text.BlockDaylight;
                case SightBlock.MoonNew: return text.Rejected + ": " + text.BlockMoonNew;
                case SightBlock.MoonSet: return text.Rejected + ": " + text.BlockMoonSet;
                default: return "";
            }
        }

        /// <summary>
        /// Two-row form of an observation (2026-09-22): a full F-Tafel block
        /// for every sight made the card ~41 lines, and in the stacked column
        /// (only ~410 units of usable height) it ran off the bottom edge. The
        /// third sight only has to show which line is off, so it uses this
        /// form — the full chain stays on №1/№2. UT is optional because
        /// simultaneous star sights share the second sight's time. Two short
        /// rows, because one would run into the sextant's angle reading.
        /// </summary>
        public static string ComposeObservationCompact(SextantObservation obs, int index,
            bool includeUt, FixCardWords text)
        {
            return ComposeObservationCompact(obs, index, includeUt, text, false);
        }

        public static string ComposeObservationCompact(SextantObservation obs, int index,
            bool includeUt, FixCardWords text, bool manualReduction)
        {
            var sb = new StringBuilder(96);
            sb.Append(text.Number).Append(index.ToString(CultureInfo.InvariantCulture))
              .Append(' ').Append(text.BodyName(obs));
            if (includeUt)
                sb.Append(" UT ").Append(obs.Utc.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            if (manualReduction)
                sb.Append(" Az ").Append(SightLogbookText.ManualPlaceholder);
            else
                sb.Append(" Az ").Append(Format1(obs.AzDeg));
            sb.Append("\nhb ").Append(SextantDmFormat.FormatDm(obs.HoDeg));
            if (obs.SolarReductionVersion == 1)
                sb.Append(" F VIII");
            if (manualReduction)
            {
                sb.Append(" h1 ").Append(SightLogbookText.ManualPlaceholder).Append(" a -");
                return sb.ToString();
            }
            sb.Append(" h1 ").Append(SextantDmFormat.FormatDm(obs.HcDeg));
            sb.Append(" a ").Append(obs.InterceptNm >= 0 ? "+" : "\u2212")
              .Append(Format1(System.Math.Abs(obs.InterceptNm))).Append(" NM");
            return sb.ToString();
        }

        /// <summary>Status line after a sight went into the given slot.</summary>
        public static string ComposeRecorded(int index, FixCardWords text)
        {
            return SightTitle(index, text) + " " + text.Recorded;
        }

        private static string SightTitle(int index, FixCardWords text)
        {
            return text.Sight + " " + text.Number + index.ToString(CultureInfo.InvariantCulture);
        }

        private static string Format1(double value)
        {
            return value.ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>Burst annotation (P6): "± 0.4′ (n=5, 1 отбр)" next to h_b —
        /// the spread of the taps taken at the recorded drum setting (a
        /// quality meter since 2026-09-22, when the recorded Ho became the
        /// drum reading itself), with the rough flag when the spread exceeds
        /// 1.0′ (swell).</summary>
        public static string ComposeBurst(double sigmaArcMin, int samples, int rejected, FixCardWords text)
        {
            var sb = new StringBuilder(32);
            sb.Append("\u00B1 ").Append(Format1(sigmaArcMin)).Append("\u2032 (n=")
              .Append(samples.ToString(CultureInfo.InvariantCulture));
            if (rejected > 0)
                sb.Append(", ").Append(rejected.ToString(CultureInfo.InvariantCulture))
                  .Append(' ').Append(text.BurstRejected);
            sb.Append(')');
            if (sigmaArcMin > SextantBurstSampler.MaxSigmaArcMin)
                sb.Append(" \u2014 ").Append(text.BurstRough);
            return sb.ToString();
        }

        /// <summary>Message for an unusable near-parallel crossing.</summary>
        public static string CoincidentMessage(bool sameBody, FixCardWords text)
        {
            return text.Coincident + " \u2014 " + Advice(sameBody, text);
        }

        private static string Advice(bool sameBody, FixCardWords text)
        {
            return sameBody ? text.AdviceTime : text.AdviceAzimuth;
        }

        /// <summary>Card assembly with the compact-observation switch
        /// (2026-09-22): the worksheet picks it when the column cannot fit the
        /// full blocks (FixCardLayout.DecideMode).</summary>
        public static string Compose(SextantObservation obs1, SextantObservation obs2,
            string sectionText, string statusLine, double calMinutes,
            bool compactObservations, FixCardWords text)
        {
            return Compose(obs1, obs2, sectionText, statusLine, calMinutes, compactObservations, text, false);
        }

        public static string Compose(SextantObservation obs1, SextantObservation obs2,
            string sectionText, string statusLine, double calMinutes,
            bool compactObservations, FixCardWords text, bool manualReduction)
        {
            StringBuilder sb = new StringBuilder(512);
            sb.Append(text.Title).Append('\n');
            if (!string.IsNullOrEmpty(statusLine))
                sb.Append(statusLine).Append('\n');
            if (System.Math.Abs(calMinutes) > 0.01)
            {
                sb.Append(text.Calibration).Append(" \u0394t ")
                  .Append(calMinutes >= 0 ? "+" : "\u2212")
                  .Append(System.Math.Abs(calMinutes).ToString("F1", CultureInfo.InvariantCulture))
                  .Append(' ').Append(text.Minutes).Append('\n');
                if (IsTableSun(obs1) || IsTableSun(obs2))
                    sb.Append(text.CalibrationNotForSun).Append('\n');
            }

            if (obs1 == null)
            {
                sb.Append(text.FirstHint).Append('\n');
                sb.Append(text.Assumptions);
                return sb.ToString();
            }
            AppendSight(sb, obs1, 1, compactObservations, text, manualReduction);
            sb.Append('\n');
            if (obs2 == null)
            {
                sb.Append('\n').Append(text.AwaitSecond).Append('\n');
                sb.Append(text.Assumptions);
                return sb.ToString();
            }
            sb.Append('\n');
            AppendSight(sb, obs2, 2, compactObservations, text, manualReduction);
            sb.Append('\n').Append('\n');

            // v1.13: the Versetzung/geometry/FIX tail is a SNAPSHOT computed
            // once when observation 2 was recorded (I key) — reopening the
            // sextant or the passage of time never recomputes it. The math
            // belongs to the two recorded sights, not to the live view.
            if (!manualReduction && sectionText != null)
                sb.Append(sectionText);
            sb.Append('\n').Append(text.Assumptions);
            return sb.ToString();
        }

        /// <summary>Appends one observation in the requested form: the full
        /// F-Tafel block, or the compact one-liner when the card must fit a
        /// small unit space (2026-09-22, FixCardLayout.DecideMode).</summary>
        private static void AppendSight(StringBuilder sb, SextantObservation obs, int index,
            bool compact, FixCardWords text, bool manualReduction)
        {
            if (compact)
                sb.Append(ComposeObservationCompact(obs, index, true, text, manualReduction));
            else
                AppendObservation(sb, obs, index, text, manualReduction);
        }

        private static void AppendObservation(StringBuilder sb, SextantObservation obs, int index,
            FixCardWords text, bool manualReduction)
        {
            // F-Tafel block order: UT -> gamma/SHA/GHA -> lambda_g/LHA ->
            // delta -> h_b/h1 -> Az/intercept.
            sb.Append(SightTitle(index, text));
            if (!string.IsNullOrEmpty(obs.BodyName))
                sb.Append(" \u2014 ").Append(text.BodyName(obs));
            sb.Append('\n');
            AppendSolarReduction(sb, obs, text);
            sb.Append("UT ").Append(obs.Utc.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("\u03B3 ").Append(SextantDmFormat.FormatDm(obs.GhaAriesDeg));
            // Same D°M.m′ format as gamma/GHA: a 0.1° decimal SHA read as
            // 198°18.0′ made gamma+SHA look 2° off GHA on the card (in-game
            // verification 2026-08-30) — the chain is exact, only the old
            // display rounded SHA to ±3′.
            sb.Append("  SHA ").Append(SextantDmFormat.FormatDm(obs.ShaBodyDeg)).Append('\n');
            sb.Append("GHA ").Append(SextantDmFormat.FormatDm(obs.GhaBodyDeg)).Append('\n');
            sb.Append("\u03BBg ").Append(SextantDmFormat.FormatLatLon(obs.DrLonDeg, false));
            sb.Append("  LHA ").Append(SextantDmFormat.FormatDm(obs.LhaDeg));
            sb.Append(' ').Append(text.Quadrant).Append(obs.Quadrant)
              .Append(obs.QuadrantWest ? " W" : " O").Append('\n');
            sb.Append("\u03B4 ").Append(SextantDmFormat.FormatSignedDm(obs.DecDeg)).Append('\n');
            sb.Append("hb ").Append(SextantDmFormat.FormatDm(obs.HoDeg));
            if (obs.HoSampleCount > 1)
                sb.Append(' ').Append(ComposeBurst(obs.HoSigmaArcMin,
                    obs.HoSampleCount, obs.HoRejectedCount, text));
            if (obs.PointReductionVersion == 1)
                sb.Append("  dip −").Append(obs.PointDipArcMin.ToString("F1", CultureInfo.InvariantCulture))
                  .Append('′');
            if (obs.IndexErrorArcMin != 0.0)
                sb.Append('\n').Append(ComposeIndexError(obs.IndexErrorArcMin, text));
            AppendReducedTail(sb, obs, text, manualReduction);
            if (obs.HoDeg < BodyRecommendation.MinAltitudeDeg)
                sb.Append('\n').Append(text.LowAltitude);
        }

        private static void AppendReducedTail(StringBuilder sb, SextantObservation obs, FixCardWords text, bool manualReduction)
        {
            if (manualReduction)
            {
                sb.Append("  h1 ").Append(SightLogbookText.ManualPlaceholder)
                  .Append('\n').Append("Az ").Append(SightLogbookText.ManualPlaceholder).Append("  a -");
                return;
            }
            sb.Append("  h1 ").Append(SextantDmFormat.FormatDm(obs.HcDeg));
            if (obs.BodyKind == CelestialBodyKind.Moon)
                sb.Append("  ").Append(text.MoonAccuracy);
            sb.Append('\n');
            sb.Append("Az ").Append(obs.AzDeg.ToString("F1", CultureInfo.InvariantCulture));
            sb.Append("  a ").Append(obs.InterceptNm >= 0 ? "+" : "\u2212")
              .Append(System.Math.Abs(obs.InterceptNm).ToString("F1", CultureInfo.InvariantCulture))
              .Append(" NM");
        }

        private static bool IsTableSun(SextantObservation observation)
        {
            return observation?.SolarReductionVersion == 1;
        }

        private static void AppendSolarReduction(StringBuilder sb, SextantObservation obs, FixCardWords text)
        {
            if (!IsTableSun(obs))
                return;
            sb.Append("F VIII LL Hs ").Append(SextantDmFormat.FormatDm(obs.RawHsDeg));
            sb.Append(' ').Append(text.Eye).Append(' ').Append(Format1(obs.SolarEyeHeightM)).Append(' ').Append(text.Metres).Append('\n');
            sb.Append(ComposeIndexError(obs.IndexErrorArcMin, text));
            sb.Append(" h ").Append(SextantDmFormat.FormatDm(obs.IndexCorrectedHDeg)).Append('\n');
            sb.Append("F VIII ").Append(obs.SolarFviiiArcMin >= 0 ? "+" : "\u2212")
                .Append(Format1(System.Math.Abs(obs.SolarFviiiArcMin))).Append("\u2032 \u2192 Ho\n");
        }
    }
}
