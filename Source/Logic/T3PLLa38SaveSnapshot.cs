using System;
using System.IO;

namespace UBOAT.Mods.RadioNavigation
{
    internal sealed class T3PLLa38SaveSnapshot
    {
        internal bool PowerOn;
        internal int BandIndex = 1;
        internal float DialBlenderDeg;
        internal float VolumeDeg = T3PLLa38ControlMath.VolumeMaxDeg;
        internal float FeedbackDeg;
        internal float HeaterBattery01 = 1;
        internal float AnodeBattery01 = 1;
        internal float HTrimmerDeg;
        internal int BattTestIndex;
        internal bool GroundConnected = true;
        internal bool RundEmpfangOn = true;
        internal bool SeiteMode;
        internal float ReglerPeilenDeg;
        internal float ReglerSeiteDeg = 60;
        internal float LoopRelativeDeg;
        internal bool LidAttached;
        internal bool LidOpen = true;
        internal bool DoorTubesOpen;
        internal bool CoverAntennaOpen;
        internal bool CapBatteryOpen;
        internal float Warmup01;
        internal int TubeConditions;
        internal float ScreenGridHealth01 = 1f;

        private const byte Version = 3;
        private const int V1PayloadSize = 58;
        private const int V1EncodedSize = ((V1PayloadSize + 2) / 3) * 4;
        private const int V2PayloadSize = V1PayloadSize + sizeof(int);
        private const int V2EncodedSize = ((V2PayloadSize + 2) / 3) * 4;
        private const int PayloadSize = V2PayloadSize + sizeof(float);
        private const int EncodedSize = ((PayloadSize + 2) / 3) * 4;

        internal string Encode()
        {
            using (var stream = new MemoryStream(PayloadSize))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Version);
                writer.Write(PowerOn);
                writer.Write(BandIndex);
                writer.Write(DialBlenderDeg);
                writer.Write(VolumeDeg);
                writer.Write(FeedbackDeg);
                writer.Write(HeaterBattery01);
                writer.Write(AnodeBattery01);
                writer.Write(HTrimmerDeg);
                writer.Write(BattTestIndex);
                writer.Write(GroundConnected);
                writer.Write(RundEmpfangOn);
                writer.Write(SeiteMode);
                writer.Write(ReglerPeilenDeg);
                writer.Write(ReglerSeiteDeg);
                writer.Write(LoopRelativeDeg);
                writer.Write(LidAttached);
                writer.Write(LidOpen);
                writer.Write(DoorTubesOpen);
                writer.Write(CoverAntennaOpen);
                writer.Write(CapBatteryOpen);
                writer.Write(Warmup01);
                writer.Write(TubeConditions);
                writer.Write(ScreenGridHealth01);
                writer.Flush();
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        internal static bool TryDecode(string payload, out T3PLLa38SaveSnapshot snapshot)
        {
            snapshot = null;
            if (!IsSupportedEncodedLength(payload))
                return false;

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(payload);
            }
            catch (FormatException)
            {
                return false;
            }

            byte payloadVersion;
            if (!TryValidatePayloadHeader(bytes, out payloadVersion))
                return false;

            using (var stream = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(stream))
            {
                reader.ReadByte();
                var candidate = ReadCoreFields(reader);
                if (payloadVersion >= 2)
                    candidate.TubeConditions = reader.ReadInt32();
                if (payloadVersion >= 3)
                    candidate.ScreenGridHealth01 = reader.ReadSingle();
                if (!candidate.IsValid())
                    return false;
                snapshot = candidate;
                return true;
            }
        }

        private static bool IsSupportedEncodedLength(string payload)
        {
            if (payload == null)
                return false;
            return payload.Length == EncodedSize
                || payload.Length == V2EncodedSize
                || payload.Length == V1EncodedSize;
        }

        private static bool TryValidatePayloadHeader(byte[] bytes, out byte version)
        {
            version = bytes.Length > 0 ? bytes[0] : (byte)0;
            if (version == 1)
                return bytes.Length == V1PayloadSize;
            if (version == 2)
                return bytes.Length == V2PayloadSize;
            if (version == Version)
                return bytes.Length == PayloadSize;
            return false;
        }

        private static T3PLLa38SaveSnapshot ReadCoreFields(BinaryReader reader)
        {
            return new T3PLLa38SaveSnapshot
            {
                PowerOn = reader.ReadBoolean(),
                BandIndex = reader.ReadInt32(),
                DialBlenderDeg = reader.ReadSingle(),
                VolumeDeg = reader.ReadSingle(),
                FeedbackDeg = reader.ReadSingle(),
                HeaterBattery01 = reader.ReadSingle(),
                AnodeBattery01 = reader.ReadSingle(),
                HTrimmerDeg = reader.ReadSingle(),
                BattTestIndex = reader.ReadInt32(),
                GroundConnected = reader.ReadBoolean(),
                RundEmpfangOn = reader.ReadBoolean(),
                SeiteMode = reader.ReadBoolean(),
                ReglerPeilenDeg = reader.ReadSingle(),
                ReglerSeiteDeg = reader.ReadSingle(),
                LoopRelativeDeg = reader.ReadSingle(),
                LidAttached = reader.ReadBoolean(),
                LidOpen = reader.ReadBoolean(),
                DoorTubesOpen = reader.ReadBoolean(),
                CoverAntennaOpen = reader.ReadBoolean(),
                CapBatteryOpen = reader.ReadBoolean(),
                Warmup01 = reader.ReadSingle(),
            };
        }

        private bool IsValid()
        {
            return InRange(BandIndex, 0, DialConfig.Bands.Length - 1)
                && InRange(DialBlenderDeg, -T3PLLa38ControlMath.DialHalfSpanDeg, T3PLLa38ControlMath.DialHalfSpanDeg)
                && InRange(VolumeDeg, -T3PLLa38ControlMath.VolumeMaxDeg, T3PLLa38ControlMath.VolumeMaxDeg)
                && InRange(FeedbackDeg, -T3PLLa38ControlMath.FeedbackMaxDeg, T3PLLa38ControlMath.FeedbackMaxDeg)
                && InRange(HeaterBattery01, 0, 1)
                && InRange(AnodeBattery01, 0, 1)
                && InRange(HTrimmerDeg, T3PLLa38ControlMath.HTrimmerMinDeg, T3PLLa38ControlMath.HTrimmerMaxDeg)
                && InRange(BattTestIndex, 0, T3PLLa38ControlMath.BattTestAnglesBlenderDeg.Length - 1)
                && InRange(ReglerPeilenDeg, -T3PLLa38ControlMath.ReglerPeilenMaxDeg, T3PLLa38ControlMath.ReglerPeilenMaxDeg)
                && InRange(ReglerSeiteDeg, 0, T3PLLa38ControlMath.ReglerSeiteMaxDeg)
                && InRange(LoopRelativeDeg, 0, 360)
                && InRange(Warmup01, 0, 1)
                && InRange(ScreenGridHealth01, 0, 1)
                && HasValidTubeConditions();
        }

        private bool HasValidTubeConditions()
        {
            if (TubeConditions < 0 || TubeConditions > 0xFFF)
                return false;
            for (int index = 0; index < 6; index++)
            {
                if (T3PLLa38ControlMath.GetTubeCondition(TubeConditions, index) > T3TubeCondition.Broken)
                    return false;
            }
            return true;
        }

        private static bool InRange(float value, float min, float max)
        {
            return value >= min && value <= max;
        }
    }
}
