using System;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Centre of the clear field, measured from the centre of the ocular in
    /// aperture radii (1 = the rim). X grows to the right, Y upwards.
    /// </summary>
    public struct SextantLuneOffset
    {
        public double X;
        public double Y;

        public SextantLuneOffset(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double Magnitude
        {
            get { return Math.Sqrt(X * X + Y * Y); }
        }

        public override string ToString()
        {
            return "(" + X.ToString("F4", CultureInfo.InvariantCulture)
                + "," + Y.ToString("F4", CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>
    /// The turn rate as the lagging eye has it, in deg/s (right and up are
    /// positive), and its change per second. The default value is an eye at rest.
    /// </summary>
    public struct SextantLuneState
    {
        public double RateX;
        public double RateY;
        public double SlopeX;
        public double SlopeY;
    }

    /// <summary>
    /// The shadow at the rim when the observer swings the sextant ("lune in the
    /// ocular"). The eye lags behind the instrument: the turn rate of the view
    /// goes through one damped second-order lag, and the lagged rate moves the
    /// clear field the way the observer turns. So the crescent stands on the
    /// opposite side: a turn to the left shades the right rim, a turn upwards the
    /// lower one. A view that stands still has no shadow.
    /// Lengths are in aperture radii. No Unity here, the tests run this offline.
    /// </summary>
    public static class SextantLuneMath
    {
        /// <summary>PlayerPrefs: 0 switches the shadow off, any other value on.</summary>
        public const string StrengthPrefsKey = "RadioNav.LuneStrength";

        /// <summary>
        /// PlayerPrefs: 1 to 100 holds the clear field at this percentage of the
        /// travel to the right, for pictures of a paused game. 0 follows the view.
        /// </summary>
        public const string ProbePrefsKey = "RadioNav.LuneProbe";

        /// <summary>Natural frequency of the lag, per second.</summary>
        public const double LagPerSecond = 12d;

        /// <summary>Damping of the lag. Below 1, so that a hard stop ends in one
        /// small swing to the other side.</summary>
        public const double LagDamping = 0.65;

        /// <summary>Offset that an endlessly fast turn would reach.</summary>
        public const double TravelUnits = 0.36;

        /// <summary>Lagged rate that gives half of the travel, deg/s.</summary>
        public const double HalfRateDegPerSec = 30d;

        /// <summary>The field is clear up to this distance from its centre...</summary>
        public const double ClearUnits = 0.83;

        /// <summary>...and black from this one on.</summary>
        public const double DarkUnits = 1.07;

        /// <summary>
        /// Half side of the quad that carries the shadow. It exceeds the rim by
        /// more than the travel, so the shifted quad still covers the ocular.
        /// </summary>
        public const double QuadHalfSideUnits = 1.40;

        /// <summary>
        /// Moves the lag on by dt seconds. This is the exact solution of
        /// L'' = w^2 (u - L) - 2 z w L' for a steady turn rate u, so the frame rate
        /// does not matter. Unity's pitch grows downwards. A rate that is no finite
        /// number counts as no turn, and without a positive dt nothing changes.
        /// </summary>
        public static SextantLuneState Step(SextantLuneState state,
            double yawRateDegPerSec, double pitchRateDegPerSec, double dt)
        {
            if (double.IsNaN(dt) || double.IsInfinity(dt) || dt <= 0d)
                return state;
            StepAxis(ref state.RateX, ref state.SlopeX, Finite(yawRateDegPerSec), dt);
            StepAxis(ref state.RateY, ref state.SlopeY, -Finite(pitchRateDegPerSec), dt);
            return state;
        }

        /// <summary>
        /// Where the lagged rate puts the clear field. The rate is compressed along
        /// its own direction, so the shadow never bends towards an axis.
        /// </summary>
        public static SextantLuneOffset Offset(SextantLuneState state)
        {
            double rate = Math.Sqrt(state.RateX * state.RateX + state.RateY * state.RateY);
            double unitsPerRate = TravelUnits / (rate + HalfRateDegPerSec);
            return new SextantLuneOffset(state.RateX * unitsPerRate, state.RateY * unitsPerRate);
        }

        /// <summary>The offset held by <see cref="ProbePrefsKey"/>.</summary>
        public static SextantLuneOffset ProbeOffset(int percent)
        {
            return new SextantLuneOffset(
                TravelUnits * Math.Max(0, Math.Min(100, percent)) / 100d, 0d);
        }

        /// <summary>Opacity of the shadow at a distance from the centre of the
        /// clear field. The edge is wide and soft, like that of a real eye shadow.</summary>
        public static double Shade(double distanceUnits)
        {
            double t = (distanceUnits - ClearUnits) / (DarkUnits - ClearUnits);
            t = Math.Max(0d, Math.Min(1d, t));
            return t * t * (3d - 2d * t);
        }

        private static void StepAxis(ref double rate, ref double slope, double target, double dt)
        {
            double decay = LagDamping * LagPerSecond;
            double swing = LagPerSecond * Math.Sqrt(1d - LagDamping * LagDamping);
            double fade = Math.Exp(-decay * dt);
            double cos = Math.Cos(swing * dt);
            double sin = Math.Sin(swing * dt);
            double gap = rate - target;
            double side = (slope + decay * gap) / swing;
            double rest = fade * (gap * cos + side * sin);
            rate = target + rest;
            slope = fade * swing * (side * cos - gap * sin) - decay * rest;
        }

        private static double Finite(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
        }
    }
}
