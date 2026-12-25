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
        ClosingCase = 6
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
        internal const float ClearRimHeightM = 0.095f;

        internal const float DefaultReadingDistanceM = 0.26f;
        internal const float WindowReadingDistanceM = 0.115f;
        internal const float MinReadingDistanceM = 0.095f;
        internal const float MaxReadingDistanceM = 0.36f;

        private const float MaxDtSec = 0.1f;

        private SlideRuleState state;
        private float lidOpen01;
        private float lift01;
        private float fold01;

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

        internal float LidAngleDeg
        {
            get { return SmoothStep(lidOpen01) * LidOpenAngleDeg; }
        }

        internal bool IsInHand
        {
            get { return state == SlideRuleState.InHand; }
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
                    || state == SlideRuleState.InHand;
            }
        }

        internal void TakeFromCase()
        {
            if (state == SlideRuleState.InCaseClosed || state == SlideRuleState.ClosingCase)
            {
                state = SlideRuleState.OpeningCase;
                return;
            }
            if (state == SlideRuleState.ReturningToCase || state == SlideRuleState.FoldingForCase)
            {
                fold01 = 0f;
                state = SlideRuleState.LiftingToHand;
            }
        }

        internal void ReturnToCase(bool needsFold)
        {
            if (state == SlideRuleState.InHand)
            {
                if (needsFold)
                {
                    fold01 = 0f;
                    state = SlideRuleState.FoldingForCase;
                }
                else
                {
                    state = SlideRuleState.ReturningToCase;
                }
                return;
            }
            if (state == SlideRuleState.LiftingToHand)
            {
                state = needsFold ? SlideRuleState.FoldingForCase : SlideRuleState.ReturningToCase;
                fold01 = 0f;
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
        }

        internal void Step(float dt)
        {
            Step(dt, out _, out _);
        }

        internal void Step(float dt, out bool lidOpenedEvent, out bool lidClosedEvent)
        {
            lidOpenedEvent = false;
            lidClosedEvent = false;
            float safeDt = Clamp(dt, 0f, MaxDtSec);
            if (safeDt <= 0f)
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
                default:
                    break;
            }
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
