using System;
using System.IO;
using System.Security.Cryptography;

namespace UBOAT.Mods.RadioNavigation
{
    public struct Sh5AlmanacDetails
    {
        public DateTime RowUtc;
        public double Hours, GhaDeg, DecDeg, IncrementArcMin, GhaIncrementArcMin;
    }

    /// <summary>Printed Nautisches Jahrbuch Sun rows generated from JPL DE421
    /// (Tools/solar-sight/build_sun_ephemeris.py): apparent place of date,
    /// GHA = GAST − RA, every 4 h of UT, 0.1′. Each row carries the signed
    /// four-hour steps d (δ) and g (GHA beyond 60°) exactly as printed, so
    /// GHA = GHA₀ + 15°·τ + g·τ/4 and δ = δ₀ + d·τ/4 reproduce DE421 to ≤ 0.12′.
    /// Complete leap-aware dense pack, hash-checked on load.</summary>
    public static class Sh5SunAlmanac
    {
        public const string FileName = "sh5-sun.bin";
        public const string PackSha256 = "a1eddbb66fa364dbbbf91ff98d62e99ac2b775ff0fe71f0bff64a0fbdd96adc8";
        /// <summary>sha256 of the JPL DE421 kernel the rows were computed from.</summary>
        public const string SourceSha256 = "a20a7139da04cbc462454634918e9a9ca69127044e2cc9d4f9c16e238d2deedc";
        private const int Magic = 0x32534E52; // "RNS2"
        private const int RowBytes = 10;
        private const int Count = 15342;
        private static readonly DateTime start = new DateTime(1939, 1, 1);
        private static readonly DateTime end = new DateTime(1946, 1, 1);
        private static int[] gha;
        private static short[] declination;
        private static short[] increments;
        private static short[] ghaIncrements;

        public static bool Loaded { get { return gha != null; } }
        public static string LastError { get; private set; }

        public static bool Initialize(string dataDirectory)
        {
            gha = null;
            declination = null;
            increments = null;
            ghaIncrements = null;
            LastError = null;
            try
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(dataDirectory, FileName));
                if (bytes.Length != 40 + Count * RowBytes || Hash(bytes) != PackSha256)
                    throw new InvalidDataException("SH5 Sun pack length/hash mismatch");
                using (var stream = new MemoryStream(bytes, false))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != Magic || reader.ReadInt32() != Count
                        || Hex(reader.ReadBytes(32)) != SourceSha256)
                        throw new InvalidDataException("SH5 Sun pack provenance mismatch");
                    var newGha = new int[Count];
                    var newDec = new short[Count];
                    var newD = new short[Count];
                    var newG = new short[Count];
                    for (int i = 0; i < Count; i++)
                    {
                        newGha[i] = reader.ReadInt32();
                        newDec[i] = reader.ReadInt16();
                        newD[i] = reader.ReadInt16();
                        newG[i] = reader.ReadInt16();
                    }
                    declination = newDec;
                    increments = newD;
                    ghaIncrements = newG;
                    gha = newGha; // publish only the complete validated pack
                }
                return true;
            }
            catch (Exception error)
            {
                LastError = error.Message;
                return false;
            }
        }

        public static bool TryPlace(DateTime utc, out double ghaDeg, out double decDeg)
        {
            ghaDeg = 0;
            decDeg = 0;
            Sh5AlmanacDetails details;
            if (!TryDetails(utc, out details))
                return false;
            ghaDeg = RunningFixCalculator.Normalize360(details.GhaDeg + details.Hours * 15
                + details.GhaIncrementArcMin / 60 * details.Hours / 4);
            decDeg = details.DecDeg + details.IncrementArcMin / 60 * details.Hours / 4;
            return true;
        }

        public static bool TryDetails(DateTime utc, out Sh5AlmanacDetails details)
        {
            details = new Sh5AlmanacDetails();
            // Unspecified is the game clock's historical UTC convention. Never
            // silently accept host-local time or extrapolate out of campaign.
            if (!Loaded || utc.Kind == DateTimeKind.Local || utc < start || utc >= end)
                return false;
            int index = (utc.Date - start).Days * 6 + utc.Hour / 4;
            details.RowUtc = utc.Date.AddHours(utc.Hour / 4 * 4);
            details.Hours = utc.TimeOfDay.TotalHours - utc.Hour / 4 * 4;
            details.GhaDeg = gha[index] / 600.0;
            details.DecDeg = declination[index] / 600.0;
            details.IncrementArcMin = increments[index] / 10.0;
            details.GhaIncrementArcMin = ghaIncrements[index] / 10.0;
            return true;
        }

        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return Hex(sha.ComputeHash(bytes));
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
