using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Correction for the sidereal-time defect in the game's TOD_Sky
    /// (com.uboat.dependencies, TOD_Sky.UpdateCelestials). TOD follows Paul
    /// Schlyter's low-precision Sun, but builds GMST from the Sun's TRUE
    /// longitude (v + w) instead of its MEAN longitude (M + w). The rendered
    /// hour angle of every sky object is therefore off by the equation of
    /// centre C = v − M (±1.9°, i.e. ±7.7 min through the year; −1.6° on
    /// 1941-11-07), which is what the old SUNDRIFT Δt ≈ −6.4 min absorbed.
    /// Adding (M − v) to the longitude TOD sees cancels it exactly, because
    /// TOD uses LST = GMST + longitude for the Sun, the Moon, the star dome
    /// and its sunrise/sunset times. Verified offline: TOD's formula in
    /// double reproduced the live native Sun (alt 21.304°, az 207.416° at
    /// 1941-11-07 14:39:31Z, 48.197°N 15.797°W) to 0.01°.
    /// </summary>
    public static class TodSiderealCorrection
    {
        /// <summary>Degrees to add to TOD_Sky.World.Longitude for the moment
        /// TOD evaluates (its Cycle date and Hour − World.UTC, in hours UT).
        /// Uses TOD's own day number d (days from 1999-12-31 0h UT).</summary>
        public static double LongitudeCorrectionDeg(int year, int month, int day, double hourUt)
        {
            double d = 367 * year - 7 * (year + (month + 9) / 12) / 4 + 275 * month / 9 + day - 730530
                + hourUt / 24.0;
            double e = 0.016709 - 1.151E-09 * d;
            double meanAnomaly = (356.047 + 0.98560023 * d) * Math.PI / 180.0;
            double eccentric = meanAnomaly + e * Math.Sin(meanAnomaly) * (1.0 + e * Math.Cos(meanAnomaly));
            double xv = Math.Cos(eccentric) - e;
            double yv = Math.Sqrt(1.0 - e * e) * Math.Sin(eccentric);
            double trueAnomaly = Math.Atan2(yv, xv);
            double correction = (meanAnomaly - trueAnomaly) * 180.0 / Math.PI;
            correction %= 360.0;
            if (correction > 180.0)
                correction -= 360.0;
            else if (correction < -180.0)
                correction += 360.0;
            return correction;
        }
    }
}
