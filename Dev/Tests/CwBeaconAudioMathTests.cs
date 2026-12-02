using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class CwBeaconAudioMathTests
    {
        [Fact]
        public void BuildMessage_FormatsStandardNavalCwCallsign()
        {
            Assert.Equal("VVV DE DAN K", CwBeaconAudioMath.BuildMessage("dan"));
            Assert.Equal("VVV DE GYA K", CwBeaconAudioMath.BuildMessage(" GYA "));
            Assert.Equal("VVV K", CwBeaconAudioMath.BuildMessage(""));
        }

        [Fact]
        public void BuildUnitPattern_ContainsBothKeyDownMarksAndSilenceGapsAndHomingDash()
        {
            byte[] units = CwBeaconAudioMath.BuildUnitPattern(CwBeaconAudioMath.BuildMessage("DAN"));
            Assert.True(units.Length > 100);

            int onUnits = 0;
            int offUnits = 0;
            int maxRunOn = 0;
            int curRun = 0;
            for (int i = 0; i < units.Length; i++)
            {
                if (units[i] != 0)
                {
                    onUnits++;
                    curRun++;
                    if (curRun > maxRunOn) maxRunOn = curRun;
                }
                else
                {
                    offUnits++;
                    curRun = 0;
                }
            }

            Assert.True(onUnits > 40);
            Assert.True(offUnits > 40);
            Assert.True(maxRunOn >= 28, "Expected a sustained DF homing dash for Peilrahmen nulling");
        }

        [Fact]
        public void EvaluateEnvelope_RampsSmoothlyAndWrapsPeriodically()
        {
            byte[] units = CwBeaconAudioMath.BuildUnitPattern("VVV DE DAN K");
            float dot = CwBeaconAudioMath.DefaultDotDurationSec;
            double totalSec = units.Length * (double)dot;

            // Midpoint of first dot unit is full 1.0
            float midFirst = CwBeaconAudioMath.EvaluateEnvelope(units, dot * 0.5, dot);
            Assert.Equal(1f, midFirst, 4);

            // Very start of first dot unit ramps up smoothly from 0
            float startEdge = CwBeaconAudioMath.EvaluateEnvelope(units, 0.0, dot);
            Assert.Equal(0f, startEdge, 4);

            // Periodicity across full cycle boundary
            float wrapped = CwBeaconAudioMath.EvaluateEnvelope(units, totalSec + dot * 0.5, dot);
            Assert.Equal(midFirst, wrapped, 4);

            // Invalid inputs safely return 0
            Assert.Equal(0f, CwBeaconAudioMath.EvaluateEnvelope(null, 1.0, dot));
            Assert.Equal(0f, CwBeaconAudioMath.EvaluateEnvelope(Array.Empty<byte>(), 1.0, dot));
            Assert.Equal(0f, CwBeaconAudioMath.EvaluateEnvelope(units, double.NaN, dot));
        }
    }
}
