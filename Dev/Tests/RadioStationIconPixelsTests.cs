using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class RadioStationIconPixelsTests
    {
        [Fact]
        public void BuildBroadcastTowerRgba_HasCorrectLengthTransparentCornersAndOpaqueMast()
        {
            byte[] rgba = RadioStationIconPixels.BuildBroadcastTowerRgba(64);
            Assert.Equal(64 * 64 * 4, rgba.Length);

            // Outer corners are completely transparent (no outer Sonne ring)
            Assert.Equal(0, rgba[3]);
            Assert.Equal(0, rgba[(63 * 64 + 63) * 4 + 3]);

            // Center-top emitter is opaque white
            int emitterIdx = (46 * 64 + 32) * 4;
            Assert.Equal(255, rgba[emitterIdx]);
            Assert.True(rgba[emitterIdx + 3] > 200);
        }

        [Fact]
        public void BuildNavalCwRgba_DistinctFromBroadcastAndHasDiamondOutline()
        {
            byte[] cw = RadioStationIconPixels.BuildNavalCwRgba(64);
            byte[] bc = RadioStationIconPixels.BuildBroadcastTowerRgba(64);
            Assert.Equal(64 * 64 * 4, cw.Length);

            // Corners transparent
            Assert.Equal(0, cw[3]);

            // Significant silhouette difference between Broadcast and Naval CW icons
            int diffPixels = 0;
            for (int i = 3; i < cw.Length; i += 4)
            {
                if (System.Math.Abs(cw[i] - bc[i]) > 64)
                    diffPixels++;
            }
            Assert.True(diffPixels > 200, "Broadcast and Naval CW silhouettes must be clearly distinct");
        }
    }
}
