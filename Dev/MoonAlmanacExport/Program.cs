using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// export &lt;moon.json&gt; — writes the printed Moon rows for 1939–1945.
    /// validate [hours] — simulates a hand reduction from rounded printed rows
    /// (linear interpolation, daily HP, parallax P = HP·cos Ho) against the
    /// sextant's topocentric Hc and prints the intercept error distribution.
    /// </summary>
    internal static class Program
    {
        private static readonly DateTime First = new DateTime(1939, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime End = new DateTime(1946, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private const double D2R = Math.PI / 180.0;

        private static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "export")
                return Export(args[1]);
            if (args.Length >= 4 && args[0] == "example")
                return Example(DateTime.SpecifyKind(DateTime.Parse(args[1], CultureInfo.InvariantCulture), DateTimeKind.Utc),
                    double.Parse(args[2], CultureInfo.InvariantCulture), double.Parse(args[3], CultureInfo.InvariantCulture));
            if (args.Length >= 1 && args[0] == "validate")
                return Validate(args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : MoonAlmanac.RowHours);
            Console.Error.WriteLine("usage: export <moon.json> | validate [hours]");
            return 2;
        }

        private static int Tenths(double arcMin) { return (int)Math.Round(arcMin * 10.0, MidpointRounding.AwayFromZero); }

        private static int Export(string path)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"source\": \"AstroMath.MoonRaDec via MoonAlmanac.TryRow, plain GMT\",\n");
            sb.Append("  \"rowHours\": ").Append(MoonAlmanac.RowHours).Append(",\n");
            sb.Append("  \"units\": \"gha, dec in tenths of arcminute; hp in tenths of arcminute at 12h GMT\",\n");
            sb.Append("  \"days\": [\n");
            bool firstDay = true;
            for (DateTime day = First; day < End; day = day.AddDays(1))
            {
                if (!firstDay) sb.Append(",\n");
                firstDay = false;
                sb.Append("    {\"date\": \"").Append(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\", \"rows\": [");
                for (int h = 0; h < 24; h += MoonAlmanac.RowHours)
                {
                    double gha, dec, hp;
                    if (!MoonAlmanac.TryRow(day.AddHours(h), out gha, out dec, out hp))
                        throw new InvalidOperationException("ephemeris failed " + day);
                    if (h > 0) sb.Append(", ");
                    sb.Append('[').Append(Tenths(gha * 60.0) % 216000).Append(", ").Append(Tenths(dec * 60.0)).Append(']');
                }
                double g12, d12, hp12;
                MoonAlmanac.TryRow(day.AddHours(12), out g12, out d12, out hp12);
                sb.Append("], \"hp\": ").Append(Tenths(hp12)).Append('}');
            }
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("wrote " + path);
            return 0;
        }

        private static double Printed(DateTime t, out double dec, out double hpDay)
        {
            double gha, hp;
            MoonAlmanac.TryRow(t, out gha, out dec, out hp);
            gha = Tenths(gha * 60.0) / 600.0;
            dec = Tenths(dec * 60.0) / 600.0;
            double g12, d12, hp12;
            MoonAlmanac.TryRow(t.Date.AddHours(12), out g12, out d12, out hp12);
            hpDay = Tenths(hp12) / 10.0;
            return gha;
        }

        /// <summary>Ship's topocentric Hc/Az of the Moon centre at the DR (what a
        /// perfect sight reads as Ho) for the printed worked example.</summary>
        private static int Example(DateTime t, double lat, double lon)
        {
            double jd = AstroMath.ToJulianDay(t);
            double lst = AstroMath.LstDeg(jd, lon);
            double ra, de, alt, az, e, n, u;
            AstroMath.MoonTopocentricRaDec(jd, lat, lst, out ra, out de);
            AstroMath.RaDecToEnu(ra, de, lst, lat, out alt, out az, out e, out n, out u);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss} lat {1} lon {2}: topocentric Hc {3:F4} deg ({4:F2}') Az {5:F2}",
                t, lat, lon, alt / D2R, alt / D2R * 60.0, az / D2R));
            return 0;
        }

        private static int Validate(int rowHours)
        {
            var rng = new Random(42);
            var errors = new System.Collections.Generic.List<double>();
            double span = (End - First).TotalHours;
            while (errors.Count < 20000)
            {
                DateTime t = First.AddHours(rng.NextDouble() * (span - 24));
                double lat = -60 + rng.NextDouble() * 125, lon = -180 + rng.NextDouble() * 360;
                // Ship's reduction: topocentric place at the DR, no refraction (centre sight).
                double jd = AstroMath.ToJulianDay(t);
                double lst = AstroMath.LstDeg(jd, lon);
                double ra, de;
                AstroMath.MoonTopocentricRaDec(jd, lat, lst, out ra, out de);
                double alt, az, e, n, u;
                AstroMath.RaDecToEnu(ra, de, lst, lat, out alt, out az, out e, out n, out u);
                double ho = alt / D2R;
                if (ho < 5 || ho > 80) continue;

                // Hand reduction from two printed rows.
                DateTime r0 = t.Date.AddHours(Math.Floor(t.TimeOfDay.TotalHours / rowHours) * rowHours);
                DateTime r1 = r0.AddHours(rowHours);
                double d0, d1, hp0, hp1;
                double g0 = Printed(r0, out d0, out hp0), g1 = Printed(r1, out d1, out hp1);
                double f = (t - r0).TotalHours / rowHours;
                double dg = g1 - g0; if (dg < 0) dg += 360;
                double gha = g0 + f * dg, dec = d0 + f * (d1 - d0);
                double hp;
                Printed(t, out d0, out hp); // daily HP of the sight date
                double lha = (gha + lon) * D2R, p = lat * D2R, d = dec * D2R;
                double hcGeo = Math.Asin(Math.Sin(p) * Math.Sin(d) + Math.Cos(p) * Math.Cos(d) * Math.Cos(lha)) / D2R;
                double parallax = hp / 60.0 * Math.Cos(ho * D2R);
                double intercept = (ho + parallax - hcGeo) * 60.0; // ship's intercept for a perfect sight is 0
                errors.Add(Math.Abs(intercept));
            }
            errors.Sort();
            Func<double, double> q = x => errors[(int)(x * (errors.Count - 1))];
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "rows every {0} h: |intercept error| p50 {1:F2}′ p95 {2:F2}′ p99 {3:F2}′ max {4:F2}′",
                rowHours, q(0.5), q(0.95), q(0.99), errors[errors.Count - 1]));
            return 0;
        }
    }
}
