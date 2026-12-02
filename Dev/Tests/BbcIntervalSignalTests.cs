using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class BbcIntervalSignalTests
    {
        [Fact]
        public void EvaluateIntervalTone_EmitsThreeShortG4AndOneLongEb4ThenCarrierBed()
        {
            float hz, env;

            BbcIntervalSignalMath.EvaluateIntervalTone(0.08, out hz, out env);
            Assert.Equal(BbcIntervalSignalMath.NoteShortHz, hz, 2);
            Assert.True(env > 0.5f);

            BbcIntervalSignalMath.EvaluateIntervalTone(0.34, out hz, out env);
            Assert.Equal(BbcIntervalSignalMath.NoteShortHz, hz, 2);
            Assert.True(env > 0.5f);

            BbcIntervalSignalMath.EvaluateIntervalTone(0.60, out hz, out env);
            Assert.Equal(BbcIntervalSignalMath.NoteShortHz, hz, 2);
            Assert.True(env > 0.5f);

            BbcIntervalSignalMath.EvaluateIntervalTone(1.10, out hz, out env);
            Assert.Equal(BbcIntervalSignalMath.NoteLongHz, hz, 2);
            Assert.True(env > 0.4f);

            BbcIntervalSignalMath.EvaluateIntervalTone(2.50, out hz, out env);
            Assert.Equal(0f, hz);
            Assert.Equal(0f, env);
        }

        [Fact]
        public void NormalizeCycleTime_WrapsPeriodicAndHandlesNonFinite()
        {
            Assert.Equal(0.0, BbcIntervalSignalMath.NormalizeCycleTime(double.NaN), 6);
            Assert.Equal(0.0, BbcIntervalSignalMath.NormalizeCycleTime(double.PositiveInfinity), 6);
            Assert.Equal(0.5, BbcIntervalSignalMath.NormalizeCycleTime(BbcIntervalSignalMath.CycleDurationSec + 0.5), 4);
            Assert.InRange(BbcIntervalSignalMath.NormalizeCycleTime(-0.5), 3.69, 3.71);
        }
    }
}
