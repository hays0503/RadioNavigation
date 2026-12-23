using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Planets as points of light, on 20 December 1941 at 18:00 UT, 48.26 N
    /// 15.75 W: all four are up. Altitude, azimuth and magnitude come from JPL
    /// Horizons (DE441, topocentric, airless).
    /// </summary>
    public sealed class SkyPointsTests
    {
        private const double Rad2Deg = 180.0 / Math.PI;

        private static SkyView Evening(double hoursLater = 0.0)
        {
            DateTime utc = new DateTime(1941, 12, 20, 18, 0, 0, DateTimeKind.Utc).AddHours(hoursLater);
            return new SkyView
            {
                Utc = utc,
                LatDeg = 48.26f,
                LonDeg = -15.75f,
                LstDeg = AstroMath.LstDeg(AstroMath.ToJulianDay(utc), -15.75),
                LimitingMag = 6.0,
                Adaptation = 1f
            };
        }

        [Theory]
        [InlineData(0, 18.674, 208.366, -4.842)]
        [InlineData(1, 40.279, 131.667, -0.527)]
        [InlineData(2, 15.963, 74.712, -2.790)]
        [InlineData(3, 26.827, 95.542, -0.142)]
        public void Planet_HasThePlaceAndLightOfTheDay(int planetId, double altDeg, double azDeg, double vmag)
        {
            Assert.True(SkyPoints.TryPlanet(planetId, Evening(), out SkyPoint point));

            double alt = Math.Asin(point.Up) * Rad2Deg;
            double az = (Math.Atan2(point.East, point.North) * Rad2Deg + 360.0) % 360.0;
            Assert.InRange(alt, altDeg - 0.01, altDeg + 0.01);
            Assert.InRange(az, azDeg - 0.01, azDeg + 0.01);

            // Dimmed by the air like a star, with the boost of a navigation star.
            StarBrightness.BrightnessFor((float)(vmag + AtmosphericExtinction.MagnitudeLoss(altDeg)), true,
                out float size, out float alpha);
            Assert.InRange(point.SizePx, size - 0.3f, size + 0.3f);
            Assert.InRange(point.Alpha, alpha - 0.03f, alpha + 0.03f);
        }

        [Fact]
        public void VenusAndJupiter_AreLargerThanSiriusWouldBeInTheirPlace()
        {
            Assert.InRange(SizeAgainstSirius(0), 1.2, 1.35);
            Assert.InRange(SizeAgainstSirius(2), 1.05, 1.15);
        }

        private static double SizeAgainstSirius(int planetId)
        {
            SkyView view = Evening();
            Assert.True(SkyPoints.TryPlanet(planetId, view, out SkyPoint planet));
            Assert.True(CelestialEphemeris.ComputeForObserver(CelestialBody.Planet(planetId), view.Utc,
                view.LatDeg, view.LonDeg, out double ra, out double dec));
            Assert.True(SkyPoints.TryProject(ra, dec, -1.46f, 0f, true, view, out SkyPoint sirius));
            Assert.Equal(1f, planet.Alpha);
            return planet.SizePx / sirius.SizePx;
        }

        [Fact]
        public void Planet_BelowTheHorizonOrUnknown_IsNotDrawn()
        {
            SkyView south = Evening();
            south.LatDeg = -80f;
            Assert.False(SkyPoints.TryPlanet(2, south, out _));
            Assert.False(SkyPoints.TryPlanet(CelestialBody.PlanetCount, Evening(), out _));
        }

        [Fact]
        public void LowPlanet_FadesAndReddensLikeALowStar()
        {
            Assert.True(SkyPoints.TryPlanet(0, Evening(), out SkyPoint high));
            Assert.True(SkyPoints.TryPlanet(0, Evening(2.0), out SkyPoint low));

            double alt = Math.Asin(low.Up) * Rad2Deg;
            Assert.InRange(alt, 3.0, 8.0);
            Assert.Equal(AtmosphericExtinction.HorizonFade(alt), low.Alpha, 4);
            Assert.True(low.SizePx < high.SizePx && low.B < high.B);
        }

        [Fact]
        public void Light_FollowsTheSkyAndTheEye()
        {
            SkyView view = Evening();
            Assert.True(SkyPoints.TryPlanet(1, view, out SkyPoint clear));

            view.Adaptation = 0.5f;
            Assert.True(SkyPoints.TryPlanet(1, view, out SkyPoint dazzled));
            Assert.Equal(clear.Alpha * 0.5f, dazzled.Alpha, 5);
            Assert.Equal(clear.SizePx, dazzled.SizePx);

            view = Evening();
            view.LimitingMag = 0.0;
            Assert.True(SkyPoints.TryPlanet(1, view, out SkyPoint brightSky));
            view.Fogginess = 1f;
            Assert.True(SkyPoints.TryPlanet(1, view, out SkyPoint fog));
            Assert.True(brightSky.Alpha < clear.Alpha && fog.Alpha < brightSky.Alpha);

            view.LimitingMag = -2.0;
            Assert.False(SkyPoints.TryPlanet(1, view, out _));
        }
    }
}
