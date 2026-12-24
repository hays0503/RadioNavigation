using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>Between two rebuilds only this turn keeps the stars and the
    /// constellation lines in place, so it must give what a fresh computation
    /// gives.</summary>
    public sealed class SkyTurnTests
    {
        private const double MaxErrorDeg = 1e-4;

        [Theory]
        [InlineData(-90.0)]
        [InlineData(-89.9)]
        [InlineData(-54.0)]
        [InlineData(0.0)]
        [InlineData(47.5)]
        [InlineData(71.0)]
        [InlineData(89.9)]
        public void Between_GivesTheSkyOfTheNewTimeAndLatitude(double latDeg)
        {
            var random = new Random(1942);
            for (int i = 0; i < 1000; i++)
            {
                double ra = random.NextDouble() * 2.0 * Math.PI;
                double dec = Math.Asin(random.NextDouble() * 2.0 - 1.0);
                double lstDeg = random.NextDouble() * 360.0;
                AssertFollows(ra, dec, lstDeg, latDeg,
                    (lstDeg + random.NextDouble() * 2.0 + 359.0) % 360.0,
                    latDeg + random.NextDouble() * 0.1);
            }
        }

        [Fact]
        public void Between_StepsOverSiderealMidnightBothWays()
        {
            AssertFollows(1.0, 0.5, 359.9, 52.0, 0.1, 52.0);
            AssertFollows(1.0, 0.5, 0.1, 52.0, 359.9, 52.0);
        }

        private static void AssertFollows(double ra, double dec,
            double lstDeg, double latDeg, double newLstDeg, double newLatDeg)
        {
            double[] built = Direction(ra, dec, lstDeg, latDeg);
            double[] turned = Apply(SkyTurn.Between(lstDeg, latDeg, newLstDeg, newLatDeg),
                built[0], built[1], built[2]);
            double[] fresh = Direction(ra, dec, newLstDeg, newLatDeg);
            double error = ErrorDeg(turned, fresh);
            Assert.True(error < MaxErrorDeg, "LST " + lstDeg + " -> " + newLstDeg
                + ", latitude " + latDeg + " -> " + newLatDeg + ": " + error + " deg off");
        }

        private static double[] Direction(double ra, double dec, double lstDeg, double latDeg)
        {
            AstroMath.RaDecToEnu(ra, dec, lstDeg, latDeg,
                out _, out _, out double east, out double north, out double up);
            return new[] { east, up, north };
        }

        /// <summary>The same product as Unity's Quaternion * Vector3.</summary>
        internal static double[] Apply(SkyTurn q, double x, double y, double z)
        {
            double tx = 2.0 * (q.Y * z - q.Z * y);
            double ty = 2.0 * (q.Z * x - q.X * z);
            double tz = 2.0 * (q.X * y - q.Y * x);
            return new[]
            {
                x + q.W * tx + q.Y * tz - q.Z * ty,
                y + q.W * ty + q.Z * tx - q.X * tz,
                z + q.W * tz + q.X * ty - q.Y * tx
            };
        }

        /// <summary>Distance of two points as an angle at the origin; both are
        /// equally far from it.</summary>
        internal static double ErrorDeg(double[] a, double[] b)
        {
            double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
            double radius = Math.Sqrt(b[0] * b[0] + b[1] * b[1] + b[2] * b[2]);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) / radius * 180.0 / Math.PI;
        }
    }
}
