using System;
using System.IO;
using System.Security.Cryptography;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>The two printed rows that bracket a moment, and the interpolation factor.</summary>
    public struct PlanetAlmanacRows
    {
        public DateTime RowUtc;
        public double Fraction, Gha0Deg, Gha1Deg, Dec0Deg, Dec1Deg, HpArcMin;
    }

    /// <summary>
    /// Nautisches Jahrbuch planet rows (Venus, Mars, Jupiter, Saturn) generated
    /// from JPL DE421 (Tools/solar-sight/build_planet_ephemeris.py): apparent
    /// place of date, GHA = GAST − RA, every 12 h of UT, 0.1′, exactly as the
    /// book prints them. The ship and the navigator use the same rule:
    /// GHA = GHA₀ + f·(GHA₁ − GHA₀), δ = δ₀ + f·(δ₁ − δ₀), f = τ/12 — that
    /// reproduces DE421 to ≤ 0.12′. HP (0.01′) feeds the topocentric reduction.
    /// Complete dense pack, hash-checked on load.
    /// </summary>
    public static class PlanetAlmanac
    {
        public const string FileName = "planets-1939-1945.bin";
        public const string PackSha256 = "3c8a864051273c6413f1e84caf03406bf17b0e9ef38660dd16f9138f5e481372";
        public const int PlanetCount = 4;
        public const int RowHours = 12;
        private const int Magic = 0x31504E52; // "RNP1"
        private const int RowBytes = 8;
        private const int Rows = 5115;
        private const int HeaderBytes = 44;
        private static readonly DateTime start = new DateTime(1939, 1, 1);
        private static readonly DateTime end = new DateTime(1946, 1, 1);
        private static int[] gha;
        private static short[] declination;
        private static short[] parallax;

        public static bool Loaded { get { return gha != null; } }
        public static string LastError { get; private set; }

        public static bool Initialize(string dataDirectory)
        {
            gha = null;
            declination = null;
            parallax = null;
            LastError = null;
            try
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(dataDirectory, FileName));
                if (bytes.Length != HeaderBytes + PlanetCount * Rows * RowBytes || Hash(bytes) != PackSha256)
                    throw new InvalidDataException("planet pack length/hash mismatch");
                using (var stream = new MemoryStream(bytes, false))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != Magic || reader.ReadInt32() != Rows || reader.ReadInt32() != PlanetCount
                        || Hex(reader.ReadBytes(32)) != Sh5SunAlmanac.SourceSha256)
                        throw new InvalidDataException("planet pack provenance mismatch");
                    var newGha = new int[PlanetCount * Rows];
                    var newDec = new short[PlanetCount * Rows];
                    var newHp = new short[PlanetCount * Rows];
                    for (int i = 0; i < newGha.Length; i++)
                    {
                        newGha[i] = reader.ReadInt32();
                        newDec[i] = reader.ReadInt16();
                        newHp[i] = reader.ReadInt16();
                    }
                    declination = newDec;
                    parallax = newHp;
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

        /// <summary>GHA/δ (degrees) by the printed rule and HP (′) for a planet at UT.</summary>
        public static bool TryPlace(int planetId, DateTime utc, out double ghaDeg, out double decDeg, out double hpArcMin)
        {
            ghaDeg = 0;
            decDeg = 0;
            hpArcMin = 0;
            PlanetAlmanacRows rows;
            if (!TryRows(planetId, utc, out rows))
                return false;
            double step = RunningFixCalculator.Normalize360(rows.Gha1Deg - rows.Gha0Deg);
            ghaDeg = RunningFixCalculator.Normalize360(rows.Gha0Deg + rows.Fraction * step);
            decDeg = rows.Dec0Deg + rows.Fraction * (rows.Dec1Deg - rows.Dec0Deg);
            hpArcMin = rows.HpArcMin;
            return true;
        }

        public static bool TryRows(int planetId, DateTime utc, out PlanetAlmanacRows rows)
        {
            rows = new PlanetAlmanacRows();
            // Unspecified is the game clock's historical UTC convention. Never
            // silently accept host-local time or extrapolate out of campaign.
            if (!Loaded || planetId < 0 || planetId >= PlanetCount
                || utc.Kind == DateTimeKind.Local || utc < start || utc >= end)
                return false;
            int row = (utc.Date - start).Days * 2 + utc.Hour / RowHours;
            int index = planetId * Rows + row;
            rows.RowUtc = utc.Date.AddHours(utc.Hour / RowHours * RowHours);
            rows.Fraction = (utc - rows.RowUtc).TotalHours / RowHours;
            rows.Gha0Deg = gha[index] / 600.0;
            rows.Gha1Deg = gha[index + 1] / 600.0;
            rows.Dec0Deg = declination[index] / 600.0;
            rows.Dec1Deg = declination[index + 1] / 600.0;
            rows.HpArcMin = (parallax[index] + rows.Fraction * (parallax[index + 1] - parallax[index])) / 100.0;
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
