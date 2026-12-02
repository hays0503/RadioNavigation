using System;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum T3MechanicalSoundKind
    {
        None = 0,
        Toggle = 1,
        RotaryDetent = 2,
        MetalLatch = 3,
        BindingPost = 4,
        TubeBurnout = 5,
        TubeShatter = 6
    }

    /// <summary>
    /// Procedural synthesis of short mechanical switch, rotary detent, latch, binding-post,
    /// and filament-burnout transients for the T3PLLa38 receiver. Pure C# 7.0, offline-testable.
    /// </summary>
    internal static class T3PLLa38AudioFxMath
    {
        internal const int DefaultSampleRate = 44100;
        internal const int MinSampleRate = 22050;
        internal const int MaxSampleRate = 96000;

        internal const float ToggleDurationSec = 0.045f;
        internal const float RotaryDetentDurationSec = 0.055f;
        internal const float MetalLatchDurationSec = 0.090f;
        internal const float BindingPostDurationSec = 0.035f;
        internal const float TubeBurnoutDurationSec = 0.240f;
        internal const float TubeShatterDurationSec = 0.280f;

        private const float TwoPi = 6.2831853f;

        internal static T3MechanicalSoundKind ResolveSoundKind(T3ControlKind kind)
        {
            if (kind == T3ControlKind.PowerSwitch
                || kind == T3ControlKind.RundEmpfang
                || kind == T3ControlKind.SeitePeilen)
                return T3MechanicalSoundKind.Toggle;

            if (kind == T3ControlKind.BandSelector
                || kind == T3ControlKind.BattRohrenSwitch)
                return T3MechanicalSoundKind.RotaryDetent;

            if (kind == T3ControlKind.DoorTubes
                || kind == T3ControlKind.CoverTopAntenna
                || kind == T3ControlKind.CapBattery
                || kind == T3ControlKind.LidFront)
                return T3MechanicalSoundKind.MetalLatch;

            if (kind == T3ControlKind.GroundPost)
                return T3MechanicalSoundKind.BindingPost;

            return T3MechanicalSoundKind.None;
        }

        internal static float GetDurationSeconds(T3MechanicalSoundKind kind)
        {
            if (kind == T3MechanicalSoundKind.Toggle) return ToggleDurationSec;
            if (kind == T3MechanicalSoundKind.RotaryDetent) return RotaryDetentDurationSec;
            if (kind == T3MechanicalSoundKind.MetalLatch) return MetalLatchDurationSec;
            if (kind == T3MechanicalSoundKind.BindingPost) return BindingPostDurationSec;
            if (kind == T3MechanicalSoundKind.TubeBurnout) return TubeBurnoutDurationSec;
            if (kind == T3MechanicalSoundKind.TubeShatter) return TubeShatterDurationSec;
            return 0f;
        }

        internal static float GetPlaybackVolume(T3MechanicalSoundKind kind)
        {
            if (kind == T3MechanicalSoundKind.Toggle) return 0.42f;
            if (kind == T3MechanicalSoundKind.RotaryDetent) return 0.48f;
            if (kind == T3MechanicalSoundKind.MetalLatch) return 0.46f;
            if (kind == T3MechanicalSoundKind.BindingPost) return 0.38f;
            if (kind == T3MechanicalSoundKind.TubeBurnout) return 0.58f;
            if (kind == T3MechanicalSoundKind.TubeShatter) return 0.62f;
            return 0f;
        }

        internal static int ClampSampleRate(int sampleRate)
        {
            if (sampleRate <= 0)
                return DefaultSampleRate;
            if (sampleRate < MinSampleRate)
                return MinSampleRate;
            if (sampleRate > MaxSampleRate)
                return MaxSampleRate;
            return sampleRate;
        }

        internal static float[] BuildSamples(T3MechanicalSoundKind kind, int sampleRate)
        {
            float duration = GetDurationSeconds(kind);
            if (duration <= 0f)
                return new float[0];

            int sr = ClampSampleRate(sampleRate);
            int count = Math.Max(1, (int)Math.Round(duration * sr));
            float[] samples = new float[count];

            if (kind == T3MechanicalSoundKind.Toggle)
            {
                SynthesizeToggle(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.85f);
            }
            else if (kind == T3MechanicalSoundKind.RotaryDetent)
            {
                SynthesizeRotaryDetent(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.88f);
            }
            else if (kind == T3MechanicalSoundKind.MetalLatch)
            {
                SynthesizeMetalLatch(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.90f);
            }
            else if (kind == T3MechanicalSoundKind.BindingPost)
            {
                SynthesizeBindingPost(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.80f);
            }
            else if (kind == T3MechanicalSoundKind.TubeBurnout)
            {
                SynthesizeTubeBurnout(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.92f);
            }
            else if (kind == T3MechanicalSoundKind.TubeShatter)
            {
                SynthesizeTubeShatter(samples, sr);
                NormalizeAndFadeTail(samples, sr, 0.92f);
            }

            return samples;
        }

        private static void SynthesizeToggle(float[] samples, int sr)
        {
            uint rng = 0x51A7E101u;
            float prevNoise = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float raw = NextNoise(ref rng);
                float hpNoise = raw - prevNoise * 0.7f;
                prevNoise = raw;

                float snap = (0.75f * (float)Math.Sin(TwoPi * 2450f * t)
                    + 0.45f * (float)Math.Sin(TwoPi * 4100f * t))
                    * (float)Math.Exp(-t / 0.009f);
                float noiseBurst = 0.55f * hpNoise * (float)Math.Exp(-t / 0.0035f);

                float bounce = 0f;
                if (t >= 0.011f)
                {
                    float tb = t - 0.011f;
                    bounce = (0.48f * (float)Math.Sin(TwoPi * 1750f * tb) * (float)Math.Exp(-tb / 0.010f))
                        + (0.35f * (float)Math.Sin(TwoPi * 420f * tb) * (float)Math.Exp(-tb / 0.012f));
                }

                samples[i] = snap + noiseBurst + bounce;
            }
        }

        private static void SynthesizeRotaryDetent(float[] samples, int sr)
        {
            uint rng = 0x7A29C311u;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float body = (0.85f * (float)Math.Sin(TwoPi * 310f * t)
                    + 0.55f * (float)Math.Sin(TwoPi * 680f * t))
                    * (float)Math.Exp(-t / 0.018f);
                float grit = 0.35f * NextNoise(ref rng) * (float)Math.Exp(-t / 0.004f);

                float detent = 0f;
                if (t >= 0.009f)
                {
                    float td = t - 0.009f;
                    detent = (0.65f * (float)Math.Sin(TwoPi * 1620f * td)
                        + 0.35f * (float)Math.Sin(TwoPi * 2950f * td))
                        * (float)Math.Exp(-td / 0.013f);
                }

                samples[i] = body + grit + detent;
            }
        }

        private static void SynthesizeMetalLatch(float[] samples, int sr)
        {
            uint rng = 0x3D91B807u;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float strike = 0.70f * (float)Math.Sin(TwoPi * 520f * t) * (float)Math.Exp(-t / 0.028f)
                    + 0.55f * (float)Math.Sin(TwoPi * 1180f * t) * (float)Math.Exp(-t / 0.022f)
                    + 0.35f * (float)Math.Sin(TwoPi * 2310f * t) * (float)Math.Exp(-t / 0.014f);
                float clangNoise = 0.45f * NextNoise(ref rng) * (float)Math.Exp(-t / 0.007f);

                float settle = 0f;
                if (t >= 0.024f)
                {
                    float ts = t - 0.024f;
                    settle = 0.42f * (0.60f * (float)Math.Sin(TwoPi * 890f * ts)
                        + 0.40f * (float)Math.Sin(TwoPi * 1840f * ts))
                        * (float)Math.Exp(-ts / 0.022f);
                }

                samples[i] = strike + clangNoise + settle;
            }
        }

        private static void SynthesizeBindingPost(float[] samples, int sr)
        {
            uint rng = 0x91C4F20Du;
            float prev = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float raw = NextNoise(ref rng);
                float tick = raw - prev * 0.65f;
                prev = raw;

                float snap = (0.72f * (float)Math.Sin(TwoPi * 1950f * t)
                    + 0.42f * (float)Math.Sin(TwoPi * 3600f * t))
                    * (float)Math.Exp(-t / 0.007f);
                float res = 0.38f * (float)Math.Sin(TwoPi * 980f * t) * (float)Math.Exp(-t / 0.010f);
                float friction = 0.48f * tick * (float)Math.Exp(-t / 0.004f);

                samples[i] = snap + res + friction;
            }
        }

        private static void SynthesizeTubeBurnout(float[] samples, int sr)
        {
            uint rng = 0xB4127F55u;
            float prev = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float raw = NextNoise(ref rng);
                float arcNoise = raw - prev * 0.78f;
                prev = raw;

                // Initial tungsten arc flash + pop when the filament parts.
                float arc = 0.85f * arcNoise * (float)Math.Exp(-t / 0.0065f);
                float sweepFreq = 3400f - 1800f * Math.Min(1f, t / 0.018f);
                float pop = 0.52f * (float)Math.Sin(TwoPi * sweepFreq * t) * (float)Math.Exp(-t / 0.008f);

                // Post-rupture glass bulb / electrode mount ring ("tink-ping").
                float ring = 0f;
                if (t >= 0.004f)
                {
                    float tr = t - 0.004f;
                    ring = (0.34f * (float)Math.Sin(TwoPi * 2880f * tr) * (float)Math.Exp(-tr / 0.058f))
                        + (0.22f * (float)Math.Sin(TwoPi * 4750f * tr) * (float)Math.Exp(-tr / 0.036f))
                        + (0.18f * (float)Math.Sin(TwoPi * 740f * tr) * (float)Math.Exp(-tr / 0.024f));
                }

                samples[i] = arc + pop + ring;
            }
        }

        private static void SynthesizeTubeShatter(float[] samples, int sr)
        {
            uint rng = 0xC6B3D91Fu;
            float prev = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / sr;
                float raw = NextNoise(ref rng);
                float hpNoise = raw - prev * 0.88f;
                prev = raw;

                // Cracking glass: sharp high-passed burst only for the first ~22 ms.
                float crackle = t <= 0.022f ? 0.95f * hpNoise * (float)Math.Exp(-t / 0.0038f) : 0f;

                // Inharmonic shard resonances of breaking tube glass (not the 2.8 kHz mount ring).
                float resonances =
                    (0.50f * (float)Math.Sin(TwoPi * 3900f * t) * (float)Math.Exp(-t / 0.019f))
                    + (0.40f * (float)Math.Sin(TwoPi * 5420f * t) * (float)Math.Exp(-t / 0.014f))
                    + (0.32f * (float)Math.Sin(TwoPi * 7150f * t) * (float)Math.Exp(-t / 0.010f));

                float shards = ShardTinkle(t, 0.045f) + ShardTinkle(t, 0.105f);

                samples[i] = crackle + resonances + shards;
            }
        }

        private static float ShardTinkle(float t, float startSec)
        {
            if (t < startSec)
                return 0f;

            float ts = t - startSec;
            return (0.55f * (float)Math.Sin(TwoPi * 4680f * ts) * (float)Math.Exp(-ts / 0.012f))
                + (0.36f * (float)Math.Sin(TwoPi * 6310f * ts) * (float)Math.Exp(-ts / 0.008f))
                + (0.28f * (float)Math.Sin(TwoPi * 2870f * ts) * (float)Math.Exp(-ts / 0.016f));
        }

        private static float NextNoise(ref uint state)
        {
            state = state * 1664525u + 1013904223u;
            return ((state >> 9) & 0xFFFFu) / 32767.5f - 1.0f;
        }

        private static void NormalizeAndFadeTail(float[] samples, int sr, float targetPeak)
        {
            int len = samples.Length;
            int fadeCount = Math.Min(len, Math.Max(4, (int)Math.Round(0.003f * sr)));
            int fadeStart = len - fadeCount;
            if (fadeCount > 1)
            {
                for (int i = fadeStart; i < len; i++)
                {
                    float remain = (float)(len - 1 - i) / (fadeCount - 1);
                    samples[i] *= remain;
                }
            }
            else if (len > 0)
            {
                samples[len - 1] = 0f;
            }

            float maxAbs = 0f;
            for (int i = 0; i < len; i++)
            {
                float abs = Math.Abs(samples[i]);
                if (abs > maxAbs)
                    maxAbs = abs;
            }

            if (maxAbs <= 1e-6f)
                return;

            float scale = Math.Min(1.0f, targetPeak) / maxAbs;
            for (int i = 0; i < len; i++)
                samples[i] *= scale;
        }
    }
}
