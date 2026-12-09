using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// One printed Moon row of the Nautisches Jahrbuch: geocentric GHA,
    /// declination and horizontal parallax at a whole GMT hour. Values come
    /// from the same ephemeris the sextant uses for the Moon (AstroMath on the
    /// plain game UTC, see CelestialEphemeris), so a hand reduction from the
    /// printed table agrees with the ship's reduction. Pure C#, no Unity.
    /// </summary>
    public static class MoonAlmanac
    {
        /// <summary>Printed row spacing in hours (00/06/12/18 GMT).</summary>
        public const int RowHours = 6;

        public static bool TryRow(DateTime utc, out double ghaDeg, out double decDeg, out double hpArcMin)
        {
            ghaDeg = 0.0;
            decDeg = 0.0;
            hpArcMin = 0.0;
            double jd = AstroMath.ToJulianDay(utc);
            double raRad, decRad;
            if (!AstroMath.MoonRaDec(jd, out raRad, out decRad))
                return false;
            double gha = (AstroMath.GmstDeg(jd) - raRad * 180.0 / Math.PI) % 360.0;
            ghaDeg = gha < 0.0 ? gha + 360.0 : gha;
            decDeg = decRad * 180.0 / Math.PI;
            hpArcMin = AstroMath.MoonParallaxDeg(jd) * 60.0;
            return true;
        }
    }
}
