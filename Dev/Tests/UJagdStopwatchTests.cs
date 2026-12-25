using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class UJagdStopwatchTests
    {
        [Fact]
        public void InitialState_IsStoppedAtZero()
        {
            var s = new UJagdStopwatchState();
            Assert.False(s.IsRunning);
            Assert.False(s.IsResetAnimating);
            Assert.Equal(0.0, s.ElapsedSeconds, 6);
            Assert.Equal(0.0, s.DisplayedSeconds, 6);
            Assert.Equal(0.0, s.MainHandDegreesCw, 6);
            Assert.Equal(0.0, s.SubHandDegreesCw, 6);
            Assert.Equal(0.0, s.DecimalUnits, 6);
        }

        [Fact]
        public void StartAndRun30Seconds_ReachesHalfTurnAnd50Units()
        {
            var s = new UJagdStopwatchState();
            Assert.True(s.ToggleStartStop());
            s.Step(30.0, 0.016f);

            Assert.Equal(30.0, s.ElapsedSeconds, 6);
            Assert.Equal(180.0, s.MainHandDegreesCw, 6);
            Assert.Equal(50.0, s.DecimalUnits, 6);
            Assert.Equal(15.0, s.SubHandDegreesCw, 6);
        }

        [Fact]
        public void Run60And720Seconds_MatchesOneToTwelveSubdialRatio()
        {
            var s = new UJagdStopwatchState();
            s.ToggleStartStop();
            s.Step(60.0, 0.016f);

            Assert.Equal(0.0, s.MainHandDegreesCw, 5);
            Assert.Equal(30.0, s.SubHandDegreesCw, 5);

            s.Step(660.0, 0.016f);
            Assert.Equal(0.0, s.MainHandDegreesCw, 5);
            Assert.Equal(0.0, s.SubHandDegreesCw, 5);
        }

        [Fact]
        public void StopFreezesTime_StartResumesFromStoppedValue()
        {
            var s = new UJagdStopwatchState();
            s.ToggleStartStop();
            s.Step(12.5, 0.016f);

            Assert.False(s.ToggleStartStop());
            s.Step(5.0, 0.016f);
            Assert.Equal(12.5, s.ElapsedSeconds, 6);

            Assert.True(s.ToggleStartStop());
            s.Step(2.5, 0.016f);
            Assert.Equal(15.0, s.ElapsedSeconds, 6);
        }

        [Fact]
        public void Reset_StopsAndAnimatesSmoothlyToZero()
        {
            var s = new UJagdStopwatchState();
            s.ToggleStartStop();
            s.Step(30.0, 0.016f);

            Assert.True(s.TriggerReset());
            Assert.False(s.IsRunning);
            Assert.Equal(0.0, s.ElapsedSeconds, 6);
            Assert.True(s.IsResetAnimating);

            s.Step(0.0, UJagdStopwatchState.ResetSnapDurationSec * 0.5f);
            Assert.True(s.DisplayedSeconds > 0.0 && s.DisplayedSeconds < 30.0);

            s.Step(0.0, UJagdStopwatchState.ResetSnapDurationSec);
            Assert.False(s.IsResetAnimating);
            Assert.Equal(0.0, s.DisplayedSeconds, 6);
            Assert.Equal(0.0, s.MainHandDegreesCw, 6);
            Assert.Equal(0.0, s.SubHandDegreesCw, 6);

            Assert.False(s.TriggerReset());
        }

        [Fact]
        public void ForceResetImmediate_AndRestartDuringResetSnap_CancelAnimationCleanly()
        {
            var s = new UJagdStopwatchState();
            s.ToggleStartStop();
            s.Step(25.0, 0.016f);

            Assert.True(s.TriggerReset());
            Assert.True(s.IsResetAnimating);

            // Restarting during reset snap cancels animation immediately and resumes from 0.
            Assert.True(s.ToggleStartStop());
            Assert.False(s.IsResetAnimating);
            Assert.Equal(0.0, s.DisplayedSeconds, 6);
            s.Step(10.0, 0.016f);
            Assert.Equal(10.0, s.ElapsedSeconds, 6);

            // ForceResetImmediate zeroes everything instantaneously even mid-reset.
            Assert.True(s.TriggerReset());
            Assert.True(s.IsResetAnimating);
            s.ForceResetImmediate();
            Assert.False(s.IsRunning);
            Assert.False(s.IsResetAnimating);
            Assert.Equal(0.0, s.ElapsedSeconds, 6);
            Assert.Equal(0.0, s.DisplayedSeconds, 6);
            Assert.Equal(0.0, s.MainHandDegreesCw, 6);
            Assert.Equal(0.0, s.SubHandDegreesCw, 6);
        }

        [Fact]
        public void AnimStateMachine_CoversLifecycleAndReversals()
        {
            var sm = new UJagdAnimStateMachine(1.0f, 2.0f, 0.5f, 0.8f);
            Assert.Equal(UJagdAnimPhase.Stowed, sm.Phase);
            Assert.False(sm.IsVisible);
            Assert.False(sm.RequestClick());

            sm.SetDesiredHeld(true);
            sm.Advance(0.4f);
            Assert.Equal(UJagdAnimPhase.Drawing, sm.Phase);
            Assert.True(sm.IsVisible);

            // Mid-draw cancel reverses back to Stowed.
            sm.SetDesiredHeld(false);
            sm.Advance(0.5f);
            Assert.Equal(UJagdAnimPhase.Stowed, sm.Phase);

            // Full draw -> Hold -> Click -> Hold -> mid-stow re-draw -> Hold -> Stow.
            sm.SetDesiredHeld(true);
            sm.Advance(0.01f);
            sm.Advance(1.1f);
            Assert.Equal(UJagdAnimPhase.Holding, sm.Phase);
            Assert.True(sm.RequestClick());
            Assert.Equal(UJagdAnimPhase.Clicking, sm.Phase);

            // Rapid re-click restarts clip time cleanly.
            sm.Advance(0.2f);
            Assert.True(sm.RequestClick());
            Assert.Equal(0.0, sm.ClipTime, 6);

            sm.Advance(0.6f);
            Assert.Equal(UJagdAnimPhase.Holding, sm.Phase);

            sm.SetDesiredHeld(false);
            sm.Advance(0.01f);
            Assert.Equal(UJagdAnimPhase.Stowing, sm.Phase);

            // Mid-stow re-draw reverses back to Holding.
            sm.Advance(0.3f);
            sm.SetDesiredHeld(true);
            sm.Advance(0.4f);
            Assert.Equal(UJagdAnimPhase.Holding, sm.Phase);

            sm.SetDesiredHeld(false);
            sm.Advance(0.01f);
            sm.Advance(1.0f);
            Assert.Equal(UJagdAnimPhase.Stowed, sm.Phase);

            sm.SetDesiredHeld(true);
            sm.Advance(0.2f);
            sm.ResetImmediate();
            Assert.Equal(UJagdAnimPhase.Stowed, sm.Phase);
            Assert.False(sm.DesiredHeld);
        }

        [Fact]
        public void NightGlowIntensity_FollowsInteriorPresetsAndSunZenith()
        {
            Assert.Equal(0.0f, UJagdStopwatchState.ComputeNightGlowIntensity(false, 50.0, 0), 5);
            Assert.Equal(0.5f, UJagdStopwatchState.ComputeNightGlowIntensity(false, 92.0, 0), 5);
            Assert.Equal(1.0f, UJagdStopwatchState.ComputeNightGlowIntensity(false, 105.0, 0), 5);

            float normal = UJagdStopwatchState.ComputeNightGlowIntensity(true, 50.0, 0);
            float red = UJagdStopwatchState.ComputeNightGlowIntensity(true, 50.0, 1);
            float blue = UJagdStopwatchState.ComputeNightGlowIntensity(true, 50.0, 2);
            Assert.Equal(0.0f, normal, 5);
            Assert.True(normal < red && red < blue);
        }

        [Fact]
        public void CalibrationReader_ParsesValidAndRejectsInvalid()
        {
            const string valid = "{"
                + "\"mainHandAxis\":{\"x\":0,\"y\":0,\"z\":1},"
                + "\"subHandAxis\":{\"x\":0,\"y\":0,\"z\":1},"
                + "\"mainAuthoredRot\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
                + "\"subAuthoredRot\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
                + "\"viewPitchOffsetDeg\":13.0,"
                + "\"drawDuration\":0.958,"
                + "\"holdDuration\":1.958,"
                + "\"clickDuration\":0.458,"
                + "\"stowDuration\":0.792"
                + "}";
            UJagdCalibrationData data = UJagdCalibrationReader.Read(valid);
            Assert.Equal(1f, data.MainAxisZ, 5);
            Assert.Equal(13.0f, data.ViewPitchOffsetDeg, 5);
            Assert.Equal(0.958f, data.DrawDuration, 5);

            Assert.Throws<FormatException>(() => UJagdCalibrationReader.Read("{}"));
            Assert.Throws<FormatException>(() => UJagdCalibrationReader.Read(valid.Replace("\"z\":1", "\"z\":5")));
            Assert.Throws<FormatException>(() => UJagdCalibrationReader.Read(valid.Replace("0.958", "0")));
        }
    }
}
