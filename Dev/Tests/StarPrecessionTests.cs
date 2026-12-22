using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// P1b (CELESTIAL_REALISM_PLAN): the generated StarCatalog's effective
    /// epoch is 1926.0, not the 1942.0 its header claims — the converter
    /// applied a 74-year shift from J2000. Runtime precession must start from
    /// CatalogEpochJd. Etalons below are independent APPARENT places of date:
    /// Stellarium hip_gaia3 (Gaia DR3, J2016, full 6D astrometry) observed
    /// with Skyfield + JPL DE421 (precession, nutation, aberration, light
    /// deflection). The catalog chain (precession + nutation + aberration)
    /// reproduces them to ≤0.2′; precession alone left up to 0.66′.
    /// </summary>
    public sealed class StarPrecessionTests
    {
        private const double Deg2Rad = Math.PI / 180.0;

        private struct Etalon
        {
            public int Hip;
            public string Name;
            public double Ra1939, Dec1939;
            public double Ra1942, Dec1942;
            public double Ra1945, Dec1945;

            public Etalon(int hip, string name,
                double ra39, double dec39, double ra42, double dec42, double ra45, double dec45)
            {
                Hip = hip; Name = name;
                Ra1939 = ra39; Dec1939 = dec39;
                Ra1942 = ra42; Dec1942 = dec42;
                Ra1945 = ra45; Dec1945 = dec45;
            }
        }

        private static readonly Etalon[] Etalons =
        {
            new Etalon(32349, "Sirius", 100.6242, -16.6334, 100.6537, -16.6379, 100.6839, -16.6401),
            new Etalon(91262, "Vega", 278.7132, 38.7276, 278.7360, 38.7309, 278.7592, 38.7317),
            new Etalon(69673, "Arcturus", 213.2194, 19.4970, 213.2497, 19.4833, 213.2815, 19.4678),
            new Etalon(24608, "Capella", 78.0574, 45.9377, 78.1071, 45.9397, 78.1577, 45.9442),
            new Etalon(24436, "Rigel", 77.9096, -8.2730, 77.9418, -8.2706, 77.9750, -8.2657),
            new Etalon(27989, "Betelgeuse", 87.9761, 7.3951, 88.0124, 7.3949, 88.0497, 7.3972),
            new Etalon(11767, "Polaris", 25.7168, 88.9797, 26.1590, 88.9928, 26.4993, 89.0074),
            new Etalon(97649, "Altair", 296.9495, 8.7081, 296.9822, 8.7159, 297.0158, 8.7216),
            new Etalon(102098, "Deneb", 309.8343, 45.0657, 309.8576, 45.0759, 309.8800, 45.0844),
            new Etalon(65474, "Spica", 200.4965, -10.8434, 200.5320, -10.8572, 200.5680, -10.8722),
        };

        private static double JdOfYear(double year)
        {
            return 2451545.0 + (year - 2000.0) * 365.25;
        }

        private static double SeparationDeg(double ra1, double dec1, double ra2, double dec2)
        {
            double d1 = dec1 * Deg2Rad, d2 = dec2 * Deg2Rad;
            double da = (ra1 - ra2) * Deg2Rad;
            double c = Math.Sin(d1) * Math.Sin(d2) + Math.Cos(d1) * Math.Cos(d2) * Math.Cos(da);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, c))) / Deg2Rad;
        }

        [Fact]
        public void Precess_MeeusExample21a_WithProperMotion()
        {
            // Meeus 2nd ed. Example 21.a: theta Persei, J2000 -> 2028 Nov 13.19.
            // Proper motion over 28.867 yr is applied by the test (the helper
            // precesses only): dRA = +0.03425 s/yr, dDec = -0.0895"/yr.
            double years = 28.867;
            double raDeg = 41.0499417 + (0.03425 * 15.0 / 3600.0) * years / Math.Cos(49.2284667 * Deg2Rad);
            double decDeg = 49.2284667 + (-0.0895 / 3600.0) * years;

            AstroMath.Precess(raDeg * Deg2Rad, decDeg * Deg2Rad, 2451545.0, 2462088.69,
                out double ra, out double dec);

            Assert.InRange(ra / Deg2Rad, 41.53721, 41.55721);
            Assert.InRange(dec / Deg2Rad, 49.33848, 49.35848);
        }

        [Fact]
        public void Precess_CatalogRows_MatchIndependentEtalons()
        {
            foreach (Etalon e in Etalons)
            {
                Assert.True(CelestialEphemeris.TryGetStarRaDec(e.Hip, out double rawRa, out double rawDec),
                    "HIP " + e.Hip + " missing from catalog");

                double rawRaDeg = rawRa / Deg2Rad;
                double rawDecDeg = rawDec / Deg2Rad;

                CheckChain(e, rawRaDeg, rawDecDeg, 1939.0, e.Ra1939, e.Dec1939);
                CheckChain(e, rawRaDeg, rawDecDeg, 1942.0, e.Ra1942, e.Dec1942);
                CheckChain(e, rawRaDeg, rawDecDeg, 1945.0, e.Ra1945, e.Dec1945);
            }
        }

        private static void CheckChain(Etalon e, double rawRaDeg, double rawDecDeg,
            double year, double expRa, double expDec)
        {
            CelestialEphemeris.PrecessCatalog(rawRaDeg, rawDecDeg, JdOfYear(year),
                out double ra, out double dec);
            double sep = SeparationDeg(ra / Deg2Rad, dec / Deg2Rad, expRa, expDec);
            Assert.True(sep <= 0.2 / 60.0, string.Format(
                "{0} {1:F0}: chain separation {2:F4} deg", e.Name, year, sep));
        }

        [Fact]
        public void Precess_CatalogEpoch_IsIdentity()
        {
            // Precessing from the measured catalog epoch must return the row
            // unchanged; if CatalogEpochJd were wrong this fails immediately.
            CelestialEphemeris.TryGetStarRaDec(32349, out double ra, out double dec);
            AstroMath.Precess(ra, dec, CelestialEphemeris.CatalogEpochJd,
                CelestialEphemeris.CatalogEpochJd, out double ra2, out double dec2);
            Assert.Equal(ra, ra2, 9);
            Assert.Equal(dec, dec2, 9);
        }

        [Fact]
        public void Precess_Claimed1942Epoch_WouldBeOffByTensOfArcmin()
        {
            // Documents the defect this phase fixes: treating the catalog as
            // J1942.0 (its header's claim) leaves Sirius 0.17° = 10' off.
            CelestialEphemeris.TryGetStarRaDec(32349, out double ra, out double dec);
            double raDeg = ra / Deg2Rad, decDeg = dec / Deg2Rad;

            CelestialEphemeris.PrecessCatalog(raDeg, decDeg, JdOfYear(1942.0),
                out double correctRa, out double correctDec);
            AstroMath.Precess(raDeg * Deg2Rad, decDeg * Deg2Rad,
                2451545.0 + (1942.0 - 2000.0) * 365.25, JdOfYear(1942.0),
                out double wrongRa, out double wrongDec);

            double defect = SeparationDeg(correctRa / Deg2Rad, correctDec / Deg2Rad,
                wrongRa / Deg2Rad, wrongDec / Deg2Rad);
            Assert.InRange(defect, 0.10, 0.25);
        }

        [Fact]
        public void TryGetStarRaDec_JdDependent()
        {
            // Same star, different dates: 1926 vs 1945 must differ by ~0.21°
            // in RA (general precession in RA is ~46"/yr at the equator, less
            // the n·sinα·tanδ term for Sirius), not be identical.
            Assert.True(CelestialEphemeris.TryGetStarRaDec(32349,
                JdOfYear(1926.0), out double ra1926, out _));
            Assert.True(CelestialEphemeris.TryGetStarRaDec(32349,
                JdOfYear(1945.0), out double ra1945, out _));

            double delta = Math.Abs(ra1945 - ra1926) / Deg2Rad;
            Assert.InRange(delta, 0.18, 0.25);
        }
    }
}
