using System;
using UBOAT.Mods.RadioNavigation;
using Xunit;

namespace RadioNavigation.Tests
{
    public sealed class T3PLLa38SaveTests
    {
        [Fact]
        public void DistinctReceiverSettingsRoundTrip()
        {
            var source = new T3PLLa38SaveSnapshot
            {
                PowerOn = true, BandIndex = 2, DialBlenderDeg = -27f,
                VolumeDeg = 30f, FeedbackDeg = -2f, HeaterBattery01 = 0.4f,
                AnodeBattery01 = 0.7f, HTrimmerDeg = -65f, BattTestIndex = 8,
                GroundConnected = false, RundEmpfangOn = false, SeiteMode = true,
                ReglerPeilenDeg = -40f, ReglerSeiteDeg = 220f, LoopRelativeDeg = 174.4f,
                LidAttached = true, LidOpen = false, DoorTubesOpen = true,
                CoverAntennaOpen = true, CapBatteryOpen = true, Warmup01 = 0.6f,
                TubeConditions = (int)T3TubeCondition.BurnedOut | ((int)T3TubeCondition.Broken << 10),
                ScreenGridHealth01 = 0.42f
            };
            string encoded = source.Encode();

            Assert.True(T3PLLa38SaveSnapshot.TryDecode(encoded, out var decoded));
            Assert.Equal(174.4f, decoded.LoopRelativeDeg);
            Assert.Equal(2, decoded.BandIndex);
            Assert.True(decoded.PowerOn);
            Assert.Equal(0.42f, decoded.ScreenGridHealth01, 4);
            Assert.Equal(encoded, decoded.Encode());
            Assert.Equal("Tube I: burned out", T3PLLa38ControlMath.FormatTubeCondition(0,
                T3PLLa38ControlMath.GetTubeCondition(decoded.TubeConditions, 0), "English"));
            Assert.Equal("Tube VI: broken", T3PLLa38ControlMath.FormatTubeCondition(5,
                T3PLLa38ControlMath.GetTubeCondition(decoded.TubeConditions, 5), "English"));
        }

        [Fact]
        public void LegacyPayloadRestoresWithSixWorkingTubes()
        {
            var snapshot = new T3PLLa38SaveSnapshot { BandIndex = 3 };
            byte[] bytes = Convert.FromBase64String(snapshot.Encode());
            Array.Resize(ref bytes, 58);
            bytes[0] = 1;

            Assert.True(T3PLLa38SaveSnapshot.TryDecode(Convert.ToBase64String(bytes), out var decoded));
            Assert.Equal(3, decoded.BandIndex);
            Assert.Equal(0, decoded.TubeConditions);
            Assert.Equal(1f, decoded.ScreenGridHealth01, 4);
            Assert.False(T3PLLa38SaveSnapshot.TryDecode(
                new T3PLLa38SaveSnapshot { TubeConditions = 3 }.Encode(), out _));

            // V2 62-byte payload backwards compatibility
            byte[] v2Bytes = Convert.FromBase64String(new T3PLLa38SaveSnapshot
            {
                BandIndex = 4,
                TubeConditions = (int)T3TubeCondition.Broken
            }.Encode());
            Array.Resize(ref v2Bytes, 62);
            v2Bytes[0] = 2;
            Assert.True(T3PLLa38SaveSnapshot.TryDecode(Convert.ToBase64String(v2Bytes), out var v2Decoded));
            Assert.Equal(4, v2Decoded.BandIndex);
            Assert.Equal(T3TubeCondition.Broken, T3PLLa38ControlMath.GetTubeCondition(v2Decoded.TubeConditions, 0));
            Assert.Equal(1f, v2Decoded.ScreenGridHealth01, 4);
        }

        [Fact]
        public void MissingOrInvalidPayloadNeverReturnsPartialSettings()
        {
            Assert.False(T3PLLa38SaveSnapshot.TryDecode(null, out var missing));
            Assert.Null(missing);
            var invalid = new T3PLLa38SaveSnapshot { HeaterBattery01 = float.NaN, BandIndex = 5 };
            Assert.False(T3PLLa38SaveSnapshot.TryDecode(invalid.Encode(), out var badSettings));
            Assert.Null(badSettings);

            byte[] unknownVersion = Convert.FromBase64String(new T3PLLa38SaveSnapshot().Encode());
            unknownVersion[0] = 255;
            Assert.False(T3PLLa38SaveSnapshot.TryDecode(Convert.ToBase64String(unknownVersion), out var unknown));
            Assert.Null(unknown);
        }
    }
}
