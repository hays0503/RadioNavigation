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

        private static bool IsZeroStopBlocked(double lift, double turn)
        {
            double part = turn - Math.Floor(turn);
            return lift < StopLift && part > 1.0 - StopArc && part < 1.0 - Tolerance;
        }

        private static double ClampCursorTurnForStop(double targetLift, double currentTurn, double targetTurn)
        {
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
}
