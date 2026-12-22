using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class DeskLampMathTests
    {
        [Fact]
        public void FindSpec_MatchesMeasuredSubmeshCentres()
        {
            Assert.Equal(0, DeskLampMath.FindSpec("Command Station", 8, -1.79f, 0.57f, 1.63f));
            Assert.Equal(1, DeskLampMath.FindSpec("Radio Room 01", 3, 1.07f, 1.18f, -6.66f));
        }

        [Fact]
        public void FindSpec_RejectsOtherBoatsAndMeshes()
        {
            // Same mesh name on another hull layout: the submesh moved, so the lamp box is wrong.
            Assert.Equal(-1, DeskLampMath.FindSpec("Command Station", 8, -1.50f, 0.57f, 1.63f));
            Assert.Equal(-1, DeskLampMath.FindSpec("Radio Room 02", 3, 1.07f, 1.18f, -6.66f));
            Assert.Equal(-1, DeskLampMath.FindSpec("Radio Room 01", 0, 1.07f, 1.18f, -6.66f));
        }

        [Fact]
        public void SourceSpecIsFirstAndCarvesTheMesh()
        {
            // DeskLampRig reads the lamp geometry from Specs[0]; only that mesh allows GPU readback.
            Assert.Equal(DeskLampMath.SourceMeshName, DeskLampMath.Specs[0].MeshName);
            Assert.Equal(DeskLampMath.SourceSlot, DeskLampMath.Specs[0].Slot);
            Assert.True(DeskLampMath.Specs[0].CarveMesh);
            for (int i = 1; i < DeskLampMath.Specs.Length; i++)
                Assert.False(DeskLampMath.Specs[i].CarveMesh);
        }

        [Fact]
        public void BulbAndLinkagePinsLieInsideTheLampBox()
        {
            DeskLampSpec nav = DeskLampMath.Specs[0];
            Assert.True(DeskLampMath.InBox(nav.PartMin, nav.PartMax, DeskLampMath.LightPos[0], DeskLampMath.LightPos[1], DeskLampMath.LightPos[2]));
            for (int i = 0; i < DeskLampLinkage.ComponentCenters.Length; i++)
            {
                float[] c = DeskLampLinkage.ComponentCenters[i];
                Assert.True(DeskLampMath.InBox(nav.PartMin, nav.PartMax, c[0], c[1], c[2]), "component " + i);
            }
        }

        [Fact]
        public void RadioAlignmentMapsNavPinsOntoMeasuredRadioPins()
        {
            // Pins of the radio lamp measured in "Radio Room 01" (bounds centres of the seven
            // 164-triangle scissor pins, any order). Every nav pin must land on one of them.
            DeskLampSpec radio = DeskLampMath.Specs[1];
            float[][] radioPins =
            {
                new[] { 1.1400f, 0.9159f, -6.7264f },
                new[] { 1.1968f, 0.9712f, -6.8138f },
                new[] { 1.1504f, 1.0264f, -6.7424f },
                new[] { 1.1766f, 1.0237f, -6.7827f },
                new[] { 1.1617f, 0.9681f, -6.7597f },
                new[] { 1.1806f, 0.9167f, -6.7887f },
                new[] { 1.1287f, 0.9748f, -6.7089f }
            };
            for (int component = 3; component <= 9; component++)
            {
                float[] mapped = MapToRadio(radio, DeskLampLinkage.ComponentCenters[component]);
                double err = double.MaxValue;
                foreach (float[] pin in radioPins)
                    err = Math.Min(err, Distance(mapped, pin));
                Assert.True(err < 0.002, "component " + component + " error " + err);
            }
        }

        [Fact]
        public void RestPoseReproducesTheStockLamp()
        {
            var poses = new DeskLampPartPose[DeskLampLinkage.PartCount];
            foreach (DeskLampSpec spec in DeskLampMath.Specs)
            {
                DeskLampLinkage.Solve(0f, spec.FoldAnchorLambda, poses);
                for (int i = 0; i < poses.Length; i++)
                {
                    Assert.Equal(0f, poses[i].FoldDeg, 4);
                    Assert.True(Math.Abs(poses[i].X) + Math.Abs(poses[i].Y) + Math.Abs(poses[i].Z) < 1e-4, spec.Id + " part " + i);
                }
            }
        }

        [Fact]
        public void FoldKeepsEveryHingeTogether()
        {
            // Each pin is shared by the parts listed against it; all of them must carry the pin to
            // the same place, or the folded pantograph would come apart. The modelled scissor is
            // not an exact parallelogram (link L46 is 2 mm longer than the others), so pin 7 drifts
            // on link L67 by about 0.09 mm per degree of fold (2.3 mm at 26 degrees); everything
            // else closes exactly.
            int[][] sharing =
            {
                new[] { 3, 9, 10 },        // P4: pin, L46, L48
                new[] { 5, 9, 12 },        // P6
                new[] { 7, 10, 11 },       // P8
                new[] { 6, 11, 12, 13, 14 },// P7
                new[] { 4, 13, 15 },       // P5
                new[] { 2, 14, 1 },        // P3: pin, L73, arm
                new[] { 8, 15 }            // P9
            };
            int[] pinComponent = { 4, 6, 8, 7, 5, 3, 9 };
            var poses = new DeskLampPartPose[DeskLampLinkage.PartCount];
            foreach (float fold in new[] { 10f, 20f, 26f })
            {
                DeskLampLinkage.Solve(fold, 1f, poses);
                for (int j = 0; j < sharing.Length; j++)
                {
                    float[] pin = DeskLampLinkage.ComponentCenters[pinComponent[j]];
                    float[] first = Apply(poses[sharing[j][0]], pin);
                    for (int k = 1; k < sharing[j].Length; k++)
                    {
                        double gap = Distance(first, Apply(poses[sharing[j][k]], pin));
                        double allowed = sharing[j][k] == 12 ? 0.0001 * fold : 1e-4;
                        Assert.True(gap < allowed, "fold " + fold + " pin " + j + " part " + sharing[j][k] + " gap " + gap);
                    }
                }
            }
        }

        [Fact]
        public void FoldDrawsTheShadeTowardsTheWall()
        {
            var poses = new DeskLampPartPose[DeskLampLinkage.PartCount];
            float[] shade = DeskLampLinkage.ComponentCenters[0];
            float[] wall = DeskLampLinkage.WallMid();
            double rest = Distance(shade, wall);
            foreach (DeskLampSpec spec in DeskLampMath.Specs)
            {
                Assert.True(spec.StowFoldDeg > 0f && spec.StowFoldDeg <= DeskLampLinkage.MaxFoldDeg, spec.Id);
                DeskLampLinkage.Solve(spec.StowFoldDeg, spec.FoldAnchorLambda, poses);
                double folded = Distance(Apply(poses[DeskLampLinkage.ShadePart], shade), wall);
                Assert.True(folded < rest - 0.05, spec.Id + " folded " + folded + " rest " + rest);
            }
        }

        [Fact]
        public void EveryPieceBelongsToExactlyOnePart()
        {
            var count = new int[DeskLampLinkage.PartCount];
            for (int i = 0; i < DeskLampLinkage.ComponentCenters.Length; i++)
            {
                float[] c = DeskLampLinkage.ComponentCenters[i];
                Assert.Equal(i, DeskLampLinkage.FindComponent(c[0], c[1], c[2]));
                count[DeskLampLinkage.ComponentPart[i]]++;
            }
            for (int p = 0; p < count.Length; p++)
                Assert.True(count[p] > 0, DeskLampLinkage.PartNames[p]);
            Assert.Equal(-1, DeskLampLinkage.FindComponent(0f, 0f, 0f));
        }

        private static float[] Apply(DeskLampPartPose pose, float[] p)
        {
            float[] axis = DeskLampLinkage.FoldAxis;
            double len = Math.Sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
            double[] k = { axis[0] / len, axis[1] / len, axis[2] / len };
            double t = pose.FoldDeg * Math.PI / 180.0;
            double c = Math.Cos(t), s = Math.Sin(t);
            double dot = k[0] * p[0] + k[1] * p[1] + k[2] * p[2];
            double[] cross = { k[1] * p[2] - k[2] * p[1], k[2] * p[0] - k[0] * p[2], k[0] * p[1] - k[1] * p[0] };
            var r = new float[3];
            float[] tr = { pose.X, pose.Y, pose.Z };
            for (int i = 0; i < 3; i++)
                r[i] = (float)(p[i] * c + cross[i] * s + k[i] * dot * (1 - c)) + tr[i];
            return r;
        }

        private static float[] MapToRadio(DeskLampSpec spec, float[] p)
        {
            var tilt = new DeskLampPartPose { FoldDeg = spec.AlignTiltDeg };
            float[] w = DeskLampLinkage.WallMid();
            float[] rel = { p[0] - w[0], p[1] - w[1], p[2] - w[2] };
            float[] t = Apply(tilt, rel);
            float[] q = { t[0] + w[0], t[1] + w[1], t[2] + w[2] };
            double a = spec.AlignYawDeg * Math.PI / 180.0;
            // Unity AngleAxis about +Y: x' = x cos + z sin, z' = -x sin + z cos.
            return new[]
            {
                (float)(q[0] * Math.Cos(a) + q[2] * Math.Sin(a)) + spec.AlignOffset[0],
                q[1] + spec.AlignOffset[1],
                (float)(-q[0] * Math.Sin(a) + q[2] * Math.Cos(a)) + spec.AlignOffset[2]
            };
        }

        private static double Distance(float[] a, float[] b)
        {
            double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        [Fact]
        public void StepSwing_ReachesTargetAndClamps()
        {
            float s = 1f;
            for (int i = 0; i < 100; i++)
                s = DeskLampMath.StepSwing(s, false, 0.02f);
            Assert.Equal(0f, s);
            s = DeskLampMath.StepSwing(s, true, 10f);
            Assert.Equal(1f, s);
            Assert.Equal(0.5f, DeskLampMath.StepSwing(0.5f, true, 0f));
            float half = DeskLampMath.StepSwing(0f, true, DeskLampMath.SwingSeconds / 2f);
            Assert.InRange(half, 0.49f, 0.51f);
        }

        [Fact]
        public void Ease_IsMonotonicFromZeroToOne()
        {
            Assert.Equal(0f, DeskLampMath.Ease(0f));
            Assert.Equal(1f, DeskLampMath.Ease(1f), 4);
            float prev = 0f;
            for (int i = 1; i <= 20; i++)
            {
                float e = DeskLampMath.Ease(i / 20f);
                Assert.True(e >= prev);
                prev = e;
            }
        }

        [Fact]
        public void TapTracker_QuickPressOverLampToggles()
        {
            var tracker = new DeskLampTapTracker<string>();
            Assert.Null(tracker.Step("lamp", true, false, 10f));
            Assert.Equal("lamp", tracker.Step(null, false, true, 10.2f));
        }

        [Fact]
        public void TapTracker_LongHoldIsLookAroundNotTap()
        {
            var tracker = new DeskLampTapTracker<string>();
            tracker.Step("lamp", true, false, 10f);
            Assert.Null(tracker.Step("lamp", false, true, 10f + DeskLampMath.QuickTapSeconds + 0.05f));
        }

        [Fact]
        public void TapTracker_PressAwayFromLampIgnored()
        {
            var tracker = new DeskLampTapTracker<string>();
            tracker.Step(null, true, false, 10f);
            Assert.Null(tracker.Step("lamp", false, true, 10.1f));
            // A release without a fresh press never re-fires.
            Assert.Null(tracker.Step("lamp", false, true, 10.15f));
        }

        [Fact]
        public void Tooltip_NamesBothActionsPerLanguage()
        {
            string ru = DeskLampMath.FormatTooltip("ru", false, true);
            Assert.Contains("ЛКМ: включить", ru);
            Assert.Contains("ПКМ: придвинуть", ru);
            Assert.Contains("выключить", DeskLampMath.FormatTooltip("ru", true, false));
            Assert.Contains("отодвинуть", DeskLampMath.FormatTooltip("ru", true, false));
            Assert.Contains("LMB", DeskLampMath.FormatTooltip("en", false, false));
            Assert.Equal("Lampe [LMT: ein · RMT: wegschwenken]", DeskLampMath.FormatTooltip("de", false, false));
        }
    }
}
