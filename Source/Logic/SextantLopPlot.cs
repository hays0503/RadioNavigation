using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    public struct SextantLopSegment
    {
        public int Slot;
        public bool Transferred;
        public bool Continuation;
        public bool Coincident;
        public DateTime Utc;
        public double StartLat, StartLon, EndLat, EndLon;
    }

    /// <summary>First-pass worksheet LOPs, not triangle edges. Frozen at I;
    /// no live speed, position or ephemeris is consulted by the map renderer.</summary>
    public static class SextantLopPlot
    {
        private const string Prefix = "RadioNav SIGHTLINE ";
        public const double HalfLengthNm = 20;

        /// <summary>Each line is transferred to the latest sight by the run made
        /// good between the two sights (RunningFixCalculator.RunBetween), the
        /// same transfer the solver and the sight book use.</summary>
        public static SextantLopSegment[] Build(RunningFixCalculator calc)
        {
            var result = new List<SextantLopSegment>(6);
            SextantObservation latest = Latest(calc);
            Add(result, calc.Observation1, 1, latest);
            Add(result, calc.Observation2, 2, latest);
            Add(result, calc.Observation3, 3, latest);
            return result.ToArray();
        }

        private static SextantObservation Latest(RunningFixCalculator calc)
        {
            SextantObservation latest = calc.Observation1;
            if (calc.Observation2 != null && (latest == null || calc.Observation2.Utc > latest.Utc)) latest = calc.Observation2;
            if (calc.Observation3 != null && (latest == null || calc.Observation3.Utc > latest.Utc)) latest = calc.Observation3;
            return latest;
        }

        private static void Add(List<SextantLopSegment> result, SextantObservation obs, int slot,
            SextantObservation latest)
        {
            if (obs == null)
                return;
            double course, run;
            RunningFixCalculator.RunBetween(obs, latest, out course, out run);
            LineOfPosition original = RunningFixCalculator.BuildLop(obs);
            AddSegment(result, original, slot, false, run == 0, obs.Utc);
            if (run == 0)
                return; // O=T: do not draw two indistinguishable copies
            LineOfPosition moved = RunningFixCalculator.TranslateLop(original, course, run);
            AddSegment(result, moved, slot, true, false, latest.Utc);
        }

        private static void AddSegment(List<SextantLopSegment> result, LineOfPosition line,
            int slot, bool transferred, bool coincident, DateTime utc)
        {
            double cosLat = Math.Cos(line.TangentLatDeg * Math.PI / 180);
            if (Math.Abs(cosLat) < 0.01)
                return; // local tangent charting is not a polar projection
            double az = line.AzDeg * Math.PI / 180;
            double north = -HalfLengthNm * Math.Sin(az) / 60;
            double east = HalfLengthNm * Math.Cos(az) / (60 * cosLat);
            var segment = new SextantLopSegment
            {
                Slot = slot, Transferred = transferred, Coincident = coincident, Utc = utc,
                StartLat = line.TangentLatDeg - north, StartLon = line.TangentLonDeg - east,
                EndLat = line.TangentLatDeg + north, EndLon = line.TangentLonDeg + east
            };
            // Split at the chart seam instead of drawing a line across the globe.
            if (!Valid(line.TangentLatDeg, line.TangentLonDeg))
                return;
            bool startOutside = Math.Abs(segment.StartLon) > 180;
            if (startOutside || Math.Abs(segment.EndLon) > 180)
            {
                double outside = startOutside ? segment.StartLon : segment.EndLon;
                double edge = outside > 0 ? 180 : -180;
                double fraction = (edge - segment.StartLon) / (segment.EndLon - segment.StartLon);
                double cutLat = segment.StartLat + fraction * (segment.EndLat - segment.StartLat);
                var continuation = segment;
                segment.EndLat = continuation.StartLat = cutLat;
                segment.EndLon = startOutside ? -edge : edge;
                continuation.StartLon = -segment.EndLon;
                if (startOutside)
                    segment.StartLon -= 2 * edge;
                else
                    continuation.EndLon -= 2 * edge;
                continuation.Continuation = true;
                if (Valid(segment.StartLat, segment.StartLon) && Valid(cutLat, segment.EndLon)
                    && Valid(continuation.EndLat, continuation.EndLon))
                {
                    result.Add(segment);
                    result.Add(continuation);
                }
                return;
            }
            if (Valid(segment.StartLat, segment.StartLon) && Valid(segment.EndLat, segment.EndLon))
                result.Add(segment);
        }

        private static bool Valid(double lat, double lon)
        {
            return !double.IsNaN(lat) && !double.IsNaN(lon) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
        }

        public static string EndpointKey(int slot, bool transferred, bool end, bool continuation = false)
        {
            return Prefix + (transferred ? "T" : "O") + slot + (continuation ? "+ " : " ") + (end ? "B" : "A");
        }

        public static bool TryKey(string key, out int slot, out bool transferred, out bool end)
        {
            slot = 0; transferred = false; end = false;
            if (key == null || !key.StartsWith(Prefix, StringComparison.Ordinal)
                || (key.Length != Prefix.Length + 4 && !(key.Length == Prefix.Length + 5 && key[Prefix.Length + 2] == '+')))
                return false;
            int n = Prefix.Length;
            char kind = key[n];
            slot = key[n + 1] - '0';
            transferred = kind == 'T';
            end = key[key.Length - 1] == 'B';
            return (kind == 'O' || kind == 'T') && slot >= 1 && slot <= 3
                && key[key.Length - 2] == ' ' && (key[key.Length - 1] == 'A' || key[key.Length - 1] == 'B');
        }

        public static bool OwnsEndpoint(string key)
        {
            int slot; bool transferred, end;
            return TryKey(key, out slot, out transferred, out end);
        }

        public static bool OwnsLine(string first, string second)
        {
            int a, b; bool ta, tb, ea, eb;
            return TryKey(first, out a, out ta, out ea) && TryKey(second, out b, out tb, out eb)
                && a == b && ta == tb && ea != eb && first.Length == second.Length;
        }
    }

    internal interface ISextantLopChart
    {
        bool TryReplace(SextantLopSegment[] lines);
        bool TryAdopt();
    }

    /// <summary>One event, one replace/adopt. Erasing a line does not cause
    /// per-frame resurrection. Load adopts saved native geometry, never re-solves.</summary>
    internal sealed class SextantLopMapSession
    {
        private SextantLopSegment[] pending;
        private bool dirty;

        internal void Publish(SextantLopSegment[] lines)
        {
            pending = lines;
            dirty = true;
        }

        internal void Restore()
        {
            pending = null;
            dirty = true;
        }

        internal void Flush(ISextantLopChart chart, bool loading)
        {
            if (!dirty || loading || chart == null)
                return;
            bool ok = pending == null ? chart.TryAdopt() : chart.TryReplace(pending);
            if (ok)
                dirty = false;
        }
    }
}
