using System;
using UBOAT.Mods.RadioNavigation;
using Xunit;

namespace RadioNavigation.Tests
{
    public class CelestialSizePolicyTests
    {
        [Fact]
        public void ResolveSunMeshSize_ProducesVisualScaledMainSkyDiscForUnitRadiusMesh()
        {
            // With meshExtent = 1.0, TOD_Sky draws 8 * 0.5 * tan(MeshSize/2) = 4 * tan(MeshSize/2).
            // Verify Main Camera renders physicalDiameterDeg * MainSkyVisualMultiplier (~1.05-1.08 deg).
            foreach (double physicalDeg in new[] { 0.524, 0.533, 0.542 })
            {
                float meshSize = CelestialSizePolicy.ResolveSunMeshSize(physicalDeg, 1.0f);
                double sunScale = 8.0 * Math.Tan(Math.PI / 360.0 * meshSize);
                double coreRadius = sunScale * 1.0 * CelestialSizePolicy.TodSunCoreFraction;
                double renderedDeg = 2.0 * Math.Atan(coreRadius) * 180.0 / Math.PI;
                Assert.Equal(physicalDeg * CelestialSizePolicy.MainSkyVisualMultiplier, renderedDeg, 4);
                Assert.InRange(meshSize, 0.255f, 0.275f);
            }
        }

        [Fact]
        public void ResolveMoonMeshSize_ProducesVisualScaledMainSkySphereForUnitRadiusMesh()
        {
            // With meshExtent = 1.0, TOD_Sky draws 4 * tan(MeshSize/2) sphere radius at distance 1.
            // Verify Main Camera renders physicalDiameterDeg * MainSkyVisualMultiplier (~0.98-1.13 deg).
            foreach (double physicalDeg in new[] { 0.491, 0.518, 0.563 })
            {
                float meshSize = CelestialSizePolicy.ResolveMoonMeshSize(physicalDeg, 1.0f);
                double moonScale = 4.0 * Math.Tan(Math.PI / 360.0 * meshSize);
                double renderedDeg = 2.0 * Math.Atan(moonScale * 1.0) * 180.0 / Math.PI;
                Assert.Equal(physicalDeg * CelestialSizePolicy.MainSkyVisualMultiplier, renderedDeg, 4);
                Assert.InRange(meshSize, 0.240f, 0.285f);
            }
        }

        [Fact]
        public void ResolveMeshSize_SanitizesInvalidDiametersAndExtents()
        {
            float defaultSun = CelestialSizePolicy.ResolveSunMeshSize(CelestialSizePolicy.DefaultSunDiameterDeg, 1.0f);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(double.NaN, 1.0f), 4);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(double.PositiveInfinity, 1.0f), 4);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(0.0, 1.0f), 4);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(-1.0, 1.0f), 4);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(CelestialSizePolicy.DefaultSunDiameterDeg, float.NaN), 4);
            Assert.Equal(defaultSun, CelestialSizePolicy.ResolveSunMeshSize(CelestialSizePolicy.DefaultSunDiameterDeg, 0.0f), 4);

            float minSun = CelestialSizePolicy.ResolveSunMeshSize(CelestialSizePolicy.MinSunDiameterDeg, 1.0f);
            float maxSun = CelestialSizePolicy.ResolveSunMeshSize(CelestialSizePolicy.MaxSunDiameterDeg, 1.0f);
            Assert.Equal(minSun, CelestialSizePolicy.ResolveSunMeshSize(0.10, 1.0f), 4);
            Assert.Equal(maxSun, CelestialSizePolicy.ResolveSunMeshSize(3.00, 1.0f), 4);

            float defaultMoon = CelestialSizePolicy.ResolveMoonMeshSize(CelestialSizePolicy.DefaultMoonDiameterDeg, 1.0f);
            Assert.Equal(defaultMoon, CelestialSizePolicy.ResolveMoonMeshSize(double.NaN, 1.0f), 4);
            Assert.Equal(defaultMoon, CelestialSizePolicy.ResolveMoonMeshSize(double.NegativeInfinity, 1.0f), 4);
            Assert.Equal(defaultMoon, CelestialSizePolicy.ResolveMoonMeshSize(0.0, 1.0f), 4);

            float minMoon = CelestialSizePolicy.ResolveMoonMeshSize(CelestialSizePolicy.MinMoonDiameterDeg, 1.0f);
            float maxMoon = CelestialSizePolicy.ResolveMoonMeshSize(CelestialSizePolicy.MaxMoonDiameterDeg, 1.0f);
            Assert.Equal(minMoon, CelestialSizePolicy.ResolveMoonMeshSize(0.10, 1.0f), 4);
            Assert.Equal(maxMoon, CelestialSizePolicy.ResolveMoonMeshSize(4.50, 1.0f), 4);
        }

        [Fact]
        public void ResolveMeshSize_TracksSeasonalAndTopocentricVariation()
        {
            double janJd = AstroMath.ToJulianDay(new DateTime(1942, 1, 3, 12, 0, 0, DateTimeKind.Utc));
            double julJd = AstroMath.ToJulianDay(new DateTime(1942, 7, 3, 12, 0, 0, DateTimeKind.Utc));

            float janSun = CelestialSizePolicy.ResolveSunMeshSize(SunDiscScale.AngularDiameterDeg(janJd), 1.0f);
            float julSun = CelestialSizePolicy.ResolveSunMeshSize(SunDiscScale.AngularDiameterDeg(julJd), 1.0f);
            Assert.True(janSun > julSun);

            float horizonMoon = CelestialSizePolicy.ResolveMoonMeshSize(MoonDiscScale.AngularDiameterDeg(janJd, 0.0), 1.0f);
            float zenithMoon = CelestialSizePolicy.ResolveMoonMeshSize(MoonDiscScale.AngularDiameterDeg(janJd, Math.PI * 0.5), 1.0f);
            Assert.True(zenithMoon > horizonMoon);
        }

        [Fact]
        public void ShouldApplyScale_FollowsPreference()
        {
            Assert.True(CelestialSizePolicy.ShouldApplyScale(true));
            Assert.False(CelestialSizePolicy.ShouldApplyScale(false));
        }
    }
}
