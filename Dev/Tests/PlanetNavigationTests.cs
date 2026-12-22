using System;
using System.IO;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Navigational planets: the printed DE421 table (PlanetAlmanac), the
    /// topocentric place shared by the sky, the identification and the
    /// reduction, and the observation/save contract for CelestialBodyKind.Planet.
    /// Golden values: Skyfield 1.55 + JPL DE421 apparent place of date,
    /// GHA = GAST − RA on UT1 (Tools/solar-sight/build_planet_ephemeris.py).
    /// </summary>
    public sealed class PlanetNavigationTests
    {
        private static readonly string Data = Path.Combine(Directory.GetCurrentDirectory(), "Source", "Data");

        public PlanetNavigationTests()
        {
            Assert.True(PlanetAlmanac.Initialize(Data), PlanetAlmanac.LastError);
        }

        [Theory]
        [InlineData(0, 1940, 4, 20, 19, 30, 66.69023, 26.26355, 0.2137)]
        [InlineData(0, 1942, 11, 3, 7, 15, 295.74554, -12.89207, 0.0857)]
        [InlineData(1, 1941, 10, 9, 2, 40, 40.08901, 3.58279, 0.3548)]
        [InlineData(2, 1943, 2, 14, 21, 5, 352.64089, 22.81006, 0.0331)]
        [InlineData(3, 1944, 12, 1, 5, 50, 57.24895, 22.31052, 0.0179)]
        public void PrintedRule_MatchesDe421(int planet, int y, int mo, int d, int h, int mi,
            double ghaDeg, double decDeg, double hpArcMin)
        {
            var utc = new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc);
            Assert.True(PlanetAlmanac.TryPlace(planet, utc, out double gha, out double dec, out double hp));
            double dGha = ((gha - ghaDeg + 540.0) % 360.0 - 180.0) * 60.0 * Math.Cos(decDeg * Math.PI / 180.0);
            Assert.InRange(Math.Abs(dGha), 0.0, 0.15);
            Assert.InRange(Math.Abs(dec - decDeg) * 60.0, 0.0, 0.15);
            Assert.InRange(Math.Abs(hp - hpArcMin), 0.0, 0.02);

            // The sky/reduction path goes through RA = GAST − GHA and back.
            Assert.True(CelestialEphemeris.Compute(CelestialBody.Planet(planet), utc, out double ra, out double decRad));
            double ghaBack = (AstroMath.GastDeg(AstroMath.ToJulianDay(utc)) - ra * 180.0 / Math.PI + 720.0) % 360.0;
            Assert.InRange(Math.Abs(((ghaBack - gha + 540.0) % 360.0) - 180.0) * 60.0, 0.0, 1e-6);
            Assert.Equal(dec, decRad * 180.0 / Math.PI, 9);
        }

        [Fact]
        public void TamperedOrMissingPack_IsRejected()
        {
            string temporary = Path.Combine(Path.GetTempPath(), "rn-planet-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                Assert.False(PlanetAlmanac.Initialize(temporary));
                byte[] bytes = File.ReadAllBytes(Path.Combine(Data, PlanetAlmanac.FileName));
                bytes[100] ^= 1;
                File.WriteAllBytes(Path.Combine(temporary, PlanetAlmanac.FileName), bytes);
                Assert.False(PlanetAlmanac.Initialize(temporary));
                Assert.False(PlanetAlmanac.Loaded);
            }
            finally
            {
                Directory.Delete(temporary, true);
                Assert.True(PlanetAlmanac.Initialize(Data), PlanetAlmanac.LastError);
            }
        }

        [Fact]
        public void OutsideCampaign_FallsBackToTheoryAndUnknownPlanetFails()
        {
            var before = new DateTime(1938, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            Assert.False(PlanetAlmanac.TryPlace(0, before, out _, out _, out _));
            Assert.True(CelestialEphemeris.Compute(CelestialBody.Planet(0), before, out _, out _));
            Assert.True(CelestialBody.Planet(4).IsNone);
            var bad = new CelestialBody { Kind = CelestialBodyKind.Planet, Hip = 7 };
            Assert.False(CelestialEphemeris.Compute(bad, before, out _, out _));
        }

        [Fact]
        public void Venus_TopocentricShiftEqualsParallaxInAltitude()
        {
            // Venus near inferior conjunction, HP ≈ 0.5′: the observer place is
            // lower than the geocentric by HP × cos h.
            var utc = new DateTime(1940, 6, 20, 18, 0, 0, DateTimeKind.Utc);
            double lat = 45.0, lon = 0.0;
            Assert.True(PlanetAlmanac.TryPlace(0, utc, out _, out _, out double hp));
            Assert.InRange(hp, 0.4, 0.6);
            double lst = AstroMath.LstDeg(AstroMath.ToJulianDay(utc), lon);
            Assert.True(CelestialEphemeris.Compute(CelestialBody.Planet(0), utc, out double gRa, out double gDec));
            Assert.True(CelestialEphemeris.ComputeForObserver(CelestialBody.Planet(0), utc, lat, lon,
                out double tRa, out double tDec));
            AstroMath.RaDecToEnu(gRa, gDec, lst, lat, out double geoAlt, out _, out _, out _, out _);
            AstroMath.RaDecToEnu(tRa, tDec, lst, lat, out double topoAlt, out _, out _, out _, out _);
            double dropArcMin = (geoAlt - topoAlt) * 180.0 / Math.PI * 60.0;
            Assert.InRange(dropArcMin, hp * Math.Cos(geoAlt) - 0.01, hp * Math.Cos(geoAlt) + 0.01);
        }

        [Fact]
        public void Sight_AtTrueAltitude_GivesZeroInterceptAndHandReductionAgrees()
        {
            var utc = new DateTime(1940, 4, 20, 21, 15, 0, DateTimeKind.Utc); // evening star, Sun −11°
            double lat = 47.5, lon = -18.25;
            CelestialBody venus = CelestialBody.Planet(0);
            Assert.True(CelestialEphemeris.ComputeForObserver(venus, utc, lat, lon, out double ra, out double dec));
            double lst = AstroMath.LstDeg(AstroMath.ToJulianDay(utc), lon);
            AstroMath.RaDecToEnu(ra, dec, lst, lat, out double alt, out double az, out _, out _, out _);
            double ho = alt * 180.0 / Math.PI;
            Assert.InRange(ho, 10.0, 60.0);

            SextantObservation obs = RunningFixCalculator.BuildObservation(utc, ho, lat, lon, venus);
            Assert.Equal(CelestialBodyKind.Planet, obs.BodyKind);
            Assert.Equal(0, obs.BodyHip);
            Assert.InRange(Math.Abs(obs.InterceptNm), 0.0, 0.01);
            Assert.InRange(Math.Abs(obs.AzDeg - az * 180.0 / Math.PI), 0.0, 0.01);
            Assert.Equal(CelestialBodyKind.Planet, obs.ToBody().Kind);
            Assert.Equal("Venus", obs.ToBody().AsciiName);

            // Hand reduction from the printed rows: geocentric Hc minus P = HP·cos Hc.
            Assert.True(PlanetAlmanac.TryRows(0, utc, out PlanetAlmanacRows rows));
            double step = (rows.Gha1Deg - rows.Gha0Deg + 360.0) % 360.0;
            double gha = rows.Gha0Deg + rows.Fraction * step;
            double decHand = rows.Dec0Deg + rows.Fraction * (rows.Dec1Deg - rows.Dec0Deg);
            double lha = (gha + lon + 360.0) % 360.0;
            double r = Math.PI / 180.0;
            double hc = Math.Asin(Math.Sin(lat * r) * Math.Sin(decHand * r)
                + Math.Cos(lat * r) * Math.Cos(decHand * r) * Math.Cos(lha * r)) / r;
            double hcTopo = hc - rows.HpArcMin / 60.0 * Math.Cos(hc * r);
            Assert.InRange(Math.Abs(hcTopo - obs.HcDeg) * 60.0, 0.0, 0.05);
        }

        [Fact]
        public void PlanetIsGatedLikeAStar()
        {
            Assert.Equal(SightBlock.Low, SightabilityGate.Evaluate(CelestialBodyKind.Planet, 5.0, -12.0, 0.0));
            Assert.Equal(SightBlock.Daylight, SightabilityGate.Evaluate(CelestialBodyKind.Planet, 30.0, 10.0, 0.0));
            Assert.Equal(SightBlock.None, SightabilityGate.Evaluate(CelestialBodyKind.Planet, 30.0, -8.0, 0.0));
        }

        [Fact]
        public void PlanetSight_RoundTripsThroughTheSaveAndBadIndexIsRejected()
        {
            var utc = new DateTime(1943, 2, 14, 21, 5, 0, DateTimeKind.Utc);
            var state = new SextantSaveSnapshot
            {
                Observation1 = RunningFixCalculator.BuildObservation(utc, 40.0, 48.0, -15.0, CelestialBody.Planet(2)),
                Markers = new FixMarkerSnapshot(),
                Course = new CourseSampler().CaptureState()
            };
            state.Observation1.HoSampleCount = 1;
            string payload = SextantSaveCodec.Encode(state);
            Assert.True(SextantSaveCodec.TryDecode(payload, out SextantSaveSnapshot back, out string error), error);
            Assert.Equal(CelestialBodyKind.Planet, back.Observation1.BodyKind);
            Assert.Equal(2, back.Observation1.BodyHip);

            state.Observation1.BodyHip = 9;
            Assert.Throws<InvalidDataException>(() => SextantSaveCodec.Encode(state));
        }
    }
}
