using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Pins the B-V → RGB map that the point-star mesh and the Sternspreiz
    /// streak field now share (one source of truth).
    /// </summary>
    public sealed class StarColorTests
    {
        private static void FromBv(float bv, out float r, out float g, out float b)
        {
            StarColor.FromBv(bv, out r, out g, out b);
        }

        [Fact]
        public void BlueEnd_UsesFixedBlueTint()
        {
            FromBv(-0.5f, out float r, out float g, out float b);
            Assert.Equal(0.6f, r, 6);
            Assert.Equal(0.7f, g, 6);
            Assert.Equal(1.0f, b, 6);
        }

        [Fact]
        public void ZeroBv_IsWhite()
        {
            FromBv(0f, out float r, out float g, out float b);
            Assert.Equal(1f, r, 6);
            Assert.Equal(1f, g, 6);
            Assert.Equal(1f, b, 6);
        }

        [Fact]
        public void DeepRed_IsClampedAtTheTopSegment()
        {
            FromBv(2.5f, out float r, out float g, out float b);
            Assert.Equal(1f, r, 6);
            Assert.Equal(0.3f, g, 6);
            Assert.Equal(0.1f, b, 6);
        }

        [Fact]
        public void Colour_NeverJumps()
        {
            // A star reddens as it sinks, so it crosses every seam of the map.
            FromBv(-0.6f, out float r0, out float g0, out float b0);
            for (int i = -599; i <= 2000; i++)
            {
                FromBv(i * 0.001f, out float r, out float g, out float b);
                Assert.InRange(r - r0, -0.002f, 0.002f);
                Assert.InRange(g - g0, -0.002f, 0.002f);
                Assert.InRange(b - b0, -0.002f, 0.002f);
                r0 = r;
                g0 = g;
                b0 = b;
            }
        }

        [Fact]
        public void WarmSegments_LoseBlueMonotonically()
        {
            FromBv(0.5f, out _, out _, out float bLow);
            FromBv(0.75f, out _, out _, out float bMid);
            FromBv(1.4f, out _, out _, out float bHigh);

            Assert.True(bMid < bLow);
            Assert.True(bHigh < bMid);
        }

        [Fact]
        public void Channels_StayInRange()
        {
            for (float bv = -1f; bv <= 3f; bv += 0.05f)
            {
                FromBv(bv, out float r, out float g, out float b);
                Assert.InRange(r, 0f, 1f);
                Assert.InRange(g, 0f, 1f);
                Assert.InRange(b, 0f, 1f);
            }
        }
    }
}
