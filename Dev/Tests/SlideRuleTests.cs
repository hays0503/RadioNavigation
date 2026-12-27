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

        [Theory]
        [InlineData(48.5, 19.0, 50, 29.0, 89, 4.5, 59.5)]
        [InlineData(19.0, 48.5, 75, 53.5, 44, 29.5, 57.0)]
        public void Kinematics_ManualPage18_BothHalfMinuteRunsFitTheScales(
            double lat, double dec, int xDeg, double xMin, int azDeg, double azMin, double hMin)
        {
            const double t = 73.5;
            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetII(dec));
            rule.SetLocked(true);
            Assert.True(rule.SetI(t));
            double x = Math.Round(rule.ReadingII * 120) / 120;
            Assert.Equal(xDeg + xMin / 60, x, 8);
            double acuteY = 180 - (90 - lat + x);

            rule.SetLocked(false);
            Assert.True(rule.SetI(x));
            Assert.True(rule.SetII(t));
            rule.SetLocked(true);
            Assert.True(rule.SetI(acuteY));
            double az = Math.Round(rule.ReadingII * 120) / 120;
            Assert.Equal(azDeg + azMin / 60, az, 8);

            rule.SetLocked(false);
            Assert.True(rule.SetI(az));
            Assert.True(rule.SetII(acuteY));
            rule.SetLocked(true);
            Assert.True(rule.SetI(0));
            Assert.Equal(24 + hMin / 60, Math.Round(rule.ReadingII * 120) / 120, 8);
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
            for (int i = 0; i < SlideRuleActionBarLabels.ButtonCount; i++)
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
            string outerTip = SlideRuleActionBarLabels.OuterCursorTooltip(lang);
            string innerTip = SlideRuleActionBarLabels.InnerTubeTooltip(lang, false);
            Assert.Contains("F", outerTip);
            Assert.Contains("Shift", outerTip);
            Assert.DoesNotContain("Alt", outerTip);
            Assert.Contains("F", innerTip);
            Assert.Contains("Shift", innerTip);
            Assert.DoesNotContain("Alt", innerTip);

            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.ClosedCaseTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.RestingRuleTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.OpenCaseTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.InnerTubeTooltip(lang, true)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.LockingKnobTooltip(lang, false)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.LockingKnobTooltip(lang, true)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.BaseGripTooltip(lang)));
            Assert.False(string.IsNullOrEmpty(NavigationTableBookMath.GetSlideRuleActionLabel(lang)));
            Assert.False(string.IsNullOrEmpty(NavigationTableBookMath.GetSlideRuleActionDescription(lang)));
        }

        [Fact]
        public void AnimState_DeskPausePickUpFoldInHandAndReturnFromDesk()
        {
            var anim = new SlideRuleAnimState();
            anim.TakeFromCase();
            for (int i = 0; i < 16; i++)
                anim.Step(0.08f);
            Assert.True(anim.IsInHand);

            anim.FoldInHands();
            Assert.True(anim.IsFoldingInHand);
            Assert.True(anim.IsActiveForReader);
            bool foldDone = false;
            for (int i = 0; i < 6; i++)
            {
                bool o;
                bool c;
                bool f;
                anim.Step(0.08f, out o, out c, out f);
                if (f) foldDone = true;
            }
            Assert.True(foldDone);
            Assert.True(anim.IsInHand);

            anim.PlaceOnDesk();
            Assert.Equal(SlideRuleState.PlacingOnDesk, anim.State);
            for (int i = 0; i < 6; i++)
                anim.Step(0.08f);
            Assert.True(anim.IsRestingOnDesk);
            Assert.False(anim.IsActiveForReader);
            Assert.Equal(1f, anim.Desk01, 4);

            float mx;
            float my;
            float mz;
            SlideRuleAnimState.EvaluateDeskMovePosition(0.5f, 0f, 0.2f, 0f, 0.3f, 0.04f, -0.2f, out mx, out my, out mz);
            Assert.True(my > 0.12f + 0.03f);

            anim.TakeFromCase();
            Assert.Equal(SlideRuleState.LiftingFromDesk, anim.State);
            for (int i = 0; i < 6; i++)
                anim.Step(0.08f);
            Assert.True(anim.IsInHand);

            anim.PlaceOnDesk();
            for (int i = 0; i < 6; i++)
                anim.Step(0.08f);
            anim.ReturnToCase(true);
            Assert.True(anim.ReturnFromDesk);
            Assert.Equal(SlideRuleState.FoldingForCase, anim.State);
            for (int i = 0; i < 20; i++)
                anim.Step(0.08f);
            Assert.Equal(SlideRuleState.InCaseClosed, anim.State);
        }

        [Fact]
        public void Kinematics_NudgeSpiralRespectsLockAndZeroStop()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.NudgeSpiral(false, 0.5));
            Assert.Equal(0.5, rule.CursorLift, 6);
            Assert.Equal(0.5, rule.InnerLift, 6);
            Assert.True(rule.NudgeSpiral(true, 1.0));
            Assert.Equal(1.5, rule.InnerLift, 6);

            rule.SetLocked(true);
            Assert.False(rule.NudgeSpiral(true, 0.2));
            Assert.Equal(1.5, rule.InnerLift, 6);
            Assert.True(rule.NudgeSpiral(false, 0.2));
            Assert.Equal(0.7, rule.CursorLift, 6);
            Assert.Equal(1.5, rule.InnerLift, 6);
        }

        [Fact]
        public void Kinematics_NudgeSpiralClampsCursorAtUpperAndLowerStopsWithoutSlip()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.NudgeSpiral(false, 50.0));
            Assert.Equal(SlideRuleKinematics.MaxAngle, rule.ReadingI, 6);
            Assert.True(Math.Abs(rule.OffLineI) < 1e-9);
            double maxTurn = rule.CursorTurn;
            Assert.False(rule.NudgeSpiral(false, 1.0));
            Assert.Equal(maxTurn, rule.CursorTurn, 9);

            Assert.True(rule.NudgeSpiral(false, -50.0));
            Assert.Equal(0.0, rule.CursorLift, 9);
            Assert.Equal(0.0, rule.CursorTurn, 9);
            Assert.Equal(0.0, rule.ReadingI, 9);
            Assert.Equal(0.0, rule.OffLineI, 9);
            Assert.False(rule.NudgeSpiral(false, -1.0));
            Assert.Equal(0.0, rule.CursorTurn, 9);

            Assert.True(rule.SetI(0.0));
            Assert.True(rule.SetII(80.0));
            rule.SetLocked(true);
            Assert.True(rule.NudgeSpiral(false, 50.0));
            Assert.Equal(rule.InnerLift, rule.CursorLift, 9);
            Assert.Equal(0.0, rule.OffLineI, 9);
            Assert.Equal(SlideRuleKinematics.MaxAngle, rule.ReadingII, 6);
            double lockedTurn = rule.CursorTurn;
            Assert.False(rule.NudgeSpiral(false, 1.0));
            Assert.Equal(lockedTurn, rule.CursorTurn, 9);
        }

        [Fact]
        public void Kinematics_NudgeSpiralClampsInnerAtUpperAndLowerStopsWithoutSlip()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.NudgeSpiral(true, 100.0));
            Assert.Equal(SlideRuleKinematics.MinII, rule.ReadingII, 6);
            Assert.True(Math.Abs(rule.OffLineII) < 1e-9);
            double maxTurn = rule.InnerTurn;
            Assert.False(rule.NudgeSpiral(true, 1.0));
            Assert.Equal(maxTurn, rule.InnerTurn, 9);

            Assert.True(rule.NudgeSpiral(true, -100.0));
            Assert.Equal(0.0, rule.InnerLift, 9);
            Assert.Equal(0.0, rule.InnerTurn, 9);
            Assert.Equal(SlideRuleKinematics.MaxAngle, rule.ReadingII, 6);
            Assert.Equal(0.0, rule.OffLineII, 9);
            Assert.False(rule.NudgeSpiral(true, -1.0));
            Assert.Equal(0.0, rule.InnerTurn, 9);

            Assert.True(rule.SetII(10.0));
            Assert.True(rule.SetI(45.0));
            Assert.True(rule.NudgeSpiral(true, -100.0));
            Assert.Equal(0.0, rule.CursorLift, 9);
            Assert.Equal(0.0, rule.CursorTurn, 9);
            Assert.Equal(0.0, rule.InnerLift, 9);
            Assert.Equal(0.0, rule.InnerTurn, 9);
            Assert.Equal(0.0, rule.OffLineI, 9);
            Assert.Equal(0.0, rule.OffLineII, 9);
        }

        [Fact]
        public void Kinematics_FastDragsCannotJumpOverZeroStop()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetII(30));
            Assert.False(rule.DragCursor(0, -0.2));
            Assert.Equal(0, rule.CursorTurn);
            Assert.True(rule.DragCursor(0, 2.0));
            Assert.Equal(1 - SlideRuleKinematics.StopArc, rule.CursorTurn, 9);
            Assert.True(rule.DragCursor(0, -2.0));
            Assert.Equal(0, rule.CursorTurn);
            Assert.True(rule.DragCursor(0, 0.7));
            Assert.True(rule.NudgeSpiral(false, 2));
            Assert.Equal(1 - SlideRuleKinematics.StopArc, rule.CursorTurn, 9);
            Assert.True(rule.DragCursor(1, 0));
            Assert.True(rule.DragCursor(0, 0.25));
        }

        [Fact]
        public void Kinematics_ExactEndpointsAndSharedTravel()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetII(SlideRuleKinematics.MinII));
            Assert.Equal(SlideRuleKinematics.MinII, rule.ReadingII, 9);
            Assert.False(rule.SetII(SlideRuleKinematics.MinII - 1e-6));
            Assert.True(rule.SetI(SlideRuleKinematics.MaxAngle));
            Assert.Equal(SlideRuleKinematics.MaxAngle, rule.ReadingI, 9);
            Assert.False(rule.SetI(90));
            Assert.False(rule.SetII(SlideRuleKinematics.MinII));
            Assert.True(rule.SetII(SlideRuleKinematics.MaxAngle));
            Assert.Equal(SlideRuleKinematics.MaxAngle, rule.ReadingII, 9);
            Assert.False(rule.SetII(SlideRuleKinematics.MaxAngle + 1e-6));
        }

        [Fact]
        public void Kinematics_FreeDragAllowsIndependentRotationAtUpperStop()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.NudgeSpiral(false, 50.0));
            double stopLift = rule.CursorLift;
            double stopTurn = rule.CursorTurn;

            Assert.True(rule.DragCursor(0.0, 0.25));
            Assert.Equal(stopLift, rule.CursorLift, 9);
            Assert.Equal(stopTurn + 0.25, rule.CursorTurn, 9);
        }

        [Fact]
        public void HitTestPart_OutDistReturnsExactDistance()
        {
            double dist;
            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.16, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5, out dist));
            Assert.Equal(0.30 - SlideRuleKinematics.OuterRadius, dist, 6);
            Assert.Null(SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.31, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5, out dist));
            Assert.Equal(2.5, dist, 6);
        }

        [Fact]
        public void HitTestPart_DisjointZonesAtRestAndCutoutWindowII()
        {
            Assert.Equal("base", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.02, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.08, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.16, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.23, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("inner", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.25, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.028, -0.30, 0.25, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("inner", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.264, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Equal("knob", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.275, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Null(SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.31, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
            Assert.Null(SlideRuleKinematics.HitTestPart(0.06, -0.30, 0.16, 0.0, 1.0, 0.0, 0.0, 0.0, 2.5));
        }

        [Fact]
        public void HitTestPart_ExtendedPositionsAndTopKnobCap()
        {
            const double cLift = 5.0;
            const double iLift = 25.0;
            const double rel = (iLift - cLift) * SlideRuleKinematics.Pitch;

            Assert.Equal("outer", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.23, 0.0, 1.0, 0.0, cLift, iLift, 2.5));
            Assert.Equal("inner", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.30, 0.0, 1.0, 0.0, cLift, iLift, 2.5));
            Assert.Equal("inner", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.264 + rel, 0.0, 1.0, 0.0, cLift, iLift, 2.5));
            Assert.Equal("knob", SlideRuleKinematics.HitTestPart(0.0, -0.30, 0.275 + rel, 0.0, 1.0, 0.0, cLift, iLift, 2.5));
            Assert.Equal("base", SlideRuleKinematics.HitTestPart(0.0, -0.30, -0.01, 0.0, 1.0, 0.0, cLift, iLift, 2.5));
            Assert.Equal("knob", SlideRuleKinematics.HitTestPart(0.0, 0.0, 0.40, 0.0, 0.0, -1.0, 0.0, 0.0, 2.5));
        }

        [Fact]
        public void Kinematics_SnapshotRestoresScalesAndLockAcrossReset()
        {
            var rule = new SlideRuleKinematics();
            Assert.True(rule.SetII(15.0));
            Assert.True(rule.SetI(38.5));
            rule.SetLocked(true);
            SlideRuleSnapshot snap = rule.CaptureSnapshot();

            rule.ResetZero();
            Assert.True(rule.IsFolded);
            Assert.False(rule.Locked);

            rule.RestoreSnapshot(snap);
            Assert.Equal(snap.CursorLift, rule.CursorLift, 9);
            Assert.Equal(snap.CursorTurn, rule.CursorTurn, 9);
            Assert.Equal(snap.InnerLift, rule.InnerLift, 9);
            Assert.Equal(snap.InnerTurn, rule.InnerTurn, 9);
            Assert.True(rule.Locked);
        }

        [Fact]
        public void AnimState_ForceRestingOnDeskImmediateSetsOpenDeskPose()
        {
            var anim = new SlideRuleAnimState();
            anim.ForceRestingOnDeskImmediate();
            Assert.Equal(SlideRuleState.RestingOnDesk, anim.State);
            Assert.Equal(1f, anim.LidOpen01, 4);
            Assert.Equal(1f, anim.Lift01, 4);
            Assert.Equal(1f, anim.Desk01, 4);
            Assert.Equal(0f, anim.Fold01, 4);
            Assert.False(anim.ReturnFromDesk);
        }

        [Theory]
        [InlineData("ru")]
        [InlineData("de")]
        [InlineData("en")]
        public void Labels_ButtonCountAndEscHintMatchDeskVsCase(string lang)
        {
            Assert.Equal(8, SlideRuleActionBarLabels.ButtonCount);
            Assert.Contains("Esc", SlideRuleActionBarLabels.ButtonTooltip(lang, 5, false));
            Assert.DoesNotContain("Esc", SlideRuleActionBarLabels.ButtonTooltip(lang, 6, false));
            Assert.Contains("T", SlideRuleActionBarLabels.ButtonTooltip(lang, 7, false));
            Assert.DoesNotContain("/ N", SlideRuleActionBarLabels.ButtonTooltip(lang, 7, false));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.ScratchpadTitle(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.ScratchpadEraseLabel(lang)));
            Assert.False(string.IsNullOrEmpty(SlideRuleActionBarLabels.ScratchpadEraseTooltip(lang)));
        }

        [Fact]
        public void ScratchpadModel_SupportsManualEntryWrapClearAndDegreeAlias()
        {
            var pad = new SlideRuleScratchpadModel();
            Assert.Equal(8, SlideRuleScratchpadModel.FieldCount);
            Assert.False(pad.HasAnyText);
            Assert.False(pad.IsOpen);

            pad.ToggleOpen();
            Assert.True(pad.IsOpen);
            Assert.True(pad.IsEditing);
            Assert.Equal(0, pad.ActiveField);

            Assert.True(pad.ApplyTypedText("10*27.0'N"));
            Assert.Equal("10°27.0'N", pad.GetValue(0));
            Assert.True(pad.HasAnyText);
            int rev = pad.Revision;

            Assert.True(pad.Backspace());
            Assert.Equal("10°27.0'", pad.GetValue(0));
            Assert.True(pad.Revision > rev);

            pad.StepField(-1);
            Assert.Equal(7, pad.ActiveField);
            Assert.True(pad.ApplyTypedText("123456789012345678"));
            Assert.Equal(SlideRuleScratchpadModel.MaxFieldLength, pad.GetValue(7).Length);

            pad.StepField(1);
            Assert.Equal(0, pad.ActiveField);
            Assert.True(pad.ClearAll());
            Assert.False(pad.HasAnyText);
            pad.Close();
            Assert.False(pad.IsOpen);
        }
    }
}
