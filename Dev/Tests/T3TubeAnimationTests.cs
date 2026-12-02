using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class T3TubeAnimationTests
    {
        [Fact]
        public void EvaluateSwapPose_ProgressesThroughExtractEmptyInsertAndSettle()
        {
            T3TubeSwapPose start = T3TubeAnimationMath.EvaluateSwapPose(0.05f, false);
            Assert.True(start.Active);
            Assert.True(start.Visible);
            Assert.False(start.ShowNewTube);
            Assert.True(start.OffsetZ > 0f);

            T3TubeSwapPose midPull = T3TubeAnimationMath.EvaluateSwapPose(0.35f, false);
            Assert.True(midPull.Visible);
            Assert.False(midPull.ShowNewTube);
            Assert.True(midPull.OffsetY < -0.01f);
            Assert.True(midPull.OffsetZ > 0.008f);

            T3TubeSwapPose emptyEarly = T3TubeAnimationMath.EvaluateSwapPose(0.56f, false);
            Assert.True(emptyEarly.Active);
            Assert.False(emptyEarly.Visible);
            Assert.False(emptyEarly.ShowNewTube);

            T3TubeSwapPose emptyLate = T3TubeAnimationMath.EvaluateSwapPose(0.66f, false);
            Assert.True(emptyLate.Active);
            Assert.False(emptyLate.Visible);
            Assert.True(emptyLate.ShowNewTube);

            T3TubeSwapPose midInsert = T3TubeAnimationMath.EvaluateSwapPose(0.92f, false);
            Assert.True(midInsert.Visible);
            Assert.True(midInsert.ShowNewTube);
            Assert.True(midInsert.OffsetY < 0f);
            Assert.True(midInsert.OffsetZ > 0f);

            T3TubeSwapPose done = T3TubeAnimationMath.EvaluateSwapPose(T3TubeAnimationMath.SwapDurationSec, false);
            Assert.False(done.Active);
            Assert.True(done.Visible);
            Assert.True(done.ShowNewTube);
            Assert.Equal(0f, done.OffsetY);
            Assert.Equal(0f, done.OffsetZ);
            Assert.Equal(1f, done.Scale01);
        }

        [Fact]
        public void EvaluateSwapPose_SleevedTubeTiltsForwardToClearAnodeCap()
        {
            T3TubeSwapPose sleeved = T3TubeAnimationMath.EvaluateSwapPose(0.32f, true);
            T3TubeSwapPose unsleeved = T3TubeAnimationMath.EvaluateSwapPose(0.32f, false);

            Assert.True(sleeved.TiltXDeg > unsleeved.TiltXDeg);
            Assert.True(sleeved.OffsetZ < unsleeved.OffsetZ);
        }

        [Fact]
        public void EvaluateBurnout_SpikesFlashOnlyWhenPoweredAndRampsGetterFog()
        {
            T3TubeBurnoutVisual poweredPeak = T3TubeAnimationMath.EvaluateBurnout(0.035f, true);
            T3TubeBurnoutVisual unpoweredPeak = T3TubeAnimationMath.EvaluateBurnout(0.035f, false);
            Assert.True(poweredPeak.Active);
            Assert.True(poweredPeak.FlashIntensity01 > 0.9f);
            Assert.Equal(0f, unpoweredPeak.FlashIntensity01);
            Assert.Equal(0f, poweredPeak.GetterOpacity01);

            T3TubeBurnoutVisual mid = T3TubeAnimationMath.EvaluateBurnout(0.55f, true);
            Assert.Equal(0f, mid.FlashIntensity01);
            Assert.InRange(mid.GetterOpacity01, 0.35f, 0.70f);

            T3TubeBurnoutVisual end = T3TubeAnimationMath.EvaluateBurnout(T3TubeAnimationMath.BurnoutDurationSec, true);
            Assert.False(end.Active);
            Assert.Equal(1f, end.GetterOpacity01);
        }

        [Fact]
        public void EvaluateShatter_ProducesArcRecoilAndRisingSmoke()
        {
            T3TubeShatterVisual early = T3TubeAnimationMath.EvaluateShatter(0.018f, true);
            Assert.True(early.Active);
            Assert.True(early.ArcFlash01 > 0.9f);
            Assert.NotEqual(0f, early.RecoilY);

            T3TubeShatterVisual cold = T3TubeAnimationMath.EvaluateShatter(0.018f, false);
            Assert.Equal(0f, cold.ArcFlash01);

            T3TubeShatterVisual smokeMid = T3TubeAnimationMath.EvaluateShatter(0.45f, true);
            Assert.Equal(0f, smokeMid.ArcFlash01);
            Assert.True(smokeMid.SmokeAlpha01 > 0.2f);
            Assert.True(smokeMid.SmokeHeightZ > 0.025f);

            T3TubeShatterVisual finished = T3TubeAnimationMath.EvaluateShatter(T3TubeAnimationMath.ShatterDurationSec, true);
            Assert.False(finished.Active);
            Assert.Equal(0f, finished.SmokeAlpha01);
        }

        [Fact]
        public void StepShard_BouncesOffClosedDoorAndShelfFloorThenExpires()
        {
            var shard = new T3ShardState
            {
                Active = true,
                X = 0f,
                Y = -0.07f,
                Z = 0.33f,
                Vx = 0.05f,
                Vy = -0.60f,
                Vz = 0.10f,
                LifetimeSec = 1.5f,
                BaseScale = 1f
            };

            bool bouncedDoor = false;
            bool hitFloor = false;
            for (int i = 0; i < 60; i++)
            {
                T3TubeAnimationMath.StepShard(ref shard, 0.02f, false);
                if (shard.Y >= T3TubeAnimationMath.DoorPlaneY && shard.Vy > 0f)
                    bouncedDoor = true;
                if (shard.Z <= T3TubeAnimationMath.ShelfFloorZ + 0.0005f)
                    hitFloor = true;
            }

            Assert.True(bouncedDoor);
            Assert.True(hitFloor);
            Assert.True(shard.Active);
            Assert.InRange(T3TubeAnimationMath.ComputeShardScale(ref shard), 0.1f, 0.99f);

            for (int i = 0; i < 40; i++)
                T3TubeAnimationMath.StepShard(ref shard, 0.02f, false);
            Assert.False(shard.Active);
            Assert.Equal(0f, T3TubeAnimationMath.ComputeShardScale(ref shard));
        }

        [Fact]
        public void StepShard_OpenDoorAllowsSprayOntoLowerDoorTray()
        {
            var shard = new T3ShardState
            {
                Active = true,
                Y = -0.07f,
                Z = 0.33f,
                Vy = -0.55f,
                Vz = 0.05f,
                LifetimeSec = 1.8f,
                BaseScale = 1f
            };

            for (int i = 0; i < 50; i++)
                T3TubeAnimationMath.StepShard(ref shard, 0.02f, true);

            Assert.True(shard.Y < T3TubeAnimationMath.DoorPlaneY - 0.05f);
            Assert.InRange(shard.Z, T3TubeAnimationMath.OpenDoorFloorZ - 0.0005f, T3TubeAnimationMath.ShelfFloorZ + 0.005f);
        }

        [Fact]
        public void ComputeNewTubeWarmup01_MonotonicallyRisesToOne()
        {
            Assert.Equal(0f, T3TubeAnimationMath.ComputeNewTubeWarmup01(0f));
            float mid = T3TubeAnimationMath.ComputeNewTubeWarmup01(T3TubeAnimationMath.NewTubeWarmupSec * 0.5f);
            Assert.InRange(mid, 0.45f, 0.55f);
            Assert.Equal(1f, T3TubeAnimationMath.ComputeNewTubeWarmup01(T3TubeAnimationMath.NewTubeWarmupSec));
        }
    }
}
