using System;
using System.IO;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class NavigationBookTests
    {
        private static string FindBooksRoot()
        {
            string dir = TestPaths.SearchStart;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string cand = Path.Combine(dir, "Books");
                if (Directory.Exists(cand))
                    return cand;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        [Theory]
        [InlineData("Type IIA/IID", -0.2029f, -0.4450f, 0.3650f, 0.5543f, 0.0300f, 1.6200f)]
        [InlineData("Type VII/IX", -0.2029f, -0.4600f, 0.0411f, 0.5543f, 0.0300f, 1.5249f)]
        public void ComputeTableLayout_FitsClosedAndOpenBookInsideAllBoatClasses(
            string boatClass,
            float cx,
            float cy,
            float cz,
            float sx,
            float sy,
            float sz)
        {
            Assert.False(string.IsNullOrEmpty(boatClass));
            const float coverThick = 0.0030f;

            NavigationTableBookLayout layout = NavigationTableBookMath.ComputeTableLayout(
                true, cx, cy, cz, sx, sy, sz, coverThick);

            float topY = cy + sy * 0.5f;
            float minX = cx - sx * 0.5f;
            float maxX = cx + sx * 0.5f;
            float minZ = cz - sz * 0.5f;
            float maxZ = cz + sz * 0.5f;

            // Book sits flush on tabletop (+coverThickness + clearance)
            Assert.Equal(topY, layout.TableTopY, 4);
            Assert.Equal(topY + coverThick + NavigationTableBookMath.CoverClearanceM, layout.BookRestY, 4);
            Assert.Equal(layout.BookRestY, layout.BookOpenY, 4);

            // Closed & open footprints stay strictly inside tabletop X and Z edges
            Assert.True(layout.BookRestX - 0.135f > minX, "Closed book should clear wall edge (-X)");
            Assert.True(layout.BookRestX + 0.135f < maxX, "Closed book should clear aisle edge (+X)");
            Assert.True(layout.BookRestZ - 0.095f > minZ, "Closed book should clear -Z table end");
            Assert.True(layout.BookRestZ + 0.095f < maxZ, "Closed book should clear +Z table end");

            Assert.True(layout.BookOpenX - 0.135f > minX, "Open spread should clear wall edge (-X)");
            Assert.True(layout.BookOpenX + 0.135f < maxX, "Open spread should clear aisle edge (+X)");
            Assert.True(layout.BookOpenZ - 0.175f >= minZ, "Open spread should stay on tabletop (-Z)");
            Assert.True(layout.BookOpenZ + 0.175f <= maxZ, "Open spread should stay on tabletop (+Z)");

            // Clear of pens at +Z (+0.77 m)
            Assert.True(layout.BookRestZ + 0.16f < maxZ - 0.20f, "Book pile should stay clear of +Z pens");
            Assert.True(layout.BookOpenZ - 0.205f > minZ + NavigationTableBookMath.CabinetOverhangZ - 0.001f, "Open spread should clear the radio cabinet over the -Z end");
            Assert.True(layout.BookOpenZ + 0.205f < maxZ - 0.20f, "Open book should stay clear of +Z pens");

            // Eye anchor stands in the +X aisle above the table looking downward at the book
            Assert.True(layout.EyeX > maxX + 0.05f, "Reader eye should be in the +X aisle");
            Assert.True(layout.EyeX < maxX + 0.20f, "Reader should lean over the table edge, not stand a step back");
            Assert.True(layout.EyeY > topY + 0.40f, "Reader eye should be above tabletop");
            Assert.True(layout.TargetY < layout.EyeY, "Camera target should look downward toward table");
            Assert.True(layout.StandY < topY - 0.70f, "Stand origin should rest near control-room deck");
        }

        [Theory]
        [InlineData(-0.4450f, 0.3650f, 1.6200f)]
        [InlineData(-0.4600f, 0.0411f, 1.5249f)]
        public void ComputeTableLayout_SlideRuleAndCaseFitBetweenTheWallAndTheBooks(float cy, float cz, float sz)
        {
            NavigationTableBookLayout layout = NavigationTableBookMath.ComputeTableLayout(
                NavigationTableBook.Logbook, true, -0.2029f, cy, cz, 0.5543f, 0.03f, sz, 0.003f);

            // MHR1 rests stowed inside its single closed wooden case.
            Assert.Equal(layout.CaseX, layout.RuleX, 5);
            Assert.Equal(layout.CaseZ, layout.RuleZ, 5);
            Assert.Equal(layout.TableTopY + NavigationTableBookMath.CaseRuleAxisHeightM, layout.RuleY, 5);

            Assert.Equal(layout.TableTopY, layout.CaseY, 5);
            Assert.True(layout.CaseX - NavigationTableBookMath.CaseBackM >= -0.2029f - 0.5543f * 0.5f + NavigationTableBookMath.TableRimM - 1e-5f, "case inside the wall rim");
            Assert.True(layout.CaseX - NavigationTableBookMath.CaseBackM >= -0.2029f - 0.5543f * 0.5f + NavigationTableBookMath.TableRimM + 0.09f, "open lid clears wall-mounted clock");
            Assert.True(layout.CaseX + NavigationTableBookMath.CaseFrontM < layout.TableMinX, "dragged books stop short of the case");
            Assert.True(layout.CaseZ - NavigationTableBookMath.CaseHalfLengthM > layout.TableMinZ, "case clears the radio cabinet");
            Assert.True(layout.CaseZ + NavigationTableBookMath.CaseHalfLengthM < layout.TableMaxZ - 0.20f, "case clears the pens");

            // Default places, turned by their yaw: page half length across the table, half span along it.
            const float halfPage = 0.233f * 0.5f + 0.0045f;
            Assert.True(layout.BookOpenX - Reach(halfPage, 0.1695f, layout.BookOpenYawDeg) > layout.TableMinX, "open spread");
            Assert.True(layout.BookRestX - Reach(halfPage, 0.0850f, layout.BookRestYawDeg) > layout.TableMinX, "closed pile");
        }

        [Theory]
        [InlineData(-0.4450f, 0.3650f, 1.6200f)]
        [InlineData(-0.4600f, 0.0411f, 1.5249f)]
        public void ComputeTableLayout_RestingSlideRuleClearsCaseBooksAndTableEdge(float cy, float cz, float sz)
        {
            NavigationTableBookLayout layout = NavigationTableBookMath.ComputeTableLayout(
                NavigationTableBook.Logbook, true, -0.2029f, cy, cz, 0.5543f, 0.03f, sz, 0.003f);
            float minZ = cz - sz * 0.5f;

            Assert.Equal(layout.CaseX, layout.DeskRuleX, 5);
            Assert.Equal(layout.TableTopY + NavigationTableBookMath.RuleAxisHeightM, layout.DeskRuleY, 5);
            Assert.True(layout.DeskRuleZ + NavigationTableBookMath.RuleHalfLengthM < layout.CaseZ - NavigationTableBookMath.CaseHalfLengthM - 0.02f, "resting rule clears open case");
            Assert.True(layout.DeskRuleZ - NavigationTableBookMath.RuleHalfLengthM - 0.116f > minZ, "extended resting rule stays over table (-Z)");
            Assert.True(layout.DeskRuleX + NavigationTableBookMath.RuleHalfWidthM < layout.TableMinX, "resting rule stays behind books strip");
        }

        private static float Reach(float halfX, float halfZ, float yawDeg)
        {
            double yaw = yawDeg * Math.PI / 180.0;
            return (float)(halfX * Math.Cos(yaw) + halfZ * Math.Abs(Math.Sin(yaw)));
        }

        private static float[] Rect(float cx, float cz, float hx, float hz)
        {
            return new[] { cx + hx, cz + hz, cx - hx, cz + hz, cx - hx, cz - hz, cx + hx, cz - hz };
        }

        [Fact]
        public void ClampPivotToSpan_KeepsFootprintOnTheTabletop()
        {
            Assert.Equal(0.5f, NavigationTableBookMath.ClampPivotToSpan(0.5f, -0.1f, 0.1f, 0f, 1f), 5);
            Assert.Equal(0.1f, NavigationTableBookMath.ClampPivotToSpan(-3f, -0.1f, 0.1f, 0f, 1f), 5);
            Assert.Equal(0.9f, NavigationTableBookMath.ClampPivotToSpan(3f, -0.1f, 0.1f, 0f, 1f), 5);
            // Wider than the span: centred instead of flipping between the edges.
            Assert.Equal(0.5f, NavigationTableBookMath.ClampPivotToSpan(0.9f, -0.8f, 0.8f, 0f, 1f), 5);
        }

        [Theory]
        [InlineData(0.3650f, 1.6200f)]
        [InlineData(0.0411f, 1.5249f)]
        public void ClampPivotToTable_StopsBooksOnlyWhereTheRuleAndCaseLie(float cz, float sz)
        {
            NavigationTableBookLayout t = NavigationTableBookMath.ComputeTableLayout(
                NavigationTableBook.SlideRule, true, -0.2029f, -0.45f, cz, 0.5543f, 0.03f, sz, 0.003f);
            const float halfPage = 0.233f * 0.5f + 0.0045f;
            float hx = Reach(halfPage, 0.1695f, t.BookOpenYawDeg);
            float hz = Reach(0.1695f, halfPage, t.BookOpenYawDeg);

            // Pushed to the wall in every place along the table: never over the rule, the case or the rims.
            for (float wanted = t.TableMinZ - 0.5f; wanted < t.TableMaxZ + 0.5f; wanted += 0.01f)
            {
                float x = -5f;
                float z = wanted;
                NavigationTableBookMath.ClampPivotToTable(t, hx, hz, ref x, ref z);
                float[] spread = Rect(x, z, hx, hz);
                Assert.True(x - hx >= t.TableRimMinX - 1e-4f && x + hx <= t.TableMaxX + 1e-4f, "across the table");
                Assert.True(z - hz >= t.TableMinZ - 1e-4f && z + hz <= t.TableMaxZ + 1e-4f, "along the table");
                Assert.False(NavigationTableBookMath.FootprintsOverlap(spread, Rect(
                    t.CaseX, t.CaseZ, NavigationTableBookMath.CaseFrontM, NavigationTableBookMath.CaseHalfLengthM)), "over the case");
            }

            // Beyond the case on both sides an open spread still reaches the wall rim.
            float farX = -5f;
            float farZ = 5f;
            NavigationTableBookMath.ClampPivotToTable(t, hx, hz, ref farX, ref farZ);
            Assert.Equal(t.TableRimMinX + hx, farX, 4);

            float nearX = -5f;
            float nearZ = -5f;
            NavigationTableBookMath.ClampPivotToTable(t, hx, hz, ref nearX, ref nearZ);
            Assert.Equal(t.TableRimMinX + hx, nearX, 4);
        }

        [Theory]
        [InlineData(0.3650f, 1.6200f)]
        [InlineData(0.0411f, 1.5249f)]
        public void ClampPivotToTable_BlocksRestingAndExtendedRuleOnDesk(float cz, float sz)
        {
            NavigationTableBookLayout t = NavigationTableBookMath.ComputeTableLayout(
                NavigationTableBook.SlideRule, true, -0.2029f, -0.45f, cz, 0.5543f, 0.03f, sz, 0.003f);
            const float halfPage = 0.233f * 0.5f + 0.0045f;
            float hx = Reach(halfPage, 0.1695f, t.BookOpenYawDeg);
            float hz = Reach(0.1695f, halfPage, t.BookOpenYawDeg);

            foreach (float ext in new[] { 0f, 0.14f })
            {
                float ruleMinZ = t.DeskRuleZ - NavigationTableBookMath.RuleHalfLengthM - ext;
                float ruleMaxZ = t.DeskRuleZ + NavigationTableBookMath.RuleHalfLengthM;
                float[] ruleBox = Rect(
                    t.DeskRuleX,
                    (ruleMinZ + ruleMaxZ) * 0.5f,
                    NavigationTableBookMath.RuleHalfWidthM,
                    (ruleMaxZ - ruleMinZ) * 0.5f);

                for (float wanted = t.TableMinZ - 0.5f; wanted < t.TableMaxZ + 0.5f; wanted += 0.01f)
                {
                    float x = -5f;
                    float z = wanted;
                    NavigationTableBookMath.ClampPivotToTable(t, hx, hz, ref x, ref z, true, ext);
                    Assert.False(NavigationTableBookMath.FootprintsOverlap(Rect(x, z, hx, hz), ruleBox),
                        "over resting rule (ext=" + ext + ")");
                }
            }

            // Test a position past the case strip where only the resting/extended rule blocks the wall.
            const float closedHx = 0.12f;
            const float closedHz = 0.09f;
            float openZ = t.DeskRuleZ - NavigationTableBookMath.RuleHalfLengthM;
            float freeX = -5f;
            float freeZ = openZ;
            NavigationTableBookMath.ClampPivotToTable(t, closedHx, closedHz, ref freeX, ref freeZ, false, 0.14f);
            float blockedX = -5f;
            float blockedZ = openZ;
            NavigationTableBookMath.ClampPivotToTable(t, closedHx, closedHz, ref blockedX, ref blockedZ, true, 0.14f);
            Assert.True(blockedX >= t.DeskRuleMinX + closedHx - 1e-4f);
            Assert.True(blockedX > freeX);
        }

        [Fact]
        public void FootprintsOverlap_SeparatesTouchingAndRotatedRectangles()
        {
            Assert.True(NavigationTableBookMath.FootprintsOverlap(Rect(0f, 0f, 0.1f, 0.1f), Rect(0.15f, 0f, 0.1f, 0.1f)));
            Assert.False(NavigationTableBookMath.FootprintsOverlap(Rect(0f, 0f, 0.1f, 0.1f), Rect(0.2f, 0f, 0.1f, 0.1f)));
            Assert.False(NavigationTableBookMath.FootprintsOverlap(Rect(0f, 0f, 0.1f, 0.1f), Rect(0.5f, 0.5f, 0.1f, 0.1f)));
            // A diamond whose bounding box overlaps the square's corner but whose edges do not.
            float[] diamond = { 0.33f, 0.18f, 0.18f, 0.33f, 0.03f, 0.18f, 0.18f, 0.03f };
            float[] unit = Rect(0f, 0f, 0.1f, 0.1f);
            Assert.False(NavigationTableBookMath.FootprintsOverlap(unit, diamond));
            float[] closer = { 0.25f, 0.1f, 0.1f, 0.25f, -0.05f, 0.1f, 0.1f, -0.05f };
            Assert.True(NavigationTableBookMath.FootprintsOverlap(unit, closer));
        }

        [Fact]
        public void ComputeStackLifts_StacksOnlyOnOverlappingRestingBooksBelow()
        {
            float[][] fp = { Rect(0f, 0f, 0.1f, 0.1f), Rect(0.05f, 0f, 0.1f, 0.1f), Rect(0.08f, 0f, 0.1f, 0.1f), Rect(1f, 0f, 0.1f, 0.1f) };
            float[] th = { 0.02f, 0.02f, 0.02f, 0.02f };
            int[] order = { 0, 1, 2, 3 };
            bool[] support = { true, true, true, true };
            float[] lift = new float[4];
            NavigationTableBookMath.ComputeStackLifts(fp, th, order, support, lift);
            Assert.Equal(0f, lift[0], 5);
            Assert.Equal(0.02f, lift[1], 5);
            Assert.Equal(0.04f, lift[2], 5);
            Assert.Equal(0f, lift[3], 5); // apart from the pile: lies on the desk

            // The middle volume is in hands: the top one settles onto the bottom one.
            support[1] = false;
            NavigationTableBookMath.ComputeStackLifts(fp, th, order, support, lift);
            Assert.Equal(0.02f, lift[2], 5);

            // Reordered: the former bottom book was put on top of the others.
            support[1] = true;
            order[0] = 9;
            NavigationTableBookMath.ComputeStackLifts(fp, th, order, support, lift);
            Assert.Equal(0f, lift[1], 5);
            Assert.Equal(0.04f, lift[0], 5);
        }

        [Theory]
        [InlineData(0.3650f, 1.6200f)]
        [InlineData(0.0411f, 1.5249f)]
        public void ComputeTableLayout_ThreeOpenSpreadsFitSideBySideOnTheTabletop(float cz, float sz)
        {
            NavigationTableBookLayout layout = NavigationTableBookMath.ComputeTableLayout(
                NavigationTableBook.AstroManual, true, -0.2029f, -0.45f, cz, 0.5543f, 0.03f, sz, 0.003f);
            // Open spread footprint in table space: x = +-page half length, z = +-spread half width.
            const float hx = 0.233f * 0.5f + 0.0045f;
            const float hz = 0.165f + 0.0045f;
            float[] z = { layout.BookOpenZ, layout.BookOpenAltZ, layout.BookRestZ };
            for (int i = 0; i < z.Length; i++)
            {
                Assert.True(layout.BookOpenX - hx >= layout.TableMinX - 1e-4f, "spread inside -X");
                Assert.True(layout.BookOpenX + hx <= layout.TableMaxX + 1e-4f, "spread inside +X");
                Assert.True(z[i] - hz >= layout.TableMinZ - 1e-4f, "spread past the cabinet");
                Assert.True(z[i] + hz <= layout.TableMaxZ + 1e-4f, "spread inside +Z");
                for (int j = i + 1; j < z.Length; j++)
                {
                    Assert.False(NavigationTableBookMath.FootprintsOverlap(
                        Rect(layout.BookOpenX, z[i], hx, hz), Rect(layout.BookOpenX, z[j], hx, hz)),
                        "default spreads " + i + " and " + j + " overlap");
                }
            }
        }

        [Fact]
        public void BookNavigationState_ReopensAtTheSpreadTheReaderLeft()
        {
            var nav = new BookNavigationState(10);
            Assert.True(nav.PickUpAndOpen());
            nav.Step(1f);
            nav.Step(1f);
            Assert.True(nav.JumpToSpread(4));
            for (int i = 0; i < 40; i++)
                nav.Step(0.25f);
            Assert.Equal(4, nav.CurrentSpread);

            // Closed by the reader, then picked up again: the bookmark survives.
            Assert.True(nav.RequestClose());
            for (int i = 0; i < 20; i++)
                nav.Step(0.25f);
            Assert.Equal(DeskBookState.RestingClosed, nav.State);
            Assert.True(nav.PickUpAndOpen());
            nav.Step(1f);
            nav.Step(1f);
            Assert.Equal(DeskBookState.OpenReading, nav.State);
            Assert.Equal(4, nav.CurrentSpread);
            Assert.False(nav.IsFlipping);

            // Leaving the station snaps it back to the pile without losing the page.
            nav.ForceResetToDesk();
            Assert.Equal(DeskBookState.RestingClosed, nav.State);
            Assert.Equal(4, nav.CurrentSpread);
        }

        [Fact]
        public void BookNavigationState_ForceOpenOnDeskOnlyFromThePile()
        {
            var nav = new BookNavigationState(10);
            Assert.True(nav.ForceOpenOnDesk());
            Assert.Equal(DeskBookState.RestingOpenOnDesk, nav.State);
            Assert.Equal(1f, nav.CoverOpen01, 4);
            Assert.Equal(0f, nav.PoseLerp01, 4);
            Assert.True(nav.IsLyingOpenOnDesk);
            Assert.True(nav.IsOpenInteractive);
            Assert.False(nav.ForceOpenOnDesk());
            nav.Step(1f);
            Assert.Equal(DeskBookState.RestingOpenOnDesk, nav.State);
        }

        [Fact]
        public void BookHotkeys_MapDigitsOneToFourToTheTableVolumes()
        {
            NavigationTableBook[] all = { NavigationTableBook.AstroManual, NavigationTableBook.Almanac, NavigationTableBook.Logbook, NavigationTableBook.SlideRule };
            for (int i = 0; i < all.Length; i++)
            {
                int digit = NavigationTableBookMath.GetBookHotkey(all[i]);
                Assert.Equal(i + 1, digit);
                NavigationTableBook back;
                Assert.True(NavigationTableBookMath.TryGetBookForHotkey(digit, out back));
                Assert.Equal(all[i], back);
            }
            NavigationTableBook none;
            Assert.False(NavigationTableBookMath.TryGetBookForHotkey(0, out none));
            Assert.False(NavigationTableBookMath.TryGetBookForHotkey(5, out none));
        }

        [Fact]
        public void TryHitBookFootprint_CoversTheSpineGapAndNothingBeyond()
        {
            float t;
            // Straight down onto the gutter (x = 0) of an open spread spanning -0.17..0.17.
            Assert.True(NavigationTableBookMath.TryHitBookFootprint(0f, 0.5f, 0f, 0f, -1f, 0f, -0.17f, 0.17f, 0.12f, out t));
            Assert.Equal(0.5f, t, 4);
            // Past the cover edge, beyond the page top, parallel to and behind the page plane.
            Assert.False(NavigationTableBookMath.TryHitBookFootprint(0.2f, 0.5f, 0f, 0f, -1f, 0f, -0.17f, 0.17f, 0.12f, out t));
            Assert.False(NavigationTableBookMath.TryHitBookFootprint(0f, 0.5f, 0.13f, 0f, -1f, 0f, -0.17f, 0.17f, 0.12f, out t));
            Assert.False(NavigationTableBookMath.TryHitBookFootprint(0f, 0.5f, 0f, 1f, 0f, 0f, -0.17f, 0.17f, 0.12f, out t));
            Assert.False(NavigationTableBookMath.TryHitBookFootprint(0f, 0.5f, 0f, 0f, 1f, 0f, -0.17f, 0.17f, 0.12f, out t));
            // Closed book: only the right half (0..0.17) blocks.
            Assert.False(NavigationTableBookMath.TryHitBookFootprint(-0.05f, 0.5f, 0f, 0f, -1f, 0f, 0f, 0.17f, 0.12f, out t));
        }

        [Theory]
        [InlineData(-0.2029f, -0.4450f, 0.3650f, 0.5543f, 0.0300f, 1.6200f)]
        [InlineData(-0.2029f, -0.4600f, 0.0411f, 0.5543f, 0.0300f, 1.5249f)]
        public void ComputeTableLayout_TableVolumesPileBesideTheOpenSpread(
            float cx, float cy, float cz, float sx, float sy, float sz)
        {
            NavigationTableBook[] order = { NavigationTableBook.AstroManual, NavigationTableBook.Almanac, NavigationTableBook.Logbook, NavigationTableBook.SlideRule };
            NavigationTableBookLayout first = NavigationTableBookMath.ComputeTableLayout(
                order[0], true, cx, cy, cz, sx, sy, sz, 0.0030f);
            float minZ = cz - sz * 0.5f;
            // Closed book (0.19 x 0.27 m, yawed up to ~19 deg) and open spread (0.38 m) half extents along Z.
            const float closedHalfZ = 0.16f;
            const float openHalfZ = 0.205f;
            Assert.True(first.BookOpenZ - openHalfZ > minZ, "Open spread leaves the tabletop (-Z rim)");
            NavigationTableBookLayout prev = first;
            for (int i = 0; i < order.Length; i++)
            {
                NavigationTableBookLayout next = NavigationTableBookMath.ComputeTableLayout(
                    order[i], true, cx, cy, cz, sx, sy, sz, 0.0030f);
                Assert.True(next.BookRestZ - closedHalfZ > first.BookOpenZ + openHalfZ, order[i] + " lies under the open spread");
                Assert.True(next.BookRestZ - closedHalfZ > minZ, order[i] + " leaves the tabletop (-Z)");
                Assert.Equal(first.BookRestZ, next.BookRestZ, 4);
                if (i > 0)
                {
                    // Each volume lies one closed thickness above the one below; its click box is its own slice.
                    Assert.Equal(prev.BookRestY + NavigationTableBookMath.RestPileStepY, next.BookRestY, 4);
                    Assert.True(next.SeatColliderCenterY - next.SeatColliderSizeY * 0.5f
                        >= prev.SeatColliderCenterY + prev.SeatColliderSizeY * 0.5f - 1e-4f, order[i] + " click box overlaps");
                }
                Assert.Equal(first.BookOpenZ, next.BookOpenZ, 4);
                Assert.True(next.BookOpenAltZ - openHalfZ > next.BookRestZ + closedHalfZ, order[i] + " pile lies under the second open spread");
                Assert.True(next.BookOpenAltZ + openHalfZ <= cz + sz * 0.5f + 0.001f, "Second open spread leaves the tabletop (+Z)");
                Assert.Equal(first.EyeX, next.EyeX, 4);
                prev = next;
            }
        }

        [Fact]
        public void ReadActionLocalization_AlmanacHasOwnLabels()
        {
            Assert.Contains("ежегодник", NavigationTableBookMath.GetReadActionLabel("ru", NavigationTableBook.Almanac));
            Assert.Contains("Jahrbuch", NavigationTableBookMath.GetReadActionLabel("de", NavigationTableBook.Almanac));
            Assert.Contains("Almanac", NavigationTableBookMath.GetReadActionLabel("en", NavigationTableBook.Almanac));
            Assert.Contains("GHA", NavigationTableBookMath.GetReadActionDescription("ru", NavigationTableBook.Almanac));
            Assert.Contains("астронавигации", NavigationTableBookMath.GetReadActionLabel("ru", NavigationTableBook.AstroManual));
            Assert.Contains("наблюдений", NavigationTableBookMath.GetReadActionLabel("ru", NavigationTableBook.Logbook));
            Assert.Contains("Beobachtungsbuch", NavigationTableBookMath.GetReadActionLabel("de", NavigationTableBook.Logbook));
            foreach (string lang in new[] { "ru", "de", "en" })
                Assert.Contains("MHR1", NavigationTableBookMath.GetReadActionLabel(lang, NavigationTableBook.SlideRule));
        }

        [Theory]
        [InlineData("de")]
        [InlineData("ru")]
        [InlineData("en")]
        public void CompiledSlideRuleBook_HasEveryPageCoverAndReachableChapters(string lang)
        {
            string booksRoot = FindBooksRoot();
            Assert.NotNull(booksRoot);
            string compiled = Path.Combine(booksRoot, "mhr1-rechenschieber", "compiled");
            foreach (string suffix in new[] { "", "_normal", "_metgloss" })
            {
                Assert.True(File.Exists(Path.Combine(compiled, "cover_" + lang + suffix + ".png")));
                Assert.True(File.Exists(Path.Combine(compiled, "cover_back" + suffix + ".png")));
            }
            Assert.True(File.Exists(Path.Combine(compiled, "page_edge.png")));
            BookMetadata meta = BookMetadataParser.Parse(File.ReadAllText(Path.Combine(compiled, lang, "meta.json")));
            Assert.Equal("mhr1-rechenschieber", meta.BookId);
            Assert.Equal(22, meta.PageCount);
            for (int i = 0; i < meta.PageCount; i++)
                Assert.True(File.Exists(Path.Combine(compiled, lang, "p" + i.ToString("D2") + ".jpg")), "page " + i);
            Assert.Equal(13, meta.TocEntries.Count);
            int previous = 0;
            foreach (BookTocEntry e in meta.TocEntries)
            {
                Assert.True(e.TargetSpread >= previous && e.TargetSpread < meta.PageCount / 2, e.ChapterId);
                Assert.True(e.VMin > 136f / 1448f, "TOC row overflows the page bottom");
                previous = e.TargetSpread;
            }
        }

        /// <summary>
        /// The printed examples of the slide rule book, worked by the rule's own three operations,
        /// against the spherical triangle: a wrong figure in the manual would teach a wrong sight.
        /// </summary>
        [Theory]
        [InlineData("p15", 55.0, 8.0 + 11.1 / 60.0, 22.0 + 59.6 / 60.0, true)]
        [InlineData("p16", 36.0 + 51.6 / 60.0, 10.0 + 27.0 / 60.0, 53.0 + 15.3 / 60.0, false)]
        [InlineData("p17", 64.0 + 20.0 / 60.0, 21.5, 101.25, true)]
        public void SlideRuleBook_PrintedExamplesMatchTheSphericalTriangle(string page, double phi, double dec, double t, bool sameName)
        {
            const double rad = Math.PI / 180.0;
            double x = Math.Atan2(Math.Tan(dec * rad), Math.Cos(t * rad)) / rad;
            double y = 90.0 - phi + (sameName ? x : -x);
            double az = Math.Atan(Math.Abs(Math.Tan(t * rad) * Math.Cos(x * rad) / Math.Cos(y * rad))) / rad;
            double h = Math.Atan(Math.Abs(Math.Tan(y * rad)) * Math.Cos(az * rad)) / rad;
            double sinDec = (sameName ? 1.0 : -1.0) * Math.Sin(dec * rad);
            double direct = Math.Asin(Math.Sin(phi * rad) * sinDec
                + Math.Cos(phi * rad) * Math.Cos(dec * rad) * Math.Cos(t * rad)) / rad;
            Assert.Equal(direct, h, 6);

            string text = File.ReadAllText(Path.Combine(FindBooksRoot(), "mhr1-rechenschieber", "locales", "en.json"));
            Assert.Contains(PrintedAngle(x), SectionOf(text, page + ".r1"));
            Assert.Contains(PrintedAngle(y), SectionOf(text, page + ".r1"));
            Assert.Contains(PrintedAngle(az), SectionOf(text, page + ".r2"));
            Assert.Contains(PrintedAngle(h), SectionOf(text, page + ".r3"));
        }

        private static string PrintedAngle(double deg)
        {
            int tenths = (int)Math.Round(deg * 600.0);
            return (tenths / 600) + "°" + (tenths % 600 / 10).ToString("D2") + "." + (tenths % 10) + "′";
        }

        /// <summary>JSON text of one locale key up to the next page key.</summary>
        private static string SectionOf(string json, string key)
        {
            int start = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            Assert.True(start >= 0, key);
            int end = json.IndexOf("\n  \"", start + 1, StringComparison.Ordinal);
            return json.Substring(start, (end < 0 ? json.Length : end) - start);
        }

        [Theory]
        [InlineData("de")]
        [InlineData("ru")]
        [InlineData("en")]
        public void CompiledAlmanac_EveryPageResolvesInLanguageOrCommonFolder(string lang)
        {
            string booksRoot = FindBooksRoot();
            Assert.NotNull(booksRoot);
            string compiled = Path.Combine(booksRoot, "nautisches-jahrbuch", "compiled");
            Assert.True(File.Exists(Path.Combine(compiled, "cover_" + lang + ".png")));
            BookMetadata meta = BookMetadataParser.Parse(File.ReadAllText(Path.Combine(compiled, lang, "meta.json")));
            Assert.Equal("nautisches-jahrbuch", meta.BookId);
            Assert.True(meta.PageCount >= 148, "almanac should carry Aries, Sun, Moon and both twilight tables");
            Assert.Equal(0, meta.PageCount % 2);
            int shared = 0;
            for (int i = 0; i < meta.PageCount; i++)
            {
                string name = "p" + i.ToString("D2") + ".jpg";
                bool local = File.Exists(Path.Combine(compiled, lang, name));
                bool common = File.Exists(Path.Combine(compiled, "common", name));
                Assert.True(local ^ common, "page " + i + " must exist in exactly one of " + lang + "/ or common/");
                if (common)
                    shared++;
            }
            Assert.True(shared >= 100, "numeric tables should be rendered once into common/");
            foreach (BookTocEntry e in meta.TocEntries)
                Assert.True(e.VMin > 136f / 1448f, "TOC row overflows the page bottom");
        }

        [Fact]
        public void ComputeTableLayout_FallbackUsedWhenColliderMissingOrInvalid()
        {
            NavigationTableBookLayout missing = NavigationTableBookMath.ComputeTableLayout(
                false, 0f, 0f, 0f, 0f, 0f, 0f, 0.0030f);
            NavigationTableBookLayout invalid = NavigationTableBookMath.ComputeTableLayout(
                true, float.NaN, 0f, 0f, 0.05f, 0.01f, 0.05f, -1f);

            Assert.Equal(NavigationTableBookMath.DefaultCenterY + NavigationTableBookMath.DefaultSizeY * 0.5f, missing.TableTopY, 4);
            Assert.Equal(missing.TableTopY, invalid.TableTopY, 4);
            Assert.Equal(missing.BookRestX, invalid.BookRestX, 4);
            Assert.Equal(missing.BookRestZ, invalid.BookRestZ, 4);
            Assert.Equal(missing.EyeX, invalid.EyeX, 4);
        }

        [Fact]
        public void ReadActionLocalization_ReturnsRuDeEnStrings()
        {
            Assert.Contains("астронавигации", NavigationTableBookMath.GetReadActionLabel("Russian"));
            Assert.Contains("астронавигации", NavigationTableBookMath.GetReadActionLabel("ru"));
            Assert.Contains("F VIII", NavigationTableBookMath.GetReadActionDescription("Russian"));

            Assert.Contains("Astronavigations", NavigationTableBookMath.GetReadActionLabel("German"));
            Assert.Contains("Astronavigations", NavigationTableBookMath.GetReadActionLabel("de"));
            Assert.Contains("M.Dv. Nr. 655", NavigationTableBookMath.GetReadActionDescription("German"));

            Assert.Contains("Celestial Navigation", NavigationTableBookMath.GetReadActionLabel("English"));
            Assert.Contains("Celestial Navigation", NavigationTableBookMath.GetReadActionLabel("French"));
            Assert.Contains("M.Dv. Nr. 655", NavigationTableBookMath.GetReadActionDescription("English"));
        }

        [Fact]
        public void BookNavigationState_PickUpAndOpen_TransitionsStraightIntoOpenReading()
        {
            var nav = new BookNavigationState(10);
            Assert.True(nav.PickUpAndOpen());
            Assert.Equal(DeskBookState.MovingToReader, nav.State);

            // Step through move -> seamlessly enters OpeningCover (skipping ClosedInHand)
            nav.Step(1f);
            Assert.Equal(DeskBookState.OpeningCover, nav.State);
            Assert.Equal(1f, nav.PoseLerp01, 4);

            // Step through cover open -> OpenReading at spread 0
            nav.Step(1f);
            Assert.Equal(DeskBookState.OpenReading, nav.State);
            Assert.Equal(1f, nav.CoverOpen01, 4);
            Assert.Equal(0, nav.CurrentSpread);
            Assert.True(nav.IsOpenInteractive);

            // Second PickUpAndOpen while already open is rejected
            Assert.False(nav.PickUpAndOpen());
        }

        [Theory]
        [InlineData("de")]
        [InlineData("ru")]
        [InlineData("en")]
        public void CompiledAstroNavBook_HasValidMetaPagesTexturesAndTocRects(string lang)
        {
            string booksRoot = FindBooksRoot();
            Assert.False(string.IsNullOrEmpty(booksRoot));

            string compiled = Path.Combine(booksRoot, "astronav-ftafel", "compiled");
            Assert.True(File.Exists(Path.Combine(compiled, "cover_" + lang + ".png")));
            Assert.True(File.Exists(Path.Combine(compiled, "cover_back.png")));
            Assert.True(File.Exists(Path.Combine(compiled, "cover_" + lang + "_normal.png")));
            Assert.True(File.Exists(Path.Combine(compiled, "cover_" + lang + "_metgloss.png")));
            Assert.True(File.Exists(Path.Combine(compiled, "cover_back_normal.png")));
            Assert.True(File.Exists(Path.Combine(compiled, "cover_back_metgloss.png")));
            Assert.True(File.Exists(Path.Combine(compiled, "page_edge.png")));

            string langDir = Path.Combine(compiled, lang);
            string metaJson = File.ReadAllText(Path.Combine(langDir, "meta.json"));
            BookMetadata meta = BookMetadataParser.Parse(metaJson);
            Assert.NotNull(meta);
            Assert.Equal("astronav-ftafel", meta.BookId);
            Assert.Equal(lang, meta.Language);
            // Pages 31-99 are the full F-Tafel F I-F XI (Tools/ftafel_pages.py), compiled once into common/.
            Assert.Equal(100, meta.PageCount);
            Assert.Equal(50, meta.SpreadCount);
            Assert.Equal(2, meta.TocPageIndex);
            Assert.Equal(26, meta.TocEntries.Count);

            for (int p = 0; p < meta.PageCount; p++)
            {
                string name = "p" + p.ToString("D2") + ".jpg";
                bool local = File.Exists(Path.Combine(langDir, name));
                bool common = File.Exists(Path.Combine(compiled, "common", name));
                Assert.True(local ^ common, "page " + p + " must exist in exactly one of " + lang + "/ or common/");
                Assert.Equal(p >= 31, common);
            }

            for (int i = 0; i < meta.TocEntries.Count; i++)
            {
                BookTocEntry e = meta.TocEntries[i];
                Assert.False(string.IsNullOrEmpty(e.Label));
                Assert.InRange(e.TargetSpread, 0, meta.SpreadCount - 1);
                Assert.True(e.UMin >= 0f && e.UMax <= 1f && e.UMin < e.UMax);
                Assert.True(e.VMin >= 0f && e.VMax <= 1f && e.VMin < e.VMax);
                // Every row must sit above the hint line and page number (bottom 136 px of 1448).
                Assert.True(e.VMin > 136f / 1448f, "TOC row " + i + " overflows the page bottom");
                float midU = (e.UMin + e.UMax) * 0.5f;
                float midV = (e.VMin + e.VMax) * 0.5f;
                Assert.Equal(i, meta.FindTocEntryAtUv(meta.TocPageIndex, midU, midV));
            }
        }
    }
}
