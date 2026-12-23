using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Planet magnitudes against JPL Horizons: apparent visual magnitude from the
    /// centre of the Earth at 0h UT (DE441, API query of 2026-12-23).
    /// </summary>
    public sealed class PlanetPhotometryTests
    {
        // Worst day of 1939-1945 is 0.008: the mean orbit of Saturn misses its
        // distance by up to 0.17 %.
        private const double Tolerance = 0.01;

        // The formula leaves out the spin and the seasons of Mars, up to 0.13.
        private const double MarsTolerance = 0.14;

        [Theory]
        // Venus: near full, half lit, brightest, thin crescent.
        [InlineData(0, 1942, 11, 16, -3.916)]
        [InlineData(0, 1939, 6, 7, -3.864)]
        [InlineData(0, 1941, 11, 4, -4.325)]
        [InlineData(0, 1942, 1, 2, -4.918)]
        [InlineData(0, 1940, 6, 10, -4.496)]
        // Mars: three oppositions, quadrature, far side.
        [InlineData(1, 1939, 7, 23, -2.858)]
        [InlineData(1, 1941, 10, 10, -2.627)]
        [InlineData(1, 1943, 12, 5, -2.010)]
        [InlineData(1, 1941, 11, 4, -1.894)]
        [InlineData(1, 1943, 7, 8, 0.306)]
        [InlineData(1, 1942, 8, 2, 1.857)]
        // Jupiter: opposition, largest phase angle, conjunction.
        [InlineData(2, 1939, 9, 27, -2.937)]
        [InlineData(2, 1939, 7, 23, -2.575)]
        [InlineData(2, 1941, 11, 4, -2.699)]
        [InlineData(2, 1945, 9, 28, -1.661)]
        // Saturn: rings nearly closed, open, and wide open at opposition.
        [InlineData(3, 1939, 2, 13, 0.726)]
        [InlineData(3, 1939, 7, 23, 0.472)]
        [InlineData(3, 1941, 11, 4, -0.236)]
        [InlineData(3, 1943, 12, 16, -0.540)]
        [InlineData(3, 1945, 3, 5, -0.095)]
        public void VisualMagnitude_MatchesHorizons(int planetId, int year, int month, int day, double expected)
        {
            double tolerance = planetId == 1 ? MarsTolerance : Tolerance;
            double jd = AstroMath.ToJulianDay(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc));
            double vmag = PlanetPhotometry.VisualMagnitude(planetId, jd);
            Assert.InRange(vmag, expected - tolerance, expected + tolerance);
        }

        [Fact]
        public void Colours_LookLikeThePlanets()
        {
            float[] venus = Colour(0);
            float[] mars = Colour(1);
            float[] jupiter = Colour(2);
            float[] saturn = Colour(3);

            Assert.True(venus[2] > 0.9f, "Venus is white");
            Assert.True(mars[1] < 0.5f && mars[2] < 0.3f, "Mars is reddish");
            Assert.True(jupiter[1] > 0.85f && jupiter[2] < 0.8f, "Jupiter is cream");
            Assert.True(saturn[2] < jupiter[2] && saturn[1] > mars[1], "Saturn is yellower than Jupiter, not red");
        }

        private static float[] Colour(int planetId)
        {
            StarColor.FromBv(PlanetPhotometry.ColorIndex(planetId), out float r, out float g, out float b);
            Assert.Equal(1f, r);
            return new[] { r, g, b };
        }
    }
}
