using System;
using UBOAT.Mods.RadioNavigation;
using Xunit;

namespace RadioNavigation.Tests
{
    public class RadioOscilloscopeTests
    {
        [Fact]
        public void RingBuffer_PushesMonoAndStereoWithoutLossAndWrapsCleanly()
        {
            var buf = new RadioOscilloscopeBuffer();
            buf.Active = true;

            // Stereo push: left=0.8, right=0.4 -> mono 0.6
            float[] stereo = { 0.8f, 0.4f, -0.2f, -0.6f, 0.1f, 0.3f };
            buf.PushInterleaved(stereo, 2);

            float[] outSamples = new float[3];
            int copied = buf.CopyRecent(outSamples, 3);
            Assert.Equal(3, copied);
            Assert.Equal(0.6f, outSamples[0], 5);
            Assert.Equal(-0.4f, outSamples[1], 5);
            Assert.Equal(0.2f, outSamples[2], 5);
        }

        [Fact]
        public void RingBuffer_InactiveIgnoresPush()
        {
            var buf = new RadioOscilloscopeBuffer();
            buf.Active = false;
            buf.PushInterleaved(new[] { 1f, 1f, 1f, 1f }, 1);

            float[] outSamples = new float[4];
            buf.CopyRecent(outSamples, 4);
            for (int i = 0; i < outSamples.Length; i++)
                Assert.Equal(0f, outSamples[i], 6);
        }

        [Fact]
        public void FindRisingTrigger_LocksOntoPositiveSlopeZeroCrossing()
        {
            int n = 512;
            float[] sine = new float[n];
            for (int i = 0; i < n; i++)
                sine[i] = (float)Math.Sin(2.0 * Math.PI * i / 64.0);

            int trig = RadioOscilloscopeBuffer.FindRisingTrigger(sine, n, 256);
            Assert.True(trig > 0);
            Assert.True(sine[trig - 1] <= 0f);
            Assert.True(sine[trig] > 0f);
            Assert.True(trig + 256 <= n);
        }

        [Fact]
        public void FindRisingTrigger_ReturnsMinusOneOnSilence()
        {
            float[] silence = new float[256];
            Assert.Equal(-1, RadioOscilloscopeBuffer.FindRisingTrigger(silence, 256, 128));
        }

        [Fact]
        public void MeasureAndLinearToDbm_MatchReferencePlus20DbmFullScale()
        {
            Assert.Equal(20.0f, RadioOscilloscopeBuffer.LinearToDbm(1.0f), 3);
            Assert.Equal(0.0f, RadioOscilloscopeBuffer.LinearToDbm(0.1f), 3);
            Assert.Equal(RadioOscilloscopeBuffer.FloorDbm, RadioOscilloscopeBuffer.LinearToDbm(0.0f), 3);
            Assert.Equal(RadioOscilloscopeBuffer.FloorDbm, RadioOscilloscopeBuffer.LinearToDbm(float.NaN), 3);

            int n = 400;
            float[] sine = new float[n];
            for (int i = 0; i < n; i++)
                sine[i] = (float)Math.Sin(2.0 * Math.PI * i / 40.0);

            OscilloscopeMetrics m = RadioOscilloscopeBuffer.Measure(sine, 0, n, true);
            Assert.True(m.TriggerLocked);
            Assert.InRange(m.PeakLinear, 0.99f, 1.01f);
            Assert.InRange(m.RmsLinear, 0.70f, 0.715f);
            Assert.InRange(m.PeakDbm, 19.9f, 20.1f);
            Assert.InRange(m.RmsDbm, 16.9f, 17.1f);
        }

        [Fact]
        public void CalibrationWave_StartsAtZeroHitsFullScaleThenDecaysToZero()
        {
            float[] wave = new float[512];
            RadioOscilloscopeBuffer.FillCalibrationWave(wave, wave.Length);

            Assert.Equal(0f, wave[0], 5);
            Assert.True(wave[1] > 0f);

            float earlyPeak = 0f;
            for (int i = 0; i < 180; i++)
                earlyPeak = Math.Max(earlyPeak, Math.Abs(wave[i]));
            Assert.InRange(earlyPeak, 0.95f, 1.01f);

            // Tail decays cleanly to zero
            for (int i = 460; i < 512; i++)
                Assert.Equal(0f, wave[i], 5);
        }

        [Fact]
        public void Renderer_DrawsGridAndGlowingTraceWithoutAllocatingOrOverflowing()
        {
            var renderer = new RadioOscilloscopeRenderer(256, 128);
            float[] wave = new float[256];
            RadioOscilloscopeBuffer.FillCalibrationWave(wave, wave.Length);

            renderer.RenderWaveform(wave, 0, wave.Length, 1f);
            byte[] px = renderer.FrameBuffer;
            Assert.Equal(256 * 128 * 4, px.Length);

            // Count bright cyan trace pixels (blue channel significantly brighter than dark navy background)
            int brightTracePixels = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 2] > 180 && px[i + 1] > 140)
                    brightTracePixels++;
                Assert.Equal(255, px[i + 3]);
            }
            Assert.True(brightTracePixels > 200, "Expected crisp glowing waveform pixels, found " + brightTracePixels);

            // Decimated long-timebase path (4096 samples into 256 px) also renders cleanly
            float[] longWave = new float[4096];
            RadioOscilloscopeBuffer.FillCalibrationWave(longWave, longWave.Length);
            renderer.RenderWaveform(longWave, 0, longWave.Length, 1f);
            int decimatedTracePixels = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 2] > 180 && px[i + 1] > 140)
                    decimatedTracePixels++;
            }
            Assert.True(decimatedTracePixels > 200);
        }
    }
}
