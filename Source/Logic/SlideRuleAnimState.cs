using System;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum SlideRuleState
    {
        InCaseClosed = 0,
        OpeningCase = 1,
        LiftingToHand = 2,
        InHand = 3,
        FoldingForCase = 4,
        ReturningToCase = 5,
        ClosingCase = 6,
        PlacingOnDesk = 7,
        RestingOnDesk = 8,
        LiftingFromDesk = 9,
        FoldingInHand = 10
    }

    internal enum SlideRuleViewFocus
    {
        Overview = 0,
        WindowI = 1,
        WindowII = 2
    }

    /// <summary>
    /// Pure animation state machine for taking the MHR1 slide rule out of its wooden case,
    /// holding it in hands, folding extended cylinders, and stowing it back inside the case.
    /// Zero Unity dependencies.
    /// </summary>
    internal sealed class SlideRuleAnimState
    {
        internal const float LidOpenAngleDeg = 88f;
        internal const float OpenLidDurationSec = 0.34f;
        internal const float LiftDurationSec = 0.46f;
        internal const float FoldDurationSec = 0.28f;
        internal const float ReturnDurationSec = 0.42f;
        internal const float CloseLidDurationSec = 0.32f;
        internal const float DeskMoveDurationSec = 0.32f;
        internal const float DeskArcHeightM = 0.045f;
        internal const float ClearRimHeightM = 0.095f;

        internal const float DefaultReadingDistanceM = 0.26f;
        internal const float WindowReadingDistanceM = 0.095f;
        internal const float MinReadingDistanceM = 0.065f;
        internal const float MaxReadingDistanceM = 0.36f;

        private const float MaxDtSec = 0.1f;

        private SlideRuleState state;
        private float lidOpen01;
        private float lift01;
        private float fold01;
        private float desk01;
        private bool returnFromDesk;

        internal SlideRuleState State
        {
            get { return state; }
        }

        internal float LidOpen01
        {
            get { return lidOpen01; }
        }

        internal float Lift01
        {
            get { return lift01; }
        }

        internal float Fold01
        {
            get { return fold01; }
        }

        internal float Desk01
        {
            get { return desk01; }
        }

        internal bool ReturnFromDesk
        {
            get { return returnFromDesk; }
        }

        internal float LidAngleDeg
        {
            get { return SmoothStep(lidOpen01) * LidOpenAngleDeg; }
        }

        internal bool IsInHand
        {
            get { return state == SlideRuleState.InHand; }
        }

        internal bool IsRestingOnDesk
        {
            get { return state == SlideRuleState.RestingOnDesk; }
        }

        internal bool IsFoldingInHand
        {
            get { return state == SlideRuleState.FoldingInHand; }
        }

        internal bool IsOutOfCase
        {
            get { return state != SlideRuleState.InCaseClosed; }
        }

        internal bool IsActiveForReader
        {
            get
            {
                return state == SlideRuleState.OpeningCase
                    || state == SlideRuleState.LiftingToHand
                    || state == SlideRuleState.InHand
                    || state == SlideRuleState.LiftingFromDesk
                    || state == SlideRuleState.FoldingInHand;
            }
        }

        internal void TakeFromCase()
        {
            if (state == SlideRuleState.RestingOnDesk || state == SlideRuleState.PlacingOnDesk)
            {
                PickUpFromDesk();
                return;
            }
            if (state == SlideRuleState.InCaseClosed || state == SlideRuleState.ClosingCase)
            {
                returnFromDesk = false;
                desk01 = 0f;
                state = SlideRuleState.OpeningCase;
                return;
            }
            if (state == SlideRuleState.ReturningToCase || state == SlideRuleState.FoldingForCase)
            {
                returnFromDesk = false;
                desk01 = 0f;
                fold01 = 0f;
                state = SlideRuleState.LiftingToHand;
            }
        }

        internal void PlaceOnDesk()
        {
            if (!IsActiveForReader)
                return;
            if (state != SlideRuleState.LiftingFromDesk)
                desk01 = 0f;
            lidOpen01 = 1f;
            lift01 = 1f;
            returnFromDesk = false;
            state = SlideRuleState.PlacingOnDesk;
        }

        internal void PickUpFromDesk()
        {
            if (state != SlideRuleState.RestingOnDesk && state != SlideRuleState.PlacingOnDesk)
                return;
            lidOpen01 = 1f;
            lift01 = 1f;
            returnFromDesk = false;
            state = SlideRuleState.LiftingFromDesk;
        }

        internal void FoldInHands()
        {
            if (state != SlideRuleState.InHand)
                return;
            fold01 = 0f;
            state = SlideRuleState.FoldingInHand;
        }

        internal void ReturnToCase(bool needsFold)
        {
            if (state == SlideRuleState.RestingOnDesk
                || state == SlideRuleState.PlacingOnDesk
                || state == SlideRuleState.LiftingFromDesk)
            {
                returnFromDesk = true;
                lift01 = 1f;
                desk01 = 1f;
                fold01 = 0f;
                state = needsFold ? SlideRuleState.FoldingForCase : SlideRuleState.ReturningToCase;
                return;
            }
            if (state == SlideRuleState.InHand
                || state == SlideRuleState.LiftingToHand
                || state == SlideRuleState.FoldingInHand)
            {
                returnFromDesk = false;
                desk01 = 0f;
                fold01 = 0f;
                state = needsFold ? SlideRuleState.FoldingForCase : SlideRuleState.ReturningToCase;
                return;
            }
            if (state == SlideRuleState.OpeningCase)
                state = SlideRuleState.ClosingCase;
        }

        internal void ForceStowImmediate()
        {
            state = SlideRuleState.InCaseClosed;
            lidOpen01 = 0f;
            lift01 = 0f;
            fold01 = 0f;
            desk01 = 0f;
            returnFromDesk = false;
        }

        internal void ForceRestingOnDeskImmediate()
        {
            state = SlideRuleState.RestingOnDesk;
            lidOpen01 = 1f;
            lift01 = 1f;
            fold01 = 0f;
            desk01 = 1f;
            returnFromDesk = false;
        }

        internal void Step(float dt)
        {
            Step(dt, out _, out _, out _);
        }

        internal void Step(float dt, out bool lidOpenedEvent, out bool lidClosedEvent)
        {
            Step(dt, out lidOpenedEvent, out lidClosedEvent, out _);
        }

        internal void Step(float dt, out bool lidOpenedEvent, out bool lidClosedEvent, out bool foldFinishedEvent)
        {
            lidOpenedEvent = false;
            lidClosedEvent = false;
            foldFinishedEvent = false;
            float safeDt = Clamp(dt, 0f, MaxDtSec);
            if (safeDt <= 0f)
                return;

            if (StepDeskOrFold(safeDt, out foldFinishedEvent))
                return;

            switch (state)
            {
                case SlideRuleState.OpeningCase:
                    lidOpen01 = Math.Min(1f, lidOpen01 + safeDt / OpenLidDurationSec);
                    if (lidOpen01 >= 1f)
                    {
                        state = SlideRuleState.LiftingToHand;
                        lidOpenedEvent = true;
                    }
                    break;
                case SlideRuleState.LiftingToHand:
                    lift01 = Math.Min(1f, lift01 + safeDt / LiftDurationSec);
                    if (lift01 >= 1f)
                        state = SlideRuleState.InHand;
                    break;
                case SlideRuleState.FoldingForCase:
                    fold01 = Math.Min(1f, fold01 + safeDt / FoldDurationSec);
                    if (fold01 >= 1f)
                        state = SlideRuleState.ReturningToCase;
                    break;
                case SlideRuleState.ReturningToCase:
                    lift01 = Math.Max(0f, lift01 - safeDt / ReturnDurationSec);
                    if (lift01 <= 0f)
                        state = SlideRuleState.ClosingCase;
                    break;
                case SlideRuleState.ClosingCase:
                    lidOpen01 = Math.Max(0f, lidOpen01 - safeDt / CloseLidDurationSec);
                    if (lidOpen01 <= 0f)
                    {
                        state = SlideRuleState.InCaseClosed;
                        lidClosedEvent = true;
                    }
                    break;
                case SlideRuleState.InCaseClosed:
                case SlideRuleState.InHand:
                case SlideRuleState.RestingOnDesk:
                default:
                    break;
            }
        }

        private bool StepDeskOrFold(float safeDt, out bool foldFinishedEvent)
        {
            foldFinishedEvent = false;
            if (state == SlideRuleState.PlacingOnDesk)
            {
                desk01 = Math.Min(1f, desk01 + safeDt / DeskMoveDurationSec);
                if (desk01 >= 1f)
                    state = SlideRuleState.RestingOnDesk;
                return true;
            }
            if (state == SlideRuleState.LiftingFromDesk)
            {
                desk01 = Math.Max(0f, desk01 - safeDt / DeskMoveDurationSec);
                if (desk01 <= 0f)
                    state = SlideRuleState.InHand;
                return true;
            }
            if (state == SlideRuleState.FoldingInHand)
            {
                fold01 = Math.Min(1f, fold01 + safeDt / FoldDurationSec);
                if (fold01 >= 1f)
                {
                    state = SlideRuleState.InHand;
                    foldFinishedEvent = true;
                }
                return true;
            }
            return false;
        }

        /// <summary>Parabolic arc between hands (desk01 = 0) and resting beside the open case (desk01 = 1).</summary>
        internal static void EvaluateDeskMovePosition(
            float desk01,
            float hx, float hy, float hz,
            float dx, float dy, float dz,
            out float x, out float y, out float z)
        {
            float s = SmoothStep(Clamp(desk01, 0f, 1f));
            x = hx + (dx - hx) * s;
            y = hy + (dy - hy) * s + 4f * s * (1f - s) * DeskArcHeightM;
            z = hz + (dz - hz) * s;
        }

        /// <summary>
        /// Quadratic Bezier path whose control point rises straight above the felt cradle so the
        /// cylinder clears the wooden box rim before arcing toward the reader's hands.
        /// </summary>
        internal static void EvaluateLiftPosition(
            float lift01,
            float x0, float y0, float z0,
            float x2, float y2, float z2,
            out float x, out float y, out float z)
        {
            float s = SmoothStep(Clamp(lift01, 0f, 1f));
            float u = 1f - s;
            float y1 = y0 + ClearRimHeightM;
            float w0 = u * u;
            float w1 = 2f * u * s;
            float w2 = s * s;
            x = w0 * x0 + w1 * x0 + w2 * x2;
            y = w0 * y0 + w1 * y1 + w2 * y2;
            z = w0 * z0 + w1 * z0 + w2 * z2;
        }

        /// <summary>Keeps the rule horizontal until it clears the cradle, then turns upright.</summary>
        internal static float ComputeRotationBlend01(float lift01)
        {
            return SmoothStep(Clamp((lift01 - 0.15f) / 0.85f, 0f, 1f));
        }

        internal static float SmoothStep(float t)
        {
            float c = Clamp(t, 0f, 1f);
            return c * c * (3f - 2f * c);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
