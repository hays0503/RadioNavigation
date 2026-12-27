using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure kinematic model of the Dennert &amp; Pape MHR1 cylindrical altitude slide rule.
    /// Lift is extension in pitches of 4.5 mm; turn is rotation in revolutions.
    /// Zero Unity dependencies; ported verbatim from MHR1_Model/scripts/MHR1Rule.cs.
    /// </summary>
    internal sealed class SlideRuleKinematics
    {
        internal const double MinII = 20.0 / 60.0;
        internal const double MaxAngle = 90.0 - MinII;
        internal const double Pitch = 0.0045;
        internal const double StopLift = 3.7 / 4.5;
        internal const double StopArc = 42.0 / 360.0;

        // Disjoint coaxial hit-test geometry in MHR1_OuterCursorTube local space (meters, -Y front, +Z knob).
        internal const double BaseBottomZ = 0.0;
        internal const double OuterBottomZ = 0.0435;
        internal const double WindowIIBottomZ = 0.2420;
        internal const double OuterTopZ = 0.2595;
        internal const double OctCapTopZ = 0.2670;
        internal const double KnobTopZ = 0.2850;
        internal const double BaseRadius = 0.0325;
        internal const double OuterRadius = 0.0315;
        internal const double InnerTubeRadius = 0.0285;
        internal const double OctCapRadius = 0.0335;
        internal const double KnobRadius = 0.0265;
        internal const double WindowIIHalfTan = 1.03553;

        private const double Tolerance = 1e-9;
        private const double FoldEpsilon = 1e-6;

        private static readonly double Top = LogTan(MaxAngle);
        private static readonly double CursorLimit = LogSec(MaxAngle);
        private static readonly double Travel = Top - LogTan(MinII);

        private double cursorLift;
        private double cursorTurn;
        private double innerLift;
        private double innerTurn;
        private bool locked;

        private double foldStartCursorLift;
        private double foldStartCursorTurn;
        private double foldStartInnerLift;
        private double foldStartInnerTurn;

        internal bool Locked
        {
            get { return locked; }
        }

        internal double CursorLift
        {
            get { return cursorLift; }
        }

        internal double CursorTurn
        {
            get { return cursorTurn; }
        }

        internal double InnerLift
        {
            get { return innerLift; }
        }

        internal double InnerTurn
        {
            get { return innerTurn; }
        }

        internal bool IsFolded
        {
            get
            {
                return cursorLift <= FoldEpsilon
                    && innerLift <= FoldEpsilon
                    && Math.Abs(cursorTurn) <= FoldEpsilon
                    && Math.Abs(innerTurn) <= FoldEpsilon
                    && !locked;
            }
        }

        internal double ReadingI
        {
            get
            {
                double s = Coil(cursorLift, cursorTurn, CursorLimit);
                return 180.0 / Math.PI * Math.Acos(Math.Pow(10.0, -s / 10.0));
            }
        }

        internal double ReadingII
        {
            get
            {
                double s = Coil(innerLift - cursorLift, innerTurn - cursorTurn, Travel);
                return 180.0 / Math.PI * Math.Atan(Math.Pow(10.0, (Top - s) / 10.0));
            }
        }

        internal double OffLineI
        {
            get { return OffLine(cursorLift, cursorTurn); }
        }

        internal double OffLineII
        {
            get { return -OffLine(innerLift - cursorLift, innerTurn - cursorTurn); }
        }

        internal static double LogSec(double degrees)
        {
            return -10.0 * Math.Log10(Math.Cos(degrees * Math.PI / 180.0));
        }

        internal static double LogTan(double degrees)
        {
            return 10.0 * Math.Log10(Math.Tan(degrees * Math.PI / 180.0));
        }

        internal void SetLocked(bool value)
        {
            locked = value;
        }

        internal bool SetI(double degrees)
        {
            if (!(degrees >= 0.0 && degrees <= MaxAngle))
                return false;
            double s = LogSec(degrees);
            return MoveCursor(s, s);
        }

        internal bool SetII(double degrees)
        {
            if (!(degrees >= MinII && degrees <= MaxAngle))
                return false;
            double s = Top - LogTan(degrees);
            return MoveInner(cursorLift + s, cursorTurn + s);
        }

        internal bool MoveCursor(double lift, double turn)
        {
            if (!(lift >= 0.0 && lift <= CursorLimit && lift <= innerLift) || !IsFinite(turn))
                return false;
            if (IsZeroStopBlocked(lift, turn))
                return false;
            cursorLift = lift;
            cursorTurn = turn;
            return true;
        }

        internal bool MoveInner(double lift, double turn)
        {
            if (locked || !(lift >= cursorLift && lift <= Travel) || !IsFinite(turn))
                return false;
            innerLift = lift;
            innerTurn = turn;
            return true;
        }

        /// <summary>
        /// Interactive drag for the outer cursor tube. When unlocked and pulled past the inner
        /// cylinder, carries the inner cylinder along so dragging from rest never jams.
        /// </summary>
        internal bool DragCursor(double dLift, double dTurn)
        {
            if (!IsFinite(dLift) || !IsFinite(dTurn))
                return false;

            double maxLift = locked ? Math.Min(CursorLimit, innerLift) : CursorLimit;
            double targetLift = Clamp(cursorLift + dLift, 0.0, maxLift);
            double targetTurn = ClampCursorTurnForStop(targetLift, cursorTurn, cursorTurn + dTurn);
            double appliedDTurn = targetTurn - cursorTurn;

            double newInnerLift = innerLift;
            double newInnerTurn = innerTurn;
            if (!locked && targetLift > innerLift)
            {
                newInnerLift = Math.Min(targetLift, Travel);
                targetLift = Math.Min(targetLift, newInnerLift);
                newInnerTurn = innerTurn + appliedDTurn;
            }

            if (IsZeroStopBlocked(targetLift, targetTurn))
                return false;

            bool moved = Math.Abs(targetLift - cursorLift) > Tolerance
                || Math.Abs(targetTurn - cursorTurn) > Tolerance;
            cursorLift = targetLift;
            cursorTurn = targetTurn;
            innerLift = newInnerLift;
            innerTurn = newInnerTurn;
            return moved;
        }

        /// <summary>
        /// Interactive drag for the inner cylinder. Refused while locked; when pushed below the
        /// cursor tube, slides the cursor down with it while respecting the zero-stop.
        /// </summary>
        internal bool DragInner(double dLift, double dTurn)
        {
            if (locked || !IsFinite(dLift) || !IsFinite(dTurn))
                return false;

            double targetLift = Clamp(innerLift + dLift, 0.0, Travel);
            double targetTurn = innerTurn + dTurn;
            double newCursorLift = cursorLift;
            double newCursorTurn = cursorTurn;

            if (targetLift < cursorLift)
            {
                newCursorLift = Math.Min(targetLift, CursorLimit);
                newCursorTurn = ClampCursorTurnForStop(newCursorLift, cursorTurn, cursorTurn + dTurn);
                if (IsZeroStopBlocked(newCursorLift, newCursorTurn))
                    newCursorLift = Math.Max(newCursorLift, StopLift);
                if (targetLift < newCursorLift)
                    targetLift = newCursorLift;
            }

            bool moved = Math.Abs(targetLift - innerLift) > Tolerance
                || Math.Abs(targetTurn - innerTurn) > Tolerance;
            innerLift = targetLift;
            innerTurn = targetTurn;
            cursorLift = newCursorLift;
            cursorTurn = newCursorTurn;
            return moved;
        }

        internal bool NudgeSpiral(bool inner, double deltaTurns)
        {
            return inner ? NudgeInnerSpiral(deltaTurns) : NudgeCursorSpiral(deltaTurns);
        }

        private bool NudgeCursorSpiral(double deltaTurns)
        {
            if (!IsFinite(deltaTurns) || Math.Abs(deltaTurns) <= Tolerance)
                return false;

            double maxLift = locked ? Math.Min(CursorLimit, innerLift) : CursorLimit;
            double rawDelta = Clamp(cursorLift + deltaTurns, 0.0, maxLift) - cursorLift;
            double applied = ClampSpiralCursorStep(cursorLift, cursorTurn, rawDelta);
            if (Math.Abs(applied) <= Tolerance)
                return false;

            double targetLift = cursorLift + applied;
            double targetTurn = cursorTurn + applied;
            if (!locked && targetLift > innerLift)
            {
                double carry = Math.Min(targetLift, Travel) - innerLift;
                innerLift += carry;
                innerTurn += carry;
                targetLift = innerLift;
            }

            cursorLift = targetLift;
            cursorTurn = targetTurn;
            return true;
        }

        private bool NudgeInnerSpiral(double deltaTurns)
        {
            if (locked || !IsFinite(deltaTurns) || Math.Abs(deltaTurns) <= Tolerance)
                return false;

            double rawDelta = Clamp(innerLift + deltaTurns, 0.0, Travel) - innerLift;
            if (Math.Abs(rawDelta) <= Tolerance)
                return false;

            double targetLift = innerLift + rawDelta;
            double newCursorLift = cursorLift;
            double newCursorTurn = cursorTurn;
            if (targetLift < cursorLift)
            {
                double cursorDelta = ClampSpiralCursorStep(cursorLift, cursorTurn, targetLift - cursorLift);
                newCursorLift = cursorLift + cursorDelta;
                newCursorTurn = cursorTurn + cursorDelta;
                targetLift = newCursorLift;
                rawDelta = targetLift - innerLift;
            }

            if (Math.Abs(rawDelta) <= Tolerance)
                return false;

            innerLift = targetLift;
            innerTurn += rawDelta;
            cursorLift = newCursorLift;
            cursorTurn = newCursorTurn;
            return true;
        }

        private static double ClampSpiralCursorStep(double startLift, double startTurn, double delta)
        {
            // Only the part below the catch can collide. On the helix, lift
            // and turn change together, so stop at the first face encountered.
            if (Math.Min(startLift, startLift + delta) >= StopLift)
                return delta;
            double entry = Math.Min(0.0, StopLift - startLift);
            double turn = startTurn + entry;
            if (IsZeroStopBlocked(startLift + entry - Tolerance, turn))
                return entry;
            double floor = Math.Floor(turn + Tolerance);
            if (delta < 0.0)
                return Math.Max(delta, floor - startTurn);
            double face = floor + (1.0 - StopArc) - startTurn;
            return startLift + face < StopLift ? Math.Min(delta, face) : delta;
        }

        internal void CaptureFoldStart()
        {
            locked = false;
            foldStartCursorLift = cursorLift;
            foldStartCursorTurn = cursorTurn;
            foldStartInnerLift = innerLift;
            foldStartInnerTurn = innerTurn;
        }

        /// <summary>
        /// Scales both tubes uniformly toward zero from the captured start pose.
        /// Uniform scaling preserves cursorLift &lt;= innerLift across the entire fold.
        /// </summary>
        internal void ApplyFoldFraction(double fraction01)
        {
            double remain = 1.0 - Clamp(fraction01, 0.0, 1.0);
            locked = false;
            cursorLift = foldStartCursorLift * remain;
            cursorTurn = foldStartCursorTurn * remain;
            innerLift = foldStartInnerLift * remain;
            innerTurn = foldStartInnerTurn * remain;
        }

        internal void ResetZero()
        {
            locked = false;
            cursorLift = 0.0;
            cursorTurn = 0.0;
            innerLift = 0.0;
            innerTurn = 0.0;
            foldStartCursorLift = 0.0;
            foldStartCursorTurn = 0.0;
            foldStartInnerLift = 0.0;
            foldStartInnerTurn = 0.0;
        }

        internal SlideRuleSnapshot CaptureSnapshot()
        {
            return new SlideRuleSnapshot
            {
                CursorLift = cursorLift,
                CursorTurn = cursorTurn,
                InnerLift = innerLift,
                InnerTurn = innerTurn,
                Locked = locked
            };
        }

        internal void RestoreSnapshot(SlideRuleSnapshot snap)
        {
            double safeInnerLift = IsFinite(snap.InnerLift) ? Clamp(snap.InnerLift, 0.0, Travel) : 0.0;
            double safeCursorLift = IsFinite(snap.CursorLift) ? Clamp(snap.CursorLift, 0.0, Math.Min(CursorLimit, safeInnerLift)) : 0.0;
            innerLift = safeInnerLift;
            cursorLift = safeCursorLift;
            innerTurn = IsFinite(snap.InnerTurn) ? snap.InnerTurn : 0.0;
            cursorTurn = IsFinite(snap.CursorTurn) ? snap.CursorTurn : 0.0;
            locked = snap.Locked;
            foldStartCursorLift = 0.0;
            foldStartCursorTurn = 0.0;
            foldStartInnerLift = 0.0;
            foldStartInnerTurn = 0.0;
        }

        /// <summary>
        /// Analytic ray hit-test against disjoint coaxial cylinders in MHR1_OuterCursorTube local space.
        /// Keeps outer (Scale I) unobstructed by inner/base across all valid lifts and cuts Window II open.
        /// </summary>
        internal static string HitTestPart(
            double ox, double oy, double oz,
            double dx, double dy, double dz,
            double cursorLift, double innerLift, double maxDist)
        {
            double hitDist;
            return HitTestPart(ox, oy, oz, dx, dy, dz, cursorLift, innerLift, maxDist, out hitDist);
        }

        internal static string HitTestPart(
            double ox, double oy, double oz,
            double dx, double dy, double dz,
            double cursorLift, double innerLift, double maxDist,
            out double hitDist)
        {
            hitDist = maxDist;
            double dirLen = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!IsFinite(dirLen) || dirLen < Tolerance || !(maxDist > 0.0))
                return null;
            dx /= dirLen;
            dy /= dirLen;
            dz /= dirLen;

            double cursorZ = Math.Max(0.0, cursorLift * Pitch);
            double relInnerZ = Math.Max(0.0, (innerLift - cursorLift) * Pitch);

            double bestT = maxDist;
            string bestPart = null;

            CheckZone("knob", ox, oy, oz, dx, dy, dz, KnobRadius, OctCapTopZ + relInnerZ, KnobTopZ + relInnerZ, false, ref bestT, ref bestPart);
            CheckZone("inner", ox, oy, oz, dx, dy, dz, OctCapRadius, OuterTopZ + relInnerZ, OctCapTopZ + relInnerZ, false, ref bestT, ref bestPart);
            CheckZone("inner", ox, oy, oz, dx, dy, dz, InnerTubeRadius, WindowIIBottomZ, OuterTopZ + relInnerZ, false, ref bestT, ref bestPart);
            CheckZone("outer", ox, oy, oz, dx, dy, dz, OuterRadius, OuterBottomZ, OuterTopZ, true, ref bestT, ref bestPart);
            CheckZone("base", ox, oy, oz, dx, dy, dz, BaseRadius, BaseBottomZ - cursorZ, OuterBottomZ, false, ref bestT, ref bestPart);
            hitDist = bestPart != null ? bestT : maxDist;
            return bestPart;
        }

        private static void CheckZone(
            string part,
            double ox, double oy, double oz,
            double dx, double dy, double dz,
            double radius, double zMin, double zMax, bool cutoutWindowII,
            ref double bestT, ref string bestPart)
        {
            double t;
            if (TryHitCappedCylinder(ox, oy, oz, dx, dy, dz, radius, zMin, zMax, bestT, cutoutWindowII, out t))
            {
                bestT = t;
                bestPart = part;
            }
        }

        private static bool TryHitCappedCylinder(
            double ox, double oy, double oz,
            double dx, double dy, double dz,
            double radius, double zMin, double zMax, double maxT, bool cutoutWindowII,
            out double bestT)
        {
            bestT = maxT;
            bool hit = false;
            double rSq = radius * radius;
            double a = dx * dx + dy * dy;
            if (a > Tolerance)
            {
                double b = ox * dx + oy * dy;
                double c = ox * ox + oy * oy - rSq;
                double disc = b * b - a * c;
                if (disc >= 0.0)
                {
                    double root = Math.Sqrt(disc);
                    TryCylinderRoot((-b - root) / a, ox, oy, oz, dx, dy, dz, zMin, zMax, cutoutWindowII, ref bestT, ref hit);
                    TryCylinderRoot((-b + root) / a, ox, oy, oz, dx, dy, dz, zMin, zMax, cutoutWindowII, ref bestT, ref hit);
                }
            }

            if (Math.Abs(dz) > Tolerance)
            {
                TryCapHit((zMin - oz) / dz, ox, oy, dx, dy, rSq, false, ref bestT, ref hit);
                TryCapHit((zMax - oz) / dz, ox, oy, dx, dy, rSq, cutoutWindowII, ref bestT, ref hit);
            }
            return hit;
        }

        private static void TryCylinderRoot(
            double t,
            double ox, double oy, double oz,
            double dx, double dy, double dz,
            double zMin, double zMax, bool cutoutWindowII,
            ref double bestT, ref bool hit)
        {
            if (!(t > 0.0 && t < bestT))
                return;
            double hz = oz + t * dz;
            if (hz < zMin || hz > zMax)
                return;
            if (cutoutWindowII && IsInsideWindowIICutout(ox + t * dx, oy + t * dy, hz))
                return;
            bestT = t;
            hit = true;
        }

        private static void TryCapHit(
            double t,
            double ox, double oy,
            double dx, double dy,
            double rSq, bool cutoutWindowII,
            ref double bestT, ref bool hit)
        {
            if (!(t > 0.0 && t < bestT))
                return;
            double hx = ox + t * dx;
            double hy = oy + t * dy;
            if (hx * hx + hy * hy > rSq)
                return;
            if (cutoutWindowII && hy < 0.0 && Math.Abs(hx) <= -hy * WindowIIHalfTan)
                return;
            bestT = t;
            hit = true;
        }

        private static bool IsInsideWindowIICutout(double hx, double hy, double hz)
        {
            return hz >= WindowIIBottomZ && hy < 0.0 && Math.Abs(hx) <= -hy * WindowIIHalfTan;
        }

        private static bool IsZeroStopBlocked(double lift, double turn)
        {
            double part = turn - Math.Floor(turn);
            return lift < StopLift && part > 1.0 - StopArc && part < 1.0 - Tolerance;
        }

        private double ClampCursorTurnForStop(double targetLift, double currentTurn, double targetTurn)
        {
            // A fast free drag can cross the whole stop arc between two frames.
            if (cursorLift < StopLift && targetLift < StopLift)
            {
                double start = Math.Floor(currentTurn + Tolerance);
                return Clamp(targetTurn, start, start + (1.0 - StopArc));
            }
            if (!IsZeroStopBlocked(targetLift, targetTurn))
                return targetTurn;
            double floor = Math.Floor(targetTurn);
            double clamped = targetTurn >= currentTurn ? floor + 1.0 - StopArc : floor + 1.0;
            if (IsZeroStopBlocked(targetLift, clamped))
                return currentTurn;
            return clamped;
        }

        private static double Nearest(double lift, double turn)
        {
            return turn + Math.Round(lift - turn);
        }

        private static double OffLine(double lift, double turn)
        {
            return (lift - Nearest(lift, turn)) * Pitch;
        }

        private static double Coil(double lift, double turn, double limit)
        {
            double s = Nearest(lift, turn);
            if (s < -Tolerance || s > limit + Tolerance)
                return double.NaN;
            return Clamp(s, 0.0, limit);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    internal struct SlideRuleSnapshot
    {
        internal double CursorLift;
        internal double CursorTurn;
        internal double InnerLift;
        internal double InnerTurn;
        internal bool Locked;
    }
}
