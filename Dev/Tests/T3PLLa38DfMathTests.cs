using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class T3PLLa38DfMathTests
    {
        [Theory]
        [InlineData(true, 6.649f, 0f)]
        [InlineData(true, 5.30f, 0f)]
        [InlineData(false, 5.30f, 0f)]
        [InlineData(false, 6.60f, 0f)]
        [InlineData(false, 6.649f, 133f)]
        public void IntegratedLoopKeepsSlotAngleUntilDeploymentCompletes(bool hidden, float mountY, float expected)
        {
            Assert.Equal(expected, T3PLLa38DfMath.ResolveIntegratedLoopAngle(hidden, mountY, 133f));
        }

        [Fact]
        public void IntegratedLoopSlewsToSlotAndHoldsItUntilClearingTheGuide()
        {
            bool aligning = false;
            float angle = T3PLLa38DfMath.StepIntegratedLoopVisualAngle(true, 6.649f, 270f, 270f, true, ref aligning, 0.25f);
            Assert.Equal(315f, angle);
            angle = T3PLLa38DfMath.StepIntegratedLoopVisualAngle(true, 6.649f, 270f, angle, true, ref aligning, 0.25f);
            Assert.Equal(0f, angle);
            angle = T3PLLa38DfMath.StepIntegratedLoopVisualAngle(false, 6.6f, 270f, angle, true, ref aligning, 1f);
            Assert.Equal(0f, angle);
            angle = T3PLLa38DfMath.StepIntegratedLoopVisualAngle(false, 6.649f, 270f, angle, true, ref aligning, 0.25f);
            Assert.Equal(315f, angle);
        }

        [Fact]
        public void IntegratedLoopBelowGuideSnapsToExactSlotIfDescentAlreadyStarted()
        {
            bool aligning = false;
            Assert.Equal(0f, T3PLLa38DfMath.StepIntegratedLoopVisualAngle(true, 6.6f, 90f, 90f, true, ref aligning, 0f));
        }

        [Theory]
        [InlineData(false, 0f, 1, 1f)]
        [InlineData(false, 2f, 1, 1f)]
        [InlineData(false, 3.6f, 1, 0.18f)]
        [InlineData(false, 7f, 1, 0f)]
        [InlineData(false, 8.5f, 0, 0f)]
        [InlineData(false, 5.5f, 4, 0f)]
        [InlineData(true, 0f, 1, 0f)]
        public void LoopDepthGainMatchesBandAndStowBoundaries(bool stowed, float depth, int bandIndex, float expected)
        {
            Assert.Equal(expected, T3PLLa38DfMath.ComputeLoopDepthGainFactor(stowed, depth, bandIndex), 4);
        }

        [Fact]
        public void ComputeDfGain_Rundempfang_AlwaysOmnidirectionalOne()
        {
            var state = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = true,
                SeiteMode = false,
                ReglerPeilenDeg = 0f,
                ReglerSeiteDeg = 0f,
                CoverAntennaOpen = false,
                BandIndex = 1,
                LoopRelativeDeg = 123f,
                ShipCourseDeg = 47f
            };

            Assert.Equal(1f, T3PLLa38DfMath.ComputeDfGain(state, 0f), 4);
            Assert.Equal(1f, T3PLLa38DfMath.ComputeDfGain(state, 285f), 4);
        }

        [Fact]
        public void ComputeDfGain_Peilen_FigureEightNullsAndTrubungCollapse()
        {
            float bandOptRegler = FindCompensatingReglerAngle(45f, 1);
            var aligned = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = false,
                ReglerPeilenDeg = bandOptRegler,
                ReglerSeiteDeg = 60f,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = 45f,
                ShipCourseDeg = 100f // True bearing = 145 deg
            };

            float gainAt0 = T3PLLa38DfMath.ComputeDfGain(aligned, 145f);
            float gainAt180 = T3PLLa38DfMath.ComputeDfGain(aligned, 325f);
            float gainAt90 = T3PLLa38DfMath.ComputeDfGain(aligned, 235f);

            Assert.True(gainAt0 < 0.02f, "Expected sharp null at 0 deg error, got " + gainAt0);
            Assert.True(gainAt180 < 0.02f, "Expected figure-8 reciprocal null at 180 deg, got " + gainAt180);
            Assert.True(gainAt90 > 0.95f, "Expected broadbeam max near 90 deg, got " + gainAt90);

            // Misadjusted Regler Peilen blurs the minimum noticeably compared to compensated zero.
            Assert.Equal(60f, T3PLLa38ControlMath.ReglerPeilenMaxDeg, 2);
            var uncompensated = aligned;
            uncompensated.ReglerPeilenDeg = -60f;
            float blurredNull = T3PLLa38DfMath.ComputeDfGain(uncompensated, 145f);
            Assert.True(blurredNull > 0.25f, "Uncompensated Trubung should blur minimum, got " + blurredNull);
        }

        [Fact]
        public void ComputeDfGain_Seite_CardioidResolvesAmbiguityAndHonorsAntennaHatch()
        {
            float optDeg = OptimumSeiteDegreesForBand(1);
            var openState = new T3PLLa38DfSnapshot
            {
                RundEmpfangOn = false,
                SeiteMode = true,
                ReglerPeilenDeg = 0f,
                ReglerSeiteDeg = optDeg,
                CoverAntennaOpen = true,
                BandIndex = 1,
                LoopRelativeDeg = 35f,
                ShipCourseDeg = 310f // True = 345 deg
            };

            float frontGain = T3PLLa38DfMath.ComputeDfGain(openState, 345f);
            float backGain = T3PLLa38DfMath.ComputeDfGain(openState, 165f);
            Assert.Equal(1.0f, frontGain, 3);
            Assert.True(backGain < 0.08f, "Cardioid should reject reciprocal 180 deg direction, got " + backGain);

            // Off-optimum Regler Seite weakens rejection
            var detuned = openState;
            detuned.ReglerSeiteDeg = T3PLLa38ControlMath.ReglerSeiteMaxDeg;
            float detunedBack = T3PLLa38DfMath.ComputeDfGain(detuned, 165f);
            Assert.True(detunedBack > 0.45f, "Detuned Regler Seite should degrade cardioid contrast");

            // Closed Cover_Top_Antenna weakens cardioid sense injection ~3-4x
            var closedHatch = openState;
            closedHatch.CoverAntennaOpen = false;
            float closedBack = T3PLLa38DfMath.ComputeDfGain(closedHatch, 165f);
            Assert.True(closedBack > 0.50f, "Closed antenna hatch should leave weak cardioid rejection");
        }

        [Fact]
        public void HeadingAndBearingWrapAround_MatchAnschutzKinematics()
        {
            // Gyrocompass.Indication = -90 means ship bow faces +90 deg East.
            Assert.Equal(90f, T3PLLa38DfMath.GyroIndicationToTrueHeadingDeg(-90f), 2);
            Assert.Equal(310f, T3PLLa38DfMath.GyroIndicationToTrueHeadingDeg(-310f), 2);
            Assert.Equal(310f, T3PLLa38DfMath.GyroIndicationToTrueHeadingDeg(50f), 2);

            Assert.Equal(345f, T3PLLa38DfMath.ComputeTrueBearingDeg(310f, 35f), 2);
            Assert.Equal(15f, T3PLLa38DfMath.ComputeTrueBearingDeg(350f, 25f), 2);
        }

        [Fact]
        public void InputModifiersAndReadoutFormatting_MatchSpec()
        {
            Assert.Equal(0.25f, T3PLLa38DfMath.ComputeInputSpeedMultiplier(true, false), 3);
            Assert.Equal(3.0f, T3PLLa38DfMath.ComputeInputSpeedMultiplier(false, true), 3);
            Assert.Equal(1.0f, T3PLLa38DfMath.ComputeInputSpeedMultiplier(false, false), 3);
            Assert.Equal(1.0f, T3PLLa38DfMath.ComputeInputSpeedMultiplier(true, true), 3);

            Assert.Equal(2.0f, T3PLLa38DfMath.ComputeLoopStepDeg(0.1f * 0.45f * 1.0f, true), 4);
            Assert.Equal(0.5f, T3PLLa38DfMath.ComputeLoopStepDeg(0.1f * 0.45f * 0.25f, true), 4);
            Assert.Equal(6.0f, T3PLLa38DfMath.ComputeLoopStepDeg(0.1f * 0.45f * 3.0f, true), 4);
            Assert.Equal(16.0f, T3PLLa38DfMath.ComputeLoopStepDeg(0.1f, false), 4);

            Assert.Equal(
                "Пеленгатор — КУ: 042.5° | Курс: 287.0° | ИП: 329.5°",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "Russian"));
            Assert.Equal(
                "DF Loop — Rel: 042.5° | Hdg: 287.0° | True: 329.5°",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "English"));
        }

        [Fact]
        public void BandNoiseProfiles_DifferDistinctlyAcrossBandsOneToFive()
        {
            T3BandNoiseProfile p1 = T3PLLa38DfMath.ComputeBandNoiseProfile(0);
            T3BandNoiseProfile p3 = T3PLLa38DfMath.ComputeBandNoiseProfile(2);
            T3BandNoiseProfile p5 = T3PLLa38DfMath.ComputeBandNoiseProfile(4);

            Assert.True(p1.LowPassCutoffHz < p3.LowPassCutoffHz && p3.LowPassCutoffHz < p5.LowPassCutoffHz);
            Assert.True(p1.HighHissMix < p3.HighHissMix && p3.HighHissMix < p5.HighHissMix);
            Assert.True(p3.CrackleAmplitude > p1.CrackleAmplitude);
        }

        [Fact]
        public void ExteriorAntennaScoring_PrefersLoopFrameAndRejectsInteriorOrWires()
        {
            int loopScore = T3PLLa38DfMath.ComputeExteriorAntennaCandidateScore("Peilrahmen_Loop_Pivot", false, false);
            int wireScore = T3PLLa38DfMath.ComputeExteriorAntennaCandidateScore("Loop_Antenna_Wire", false, false);
            int interiorScore = T3PLLa38DfMath.ComputeExteriorAntennaCandidateScore("Peilrahmen_Loop_Pivot", true, false);
            int rootScore = T3PLLa38DfMath.ComputeExteriorAntennaCandidateScore("PlayerUboat", false, true);

            Assert.True(loopScore >= 120);
            Assert.True(wireScore < 0);
            Assert.True(interiorScore < 0);
            Assert.True(rootScore < 0);

            Assert.False(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Peilrahmen_Loop_Pivot", false, false, false, false, false));
            Assert.False(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Peilrahmen_Loop_Pivot", false, false, false, false, true, false, false));
            Assert.True(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Peilrahmen_Loop_Pivot", false, false, false, false, true, false, true));
            Assert.False(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Antenna_Mount", false, false, false, true, false));
            Assert.True(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Antenna_Rotor", false, false, false, true, false));
            Assert.False(T3PLLa38DfMath.IsSafeExteriorLoopTarget("RadioDirectionFinder", false, false, true, true, true));
            Assert.False(T3PLLa38DfMath.IsSafeExteriorLoopTarget("RadioDirectionFinder", false, false, true, false, false));
            Assert.True(T3PLLa38DfMath.IsSafeExteriorLoopTarget("Peilrahmen_Loop", false, false, true, true, false));
        }

        [Fact]
        public void SelectBestExteriorLoopCandidate_RejectsPlainAntennaAndNestedDeviceSelectsPivot()
        {
            var unsafeOnly = new[]
            {
                new ExteriorLoopCandidateInfo
                {
                    Name = "Nested_Device_Rotor",
                    IsDeviceRoot = true,
                    HasOwnRenderer = true,
                    HasChildCandidates = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Antenna_Mount",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Cable",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Loop_Pivot",
                    UnderInterior = true,
                    HasOwnRenderer = true
                }
            };
            Assert.Equal(-1, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(unsafeOnly, 19));

            var withRotor = new[]
            {
                unsafeOnly[0],
                unsafeOnly[1],
                new ExteriorLoopCandidateInfo
                {
                    Name = "Antenna_Rotor",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                }
            };
            Assert.Equal(2, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(withRotor, 19));
            Assert.Equal(-1, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(withRotor, 89));

            var withLoopAndRotor = new[]
            {
                withRotor[2],
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Pivot",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                }
            };
            Assert.Equal(1, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(withLoopAndRotor, 19));

            // Audit #3 counterexamples: static DF_Loop_Mount, multi-child non-pivot Peilrahmen_Assembly,
            // ancestor wrapper with Device descendant, and Device+childMount all rejected; single leaf mesh accepted.
            var counterexamples = new[]
            {
                new ExteriorLoopCandidateInfo
                {
                    Name = "DF_Loop_Mount",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Assembly",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false,
                    HasChildCandidates = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "DirectionFinder_Wrapper",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false,
                    HasChildCandidates = true,
                    HasDeviceDescendant = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "RadioDirectionFinder",
                    IsDeviceRoot = true,
                    HasOwnRenderer = true,
                    HasChildCandidates = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "DirectionFinder_Housing",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "DF_Loop_Cover",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "DF_Loop_Dummy",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Loop_Pivot",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false,
                    HasChildCandidates = false,
                    HasChildRenderer = false
                },
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Loop_Pivot",
                    IsDeviceRoot = false,
                    HasOwnRenderer = false,
                    HasChildCandidates = true,
                    HasChildRenderer = false
                }
            };
            Assert.Equal(-1, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(counterexamples, 19));

            var mountVsRotor = new[]
            {
                counterexamples[0],
                counterexamples[1],
                new ExteriorLoopCandidateInfo
                {
                    Name = "Antenna_Rotor",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true
                }
            };
            Assert.Equal(2, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(mountVsRotor, 19));

            var singleLeafLoop = new[]
            {
                counterexamples[0],
                new ExteriorLoopCandidateInfo
                {
                    Name = "Peilrahmen_Loop",
                    IsDeviceRoot = false,
                    HasOwnRenderer = true,
                    HasChildCandidates = false
                }
            };
            Assert.Equal(1, T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(singleLeafLoop, 89));
        }

        [Fact]
        public void CompassRoseKinematics_AlignsHeadingUnderLubberAndTrueBearingUnderNeedle()
        {
            float[] headings = { 0f, 90f, 180f, 270f, 350f };
            float[] loops = { 0f, 35f, 180f, 315f };
            foreach (float hdg in headings)
            {
                float roseYaw = T3PLLa38DfMath.ComputeCompassRoseLocalYawDeg(hdg);
                // Heading degree under top 0 deg lubber (needleLocal = 0) equals ship heading.
                Assert.Equal(hdg, T3PLLa38DfMath.ComputeRoseScaleUnderNeedleDeg(roseYaw, 0f), 2);
                foreach (float loop in loops)
                {
                    float scaleUnderNeedle = T3PLLa38DfMath.ComputeRoseScaleUnderNeedleDeg(roseYaw, loop);
                    float expectedTrue = T3PLLa38DfMath.ComputeTrueBearingDeg(hdg, loop);
                    Assert.Equal(expectedTrue, scaleUnderNeedle, 2);
                }
            }

            Assert.Contains("(гиро выкл.)",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "Russian", T3HeadingSource.GyroDisabled));
            Assert.Contains("(gyro off)",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "English", T3HeadingSource.GyroDisabled));
            Assert.Contains("(курс корпуса)",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "Russian", T3HeadingSource.HullFallback));
            Assert.Contains("(hull hdg)",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "English", T3HeadingSource.HullFallback));
            string liveRu = T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "Russian", T3HeadingSource.GyroLive);
            Assert.DoesNotContain("гиро выкл", liveRu);
            Assert.DoesNotContain("корпуса", liveRu);
        }

        [Fact]
        public void ResolveCompassHeading_ReadsFrozenIndicationOnInitialMountAndShipSwap()
        {
            float heading;
            // Live gyro
            Assert.Equal(T3HeadingSource.GyroLive,
                T3PLLa38DfMath.ResolveCompassHeading(true, true, -245.5f, 10f, out heading));
            Assert.Equal(245.5f, heading, 2);

            // First mount onto already-disabled gyro must read frozen Indication, not 0 deg or hull yaw.
            Assert.Equal(T3HeadingSource.GyroDisabled,
                T3PLLa38DfMath.ResolveCompassHeading(true, false, -137.0f, 22.0f, out heading));
            Assert.Equal(137.0f, heading, 2);

            // Swapping to another ship whose gyro is disabled replaces previous ship's cached heading cleanly.
            Assert.Equal(T3HeadingSource.GyroDisabled,
                T3PLLa38DfMath.ResolveCompassHeading(true, false, -305.0f, 15.0f, out heading));
            Assert.Equal(305.0f, heading, 2);

            // Missing gyro falls back to hull yaw.
            Assert.Equal(T3HeadingSource.HullFallback,
                T3PLLa38DfMath.ResolveCompassHeading(false, false, -99f, 355.0f, out heading));
            Assert.Equal(355.0f, heading, 2);
        }

        [Fact]
        public void FunkpeilBinaryMesh_HasValidStackAndNoNeedleGlassIntersection()
        {
            string modRoot = ResolveModRoot();
            string binPath = Path.Combine(modRoot, "T3PLLa38", "Funkpeil", "funkpeil_tochterkompass.bin");
            Assert.True(File.Exists(binPath), "Missing FPK1 mesh binary at " + binPath);

            var bounds = new Dictionary<string, float[]>(StringComparer.Ordinal);
            using (var br = new BinaryReader(File.OpenRead(binPath), Encoding.UTF8))
            {
                byte[] magic = br.ReadBytes(4);
                Assert.Equal(new[] { (byte)'F', (byte)'P', (byte)'K', (byte)'1' }, magic);
                int groupCount = br.ReadInt32();
                Assert.Equal(13, groupCount);

                for (int g = 0; g < groupCount; g++)
                {
                    int nameLen = br.ReadInt32();
                    string name = Encoding.UTF8.GetString(br.ReadBytes(nameLen));
                    br.ReadByte(); // isTilted
                    int vertCount = br.ReadInt32();
                    float minY = float.MaxValue;
                    float maxY = float.MinValue;
                    for (int v = 0; v < vertCount; v++)
                    {
                        br.ReadSingle();
                        float py = br.ReadSingle();
                        br.ReadSingle();
                        br.ReadSingle();
                        br.ReadSingle();
                        br.ReadSingle();
                        br.ReadSingle();
                        br.ReadSingle();
                        if (py < minY) minY = py;
                        if (py > maxY) maxY = py;
                    }

                    int subCount = br.ReadInt32();
                    for (int s = 0; s < subCount; s++)
                    {
                        int matLen = br.ReadInt32();
                        br.ReadBytes(matLen);
                        int idxCount = br.ReadInt32();
                        br.ReadBytes(idxCount * 2);
                    }

                    bounds[name] = new[] { minY, maxY };
                }

                Assert.Equal(br.BaseStream.Length, br.BaseStream.Position);
            }

            float[] rose = bounds["GyroRoseDisk"];
            float[] scale = bounds["FixedScaleDisk"];
            float[] needle = bounds["PeilzeigerNeedle"];
            float[] glass = bounds["GlassDisk"];
            float[] bezel = bounds["Bezel"];

            Assert.True(rose[1] < scale[0], "GyroRoseDisk must sit strictly below FixedScaleDisk");
            Assert.True(needle[1] < glass[0] - 0.0005f,
                string.Format("PeilzeigerNeedle top {0:F4}m must clear GlassDisk {1:F4}m with >=0.5mm margin", needle[1], glass[0]));
            Assert.True(glass[1] < bezel[1], "GlassDisk must stay recessed inside Bezel top rim");
        }

        private static string ResolveModRoot()
        {
            for (DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Manifest.json"))
                    && Directory.Exists(Path.Combine(dir.FullName, "T3PLLa38")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("Unable to locate mod root from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ExteriorLoopBindingTracker_TracksAntennaSwapsLateAppearanceShipSwapAndReset()
        {
            var tracker = new ExteriorLoopBindingTracker<FakeLoopNode>();
            var ship1 = new object();
            var ship2 = new object();
            var antA = new object();
            var antB = new object();
            var noAnts = new object[0];
            var oneAntA = new[] { antA };
            var oneAntB = new[] { antB };

            // Empty bind respects cooldown (5s) then allows late discovery on steady course.
            Assert.True(tracker.ShouldRebind(ship1, null, noAnts, n => n.Alive, 0f));
            tracker.BeginBind(ship1, null, noAnts, 0f, n => n.Alive, (n, a) => n.AngleDeg = a);
            Assert.False(tracker.ShouldRebind(ship1, null, noAnts, n => n.Alive, 2f));
            Assert.True(tracker.ShouldRebind(ship1, null, noAnts, n => n.Alive, 5.1f));

            // Antenna arrives -> immediately rebinds without waiting 5s.
            Assert.True(tracker.ShouldRebind(ship1, null, oneAntA, n => n.Alive, 1.0f));
            tracker.BeginBind(ship1, null, oneAntA, 1.0f, n => n.Alive, (n, a) => n.AngleDeg = a);
            var nodeA = new FakeLoopNode { AngleDeg = 12f };
            tracker.AddTarget(nodeA, 12f);
            Assert.True(tracker.ApplyAngle(45f, n => n.Alive, (n, baseA, deg) => n.AngleDeg = baseA + deg));
            Assert.Equal(57f, nodeA.AngleDeg, 2);

            // Constant heading / unchanged input still detects same-count antenna replacement (antA -> antB).
            Assert.False(tracker.ShouldRebind(ship1, null, oneAntA, n => n.Alive, 2.0f));
            Assert.True(tracker.ShouldRebind(ship1, null, oneAntB, n => n.Alive, 2.0f));

            // Switching ships restores old target angle cleanly; destroyed node forces rebind safely.
            tracker.BeginBind(ship2, null, oneAntB, 2.0f, n => n.Alive, (n, a) => n.AngleDeg = a);
            Assert.Equal(12f, nodeA.AngleDeg, 2);

            var nodeB = new FakeLoopNode();
            tracker.AddTarget(nodeB, 0f);
            nodeB.Alive = false;
            Assert.True(tracker.ShouldRebind(ship2, null, oneAntB, n => n.Alive, 2.1f));

            tracker.Reset(n => n.Alive, (n, a) => n.AngleDeg = a);
            Assert.Equal(0, tracker.TargetCount);
        }

        [Fact]
        public void FunkpeilRecessedPlacement_FitsDeskApertureUnderT3Chassis()
        {
            FunkpeilRecessedPlacement viic = T3PLLa38DfMath.ComputeFunkpeilRecessedPlacement(
                true,
                0.9850f,
                0.6719f,
                6.8357f,
                0.9686f,
                0.7728f,
                6.6873f,
                0.9146f,
                -1f);

            Assert.Equal(0.9850f, viic.LocalX, 4);
            Assert.Equal(6.8357f, viic.LocalZ, 4);
            Assert.Equal(0f, viic.TiltDeg, 3);
            Assert.True(viic.LocalY > 0.6719f, "Compass dial plane must sit just above desk bay wood floor so it is visible");
            Assert.True(viic.BezelTopY < 0.690f, "Compass bezel top must stay flush in desk bay (< 0.69m)");
            Assert.True(viic.ClearGapBelowT3M >= 0.085f, "Compass bezel must stay well clear below T3PLLa38 chassis");
            Assert.True(viic.Scale * 0.0850f < 0.0916f, "Scaled bezel outer radius must fit inside 18.6cm square desk cutout");
            Assert.InRange(viic.Scale, T3PLLa38DfMath.FunkpeilMinScale, T3PLLa38DfMath.FunkpeilMaxScale);

            FunkpeilRecessedPlacement noRepeater = T3PLLa38DfMath.ComputeFunkpeilRecessedPlacement(
                false,
                0f,
                0f,
                0f,
                0.9686f,
                0.7728f,
                6.6873f,
                0.9146f,
                -1f);

            Assert.Equal(0.9686f, noRepeater.LocalX, 4);
            Assert.True(noRepeater.LocalZ > 6.6873f, "Fallback placement without repeater stays forward of wallDirZ=-1 cabinet");
            Assert.True(noRepeater.ClearGapBelowT3M >= 0.12f);
        }

        [Fact]
        public void FunkpeilRecessedGroupFilter_KeepsWheelAndShowsFlangeForTypeII()
        {
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("Bracket"));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("RearGearbox"));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("ShaftRod"));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("WallFlange"));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("Flange"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("Flange", true));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("WallFlange", true));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount(""));
            Assert.False(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount(null));

            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("HandwheelAssembly"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("Bowl"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("Bezel"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("InnerBezelRing"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("FixedScaleDisk"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("GyroRoseDisk"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("PeilzeigerNeedle"));
            Assert.True(T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount("GlassDisk"));
        }

        [Fact]
        public void RadioDeskBlankingPredicate_MatchesOnlyFrontApronTriangles()
        {
            // Measured front vertical desk blanking panel triangles (Z=6.934, Y=0.009..0.657)
            Assert.True(T3PLLa38DfMath.IsRadioDeskFrontBlankingTriangle(
                0.893f, 0.009f, 6.934f,
                1.079f, 0.009f, 6.934f,
                1.079f, 0.657f, 6.934f));
            Assert.True(T3PLLa38DfMath.IsRadioDeskFrontBlankingTriangle(
                1.402f, 0.009f, 6.934f,
                1.620f, 0.657f, 6.934f,
                1.402f, 0.657f, 6.934f));

            // Desktop cutout and top surface (Y >= 0.671) must never match
            Assert.False(T3PLLa38DfMath.IsRadioDeskFrontBlankingTriangle(
                0.893f, 0.671f, 6.743f,
                1.079f, 0.671f, 6.932f,
                1.079f, 0.673f, 6.932f));

            // Rear bulkhead/cabinet panels outside desk apron Z/X must remain intact
            Assert.False(T3PLLa38DfMath.IsRadioDeskFrontBlankingTriangle(
                1.380f, 0.051f, 7.573f,
                1.923f, 0.051f, 7.573f,
                1.923f, 0.657f, 7.573f));
            Assert.False(T3PLLa38DfMath.IsRadioDeskFrontBlankingTriangle(
                1.923f, 0.051f, 6.569f,
                1.923f, 0.657f, 7.573f,
                1.923f, 0.051f, 7.573f));
        }

        private sealed class FakeLoopNode
        {
            public bool Alive = true;
            public float AngleDeg;
        }

        private static float FindCompensatingReglerAngle(float loopDeg, int bandIndex)
        {
            float target = T3PLLa38DfMath.ComputeTargetTrubung(loopDeg, bandIndex);
            return (target / 0.35f) * T3PLLa38ControlMath.ReglerPeilenMaxDeg;
        }

        private static float OptimumSeiteDegreesForBand(int bandIndex)
        {
            float optScale = T3PLLa38DfMath.ComputeOptimalSeiteScale(bandIndex);
            float unit = (optScale - 1f) / 19f;
            return unit * T3PLLa38ControlMath.ReglerSeiteMaxDeg;
        }
    }
}
