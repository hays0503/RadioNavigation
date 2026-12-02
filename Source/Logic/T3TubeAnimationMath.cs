using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Evaluated local-space pose for a tube during pull-out / empty-socket / insert replacement.
    /// Coordinates are in Chassis_Assembly local space (+X left, -Y forward toward camera, +Z up).
    /// </summary>
    public struct T3TubeSwapPose
    {
        public bool Active;
        public bool Visible;
        public bool ShowNewTube;
        public float OffsetX;
        public float OffsetY;
        public float OffsetZ;
        public float TiltXDeg;
        public float RockYDeg;
        public float Scale01;
    }

    /// <summary>Evaluated transient flash and progressive getter fogging during filament burnout.</summary>
    public struct T3TubeBurnoutVisual
    {
        public bool Active;
        public float FlashIntensity01;
        public float GetterOpacity01;
    }

    /// <summary>Evaluated transient arc flash, recoil shudder, and smoke puff during glass shatter.</summary>
    public struct T3TubeShatterVisual
    {
        public bool Active;
        public float ArcFlash01;
        public float RecoilY;
        public float RecoilZ;
        public float SmokeAlpha01;
        public float SmokeHeightZ;
        public float SmokeScale;
    }

    /// <summary>Kinematic state of a single flying 3D glass shard in Chassis_Assembly local space.</summary>
    public struct T3ShardState
    {
        public bool Active;
        public float X;
        public float Y;
        public float Z;
        public float Vx;
        public float Vy;
        public float Vz;
        public float RotX;
        public float RotY;
        public float RotZ;
        public float SpinX;
        public float SpinY;
        public float SpinZ;
        public float AgeSec;
        public float LifetimeSec;
        public float BaseScale;
    }

    /// <summary>
    /// Pure, Unity-independent animation curves and shard kinematics for T3PLLa38 tube
    /// shatter, filament burnout flash, and pull-out / insert replacement.
    /// </summary>
    public static class T3TubeAnimationMath
    {
        public const float SwapExtractEndSec = 0.52f;
        public const float SwapSwitchVisualSec = 0.62f;
        public const float SwapInsertStartSec = 0.72f;
        public const float SwapSeatClickSec = 1.20f;
        public const float SwapDurationSec = 1.35f;

        public const float BurnoutDurationSec = 0.95f;
        public const float ShatterDurationSec = 2.40f;
        public const float NewTubeWarmupSec = 1.40f;

        public const float ShelfFloorZ = 0.2975f;
        public const float OpenDoorFloorZ = 0.2900f;
        public const float DoorPlaneY = -0.0900f;
        public const float ShardGravityZ = -4.8f;

        public static T3TubeSwapPose EvaluateSwapPose(float elapsedSec, bool isSleeved)
        {
            if (elapsedSec < 0f || elapsedSec >= SwapDurationSec)
                return RestingSwapPose(elapsedSec >= SwapDurationSec);

            if (elapsedSec < SwapExtractEndSec)
                return EvaluateExtractPhase(elapsedSec, isSleeved);

            if (elapsedSec < SwapInsertStartSec)
            {
                return new T3TubeSwapPose
                {
                    Active = true,
                    Visible = false,
                    ShowNewTube = elapsedSec >= SwapSwitchVisualSec,
                    Scale01 = 0f
                };
            }

            return EvaluateInsertPhase(elapsedSec, isSleeved);
        }

        public static T3TubeBurnoutVisual EvaluateBurnout(float elapsedSec, bool wasPowered)
        {
            if (elapsedSec < 0f || elapsedSec >= BurnoutDurationSec)
            {
                return new T3TubeBurnoutVisual
                {
                    Active = false,
                    FlashIntensity01 = 0f,
                    GetterOpacity01 = 1f
                };
            }

            float flash = 0f;
            if (wasPowered && elapsedSec < 0.18f)
            {
                flash = elapsedSec < 0.035f
                    ? elapsedSec / 0.035f
                    : SmoothFadeOut((elapsedSec - 0.035f) / 0.145f);
            }

            float getterT = Clamp01((elapsedSec - 0.12f) / (BurnoutDurationSec - 0.12f));
            return new T3TubeBurnoutVisual
            {
                Active = true,
                FlashIntensity01 = Clamp01(flash),
                GetterOpacity01 = SmoothStep(getterT)
            };
        }

        public static T3TubeShatterVisual EvaluateShatter(float elapsedSec, bool wasPowered)
        {
            if (elapsedSec < 0f || elapsedSec >= ShatterDurationSec)
                return default(T3TubeShatterVisual);

            float arc = 0f;
            if (wasPowered && elapsedSec < 0.14f)
            {
                arc = elapsedSec < 0.018f
                    ? elapsedSec / 0.018f
                    : SmoothFadeOut((elapsedSec - 0.018f) / 0.122f);
            }

            float recoilY = 0f;
            float recoilZ = 0f;
            if (elapsedSec < 0.15f)
            {
                float env = 1f - elapsedSec / 0.15f;
                env *= env;
                recoilY = -0.0018f * env * (float)Math.Sin(elapsedSec * 95f);
                recoilZ = 0.0012f * env * (float)Math.Cos(elapsedSec * 120f);
            }

            float smokeAlpha = 0f;
            float smokeZ = 0.016f;
            float smokeScale = 0.4f;
            if (elapsedSec < 1.10f)
            {
                float st = elapsedSec / 1.10f;
                smokeAlpha = st < 0.12f ? (st / 0.12f) : SmoothFadeOut((st - 0.12f) / 0.88f);
                smokeZ = 0.016f + 0.026f * EaseOutCubic(st);
                smokeScale = 0.45f + 1.15f * EaseOutCubic(st);
            }

            return new T3TubeShatterVisual
            {
                Active = true,
                ArcFlash01 = Clamp01(arc),
                RecoilY = recoilY,
                RecoilZ = recoilZ,
                SmokeAlpha01 = Clamp01(smokeAlpha),
                SmokeHeightZ = smokeZ,
                SmokeScale = smokeScale
            };
        }

        public static float ComputeNewTubeWarmup01(float elapsedSinceSeatSec)
        {
            if (elapsedSinceSeatSec <= 0f)
                return 0f;
            if (elapsedSinceSeatSec >= NewTubeWarmupSec)
                return 1f;
            float t = elapsedSinceSeatSec / NewTubeWarmupSec;
            return t * t * (3f - 2f * t);
        }

        public static float ComputeShardScale(ref T3ShardState shard)
        {
            if (!shard.Active || shard.LifetimeSec <= 0f)
                return 0f;
            float remaining = shard.LifetimeSec - shard.AgeSec;
            if (remaining <= 0f)
                return 0f;
            float fade = remaining < 0.45f ? remaining / 0.45f : 1f;
            return shard.BaseScale * fade;
        }

        public static void StepShard(ref T3ShardState shard, float dt, bool doorOpen)
        {
            if (!shard.Active)
                return;

            float step = dt;
            if (step > 0.05f) step = 0.05f;
            else if (step < 0f) step = 0f;
            shard.AgeSec += step;
            if (shard.AgeSec >= shard.LifetimeSec)
            {
                shard.Active = false;
                return;
            }

            shard.Vz += ShardGravityZ * step;
            shard.X += shard.Vx * step;
            shard.Y += shard.Vy * step;
            shard.Z += shard.Vz * step;
            shard.RotX += shard.SpinX * step;
            shard.RotY += shard.SpinY * step;
            shard.RotZ += shard.SpinZ * step;

            ResolveShardCollisions(ref shard, doorOpen);
        }

        private static void ResolveShardCollisions(ref T3ShardState shard, bool doorOpen)
        {
            if (!doorOpen && shard.Y < DoorPlaneY)
            {
                shard.Y = DoorPlaneY;
                if (shard.Vy < 0f)
                    shard.Vy = -shard.Vy * 0.30f;
                shard.Vx *= 0.72f;
            }

            float floorZ = doorOpen && shard.Y < DoorPlaneY ? OpenDoorFloorZ : ShelfFloorZ;
            if (shard.Z >= floorZ)
                return;

            shard.Z = floorZ;
            if (shard.Vz < -0.08f)
            {
                shard.Vz = -shard.Vz * 0.34f;
                shard.Vx *= 0.62f;
                shard.Vy *= 0.62f;
                shard.SpinX *= 0.55f;
                shard.SpinY *= 0.55f;
                shard.SpinZ *= 0.55f;
            }
            else
            {
                shard.Vz = 0f;
                shard.Vx *= 0.40f;
                shard.Vy *= 0.40f;
                shard.SpinX *= 0.25f;
                shard.SpinY *= 0.25f;
                shard.SpinZ *= 0.25f;
            }
        }

        private static T3TubeSwapPose RestingSwapPose(bool showNew)
        {
            return new T3TubeSwapPose
            {
                Active = false,
                Visible = true,
                ShowNewTube = showNew,
                Scale01 = 1f
            };
        }

        private static T3TubeSwapPose EvaluateExtractPhase(float elapsedSec, bool isSleeved)
        {
            const float unseatEnd = 0.14f;
            if (elapsedSec < unseatEnd)
            {
                float u = elapsedSec / unseatEnd;
                return new T3TubeSwapPose
                {
                    Active = true,
                    Visible = true,
                    ShowNewTube = false,
                    OffsetZ = (isSleeved ? 0.0028f : 0.0050f) * SmoothStep(u),
                    OffsetY = (isSleeved ? -0.0055f : -0.0020f) * SmoothStep(u),
                    TiltXDeg = (isSleeved ? 7f : 2.0f) * SmoothStep(u),
                    RockYDeg = 3.8f * (float)Math.Sin(u * Math.PI * 2.0),
                    Scale01 = 1f
                };
            }

            float p = (elapsedSec - unseatEnd) / (SwapExtractEndSec - unseatEnd);
            float ease = p * p;
            float fade = elapsedSec > 0.43f ? Clamp01((SwapExtractEndSec - elapsedSec) / 0.09f) : 1f;
            return new T3TubeSwapPose
            {
                Active = true,
                Visible = true,
                ShowNewTube = false,
                OffsetY = (isSleeved ? -0.0065f : -0.0020f) - (isSleeved ? 0.046f : 0.038f) * ease,
                OffsetZ = isSleeved
                    ? 0.0028f - 0.003f * ease
                    : 0.0050f + 0.030f * ease,
                TiltXDeg = isSleeved ? 8f + 16f * ease : 2.0f + 8f * ease,
                RockYDeg = 0f,
                Scale01 = fade
            };
        }

        private static T3TubeSwapPose EvaluateInsertPhase(float elapsedSec, bool isSleeved)
        {
            if (elapsedSec < SwapSeatClickSec)
            {
                float p = (elapsedSec - SwapInsertStartSec) / (SwapSeatClickSec - SwapInsertStartSec);
                float remain = 1f - EaseOutCubic(p);
                float appear = elapsedSec < 0.81f ? Clamp01((elapsedSec - SwapInsertStartSec) / 0.09f) : 1f;
                return new T3TubeSwapPose
                {
                    Active = true,
                    Visible = true,
                    ShowNewTube = true,
                    OffsetY = -(isSleeved ? 0.048f : 0.036f) * remain,
                    OffsetZ = (isSleeved ? 0.003f : 0.032f) * remain,
                    TiltXDeg = (isSleeved ? 18f : 8f) * remain,
                    RockYDeg = 1.8f * (float)Math.Sin(p * Math.PI * 2.0) * remain,
                    Scale01 = appear
                };
            }

            float settle = (elapsedSec - SwapSeatClickSec) / (SwapDurationSec - SwapSeatClickSec);
            float dip = (float)Math.Sin(settle * Math.PI) * (1f - settle);
            return new T3TubeSwapPose
            {
                Active = true,
                Visible = true,
                ShowNewTube = true,
                OffsetZ = -0.0012f * dip,
                RockYDeg = 1.2f * (float)Math.Sin(settle * Math.PI * 2.0) * (1f - settle),
                Scale01 = 1f
            };
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float SmoothStep(float t)
        {
            float c = Clamp01(t);
            return c * c * (3f - 2f * c);
        }

        private static float EaseOutCubic(float t)
        {
            float inv = 1f - Clamp01(t);
            return 1f - inv * inv * inv;
        }

        private static float SmoothFadeOut(float t)
        {
            float inv = 1f - Clamp01(t);
            return inv * inv;
        }
    }
}
