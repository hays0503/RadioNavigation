using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class KMWristwatchTests
    {
        [Fact]
        public void ClockMath_ComputesMidnightAndReferenceAngles()
        {
            double hourDeg;
            double minuteDeg;
            double secondDeg;

            KMWristwatchClockMath.ComputeHandAnglesCw(new DateTime(1942, 5, 1, 0, 0, 0), out hourDeg, out minuteDeg, out secondDeg);
            Assert.Equal(0.0, hourDeg, 6);
            Assert.Equal(0.0, minuteDeg, 6);
            Assert.Equal(0.0, secondDeg, 6);

            KMWristwatchClockMath.ComputeHandAnglesCw(new DateTime(1942, 5, 1, 3, 15, 30), out hourDeg, out minuteDeg, out secondDeg);
            Assert.Equal(97.75, hourDeg, 6);
            Assert.Equal(93.0, minuteDeg, 6);
            Assert.Equal(180.0, secondDeg, 6);
        }

        [Fact]
        public void ClockMath_QuantizesSmallSecondsToFiveHertz()
        {
            double h1, m1, s1;
            double h2, m2, s2;

            KMWristwatchClockMath.ComputeHandAnglesCw(
                new DateTime(1942, 5, 1, 10, 9, 35, 190), out h1, out m1, out s1);
            KMWristwatchClockMath.ComputeHandAnglesCw(
                new DateTime(1942, 5, 1, 10, 9, 35, 200), out h2, out m2, out s2);

            Assert.Equal(210.0, s1, 6);
            Assert.Equal(211.2, s2, 6);
            Assert.Equal(KMWristwatchClockMath.DegreesPerSecondTick, s2 - s1, 6);
        }

        [Fact]
        public void ClockMath_WrapsFullDayAndNegativeSeconds()
        {
            double hourDeg;
            double minuteDeg;
            double secondDeg;

            KMWristwatchClockMath.ComputeHandAnglesFromDaySeconds(86400.0, out hourDeg, out minuteDeg, out secondDeg);
            Assert.Equal(0.0, hourDeg, 6);
            Assert.Equal(0.0, minuteDeg, 6);
            Assert.Equal(0.0, secondDeg, 6);

            KMWristwatchClockMath.ComputeHandAnglesFromDaySeconds(-0.2, out hourDeg, out minuteDeg, out secondDeg);
            Assert.Equal(358.8, secondDeg, 6);
            Assert.Equal((59.8 / 60.0 + 59.0) * 6.0, minuteDeg, 5);
            Assert.InRange(hourDeg, 359.99, 360.0);
        }

        [Fact]
        public void AnimStateMachine_CoversLifecycleLoopAndReversals()
        {
            var sm = new KMWatchAnimStateMachine(1.0f, 2.0f, 0.8f);
            Assert.Equal(KMWatchAnimPhase.Stowed, sm.Phase);
            Assert.False(sm.IsVisible);
            Assert.False(sm.DesiredHeld);

            sm.SetDesiredHeld(true);
            sm.Advance(0.01f);
            Assert.Equal(KMWatchAnimPhase.Drawing, sm.Phase);
            Assert.True(sm.IsVisible);

            // Mid-draw cancel reverses back to Stowed.
            sm.Advance(0.4f);
            sm.SetDesiredHeld(false);
            sm.Advance(0.5f);
            Assert.Equal(KMWatchAnimPhase.Stowed, sm.Phase);
            Assert.Equal(0.0, sm.ClipTime, 6);

            // Full draw enters Holding and loops modulo holdDuration.
            sm.SetDesiredHeld(true);
            sm.Advance(0.01f);
            sm.Advance(1.1f);
            Assert.Equal(KMWatchAnimPhase.Holding, sm.Phase);
            Assert.Equal(0.0, sm.ClipTime, 6);

            sm.Advance(1.5f);
            Assert.Equal(1.5, sm.ClipTime, 5);
            sm.Advance(1.0f);
            Assert.Equal(0.5, sm.ClipTime, 5);

            // Mid-stow re-draw reverses back to Holding.
            sm.SetDesiredHeld(false);
            sm.Advance(0.01f);
            Assert.Equal(KMWatchAnimPhase.Stowing, sm.Phase);
            sm.Advance(0.3f);
            sm.SetDesiredHeld(true);
            sm.Advance(0.4f);
            Assert.Equal(KMWatchAnimPhase.Holding, sm.Phase);

            // Full stow returns to Stowed.
            sm.SetDesiredHeld(false);
            sm.Advance(0.01f);
            sm.Advance(1.0f);
            Assert.Equal(KMWatchAnimPhase.Stowed, sm.Phase);

            // ResetImmediate clears active draw immediately.
            sm.SetDesiredHeld(true);
            sm.Advance(0.01f);
            sm.Advance(0.2f);
            sm.ResetImmediate();
            Assert.Equal(KMWatchAnimPhase.Stowed, sm.Phase);
            Assert.Equal(0.0, sm.ClipTime, 6);
            Assert.False(sm.DesiredHeld);
        }

        [Fact]
        public void CalibrationReader_ParsesValidAndRejectsInvalid()
        {
            const string valid = "{"
                + "\"hourHandAxis\":{\"x\":0,\"y\":0,\"z\":1},"
                + "\"minuteHandAxis\":{\"x\":0,\"y\":0,\"z\":1},"
                + "\"secondHandAxis\":{\"x\":0,\"y\":0,\"z\":1},"
                + "\"hourAuthoredRot\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
                + "\"minuteAuthoredRot\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
                + "\"secondAuthoredRot\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},"
                + "\"viewPitchOffsetDeg\":15.0,"
                + "\"drawDuration\":1.458,"
                + "\"holdDuration\":1.958,"
                + "\"stowDuration\":1.042"
                + "}";
            KMWatchCalibrationData data = KMWatchCalibrationReader.Read(valid);
            Assert.Equal(1f, data.HourAxisZ, 5);
            Assert.Equal(1f, data.MinuteAxisZ, 5);
            Assert.Equal(1f, data.SecondAxisZ, 5);
            Assert.Equal(15.0f, data.ViewPitchOffsetDeg, 5);
            Assert.Equal(1.458f, data.DrawDuration, 5);
            Assert.Equal(1.958f, data.HoldDuration, 5);
            Assert.Equal(1.042f, data.StowDuration, 5);

            Assert.Throws<FormatException>(() => KMWatchCalibrationReader.Read("{}"));
            Assert.Throws<FormatException>(() => KMWatchCalibrationReader.Read(valid.Replace("\"z\":1", "\"z\":5")));
            Assert.Throws<FormatException>(() => KMWatchCalibrationReader.Read(valid.Replace("\"w\":1", "\"w\":3")));
            Assert.Throws<FormatException>(() => KMWatchCalibrationReader.Read(valid.Replace("1.458", "0")));
        }

        [Fact]
        public void WalkAutoStow_LowersOnSecondToThirdStepAndHandlesIdleSprintAndReset()
        {
            var tracker = new KMWatchWalkAutoStow();
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);

            // Standing still never triggers stow.
            for (int i = 0; i < 40; i++)
                Assert.False(tracker.Step(0.05f, false, false, true));
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);

            // While arm is still raising (armReady = false), walking does not accumulate or trigger.
            for (int i = 0; i < 40; i++)
                Assert.False(tracker.Step(0.05f, true, false, false));
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);

            // Walking stays up through 1 step (0.54s) and 2 steps (1.08s), then triggers at ~1.22s (2.25 steps).
            bool triggered = false;
            float elapsed = 0f;
            for (int i = 0; i < 40; i++)
            {
                elapsed += 0.05f;
                if (tracker.Step(0.05f, true, false, true))
                {
                    triggered = true;
                    break;
                }
            }
            Assert.True(triggered);
            Assert.InRange(elapsed, 1.15f, 1.35f);
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);

            // Sprinting triggers faster (~0.82s).
            triggered = false;
            elapsed = 0f;
            for (int i = 0; i < 30; i++)
            {
                elapsed += 0.05f;
                if (tracker.Step(0.05f, true, true, true))
                {
                    triggered = true;
                    break;
                }
            }
            Assert.True(triggered);
            Assert.InRange(elapsed, 0.75f, 0.95f);

            // Stopping after 1 step decays back to 0 so a later single step does not trigger stow.
            for (int i = 0; i < 11; i++)
                Assert.False(tracker.Step(0.05f, true, false, true));
            Assert.True(tracker.AccumulatedSteps > 0.9f);
            for (int i = 0; i < 20; i++)
                Assert.False(tracker.Step(0.05f, false, false, true));
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);
            for (int i = 0; i < 11; i++)
                Assert.False(tracker.Step(0.05f, true, false, true));

            // Reset clears accumulated steps immediately.
            Assert.True(tracker.AccumulatedSteps > 0.9f);
            tracker.Reset();
            Assert.Equal(0f, tracker.AccumulatedSteps, 5);
        }

        [Fact]
        public void InspectZoom_SmoothlyPullsCloserOnRmbAndResetsOnRelease()
        {
            var zoom = new KMWatchInspectZoom();
            Assert.Equal(0f, zoom.Blend, 5);
            Assert.Equal(1f, zoom.BobAttenuation, 5);
            Assert.Equal(0f, zoom.TickVolume, 5); // no ticking at arm's length

            // Non-positive and non-finite deltas are safely ignored.
            zoom.Step(0f, true);
            zoom.Step(-0.1f, true);
            zoom.Step(float.NaN, true);
            Assert.Equal(0f, zoom.Blend, 5);

            // Holding RMB smoothly eases toward 1.0 (skeletal KM_Watch_Inspect blend).
            zoom.Step(0.05f, true);
            Assert.InRange(zoom.Blend, 0.25f, 0.55f);
            Assert.InRange(zoom.TickVolume, 0.0001f, KMWatchInspectZoom.MaxTickVolume * 0.5f);
            for (int i = 0; i < 30; i++)
                zoom.Step(0.05f, true);
            Assert.Equal(1f, zoom.Blend, 5);
            Assert.Equal(0.3f, zoom.BobAttenuation, 5);
            Assert.Equal(KMWatchInspectZoom.MaxTickVolume, zoom.TickVolume, 5);

            // Releasing RMB eases smoothly back to 0.0.
            for (int i = 0; i < 30; i++)
                zoom.Step(0.05f, false);
            Assert.Equal(0f, zoom.Blend, 5);
            Assert.Equal(1f, zoom.BobAttenuation, 5);
            Assert.Equal(0f, zoom.TickVolume, 5);

            // Reset snaps immediately back to 0.0.
            zoom.Step(0.1f, true);
            Assert.True(zoom.Blend > 0.5f);
            zoom.Reset();
            Assert.Equal(0f, zoom.Blend, 5);
        }

        [Fact]
        public void DialTint_DimsWhiteLampsAndStrongSunOnly()
        {
            // Inside the boat only the lamp set matters; sunlight does not reach the dial there.
            Assert.Equal(KMWatchDialTint.WhiteLamps, KMWatchDialTint.Compute(true, 0, 0f), 5);
            Assert.Equal(KMWatchDialTint.WhiteLamps, KMWatchDialTint.Compute(true, 0, 5f), 5);
            Assert.Equal(1f, KMWatchDialTint.Compute(true, 1, 5f), 5);

            // Shade, weak sun and an unreadable sun leave the dial alone.
            Assert.Equal(1f, KMWatchDialTint.Compute(false, 0, 0f), 5);
            Assert.Equal(1f, KMWatchDialTint.Compute(false, 0, KMWatchDialTint.SunLimit), 5);
            Assert.Equal(1f, KMWatchDialTint.Compute(false, 0, float.NaN), 5);

            // Above the limit the reflected sunlight stays constant until the floor is reached.
            Assert.Equal(KMWatchDialTint.SunLimit, 2.5f * KMWatchDialTint.Compute(false, 0, 2.5f), 4);
            Assert.Equal(KMWatchDialTint.SunFloor, KMWatchDialTint.Compute(false, 0, 100f), 5);
        }
    }
}
