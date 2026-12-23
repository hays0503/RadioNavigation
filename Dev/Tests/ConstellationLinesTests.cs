using System.Linq;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Data integrity for the generated constellation line table: every index
    /// must point into StarCatalog.Stars, and each polyline needs at least two
    /// points. Catches a regenerated table drifting from the catalog.
    /// </summary>
    public sealed class ConstellationLinesTests
    {
        [Fact]
        public void Polylines_NonEmpty()
        {
            Assert.NotEmpty(ConstellationLines.Polylines);
        }

        [Fact]
        public void Polylines_IndicesWithinStarCatalog()
        {
            int max = StarCatalog.Stars.Length - 1;
            for (int i = 0; i < ConstellationLines.Polylines.Length; i++)
            {
                int[] line = ConstellationLines.Polylines[i];
                Assert.True(line.Length >= 2,
                    "polyline " + i + " has fewer than 2 points");
                for (int j = 0; j < line.Length; j++)
                {
                    Assert.InRange(line[j], 0, max);
                }
            }
        }

        /// <summary>
        /// Stellarium "modern" runs these lines through HIP 10826, 30665 and
        /// 33165, all fainter than V 6.0. A catalog without them silently loses
        /// the whole polylines (ADR-022).
        /// </summary>
        [Theory]
        [InlineData("Cetus, Mira to epsilon", new[] { 10826, 12390 })]
        [InlineData("Cetus, Mira to the head", new[] { 10826, 12387, 12706, 14135, 13954, 12828, 11484, 12093, 12706 })]
        [InlineData("Canis Major, sigma to xi2", new[] { 33856, 33165, 31592, 31416 })]
        [InlineData("Monoceros, 17 Mon to HIP 30665", new[] { 32533, 31978, 30665 })]
        public void Polylines_KeepLinesThroughFaintStars(string figure, int[] hips)
        {
            Assert.True(ConstellationLines.Polylines.Any(line =>
                line.Select(i => StarCatalog.Stars[i].Hip).SequenceEqual(hips)), figure + " is missing");
        }
    }
}
