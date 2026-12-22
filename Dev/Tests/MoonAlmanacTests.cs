using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// The printed Moon tables of the Nautisches Jahrbuch (Books/nautisches-jahrbuch/data,
    /// exported by Dev/MoonAlmanacExport) must be the sextant's own Moon: the rows equal
    /// MoonAlmanac.TryRow, the sextant's Moon runs on plain GMT, and a hand reduction from the
    /// rounded printed rows (linear interpolation, P = HP·cos Ho) lands within 1′ of the ship's
    /// topocentric Hc — the worked example on almanac p. 5 included.
    /// </summary>
    public class MoonAlmanacTests
    {
        private const double D2R = Math.PI / 180.0;

        private static string FindMoonTable()
        {
            string dir = TestPaths.SearchStart;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string cand = Path.Combine(dir, "Books", "nautisches-jahrbuch", "data", "moon-1939-1945.json");
                if (File.Exists(cand))
                    return cand;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static int Tenths(double arcMin) { return (int)Math.Round(arcMin * 10.0, MidpointRounding.AwayFromZero); }

        [Fact]
        public void PrintedRows_AreTheSextantEphemeris()
        {
            string path = FindMoonTable();
            Assert.NotNull(path);
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
            {
                JsonElement days = doc.RootElement.GetProperty("days");
                Assert.Equal(new DateTime(1946, 1, 1) - new DateTime(1939, 1, 1), TimeSpan.FromDays(days.GetArrayLength()));
                int checkedRows = 0;
                for (int k = 0; k < days.GetArrayLength(); k += 37)
                {
                    JsonElement day = days[k];
                    DateTime date = DateTime.SpecifyKind(DateTime.ParseExact(day.GetProperty("date").GetString(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture), DateTimeKind.Utc);
                    JsonElement rows = day.GetProperty("rows");
                    for (int r = 0; r < rows.GetArrayLength(); r++)
                    {
                        double gha, dec, hp;
                        Assert.True(MoonAlmanac.TryRow(date.AddHours(r * MoonAlmanac.RowHours), out gha, out dec, out hp));
                        Assert.Equal(Tenths(gha * 60.0) % 216000, rows[r][0].GetInt32());
                        Assert.Equal(Tenths(dec * 60.0), rows[r][1].GetInt32());
                        checkedRows++;
                    }
                }
                Assert.True(checkedRows > 250);
            }
        }

        [Fact]
        public void SextantMoon_RunsOnPlainGmtLikeTheAlmanac()
        {
            var t = new DateTime(1942, 3, 1, 22, 30, 0, DateTimeKind.Utc);
            SunEphemerisCalibration.SetDelta(-6.47);
            try
            {
                Assert.Equal(AstroMath.ToJulianDay(t), CelestialEphemeris.JdFor(CelestialBody.Moon(), t), 9);
            }
            finally
            {
                SunEphemerisCalibration.SetDelta(0.0);
            }
        }

        [Fact]
        public void WorkedExample_HandReductionMatchesTheShip()
        {
            // Almanac p. 5: 1 March 1942 22h30m GMT, DR 47°00'N 20°00'W, boat actually at 47°09'N.
            var t = new DateTime(1942, 3, 1, 22, 30, 0, DateTimeKind.Utc);
            double gha18, dec18, hp18, gha00, dec00, hp00, gha12, dec12, hp12;
            MoonAlmanac.TryRow(t.Date.AddHours(18), out gha18, out dec18, out hp18);
            MoonAlmanac.TryRow(t.Date.AddDays(1), out gha00, out dec00, out hp00);
            MoonAlmanac.TryRow(t.Date.AddHours(12), out gha12, out dec12, out hp12);
            Assert.Equal(16930.4, Tenths(gha18 * 60.0) / 10.0, 1);    // 282°10.4'
            Assert.Equal(550.3, Tenths(gha00 * 60.0) / 10.0, 1);      // 9°10.3' (GAST)
            Assert.Equal(696.5, Tenths(dec18 * 60.0) / 10.0, 1);      // +11°36.5'
            Assert.Equal(646.2, Tenths(dec00 * 60.0) / 10.0, 1);      // +10°46.2'
            Assert.Equal(56.7, Tenths(hp12) / 10.0, 1);

            double hcHand, azHand;
            Reduce(gha18, gha00, dec18, dec00, 0.75, 47.0, -20.0, out hcHand, out azHand);
            Assert.InRange(hcHand * 60.0, 44.0 * 60 + 42.30, 44.0 * 60 + 42.40);          // Hc 44°42.3'
            Assert.InRange(azHand, 131.95, 132.05);

            double hoTopo = ShipAltitude(t, 47.15, -20.0);            // perfect sight at the true position
            Assert.InRange(hoTopo * 60.0, 43.0 * 60 + 55.40, 43.0 * 60 + 55.50);          // Hs = Ho 43°55.4'
            double parallax = Tenths(hp12) / 10.0 * Math.Cos(hoTopo * D2R);
            double intercept = hoTopo * 60.0 + parallax - hcHand * 60.0;
            Assert.InRange(intercept, -6.2, -6.0);                     // a = −6.1 NM away

            // The ship's own intercept for the same sight at the same DR.
            double shipIntercept = (hoTopo - ShipAltitude(t, 47.0, -20.0)) * 60.0;
            Assert.InRange(Math.Abs(intercept - shipIntercept), 0.0, 1.0);
        }

        [Fact]
        public void HandReductionFromPrintedRows_StaysWithinOneArcminute()
        {
            var rng = new Random(7);
            var first = new DateTime(1939, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            double worst = 0.0;
            for (int n = 0; n < 600;)
            {
                DateTime t = first.AddMinutes(rng.Next(0, 7 * 365 * 1440 - 1440));
                double lat = -55 + rng.NextDouble() * 115, lon = -180 + rng.NextDouble() * 360;
                double ho = ShipAltitude(t, lat, lon);
                if (ho < 5 || ho > 80)
                    continue;
                n++;
                DateTime r0 = t.Date.AddHours(Math.Floor(t.TimeOfDay.TotalHours / MoonAlmanac.RowHours) * MoonAlmanac.RowHours);
                double g0, d0, h0, g1, d1, h1, g12, d12, hp;
                MoonAlmanac.TryRow(r0, out g0, out d0, out h0);
                MoonAlmanac.TryRow(r0.AddHours(MoonAlmanac.RowHours), out g1, out d1, out h1);
                MoonAlmanac.TryRow(t.Date.AddHours(12), out g12, out d12, out hp);
                Func<double, double> printed = deg => Tenths(deg * 60.0) / 600.0;
                double hc, az;
                Reduce(printed(g0), printed(g1), printed(d0), printed(d1),
                    (t - r0).TotalHours / MoonAlmanac.RowHours, lat, lon, out hc, out az);
                double p = Tenths(hp) / 10.0 * Math.Cos(ho * D2R);
                worst = Math.Max(worst, Math.Abs(ho * 60.0 + p - hc * 60.0));
            }
            Assert.InRange(worst, 0.0, 1.0);
        }

        private static void Reduce(double gha0, double gha1, double dec0, double dec1, double f,
            double lat, double lon, out double hcDeg, out double azDeg)
        {
            double dg = gha1 - gha0;
            if (dg < 0) dg += 360.0;
            double gha = gha0 + f * dg, dec = dec0 + f * (dec1 - dec0);
            double lha = (gha + lon) * D2R, p = lat * D2R, d = dec * D2R;
            hcDeg = Math.Asin(Math.Sin(p) * Math.Sin(d) + Math.Cos(p) * Math.Cos(d) * Math.Cos(lha)) / D2R;
            azDeg = Math.Atan2(-Math.Cos(d) * Math.Sin(lha), Math.Cos(p) * Math.Sin(d) - Math.Sin(p) * Math.Cos(d) * Math.Cos(lha)) / D2R;
            if (azDeg < 0) azDeg += 360.0;
        }

        private static double ShipAltitude(DateTime t, double lat, double lon)
        {
            double jd = CelestialEphemeris.JdFor(CelestialBody.Moon(), t);
            double lst = AstroMath.LstDeg(jd, lon);
            double ra, de, alt, az, e, n, u;
            Assert.True(AstroMath.MoonTopocentricRaDec(jd, lat, lst, out ra, out de));
            AstroMath.RaDecToEnu(ra, de, lst, lat, out alt, out az, out e, out n, out u);
            return alt / D2R;
        }
    }
}
