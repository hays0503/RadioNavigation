using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class SlideRuleTests
    {
        [Fact]
        public void Kinematics_WorkedThreeStepExampleMatchesSphericalTrigonometry()
        {
            const double lat = 36.0 + 51.6 / 60.0;
            const double absDec = 10.0 + 27.0 / 60.0;
            const double lha = 53.0 + 15.3 / 60.0;

            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetI(0.0));
            Assert.True(rule.SetII(absDec));
            rule.SetLocked(true);
            Assert.True(rule.SetI(lha));
            double x = rule.ReadingII;
            Assert.InRange(x, 17.0 + 7.9 / 60.0, 17.0 + 8.1 / 60.0);

            double b = lat + x;
            rule.SetLocked(false);
            Assert.True(rule.SetI(x));
            Assert.True(rule.SetII(lha));
            rule.SetLocked(true);
            Assert.True(rule.SetI(90.0 - b));
            double az = rule.ReadingII;
            Assert.InRange(az, 57.0 + 42.3 / 60.0, 57.0 + 42.5 / 60.0);

            rule.SetLocked(false);
            Assert.True(rule.SetI(az));
            Assert.True(rule.SetII(90.0 - b));
            rule.SetLocked(true);
            Assert.True(rule.SetI(0.0));
            double h = rule.ReadingII;
            Assert.InRange(h, 21.0 + 13.0 / 60.0, 21.0 + 13.2 / 60.0);
        }

        [Fact]
        public void Kinematics_ZeroStopBlocksLowerRevolutionAndAllowsAboveStopLift()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.MoveInner(2.0, 2.0));
            Assert.False(rule.MoveCursor(0.5, 1.0 - SlideRuleKinematics.StopArc * 0.5));
            Assert.True(rule.MoveCursor(SlideRuleKinematics.StopLift + 0.05, 1.0 - SlideRuleKinematics.StopArc * 0.5));
        }

        [Fact]
        public void Kinematics_LockBlocksInnerButAllowsCursor()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetI(0.0));
            Assert.True(rule.SetII(30.0));
            double lockedLift = rule.InnerLift;
            rule.SetLocked(true);

            Assert.False(rule.MoveInner(lockedLift + 0.2, rule.InnerTurn + 0.2));
            Assert.False(rule.DragInner(0.2, 0.2));
            Assert.True(rule.SetI(45.0));
            Assert.Equal(lockedLift, rule.InnerLift, 8);
            Assert.False(rule.DragCursor(lockedLift + 1.0, 0.1) && rule.CursorLift > lockedLift + 1e-9);
        }

        [Fact]
        public void Kinematics_DragCursorFromRestCarriesUnlockedInnerCylinder()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.IsFolded);
            Assert.True(rule.DragCursor(0.5, 0.5));
            Assert.Equal(0.5, rule.CursorLift, 6);
            Assert.Equal(0.5, rule.InnerLift, 6);
            Assert.Equal(0.5, rule.CursorTurn, 6);
            Assert.Equal(0.5, rule.InnerTurn, 6);
        }

        [Fact]
        public void Kinematics_FoldReturnsToZeroKeepingCursorBelowInner()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.MoveInner(5.0, 5.0));
            Assert.True(rule.SetI(35.0));
            Assert.True(rule.SetII(20.0));
            rule.SetLocked(true);
            Assert.False(rule.IsFolded);

            rule.CaptureFoldStart();
            Assert.False(rule.Locked);
            for (int step = 1; step <= 10; step++)
            {
                rule.ApplyFoldFraction(step / 10.0);
                Assert.True(rule.CursorLift <= rule.InnerLift + 1e-9);
            }
            Assert.True(rule.IsFolded);
        }

        [Fact]
        public void AnimState_FullTakeAndStowCycleAndVerticalClearance()
        {
            var anim = new SlideRuleAnimState();
            Assert.Equal(SlideRuleState.InCaseClosed, anim.State);

            anim.TakeFromCase();
            Assert.Equal(SlideRuleState.OpeningCase, anim.State);

            bool opened = false;
            for (int i = 0; i < 6; i++)
            {
                bool o;
                bool c;
                anim.Step(0.08f, out o, out c);
                if (o) opened = true;
            }
            Assert.True(opened);
            Assert.Equal(SlideRuleState.LiftingToHand, anim.State);
            Assert.Equal(SlideRuleAnimState.LidOpenAngleDeg, anim.LidAngleDeg, 3);

            // Bezier lift rises steeply above cradle before moving laterally.
            float x;
            float y;
            float z;
            SlideRuleAnimState.EvaluateLiftPosition(0.35f, 0f, 0.04f, 0f, 0.40f, 0.30f, 0.20f, out x, out y, out z);
            Assert.True(y > 0.09f);
            Assert.True(y - 0.04f > x);
            Assert.True(z < 0.02f);

            for (int i = 0; i < 10; i++)
                anim.Step(0.08f);
            Assert.True(anim.IsInHand);

            anim.ReturnToCase(true);
            Assert.Equal(SlideRuleState.FoldingForCase, anim.State);
            for (int i = 0; i < 20; i++)
                anim.Step(0.08f);
            Assert.Equal(SlideRuleState.InCaseClosed, anim.State);
            Assert.Equal(0f, anim.LidOpen01, 4);
            Assert.Equal(0f, anim.Lift01, 4);
        }

        [Fact]
        public void AnimState_ReversalsAndForceStow()
        {
            var anim = new SlideRuleAnimState();
            anim.TakeFromCase();
            anim.Step(0.10f);
            anim.ReturnToCase(false);
            Assert.Equal(SlideRuleState.ClosingCase, anim.State);
            anim.TakeFromCase();
            Assert.Equal(SlideRuleState.OpeningCase, anim.State);

            for (int i = 0; i < 6; i++)
                anim.Step(0.08f);
            Assert.Equal(SlideRuleState.LiftingToHand, anim.State);
            anim.Step(0.10f);
            anim.ReturnToCase(false);
            Assert.Equal(SlideRuleState.ReturningToCase, anim.State);
            anim.TakeFromCase();
            Assert.Equal(SlideRuleState.LiftingToHand, anim.State);

            anim.ForceStowImmediate();
            Assert.Equal(SlideRuleState.InCaseClosed, anim.State);
            Assert.Equal(0f, anim.LidAngleDeg, 4);
        }

        [Theory]
        [InlineData("ru")]
        [InlineData("de")]
        [InlineData("en")]
        public void Labels_AreLocalizedAndFreeOfNumericReadouts(string lang)
        {
            for (int i = 0; i < 5; i++)
            {
                string label = SlideRuleActionBarLabels.ButtonLabel(lang, i);
                string tipFree = SlideRuleActionBarLabels.ButtonTooltip(lang, i, false);
                string tipLock = SlideRuleActionBarLabels.ButtonTooltip(lang, i, true);
                Assert.False(string.IsNullOrEmpty(label));
                Assert.False(string.IsNullOrEmpty(tipFree));
                Assert.False(string.IsNullOrEmpty(tipLock));
                Assert.DoesNotContain("\u00b0", label);
                Assert.DoesNotContain("\u00b0", tipFree);
            }
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.ClosedCaseTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.OuterCursorTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.InnerTubeTooltip(lang, false)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.InnerTubeTooltip(lang, true)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.LockingKnobTooltip(lang, false)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.LockingKnobTooltip(lang, true)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.BaseGripTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(NavigationTableBookMath.GetSlideRuleActionLabel(lang)));
            Assert.False(string.IsNullOrEmpty(NavigationTableBookMath.GetSlideRuleActionDescription(lang)));
        }
    }
}
