using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    // Running fix from two sun sights (F-Tafel "two observations with
    // Versetzung"): LOP1 -> transfer -> intersect LOP2 -> FIX. The primary
    // correctness criterion is the synthetic test: observations generated
    // from a known true position, algorithm sees only the displaced DR.
    public class SextantRunningFixTests
    {
        private static readonly DateTime SightTime =
            new DateTime(1941, 10, 14, 15, 21, 34, DateTimeKind.Utc);

        private const double TrueLat = 54.0;
        private const double TrueLon = 18.0;
        private const double DrLatOffsetDeg = 5.0 / 60.0;   // 5 NM north
        private const double DrLonOffsetDeg = 10.0 / 60.0;  // 10 NM east

        /// <summary>Sun Hc/Az at an arbitrary position and time (test-side
        /// ephemeris access, same AstroMath the mod uses).</summary>
        private static void SunHcAz(DateTime utc, double latDeg, double lonDeg,
            out double hcDeg, out double azDeg, out double decDeg,
            out double ghaAriesDeg, out double ghaSunDeg)
        {
            double jd = AstroMath.ToJulianDay(utc);
            ghaAriesDeg = RunningFixCalculator.Normalize360(AstroMath.GmstDeg(jd));
            double raRad, decRad;
            // TT/UT split (P1): the synthetic truth must mirror the production
            // path (SunRaDec on TT), else the fix error picks up ~0.6 NM.
            AstroMath.SunRaDec(jd + SunEphemerisCalibration.DeltaTSeconds / 86400.0,
                out raRad, out decRad);
            decDeg = decRad * 180.0 / Math.PI;
            ghaSunDeg = RunningFixCalculator.Normalize360(
                ghaAriesDeg - raRad * 180.0 / Math.PI);
            double altRad, azRad, e, n, u;
            AstroMath.RaDecToEnu(raRad, decRad, AstroMath.LstDeg(jd, lonDeg),
                latDeg, out altRad, out azRad, out e, out n, out u);
            hcDeg = altRad * 180.0 / Math.PI;
            azDeg = azRad * 180.0 / Math.PI;
        }

        private static SextantObservation ObservationFromTruth(DateTime utc,
            double truthLat, double truthLon, double drLat, double drLon)
        {
            double hc, az, dec, gamma, ghaSun;
            SunHcAz(utc, truthLat, truthLon, out hc, out az, out dec,
                out gamma, out ghaSun);
            // Perfect sight: Ho equals the true computed altitude.
            return RunningFixCalculator.BuildObservation(utc, hc, drLat, drLon);
        }

        /// <summary>Hc/Az of any body at an arbitrary position/time (test-side
        /// access to the same CelestialEphemeris the mod uses).</summary>
        private static void BodyHcAz(CelestialBody body, DateTime utc,
            double latDeg, double lonDeg, out double hcDeg, out double azDeg)
        {
            double jd = CelestialEphemeris.JdFor(body, utc);
            CelestialEphemeris.Compute(body, utc, out double raRad, out double decRad);
            AstroMath.RaDecToEnu(raRad, decRad, AstroMath.LstDeg(jd, lonDeg), latDeg,
                out double altRad, out double azRad, out _, out _, out _);
            hcDeg = altRad * 180.0 / Math.PI;
            azDeg = azRad * 180.0 / Math.PI;
        }

        private static SextantObservation ObservationFromTruth(CelestialBody body,
            DateTime utc, double truthLat, double truthLon, double drLat, double drLon)
        {
            double hc, az;
            BodyHcAz(body, utc, truthLat, truthLon, out hc, out az);
            return RunningFixCalculator.BuildObservation(utc, hc, drLat, drLon, body);
        }

        // ---- ephemeris fields (F-Tafel structure) --------------------------

        [Fact]
        public void ShaSun_NotZero_AndRoundtrip()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            Assert.NotEqual(0.0, obs.ShaBodyDeg, 6);
            double roundtrip = RunningFixCalculator.Normalize360(
                obs.GhaAriesDeg + obs.ShaBodyDeg);
            Assert.Equal(obs.GhaBodyDeg, roundtrip, 9);
        }

        [Fact]
        public void GhaSun_Equals_GhaAriesMinusRa()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            // Real relation: GHA = norm360(gamma - RA); SHA = norm360(GHA - gamma).
            double sha = RunningFixCalculator.Normalize360(
                obs.GhaBodyDeg - obs.GhaAriesDeg);
            Assert.Equal(obs.ShaBodyDeg, sha, 9);
        }

        [Fact]
        public void Lha_Equals_GhaSunPlusLambda()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            double lha = RunningFixCalculator.Normalize360(
                obs.GhaBodyDeg + obs.DrLonDeg);
            Assert.Equal(lha, obs.LhaDeg, 9);
        }

        [Fact]
        public void Quadrant_Rule_WestFor12_OstFor34()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            if (obs.Quadrant <= 2)
                Assert.True(obs.QuadrantWest);
            else
                Assert.False(obs.QuadrantWest);
            Assert.InRange(obs.Quadrant, 1, 4);
        }

        // ---- LOP direction (mirror traps) -----------------------------------

        [Fact]
        public void Lop_Az0_PositiveIntercept_GoesNorth()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs.AzDeg = 0.0;
            obs.HoDeg = obs.HcDeg + 10.0 / 60.0;
            LineOfPosition lop = RunningFixCalculator.BuildLopAt(obs, 0.0, 0.0);
            Assert.Equal(10.0 / 60.0, lop.TangentLatDeg, 9);
            Assert.Equal(0.0, lop.TangentLonDeg, 9);
        }

        [Fact]
        public void Lop_Az90_PositiveIntercept_GoesEast()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs.HoDeg = obs.HcDeg + 10.0 / 60.0;
            obs.AzDeg = 90.0;
            LineOfPosition lop = RunningFixCalculator.BuildLopAt(obs, 0.0, 0.0);
            Assert.Equal(0.0, lop.TangentLatDeg, 9);
            Assert.Equal(10.0 / 60.0, lop.TangentLonDeg, 9);
        }

        [Fact]
        public void Lop_Az270_PositiveIntercept_GoesWest()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs.HoDeg = obs.HcDeg + 10.0 / 60.0;
            obs.AzDeg = 270.0;
            LineOfPosition lop = RunningFixCalculator.BuildLopAt(obs, 0.0, 0.0);
            Assert.Equal(0.0, lop.TangentLatDeg, 9);
            Assert.Equal(-10.0 / 60.0, lop.TangentLonDeg, 9);
        }

        // ---- longitude conversion uses cos(latitude) ------------------------

        [Fact]
        public void Lop_LongitudeConversion_UsesCosLatitude()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 60.0, 18.0);
            obs.HoDeg = obs.HcDeg + 10.0 / 60.0;
            obs.AzDeg = 90.0;
            LineOfPosition lop = RunningFixCalculator.BuildLopAt(obs, 60.0, 18.0);
            double expectedDeg = 10.0 / (60.0 * Math.Cos(60.0 * Math.PI / 180.0));
            Assert.Equal(18.0 + expectedDeg, lop.TangentLonDeg, 9);
        }

        // ---- Versetzung ------------------------------------------------------

        [Fact]
        public void TranslateLop_CourseEast_ShiftsEast()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs.HoDeg = obs.HcDeg + 10.0 / 60.0;
            obs.AzDeg = 0.0;
            LineOfPosition lop = RunningFixCalculator.BuildLop(obs);
            lop = RunningFixCalculator.TranslateLop(lop, 90.0, 10.0);
            // Shift reference latitude is the tangent point itself (10 NM N).
            double expectedLon = 10.0 / (60.0 * Math.Cos(10.0 / 60.0 * Math.PI / 180.0));
            Assert.Equal(10.0 / 60.0, lop.TangentLatDeg, 9);
            Assert.Equal(expectedLon, lop.TangentLonDeg, 9);
        }

        [Fact]
        public void TranslateLop_CourseNorth_ShiftsNorth()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs.HoDeg = obs.HcDeg;
            obs.AzDeg = 90.0;
            LineOfPosition lop = RunningFixCalculator.BuildLop(obs);
            lop = RunningFixCalculator.TranslateLop(lop, 0.0, 10.0);
            Assert.Equal(10.0 / 60.0, lop.TangentLatDeg, 9);
            Assert.Equal(0.0, lop.TangentLonDeg, 9);
        }

        // ---- hand-computed intersection --------------------------------------

        [Fact]
        public void Intersect_HandCase_MatchesManualSolution()
        {
            // DR1 = (0,0), LOP1: Az=0, a=+10 -> tangent (0,10) NM, line E-W.
            // DR2 = 10 NM north, LOP2: Az=90, a=+5 -> tangent (5,10) NM, line N-S.
            // Fix = (5,10) NM -> lat 10/60 deg, lon 5/(60*cos) deg.
            // Pure geometry: synthetic azimuths are inconsistent with the real
            // ephemeris, so the refinement pass must not run here.
            SextantObservation obs1 = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs1.HoDeg = obs1.HcDeg + 10.0 / 60.0;
            obs1.AzDeg = 0.0;

            SextantObservation obs2 = RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(30), 30.0, 10.0 / 60.0, 0.0);
            obs2.HoDeg = obs2.HcDeg + 5.0 / 60.0;
            obs2.AzDeg = 90.0;

            double lat, lon;
            Assert.True(RunningFixCalculator.IntersectLops(
                RunningFixCalculator.BuildLop(obs1),
                RunningFixCalculator.BuildLop(obs2), out lat, out lon));
            Assert.Equal(10.0 / 60.0, lat, 6);
            Assert.Equal(5.0 / (60.0 * Math.Cos(10.0 / 60.0 * Math.PI / 180.0)),
                lon, 6);
        }

        // ---- synthetic running fix (primary criterion) ------------------------

        [Fact]
        public void SyntheticFix_StationaryTruth_ReturnsTruePosition()
        {
            // Truth at anchor; DR displaced 5 NM N / 10 NM E. Algorithm sees
            // only DR + sights; fix must recover the true position.
            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddMinutes(28);

            SextantObservation obs1 = ObservationFromTruth(t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(t2,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.True(calc.CalculateFix(out lat, out lon));

            double errNm = RunningFixCalculator.FixErrorNm(lat, lon, TrueLat, TrueLon);
            Assert.True(errNm < 0.05,
                string.Format("fix {0:F5},{1:F5} err {2:F4} NM", lat, lon, errNm));
        }

        [Fact]
        public void SyntheticFix_MovingTruth_UsesVersetzung()
        {
            // Truth steams 3.5 NM on course 45 over 30 min (7 kn); DR carries
            // the same offset at both sights; the calculator must transfer
            // LOP1 itself by the run between the recorded DR positions.
            double courseDeg = 45.0;
            double speedKn = 7.0;
            double dtHours = 0.5;
            double runNm = speedKn * dtHours;
            double dLat = runNm * Math.Cos(courseDeg * Math.PI / 180.0) / 60.0;
            double dLon = runNm * Math.Sin(courseDeg * Math.PI / 180.0) /
                (60.0 * Math.Cos(TrueLat * Math.PI / 180.0));

            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddHours(dtHours);

            SextantObservation obs1 = ObservationFromTruth(t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(t2,
                TrueLat + dLat, TrueLon + dLon,
                TrueLat + dLat + DrLatOffsetDeg, TrueLon + dLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.True(calc.CalculateFix(out lat, out lon));

            // Fix corresponds to the second sight's true position.
            double errNm = RunningFixCalculator.FixErrorNm(lat, lon,
                TrueLat + dLat, TrueLon + dLon);
            Assert.True(errNm < 0.05,
                string.Format("fix {0:F5},{1:F5} err {2:F4} NM", lat, lon, errNm));
        }

        [Fact]
        public void SyntheticFix_CourseChangeBetweenSights_TransfersByTheRunMadeGood()
        {
            // 3 NM north, then a turn and 3 NM east before the second sight.
            // The course/speed right before sight 2 (090°, 7.2 kn x 50 min =
            // 6 NM east) is not the run between the sights (045°, 4.24 NM).
            double dLat = 3.0 / 60.0;
            double dLon = 3.0 / (60.0 * Math.Cos((TrueLat + dLat) * Math.PI / 180.0));
            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddMinutes(50);

            SextantObservation obs1 = ObservationFromTruth(t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(t2,
                TrueLat + dLat, TrueLon + dLon,
                TrueLat + dLat + DrLatOffsetDeg, TrueLon + dLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.True(calc.CalculateFix(out lat, out lon));

            double errNm = RunningFixCalculator.FixErrorNm(lat, lon,
                TrueLat + dLat, TrueLon + dLon);
            Assert.True(errNm < 0.05,
                string.Format("fix {0:F5},{1:F5} err {2:F4} NM", lat, lon, errNm));
        }

        [Theory]
        [InlineData(-47.0, 170.0, -47.6, 171.4)]
        [InlineData(62.0, 179.2, 62.4, -179.55)]
        [InlineData(-25.0, 14.0, -24.25, 13.0)]
        public void DiagonalRun_TransfersAndRefinesAtTheRecordedPosition(
            double lat1, double lon1, double lat2, double lon2)
        {
            var first = ObservationFromTruth(SightTime, lat1, lon1, lat1, lon1);
            var second = ObservationFromTruth(SightTime.AddHours(4), lat2, lon2, lat2, lon2);
            RunningFixCalculator.RunBetween(first, second, out double course, out double run);
            var moved = RunningFixCalculator.TranslateLop(RunningFixCalculator.BuildLop(first), course, run);
            Assert.Equal(lat2, moved.TangentLatDeg, 8);
            Assert.Equal(lon2, moved.TangentLonDeg, 8);

            var calc = new RunningFixCalculator();
            calc.Record(first);
            calc.Record(second);
            Assert.True(calc.CalculateFix(out double lat, out double lon));
            Assert.InRange(RunningFixCalculator.DistanceNm(lat, lon, lat2, lon2), 0, 1e-6);
        }

        [Fact]
        public void RunBetween_IsTheDrDifferenceAndZeroForTheSameDr()
        {
            SextantObservation a = RunningFixCalculator.BuildObservation(SightTime, 30.0, 54.0, 18.0);
            SextantObservation b = RunningFixCalculator.BuildObservation(SightTime.AddHours(1), 30.0,
                54.0 + 4.0 / 60.0, 18.0 + 3.0 / (60.0 * Math.Cos((54.0 + 2.0 / 60.0) * Math.PI / 180.0)));
            RunningFixCalculator.RunBetween(a, b, out double course, out double run);
            Assert.Equal(5.0, run, 9);
            Assert.Equal(Math.Atan2(3.0, 4.0) * 180.0 / Math.PI, course, 9);
            RunningFixCalculator.RunBetween(b, a, out double back, out double runBack);
            Assert.Equal(5.0, runBack, 9);
            Assert.Equal(course + 180.0, back, 9);
            RunningFixCalculator.RunBetween(a, a, out _, out double none);
            Assert.Equal(0.0, none);
        }

        // ---- degenerate cases and lifecycle -----------------------------------

        [Theory]
        [InlineData(0.2, false)]
        [InlineData(179.8, false)]
        [InlineData(0.9999, false)]
        [InlineData(1.0, true)]
        [InlineData(179.0, true)]
        public void CrossingThresholdAppliesToTheSolver(double separation, bool expected)
        {
            var calc = new RunningFixCalculator();
            calc.Record(new SextantObservation { AzDeg = 0, HoDeg = 30, HcDeg = 30 });
            calc.Record(new SextantObservation { AzDeg = separation, HoDeg = 30, HcDeg = 30 });
            Assert.Equal(expected, calc.CalculateFix(1, out _, out _));
            calc.Record(new SextantObservation { AzDeg = 0, HoDeg = 30, HcDeg = 30 });
            Assert.Equal(expected, calc.CalculateTriangleFix(1, out _));
        }

        [Theory]
        [InlineData(90, 30, 30)]
        [InlineData(-90, 30, 30)]
        [InlineData(45, 90, 90)]
        [InlineData(45, 89.9999991462, 90)]
        [InlineData(45, 89, 90.01)]
        public void UndefinedAzimuthOrImpossibleAltitudeCannotProduceFix(double lat, double hc, double ho)
        {
            var calc = new RunningFixCalculator();
            calc.Record(new SextantObservation { DrLatDeg = lat, AzDeg = 0, HcDeg = hc, HoDeg = ho });
            calc.Record(new SextantObservation { DrLatDeg = lat, AzDeg = 90, HcDeg = 30, HoDeg = 30 });
            Assert.False(calc.CalculateFix(1, out _, out _));
        }

        [Fact]
        public void ParallelLops_CannotSolve()
        {
            SextantObservation obs1 = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, 0.0, 0.0);
            obs1.AzDeg = 0.0;
            SextantObservation obs2 = RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(30), 30.0, 1.0, 0.0);
            obs2.AzDeg = 0.0;

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.False(calc.CalculateFix(out lat, out lon));
        }

        [Fact]
        public void Record_Sequence_KeepsFirstTwo_PinsThirdSlot()
        {
            RunningFixCalculator calc = new RunningFixCalculator();
            Assert.False(calc.CanSolve);

            SextantObservation o1 = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            calc.Record(o1);
            Assert.False(calc.CanSolve);
            Assert.Same(o1, calc.Observation1);

            SextantObservation o2 = RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(30), 30.0, TrueLat, TrueLon);
            calc.Record(o2);
            Assert.True(calc.CanSolve);
            Assert.Same(o2, calc.Observation2);
            Assert.False(calc.HasThird);

            // P6: the third sight fills its own slot (cocked hat); the first
            // two stay pinned so the Versetzung baseline is stable.
            SextantObservation o3 = RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(60), 30.0, TrueLat, TrueLon);
            calc.Record(o3);
            Assert.Same(o3, calc.Observation3);
            Assert.Same(o1, calc.Observation1);
            Assert.Same(o2, calc.Observation2);
            Assert.True(calc.HasThird);

            // A fourth sight replaces the third (first two still pinned).
            SextantObservation o4 = RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(90), 30.0, TrueLat, TrueLon);
            calc.Record(o4);
            Assert.Same(o4, calc.Observation3);
            Assert.Same(o1, calc.Observation1);
            Assert.Same(o2, calc.Observation2);
        }

        [Fact]
        public void Reset_ClearsSeries()
        {
            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon));
            calc.Record(RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(30), 30.0, TrueLat, TrueLon));
            calc.Record(RunningFixCalculator.BuildObservation(
                SightTime.AddMinutes(60), 30.0, TrueLat, TrueLon));
            Assert.True(calc.CanSolve);
            Assert.True(calc.HasThird);

            calc.Reset();
            Assert.False(calc.CanSolve);
            Assert.False(calc.HasThird);
            Assert.Null(calc.Observation1);
            Assert.Null(calc.Observation2);
            Assert.Null(calc.Observation3);
        }

        [Fact]
        public void SecondIteration_DoesNotWorsenFix()
        {
            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddMinutes(28);
            SextantObservation obs1 = ObservationFromTruth(t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(t2,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);

            double lat1, lon1, lat2, lon2;
            Assert.True(calc.CalculateFix(1, out lat1, out lon1));
            Assert.True(calc.CalculateFix(2, out lat2, out lon2));

            double err1 = RunningFixCalculator.FixErrorNm(lat1, lon1, TrueLat, TrueLon);
            double err2 = RunningFixCalculator.FixErrorNm(lat2, lon2, TrueLat, TrueLon);
            Assert.True(err2 <= err1 + 1e-6,
                string.Format("iter1 {0:F5} NM, iter2 {1:F5} NM", err1, err2));
        }

        [Fact]
        public void FixErrorNm_Haversine_Sane()
        {
            // 1 degree of latitude = 60 NM.
            double err = RunningFixCalculator.FixErrorNm(54.0, 18.0, 55.0, 18.0);
            Assert.Equal(60.0, err, 1);
        }

        // ---- crossing angle (geometry quality) --------------------------------

        private static SextantObservation SightWithAzimuth(double azDeg)
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon);
            obs.AzDeg = azDeg;
            return obs;
        }

        [Fact]
        public void CrossingAngle_InGameCase_149Vs165_Is16()
        {
            double angle = RunningFixCalculator.CrossingAngleDeg(
                SightWithAzimuth(149.0), SightWithAzimuth(165.2));
            Assert.Equal(16.2, angle, 6);
        }

        [Fact]
        public void CrossingAngle_WrapsThrough180()
        {
            // 5° and 175°: lines are undirected, so the crossing is 10°.
            double angle = RunningFixCalculator.CrossingAngleDeg(
                SightWithAzimuth(5.0), SightWithAzimuth(175.0));
            Assert.Equal(10.0, angle, 6);
        }

        [Fact]
        public void CrossingAngle_Perpendicular_Is45()
        {
            double angle = RunningFixCalculator.CrossingAngleDeg(
                SightWithAzimuth(20.0), SightWithAzimuth(65.0));
            Assert.Equal(45.0, angle, 6);
        }

        [Fact]
        public void IsCrossingUsable_Threshold_IsOneDegree()
        {
            Assert.Equal(1.0, RunningFixCalculator.MinUsableCrossingAngleDeg, 9);
            Assert.True(RunningFixCalculator.IsCrossingUsable(1.0));
            Assert.True(RunningFixCalculator.IsCrossingUsable(15.0));
            Assert.False(RunningFixCalculator.IsCrossingUsable(0.99));
        }

        // ---- body-aware observations (SEXTANT_PLAN v2.2) ----------------------

        [Fact]
        public void BuildObservation_StarBody_UsesCatalogRaDec()
        {
            CelestialBody vega = CelestialBody.Star(91262, "Vega");
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon, vega);

            Assert.Equal(CelestialBodyKind.Star, obs.BodyKind);
            Assert.Equal(91262, obs.BodyHip);
            Assert.Equal("Vega", obs.BodyName);
            // SHA = norm(gamma - RA - gamma) = norm(-RA) for any body.
            Assert.Equal(RunningFixCalculator.Normalize360(-obs.BodyRaDeg),
                obs.ShaBodyDeg, 6);
            Assert.Equal(obs.BodyDecDeg, obs.DecDeg, 9);
        }

        [Fact]
        public void BuildObservation_MoonBody_MarkedAndFinite()
        {
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon, CelestialBody.Moon());

            Assert.Equal(CelestialBodyKind.Moon, obs.BodyKind);
            Assert.Equal("Moon", obs.ToBody().AsciiName);
            Assert.False(double.IsNaN(obs.BodyRaDeg) || double.IsInfinity(obs.BodyRaDeg));
            Assert.False(double.IsNaN(obs.BodyDecDeg) || double.IsInfinity(obs.BodyDecDeg));
        }

        [Fact]
        public void RecomputeHcAz_Star_RoundTripsAtSamePosition()
        {
            // The refinement pass must use the frozen BodyRa/BodyDec: at the
            // same assumed position the recomputed Hc/Az equal the record.
            CelestialBody vega = CelestialBody.Star(91262, "Vega");
            SextantObservation obs = RunningFixCalculator.BuildObservation(
                SightTime, 30.0, TrueLat, TrueLon, vega);

            double hc, az;
            RunningFixCalculator.RecomputeHcAz(obs, TrueLat, TrueLon, out hc, out az);
            Assert.Equal(obs.HcDeg, hc, 9);
            Assert.Equal(obs.AzDeg, az, 9);
        }

        [Fact]
        public void SyntheticFix_TwoStars_Simultaneous_ReturnsTruePosition()
        {
            // Two nav stars sighted two minutes apart (no transfer). The
            // algorithm sees only the displaced DR and must recover truth.
            CelestialBody vega = CelestialBody.Star(91262, "Vega");
            CelestialBody sirius = CelestialBody.Star(32349, "Sirius");
            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddMinutes(2);

            SextantObservation obs1 = ObservationFromTruth(vega, t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(sirius, t2,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.True(calc.CalculateFix(out lat, out lon));

            double errNm = RunningFixCalculator.FixErrorNm(lat, lon, TrueLat, TrueLon);
            Assert.True(errNm < 0.05,
                string.Format("fix {0:F5},{1:F5} err {2:F4} NM", lat, lon, errNm));
        }

        [Fact]
        public void SyntheticFix_MixedBodies_UsesVersetzung()
        {
            // Sun first, then a star after a run: the two sights come from
            // different ephemeris routes (calibrated vs plain) but the fix
            // still recovers the second sight's true position.
            double courseDeg = 90.0;
            double speedKn = 6.0;
            double dtHours = 0.5;
            double runNm = speedKn * dtHours;
            double dLat = runNm * Math.Cos(courseDeg * Math.PI / 180.0) / 60.0;
            double dLon = runNm * Math.Sin(courseDeg * Math.PI / 180.0) /
                (60.0 * Math.Cos(TrueLat * Math.PI / 180.0));

            DateTime t1 = SightTime;
            DateTime t2 = SightTime.AddHours(dtHours);

            SextantObservation obs1 = ObservationFromTruth(CelestialBody.Sun(), t1,
                TrueLat, TrueLon, TrueLat + DrLatOffsetDeg, TrueLon + DrLonOffsetDeg);
            SextantObservation obs2 = ObservationFromTruth(CelestialBody.Star(91262, "Vega"), t2,
                TrueLat + dLat, TrueLon + dLon,
                TrueLat + dLat + DrLatOffsetDeg, TrueLon + dLon + DrLonOffsetDeg);

            RunningFixCalculator calc = new RunningFixCalculator();
            calc.Record(obs1);
            calc.Record(obs2);
            double lat, lon;
            Assert.True(calc.CalculateFix(out lat, out lon));

            double errNm = RunningFixCalculator.FixErrorNm(lat, lon,
                TrueLat + dLat, TrueLon + dLon);
            Assert.True(errNm < 0.05,
                string.Format("fix {0:F5},{1:F5} err {2:F4} NM", lat, lon, errNm));
        }

        [Fact]
        public void AntimeridianFix_And_AntipodalDistance_StayFiniteAndWrapped()
        {
            // Antipodal points must never produce NaN via Math.Sqrt(1.0 - a) when a > 1.0.
            double antipodal = RunningFixCalculator.DistanceNm(0.0, 0.0, 0.0, 180.0);
            Assert.False(double.IsNaN(antipodal));
            Assert.True(antipodal > 10700.0);

            // LOPs straddling +-180 deg must intersect across the dateline, not 359.8 deg away.
            var lop1 = new LineOfPosition
            {
                TangentLatDeg = 10.0,
                TangentLonDeg = 179.95,
                AzDeg = 90.0
            };
            var lop2 = new LineOfPosition
            {
                TangentLatDeg = 10.05,
                TangentLonDeg = -179.95,
                AzDeg = 0.0
            };
            Assert.True(RunningFixCalculator.IntersectLops(lop1, lop2, out double fixLat, out double fixLon));
            Assert.InRange(Math.Abs(fixLat - 10.05), 0.0, 0.01);
            Assert.InRange(Math.Abs(Math.Abs(fixLon) - 179.95), 0.0, 0.01);
        }
    }
}
