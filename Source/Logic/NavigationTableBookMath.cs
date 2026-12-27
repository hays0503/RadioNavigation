using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Local-space layout on PlayerShip's Navigation Table for the 3D celestial navigation manual
    /// (closed rest pose, open flat spread pose, FPP click box, reading camera anchor, and stand origin).
    /// </summary>
    internal struct NavigationTableBookLayout
    {
        public float TableTopY;
        public float BookRestX;
        public float BookRestY;
        public float BookRestZ;
        public float BookRestYawDeg;
        public float BookOpenX;
        public float BookOpenY;
        public float BookOpenZ;
        /// <summary>Second open-spread spot, beyond the pile (+Z): a companion book read alongside.</summary>
        public float BookOpenAltZ;
        public float BookOpenYawDeg;
        /// <summary>Usable tabletop for dragged volumes (inside the rim, clear of the cabinet overhang, the slide rule and its case).</summary>
        public float TableMinX;
        public float TableMaxX;
        public float TableMinZ;
        public float TableMaxZ;
        /// <summary>Wall rim: how far back a volume may go where neither the rule nor its case lies.</summary>
        public float TableRimMinX;
        /// <summary>Stretch along the table taken by the rule and its case; only here volumes stop at TableMinX.</summary>
        public float RuleStripMinZ;
        public float RuleStripMaxZ;
        /// <summary>Axis of the MHR1 slide rule lying along the wall behind the books.</summary>
        public float RuleX;
        public float RuleY;
        public float RuleZ;
        /// <summary>Middle of the underside of the closed MHR1 case, beside the base end of the rule.</summary>
        public float CaseX;
        public float CaseY;
        public float CaseZ;
        /// <summary>Axis of the MHR1 slide rule set down on the desk beside its open wooden case.</summary>
        public float DeskRuleX;
        public float DeskRuleY;
        public float DeskRuleZ;
        /// <summary>Front clearance edge and Z stretch occupied by the MHR1 rule while resting on the desk.</summary>
        public float DeskRuleMinX;
        public float DeskRuleStripMinZ;
        public float DeskRuleStripMaxZ;
        public float SeatColliderCenterY;
        public float SeatColliderSizeX;
        public float SeatColliderSizeY;
        public float SeatColliderSizeZ;
        public float EyeX;
        public float EyeY;
        public float EyeZ;
        public float TargetX;
        public float TargetY;
        public float TargetZ;
        public float DofX;
        public float DofY;
        public float DofZ;
        public float StandX;
        public float StandY;
        public float StandZ;
    }

    /// <summary>Books kept on the Navigation Table, each with its own FPP reading station.</summary>
    internal enum NavigationTableBook
    {
        /// <summary>M.Dv. Nr. 655 celestial navigation manual and F-Tafel (Books/astronav-ftafel).</summary>
        AstroManual = 0,

        /// <summary>Nautisches Jahrbuch 1939-1945: Aries, Sun, twilight (Books/nautisches-jahrbuch).</summary>
        Almanac = 1,

        /// <summary>Observation logbook: the live sextant series on Rechenformular pages (Books/sight-logbook).</summary>
        Logbook = 2,

        /// <summary>Instructions for the MHR1 altitude slide rule lying on the table (Books/mhr1-rechenschieber).</summary>
        SlideRule = 3
    }

    /// <summary>
    /// Pure geometry and localization helpers for mounting the M.Dv. Nr. 655 celestial navigation
    /// book on the Navigation Table across all submarine interior classes (Type II, VII, IX).
    /// Zero Unity dependencies.
    /// </summary>
    internal static class NavigationTableBookMath
    {
        internal const float DefaultCenterX = -0.2029f;
        internal const float DefaultCenterY = -0.4600f;
        internal const float DefaultCenterZ = 0.0411f;
        internal const float DefaultSizeX = 0.5543f;
        internal const float DefaultSizeY = 0.0300f;
        internal const float DefaultSizeZ = 1.5249f;

        internal const float CoverClearanceM = 0.0015f;
        internal const float RestYawDeg = 12f;
        internal const float OpenYawDeg = 6f;

        private const float BookHalfHeightX = 0.135f;
        private const float ClosedHalfWidthZ = 0.095f;
        private const float OpenHalfWidthZ = 0.190f;
        // Reading pose: the officer leans over the table edge (author report 2026-12-09: the old
        // 0.34 m aisle offset / 0.56 m height read as standing a step back from the table).
        private const float EyeAisleOffsetX = 0.12f;
        private const float EyeHeightAboveTable = 0.47f;
        private const float StandAisleOffsetX = 0.42f;
        private const float DeckBelowTableOffset = 0.88f;

        /// <summary>
        /// Closed volumes lie in one pile (manual at the bottom, almanac, logbook, slide rule instructions on top), each a
        /// closed-book thickness higher and turned a little, so their spines stay visible. The
        /// open reading spot is beside the pile towards -Z: the open spread never covers a closed
        /// book and a row of them would not fit between the rim and the pens. One station at a time.
        /// </summary>
        internal const float CabinetOverhangZ = 0.25f;
        /// <summary>Wooden rim inside the tabletop box that dragged volumes stay clear of.</summary>
        internal const float TableRimM = 0.012f;

        /// <summary>The MHR1 slide rule stowed inside its wooden case: axis height above the case underside.</summary>
        internal const float RuleAxisHeightM = 0.0324f;
        internal const float RuleHalfWidthM = 0.0328f;
        internal const float RuleHalfLengthM = 0.1415f;
        internal const float CaseRuleAxisHeightM = 0.04145f;
        /// <summary>Free strip kept in front of the wooden case before dragged volumes.</summary>
        internal const float RuleClearanceM = 0.012f;

        /// <summary>The wooden case: hinges reach back, the lock knob reaches out in front. Wall gap leaves clearance so the open lid clears the wall-mounted brass clock and overhead lamp shade shadow.</summary>
        internal const float CaseBackM = 0.0546f;
        internal const float CaseFrontM = 0.0606f;
        internal const float CaseHalfLengthM = 0.155f;
        internal const float CaseWallGapM = 0.105f;
        internal const float CaseZShiftFromPileM = -0.065f;
        internal const int SlideRuleHotkeyDigit = 5;

        /// <summary>Spacing above an open spread lying on the desk (cover + half block + page bulge).</summary>
        internal const float OpenStackStepY = 0.014f;

        internal const float RestPileStepY = 0.012f + 2f * 0.0030f + 0.001f;
        private static readonly float[] PileYawOffsetDeg = { 0f, -7f, 6f, -3f };

        internal static NavigationTableBookLayout ComputeTableLayout(
            bool hasBoxCollider,
            float boxCenterX,
            float boxCenterY,
            float boxCenterZ,
            float boxSizeX,
            float boxSizeY,
            float boxSizeZ,
            float coverThicknessM)
        {
            return ComputeTableLayout(
                NavigationTableBook.AstroManual,
                hasBoxCollider, boxCenterX, boxCenterY, boxCenterZ, boxSizeX, boxSizeY, boxSizeZ, coverThicknessM);
        }

        internal static NavigationTableBookLayout ComputeTableLayout(
            NavigationTableBook book,
            bool hasBoxCollider,
            float boxCenterX,
            float boxCenterY,
            float boxCenterZ,
            float boxSizeX,
            float boxSizeY,
            float boxSizeZ,
            float coverThicknessM)
        {
            bool validBox = hasBoxCollider
                && IsUsableBox(boxCenterX, boxCenterY, boxCenterZ, boxSizeX, boxSizeY, boxSizeZ);

            float cx = validBox ? boxCenterX : DefaultCenterX;
            float cy = validBox ? boxCenterY : DefaultCenterY;
            float cz = validBox ? boxCenterZ : DefaultCenterZ;
            float sx = validBox ? boxSizeX : DefaultSizeX;
            float sy = validBox ? boxSizeY : DefaultSizeY;
            float sz = validBox ? boxSizeZ : DefaultSizeZ;

            float safeCover = coverThicknessM > 0f && !float.IsNaN(coverThicknessM) && !float.IsInfinity(coverThicknessM)
                ? coverThicknessM
                : 0.0030f;

            float topY = cy + sy * 0.5f;
            float minX = cx - sx * 0.5f;
            float maxX = cx + sx * 0.5f;
            float minZ = cz - sz * 0.5f;
            float maxZ = cz + sz * 0.5f;

            float xMargin = BookHalfHeightX + 0.02f;
            float restX = ClampWithinSpan(cx + 0.112f, minX, maxX, xMargin);
            float openX = ClampWithinSpan(cx + 0.115f, minX, maxX, xMargin);
            int slot = Math.Max(0, Math.Min((int)book, PileYawOffsetDeg.Length - 1));
            // The radio cabinet overhangs the -Z end of the table (~0.2 m): the open spread starts
            // past it; the pile lies one spread-half + gap + yawed closed half further on.
            float openZ = ClampWithinSpan(minZ + CabinetOverhangZ + OpenHalfWidthZ + 0.015f, minZ, maxZ, OpenHalfWidthZ + 0.03f);
            float restZ = ClampWithinSpan(openZ + OpenHalfWidthZ + 0.015f + 0.03f + ClosedHalfWidthZ + 0.065f, minZ, maxZ, ClosedHalfWidthZ + 0.04f);
            float openAltZ = ClampWithinSpan(restZ + ClosedHalfWidthZ + 0.065f + 0.03f + 0.015f + OpenHalfWidthZ, minZ, maxZ, OpenHalfWidthZ + 0.01f);
            // The reading camera looks at the pile, midway between both open spots.
            float viewZ = (openZ + openAltZ) * 0.5f;
            float bookY = topY + safeCover + CoverClearanceM;
            // The single wooden case (holding MHR1 stowed inside) sits centered between the red bulkhead valves.
            float caseX = minX + TableRimM + CaseWallGapM + CaseBackM;
            float caseZ = restZ + CaseZShiftFromPileM;
            float deskRuleZ = caseZ - CaseHalfLengthM - RuleHalfLengthM - 0.030f;
            float restY = bookY + slot * RestPileStepY;

            return new NavigationTableBookLayout
            {
                TableTopY = topY,
                BookRestX = restX,
                BookRestY = restY,
                BookRestZ = restZ,
                BookRestYawDeg = RestYawDeg + PileYawOffsetDeg[slot],
                BookOpenX = openX,
                BookOpenY = bookY,
                BookOpenZ = openZ,
                BookOpenAltZ = openAltZ,
                BookOpenYawDeg = OpenYawDeg,
                TableMinX = caseX + CaseFrontM + RuleClearanceM,
                TableMaxX = maxX - TableRimM,
                TableMinZ = minZ + CabinetOverhangZ,
                TableMaxZ = maxZ - TableRimM,
                TableRimMinX = minX + TableRimM,
                RuleStripMinZ = caseZ - CaseHalfLengthM - RuleClearanceM,
                RuleStripMaxZ = caseZ + CaseHalfLengthM + RuleClearanceM,
                RuleX = caseX,
                RuleY = topY + CaseRuleAxisHeightM,
                RuleZ = caseZ,
                CaseX = caseX,
                CaseY = topY,
                CaseZ = caseZ,
                DeskRuleX = caseX,
                DeskRuleY = topY + RuleAxisHeightM,
                DeskRuleZ = deskRuleZ,
                DeskRuleMinX = caseX + RuleHalfWidthM + RuleClearanceM,
                DeskRuleStripMinZ = deskRuleZ - RuleHalfLengthM - RuleClearanceM,
                DeskRuleStripMaxZ = deskRuleZ + RuleHalfLengthM + RuleClearanceM,
                SeatColliderCenterY = (restY - topY) + RestPileStepY * 0.5f - safeCover,
                SeatColliderSizeX = 0.21f,
                SeatColliderSizeY = RestPileStepY,
                SeatColliderSizeZ = 0.27f,
                EyeX = maxX + EyeAisleOffsetX,
                EyeY = topY + EyeHeightAboveTable,
                EyeZ = viewZ + 0.02f,
                TargetX = openX,
                TargetY = topY + 0.02f,
                TargetZ = viewZ,
                DofX = openX,
                DofY = topY + 0.02f,
                DofZ = viewZ,
                StandX = maxX + StandAisleOffsetX,
                StandY = topY - DeckBelowTableOffset,
                StandZ = viewZ
            };
        }

        /// <summary>
        /// Book-local ray against the volume's footprint on its page plane (y = 0, +Y = page normal,
        /// +Z = page top, X across the spread). The footprint covers both pages, the gutter between
        /// them and the cover rim, so a held or lying book hides whatever is behind its spine gap.
        /// </summary>
        internal static bool TryHitBookFootprint(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float minX, float maxX, float halfZ,
            out float rayT)
        {
            rayT = 0f;
            if (Math.Abs(dirY) < 1e-6f)
                return false;
            rayT = -originY / dirY;
            if (rayT <= 0f)
                return false;
            float x = originX + dirX * rayT;
            float z = originZ + dirZ * rayT;
            return x >= minX && x <= maxX && Math.Abs(z) <= halfZ;
        }

        /// <summary>Digit key that switches to a table volume at the station (1 manual, 2 almanac, 3 logbook, 4 slide rule).</summary>
        internal static int GetBookHotkey(NavigationTableBook book)
        {
            return (int)book + 1;
        }

        internal static bool TryGetBookForHotkey(int digit, out NavigationTableBook book)
        {
            book = NavigationTableBook.AstroManual;
            if (digit < 1 || digit > PileYawOffsetDeg.Length)
                return false;
            book = (NavigationTableBook)(digit - 1);
            return true;
        }

        /// <summary>
        /// Clamps a book pivot along one table axis so its footprint [pivot + offMin, pivot + offMax]
        /// stays inside [spanMin, spanMax]; a footprint wider than the span is centred on it.
        /// </summary>
        internal static float ClampPivotToSpan(float pivot, float offMin, float offMax, float spanMin, float spanMax)
        {
            float lo = spanMin - offMin;
            float hi = spanMax - offMax;
            if (lo > hi)
                return (lo + hi) * 0.5f;
            return Math.Max(lo, Math.Min(hi, pivot));
        }

        /// <summary>
        /// Keeps a dragged volume (half extents along the table axes) on the tabletop: along the
        /// table first, then across it, stopping in front of the slide rule and its case only
        /// where they lie.
        /// </summary>
        internal static void ClampPivotToTable(
            NavigationTableBookLayout table, float halfX, float halfZ, ref float pivotX, ref float pivotZ)
        {
            ClampPivotToTable(table, halfX, halfZ, ref pivotX, ref pivotZ, false, 0f);
        }

        internal static void ClampPivotToTable(
            NavigationTableBookLayout table,
            float halfX,
            float halfZ,
            ref float pivotX,
            ref float pivotZ,
            bool ruleOnDesk,
            float ruleExtensionM)
        {
            pivotZ = ClampPivotToSpan(pivotZ, -halfZ, halfZ, table.TableMinZ, table.TableMaxZ);
            float minX = table.TableRimMinX;
            bool besideCase = pivotZ + halfZ > table.RuleStripMinZ && pivotZ - halfZ < table.RuleStripMaxZ;
            if (besideCase)
                minX = Math.Max(minX, table.TableMinX);
            if (ruleOnDesk)
            {
                float ruleMinZ = table.DeskRuleStripMinZ - Math.Max(0f, ruleExtensionM);
                bool besideDeskRule = pivotZ + halfZ > ruleMinZ && pivotZ - halfZ < table.DeskRuleStripMaxZ;
                if (besideDeskRule)
                    minX = Math.Max(minX, table.DeskRuleMinX);
            }
            pivotX = ClampPivotToSpan(pivotX, -halfX, halfX, minX, table.TableMaxX);
        }

        /// <summary>
        /// Separating-axis test for two convex quads on the tabletop, each given as four corners
        /// (x0, z0, x1, z1, ...) in winding order. Touching edges do not count as overlap.
        /// </summary>
        internal static bool FootprintsOverlap(float[] a, float[] b)
        {
            return !HasSeparatingEdge(a, b) && !HasSeparatingEdge(b, a);
        }

        private static bool HasSeparatingEdge(float[] poly, float[] other)
        {
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                float nx = poly[j * 2 + 1] - poly[i * 2 + 1];
                float nz = poly[i * 2] - poly[j * 2];
                float minA, maxA, minB, maxB;
                Project(poly, nx, nz, out minA, out maxA);
                Project(other, nx, nz, out minB, out maxB);
                float eps = 1e-6f * (Math.Abs(nx) + Math.Abs(nz));
                if (maxA <= minB + eps || maxB <= minA + eps)
                    return true;
            }
            return false;
        }

        private static void Project(float[] poly, float nx, float nz, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                float d = poly[k * 2] * nx + poly[k * 2 + 1] * nz;
                if (d < min) min = d;
                if (d > max) max = d;
            }
        }

        /// <summary>
        /// Height each volume lies above the bare tabletop. Books are settled in stacking order
        /// (lowest first); a book rests on the highest lower <paramref name="support"/> book whose
        /// footprint it overlaps, one <paramref name="thickness"/> of that book above it. Books not
        /// on the desk (held, in transit) never support others but still get the height they will
        /// land at.
        /// </summary>
        internal static void ComputeStackLifts(float[][] footprints, float[] thickness, int[] order, bool[] support, float[] liftOut)
        {
            for (int i = 0; i < footprints.Length; i++)
                liftOut[i] = RestingLift(footprints, thickness, order, support, i);
        }

        /// <summary>Lift of book <paramref name="i"/>: top of the highest lower supporting book under it, else 0.</summary>
        private static float RestingLift(float[][] footprints, float[] thickness, int[] order, bool[] support, int i)
        {
            float lift = 0f;
            for (int j = 0; j < footprints.Length; j++)
            {
                if (j == i || !support[j] || !IsBelow(order, j, i) || !FootprintsOverlap(footprints[i], footprints[j]))
                    continue;
                lift = Math.Max(lift, RestingLift(footprints, thickness, order, support, j) + thickness[j]);
            }
            return lift;
        }

        private static bool IsBelow(int[] order, int j, int i)
        {
            return order[j] < order[i] || (order[j] == order[i] && j < i);
        }

        internal static string GetReadActionLabel(string language)
        {
            return GetReadActionLabel(language, NavigationTableBook.AstroManual);
        }

        internal static string GetReadActionDescription(string language)
        {
            return GetReadActionDescription(language, NavigationTableBook.AstroManual);
        }

        internal static string GetReadActionLabel(string language, NavigationTableBook book)
        {
            string code = NormalizeLang(language);
            if (book == NavigationTableBook.Logbook)
            {
                if (code == "ru")
                    return "Журнал астрономических наблюдений";
                if (code == "de")
                    return "Beobachtungsbuch aufschlagen";
                return "Open Sight Logbook";
            }
            if (book == NavigationTableBook.SlideRule)
            {
                if (code == "ru")
                    return "Читать руководство к линейке MHR1";
                if (code == "de")
                    return "Anweisung zum Rechenschieber MHR1 lesen";
                return "Read MHR1 Slide Rule Instructions";
            }
            if (book == NavigationTableBook.Almanac)
            {
                if (code == "ru")
                    return "Читать морской ежегодник";
                if (code == "de")
                    return "Nautisches Jahrbuch aufschlagen";
                return "Read Nautical Almanac";
            }
            if (code == "ru")
                return "\u0427\u0438\u0442\u0430\u0442\u044c \u0441\u043f\u0440\u0430\u0432\u043e\u0447\u043d\u0438\u043a \u0430\u0441\u0442\u0440\u043e\u043d\u0430\u0432\u0438\u0433\u0430\u0446\u0438\u0438";
            if (code == "de")
                return "Astronavigations-Handbuch lesen";
            return "Read Celestial Navigation Manual";
        }

        internal static string GetReadActionDescription(string language, NavigationTableBook book)
        {
            string code = NormalizeLang(language);
            if (book == NavigationTableBook.Logbook)
            {
                if (code == "ru")
                    return "Текущая серия секстанта на бланках F-Tafel (Esc — закрыть)";
                if (code == "de")
                    return "Aktuelle Sextantenreihe auf F-Tafel-Rechenblättern (Esc — schließen)";
                return "Current sextant series on F-Tafel forms (Esc to close)";
            }
            if (book == NavigationTableBook.SlideRule)
            {
                if (code == "ru")
                    return "Высота и азимут светила на счётной линейке (Esc — закрыть)";
                if (code == "de")
                    return "Höhe und Azimut mit dem Höhenrechenschieber (Esc — schließen)";
                return "Altitude and azimuth with the slide rule (Esc to close)";
            }
            if (book == NavigationTableBook.Almanac)
            {
                if (code == "ru")
                    return "Ежегодник 1939–1945: GHA γ, Солнце, сумерки (Esc — закрыть)";
                if (code == "de")
                    return "Nautisches Jahrbuch 1939–1945: GHA γ, Sonne, Dämmerung (Esc — schließen)";
                return "Nautical Almanac 1939–1945: GHA γ, Sun, twilight (Esc to close)";
            }
            if (code == "ru")
            {
                return "\u041e\u0442\u043a\u0440\u044b\u0442\u044c \u0441\u043f\u0440\u0430\u0432\u043e\u0447\u043d\u0438\u043a \u041c.\u0414\u0432. \u2116 655 \u0438 \u0442\u0430\u0431\u043b\u0438\u0446\u044b F VIII (Esc \u2014 \u0437\u0430\u043a\u0440\u044b\u0442\u044c)";
            }
            if (code == "de")
                return "M.Dv. Nr. 655 und F-Tafel VIII aufschlagen (Esc \u2014 schlie\u00dfen)";
            return "Open M.Dv. Nr. 655 Celestial Manual & F VIII Tables (Esc to close)";
        }

        internal static string GetSlideRuleActionLabel(string language)
        {
            string code = NormalizeLang(language);
            if (code == "ru")
                return "Взять линейку MHR1";
            if (code == "de")
                return "Höhenrechenschieber MHR1 nehmen";
            return "Take MHR1 Slide Rule";
        }

        internal static string GetSlideRuleActionDescription(string language)
        {
            string code = NormalizeLang(language);
            if (code == "ru")
                return "Открыть футляр и взять счётную линейку в руки (Esc — выйти)";
            if (code == "de")
                return "Etui öffnen und Rechenschieber aufnehmen (Esc — verlassen)";
            return "Open the case and take the slide rule (Esc to leave)";
        }

        private static bool IsUsableBox(float cx, float cy, float cz, float sx, float sy, float sz)
        {
            if (!RadioDFPoseMath.IsFiniteValue(cx) || !RadioDFPoseMath.IsFiniteValue(cy) || !RadioDFPoseMath.IsFiniteValue(cz))
                return false;
            if (!RadioDFPoseMath.IsFiniteValue(sx) || !RadioDFPoseMath.IsFiniteValue(sy) || !RadioDFPoseMath.IsFiniteValue(sz))
                return false;
            return sx >= 0.25f && sy > 0.001f && sz >= 0.45f;
        }

        private static float ClampWithinSpan(float value, float min, float max, float margin)
        {
            float lo = min + margin;
            float hi = max - margin;
            if (lo >= hi)
                return (min + max) * 0.5f;
            if (value < lo)
                return lo;
            if (value > hi)
                return hi;
            return value;
        }

        private static string NormalizeLang(string language)
        {
            if (string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase))
            {
                return "ru";
            }
            if (string.Equals(language, "German", StringComparison.OrdinalIgnoreCase)
                || string.Equals(language, "de", StringComparison.OrdinalIgnoreCase))
            {
                return "de";
            }
            return "en";
        }
    }
}
