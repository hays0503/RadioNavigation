using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class T3PLLa38Stage3Tests
    {
        [Fact]
        public void AudioFxMath_MapsAllControlKindsToExpectedMechanicalSound()
        {
            Assert.Equal(T3MechanicalSoundKind.Toggle, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.PowerSwitch));
            Assert.Equal(T3MechanicalSoundKind.Toggle, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.RundEmpfang));
            Assert.Equal(T3MechanicalSoundKind.Toggle, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.SeitePeilen));

            Assert.Equal(T3MechanicalSoundKind.RotaryDetent, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.BandSelector));
            Assert.Equal(T3MechanicalSoundKind.RotaryDetent, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.BattRohrenSwitch));

            Assert.Equal(T3MechanicalSoundKind.MetalLatch, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.DoorTubes));
            Assert.Equal(T3MechanicalSoundKind.MetalLatch, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.CoverTopAntenna));
            Assert.Equal(T3MechanicalSoundKind.MetalLatch, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.CapBattery));
            Assert.Equal(T3MechanicalSoundKind.MetalLatch, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.LidFront));

            Assert.Equal(T3MechanicalSoundKind.BindingPost, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.GroundPost));

            Assert.Equal(T3MechanicalSoundKind.None, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.DialCursor));
            Assert.Equal(T3MechanicalSoundKind.None, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.TuningCrank));
            Assert.Equal(T3MechanicalSoundKind.None, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.LoopAzimuth));
            Assert.Equal(T3MechanicalSoundKind.None, T3PLLa38AudioFxMath.ResolveSoundKind(T3ControlKind.Volume));
        }

        [Fact]
        public void AudioFxMath_BuildsBoundedDeterministicClipsWithCleanTails()
        {
            Assert.Empty(T3PLLa38AudioFxMath.BuildSamples(T3MechanicalSoundKind.None, 44100));
            Assert.Equal(44100, T3PLLa38AudioFxMath.ClampSampleRate(0));
            Assert.Equal(22050, T3PLLa38AudioFxMath.ClampSampleRate(8000));

            T3MechanicalSoundKind[] kinds =
            {
                T3MechanicalSoundKind.Toggle,
                T3MechanicalSoundKind.RotaryDetent,
                T3MechanicalSoundKind.MetalLatch,
                T3MechanicalSoundKind.BindingPost,
                T3MechanicalSoundKind.TubeBurnout,
                T3MechanicalSoundKind.TubeShatter
            };

            foreach (T3MechanicalSoundKind kind in kinds)
            {
                float[] first = T3PLLa38AudioFxMath.BuildSamples(kind, 44100);
                float[] second = T3PLLa38AudioFxMath.BuildSamples(kind, 44100);
                Assert.Equal(first, second);

                int expectedLen = (int)Math.Round(T3PLLa38AudioFxMath.GetDurationSeconds(kind) * 44100);
                Assert.Equal(expectedLen, first.Length);
                Assert.True(T3PLLa38AudioFxMath.GetPlaybackVolume(kind) > 0.2f);

                float peak = 0f;
                for (int i = 0; i < first.Length; i++)
                {
                    float s = first[i];
                    Assert.False(float.IsNaN(s) || float.IsInfinity(s));
                    float abs = Math.Abs(s);
                    Assert.True(abs <= 1.0f);
                    if (abs > peak)
                        peak = abs;
                }

                Assert.InRange(peak, 0.70f, 0.95f);
                Assert.True(Math.Abs(first[first.Length - 1]) <= 0.001f);
            }

            Assert.True(T3PLLa38AudioFxMath.BuildSamples(T3MechanicalSoundKind.MetalLatch, 48000).Length >
                        T3PLLa38AudioFxMath.BuildSamples(T3MechanicalSoundKind.Toggle, 48000).Length);

            Assert.Equal(0.280f, T3PLLa38AudioFxMath.TubeShatterDurationSec, 3);
            Assert.Equal(0.280f, T3PLLa38AudioFxMath.GetDurationSeconds(T3MechanicalSoundKind.TubeShatter), 3);
            Assert.Equal(0.62f, T3PLLa38AudioFxMath.GetPlaybackVolume(T3MechanicalSoundKind.TubeShatter), 3);
        }

        [Fact]
        public void AudioFxMath_TubeShatterIsDistinctFromTubeBurnout()
        {
            float[] burnout = T3PLLa38AudioFxMath.BuildSamples(T3MechanicalSoundKind.TubeBurnout, 44100);
            float[] shatter = T3PLLa38AudioFxMath.BuildSamples(T3MechanicalSoundKind.TubeShatter, 44100);

            Assert.True(shatter.Length > burnout.Length);

            // The two transients must not share the same waveform in their attack window.
            int window = (int)Math.Round(0.050f * 44100);
            int differing = 0;
            for (int i = 0; i < window; i++)
            {
                if (Math.Abs(burnout[i] - shatter[i]) > 0.02f)
                    differing++;
            }

            Assert.True(differing > window / 2);

            // Shatter keeps a staggered shard tinkle far past the burnout ring's own decay.
            int lateStart = (int)Math.Round(0.105f * 44100);
            int lateEnd = Math.Min(shatter.Length, (int)Math.Round(0.135f * 44100));
            float lateShatter = Peak(shatter, lateStart, lateEnd);
            float lateBurnout = Peak(burnout, lateStart, lateEnd);

            Assert.True(lateShatter > 0.02f);
            Assert.True(lateShatter > lateBurnout * 2f);
        }

        private static float Peak(float[] samples, int start, int end)
        {
            float peak = 0f;
            for (int i = start; i < end; i++)
            {
                float abs = Math.Abs(samples[i]);
                if (abs > peak)
                    peak = abs;
            }
            return peak;
        }

        [Fact]
        public void CrankHandle_UnfoldsOnMotionAndFoldsWhenIdleEvenWithoutMovementOrOnUnseat()
        {
            float idleTimer = 0f;
            float angleDeg = T3PLLa38ControlMath.CrankHandleClosedDeg;

            // Active crank motion unfolds from 0 -> -90 deg cleanly over ~0.25s.
            for (int i = 0; i < 6; i++)
                T3PLLa38ControlMath.StepCrankHandle(0.05f, true, true, ref idleTimer, ref angleDeg);

            Assert.Equal(T3PLLa38ControlMath.CrankHandleOpenDeg, angleDeg, 2);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleIdleFoldDelaySec, idleTimer, 3);

            // Stopping motion (even while holding button stationary) lets idle timer count down.
            T3PLLa38ControlMath.StepCrankHandle(0.8f, true, false, ref idleTimer, ref angleDeg);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleOpenDeg, angleDeg, 2);
            Assert.True(idleTimer > 0.5f);

            T3PLLa38ControlMath.StepCrankHandle(0.75f, true, false, ref idleTimer, ref angleDeg);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleOpenDeg, angleDeg, 2);

            // Once idle timer expires, handle folds smoothly back to 0 deg.
            T3PLLa38ControlMath.StepCrankHandle(0.10f, true, false, ref idleTimer, ref angleDeg);
            Assert.True(angleDeg > T3PLLa38ControlMath.CrankHandleOpenDeg && angleDeg < 0f);
            for (int i = 0; i < 6; i++)
                T3PLLa38ControlMath.StepCrankHandle(0.05f, true, false, ref idleTimer, ref angleDeg);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleClosedDeg, angleDeg, 2);

            // Leaving the stool while unfolded triggers immediate fold-back.
            idleTimer = T3PLLa38ControlMath.CrankHandleIdleFoldDelaySec;
            angleDeg = T3PLLa38ControlMath.CrankHandleOpenDeg;
            for (int i = 0; i < 6; i++)
                T3PLLa38ControlMath.StepCrankHandle(0.05f, false, false, ref idleTimer, ref angleDeg);
            Assert.Equal(0f, idleTimer, 3);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleClosedDeg, angleDeg, 2);
        }

        [Fact]
        public void ComputeLighting_DimsAndWarmsUnderRedAndBlueNightPresets()
        {
            T3LightingState normal = T3PLLa38ControlMath.ComputeLighting(true, 1f, 30f);
            T3LightingState explicitNormal = T3PLLa38ControlMath.ComputeLighting(true, 1f, 30f, 0f, 0f);
            Assert.Equal(normal.DialEmission, explicitNormal.DialEmission, 5);
            Assert.Equal(normal.PointLightIntensity, explicitNormal.PointLightIntensity, 5);

            T3LightingState red = T3PLLa38ControlMath.ComputeLighting(true, 1f, 30f, 1f, 0f);
            Assert.True(red.DialEmission < normal.DialEmission * 0.45f);
            Assert.True(red.VoltmeterEmission < normal.VoltmeterEmission * 0.60f);
            Assert.True(red.PointLightIntensity < normal.PointLightIntensity * 0.40f);
            Assert.True(red.DialColorG < normal.DialColorG);
            Assert.True(red.DialColorB < normal.DialColorB);

            T3LightingState blue = T3PLLa38ControlMath.ComputeLighting(true, 1f, 30f, 0f, 1f);
            Assert.True(blue.DialEmission < normal.DialEmission);
            Assert.True(blue.DialEmission > red.DialEmission);

            T3LightingState offInRed = T3PLLa38ControlMath.ComputeLighting(false, 1f, 30f, 1f, 0f);
            Assert.Equal(0f, offInRed.DialEmission, 4);
            Assert.Equal(0f, offInRed.PointLightIntensity, 4);
        }

        [Fact]
        public void CoverAndDoorLogic_GatesCollidersAndLightingCorrectly()
        {
            // While unseated, every collider stays disabled regardless of lid state.
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(false, true, false, true, T3ControlKind.LidFront));
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(false, false, true, false, T3ControlKind.PowerSwitch));

            // Attached + closed front lid: only Lid_Front panel collider and desk DF wheel work.
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, true, T3ControlKind.LidFront));
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, false, T3ControlKind.LoopAzimuth));
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, false, T3ControlKind.PowerSwitch));
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, false, T3ControlKind.DialCursor));
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, false, T3ControlKind.DoorTubes));
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, false, false, T3ControlKind.LidFront));

            // Attached + open: receiver panel controls enabled.
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, true, false, T3ControlKind.PowerSwitch));
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, true, true, true, T3ControlKind.LidFront));

            // Stowed (!lidAttached): front panel lid collider disabled, handle + panel enabled.
            Assert.False(T3PLLa38ControlMath.IsControlColliderEnabled(true, false, false, true, T3ControlKind.LidFront));
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, false, false, false, T3ControlKind.LidFront));
            Assert.True(T3PLLa38ControlMath.IsControlColliderEnabled(true, false, false, false, T3ControlKind.PowerSwitch));

            // Tube door & front lid smooth attenuation factors.
            Assert.Equal(0f, T3PLLa38ControlMath.ComputeTubeDoorLightFactor(0f), 4);
            Assert.InRange(T3PLLa38ControlMath.ComputeTubeDoorLightFactor(17.5f), 0.45f, 0.55f);
            Assert.Equal(1f, T3PLLa38ControlMath.ComputeTubeDoorLightFactor(95f), 4);

            Assert.Equal(1f, T3PLLa38ControlMath.ComputeFrontLidLightFactor(false, 0f), 4);
            Assert.Equal(0f, T3PLLa38ControlMath.ComputeFrontLidLightFactor(true, 0f), 4);
            Assert.Equal(1f, T3PLLa38ControlMath.ComputeFrontLidLightFactor(true, 162f), 4);
        }

        [Fact]
        public void CrewProximity_UsesHorizontalRadiusVerticalOverlapSlotAndHysteresis()
        {
            // Seated camera ~1.2m above deck floor; radioman feet at y=0, 0.50m in XZ -> hide!
            Assert.True(RadioDFPoseMath.ShouldHideObstructingCrew(
                1.0f, 1.2f, 6.5f,
                1.3f, 0.0f, 6.9f,
                false, false));

            // Character on upper conning tower deck directly above (dy = -1.8m) -> keep visible!
            Assert.False(RadioDFPoseMath.ShouldHideObstructingCrew(
                1.0f, 1.2f, 6.5f,
                1.0f, 3.0f, 6.5f,
                false, false));

            // Crew occupying the radio room workstation even slightly farther (1.1m) -> hide!
            Assert.True(RadioDFPoseMath.ShouldHideObstructingCrew(
                1.0f, 1.2f, 6.5f,
                2.1f, 0.0f, 6.5f,
                true, false));

            // Hysteresis band at 0.84m: hidden stays hidden, visible stays visible.
            Assert.False(RadioDFPoseMath.ShouldHideObstructingCrew(
                0f, 1.2f, 0f,
                0.84f, 0f, 0f,
                false, false));
            Assert.True(RadioDFPoseMath.ShouldHideObstructingCrew(
                0f, 1.2f, 0f,
                0.84f, 0f, 0f,
                false, true));

            // Past restore radius (0.95m) -> restored.
            Assert.False(RadioDFPoseMath.ShouldHideObstructingCrew(
                0f, 1.2f, 0f,
                0.95f, 0f, 0f,
                false, true));
        }

        [Fact]
        public void CrewVisibility_HandlesDynamicEquipmentSwapAndIdempotentRestore()
        {
            int subs = 0;
            int unsubs = 0;
            var vis = new RadioDFCrewVisibility<FakeChar, FakeRenderer>(
                c => c.Alive,
                r => r.Alive,
                (c, buf) => buf.AddRange(c.Renderers),
                r => r.Enabled,
                (r, e) => r.Enabled = e,
                c => subs++,
                c => unsubs++);

            var body = new FakeRenderer { Enabled = true };
            var hiddenAcc = new FakeRenderer { Enabled = false };
            var crew = new FakeChar();
            crew.Renderers.Add(body);
            crew.Renderers.Add(hiddenAcc);

            vis.HideCharacter(crew);
            Assert.Equal(1, vis.HiddenCount);
            Assert.Equal(1, subs);
            Assert.False(body.Enabled);
            Assert.False(hiddenAcc.Enabled);

            // Character swaps/equips a new item while hidden (Character.RenderersChanged).
            var helmet = new FakeRenderer { Enabled = true };
            crew.Renderers.Add(helmet);
            vis.HandleRenderersChanged(crew);
            Assert.False(helmet.Enabled);

            // RestoreAll must restore exact prior states (hiddenAcc remains false!) and unsubscribe once.
            vis.RestoreAll();
            vis.RestoreAll();
            Assert.Equal(0, vis.HiddenCount);
            Assert.True(body.Enabled);
            Assert.False(hiddenAcc.Enabled);
            Assert.True(helmet.Enabled);
            Assert.Equal(1, unsubs);
        }

        [Fact]
        public void ForceExitTeardown_RejectedFppFallsBackToSectionViewAndFallbackAndStillStopsAction()
        {
            // Accepted SetFPPController leaves Generic cleanly without touching SectionView or extra StopCurrentAction.
            bool inGenericA = true;
            bool isSittingA = true;
            int displayRestoredA = 0;
            int fppCallsA = 0;
            int sectionCallsA = 0;
            int fallbackCallsA = 0;
            int stopCallsA = 0;
            bool exitedA = RadioDFStationExitPolicy.ForceExitTeardown(
                true, () => displayRestoredA++,
                () => inGenericA, true,
                () => { fppCallsA++; inGenericA = false; isSittingA = false; },
                () => { sectionCallsA++; inGenericA = false; },
                () => { fallbackCallsA++; inGenericA = false; },
                () => isSittingA,
                () => { stopCallsA++; isSittingA = false; });
            Assert.True(exitedA);
            Assert.Equal(1, displayRestoredA);
            Assert.Equal(1, fppCallsA);
            Assert.Equal(0, sectionCallsA);
            Assert.Equal(0, fallbackCallsA);
            Assert.Equal(0, stopCallsA);

            // Double rejection (FPP + SectionView rejected, Fallback accepted) exits via Fallback and stops action.
            bool inGenericB = true;
            bool isSittingB = true;
            int fppCallsB = 0;
            int sectionCallsB = 0;
            int fallbackCallsB = 0;
            int stopCallsB = 0;
            bool exitedB = RadioDFStationExitPolicy.ForceExitTeardown(
                true, null,
                () => inGenericB, true,
                () => fppCallsB++,
                () => sectionCallsB++,
                () => { fallbackCallsB++; inGenericB = false; },
                () => isSittingB,
                () => { stopCallsB++; isSittingB = false; });
            Assert.True(exitedB);
            Assert.Equal(1, fppCallsB);
            Assert.Equal(1, sectionCallsB);
            Assert.Equal(1, fallbackCallsB);
            Assert.Equal(1, stopCallsB);
            Assert.False(isSittingB);

            // Triple rejection (e.g., IsLoading/Quitting): reports exited=false, STILL stops action, and DOFTarget stays safe post-destroy.
            bool inGenericC = true;
            bool isSittingC = true;
            int stopCallsC = 0;
            bool exitedC = RadioDFStationExitPolicy.ForceExitTeardown(
                true, null,
                () => inGenericC, true,
                () => { },
                () => { },
                () => { },
                () => isSittingC,
                () => { stopCallsC++; isSittingC = false; });
            Assert.False(exitedC);
            Assert.Equal(1, stopCallsC);
            Assert.False(isSittingC);

            float lx = 0f, ly = 0f, lz = 0f;
            float ox, oy, oz;
            RadioDFStationExitPolicy.ResolveSafeDofTarget(
                true, 1.2f, 2.3f, 3.4f, true, 9f, 9f, 9f,
                ref lx, ref ly, ref lz, out ox, out oy, out oz);
            Assert.Equal(1.2f, ox, 3);

            // Next frame after anchor & controller are destroyed: must return cached lastValidDofTarget without crash.
            RadioDFStationExitPolicy.ResolveSafeDofTarget(
                false, 99f, 99f, 99f, false, 88f, 88f, 88f,
                ref lx, ref ly, ref lz, out ox, out oy, out oz);
            Assert.Equal(1.2f, ox, 3);
            Assert.Equal(2.3f, oy, 3);
            Assert.Equal(3.4f, oz, 3);

            // Exception inside camera transition still stops SitAtDirectionFinderAction via finally.
            bool isSittingD = true;
            int stopCallsD = 0;
            Assert.Throws<InvalidOperationException>(() =>
                RadioDFStationExitPolicy.ForceExitTeardown(
                    true, null,
                    () => true, true,
                    () => { throw new InvalidOperationException("Instant StopController exception"); },
                    () => { },
                    () => { },
                    () => isSittingD,
                    () => { stopCallsD++; isSittingD = false; }));
            Assert.Equal(1, stopCallsD);
            Assert.False(isSittingD);

            // Split Fallback + FreeFly: failure in Fallback still lets independent FreeFly exit Generic in same pass.
            bool inGenericE = true;
            bool isSittingE = true;
            int fallbackCallsE = 0;
            int freeFlyCallsE = 0;
            int stopCallsE = 0;
            bool exitedE = RadioDFStationExitPolicy.ForceExitTeardown(
                true, null,
                () => inGenericE, true,
                () => { },
                () => { },
                () => { fallbackCallsE++; },
                () => { freeFlyCallsE++; inGenericE = false; },
                () => isSittingE,
                () => { stopCallsE++; isSittingE = false; });
            Assert.True(exitedE);
            Assert.Equal(1, fallbackCallsE);
            Assert.Equal(1, freeFlyCallsE);
            Assert.Equal(1, stopCallsE);
        }

        [Fact]
        public void DetachCameraTargetForTeardown_AbortsSnapshotsAndClearsEvenOnSnapshotFailure()
        {
            var events = new System.Collections.Generic.List<string>();
            RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                () => events.Add("abort"),
                () => events.Add("snapshot"),
                () => events.Add("clear"));
            Assert.Equal(new[] { "abort", "snapshot", "clear" }, events);

            bool clearedAfterThrow = false;
            Assert.Throws<InvalidOperationException>(() =>
                RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => { },
                    () => { throw new InvalidOperationException("camera missing"); },
                    () => clearedAfterThrow = true));
            Assert.True(clearedAfterThrow);
        }

        [Fact]
        public void PendingCameraExit_RetriesAfterTransientBlockadeAndClearsOnSwitch()
        {
            var pending = new RadioDFPendingCameraExit<object, object, object>();
            var proxy = new object();
            var ctrl = new object();
            var hero = new object();

            Assert.False(pending.IsArmed);
            pending.Arm(proxy, ctrl, hero);
            Assert.True(pending.IsArmed);

            // While SavesManager.IsLoading blocks camera transitions, retryForceExit is skipped across frames (zero spam).
            bool loading = true;
            bool inGeneric = true;
            int attempts = 0;
            for (int f = 0; f < 20; f++)
            {
                Assert.False(pending.Step(
                    p => inGeneric && ReferenceEquals(p, proxy),
                    () => loading,
                    (c, h) =>
                    {
                        attempts++;
                        inGeneric = false;
                        return true;
                    },
                    10f + f * 0.016f,
                    0.25f));
            }
            Assert.True(pending.IsArmed);
            Assert.Equal(0, attempts);

            // First frame after loading clears executes retry immediately and disarms.
            loading = false;
            Assert.True(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => loading,
                (c, h) =>
                {
                    attempts++;
                    inGeneric = false;
                    return true;
                },
                10.50f,
                0.25f));
            Assert.False(pending.IsArmed);
            Assert.False(inGeneric);
            Assert.Equal(1, attempts);

            // Unblocked failure obeys 0.25s backoff interval instead of hammering every frame.
            pending.Arm(proxy, ctrl, hero);
            inGeneric = true;
            int failedAttempts = 0;
            Assert.False(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => false,
                (c, h) => { failedAttempts++; return false; },
                20.00f,
                0.25f));
            Assert.False(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => false,
                (c, h) => { failedAttempts++; return false; },
                20.10f,
                0.25f));
            Assert.Equal(1, failedAttempts);
            Assert.False(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => false,
                (c, h) => { failedAttempts++; return false; },
                20.26f,
                0.25f));
            Assert.Equal(2, failedAttempts);

            // Auto-clears if user/game already left Generic to another controller.
            int extraAttempts = 0;
            Assert.True(pending.Step(p => false, (c, h) => { extraAttempts++; return true; }));
            Assert.False(pending.IsArmed);
            Assert.Equal(0, extraAttempts);
        }

        [Fact]
        public void IndependentAnchorLoss_DetachesTweenAndTargetEvenWhenUpdateControllerSkipped()
        {
            Assert.False(RadioDFStationExitPolicy.ShouldTriggerAnchorLossExit(false, false));
            Assert.False(RadioDFStationExitPolicy.ShouldTriggerAnchorLossExit(true, true));
            Assert.True(RadioDFStationExitPolicy.ShouldTriggerAnchorLossExit(true, false));

            // Audit #6 scenario: character stopped interacting (GenericCameraController.Update skips
            // UpdateController), SavesManager.IsLoading blocks camera transitions, and 0.35s tween is active.
            bool isSeated = true;
            bool inGeneric = true;
            bool loading = true;
            bool isSitting = true;
            float targetsBlendFactor = 0.45f;
            bool tweenAborted = false;
            bool poseSnapshotted = false;
            int stopCalls = 0;
            var pending = new RadioDFPendingCameraExit<object, object, object>();
            var proxy = new object();

            bool handled = RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => tweenAborted = true,
                    () => poseSnapshotted = true,
                    () => targetsBlendFactor = 0f),
                () => RadioDFStationExitPolicy.ForceExitTeardown(
                    true, null,
                    () => inGeneric, true,
                    () => { },
                    () => { },
                    () => { },
                    () => { },
                    () => isSitting,
                    () => { stopCalls++; isSitting = false; }),
                () => pending.Arm(proxy, new object(), new object()));

            Assert.True(handled);
            Assert.False(isSeated);
            Assert.True(tweenAborted);
            Assert.True(poseSnapshotted);
            Assert.Equal(0f, targetsBlendFactor, 4);
            Assert.Equal(1, stopCalls);
            Assert.False(isSitting);
            Assert.True(pending.IsArmed);

            // Idempotent across OnDisable + OnDestroy + Update: second call is a strict no-op.
            Assert.False(RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => tweenAborted = false,
                () => true,
                () => { }));
            Assert.True(tweenAborted);

            // Once loading completes, deferred exit clears Generic on the first frame.
            loading = false;
            Assert.True(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => loading,
                (c, h) => { inGeneric = false; return true; },
                1f,
                0.25f));
            Assert.False(inGeneric);
            Assert.False(pending.IsArmed);
        }

        [Fact]
        public void HandleIndependentAnchorLoss_DetachesCameraBeforeUiResetEvenWhenUiThrows()
        {
            var order = new System.Collections.Generic.List<string>();
            bool isSeated = true;
            bool inGeneric = true;
            bool isSitting = true;
            float targetsBlendFactor = 0.65f;
            bool tweenAborted = false;
            var pending = new RadioDFPendingCameraExit<object, object, object>();
            var proxy = new object();

            Assert.Throws<InvalidOperationException>(() =>
                RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                    ref isSeated,
                    () =>
                    {
                        order.Add("detach");
                        RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                            () => tweenAborted = true,
                            () => { },
                            () => targetsBlendFactor = 0f);
                    },
                    () =>
                    {
                        order.Add("uiReset");
                        throw new InvalidOperationException("GameUI.ModeChanged subscriber exception");
                    },
                    () =>
                    {
                        order.Add("forceExit");
                        return RadioDFStationExitPolicy.ForceExitTeardown(
                            false, null,
                            () => inGeneric, true,
                            () => { }, () => { }, () => { }, () => { },
                            () => isSitting,
                            () => isSitting = false);
                    },
                    () =>
                    {
                        order.Add("scheduleDeferred");
                        pending.Arm(proxy, new object(), new object());
                    }));

            Assert.False(isSeated);
            Assert.True(tweenAborted);
            Assert.Equal(0f, targetsBlendFactor, 4);
            Assert.False(isSitting);
            Assert.True(pending.IsArmed);
            Assert.Equal(new[] { "detach", "uiReset", "forceExit", "scheduleDeferred" }, order);
        }

        [Fact]
        public void AdvanceDialWithMotion_StopsCrankMotionAtMechanicalEndStops()
        {
            float next;
            Assert.False(T3PLLa38ControlMath.AdvanceDialWithMotion(85f, 4f, out next));
            Assert.Equal(85f, next, 3);
            Assert.False(T3PLLa38ControlMath.AdvanceDialWithMotion(-85f, -4f, out next));
            Assert.Equal(-85f, next, 3);

            // Pushing inward from +85 deg registers motion; pushing outward past +85 deg lets idle timer fold the crank.
            Assert.True(T3PLLa38ControlMath.AdvanceDialWithMotion(85f, -3f, out next));
            Assert.Equal(82f, next, 3);

            float idleTimer = T3PLLa38ControlMath.CrankHandleIdleFoldDelaySec;
            float handleDeg = T3PLLa38ControlMath.CrankHandleOpenDeg;
            float clampedDeg = 85f;
            for (int i = 0; i < 40; i++)
            {
                bool moved = T3PLLa38ControlMath.AdvanceDialWithMotion(clampedDeg, 2f, out clampedDeg);
                T3PLLa38ControlMath.StepCrankHandle(0.05f, true, moved, ref idleTimer, ref handleDeg);
            }
            Assert.Equal(0f, idleTimer, 3);
            Assert.Equal(T3PLLa38ControlMath.CrankHandleClosedDeg, handleDeg, 2);
        }

        [Fact]
        public void EnterStationWithUiGuard_CompletesCameraEntryWhenUiThrowsAndSkipsOnReentrantExit()
        {
            // Normal entry: GameUI.SetMode succeeds and camera/cursor setup completes.
            bool isSeatedA = true;
            bool seatReadyA = RadioDFPoseMath.IsSeatUsable(true, true, true, true);
            bool cursorFlagA = false;
            bool displayCharA = true;
            bool tweenStartedA = false;
            string loggedA = null;

            bool uiOkA = RadioDFStationExitPolicy.EnterStationWithUiGuard(
                () => { },
                ex => loggedA = ex.Message,
                () =>
                {
                    if (!isSeatedA || !seatReadyA)
                        return;
                    cursorFlagA = true;
                    displayCharA = false;
                    tweenStartedA = true;
                });

            Assert.True(uiOkA);
            Assert.Null(loggedA);
            Assert.True(cursorFlagA);
            Assert.False(displayCharA);
            Assert.True(tweenStartedA);

            // Throwing GameUI.ModeChanged subscriber while seat/anchor stay active:
            // exception is captured cleanly, and cursor/character/tween completion STILL runs.
            bool isSeatedB = true;
            bool seatReadyB = RadioDFPoseMath.IsSeatUsable(true, true, true, true);
            bool cursorFlagB = false;
            bool displayCharB = true;
            bool tweenStartedB = false;
            string loggedB = null;

            bool uiOkB = RadioDFStationExitPolicy.EnterStationWithUiGuard(
                () => { throw new InvalidOperationException("GameUI.ModeChanged subscriber failed"); },
                ex => loggedB = ex.Message,
                () =>
                {
                    if (!isSeatedB || !seatReadyB)
                        return;
                    cursorFlagB = true;
                    displayCharB = false;
                    tweenStartedB = true;
                });

            Assert.False(uiOkB);
            Assert.Equal("GameUI.ModeChanged subscriber failed", loggedB);
            Assert.True(cursorFlagB);
            Assert.False(displayCharB);
            Assert.True(tweenStartedB);

            // Re-entrant anchor deactivation / station exit inside GameUI.ModeChanged before throw:
            // completion guard skips re-adding cursor flag, hiding character, or starting camera tween.
            bool isSeatedC = true;
            bool anchorAliveC = true;
            bool anchorActiveC = true;
            bool cursorFlagC = false;
            bool displayCharC = true;
            bool tweenStartedC = false;
            string loggedC = null;

            bool uiOkC = RadioDFStationExitPolicy.EnterStationWithUiGuard(
                () =>
                {
                    anchorActiveC = false;
                    isSeatedC = false;
                    throw new InvalidOperationException("GameUI.ModeChanged after anchor disabled");
                },
                ex => loggedC = ex.Message,
                () =>
                {
                    bool ready = RadioDFPoseMath.IsSeatUsable(true, true, anchorAliveC, anchorActiveC);
                    if (!isSeatedC || !ready)
                        return;
                    cursorFlagC = true;
                    displayCharC = false;
                    tweenStartedC = true;
                });

            Assert.False(uiOkC);
            Assert.Equal("GameUI.ModeChanged after anchor disabled", loggedC);
            Assert.False(cursorFlagC);
            Assert.True(displayCharC);
            Assert.False(tweenStartedC);
        }

        [Fact]
        public void DeactivatedAnchorOnLiveSeat_DisablesReadinessTriggersExitAndInstallerRebuild()
        {
            bool seatAlive = true;
            bool seatActiveAndEnabled = true;
            bool anchorAlive = true;
            bool anchorActiveInHierarchy = true;
            bool isSeated = true;
            bool inGeneric = true;
            bool isSitting = true;
            bool tweenAborted = false;

            bool initialHasAnchor = RadioDFPoseMath.IsCameraAnchorUsable(anchorAlive, anchorActiveInHierarchy);
            bool initialSeatReady = RadioDFPoseMath.IsSeatUsable(
                seatAlive, seatActiveAndEnabled, anchorAlive, anchorActiveInHierarchy);
            Assert.True(initialHasAnchor);
            Assert.True(initialSeatReady);
            Assert.False(RadioDFStationExitPolicy.ShouldTriggerAnchorLossExit(isSeated, initialHasAnchor));

            // Anchor GameObject is deactivated (!activeInHierarchy) while Transform and seat remain alive:
            anchorActiveInHierarchy = false;
            bool hasCameraAnchor = RadioDFPoseMath.IsCameraAnchorUsable(anchorAlive, anchorActiveInHierarchy);
            Assert.False(hasCameraAnchor);
            Assert.True(RadioDFStationExitPolicy.ShouldTriggerAnchorLossExit(isSeated, hasCameraAnchor));

            bool exited = RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => tweenAborted = true,
                () => { },
                () =>
                {
                    inGeneric = false;
                    isSitting = false;
                    return true;
                },
                null);

            Assert.True(exited);
            Assert.True(tweenAborted);
            Assert.False(isSeated);
            Assert.False(inGeneric);
            Assert.False(isSitting);

            // Recomputed seat readiness must stay false so re-entry stays blocked and installer rebuilds.
            bool seatReadyAfterDisable = RadioDFPoseMath.IsSeatUsable(
                seatAlive, seatActiveAndEnabled, anchorAlive, anchorActiveInHierarchy);
            Assert.False(seatReadyAfterDisable);
            Assert.Equal(
                RadioDFSeatInstallMode.ReuseExistingRigAndSavedBoxes,
                RadioDFPoseMath.DecideSeatInstallMode(true, true, true));
        }

        [Fact]
        public void LateEntryUnavailableAnchor_WritesFiniteFallbackPoseBeforeImmediateLateUpdateAndSchedulesExit()
        {
            Assert.False(RadioDFPoseMath.IsFiniteValue(float.NaN));
            Assert.False(RadioDFPoseMath.IsFiniteValue(float.PositiveInfinity));
            Assert.False(RadioDFPoseMath.IsFiniteValue(float.NegativeInfinity));
            Assert.True(RadioDFPoseMath.IsFiniteValue(-12.5f));

            Assert.False(RadioDFPoseMath.IsFinitePose(float.NaN, 0f, 0f, 0f, 0f, 0f, 1f));
            Assert.False(RadioDFPoseMath.IsFinitePose(0f, float.PositiveInfinity, 0f, 0f, 0f, 0f, 1f));
            Assert.False(RadioDFPoseMath.IsFinitePose(0f, 1f, 2f, 0f, 0f, 0f, 0f));
            Assert.True(RadioDFPoseMath.IsFinitePose(1f, 1.2f, 6.5f, 0f, 0f, 0f, 1f));

            // Simulate GenericCameraController.StartController state right before calling externalController.StartController:
            // currentTargetA == null, currentTargetAPos == (NaN, NaN, NaN), followed immediately by LateUpdate() when Generic stays active.
            bool hasCurrentTargetA = true;
            float currentTargetAPosX = float.NaN;
            float currentTargetAPosY = float.NaN;
            float currentTargetAPosZ = float.NaN;
            float rotX = 0f, rotY = 0f, rotZ = 0f, rotW = 1f;
            float targetsBlendFactor = 0.4f;
            bool inGeneric = true;
            var pending = new RadioDFPendingCameraExit<object, object, object>();
            var proxy = new object();
            bool dofCached = false;

            hasCurrentTargetA = false; // GenericCameraController.StartController line 251: currentTargetA = null;
            RadioDFStationExitPolicy.AbortEntryWithSafeCameraPose(
                () => dofCached = true,
                () => RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => { },
                    () =>
                    {
                        currentTargetAPosX = 1.0f;
                        currentTargetAPosY = 1.25f;
                        currentTargetAPosZ = 6.45f;
                        rotX = 0f;
                        rotY = 0f;
                        rotZ = 0f;
                        rotW = 1f;
                    },
                    () =>
                    {
                        hasCurrentTargetA = false;
                        targetsBlendFactor = 0f;
                    }),
                () => pending.Arm(proxy, new object(), new object()));

            Assert.True(dofCached);
            Assert.False(hasCurrentTargetA);
            Assert.Equal(0f, targetsBlendFactor, 4);
            Assert.True(RadioDFPoseMath.IsFinitePose(
                currentTargetAPosX, currentTargetAPosY, currentTargetAPosZ,
                rotX, rotY, rotZ, rotW));
            Assert.True(pending.IsArmed);

            // Immediate GenericCameraController.LateUpdate reads currentTargetAPos because currentTargetA == null:
            float lateUpdateCameraY = currentTargetAPosY + 100f;
            Assert.True(RadioDFPoseMath.IsFiniteValue(lateUpdateCameraY));

            // Deferred installer update exits Generic cleanly.
            Assert.True(pending.Step(
                p => inGeneric && ReferenceEquals(p, proxy),
                () => false,
                (c, h) =>
                {
                    inGeneric = false;
                    return true;
                },
                1f,
                0.25f));
            Assert.False(inGeneric);
            Assert.False(pending.IsArmed);

            // Even if caching DOF throws, fallback finite pose write and deferred exit scheduling still execute via finally.
            float thrownFallbackX = float.NaN;
            var pendingAfterThrow = new RadioDFPendingCameraExit<object, object, object>();
            Assert.Throws<InvalidOperationException>(() =>
                RadioDFStationExitPolicy.AbortEntryWithSafeCameraPose(
                    () => { throw new InvalidOperationException("DOF lookup failed"); },
                    () => thrownFallbackX = 0f,
                    () => pendingAfterThrow.Arm(proxy, new object(), new object())));
            Assert.True(RadioDFPoseMath.IsFiniteValue(thrownFallbackX));
            Assert.True(pendingAfterThrow.IsArmed);
        }

        [Fact]
        public void AbortedStopControllerOnFullHudExit_TriggersCleanupAndCameraExitWhileAnchorStillActive()
        {
            // Normal active state: controller enabled, MainCamera in Generic, our proxy active, anchor active -> do not trigger exit.
            Assert.False(RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                isSeated: true,
                hasCameraAnchor: true,
                hasActiveController: true,
                controllerEnabled: true,
                mainCameraInGenericMode: true,
                isOurExternalController: true));

            // Audit #9 Scenario #2:
            // Seat and cameraAnchor are BOTH still active, full HUD was open, and GenericCameraController.StopController:
            //   1) sets enabled = false (line 321),
            //   2) calls SetFullInterfaceVisibility(false) -> GameUI.SetMode(DeviceManualMode) (line 333 -> 538),
            //   3) throws inside GameUI.ModeChanged BEFORE externalController.StopController(this, next) (line 358)
            //      and BEFORE MainCamera.OnFaded starts the next camera mode.
            bool isSeated = true;
            bool hasCameraAnchor = true;
            bool controllerEnabled = false;
            bool mainCameraInGenericMode = true;
            bool isOurExternalController = true;
            bool isCurrentUiDeviceManualMode = true;
            bool cursorFlagRemoved = false;
            bool collidersDisabled = false;
            bool crewRestored = false;
            bool uiRestored = false;
            bool isSitting = true;

            Assert.True(RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                isSeated,
                hasCameraAnchor,
                hasActiveController: true,
                controllerEnabled: controllerEnabled,
                mainCameraInGenericMode: mainCameraInGenericMode,
                isOurExternalController: isOurExternalController));

            Assert.True(RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                fromTeardown: true,
                mainCameraInGenericMode: mainCameraInGenericMode,
                isOurExternalController: isOurExternalController,
                isCurrentUiDeviceManualMode: isCurrentUiDeviceManualMode));

            bool handled = RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => { },
                    () => { },
                    () => { }),
                () =>
                {
                    crewRestored = true;
                    collidersDisabled = true;
                    cursorFlagRemoved = true;
                    if (RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                        fromTeardown: true,
                        mainCameraInGenericMode: mainCameraInGenericMode,
                        isOurExternalController: isOurExternalController,
                        isCurrentUiDeviceManualMode: isCurrentUiDeviceManualMode))
                    {
                        uiRestored = true;
                    }
                },
                () => RadioDFStationExitPolicy.ForceExitTeardown(
                    RadioDFStationExitPolicy.IsOwnedGenericSessionActive(mainCameraInGenericMode, isOurExternalController),
                    () => { },
                    () => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(mainCameraInGenericMode, isOurExternalController),
                    true,
                    () => { mainCameraInGenericMode = false; isSitting = false; },
                    () => { },
                    () => { },
                    () => { },
                    () => isSitting,
                    () => isSitting = false),
                () => { });

            Assert.True(handled);
            Assert.False(isSeated);
            Assert.True(crewRestored);
            Assert.True(collidersDisabled);
            Assert.True(cursorFlagRemoved);
            Assert.True(uiRestored);
            Assert.False(mainCameraInGenericMode);
            Assert.False(isSitting);

            // Switching MainCamera mode away or replacing ExternalController also triggers cleanup,
            // while UI restore is skipped during teardown if camera already switched to another non-DF UI mode
            // or if another IExternalController owns Generic mode.
            Assert.True(RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                true, true, true, true, false, true));
            Assert.True(RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                true, true, true, true, true, false));
            Assert.True(RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                fromTeardown: false, mainCameraInGenericMode: false, isOurExternalController: false, isCurrentUiDeviceManualMode: false));
            Assert.False(RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                fromTeardown: true, mainCameraInGenericMode: false, isOurExternalController: false, isCurrentUiDeviceManualMode: false));
            Assert.False(RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(
                fromTeardown: true, mainCameraInGenericMode: true, isOurExternalController: false, isCurrentUiDeviceManualMode: true));
        }

        [Fact]
        public void ForeignExternalControllerTakeover_CleansOnlyLocalStationWithoutDisturbingNewDevice()
        {
            var dfProxy = new object();
            var periscopeProxy = new object();
            object activeExt = periscopeProxy;
            bool inGeneric = true;
            bool controllerEnabled = true;

            // Foreign device state (e.g. Periscope/UZO/Hydrophone) already active on GenericCameraController:
            float cameraFov = 15f;
            string uiMode = "DeviceManualMode";
            bool displayCharacter = false;
            bool periscopeActionActive = true;

            // Old DF station state prior to local teardown cleanup:
            bool isSeated = true;
            float restoredFovDeg = 60f;
            bool crewRestored = false;
            bool collidersDisabled = false;
            bool cursorFlagRemoved = false;
            bool dfTweenAborted = false;
            bool dfOperatorSitting = true;
            int setDefaultCursorCalls = 0;
            int poseOverwriteCalls = 0;
            int cameraModeChangeCalls = 0;
            var pending = new RadioDFPendingCameraExit<object, object, object>();

            bool isOurs = ReferenceEquals(activeExt, dfProxy);
            Assert.True(RadioDFStationExitPolicy.ShouldTriggerUnexpectedControllerExit(
                isSeated: isSeated,
                hasCameraAnchor: true,
                hasActiveController: true,
                controllerEnabled: controllerEnabled,
                mainCameraInGenericMode: inGeneric,
                isOurExternalController: isOurs));
            Assert.False(RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, isOurs));
            Assert.False(RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGeneric, isOurs));
            Assert.False(RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(true, inGeneric, isOurs, true));

            bool handled = RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => dfTweenAborted = true,
                    () =>
                    {
                        if (ReferenceEquals(activeExt, dfProxy))
                            poseOverwriteCalls++;
                    },
                    () =>
                    {
                        if (ReferenceEquals(activeExt, dfProxy))
                            poseOverwriteCalls++;
                    }),
                () =>
                {
                    crewRestored = true;
                    collidersDisabled = true;
                    cursorFlagRemoved = true;

                    bool ownsCamera = ReferenceEquals(activeExt, dfProxy);
                    if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGeneric, ownsCamera))
                        cameraFov = restoredFovDeg;
                    if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGeneric, ownsCamera))
                        setDefaultCursorCalls++;
                    if (RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(true, inGeneric, ownsCamera, uiMode == "DeviceManualMode"))
                        uiMode = "FPP";
                },
                () =>
                {
                    bool ownsCamera = RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, ReferenceEquals(activeExt, dfProxy));
                    return RadioDFStationExitPolicy.ForceExitTeardown(
                        ownsCamera && controllerEnabled,
                        () => displayCharacter = true,
                        () => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, ReferenceEquals(activeExt, dfProxy)),
                        true,
                        () => { cameraModeChangeCalls++; inGeneric = false; periscopeActionActive = false; },
                        () => { cameraModeChangeCalls++; inGeneric = false; },
                        () => { cameraModeChangeCalls++; inGeneric = false; },
                        () => { cameraModeChangeCalls++; inGeneric = false; },
                        () => dfOperatorSitting,
                        () => dfOperatorSitting = false);
                },
                () => pending.Arm(dfProxy, new object(), new object()));

            // Local DF state & old DF operator action must be completely cleaned up:
            Assert.True(handled);
            Assert.False(isSeated);
            Assert.True(crewRestored);
            Assert.True(collidersDisabled);
            Assert.True(cursorFlagRemoved);
            Assert.True(dfTweenAborted);
            Assert.False(dfOperatorSitting);

            // Foreign device's camera, FOV, HUD, cursor, character visibility, and action remain untouched:
            Assert.True(inGeneric);
            Assert.Same(periscopeProxy, activeExt);
            Assert.Equal(15f, cameraFov, 2);
            Assert.Equal("DeviceManualMode", uiMode);
            Assert.False(displayCharacter);
            Assert.Equal(0, setDefaultCursorCalls);
            Assert.Equal(0, poseOverwriteCalls);
            Assert.Equal(0, cameraModeChangeCalls);
            Assert.False(pending.IsArmed);
            Assert.Null(pending.ActiveProxy);
            Assert.True(periscopeActionActive);
        }

        [Fact]
        public void InFlightTransitionToForeignDevice_PreservesTransitionTargetAndFadeOnAnchorLoss()
        {
            var dfProxy = new object();
            var hydrophoneProxy = new object();

            // Audit #11 scenario: MainCamera.SetExternalCameraController(hydrophoneProxy, ..., FadeInOut)
            // updated TransitionTargetModeDescriptor to hydrophoneProxy while fade-out is running.
            // Before OnFaded(), CurrentMode is still Generic and activeExt is STILL dfProxy.
            bool inGeneric = true;
            object activeExt = dfProxy;
            bool mainCameraInTransition = true;
            bool fadeInterrupted = false;
            bool controllerEnabled = true;
            bool targetModeIsGeneric = true;
            object transitionTargetExt = hydrophoneProxy;

            float cameraFov = 60f;
            string uiMode = "DeviceManualMode";
            bool displayCharacter = false;
            bool hydrophoneActionActive = true;

            // Old DF state prior to OnDisable mid-fade:
            bool isSeated = true;
            float restoredFovDeg = 55f;
            bool crewRestored = false;
            bool collidersDisabled = false;
            bool cursorFlagRemoved = false;
            bool dfTweenAborted = false;
            bool dfOperatorSitting = true;
            int setDefaultCursorCalls = 0;
            int setFppCalls = 0;
            int setModeCalls = 0;
            int retryForceExitCalls = 0;
            var pending = new RadioDFPendingCameraExit<object, object, object>();

            Func<bool> isHealthyTransition = () => RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                mainCameraInTransition,
                controllerEnabled,
                targetModeIsGeneric,
                ReferenceEquals(transitionTargetExt, dfProxy));
            Func<bool> isOwningGeneric = () => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(
                inGeneric,
                ReferenceEquals(activeExt, dfProxy));

            // Self-targeted Generic transition must NOT pause exit:
            Assert.False(RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                true, true, true, true));
            Assert.True(isHealthyTransition());

            // Anchor disables while fade to Hydrophone is in flight:
            bool handled = RadioDFStationExitPolicy.HandleIndependentAnchorLoss(
                ref isSeated,
                () => RadioDFStationExitPolicy.DetachCameraTargetForTeardown(
                    () => dfTweenAborted = true,
                    () => { },
                    () => { }),
                () =>
                {
                    crewRestored = true;
                    collidersDisabled = true;
                    cursorFlagRemoved = true;
                    bool isOurs = ReferenceEquals(activeExt, dfProxy);
                    if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGeneric, isOurs))
                        cameraFov = restoredFovDeg;
                    if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGeneric, isOurs))
                        setDefaultCursorCalls++;
                    if (RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(true, inGeneric, isOurs, true))
                        uiMode = "FPP";
                },
                () =>
                {
                    bool yieldTransition = isOwningGeneric() && isHealthyTransition();
                    return RadioDFStationExitPolicy.ForceExitOrYieldToTransition(
                        yieldTransition,
                        isOwningGeneric() && controllerEnabled,
                        () => displayCharacter = true,
                        isOwningGeneric,
                        true,
                        () => { setFppCalls++; fadeInterrupted = true; transitionTargetExt = null; inGeneric = false; hydrophoneActionActive = false; },
                        () => { setModeCalls++; inGeneric = false; },
                        () => { setModeCalls++; inGeneric = false; },
                        () => { setModeCalls++; inGeneric = false; },
                        () => dfOperatorSitting,
                        () => dfOperatorSitting = false);
                },
                () => pending.Arm(dfProxy, new object(), new object()));

            // Local DF cleanup done; fade & Hydrophone target completely preserved; pre-DF FOV/UI restored cleanly while DF still owns Generic.
            Assert.True(handled);
            Assert.False(isSeated);
            Assert.True(crewRestored);
            Assert.True(collidersDisabled);
            Assert.True(cursorFlagRemoved);
            Assert.True(dfTweenAborted);
            Assert.False(dfOperatorSitting);
            Assert.False(fadeInterrupted);
            Assert.Same(hydrophoneProxy, transitionTargetExt);
            Assert.Equal(0, setFppCalls);
            Assert.Equal(0, setModeCalls);
            Assert.Equal(1, setDefaultCursorCalls);
            Assert.Equal(55f, cameraFov, 2);
            Assert.Equal("FPP", uiMode);
            Assert.False(displayCharacter);
            Assert.True(hydrophoneActionActive);
            Assert.True(pending.IsArmed);

            // While fade-out continues across frames, deferred exit pauses without interrupting fade:
            for (int f = 0; f < 5; f++)
            {
                Assert.False(pending.Step(
                    proxy => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, ReferenceEquals(activeExt, proxy)),
                    isHealthyTransition,
                    (ctrl, ch) => { retryForceExitCalls++; return true; },
                    1f + f * 0.016f,
                    0.25f));
            }
            Assert.Equal(0, retryForceExitCalls);
            Assert.True(pending.IsArmed);
            Assert.Same(hydrophoneProxy, transitionTargetExt);

            // Case 1: OnFaded completes cleanly and transfers ownership to hydrophoneProxy -> auto-disarms without forced exit.
            activeExt = hydrophoneProxy;
            mainCameraInTransition = false;
            Assert.True(pending.Step(
                proxy => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, ReferenceEquals(activeExt, proxy)),
                isHealthyTransition,
                (ctrl, ch) => { retryForceExitCalls++; return true; },
                1.20f,
                0.25f));
            Assert.Equal(0, retryForceExitCalls);
            Assert.False(pending.IsArmed);
            Assert.True(hydrophoneActionActive);

            // Case 2: OnFaded throws during StopController (!controllerEnabled, activeExt still dfProxy, transitionTarget still hydrophoneProxy)
            // -> IsHealthyTransitionAwayFromProxy flips false so deferred exit immediately rescues the camera.
            activeExt = dfProxy;
            mainCameraInTransition = true;
            controllerEnabled = false;
            inGeneric = true;
            transitionTargetExt = hydrophoneProxy;
            pending.Arm(dfProxy, new object(), new object());
            Assert.False(isHealthyTransition());

            Assert.True(pending.Step(
                proxy => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(inGeneric, ReferenceEquals(activeExt, proxy)),
                isHealthyTransition,
                (ctrl, ch) =>
                {
                    retryForceExitCalls++;
                    bool yieldNow = isOwningGeneric() && isHealthyTransition();
                    return RadioDFStationExitPolicy.ForceExitOrYieldToTransition(
                        yieldNow,
                        false,
                        () => { },
                        isOwningGeneric,
                        true,
                        () => { inGeneric = false; },
                        () => { },
                        () => { },
                        () => { },
                        () => false,
                        () => { });
                },
                2.0f,
                0.25f));
            Assert.Equal(1, retryForceExitCalls);
            Assert.False(inGeneric);
            Assert.False(pending.IsArmed);
        }

        [Fact]
        public void MidFadeAnchorLoss_DefersFovAndUiRestoreUntilStopControllerHandoffToMapAndHydrophone()
        {
            // Sub-case A (DF -> Map): DF zoomed FOV 35 deg (restoredFovDeg = 60f), full HUD FPPEx or DeviceManualMode,
            // previousUiMode = "FPP". Anchor disables mid-fade before OnFaded().
            var dfProxy = new object();
            bool inGenericA = true;
            object activeExtA = dfProxy;
            bool inTransitionA = true;
            bool controllerEnabledA = true;
            bool isSeatedA = true;
            bool hasRestoredFovA = true;
            bool pendingHandoffRestoreA = false;
            float cameraFovA = 35f;
            float restoredFovDegA = 60f;
            string gameUiModeA = "DeviceManualMode";
            string previousUiModeA = "FPP";
            int defaultCursorCallsA = 0;

            bool transitionAwayA = RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                inTransitionA, controllerEnabledA, false, false);
            Assert.True(RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(
                true, inGenericA, ReferenceEquals(activeExtA, dfProxy), transitionAwayA));

            // Mid-fade teardown immediately restores pre-DF FOV & UI while DF still owns Generic,
            // AND arms pendingHandoffRestore in case full HUD (FPPEx) flip at StopController re-writes DeviceManualMode.
            isSeatedA = false;
            pendingHandoffRestoreA = RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(
                true, inGenericA, ReferenceEquals(activeExtA, dfProxy), transitionAwayA);
            if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, inGenericA, ReferenceEquals(activeExtA, dfProxy)) && hasRestoredFovA)
            {
                cameraFovA = restoredFovDegA;
                hasRestoredFovA = false;
                defaultCursorCallsA++;
            }
            if (RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(true, inGenericA, ReferenceEquals(activeExtA, dfProxy), true))
                gameUiModeA = previousUiModeA;

            Assert.True(pendingHandoffRestoreA);
            Assert.False(hasRestoredFovA);
            Assert.Equal(60f, cameraFovA, 2);
            Assert.Equal("FPP", gameUiModeA);

            // At OnFaded(): MainCamera calls StopModeController -> GenericCameraController.StopController ->
            // SetFullInterfaceVisibility(false) ("DeviceManualMode") -> DF.StopController -> ExitStationState(fromTeardown: false).
            gameUiModeA = "DeviceManualMode";
            Assert.True(RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(
                isSeatedA, false, pendingHandoffRestoreA));
            if (RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(
                isSeatedA, false, pendingHandoffRestoreA))
            {
                pendingHandoffRestoreA = false;
                if (hasRestoredFovA)
                {
                    cameraFovA = restoredFovDegA;
                    hasRestoredFovA = false;
                }
                defaultCursorCallsA++;
                gameUiModeA = previousUiModeA;
            }

            // Immediately before MapCameraController.StartController runs: FOV & UI are already restored to pre-DF FPP values!
            Assert.False(pendingHandoffRestoreA);
            Assert.False(hasRestoredFovA);
            Assert.Equal(2, defaultCursorCallsA);
            Assert.Equal(60f, cameraFovA, 2);
            Assert.Equal("FPP", gameUiModeA);

            // MapCameraController.StartController captures originalFieldOfView & originalUIMode, then sets Map FOV/UI;
            // closing Map restores exact original 60 deg & "FPP".
            float mapCapturedFov = cameraFovA;
            string mapCapturedUi = gameUiModeA;
            Assert.Equal(60f, mapCapturedFov, 2);
            Assert.Equal("FPP", mapCapturedUi);

            // Sub-case B (DF -> Hydrophone): HydrophoneController.StartController checks CurrentMode != DeviceManualMode!
            bool isSeatedB = true;
            bool hasRestoredFovB = true;
            bool pendingHandoffRestoreB = false;
            string gameUiModeB = "DeviceManualMode";
            string previousUiModeB = "FPP";

            Assert.True(RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(true, true, true, true));
            isSeatedB = false;
            pendingHandoffRestoreB = true;
            // OnFaded() -> StopController runs handoff restore BEFORE HydrophoneController.StartController:
            if (RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(isSeatedB, false, pendingHandoffRestoreB))
            {
                pendingHandoffRestoreB = false;
                hasRestoredFovB = false;
                gameUiModeB = previousUiModeB;
            }
            Assert.False(hasRestoredFovB);
            Assert.False(pendingHandoffRestoreB);

            // HydrophoneController captures non-DeviceManualMode ("FPP"), enters "DeviceManualMode", then restores "FPP" on exit.
            string hydrophonePreviousUi = "Normal";
            if (gameUiModeB != "DeviceManualMode")
                hydrophonePreviousUi = gameUiModeB;
            Assert.Equal("FPP", hydrophonePreviousUi);
        }

        [Fact]
        public void CancelledFadeOutWithEnabledController_ExpiresBoundedTransitionPauseAndForcesExit()
        {
            var dfProxy = new object();
            var hydrophoneProxy = new object();
            string currentMode = "Generic";
            object activeExt = dfProxy;
            bool isInTransition = true;
            bool controllerEnabled = true; // Controller stayed enabled because FadeOut cancelled OnFaded()!
            bool saveLoading = false;
            bool isSeated = false;
            bool hasRestoredFov = true;
            bool pendingHandoffRestore = true;
            float cameraFov = 35f;
            float restoredFovDeg = 60f;
            string gameUiMode = "DeviceManualMode";
            string previousUiMode = "FPP";
            string hydrophoneCapturedPrevUi = null;
            bool hydrophoneStarted = false;
            int retryCalls = 0;
            int fppFallbackCalls = 0;
            var pending = new RadioDFPendingCameraExit<object, object, object>();
            pending.Arm(dfProxy, new object(), new object());

            Func<object, bool> isProxyOwning = p =>
                RadioDFStationExitPolicy.IsOwnedGenericSessionActive(currentMode == "Generic", ReferenceEquals(activeExt, p));
            Func<bool> isHealthyTransition = () => RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                isInTransition, controllerEnabled, true, ReferenceEquals(hydrophoneProxy, dfProxy));

            // Pauses across frames up to < 1.5s while healthy transition grace window is active:
            Assert.False(pending.Step(isProxyOwning, () => saveLoading, isHealthyTransition, (c, h) => { retryCalls++; return true; }, 10.00f, 0.25f, 1.5f));
            Assert.False(pending.Step(isProxyOwning, () => saveLoading, isHealthyTransition, (c, h) => { retryCalls++; return true; }, 10.50f, 0.25f, 1.5f));
            Assert.False(pending.Step(isProxyOwning, () => saveLoading, isHealthyTransition, (c, h) => { retryCalls++; return true; }, 11.40f, 0.25f, 1.5f));
            Assert.Equal(0, retryCalls);
            Assert.True(pending.IsArmed);

            // Once 1.5s grace expires (cancelled FadeOut left controller Enabled == true and OnFaded never arrived):
            // bounded pause ends and RetryExit runs 12-arg ForceExitOrYieldToTransition with Step 0 target replay.
            Assert.True(pending.Step(
                isProxyOwning,
                () => saveLoading,
                isHealthyTransition,
                (c, h) =>
                {
                    retryCalls++;
                    bool allowYieldToTransition = false;
                    bool yieldNow = allowYieldToTransition && isProxyOwning(dfProxy) && isHealthyTransition();
                    return RadioDFStationExitPolicy.ForceExitOrYieldToTransition(
                        yieldNow,
                        true,
                        () => { },
                        () => isProxyOwning(dfProxy),
                        true,
                        () =>
                        {
                            if (!RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(
                                    isInTransition, true, true, ReferenceEquals(hydrophoneProxy, dfProxy)))
                            {
                                return;
                            }
                            // StopController handoff completes BEFORE HydrophoneController.StartController runs:
                            if (RadioDFStationExitPolicy.ShouldCompleteDeferredHandoffOnStop(isSeated, false, pendingHandoffRestore))
                            {
                                pendingHandoffRestore = false;
                                if (hasRestoredFov)
                                {
                                    cameraFov = restoredFovDeg;
                                    hasRestoredFov = false;
                                }
                                gameUiMode = previousUiMode;
                            }
                            // Hydrophone StartController captures non-DeviceManualMode UI and enters Generic(Hydrophone):
                            if (gameUiMode != "DeviceManualMode")
                                hydrophoneCapturedPrevUi = gameUiMode;
                            gameUiMode = "DeviceManualMode";
                            cameraFov = 65f;
                            activeExt = hydrophoneProxy;
                            currentMode = "Generic";
                            isInTransition = false;
                            hydrophoneStarted = true;
                        },
                        () =>
                        {
                            fppFallbackCalls++;
                            currentMode = "FPP";
                            activeExt = null;
                        },
                        () => { },
                        () => { },
                        () => { },
                        () => false,
                        () => { });
                },
                11.55f,
                0.25f,
                1.5f));

            Assert.Equal(1, retryCalls);
            Assert.Equal(0, fppFallbackCalls);
            Assert.True(hydrophoneStarted);
            Assert.Same(hydrophoneProxy, activeExt);
            Assert.Equal("Generic", currentMode);
            Assert.Equal("FPP", hydrophoneCapturedPrevUi);
            Assert.Equal(65f, cameraFov, 2);
            Assert.False(pending.IsArmed);
            Assert.False(pendingHandoffRestore);
            Assert.False(hasRestoredFov);

            // SavesManager.IsLoading still pauses unconditionally even past transition grace:
            activeExt = dfProxy;
            currentMode = "Generic";
            saveLoading = true;
            pending.Arm(dfProxy, new object(), new object());
            Assert.False(pending.Step(isProxyOwning, () => saveLoading, isHealthyTransition, (c, h) => { retryCalls++; return true; }, 30.0f, 0.25f, 1.5f));
            Assert.Equal(1, retryCalls);
            Assert.True(pending.IsArmed);
        }

        [Fact]
        public void AbortedStopControllerDuringMidFadeWithDisabledSeat_RestoresFovAndUiViaPendingExitBeforeNextMode()
        {
            // Audit #13 + #14 + #15 scenarios:
            // - Map target with enteredFromMap && FPPOnly: OnFaded overwrites previousMode and skips StopModeController (wasDisabled == true);
            //   ApplyPostExitDescriptorsIfNeeded restores BOTH PreviousModeDescriptor and FallbackModeDescriptor to FPP AFTER replay.
            // - Foreign Generic (Hydrophone) target: replayed with FOV 60 deg & UI FPP restored before Hydrophone.StartController.
            // - FPP targets: (otherOfficer, stopCurrentAction: false), (null, stopCurrentAction: false -> FindFirstValidCharacter),
            //   and (dfOperator, stopCurrentAction: true) preserve exact character + stopCurrentAction semantics.
            AssertAbortedHandoffReplaysPendingTarget("Map", false, null, null, false, true);
            AssertAbortedHandoffReplaysPendingTarget("Generic", true, new object(), new object(), false, false);
            AssertAbortedHandoffReplaysPendingTarget("FPP", false, null, new object(), false, false);
            AssertAbortedHandoffReplaysPendingTarget("FPP", false, null, null, false, false);
            AssertAbortedHandoffReplaysPendingTarget("FPP", false, null, new object(), true, true);
        }

        private static void AssertAbortedHandoffReplaysPendingTarget(
            string targetModeName,
            bool targetIsGeneric,
            object foreignExternalController,
            object targetCharacter,
            bool requestedStopCurrentAction,
            bool enteredFromMapAndFppOnly)
        {
            var dfProxy = new object();
            var ctrl = new object();
            var dfHero = new object();
            string currentMode = "Generic";
            object activeExt = dfProxy;
            string previousMode = "FPP";
            object previousExt = null;
            string fallbackMode = "SectionView";
            bool isInTransition = true;
            bool controllerEnabled = true;
            bool isSeated = true;
            bool dfActionStopped = false;
            bool otherCharActionStopped = false;
            bool replayedStopFlag = false;
            object replayedCharacterArg = null;
            bool hasRestoredFov = true;
            bool pendingHandoffRestore = false;
            float cameraFov = 35f;
            float restoredFovDeg = 60f;
            string gameUiMode = "FPPEx";
            string previousUiMode = "FPP";
            bool disabledObjectsActive = false;
            bool shadowsRestored = false;
            bool hasMusicModifier = true;
            int musicRemoveCalls = 0;
            bool postProcessRestored = false;
            bool interactingCharCleared = false;
            var pending = new RadioDFPendingCameraExit<object, object, object>();

            Action completePendingHandoff = () =>
            {
                if (!controllerEnabled)
                {
                    RadioDFStationExitPolicy.CompleteAbortedGenericCleanup(
                        true,
                        hasMusicModifier,
                        () =>
                        {
                            disabledObjectsActive = true;
                            shadowsRestored = true;
                        },
                        () =>
                        {
                            if (hasMusicModifier)
                            {
                                musicRemoveCalls++;
                                hasMusicModifier = false;
                            }
                        },
                        () => { postProcessRestored = true; },
                        () =>
                        {
                            interactingCharCleared = true;
                            if (enteredFromMapAndFppOnly)
                            {
                                previousMode = "FPP";
                                previousExt = null;
                                fallbackMode = "FPP";
                            }
                        });
                }

                if (!pendingHandoffRestore)
                    return;
                pendingHandoffRestore = false;
                if (hasRestoredFov)
                {
                    cameraFov = restoredFovDeg;
                    hasRestoredFov = false;
                }
                gameUiMode = previousUiMode;
            };

            // Step 3: mid-fade anchor loss while DF still owns Generic:
            isSeated = false;
            pendingHandoffRestore = RadioDFStationExitPolicy.ShouldDeferSharedRestoreToHandoff(
                true, true, ReferenceEquals(activeExt, dfProxy), true);
            if (RadioDFStationExitPolicy.ShouldRestoreCameraFovOnExit(true, true, ReferenceEquals(activeExt, dfProxy)) && hasRestoredFov)
            {
                cameraFov = restoredFovDeg;
                hasRestoredFov = false;
            }
            if (RadioDFStationExitPolicy.ShouldRestoreGameUiOnExit(true, true, ReferenceEquals(activeExt, dfProxy), false))
                gameUiMode = previousUiMode;
            pending.Arm(dfProxy, ctrl, dfHero, completePendingHandoff);

            Assert.False(isSeated);
            Assert.Equal(60f, cameraFov, 2);
            Assert.False(hasRestoredFov);
            Assert.True(pendingHandoffRestore);
            Assert.NotNull(dfHero);

            // Step 4 & 5: old seat MonoBehaviour is disabled, StopController throws at line 333 (MainCamera.wasDisabled == true):
            controllerEnabled = false;
            bool wasDisabled = true;
            gameUiMode = "DeviceManualMode";

            // Step 6: pending.Step runs aborted handoff restore + TryForceExitGameCamera flow:
            string uiAtNextOnFaded = null;
            float fovAtNextOnFaded = 0f;
            int replayCalls = 0;
            int fppFallbackCalls = 0;
            Func<bool> isOwningDfGeneric = () =>
                RadioDFStationExitPolicy.IsOwnedGenericSessionActive(
                    currentMode == "Generic",
                    ReferenceEquals(activeExt, dfProxy));

            bool nextOnFadedCalled = pending.Step(
                p => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(currentMode == "Generic", ReferenceEquals(activeExt, p)),
                _ => controllerEnabled,
                () => false,
                () => RadioDFStationExitPolicy.IsHealthyTransitionAwayFromProxy(
                    isInTransition,
                    controllerEnabled,
                    targetIsGeneric,
                    ReferenceEquals(foreignExternalController, dfProxy)),
                (c, h) =>
                {
                    bool needPostReplayFppDescriptors = !controllerEnabled && enteredFromMapAndFppOnly;
                    bool exited = RadioDFStationExitPolicy.ForceExitOrYieldToTransition(
                        false,
                        false,
                        () => { },
                        isOwningDfGeneric,
                        true,
                        () =>
                        {
                            bool shouldReplay = RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(
                                isInTransition,
                                true,
                                targetIsGeneric,
                                ReferenceEquals(foreignExternalController, dfProxy));
                            if (!shouldReplay)
                                return;
                            replayCalls++;
                            uiAtNextOnFaded = gameUiMode;
                            fovAtNextOnFaded = cameraFov;

                            // Simulate real MainCamera.OnFaded(): line 1425 overwrites previousMode = mode BEFORE skipping StopModeController (wasDisabled == true)!
                            previousMode = currentMode;
                            previousExt = activeExt;
                            if (!wasDisabled)
                            {
                                // Normal path (already tested in Audit #14), skipped here because wasDisabled == true.
                            }

                            if (targetModeName == "FPP")
                            {
                                replayedStopFlag = requestedStopCurrentAction;
                                replayedCharacterArg = targetCharacter;
                                if (requestedStopCurrentAction && targetCharacter != null && !ReferenceEquals(targetCharacter, dfHero))
                                    otherCharActionStopped = true;
                                currentMode = "FPP";
                                activeExt = null;
                            }
                            else
                            {
                                currentMode = targetModeName;
                                activeExt = targetIsGeneric ? foreignExternalController : null;
                            }
                            isInTransition = false;
                        },
                        () =>
                        {
                            fppFallbackCalls++;
                            currentMode = "FPP";
                            activeExt = null;
                        },
                        () => { },
                        () => { },
                        () => { },
                        () => !dfActionStopped,
                        () => { dfActionStopped = true; });

                    RadioDFStationExitPolicy.ApplyPostExitDescriptorsIfNeeded(
                        exited,
                        needPostReplayFppDescriptors,
                        () =>
                        {
                            previousMode = "FPP";
                            previousExt = null;
                            fallbackMode = "FPP";
                        });
                    return exited;
                },
                5.0f,
                0.25f,
                1.5f);

            Assert.True(nextOnFadedCalled);
            Assert.False(pending.IsArmed);
            Assert.False(pendingHandoffRestore);
            Assert.Equal(1, replayCalls);
            Assert.Equal(0, fppFallbackCalls);
            Assert.Equal(targetModeName, currentMode);
            if (targetIsGeneric)
                Assert.Same(foreignExternalController, activeExt);
            Assert.Equal("FPP", uiAtNextOnFaded);
            Assert.Equal(60f, fovAtNextOnFaded, 2);

            if (targetModeName == "FPP")
            {
                Assert.Same(targetCharacter, replayedCharacterArg);
                Assert.Equal(requestedStopCurrentAction, replayedStopFlag);
                Assert.Equal(requestedStopCurrentAction && targetCharacter != null, otherCharActionStopped);
            }

            if (enteredFromMapAndFppOnly)
            {
                // Blocker 2 verified: even though OnFaded() overwrote previousMode = Generic(DF),
                // ApplyPostExitDescriptorsIfNeeded restored BOTH PreviousModeDescriptor and FallbackModeDescriptor AFTER replay!
                Assert.Equal("FPP", previousMode);
                Assert.Null(previousExt);
                Assert.Equal("FPP", fallbackMode);
            }

            // All aborted StopController cleanup steps ran and music modifier remove is idempotent on repeat:
            Assert.True(disabledObjectsActive);
            Assert.True(shadowsRestored);
            Assert.False(hasMusicModifier);
            Assert.Equal(1, musicRemoveCalls);
            Assert.True(postProcessRestored);
            Assert.True(interactingCharCleared);
            Assert.False(RadioDFStationExitPolicy.CompleteAbortedGenericCleanup(
                true, hasMusicModifier, () => { }, () => { musicRemoveCalls++; }, () => { }, () => { }));
            Assert.Equal(1, musicRemoveCalls);

            // Negative case: if Generic ownership ALREADY moved to a foreign controller before pending.Step runs,
            // pending.Step disarms immediately WITHOUT calling onAbortedHandoffRestore (foreign UI/scene preserved).
            var periscopeProxy = new object();
            currentMode = "Generic";
            activeExt = periscopeProxy;
            controllerEnabled = false;
            pendingHandoffRestore = true;
            string foreignUiMode = "DeviceManualMode";
            int abortedRestoreCalls = 0;
            pending.Arm(dfProxy, ctrl, dfHero, () => { abortedRestoreCalls++; foreignUiMode = "FPP"; });

            Assert.True(pending.Step(
                p => RadioDFStationExitPolicy.IsOwnedGenericSessionActive(currentMode == "Generic", ReferenceEquals(activeExt, p)),
                _ => controllerEnabled,
                () => false,
                () => false,
                (c, h) => true,
                6.0f,
                0.25f,
                1.5f));
            Assert.Equal(0, abortedRestoreCalls);
            Assert.Equal("DeviceManualMode", foreignUiMode);
            Assert.False(pending.IsArmed);
        }

        [Fact]
        public void DfStopControllerPrefix_IsolatesFullHudUiThrowSoNativeCleanupAndTargetModeComplete()
        {
            var guard = new RadioDFTransitionUiGuard();
            int suppressedExceptions = 0;

            Action<string> callGameUiSetMode = mode =>
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe probe = guard.BeginGameUiSetMode(true);
                Exception caught = null;
                try
                {
                    if (mode == "DeviceManualMode")
                    {
                        guard.MarkGameUiModeChangedEntered(probe);
                        throw new InvalidOperationException("Persistent HUD subscriber boom");
                    }
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                Exception finalError = guard.EndGameUiSetMode(
                    probe,
                    caught,
                    _ => suppressedExceptions++);
                if (finalError != null)
                    throw finalError;
            };

            // Case A: DF (Full HUD open) -> Hydrophone using real RadioDFTransitionUiGuard lifecycle
            int cursorRemovedCount = 0;
            bool interfaceShown = true;
            int uiCallsBeforeStop = 0;
            int errorCallsBeforeStop = 0;
            Assert.False(RadioDFStationExitPolicy.PrepareFullHudCloseBeforeStop(
                false, () => cursorRemovedCount++, () => { interfaceShown = false; }, () => uiCallsBeforeStop++, _ => errorCallsBeforeStop++));

            object tok0 = new object();
            object tok1 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame frameA = guard.BeginMainCameraOnFaded(true, false, tok0);

            bool stopEntered = guard.BeginGenericStop(true);
            Assert.True(stopEntered);
            RadioDFStationExitPolicy.PrepareFullHudCloseBeforeStop(
                interfaceShown,
                () => cursorRemovedCount++,
                () => { interfaceShown = false; },
                () =>
                {
                    uiCallsBeforeStop++;
                    callGameUiSetMode("DeviceManualMode");
                },
                _ => errorCallsBeforeStop++);
            Assert.False(interfaceShown);
            Assert.Equal(1, cursorRemovedCount);
            Assert.Equal(0, errorCallsBeforeStop);
            Assert.Equal(1, suppressedExceptions);

            string currentUiMode = "FPP";
            guard.EndScopedGuard(stopEntered);
            Assert.False(guard.IsUiGuardActive);

            // Sync MainCamera.StartController allocates tok1 and starts Hydrophone inside active OnFaded:
            bool hydroStartEntered = guard.BeginControllerStart(false, tok1);
            Assert.True(hydroStartEntered);
            string hydrophonePrevUi = currentUiMode;
            currentUiMode = "DeviceManualMode";
            callGameUiSetMode("DeviceManualMode");
            float hydrophoneFov = 65f;
            bool hydrophoneCursorAdded = true;
            bool hydrophoneVolumeModsAdded = true;
            guard.EndScopedGuard(hydroStartEntered);
            guard.EndMainCameraOnFaded(frameA, false, tok1);

            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(2, suppressedExceptions);
            Assert.Equal("FPP", hydrophonePrevUi);
            Assert.Equal(65f, hydrophoneFov, 2);
            Assert.True(hydrophoneCursorAdded);
            Assert.True(hydrophoneVolumeModsAdded);

            // Case B: DF (Full HUD) -> Periscope via synchronous OnFaded handoff
            object tok2 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame frameB = guard.BeginMainCameraOnFaded(true, false, tok1);
            bool stopEnteredB = guard.BeginGenericStop(true);
            RadioDFStationExitPolicy.PrepareFullHudCloseBeforeStop(
                true, () => { }, () => { }, () => callGameUiSetMode("DeviceManualMode"), _ => { });
            guard.EndScopedGuard(stopEnteredB);
            bool periscopeStartEntered = guard.BeginControllerStart(false, tok2);
            Assert.True(periscopeStartEntered);
            callGameUiSetMode("DeviceManualMode");
            bool periscopeImeSet = true;
            bool periscopeCursorAdded = true;
            guard.EndScopedGuard(periscopeStartEntered);
            guard.EndMainCameraOnFaded(frameB, false, tok2);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(4, suppressedExceptions);
            Assert.True(periscopeImeSet);
            Assert.True(periscopeCursorAdded);

            // Case C (negative): unrelated non-DF transition FPP(officer) -> Hydrophone must NOT enter guard
            // and must let GameUI.ModeChanged exception propagate unsuppressed.
            object tok3 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame frameC = guard.BeginMainCameraOnFaded(false, false, tok2);
            Assert.False(guard.BeginGenericStop(false));
            Assert.False(guard.BeginControllerStart(false, tok3));
            Assert.Throws<InvalidOperationException>(() => callGameUiSetMode("DeviceManualMode"));
            guard.EndMainCameraOnFaded(frameC, false, tok3);
            Assert.Equal(4, suppressedExceptions);

            // Replay guard + post-exit descriptor helper checks:
            Assert.True(RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(true, true, false, false));
            Assert.True(RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(true, true, true, false));
            Assert.False(RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(false, true, false, false));
            Assert.False(RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(true, false, false, false));
            Assert.False(RadioDFStationExitPolicy.ShouldReplayPendingTargetMode(true, true, true, true));
            Assert.False(RadioDFStationExitPolicy.ApplyPostExitDescriptorsIfNeeded(false, true, () => { }));
            Assert.False(RadioDFStationExitPolicy.ApplyPostExitDescriptorsIfNeeded(true, false, () => { }));
        }

        [Fact]
        public void DfHandoffUiGuard_CoversTppDelayedFppAllModesAndCancelledLoadingTask()
        {
            var guard = new RadioDFTransitionUiGuard();
            int suppressedExceptions = 0;

            Action<string> callGameUiSetModeThrowing = uiMode =>
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe probe = guard.BeginGameUiSetMode(true);
                Exception caught = null;
                try
                {
                    guard.MarkGameUiModeChangedEntered(probe);
                    throw new InvalidOperationException("Faulty ModeChanged subscriber for " + uiMode);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                Exception err = guard.EndGameUiSetMode(
                    probe,
                    caught,
                    _ => suppressedExceptions++);
                if (err != null)
                    throw err;
            };

            // 1. Synchronous DF -> FPP (Tweens.Delay(0f) executes synchronously inside FPPCameraController.StartController),
            //    followed by normal FPP HUD toggle AND direct FPPCameraController.SetCharacter swap.
            object tok0 = new object();
            object tokFpp = new object();
            RadioDFTransitionUiGuard.OnFadedFrame fppFrame = guard.BeginMainCameraOnFaded(true, false, tok0);
            bool fppStopEntered = guard.BeginGenericStop(true);
            guard.EndScopedGuard(fppStopEntered);
            bool fppStartEntered = guard.BeginControllerStart(false, tokFpp);
            Assert.True(fppStartEntered);
            // Synchronous Tweens.Delay(0f, ...) runs BEFORE StartController returns:
            callGameUiSetModeThrowing("FPP");
            bool fppNavAndFogAndPostProcessCompleted = true;
            guard.EndScopedGuard(fppStartEntered);
            guard.EndMainCameraOnFaded(fppFrame, false, tokFpp);

            Assert.True(fppNavAndFogAndPostProcessCompleted);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(1, suppressedExceptions);

            // Subsequent normal FPP HUD toggle (outside OnFaded/StartController): NOT suppressed!
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("FPP"));
            Assert.Equal(1, suppressedExceptions);

            // Subsequent direct FPPCameraController.SetCharacter(otherChar): StopController(false) -> StartController(otherChar)
            // runs without OnFaded while PreviousModeDescriptor may still hold DF and token is still tokFpp -> MUST NOT guard!
            Assert.False(guard.BeginControllerStart(false, tokFpp));
            Assert.False(guard.IsUiGuardActive);
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("FPP"));
            Assert.Equal(1, suppressedExceptions);

            // 2. All other sync target modes from DF (TPP Stage, SectionView Normal, FreeFly SoftDisabled, Dialogue, Map) + entering DF:
            object tokCur = tokFpp;
            foreach (string uiMode in new[] { "Stage", "Normal", "SoftDisabled", "Dialogue", "Map" })
            {
                object tokNext = new object();
                RadioDFTransitionUiGuard.OnFadedFrame frame = guard.BeginMainCameraOnFaded(true, false, tokCur);
                bool sEntered = guard.BeginGenericStop(true);
                guard.EndScopedGuard(sEntered);
                bool tEntered = guard.BeginControllerStart(false, tokNext);
                Assert.True(tEntered);
                callGameUiSetModeThrowing(uiMode);
                guard.EndScopedGuard(tEntered);
                guard.EndMainCameraOnFaded(frame, false, tokNext);
                Assert.False(guard.IsUiGuardActive);
                Assert.False(guard.HasPendingDfStartToken);
                tokCur = tokNext;
            }
            Assert.Equal(6, suppressedExceptions);

            // Unrelated transition (FPP -> TPP): never guarded
            object tokNonDf = new object();
            RadioDFTransitionUiGuard.OnFadedFrame nonDfFrame = guard.BeginMainCameraOnFaded(false, false, tokCur);
            Assert.False(guard.BeginControllerStart(false, tokNonDf));
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("Stage"));
            guard.EndMainCameraOnFaded(nonDfFrame, false, tokNonDf);
            Assert.Equal(6, suppressedExceptions);

            // Entering DF directly (SectionView -> DF) with isCurrentExternalDf == true:
            object tokEnterDf = new object();
            RadioDFTransitionUiGuard.OnFadedFrame enterDfFrame = guard.BeginMainCameraOnFaded(false, true, tokNonDf);
            bool dfEntered = guard.BeginControllerStart(true, tokEnterDf);
            Assert.True(dfEntered);
            callGameUiSetModeThrowing("DeviceManualMode");
            guard.EndScopedGuard(dfEntered);
            guard.EndMainCameraOnFaded(enterDfFrame, false, tokEnterDf);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(7, suppressedExceptions);

            // 3. Aborted OnFaded throw leaves no stale token, and subsequent fallback replay OnFaded guards target startup:
            object tokAborted = new object();
            RadioDFTransitionUiGuard.OnFadedFrame abortedFrame = guard.BeginMainCameraOnFaded(true, false, tokEnterDf);
            bool abortedStop = guard.BeginGenericStop(true);
            guard.EndScopedGuard(abortedStop);
            guard.EndMainCameraOnFaded(abortedFrame, true, tokAborted);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);

            object tokReplay = new object();
            RadioDFTransitionUiGuard.OnFadedFrame replayFrame = guard.BeginMainCameraOnFaded(true, false, tokAborted);
            bool replayTargetEntered = guard.BeginControllerStart(false, tokReplay);
            Assert.True(replayTargetEntered);
            callGameUiSetModeThrowing("Stage");
            guard.EndScopedGuard(replayTargetEntered);
            guard.EndMainCameraOnFaded(replayFrame, false, tokReplay);
            Assert.Equal(8, suppressedExceptions);

            // 4. Async LoadingTask paths:
            // (a) Un-cancelled DF -> Hydrophone suspension preserves token across EndMainCameraOnFaded, then consumes cleanly on completion:
            object tokAsyncHydro = new object();
            RadioDFTransitionUiGuard.OnFadedFrame asyncFrame = guard.BeginMainCameraOnFaded(true, false, tokReplay);
            bool sAsync = guard.BeginGenericStop(true);
            guard.EndScopedGuard(sAsync);
            // MainCamera.StartController allocates tokAsyncHydro and suspends before target StartController prefix runs:
            guard.EndMainCameraOnFaded(asyncFrame, false, tokAsyncHydro);
            Assert.False(guard.IsUiGuardActive);
            Assert.True(guard.HasPendingDfStartToken);

            // Next frame LoadingTask completes and GenericCameraController.StartController(Hydrophone) runs:
            bool asyncTargetEntered = guard.BeginControllerStart(false, tokAsyncHydro);
            Assert.True(asyncTargetEntered);
            Assert.False(guard.HasPendingDfStartToken);
            callGameUiSetModeThrowing("DeviceManualMode");
            guard.EndScopedGuard(asyncTargetEntered);
            Assert.False(guard.IsUiGuardActive);
            Assert.Equal(9, suppressedExceptions);

            // (b) Multi-step cancellation BEFORE any controller prefix runs, ending on the IDENTICAL Hydrophone(charA) target:
            object tokHydro1 = new object();
            object tokSection2 = new object();
            object tokHydro3 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame cancelFrame1 = guard.BeginMainCameraOnFaded(true, false, tokAsyncHydro);
            guard.EndScopedGuard(guard.BeginGenericStop(true));
            guard.EndMainCameraOnFaded(cancelFrame1, false, tokHydro1);
            Assert.True(guard.HasPendingDfStartToken);

            // Intervening OnFaded #1 (Hydrophone -> SectionView) cancels tokHydro1 without calling SectionView prefix yet:
            RadioDFTransitionUiGuard.OnFadedFrame cancelFrame2 = guard.BeginMainCameraOnFaded(false, false, tokHydro1);
            guard.EndMainCameraOnFaded(cancelFrame2, false, tokSection2);
            Assert.False(guard.HasPendingDfStartToken); // Immediately cleared on entry to non-DF OnFaded!

            // Intervening OnFaded #2 (SectionView -> identical Hydrophone) replaces tokSection2 with tokHydro3:
            RadioDFTransitionUiGuard.OnFadedFrame cancelFrame3 = guard.BeginMainCameraOnFaded(false, false, tokSection2);
            guard.EndMainCameraOnFaded(cancelFrame3, false, tokHydro3);
            Assert.False(guard.HasPendingDfStartToken);

            // Hydrophone StartController finally runs for tokHydro3 -> MUST NOT be guarded!
            Assert.False(guard.BeginControllerStart(false, tokHydro3));
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("DeviceManualMode"));
            Assert.Equal(9, suppressedExceptions);

            // (c) Direct SavesManager_Loaded cancellation (NO OnFaded, replaces tokSuspended with tokLoaded):
            object tokSuspended = new object();
            object tokLoaded = new object();
            RadioDFTransitionUiGuard.OnFadedFrame suspendFrame = guard.BeginMainCameraOnFaded(true, false, tokHydro3);
            guard.EndMainCameraOnFaded(suspendFrame, false, tokSuspended);
            Assert.True(guard.HasPendingDfStartToken);

            // SavesManager_Loaded calls StartController directly with new tokLoaded:
            Assert.False(guard.BeginControllerStart(false, tokLoaded));
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("DeviceManualMode"));
            Assert.Equal(9, suppressedExceptions);
        }

        [Fact]
        public void DfHandoffUiGuard_IgnoresDirectFppSetCharacterDuringAsyncWaitAndNestedNonDfOnFaded()
        {
            var guard = new RadioDFTransitionUiGuard();
            int suppressedExceptions = 0;

            Action<string> callGameUiSetModeThrowing = uiMode =>
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe probe = guard.BeginGameUiSetMode(true);
                Exception caught = null;
                try
                {
                    guard.MarkGameUiModeChangedEntered(probe);
                    throw new InvalidOperationException("Faulty ModeChanged subscriber for " + uiMode);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                Exception err = guard.EndGameUiSetMode(
                    probe,
                    caught,
                    _ => suppressedExceptions++);
                if (err != null)
                    throw err;
            };

            // 1. Audit #18 Blocker #1: DF -> FPP suspends on async LoadingTask with tok1 pending;
            //    direct FPPCameraController.SetCharacter(otherChar, false) must NOT steal tok1 or guard UI.
            object tok0 = new object();
            object tok1 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame dfToFppFrame = guard.BeginMainCameraOnFaded(true, false, tok0);
            guard.EndScopedGuard(guard.BeginGenericStop(true));
            guard.EndMainCameraOnFaded(dfToFppFrame, false, tok1);
            Assert.True(guard.HasPendingDfStartToken);
            Assert.False(guard.IsUiGuardActive);

            RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
            Assert.True(swapFrame.Entered);
            Assert.False(guard.BeginControllerStart(false, tok1));
            Assert.False(guard.IsUiGuardActive);
            Assert.True(guard.HasPendingDfStartToken);
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("FPP"));
            Assert.False(guard.BeginDirectFppSetCharacter(true).Entered);
            guard.EndDirectFppSetCharacter(swapFrame);
            Assert.True(guard.HasPendingDfStartToken);
            Assert.Equal(0, suppressedExceptions);

            // Real MainCamera.StartController resumes on tok1 after LoadingTask and calls StartController -> SetCharacter(..., true):
            bool realFppEntered = guard.BeginControllerStart(false, tok1);
            Assert.True(realFppEntered);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.False(guard.BeginDirectFppSetCharacter(true).Entered);
            callGameUiSetModeThrowing("FPP");
            guard.EndScopedGuard(realFppEntered);
            Assert.False(guard.IsUiGuardActive);
            Assert.Equal(1, suppressedExceptions);

            // Verify EndDirectFppSetCharacter also unwinds cleanly after an exception path (via finally/finalizer):
            object tokSuspendForThrow = new object();
            RadioDFTransitionUiGuard.OnFadedFrame frameBeforeThrow = guard.BeginMainCameraOnFaded(true, false, tok1);
            guard.EndMainCameraOnFaded(frameBeforeThrow, false, tokSuspendForThrow);
            RadioDFTransitionUiGuard.DirectFppSwapFrame swapThrowFrame = guard.BeginDirectFppSetCharacter(false);
            try
            {
                Assert.False(guard.BeginControllerStart(false, tokSuspendForThrow));
                Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("FPP"));
            }
            finally
            {
                guard.EndDirectFppSetCharacter(swapThrowFrame);
            }
            bool realFppAfterThrowEntered = guard.BeginControllerStart(false, tokSuspendForThrow);
            Assert.True(realFppAfterThrowEntered);
            callGameUiSetModeThrowing("FPP");
            guard.EndScopedGuard(realFppAfterThrowEntered);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(2, suppressedExceptions);

            // 2a. Audit #18 Blocker #2: synchronous nested non-DF OnFaded(false, false) fired from MainCamera.OnModeChanged()
            //     AFTER outer FreeFly.StartController returned (e.g. PortActivitiesUI -> InstantManualFadeOut to SectionView/FPP),
            //     before outer DF -> FreeFly OnFaded has returned:
            object tok2 = new object();
            object tok3 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame outerDfFreeFlyFrame = guard.BeginMainCameraOnFaded(true, false, tokSuspendForThrow);
            guard.EndScopedGuard(guard.BeginGenericStop(true));
            bool freeFlyEntered = guard.BeginControllerStart(false, tok2);
            Assert.True(freeFlyEntered);
            callGameUiSetModeThrowing("SoftDisabled");
            guard.EndScopedGuard(freeFlyEntered);
            Assert.Equal(3, suppressedExceptions);

            // OnModeChanged() runs after FreeFly.StartController & AfterScopedUiGuard, triggering nested SectionView OnFaded:
            RadioDFTransitionUiGuard.OnFadedFrame nestedNonDfFrame = guard.BeginMainCameraOnFaded(false, false, tok2);
            Assert.False(guard.BeginControllerStart(false, tok3));
            Assert.False(guard.IsUiGuardActive);
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("Normal"));
            guard.EndMainCameraOnFaded(nestedNonDfFrame, false, tok3);
            Assert.Equal(3, suppressedExceptions);

            guard.EndMainCameraOnFaded(outerDfFreeFlyFrame, false, tok2);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);

            // 2b. Audit #18 Blocker #2: outer wasDisabled DF -> FreeFly OnFaded fires OnModeChanged() WITHOUT StartController;
            //     nested non-DF OnFaded allocates async tok4 and suspends -> outer EndMainCameraOnFaded must NOT hijack tok4!
            object tok4 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame wasDisabledOuterFrame = guard.BeginMainCameraOnFaded(true, false, tok3);
            guard.EndScopedGuard(guard.BeginGenericStop(true));
            RadioDFTransitionUiGuard.OnFadedFrame nestedAsyncNonDfFrame = guard.BeginMainCameraOnFaded(false, false, tok3);
            guard.EndMainCameraOnFaded(nestedAsyncNonDfFrame, false, tok4);
            Assert.False(guard.HasPendingDfStartToken);
            guard.EndMainCameraOnFaded(wasDisabledOuterFrame, false, tok4);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            // Async completion of tok4 must NOT be guarded:
            Assert.False(guard.BeginControllerStart(false, tok4));
            Assert.Throws<InvalidOperationException>(() => callGameUiSetModeThrowing("Normal"));
            Assert.Equal(3, suppressedExceptions);

            // 3. Nested OnFaded entering DF (false, true) triggered synchronously inside BeginDirectFppSetCharacter(false)
            //    saves and restores directFppSetCharacterDepth so DF startup is guarded and direct swap stays protected afterwards:
            object tok5 = new object();
            object tok6 = new object();
            RadioDFTransitionUiGuard.DirectFppSwapFrame outerSwapFrame = guard.BeginDirectFppSetCharacter(false);
            Assert.True(outerSwapFrame.Entered);
            RadioDFTransitionUiGuard.OnFadedFrame nestedEnterDfFrame = guard.BeginMainCameraOnFaded(false, true, tok4);
            bool nestedDfEntered = guard.BeginControllerStart(true, tok5);
            Assert.True(nestedDfEntered);
            callGameUiSetModeThrowing("DeviceManualMode");
            guard.EndScopedGuard(nestedDfEntered);
            guard.EndMainCameraOnFaded(nestedEnterDfFrame, false, tok5);
            Assert.Equal(4, suppressedExceptions);
            // After nested OnFaded exits, outer direct SetCharacter scope is still active and rejects stray StartController:
            Assert.False(guard.BeginControllerStart(false, tok6));
            guard.EndDirectFppSetCharacter(outerSwapFrame);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
        }

        [Fact]
        public void DfHandoffUiGuard_IsolatesNestedOnFadedDuringOpenStartControllerAndPreModeChangedHudThrows()
        {
            var guard = new RadioDFTransitionUiGuard();
            int suppressedExceptions = 0;

            Action<bool, Exception> runGameUiSetMode = (reachModeChanged, thrown) =>
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe probe = guard.BeginGameUiSetMode(true);
                Exception caught = null;
                try
                {
                    if (!reachModeChanged && thrown != null)
                        throw thrown;
                    guard.MarkGameUiModeChangedEntered(probe);
                    if (reachModeChanged && thrown != null)
                        throw thrown;
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                Exception err = guard.EndGameUiSetMode(
                    probe,
                    caught,
                    _ => suppressedExceptions++);
                if (err != null)
                    throw err;
            };

            // 1. Audit #19 Blocker: nested non-DF OnFaded triggered BEFORE outer guarded StartController returns
            //    (e.g. Dialogue.StartController -> !target -> SetMode(Fallback) -> FadeThroughBlack(0f) -> OnFaded):
            object tok0 = new object();
            object tok1 = new object();
            object tok2 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame outerFrame = guard.BeginMainCameraOnFaded(true, false, tok0);
            guard.EndScopedGuard(guard.BeginGenericStop(true));

            bool dialogueEntered = guard.BeginControllerStart(false, tok1);
            Assert.True(dialogueEntered);
            Assert.True(guard.IsUiGuardActive);

            // Inner non-DF OnFaded runs BEFORE EndScopedGuard(dialogueEntered)!
            RadioDFTransitionUiGuard.OnFadedFrame nestedNonDfFrame = guard.BeginMainCameraOnFaded(false, false, tok1);
            Assert.False(guard.IsUiGuardActive);
            // Unrelated StopController / SectionView.StartController inside nested OnFaded must NOT suppress exceptions:
            Assert.Throws<InvalidOperationException>(() =>
                runGameUiSetMode(true, new InvalidOperationException("Nested StopController ModeChanged boom")));
            Assert.False(guard.BeginControllerStart(false, tok2));
            Assert.False(guard.IsUiGuardActive);
            Assert.Throws<InvalidOperationException>(() =>
                runGameUiSetMode(true, new InvalidOperationException("Nested SectionView ModeChanged boom")));
            guard.EndMainCameraOnFaded(nestedNonDfFrame, false, tok2);

            // Outer StartController guard depth is restored for remaining outer work, then unwound cleanly:
            Assert.True(guard.IsUiGuardActive);
            guard.EndScopedGuard(dialogueEntered);
            Assert.False(guard.IsUiGuardActive);
            guard.EndMainCameraOnFaded(outerFrame, false, tok1);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Equal(0, suppressedExceptions);

            // 2. Direct FPPCameraController.SetCharacter(..., false) during open outer StartController also isolates outer guard depth:
            object tok3 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame outerFppFrame = guard.BeginMainCameraOnFaded(true, false, tok2);
            bool fppEntered = guard.BeginControllerStart(false, tok3);
            Assert.True(fppEntered);
            Assert.True(guard.IsUiGuardActive);

            RadioDFTransitionUiGuard.DirectFppSwapFrame directSwapFrame = guard.BeginDirectFppSetCharacter(false);
            Assert.True(directSwapFrame.Entered);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.BeginControllerStart(false, tok3));
            Assert.Throws<InvalidOperationException>(() =>
                runGameUiSetMode(true, new InvalidOperationException("Direct SetCharacter ModeChanged boom")));
            guard.EndDirectFppSetCharacter(directSwapFrame);

            Assert.True(guard.IsUiGuardActive);
            runGameUiSetMode(true, new InvalidOperationException("Outer FPP ModeChanged boom"));
            guard.EndScopedGuard(fppEntered);
            guard.EndMainCameraOnFaded(outerFppFrame, false, tok3);
            Assert.False(guard.IsUiGuardActive);
            Assert.Equal(1, suppressedExceptions);

            // 3. GameUI.SetMode narrows isolation to ModeChanged subscribers only:
            //    (a) Pre-ModeChanged HUD mutation exception during guarded DF transition must propagate unsuppressed;
            //    (b) Recursive SetMode inside HUD OnEnable must NOT prematurely trip outer sentinel;
            //    (c) Subscriber exception AFTER outer ModeChanged entered IS suppressed;
            //    (d) Fallback (trackModeChangedEntry == false) when ModeChanged field unavailable still isolates while guarded.
            object tok4 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame probeFrame = guard.BeginMainCameraOnFaded(true, false, tok3);
            bool targetEntered = guard.BeginControllerStart(false, tok4);
            Assert.True(targetEntered);

            // (a) Pre-ModeChanged HUD mutation exception propagates unsuppressed:
            Assert.Throws<NullReferenceException>(() =>
                runGameUiSetMode(false, new NullReferenceException("Native controlGUIRectTransform null")));
            Assert.Equal(1, suppressedExceptions);

            // (b) Recursive SetMode invoked inside native HUD mutation reaches its own ModeChanged and invokes outer sentinel too:
            RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
            Assert.NotNull(outerProbe);
            Assert.True(outerProbe.ArmedForIsolation);
            Assert.False(outerProbe.ReachedModeChanged);

            RadioDFTransitionUiGuard.GameUiSetModeProbe innerProbe = guard.BeginGameUiSetMode(true);
            Assert.NotNull(innerProbe);
            guard.MarkGameUiModeChangedEntered(outerProbe); // Simulated outer sentinel fired during inner ModeChanged?.Invoke()!
            Assert.False(outerProbe.ReachedModeChanged);      // Ignored because innerProbe is on top!
            guard.MarkGameUiModeChangedEntered(innerProbe);
            Assert.Null(guard.EndGameUiSetMode(innerProbe, new InvalidOperationException("Inner guarded ModeChanged"), _ => suppressedExceptions++));
            Assert.Equal(2, suppressedExceptions);

            // Subsequent pre-ModeChanged HUD throw in outer SetMode STILL propagates unsuppressed:
            Assert.Throws<InvalidOperationException>(() =>
            {
                Exception outerErr = guard.EndGameUiSetMode(
                    outerProbe,
                    new InvalidOperationException("Outer HUD mutation after recursive SetMode"),
                    _ => suppressedExceptions++);
                if (outerErr != null)
                    throw outerErr;
            });
            Assert.Equal(2, suppressedExceptions);

            // (c) Real outer ModeChanged entry suppresses subscriber exception cleanly:
            runGameUiSetMode(true, new InvalidOperationException("Outer subscriber boom"));
            Assert.Equal(3, suppressedExceptions);

            // (d) Fallback mode when reflection field unavailable still isolates inside guard and stops after EndScopedGuard:
            RadioDFTransitionUiGuard.GameUiSetModeProbe fallbackProbe = guard.BeginGameUiSetMode(false);
            Assert.Null(guard.EndGameUiSetMode(fallbackProbe, new InvalidOperationException("Fallback boom"), _ => suppressedExceptions++));
            Assert.Equal(4, suppressedExceptions);

            guard.EndScopedGuard(targetEntered);
            guard.EndMainCameraOnFaded(probeFrame, false, tok4);
            Assert.False(guard.IsUiGuardActive);
            Assert.Null(guard.BeginGameUiSetMode(true));
        }

        [Fact]
        public void DfHandoffUiGuard_OuterModeChangedFinalizerDoesNotReSuppressPropagatedInnerExceptions()
        {
            var guard = new RadioDFTransitionUiGuard();
            int suppressedExceptions = 0;

            Func<bool, Exception, Exception> simulateGameUiSetMode = (reachModeChanged, thrown) =>
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe probe = guard.BeginGameUiSetMode(true);
                Exception caught = null;
                try
                {
                    if (!reachModeChanged && thrown != null)
                        throw thrown;
                    guard.MarkGameUiModeChangedEntered(probe);
                    if (reachModeChanged && thrown != null)
                        throw thrown;
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                return guard.EndGameUiSetMode(probe, caught, _ => suppressedExceptions++);
            };

            object tok0 = new object();
            object tok1 = new object();
            RadioDFTransitionUiGuard.OnFadedFrame dfFrame = guard.BeginMainCameraOnFaded(true, false, tok0);
            bool fppEntered = guard.BeginControllerStart(false, tok1);
            Assert.True(fppEntered);

            // 1. Audit #20 exact blocker (inner pre-ModeChanged HUD throw AND inner ModeChanged subscriber throw):
            //    Outer guarded GameUI.SetMode reaches ModeChanged, subscriber calls FPPCameraController.SetCharacter(..., false) ->
            //    inner StopController(false) calls GameUI.SetMode(Normal) which throws innerErr ->
            //    outer EndGameUiSetMode MUST NOT re-suppress innerErr!
            foreach (bool innerReachedModeChanged in new[] { false, true })
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                Assert.NotNull(outerProbe);
                guard.MarkGameUiModeChangedEntered(outerProbe);
                Assert.True(outerProbe.ReachedModeChanged);

                Exception innerErr = new InvalidOperationException("Inner SetCharacter->SetMode(Normal) error");
                Exception outerCaught = null;
                try
                {
                    RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                    Exception swapCaught = null;
                    try
                    {
                        Exception innerResult = simulateGameUiSetMode(innerReachedModeChanged, innerErr);
                        if (innerResult != null)
                            throw innerResult;
                    }
                    catch (Exception ex)
                    {
                        swapCaught = ex;
                    }
                    finally
                    {
                        guard.EndDirectFppSetCharacter(swapFrame, swapCaught);
                    }

                    if (swapCaught != null)
                        throw swapCaught;
                }
                catch (Exception ex)
                {
                    outerCaught = ex;
                }

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, outerCaught, _ => suppressedExceptions++);
                Assert.Same(innerErr, outerResult);
                Assert.Equal(0, suppressedExceptions);
                Assert.True(guard.IsUiGuardActive);
            }

            // 2. Wrapped exception variant (subscriber catches innerErr and wraps in new exception -> InnerException walk prevents re-suppression):
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception innerErr = new InvalidOperationException("Unwrapped root error");
                Exception wrappedErr = null;
                RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                Exception innerResult = simulateGameUiSetMode(false, innerErr);
                guard.EndDirectFppSetCharacter(swapFrame, innerResult);
                wrappedErr = new InvalidOperationException("Subscriber wrapped inner error", innerResult);

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, wrappedErr, _ => suppressedExceptions++);
                Assert.Same(wrappedErr, outerResult);
                Assert.Equal(0, suppressedExceptions);
                Assert.True(guard.IsUiGuardActive);
            }

            // 3a. Direct SetCharacter(..., false) throwing OUTSIDE GameUI.SetMode inside outer ModeChanged:
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception directSetCharErr = new NullReferenceException("SetCharacter body error");
                RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                guard.EndDirectFppSetCharacter(swapFrame, directSetCharErr);

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, directSetCharErr, _ => suppressedExceptions++);
                Assert.Same(directSetCharErr, outerResult);
                Assert.Equal(0, suppressedExceptions);
            }

            // 3b. Nested non-DF OnFaded(false, false) throwing inside outer ModeChanged:
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception nestedOnFadedErr = new InvalidOperationException("Nested OnFaded error");
                RadioDFTransitionUiGuard.OnFadedFrame nestedFrame = guard.BeginMainCameraOnFaded(false, false, tok1);
                Exception innerUiErr = simulateGameUiSetMode(true, nestedOnFadedErr);
                Assert.Same(nestedOnFadedErr, innerUiErr);
                guard.EndMainCameraOnFaded(nestedFrame, true, tok1, innerUiErr);

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, innerUiErr, _ => suppressedExceptions++);
                Assert.Same(nestedOnFadedErr, outerResult);
                Assert.Equal(0, suppressedExceptions);
            }

            // 4. Recursive GameUI.SetMode inside outer ModeChanged throwing BEFORE inner ModeChanged (native HUD error):
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception hudErr = new NullReferenceException("Recursive native HUD error");
                Exception innerResult = simulateGameUiSetMode(false, hudErr);
                Assert.Same(hudErr, innerResult);

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, innerResult, _ => suppressedExceptions++);
                Assert.Same(hudErr, outerResult);
                Assert.Equal(0, suppressedExceptions);
            }

            // 4b. Audit #21 exact blocker: subscriber encounters E1 from SetCharacter(..., false), recovers with
            //     recursive GameUI.SetMode(Map) causing HUD error E2, catches E2, and rethrows E1 ->
            //     outer EndGameUiSetMode MUST retain E1 alongside E2 and NOT suppress E1!
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception e1 = new InvalidOperationException("E1: Inner SetCharacter->SetMode(Normal) failure");
                Exception e2 = new NullReferenceException("E2: Recovery SetMode(Map) native HUD failure");

                RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                Exception innerResult1 = simulateGameUiSetMode(true, e1);
                guard.EndDirectFppSetCharacter(swapFrame, innerResult1);

                Exception innerResult2 = simulateGameUiSetMode(false, e2);
                Assert.Same(e1, innerResult1);
                Assert.Same(e2, innerResult2);

                // Subscriber rethrows E1 after catching E2:
                Exception outerResult = guard.EndGameUiSetMode(outerProbe, innerResult1, _ => suppressedExceptions++);
                Assert.Same(e1, outerResult);
                Assert.Equal(0, suppressedExceptions);
            }

            // 4c. AggregateException variant (E1 -> E2 -> throw new AggregateException(unrelated, E1)):
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception e1 = new InvalidOperationException("E1: Aggregated inner failure");
                Exception e2 = new NullReferenceException("E2: Second inner failure");
                RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                Exception r1 = simulateGameUiSetMode(false, e1);
                guard.EndDirectFppSetCharacter(swapFrame, r1);
                Exception r2 = simulateGameUiSetMode(false, e2);
                Assert.Same(e2, r2);

                AggregateException aggregated = new AggregateException(
                    new InvalidOperationException("Unrelated companion error"),
                    r1);
                Exception outerResult = guard.EndGameUiSetMode(outerProbe, aggregated, _ => suppressedExceptions++);
                Assert.Same(aggregated, outerResult);
                Assert.Equal(0, suppressedExceptions);
            }

            // 5. Contrast positive case: subscriber #1 catches & swallows BOTH E1 and E2 inner errors,
            //    subscriber #2 then throws a brand-new unrelated exception -> outer finalizer isolates subscriber #2 cleanly!
            {
                RadioDFTransitionUiGuard.GameUiSetModeProbe outerProbe = guard.BeginGameUiSetMode(true);
                guard.MarkGameUiModeChangedEntered(outerProbe);

                Exception swallowedE1 = new InvalidOperationException("Handled E1");
                Exception swallowedE2 = new NullReferenceException("Handled E2");
                RadioDFTransitionUiGuard.DirectFppSwapFrame swapFrame = guard.BeginDirectFppSetCharacter(false);
                Exception r1 = simulateGameUiSetMode(true, swallowedE1);
                guard.EndDirectFppSetCharacter(swapFrame, r1);
                Exception r2 = simulateGameUiSetMode(false, swallowedE2);
                Assert.Same(swallowedE2, r2);
                // Subscriber #1 handles both r1 and r2 cleanly (does NOT rethrow either).
                // Subscriber #2 throws an unrelated new error:
                Exception sub2Err = new InvalidOperationException("Unrelated outer subscriber #2 error");

                Exception outerResult = guard.EndGameUiSetMode(outerProbe, sub2Err, _ => suppressedExceptions++);
                Assert.Null(outerResult);
                Assert.Equal(1, suppressedExceptions);
            }

            guard.EndScopedGuard(fppEntered);
            guard.EndMainCameraOnFaded(dfFrame, false, tok1);
            Assert.False(guard.IsUiGuardActive);
            Assert.False(guard.HasPendingDfStartToken);
            Assert.Null(guard.BeginGameUiSetMode(true));
        }

        [Fact]
        public void ShouldStopCharacterActionOnModeExit_PreservesSeatForMapAndFppOnly()
        {
            Assert.False(RadioDFStationExitPolicy.ShouldStopCharacterActionOnModeExit(true, false));
            Assert.False(RadioDFStationExitPolicy.ShouldStopCharacterActionOnModeExit(false, true));
            Assert.True(RadioDFStationExitPolicy.ShouldStopCharacterActionOnModeExit(false, false));
        }

        [Fact]
        public void ShouldKeepStationActionAlive_SurvivesMapRoundTripAndStopsOnNonMapExit()
        {
            // Active or transitioning Generic on this character stays alive.
            Assert.True(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(true, false, false, false));
            Assert.True(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, true, false, false));

            // Opened Map from DF Generic keeps SitAtDirectionFinderAction alive so crew AI
            // does not reassign the officer to RadioUsageAction (RadioStory text menu).
            Assert.True(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, true, true));

            // Map opened without this character's Generic descriptor, or leaving Map to FPP/SectionView/other officer, stops it.
            Assert.False(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, true, false));
            Assert.False(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, false, true));
            Assert.False(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, false, false));

            // Portrait double-click or MapUI.OnExit() returns Map -> FPP(character): must stay alive
            // through FPPCameraController.StartController's UpdateAction() call so OnStageViewActionActivated(0)
            // can hand off straight back to Generic DF seat instead of standing up in FPP.
            Assert.True(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, false, true, true));
            Assert.False(RadioDFStationExitPolicy.ShouldKeepStationActionAlive(false, false, false, true, false));
        }

        [Fact]
        public void ShouldUseSynchronousStageViewHandoff_OnlyWhenAlreadyInFpp()
        {
            Assert.True(RadioDFStationExitPolicy.ShouldUseSynchronousStageViewHandoff(true));
            Assert.False(RadioDFStationExitPolicy.ShouldUseSynchronousStageViewHandoff(false));
        }

        private sealed class FakeChar
        {
            public bool Alive = true;
            public readonly System.Collections.Generic.List<FakeRenderer> Renderers =
                new System.Collections.Generic.List<FakeRenderer>();
        }

        private sealed class FakeRenderer
        {
            public bool Alive = true;
            public bool Enabled = true;
        }
    }
}
