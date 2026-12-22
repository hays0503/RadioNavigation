using System;
using System.Collections.Generic;
using TMPro;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Tasks;
using UBOAT.Game.UI;
using UBOAT.Game.UI.Map;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Draws and manages T3PLLa38 RDF true-bearing lines on UBOAT's native MapChartingUI,
    /// maintaining a FIFO ring of up to MaxLines segments and re-styling saved lines on reload.
    /// Owned endpoints carry a short chart label (bearing, clock, station) and the reserved
    /// <c>RadioNav RDFLOP</c> key stays in <c>MapPointData.Name</c> only.
    /// </summary>
    internal sealed class RadioBearingLopMapLines
    {
        /// <summary>The two owned endpoints of one slot; either may be null
        /// after the game destroys its object.</summary>
        private sealed class SlotEndpoints
        {
            internal MapPointUI A;
            internal MapPointUI B;
        }

        private const float LineWidth = 1.8f;
        private static readonly Color LineColor = new Color(1.0f, 0.72f, 0.22f, 0.90f);
        internal static readonly RadioBearingLopMapLines Shared = new RadioBearingLopMapLines();

        private readonly Dictionary<int, MapLineUI> linesBySlot = new Dictionary<int, MapLineUI>();
        private readonly Dictionary<int, SlotEndpoints> endpointsBySlot = new Dictionary<int, SlotEndpoints>();
        private readonly Queue<int> slotFifoOrder = new Queue<int>();
        private readonly List<RadioBearingLopSegment> pendingPlots = new List<RadioBearingLopSegment>();
        private int nextFreshSlot;

        internal void ResetSession()
        {
            linesBySlot.Clear();
            endpointsBySlot.Clear();
            slotFifoOrder.Clear();
            pendingPlots.Clear();
            nextFreshSlot = 0;
        }

        internal bool TryPlot(
            float originLat,
            float originLon,
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            out RadioBearingLopSegment plotted)
        {
            return TryPlot(
                originLat, originLon, trueBearingDeg, frequencyKHz, bandIndex,
                default(DateTime), null, out plotted);
        }

        internal bool TryPlot(
            float originLat,
            float originLon,
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            DateTime utc,
            string beaconName,
            out RadioBearingLopSegment plotted)
        {
            return TryPlot(
                originLat, originLon, trueBearingDeg, frequencyKHz, bandIndex,
                RadioBearingLopPlot.DefaultRayLengthKm, utc, beaconName, out plotted);
        }

        internal bool TryPlot(
            float originLat,
            float originLon,
            float trueBearingDeg,
            float frequencyKHz,
            int bandIndex,
            double rayLengthKm,
            DateTime utc,
            string beaconName,
            out RadioBearingLopSegment plotted)
        {
            int slot = AllocateNextSlot();
            if (!RadioBearingLopPlot.TryBuildSegment(
                    slot, originLat, originLon, trueBearingDeg, frequencyKHz, bandIndex,
                    rayLengthKm, utc, beaconName, out plotted))
            {
                return false;
            }

            if (TryCommitSegment(plotted))
                return true;

            pendingPlots.Add(plotted);
            return true;
        }

        internal void TryFlushPending()
        {
            if (pendingPlots.Count == 0)
                return;

            MapChartingUI charting = Object.FindObjectOfType<MapChartingUI>(true);
            if (charting == null)
                return;

            for (int i = 0; i < pendingPlots.Count; i++)
                TryCommitSegment(pendingPlots[i]);
            pendingPlots.Clear();
        }

        internal int ClearAll()
        {
            pendingPlots.Clear();
            int removed = 0;
            MapChartingDatabase db = MapSaveSanitizer.ResolveDatabase();
            MapLineUI[] sceneLines = Object.FindObjectsOfType<MapLineUI>(true);
            for (int i = 0; i < sceneLines.Length; i++)
            {
                MapLineUI line = sceneLines[i];
                if (!IsOwnLine(line))
                    continue;

                DestroyLineAndEndpoints(db, line);
                removed++;
            }

            removed += RemoveOrphanedDatabaseEntries(db);
            linesBySlot.Clear();
            endpointsBySlot.Clear();
            slotFifoOrder.Clear();
            nextFreshSlot = 0;
            return removed;
        }

        internal bool TryAdopt()
        {
            linesBySlot.Clear();
            endpointsBySlot.Clear();
            slotFifoOrder.Clear();
            MapLineUI[] sceneLines = Object.FindObjectsOfType<MapLineUI>(true);
            MapPointUI[] scenePoints = Object.FindObjectsOfType<MapPointUI>(true);
            int maxSlotSeen = -1;
            for (int i = 0; i < sceneLines.Length; i++)
            {
                MapLineUI line = sceneLines[i];
                if (!IsOwnLine(line))
                    continue;

                int slot;
                bool end;
                if (!RadioBearingLopPlot.TryKey(line.Data.PointA.Name, out slot, out end))
                    continue;

                StyleLine(line);
                AdoptEndpoints(line, slot, scenePoints);
                linesBySlot[slot] = line;
                slotFifoOrder.Enqueue(slot);
                if (slot > maxSlotSeen)
                    maxSlotSeen = slot;
            }
            nextFreshSlot = (maxSlotSeen + 1) % RadioBearingLopPlot.MaxLines;
            return linesBySlot.Count > 0;
        }

        /// <summary>Re-styles the endpoints of a reloaded segment. The label is
        /// recomputed from the stored geometry so a save never resurfaces the
        /// raw reserved key that <c>MapPointUI.Name</c> was created with.</summary>
        private void AdoptEndpoints(MapLineUI line, int slot, MapPointUI[] scenePoints)
        {
            MapPointUI pointA = FindPoint(scenePoints, line.Data.PointA);
            MapPointUI pointB = FindPoint(scenePoints, line.Data.PointB);
            endpointsBySlot[slot] = new SlotEndpoints { A = pointA, B = pointB };

            string label = RadioBearingLopPlot.FormatMapPointLabel(
                BearingFromData(line.Data), default(DateTime), null, null);
            if (pointA != null)
                StylePoint(pointA, label, true);
            if (pointB != null)
                StylePoint(pointB, label, false);
        }

        private static float BearingFromData(MapLineData data)
        {
            Vector2 origin = Coordinates.ToLatLong(data.PointA.Position);
            Vector2 end = Coordinates.ToLatLong(data.PointB.Position);
            return GeoMath.MapBearingDeg(origin.x, origin.y, end.x, end.y);
        }

        private static MapPointUI FindPoint(MapPointUI[] scenePoints, MapPointData data)
        {
            if (data == null)
                return null;
            for (int i = 0; i < scenePoints.Length; i++)
            {
                if (scenePoints[i] != null && ReferenceEquals(scenePoints[i].Data, data))
                    return scenePoints[i];
            }
            return null;
        }

        private static bool IsOwnLine(MapLineUI line)
        {
            if (line == null)
                return false;
            MapLineData data = line.Data;
            if (data == null)
                return false;
            MapPointData pointA = data.PointA;
            MapPointData pointB = data.PointB;
            if (pointA == null || pointB == null)
                return false;
            return RadioBearingLopPlot.OwnsLine(pointA.Name, pointB.Name);
        }

        /// <summary>Short chart label on endpoint A, hidden label on endpoint B —
        /// the far endpoint must never render <c>RadioNav RDFLOP n:B</c>.</summary>
        private static void StylePoint(MapPointUI point, string displayLabel, bool showLabel)
        {
            if (point == null)
                return;
            Image image = point.GetComponent<Image>();
            if (image != null)
            {
                SextantLopMapMaterial.Apply(image);
                image.color = LineColor;
            }

            TextMeshProUGUI label = point.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label == null)
                return;
            if (label.font != null)
                label.fontSharedMaterial = label.font.material;
            label.text = displayLabel;
            label.color = LineColor;
            label.gameObject.SetActive(showLabel);
        }

        /// <summary>Reserved keys must not be renameable with the Points tool;
        /// the Eraser still needs hover, so any other tool keeps raycasts on.</summary>
        internal void UpdateInteraction(MapChartingUI charting)
        {
            if (charting == null)
                return;
            bool interactive = charting.CurrentTool != MapChartingUI.Tool.Points;
            foreach (SlotEndpoints pair in endpointsBySlot.Values)
            {
                if (pair == null)
                    continue;
                if (pair.A != null)
                    pair.A.Interactive = interactive;
                if (pair.B != null)
                    pair.B.Interactive = interactive;
            }
        }

        /// <summary>Eraser/Delete on one of our endpoints removes the whole
        /// segment: vanilla would destroy only the hovered point and leave an
        /// orphan line plus an unreachable sibling endpoint.</summary>
        internal bool TryEraseOwnedPoint(MapPointData pointData)
        {
            int slot;
            bool end;
            if (pointData == null || !RadioBearingLopPlot.TryKey(pointData.Name, out slot, out end))
                return false;

            MapChartingDatabase db = MapSaveSanitizer.ResolveDatabase();
            MapLineUI tracked;
            bool hasTracked = linesBySlot.TryGetValue(slot, out tracked) && tracked != null;
            MapLineUI line = hasTracked ? tracked : FindOwnedLine(slot);
            if (line != null)
                DestroyLineAndEndpoints(db, line);
            else
                DestroyEndpointPair(slot, end, pointData);

            RemoveSlotRecord(slot);
            return true;
        }

        private static MapLineUI FindOwnedLine(int slot)
        {
            MapLineUI[] sceneLines = Object.FindObjectsOfType<MapLineUI>(true);
            for (int i = 0; i < sceneLines.Length; i++)
            {
                MapLineUI line = sceneLines[i];
                if (!IsOwnLine(line))
                    continue;
                int lineSlot;
                bool end;
                if (RadioBearingLopPlot.TryKey(line.Data.PointA.Name, out lineSlot, out end) && lineSlot == slot)
                    return line;
            }
            return null;
        }

        private void DestroyEndpointPair(int slot, bool end, MapPointData hovered)
        {
            MapPointData sibling = SiblingData(slot, end);
            MapSaveSanitizer.RemovePointDataBeforeDestroy(hovered);
            MapSaveSanitizer.RemovePointDataBeforeDestroy(sibling);
            DestroyEndpointObject(hovered);
            DestroyEndpointObject(sibling);
        }

        private MapPointData SiblingData(int slot, bool end)
        {
            SlotEndpoints record;
            if (endpointsBySlot.TryGetValue(slot, out record))
            {
                MapPointUI siblingUi = end ? record.A : record.B;
                if (siblingUi != null)
                {
                    MapPointData tracked = siblingUi.Data;
                    if (tracked != null)
                        return tracked;
                }
            }

            string key = RadioBearingLopPlot.EndpointKey(slot, !end);
            MapPointUI[] points = Object.FindObjectsOfType<MapPointUI>(true);
            for (int i = 0; i < points.Length; i++)
            {
                if (IsNamed(points[i], key))
                    return points[i].Data;
            }
            return null;
        }

        private static bool IsNamed(MapPointUI point, string key)
        {
            if (point == null)
                return false;
            MapPointData data = point.Data;
            if (data == null)
                return false;
            return string.Equals(data.Name, key, StringComparison.Ordinal);
        }

        private int AllocateNextSlot()
        {
            PruneDestroyedSlots();
            if (linesBySlot.Count < RadioBearingLopPlot.MaxLines)
            {
                for (int probe = 0; probe < RadioBearingLopPlot.MaxLines; probe++)
                {
                    int cand = (nextFreshSlot + probe) % RadioBearingLopPlot.MaxLines;
                    if (!linesBySlot.ContainsKey(cand))
                    {
                        nextFreshSlot = (cand + 1) % RadioBearingLopPlot.MaxLines;
                        return cand;
                    }
                }
            }

            while (slotFifoOrder.Count > 0)
            {
                int oldest = slotFifoOrder.Dequeue();
                if (linesBySlot.ContainsKey(oldest))
                    return oldest;
            }

            int fallback = nextFreshSlot;
            nextFreshSlot = (nextFreshSlot + 1) % RadioBearingLopPlot.MaxLines;
            return fallback;
        }

        /// <summary>Drops slots whose native line object is already gone (erased
        /// by the game, scene reload) so the ring reuses them immediately
        /// instead of waiting for the FIFO to reach a dead entry.</summary>
        private void PruneDestroyedSlots()
        {
            if (linesBySlot.Count == 0)
                return;

            var dead = new List<int>();
            foreach (KeyValuePair<int, MapLineUI> pair in linesBySlot)
            {
                if (pair.Value == null)
                    dead.Add(pair.Key);
            }
            for (int i = 0; i < dead.Count; i++)
                RemoveSlotRecord(dead[i]);
        }

        private void RemoveSlotRecord(int slot)
        {
            linesBySlot.Remove(slot);
            endpointsBySlot.Remove(slot);
        }

        private bool TryCommitSegment(RadioBearingLopSegment segment)
        {
            MapChartingUI charting = Object.FindObjectOfType<MapChartingUI>(true);
            if (charting == null)
                return false;

            RemoveSlotIfPresent(segment.Slot);

            Vector2 worldA = Coordinates.ToWorldPosition(segment.OriginLat, segment.OriginLon);
            Vector2 worldB = Coordinates.ToWorldPosition(segment.EndLat, segment.EndLon);
            MapPointUI pointA = charting.CreatePoint(worldA, RadioBearingLopPlot.EndpointKey(segment.Slot, false));
            MapPointUI pointB = charting.CreatePoint(worldB, RadioBearingLopPlot.EndpointKey(segment.Slot, true));
            if (pointA == null || pointB == null)
                return false;

            MapLineUI line = charting.CreateLine(pointA, pointB);
            if (line == null)
                return false;

            StyleLine(line);
            StyleSegmentEndpoints(segment, pointA, pointB);
            linesBySlot[segment.Slot] = line;
            slotFifoOrder.Enqueue(segment.Slot);
            return true;
        }

        private void StyleSegmentEndpoints(RadioBearingLopSegment segment, MapPointUI pointA, MapPointUI pointB)
        {
            string label = RadioBearingLopPlot.FormatMapPointLabel(
                segment.TrueBearingDeg, segment.Utc, segment.BeaconName, null);
            StylePoint(pointA, label, true);
            StylePoint(pointB, label, false);
            endpointsBySlot[segment.Slot] = new SlotEndpoints { A = pointA, B = pointB };
        }

        private void RemoveSlotIfPresent(int slot)
        {
            MapLineUI existing;
            if (!linesBySlot.TryGetValue(slot, out existing))
                return;
            RemoveSlotRecord(slot);
            if (existing != null)
                DestroyLineAndEndpoints(MapSaveSanitizer.ResolveDatabase(), existing);
        }

        private static void DestroyLineAndEndpoints(MapChartingDatabase db, MapLineUI line)
        {
            MapPointData pointA = line.Data != null ? line.Data.PointA : null;
            MapPointData pointB = line.Data != null ? line.Data.PointB : null;
            if (db != null)
            {
                if (line.Data != null)
                    db.RemoveLine(line.Data);
                if (pointA != null)
                    MapSaveSanitizer.RemovePointDataBeforeDestroy(pointA);
                if (pointB != null)
                    MapSaveSanitizer.RemovePointDataBeforeDestroy(pointB);
            }

            DestroyEndpointObject(pointA);
            DestroyEndpointObject(pointB);
            Object.Destroy(line.gameObject);
        }

        private static void DestroyEndpointObject(MapPointData data)
        {
            if (data == null)
                return;
            MapPointUI[] pts = Object.FindObjectsOfType<MapPointUI>(true);
            for (int i = 0; i < pts.Length; i++)
            {
                if (pts[i] != null && ReferenceEquals(pts[i].Data, data))
                    Object.Destroy(pts[i].gameObject);
            }
        }

        private static int RemoveOrphanedDatabaseEntries(MapChartingDatabase db)
        {
            if (db == null)
                return 0;

            int removedLines = 0;
            if (db.Lines != null)
            {
                for (int i = db.Lines.Count - 1; i >= 0; i--)
                {
                    MapLineData line = db.Lines[i];
                    if (line == null || line.PointA == null || line.PointB == null)
                        continue;
                    if (RadioBearingLopPlot.OwnsLine(line.PointA.Name, line.PointB.Name))
                    {
                        db.RemoveLine(line);
                        removedLines++;
                    }
                }
            }

            if (db.Points != null)
            {
                for (int i = db.Points.Count - 1; i >= 0; i--)
                {
                    MapPointData pt = db.Points[i];
                    if (pt != null && RadioBearingLopPlot.OwnsEndpoint(pt.Name))
                        db.RemovePoint(pt);
                }
            }
            return removedLines;
        }

        private static void StyleLine(MapLineUI line)
        {
            Graphic img = line.GetComponent<Graphic>().OrNull() ?? line.GetComponentInChildren<Graphic>(true);
            if (img != null)
            {
                img.color = LineColor;
                img.raycastTarget = false;
                SextantLopMapMaterial.Apply(img);
            }

            RectTransform rect = line.GetComponent<RectTransform>();
            rect.OrNull()?.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, LineWidth);
        }
    }
}
