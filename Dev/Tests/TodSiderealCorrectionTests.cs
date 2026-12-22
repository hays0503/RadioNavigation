using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>Pins the TOD_Sky sidereal defect and its longitude correction.
    /// TodSun reproduces TOD_Sky.UpdateCelestials (com.uboat.dependencies) in
    /// double; the live native Sun matched it to 0.01° (2026-12-10).</summary>
    public sealed class TodSiderealCorrectionTests
    {
        private static void TodSun(DateTime utc, double lat, double lon, out double alt, out double az)
        {
            int y = utc.Year, m = utc.Month, dd = utc.Day;
            double hour = utc.TimeOfDay.TotalHours;
            double d = 367 * y - 7 * (y + (m + 9) / 12) / 4 + 275 * m / 9 + dd - 730530 + hour / 24.0;
            double r = Math.PI / 180;
            double ecl = (23.4393 - 3.563E-07 * d) * r;
            double w = 282.9404 + 4.70935E-05 * d, e = 0.016709 - 1.151E-09 * d;
            double ma = (356.047 + 0.98560023 * d) * r;
            double ea = ma + e * Math.Sin(ma) * (1 + e * Math.Cos(ma));
            double xv = Math.Cos(ea) - e, yv = Math.Sqrt(1 - e * e) * Math.Sin(ea);
            double v = Math.Atan2(yv, xv) / r, rr = Math.Sqrt(xv * xv + yv * yv);
            double ls = (v + w) * r;
            double x = rr * Math.Cos(ls), yy = rr * Math.Sin(ls);
            double ra = Math.Atan2(yy * Math.Cos(ecl), x);
            double dec = Math.Atan2(yy * Math.Sin(ecl), Math.Sqrt(x * x + yy * yy * Math.Cos(ecl) * Math.Cos(ecl)));
            double lst = (v + w + 180 + 15 * hour + lon) * r;
            double altR, azR, ee, nn, uu;
            AstroMath.RaDecToEnu(ra, dec, lst / r, lat, out altR, out azR, out ee, out nn, out uu);
            alt = altR / r;
            az = (azR / r + 360) % 360;
        }

        private static double Separation(double alt1, double az1, double alt2, double az2)
        {
            double r = Math.PI / 180;
            double c = Math.Sin(alt1 * r) * Math.Sin(alt2 * r)
                + Math.Cos(alt1 * r) * Math.Cos(alt2 * r) * Math.Cos((az1 - az2) * r);
            return Math.Acos(Math.Max(-1, Math.Min(1, c))) / r;
        }

        private static void RealSun(DateTime utc, double lat, double lon, out double alt, out double az)
        {
            double jd = AstroMath.ToJulianDay(utc);
            double ra, dec, altR, azR, e, n, u;
            AstroMath.SunRaDec(jd + SunEphemerisCalibration.DeltaTSeconds / 86400.0, out ra, out dec);
            AstroMath.RaDecToEnu(ra, dec, AstroMath.LstDeg(jd, lon), lat, out altR, out azR, out e, out n, out u);
            alt = altR * 180 / Math.PI;
            az = (azR * 180 / Math.PI + 360) % 360;
        }

        [Fact]
        public void TodNativeSun_RawIsOffByEquationOfCentre_CorrectedMatchesRealSun()
        {
            double worstRaw = 0, worstFixed = 0;
            for (DateTime t = new DateTime(1939, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                 t < new DateTime(1946, 1, 1, 0, 0, 0, DateTimeKind.Utc); t = t.AddHours(37))
            {
                double lon = -15.8, lat = 48.2, ta, tz, ra, rz, fa, fz;
                RealSun(t, lat, lon, out ra, out rz);
                TodSun(t, lat, lon, out ta, out tz);
                double c = TodSiderealCorrection.LongitudeCorrectionDeg(t.Year, t.Month, t.Day, t.TimeOfDay.TotalHours);
                TodSun(t, lat, lon + c, out fa, out fz);
                worstRaw = Math.Max(worstRaw, Separation(ta, tz, ra, rz));
                worstFixed = Math.Max(worstFixed, Separation(fa, fz, ra, rz));
            }
            Assert.True(worstRaw > 1.5, "raw TOD error " + worstRaw);   // defect present (±1.9° hour angle)
            Assert.True(worstFixed < 0.05, "fixed TOD error " + worstFixed); // ≤ 3′ after correction
        }

        [Fact]
        public void TodNativeSun_ReproducesLiveCapture20261210()
        {
            // Live native Sun 1941-11-07 14:39:30.6Z at 48.1973N 15.7968W: alt 21.306°, az 207.42°.
            DateTime t = new DateTime(1941, 11, 7, 14, 39, 30, 600, DateTimeKind.Utc);
            double alt, az;
            TodSun(t, 48.1973, -15.7968, out alt, out az);
            Assert.InRange(alt, 21.29, 21.32);
            Assert.InRange(az, 207.40, 207.44);
            Assert.InRange(TodSiderealCorrection.LongitudeCorrectionDeg(1941, 11, 7, 14.66), 1.5, 1.7);
        }
    }
}
