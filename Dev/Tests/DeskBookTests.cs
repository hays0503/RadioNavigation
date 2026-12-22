using System;
using System.IO;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class DeskBookTests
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

        [Fact]
        public void MetadataParser_LiteralsAndOddNumbersDoNotDropOrThrow()
        {
            // true/false/null before the counts used to end the object early
            // (every later key lost); a text value in a number field threw.
            const string json = "{\"bookId\":\"x\",\"draft\":true,\"cover\":null,\"archived\":false," +
                "\"pageCount\":\"12\",\"spreadCount\":6,\"tocPageIndex\":\"n/a\"," +
                "\"tocEntries\":[{\"label\":\"A\",\"targetSpread\":2,\"uMin\":\"0.25\",\"vMin\":true}]}";
            BookMetadata meta = BookMetadataParser.Parse(json);
            Assert.NotNull(meta);
            Assert.Equal("x", meta.BookId);
            Assert.Equal(12, meta.PageCount);
            Assert.Equal(6, meta.SpreadCount);
            Assert.Equal(-1, meta.TocPageIndex);
            Assert.Single(meta.TocEntries);
            Assert.Equal(2, meta.TocEntries[0].TargetSpread);
            Assert.Equal(0.25f, meta.TocEntries[0].UMin);
            Assert.Equal(0f, meta.TocEntries[0].VMin);
        }

        [Fact]
        public void NavigationState_FullLifecycle_PickupOpenFlipTocAndEscClose()
        {
            var nav = new BookNavigationState(10);
            Assert.Equal(DeskBookState.RestingClosed, nav.State);
            Assert.False(nav.IsActiveForReader);
            Assert.False(nav.RequestClose());

            // Click on desk -> moves to reader CLOSED
            Assert.True(nav.ClickRestingBook());
            Assert.Equal(DeskBookState.MovingToReader, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.ClosedInHand, nav.State);
            Assert.Equal(0f, nav.CoverOpen01, 4);

            // Click closed book in hand -> opens to title spread (spread 0)
            Assert.True(nav.ClickClosedInHand());
            Assert.Equal(DeskBookState.OpeningCover, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.OpenReading, nav.State);
            Assert.Equal(0, nav.CurrentSpread);
            Assert.Equal(0, nav.LeftStaticPageIndex);
            Assert.Equal(1, nav.RightStaticPageIndex);

            // Click right page -> flips to spread 1 (TOC + T3PLLa38)
            Assert.True(nav.ClickRightPage(-1));
            Assert.True(nav.IsFlipping);
            Assert.True(nav.FlipForward);
            Assert.Equal(0, nav.LeftStaticPageIndex);
            Assert.Equal(3, nav.RightStaticPageIndex);
            Assert.Equal(1, nav.TurningFrontPageIndex);
            Assert.Equal(2, nav.TurningBackPageIndex);
            nav.Step(1f);
            Assert.False(nav.IsFlipping);
            Assert.Equal(1, nav.CurrentSpread);

            // Click TOC chapter -> jumps to spread 6 (Bushmills) via fast staggered flips
            Assert.True(nav.ClickLeftPage(6));
            Assert.True(nav.IsFlipping);
            for (int i = 0; i < 6 && nav.IsFlipping; i++)
                nav.Step(0.3f);
            Assert.False(nav.IsFlipping);
            Assert.Equal(6, nav.CurrentSpread);

            // Click left page -> flips backward to spread 5
            Assert.True(nav.ClickLeftPage(-1));
            Assert.True(nav.IsFlipping);
            Assert.False(nav.FlipForward);
            nav.Step(1f);
            Assert.Equal(5, nav.CurrentSpread);

            // Esc RequestClose closes cover then returns smoothly to desk
            Assert.True(nav.RequestClose());
            Assert.Equal(DeskBookState.ClosingCover, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.ReturningToDesk, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.RestingClosed, nav.State);
            Assert.False(nav.IsActiveForReader);
        }

        [Fact]
        public void PageCurlMath_MatchesStaticEndpointsAndLiftsWithCornerPeel()
        {
            const float w = 0.165f;
            const float h = 0.233f;

            // t=0 right rest matches right static page
            float sx0, sy0, sz0, tx0, ty0, tz0;
            BookPageCurlMath.EvaluateStaticPagePoint(w, h, false, 0.5f, 0.5f, out sx0, out sy0, out sz0);
            BookPageCurlMath.EvaluateTurningPagePoint(w, h, 0.5f, 0.5f, 0f, out tx0, out ty0, out tz0);
            Assert.Equal(sx0, tx0, 3);
            Assert.Equal(sy0, ty0, 3);
            Assert.Equal(sz0, tz0, 3);

            // t=1 left rest matches left static page (note uFromSpine=0.5 -> static left u=0.5)
            float sx1, sy1, sz1, tx1, ty1, tz1;
            BookPageCurlMath.EvaluateStaticPagePoint(w, h, true, 0.5f, 0.5f, out sx1, out sy1, out sz1);
            BookPageCurlMath.EvaluateTurningPagePoint(w, h, 0.5f, 0.5f, 1f, out tx1, out ty1, out tz1);
            Assert.Equal(sx1, tx1, 3);
            Assert.Equal(sy1, ty1, 3);
            Assert.Equal(sz1, tz1, 3);

            // Mid-turn t=0.5 lifts substantially into +Y and top corner leads bottom corner (diagonal Skyrim peel)
            float topX, topY, topZ, botX, botY, botZ;
            BookPageCurlMath.EvaluateTurningPagePoint(w, h, 1f, 1f, 0.5f, out topX, out topY, out topZ);
            BookPageCurlMath.EvaluateTurningPagePoint(w, h, 1f, 0f, 0.5f, out botX, out botY, out botZ);
            Assert.True(topY > 0.08f, "Mid-turn leaf should arc high above book");
            Assert.True(topX < botX, "Top outer corner should lead bottom outer corner during right-to-left flip");
        }

        [Fact]
        public void SpineBinding_SharedGutterHasZeroCliffAndSymmetricCoverAngle()
        {
            const float w = 0.165f;
            const float h = 0.233f;

            Assert.Equal(180f, BookPageCurlMath.CoverOpenAngleDeg, 3);

            for (int spread = 0; spread < 10; spread++)
            {
                float leftH, rightH;
                BookPageCurlMath.ComputeOpenEdgeHeights(spread, 10, 1f, out leftH, out rightH);

                // At spine (left page u=1, right page u=0): both meet at exact same (x=0, y=0) -> zero cliff
                float lx, ly, lz, rx, ry, rz;
                BookPageCurlMath.EvaluateStaticPagePoint(w, h, true, 1f, 0.5f, leftH, 1f, out lx, out ly, out lz);
                BookPageCurlMath.EvaluateStaticPagePoint(w, h, false, 0f, 0.5f, rightH, 1f, out rx, out ry, out rz);
                Assert.Equal(0f, lx, 4);
                Assert.Equal(0f, rx, 4);
                Assert.Equal(0f, ly, 4);
                Assert.Equal(0f, ry, 4);

                // Turning leaf matches right static page at t=0 and left static page at t=1
                float srx, sry, srz, trx, try_, trz;
                BookPageCurlMath.EvaluateStaticPagePoint(w, h, false, 0.6f, 0.5f, rightH, 1f, out srx, out sry, out srz);
                BookPageCurlMath.EvaluateTurningPagePoint(w, h, 0.6f, 0.5f, 0f, rightH, leftH, out trx, out try_, out trz);
                Assert.Equal(srx, trx, 3);
                Assert.Equal(sry, try_, 3);

                float slx, sly, slz, tlx, tly, tlz;
                BookPageCurlMath.EvaluateStaticPagePoint(w, h, true, 0.4f, 0.5f, leftH, 1f, out slx, out sly, out slz);
                BookPageCurlMath.EvaluateTurningPagePoint(w, h, 0.6f, 0.5f, 1f, rightH, leftH, out tlx, out tly, out tlz);
                Assert.Equal(slx, tlx, 3);
                Assert.Equal(sly, tly, 3);
            }
        }

        [Fact]
        public void HandPanAndRmbTracker_DistinguishesQuickClickFromDragAndClampsBounds()
        {
            var tracker = new BookRmbDragTracker();
            tracker.Begin(500f, 500f);
            float dx, dy;
            Assert.False(tracker.Move(502f, 501f, out dx, out dy));
            Assert.False(tracker.IsDragging);
            bool quickClick;
            Assert.True(tracker.End(out quickClick));
            Assert.True(quickClick);

            // Drag beyond threshold pans the book and does NOT trigger quick-click close on release
            tracker.Begin(500f, 500f);
            Assert.True(tracker.Move(520f, 515f, out dx, out dy));
            Assert.True(tracker.IsDragging);
            Assert.Equal(20f, dx, 3);
            Assert.Equal(15f, dy, 3);
            Assert.True(tracker.End(out quickClick));
            Assert.False(quickClick);

            // Pan math scales positively with drag and clamps inside viewport bounds
            float panX = 0f;
            float panY = 0f;
            BookHandPanMath.StepPan(ref panX, ref panY, 120f, -80f, 0.255f, 1080f, 55f);
            Assert.True(panX > 0.01f && panX < BookHandPanMath.MaxPanRightM);
            Assert.True(panY < -0.005f && panY > -BookHandPanMath.MaxPanUpM);

            BookHandPanMath.StepPan(ref panX, ref panY, 50000f, -50000f, 0.255f, 1080f, 55f);
            Assert.Equal(BookHandPanMath.MaxPanRightM, panX, 4);
            Assert.Equal(-BookHandPanMath.MaxPanUpM, panY, 4);

            // Non-finite deltas are safely ignored
            BookHandPanMath.StepPan(ref panX, ref panY, float.NaN, float.PositiveInfinity, 0.255f, 1080f, 55f);
            Assert.Equal(BookHandPanMath.MaxPanRightM, panX, 4);
            Assert.Equal(-BookHandPanMath.MaxPanUpM, panY, 4);
        }

        [Fact]
        public void OpenOnDesk_LayFlipPickupAndCloseLifecycle()
        {
            var nav = new BookNavigationState(10);
            Assert.True(nav.ClickRestingBook());
            nav.Step(1f);
            Assert.True(nav.ClickClosedInHand());
            nav.Step(1f);
            Assert.True(nav.ClickRightPage(-1));
            nav.Step(1f);
            Assert.Equal(1, nav.CurrentSpread);

            // Lay open on desk -> stays open at spread 1, frees reader hands
            Assert.True(nav.PlaceOpenOnDesk());
            Assert.Equal(DeskBookState.PlacingOpenOnDesk, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.RestingOpenOnDesk, nav.State);
            Assert.False(nav.IsActiveForReader);
            Assert.True(nav.IsOpenInteractive);
            Assert.True(nav.IsLyingOpenOnDesk);
            Assert.Equal(1f, nav.CoverOpen01, 4);
            Assert.Equal(0f, nav.PoseLerp01, 4);

            // Can flip pages & jump TOC while lying open on desk
            Assert.True(nav.ClickRightPage(-1));
            nav.Step(1f);
            Assert.Equal(2, nav.CurrentSpread);
            Assert.Equal(DeskBookState.RestingOpenOnDesk, nav.State);

            // Pick up open book from desk -> stays open at spread 2 in hands
            Assert.True(nav.PickUpOpenFromDesk());
            Assert.Equal(DeskBookState.PickingUpOpen, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.OpenReading, nav.State);
            Assert.True(nav.IsActiveForReader);
            Assert.Equal(2, nav.CurrentSpread);

            // Lay back on desk and close directly on desk
            Assert.True(nav.PlaceOpenOnDesk());
            nav.Step(1f);
            Assert.True(nav.CloseOnDesk());
            Assert.Equal(DeskBookState.ClosingCoverOnDesk, nav.State);
            nav.Step(1f);
            Assert.Equal(DeskBookState.RestingClosed, nav.State);
            Assert.Equal(0f, nav.CoverOpen01, 4);
            Assert.Equal(0f, nav.PoseLerp01, 4);

            // Action bar localized labels
            string pRu, sRu, pDeskRu, sDeskRu;
            BookActionBarLabels.Resolve("ru", false, out pRu, out sRu);
            BookActionBarLabels.Resolve("ru", true, out pDeskRu, out sDeskRu);
            Assert.Equal("На стол", pRu);
            Assert.Null(sRu);
            Assert.Equal("В руки", pDeskRu);
            Assert.Equal("Закрыть", sDeskRu);

            // Desk action bar hides when book spine leaves viewport; in-hand bar clamps inside edges
            float bx, by;
            Assert.False(BookActionBarLabels.TryComputeBarScreenPosition(-40f, 300f, 200f, 1920f, 1080f, true, out bx, out by));
            Assert.False(BookActionBarLabels.TryComputeBarScreenPosition(800f, -15f, 200f, 1920f, 1080f, true, out bx, out by));
            Assert.True(BookActionBarLabels.TryComputeBarScreenPosition(900f, 220f, 200f, 1920f, 1080f, true, out bx, out by));
            Assert.Equal(900f, bx, 3);
            Assert.Equal(220f, by, 3);
            Assert.True(BookActionBarLabels.TryComputeBarScreenPosition(960f, -20f, 120f, 1920f, 1080f, false, out bx, out by));
            Assert.Equal(28f, by, 3);

            // Desk bar only shows on hover over book/bar and hides cleanly after brief linger
            float linger = 0f;
            Assert.False(BookActionBarLabels.StepHoverVisibility(true, false, 0.016f, ref linger));
            Assert.True(BookActionBarLabels.StepHoverVisibility(true, true, 0.016f, ref linger));
            Assert.True(BookActionBarLabels.StepHoverVisibility(true, false, 0.10f, ref linger));
            Assert.False(BookActionBarLabels.StepHoverVisibility(true, false, 0.25f, ref linger));
            Assert.True(BookActionBarLabels.StepHoverVisibility(false, false, 0.016f, ref linger));
        }

        [Fact]
        public void LanguageCodeAndStackRatios_MapCleanly()
        {
            Assert.Equal("ru", BookNavigationState.ResolveLanguageCode("Russian"));
            Assert.Equal("de", BookNavigationState.ResolveLanguageCode("German"));
            Assert.Equal("en", BookNavigationState.ResolveLanguageCode("English"));
            Assert.Equal("en", BookNavigationState.ResolveLanguageCode("French"));

            float l0, r0, lEnd, rEnd;
            BookNavigationState.ComputeStackRatios(0, 10, out l0, out r0);
            BookNavigationState.ComputeStackRatios(9, 10, out lEnd, out rEnd);
            Assert.True(l0 < r0);
            Assert.True(lEnd > rEnd);
            Assert.Equal(1f, l0 + r0, 3);
            Assert.Equal(1f, lEnd + rEnd, 3);
        }

        [Theory]
        [InlineData("de")]
        [InlineData("ru")]
        [InlineData("en")]
        public void CompiledElektraSonneBook_HasValidMetaPagesTexturesAndTocRects(string lang)
        {
            string booksRoot = FindBooksRoot();
            Assert.False(string.IsNullOrEmpty(booksRoot));

            string compiled = Path.Combine(booksRoot, "elektra-sonne", "compiled");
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
            Assert.Equal("elektra-sonne", meta.BookId);
            Assert.Equal(lang, meta.Language);
            Assert.Equal(22, meta.PageCount);
            Assert.Equal(11, meta.SpreadCount);
            Assert.Equal(2, meta.TocPageIndex);
            Assert.Equal(14, meta.TocEntries.Count);

            for (int p = 0; p < meta.PageCount; p++)
                Assert.True(File.Exists(Path.Combine(langDir, "p" + p.ToString("D2") + ".jpg")));

            for (int i = 0; i < meta.TocEntries.Count; i++)
            {
                BookTocEntry e = meta.TocEntries[i];
                Assert.False(string.IsNullOrEmpty(e.Label));
                Assert.InRange(e.TargetSpread, 0, meta.SpreadCount - 1);
                Assert.True(e.UMin >= 0f && e.UMax <= 1f && e.UMin < e.UMax);
                Assert.True(e.VMin >= 0f && e.VMax <= 1f && e.VMin < e.VMax);
                float midU = (e.UMin + e.UMax) * 0.5f;
                float midV = (e.VMin + e.VMax) * 0.5f;
                Assert.Equal(i, meta.FindTocEntryAtUv(meta.TocPageIndex, midU, midV));
            }
        }
    }
}
