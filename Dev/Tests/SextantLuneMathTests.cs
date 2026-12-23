using System;
using System.Collections.Generic;
using System.Linq;
using UBOAT.Mods.RadioNavigation;
using Xunit;

namespace Tests
{
    /// <summary>
    /// The eye's shadow in the ocular: the side it stands on, how it comes and
    /// goes on a sharp turn, and how its edge looks. The turns run through
    /// SextantAimRate, as in the game: a pose per frame, the rate from two poses.
    /// </summary>
    public class SextantLuneMathTests
    {
        private const double FlickSeconds = 0.13;

        /// <summary>Radius of the ocular in pixels, a 1080p screen.</summary>
        private const double RadiusPixels = 475d;

        private struct Sample
        {
            public double Time;
            public SextantLuneOffset Offset;
        }

        /// <summary>Yaw of a turn to the right with a bell-shaped (sin^2) rate that
        /// starts at t = 0.</summary>
        private static double BellYaw(double t, double degrees, double seconds)
        {
            double part = Math.Max(0d, Math.Min(1d, t / seconds));
            return degrees * (part - Math.Sin(2d * Math.PI * part) / (2d * Math.PI));
        }

        /// <summary>The shadow from 0.1 s before the turn to two seconds after it.</summary>
        private static List<Sample> Turn(double degrees, double seconds, double fps)
        {
            var samples = new List<Sample>();
            SextantAimRate.State aim = SextantAimRate.Reset();
            SextantLuneState eye = default(SextantLuneState);
            for (double t = -0.1; t < seconds + 2d; t += 1d / fps)
            {
                SextantAimRateSample rate;
                aim = SextantAimRate.Advance(aim, 90d + BellYaw(t, degrees, seconds), 0d, 1d / fps, out rate);
                eye = SextantLuneMath.Step(eye, rate.Yaw, rate.Pitch, 1d / fps);
                samples.Add(new Sample { Time = t, Offset = SextantLuneMath.Offset(eye) });
            }
            return samples;
        }

        private static List<Sample> Flick(double fps)
        {
            return Turn(20d, FlickSeconds, fps);
        }

        private static SextantLuneOffset Steady(double yawRate, double pitchRate)
        {
            return SextantLuneMath.Offset(SextantLuneMath.Step(
                default(SextantLuneState), yawRate, pitchRate, 10d));
        }

        private static double ShadeAt(double x, double y, SextantLuneOffset offset)
        {
            double dx = x - offset.X;
            double dy = y - offset.Y;
            return SextantLuneMath.Shade(Math.Sqrt(dx * dx + dy * dy));
        }

        /// <summary>Part of the brightness on the screen that the shadow takes.
        /// The opacity works on linear light.</summary>
        private static double Darkening(double shade)
        {
            return 1d - Math.Pow(1d - shade, 1d / 2.2);
        }

        [Fact]
        public void OffsetTextUsesInvariantCulture()
        {
            var original = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("(0.1250,-0.2500)", new SextantLuneOffset(0.125, -0.25).ToString());
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = original;
            }
        }

        [Fact]
        public void AStillViewHasNoShadow()
        {
            SextantLuneState eye = default(SextantLuneState);
            for (int i = 0; i < 1000; i++)
                eye = SextantLuneMath.Step(eye, 0d, 0d, 1d / 60d);
            Assert.Equal(default(SextantLuneState), eye);
            Assert.Equal(0d, SextantLuneMath.Offset(eye).Magnitude);
        }

        [Fact]
        public void TheRestingPictureIsUntouchedInsideFourFifths()
        {
            for (double r = 0d; r <= 0.805; r += 0.005)
                Assert.Equal(0d, SextantLuneMath.Shade(r));
        }

        [Theory]
        // Unity's pitch grows downwards.
        [InlineData(-40d, 0d, 1d, 0d)]   // left  -> crescent on the right
        [InlineData(40d, 0d, -1d, 0d)]   // right -> on the left
        [InlineData(0d, -40d, 0d, -1d)]  // up    -> at the bottom
        [InlineData(0d, 40d, 0d, 1d)]    // down  -> at the top
        public void TheCrescentStandsOppositeToTheTurn(double yawRate, double pitchRate,
            double sideX, double sideY)
        {
            SextantLuneOffset offset = Steady(yawRate, pitchRate);

            Assert.True(ShadeAt(0.85 * sideX, 0.85 * sideY, offset) > 0.8,
                "no shadow opposite to the turn: " + offset);
            Assert.Equal(0d, ShadeAt(-0.85 * sideX, -0.85 * sideY, offset));
            Assert.Equal(0d, sideX == 0d ? offset.X : offset.Y);
        }

        [Fact]
        public void ADiagonalTurnKeepsItsDirectionAtEverySpeed()
        {
            foreach (double speed in new[] { 0.5, 5d, 50d, 500d })
            {
                SextantLuneState eye = default(SextantLuneState);
                for (int i = 0; i < 90; i++)
                {
                    // Right and up, 3 to 4. The turn stops after half of the time.
                    double rate = i < 45 ? speed : 0d;
                    eye = SextantLuneMath.Step(eye, 0.6 * rate, -0.8 * rate, 1d / 60d);
                    SextantLuneOffset offset = SextantLuneMath.Offset(eye);
                    Assert.Equal(0d, offset.X * 0.8 - offset.Y * 0.6, 12);
                    if (i == 44)
                        Assert.True(offset.X > 0d && offset.Y > 0d, "wrong side: " + offset);
                }
            }
        }

        [Fact]
        public void TheOffsetGrowsWithTheSpeedAndStaysBelowTheTravel()
        {
            double previous = 0d;
            for (double rate = 1d; rate <= SextantAimRate.RejectRateDegPerSec; rate *= 1.5)
            {
                double offset = Steady(rate, 0d).X;
                Assert.True(offset > previous && offset < SextantLuneMath.TravelUnits,
                    "at " + rate + " deg/s: " + offset);
                previous = offset;
            }
            Assert.Equal(0.5 * SextantLuneMath.TravelUnits,
                Steady(SextantLuneMath.HalfRateDegPerSec, 0d).X, 9);
        }

        [Theory]
        [InlineData(30d)]
        [InlineData(60d)]
        [InlineData(144d)]
        public void ASharpFlickShowsTheCrescentAtOnce(double fps)
        {
            // 20 degrees in 0.13 s. The rim covers the picture from 0.90 on.
            double reached = Flick(fps).Where(s => s.Time <= 0.18).Max(s => s.Offset.X);
            Assert.True(reached >= 0.25, "only " + reached + " after 0.18 s");
            Assert.True(ShadeAt(-0.80, 0d, new SextantLuneOffset(reached, 0d)) > 0.8,
                "the crescent must stand inside the picture");
        }

        [Theory]
        [InlineData(30d)]
        [InlineData(60d)]
        [InlineData(144d)]
        public void TheShadowNeverFreezesAfterTheStop(double fps)
        {
            List<Sample> flick = Flick(fps);
            int moving = 0;
            for (int i = flick.FindIndex(s => s.Time > FlickSeconds) + 1;
                Math.Abs(flick[i].Offset.X) >= 0.05; i++)
            {
                double move = Math.Abs(flick[i].Offset.X - flick[i - 1].Offset.X);
                Assert.True(move > 1e-5, "stands still " + (flick[i].Time - FlickSeconds)
                    + " s after the stop");
                moving++;
            }
            Assert.True(moving >= 0.1 * fps, "the shadow was gone after " + moving + " frames");
        }

        [Theory]
        [InlineData(20d, 0.13)]
        [InlineData(40d, 0.30)]
        public void TheShadowSwingsBackOnceAndIsGone(double degrees, double seconds)
        {
            List<Sample> after = Turn(degrees, seconds, 60d).Where(s => s.Time > seconds).ToList();

            double counterSwing = -after.Min(s => s.Offset.X);
            Assert.InRange(counterSwing, 0.02, 0.12);
            Assert.True(after.Where(s => s.Time > seconds + 0.6).All(s => s.Offset.Magnitude < 0.05),
                "the shadow must be gone 0.6 s after the stop");
            Assert.True(after.Last().Offset.Magnitude < 1e-4, "the eye must come to rest");
        }

        [Fact]
        public void TheFrameRateDoesNotChangeTheShadow()
        {
            foreach (double seconds in new[] { FlickSeconds, 0.3 })
            {
                double[] peaks = new[] { 30d, 60d, 144d }
                    .Select(fps => Turn(20d, seconds, fps).Max(s => s.Offset.X)).ToArray();
                Assert.True(peaks.Max() / peaks.Min() < 1.03, string.Join(" ", peaks));
            }

            // One long step is as good as many short ones.
            SextantLuneState whole = SextantLuneMath.Step(default(SextantLuneState), 80d, -30d, 0.2);
            SextantLuneState parts = default(SextantLuneState);
            for (int i = 0; i < 200; i++)
                parts = SextantLuneMath.Step(parts, 80d, -30d, 0.001);
            Assert.Equal(whole.RateX, parts.RateX, 6);
            Assert.Equal(whole.RateY, parts.RateY, 6);
            Assert.Equal(whole.SlopeX, parts.SlopeX, 6);
            Assert.Equal(whole.SlopeY, parts.SlopeY, 6);
        }

        [Fact]
        public void AnUnsteadyHandDoesNotShakeTheShadow()
        {
            // 60 deg/s at 60 fps, 40 % noise in every frame, 3 deg/s across.
            var random = new Random(1);
            SextantLuneState eye = default(SextantLuneState);
            SextantLuneOffset last = default(SextantLuneOffset);
            double sum = 0d;
            const int warmUp = 120;
            const int frames = 3000;
            for (int i = 0; i < warmUp + frames; i++)
            {
                double yaw = 60d * Math.Max(0d, 1d + 0.4 * Gauss(random));
                eye = SextantLuneMath.Step(eye, yaw, 3d * Gauss(random), 1d / 60d);
                SextantLuneOffset offset = SextantLuneMath.Offset(eye);
                if (i >= warmUp)
                    sum += Math.Pow(offset.X - last.X, 2d) + Math.Pow(offset.Y - last.Y, 2d);
                last = offset;
            }
            double pixels = Math.Sqrt(sum / frames) * RadiusPixels;
            Assert.True(pixels < 1.5, pixels + " pixels rms per frame");
        }

        private static double Gauss(Random random)
        {
            return Math.Sqrt(-2d * Math.Log(1d - random.NextDouble()))
                * Math.Cos(2d * Math.PI * random.NextDouble());
        }

        [Fact]
        public void TrackingAStarLeavesThePictureBright()
        {
            SextantLuneOffset offset = Steady(2d, 0d);
            Assert.True(offset.X > 0d, "there is no dead zone");
            Assert.True(Darkening(ShadeAt(-0.80, 0d, offset)) < 0.03);
        }

        [Fact]
        public void TheEdgeIsSoftAndEndsInFullBlack()
        {
            Assert.Equal(0d, SextantLuneMath.Shade(SextantLuneMath.ClearUnits));
            Assert.Equal(1d, SextantLuneMath.Shade(SextantLuneMath.DarkUnits));
            Assert.Equal(1d, SextantLuneMath.Shade(2d));

            double previous = 0d;
            for (int i = 0; i <= 1500; i++)
            {
                double shade = SextantLuneMath.Shade(i / 1000d);
                Assert.InRange(shade, previous, 1d);
                // Between two pixels the opacity changes by less than 2 %.
                Assert.True(shade - previous < 0.02 * RadiusPixels / 1000d, "hard edge at " + i);
                previous = shade;
            }
        }

        [Fact]
        public void TheShiftedQuadStillCoversTheOcular()
        {
            Assert.True(SextantLuneMath.QuadHalfSideUnits - SextantLuneMath.TravelUnits > 1d);
            // Its own edge is black, so the texture ends in what it repeats.
            Assert.Equal(1d, SextantLuneMath.Shade(SextantLuneMath.QuadHalfSideUnits));
        }

        [Theory]
        [InlineData(0d)]
        [InlineData(-0.02)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void ABadTimeStepChangesNothing(double dt)
        {
            SextantLuneState eye = SextantLuneMath.Step(default(SextantLuneState), 80d, 20d, 0.05);
            Assert.Equal(eye, SextantLuneMath.Step(eye, 80d, 20d, dt));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void ABadRateCountsAsNoTurn(double bad)
        {
            SextantLuneState eye = SextantLuneMath.Step(default(SextantLuneState), 80d, 20d, 0.05);
            Assert.Equal(SextantLuneMath.Step(eye, 0d, 20d, 0.05), SextantLuneMath.Step(eye, bad, 20d, 0.05));
            Assert.Equal(SextantLuneMath.Step(eye, 80d, 0d, 0.05), SextantLuneMath.Step(eye, 80d, bad, 0.05));
        }

        [Theory]
        [InlineData(-5, 0d)]
        [InlineData(0, 0d)]
        [InlineData(50, 0.5)]
        [InlineData(100, 1d)]
        [InlineData(250, 1d)]
        public void TheProbeHoldsAPartOfTheTravelToTheRight(int percent, double part)
        {
            SextantLuneOffset offset = SextantLuneMath.ProbeOffset(percent);
            Assert.Equal(part * SextantLuneMath.TravelUnits, offset.X, 12);
            Assert.Equal(0d, offset.Y);
        }
    }
}
