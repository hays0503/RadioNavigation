using System;
using System.Collections.Generic;
using System.Reflection;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using TMPro;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.UI;
using UBOAT.Game.UI.Map;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Shared skeleton for the mod's nav-map markers (lighthouse, station,
    /// sextant fix). Since 2026-11-05 every marker IS a native game map point
    /// (<see cref="MapPointUI"/>, created through the public
    /// <see cref="MapChartingUI.CreatePoint"/>) whose own look is neutralised
    /// and whose visuals are the mod's children (see
    /// <see cref="MapMarkerPointBridge"/>). The markers therefore get the
    /// native behaviour for free — drag, eraser/Delete, snapping by the
    /// charting tools (Lines/Circles/Angles/Bearing), selection — while the
    /// look stays exactly as it always was.
    ///
    /// Lifecycle: a periodic reconciliation (1 s) syncs the desired marker
    /// set (subclass state) with the owned points in the scene — adopting the
    /// points restored from the save by their "RadioNav …" name key (never
    /// duplicating them), creating the missing ones and destroying the stale
    /// ones. The bridge compensates the game's per-frame root position/scale
    /// writes in LateUpdate; the static policy (lighthouse/station) restores
    /// the true position and keeps the eraser away.
    ///
    /// Subclasses provide the content (abstract members); the base owns the
    /// points, the declutter, the tooltip/pin and the interaction policy.
    /// </summary>
    public abstract class NavMapMarkerBase : MonoBehaviour
    {
        protected const string LogPrefix = "[RadioNav][Map]";
        // 76 = 1.19× the 64-unit icon: small enough that two hitboxes can
        // never overlap under the 1.3× declutter gap.
        internal const float HitboxSizeUnits = 76f;
        internal const float BackdropSizeUnits = 80f;
        internal const int BackdropTextureSize = 64;
        internal const float SpriteLiftYUnits = 100f;
        internal const float TooltipOffsetYUnits = 40f;
        internal const float TooltipPaddingXUnits = 20f;
        internal const float TooltipPaddingYUnits = 4f;
        internal const int TooltipFontSizeUnits = 30;

        /// <summary>How often the desired set is reconciled with the scene.
        /// The fix marker appears within this delay after a new result; the
        /// 210 static lighthouse markers override it with a slower cadence
        /// because a full scene reconcile costs ~25 ms.</summary>
        protected virtual float ReconcileIntervalSeconds => 1f;

        [Inject] protected static ResourceManager resourceManager = null;
        [Inject] protected static Sandbox sandbox = null;

        private sealed class MarkerView
        {
            public int Index;
            public string Key;
            public MapPointUI Point;
            public MapMarkerPointBridge Bridge;
            public bool Pinned;
            public bool Visible = true;
            public bool Interactive = true;
            public bool PositionLocked;
            public Vector2 TruePosition;
            public Vector2 LastTruePosition;
            public bool HasTruePosition;
        }

        private static readonly FieldInfo ChartingPointsField = typeof(MapChartingUI).GetField(
            "points", BindingFlags.Instance | BindingFlags.NonPublic);

        private static TMP_FontAsset tooltipFont;
        private static bool tooltipFontHasCyrillic;
        private static float lastCyrillicFontProbeTime = -999f;
        private static Sprite backdropSprite;
        private static Sprite fallbackIconSprite;

        protected MainCamera mainCamera;
        protected Sprite iconSprite;
        protected bool iconWarned;

        private readonly List<MarkerView> views = new List<MarkerView>();
        private readonly List<MarkerDeclutter.Item> declutterItems = new List<MarkerDeclutter.Item>();
        private readonly List<string> desiredKeys = new List<string>();
        private readonly List<string> existingNames = new List<string>();
        private readonly List<string> toCreate = new List<string>();
        private readonly List<string> toAdopt = new List<string>();
        private readonly List<string> toDestroy = new List<string>();
        private readonly List<string> explicitRemovals = new List<string>();
        private readonly Dictionary<string, MapPointUI> pointsByName = new Dictionary<string, MapPointUI>();
        private readonly Dictionary<string, int> indexByKey = new Dictionary<string, int>();
        private readonly Dictionary<string, MarkerView> previousViews = new Dictionary<string, MarkerView>(StringComparer.Ordinal);
        private bool[] shownBuffer = new bool[0];
        private MapChartingUI charting;
        private bool prepared;
        private float reconcileTimer;
        private float declutterLogTimer;
        private float maintenanceTimer;
        private int lastStaleLogged = -1;
        private int hoveredIndex = -1;
        private float lastIconPx = LighthouseMarkerSizing.MinIconPixelSize;
        private double lastUnitsPerPixel;
        private bool declutterDirty = true;
        private double lastDeclutterGap = double.NaN;
        private Vector3 lastDeclutterOrigin;
        private int lastShownCount;

        protected abstract int MarkerCount { get; }
        /// <summary>Adoption key of the marker (see MapMarkerPoints).</summary>
        protected abstract string PointKey(int index);
        /// <summary>Kind driving the static/dynamic interaction policy.</summary>
        protected abstract MapMarkerKind PointKind(int index);
        /// <summary>True when the key belongs to this marker's family
        /// (lighthouse / station / fix+LOP). The reconcile destroys only
        /// own-family stale keys — a fix marker must not erase the lighthouse
        /// fleet, and the second assembly copy of the same class derives the
        /// same family keys, so the cleanup stays double-load safe.</summary>
        protected abstract bool OwnsKey(string key);
        protected abstract string HoverText(int index);
        protected abstract string PinnedText(int index);
        protected abstract bool HasContent(int index);
        protected abstract Vector2 GetEncounterPosition(int index);
        protected abstract Sprite LoadIconSprite();

        protected virtual Sprite IconSprite(int index)
        {
            return iconSprite;
        }

        protected virtual Color IconColor(int index)
        {
            return Color.white;
        }

        protected virtual Color BackdropColor(int index)
        {
            return MapMarkerPointBridge.DefaultBackdropColor;
        }

        /// <summary>True when the marker is temporarily suppressed (the fix
        /// marker after its point was erased — until the next result).</summary>
        protected virtual bool PointSuppressed(int index)
        {
            return false;
        }

        /// <summary>Called when the player destroys the marker's point (the
        /// map eraser or the Delete key). The fix marker flips its
        /// suppression here; the static markers are simply recreated by the
        /// next reconciliation pass.</summary>
        protected virtual void OnPointDestroyed(int index)
        {
        }

        /// <summary>One-time content preparation before the first reconcile
        /// (the lighthouse fleet snapshot).</summary>
        protected virtual void PrepareContent()
        {
        }

        /// <summary>Adoption keys this marker wants REMOVED right now (explicit
        /// reset: the mod's O clears the fix series). The reconcile consumes
        /// the request once — stale cleanup by state is deliberately not done,
        /// see ApplyPlan.</summary>
        protected virtual void CollectExplicitRemovals(List<string> keys)
        {
        }

        /// <summary>A restored dynamic point already carries its dragged
        /// position in MapPointData. Seed the source latch without rewriting
        /// that saved position on the first reconcile.</summary>
        protected virtual bool PreserveInitialPointPosition => false;
        protected virtual bool ContentReady => true;

        /// <summary>Declutter hooks (ADR-032). Default: off — markers draw
        /// every frame exactly as before. Overriding DeclutterEnabled turns
        /// on greedy min-gap suppression; Priority ranks who survives an
        /// overlap (higher wins; the lighthouse marker uses fire height).</summary>
        protected virtual bool DeclutterEnabled => false;
        protected virtual float Priority(int index) => 0f;

        protected virtual void OnHoverEnter(int index) { }
        protected virtual void OnHoverExit(int index) { }
        protected virtual void OnClick(int index) { }
        protected virtual void OnMarkerPositioned(int index, Vector3 worldPosition,
            float scale, float iconPx) { }
        protected virtual float MaintenanceIntervalSeconds => 0f;
        protected virtual void OnMaintenance() { }
        protected virtual bool NeedsImmediateReconcile => false;
        protected virtual void OnReconcileCompleted() { }

        private void Update()
        {
            if (!ContentReady || !EnsureDependencies())
                return;

            MapCameraController mapController = mainCamera.MapController;
            bool mapOpen = NavMarkerGate.IsMapOpen(
                mainCamera.isActiveAndEnabled,
                mainCamera.CurrentMode,
                mapController != null,
                mapController != null ? mapController.Mode : default(MapCameraController.MapDisplayMode));
            if (!mapOpen || sandbox == null)
                return;

            float elevation = mapController.CameraElevation;
            if (elevation <= 0f)
                return;

            if (!prepared)
            {
                prepared = true;
                PrepareContent();
                iconSprite = LoadIconSprite();
            }

            Camera mapCam = mainCamera.Camera;
            float fov = mapCam != null ? mapCam.fieldOfView : LighthouseMarkerSizing.DefaultFovDegrees;
            lastUnitsPerPixel = LighthouseMarkerSizing.UnitsPerPixel(elevation, fov, Screen.height);
            lastIconPx = LighthouseMarkerSizing.IconPixelSizeForElevation(elevation);

            RunMaintenance();
            RunReconcile();
            UpdateViews();
        }

        private bool EnsureDependencies()
        {
            if (mainCamera == null)
            {
                mainCamera = FindObjectOfType<MainCamera>();
                if (mainCamera == null)
                    return false;
            }
            return true;
        }

        private void RunMaintenance()
        {
            float interval = MaintenanceIntervalSeconds;
            if (interval <= 0f)
                return;
            maintenanceTimer += Time.unscaledDeltaTime;
            if (maintenanceTimer >= interval)
            {
                maintenanceTimer = 0f;
                OnMaintenance();
            }
        }

        // ---- native points ---------------------------------------------------

        /// <summary>
        /// Syncs the desired marker set with the owned points present in the
        /// scene: adopt (never duplicate) the ones restored from the save,
        /// create the missing, destroy the stale. Throttled — cheap per frame.
        /// </summary>
        private void RunReconcile()
        {
            reconcileTimer -= Time.unscaledDeltaTime;
            if (reconcileTimer > 0f && !NeedsImmediateReconcile)
                return;
            reconcileTimer = ReconcileIntervalSeconds;

            if (charting == null)
                charting = FindObjectOfType<MapChartingUI>();
            if (charting == null)
                return;

            CollectDesiredKeys();
            CollectExistingPoints();
            MapMarkerPoints.Plan(desiredKeys, existingNames, toCreate, toAdopt, toDestroy);
            int ownStale = 0;
            for (int i = 0; i < toDestroy.Count; i++)
            {
                if (OwnsKey(toDestroy[i]))
                    ownStale++;
            }
            if (ownStale != lastStaleLogged && RadioNavDiagnostics.IsEnabledCached(
                    RadioNavDiagnostics.LighthouseDeclutterStatsKey, false))
            {
                lastStaleLogged = ownStale;
                Debug.Log(RadioNavDiagnostics.Stamp() + LogPrefix + " own stale keys left for cleanup=" + ownStale +
                    " (family-scoped, other marker families excluded)");
            }
            ApplyPlan();
            RebuildViews();
            OnReconcileCompleted();
        }

        private void CollectDesiredKeys()
        {
            desiredKeys.Clear();
            indexByKey.Clear();
            for (int i = 0; i < MarkerCount; i++)
            {
                if (!HasContent(i) || PointSuppressed(i))
                    continue;
                string key = PointKey(i);
                if (string.IsNullOrEmpty(key) || indexByKey.ContainsKey(key))
                    continue;
                indexByKey.Add(key, i);
                desiredKeys.Add(key);
            }
        }

        private void CollectExistingPoints()
        {
            existingNames.Clear();
            pointsByName.Clear();
            // Fast path: MapChartingUI owns every created/restored MapPointUI in
            // its private `points` list (including declutter-deactivated ones).
            // Reading it directly avoids a whole-scene FindObjectsOfType (~10 ms).
            if (ChartingPointsField != null && charting != null
                && ChartingPointsField.GetValue(charting) is List<MapPointUI> nativePoints)
            {
                for (int i = 0; i < nativePoints.Count; i++)
                    RegisterExistingPoint(nativePoints[i]);
                return;
            }

            MapPointUI[] all = FindObjectsOfType<MapPointUI>(true);
            for (int i = 0; i < all.Length; i++)
                RegisterExistingPoint(all[i]);
        }

        private void RegisterExistingPoint(MapPointUI point)
        {
            if (point == null || point.Data == null)
                return;
            string name = point.Data.Name;
            if (!MapMarkerPoints.IsOwned(name))
                return;
            existingNames.Add(name);
            if (!pointsByName.ContainsKey(name))
            {
                pointsByName.Add(name, point);
                return;
            }
            // Duplicate of an owned name (a runaway from an earlier build):
            // keep the first, destroy the rest. Remove the row before the
            // deferred Destroy so a save in this frame cannot resurrect it.
            point.Destroyed -= OnPointDestroyedHandler;
            MapSaveSanitizer.RemovePointDataBeforeDestroy(point.Data);
            Destroy(point.gameObject);
        }

        private void ApplyPlan()
        {
            // Runaway guard (leak forensic 2026-09-25): the 27,512-point
            // incident grew because each 0.25 s pass created the whole fleet
            // again when the scan missed the hidden points. The plan is
            // bounded by construction (toCreate ⊆ desired, |desired| ≤
            // MarkerCount); bail out loudly if that invariant ever breaks.
            int createLimit = MarkerCount;
            if (toCreate.Count > createLimit)
            {
                Debug.LogError(LogPrefix + " reconcile wants " + toCreate.Count +
                    " creates > marker count " + createLimit + " — truncated (runaway guard)");
            }
            int createCount = MapMarkerPoints.ClampCreateCount(toCreate.Count, createLimit);
            for (int i = 0; i < createCount; i++)
            {
                int index;
                if (!indexByKey.TryGetValue(toCreate[i], out index))
                    continue;
                MapPointUI created = charting.CreatePoint(GetEncounterPosition(index), toCreate[i]);
                if (created != null && !pointsByName.ContainsKey(toCreate[i]))
                    pointsByName.Add(toCreate[i], created);
            }

            // Stale cleanup, family-scoped: destroy own-family keys that are
            // no longer desired (renames, fleet curation, older sessions).
            // Double-load safe: both copies of this class derive identical
            // families from identical data, and other families are excluded.
            for (int i = 0; i < toDestroy.Count; i++)
            {
                string key = toDestroy[i];
                if (!OwnsKey(key))
                    continue;
                MapPointUI stale;
                if (!pointsByName.TryGetValue(key, out stale) || stale == null)
                    continue;
                stale.Destroyed -= OnPointDestroyedHandler;
                MapSaveSanitizer.RemovePointDataBeforeDestroy(stale.Data);
                Destroy(stale.gameObject);
            }

            explicitRemovals.Clear();
            CollectExplicitRemovals(explicitRemovals);
            for (int i = 0; i < explicitRemovals.Count; i++)
            {
                MapPointUI point;
                if (pointsByName.TryGetValue(explicitRemovals[i], out point) && point != null)
                {
                    point.Destroyed -= OnPointDestroyedHandler;
                    MapSaveSanitizer.RemovePointDataBeforeDestroy(point.Data);
                    Destroy(point.gameObject);
                }
            }
        }

        /// <summary>Rebuilds the view records from the desired keys, keeping
        /// the per-marker session state (pinned, hover) for the keys that
        /// already had a view.</summary>
        private void RebuildViews()
        {
            previousViews.Clear();
            for (int i = 0; i < views.Count; i++)
            {
                if (!string.IsNullOrEmpty(views[i].Key))
                    previousViews[views[i].Key] = views[i];
            }

            views.Clear();
            for (int i = 0; i < desiredKeys.Count; i++)
            {
                string key = desiredKeys[i];
                int index;
                MapPointUI point;
                if (!indexByKey.TryGetValue(key, out index)
                    || !pointsByName.TryGetValue(key, out point)
                    || point == null)
                {
                    continue;
                }

                MarkerView view;
                if (!previousViews.TryGetValue(key, out view) || view.Point != point)
                {
                    view = new MarkerView();
                    view.HasTruePosition = PreserveInitialPointPosition;
                    view.LastTruePosition = GetEncounterPosition(index);
                }
                view.Index = index;
                view.Key = key;
                view.Point = point;
                view.TruePosition = GetEncounterPosition(index);
                view.Bridge = MapMarkerPointBridge.Attach(
                    point, this, index, IconSprite(index), IconColor(index), BackdropColor(index));
                if (view.Bridge != null)
                {
                    view.Bridge.ViewSlot = views.Count;
                    if (view.Pinned)
                        RefreshTooltip(view);
                }
                point.Destroyed -= OnPointDestroyedHandler;
                point.Destroyed += OnPointDestroyedHandler;
                views.Add(view);
            }

            previousViews.Clear();
            declutterDirty = true;

            if (hoveredIndex >= 0)
            {
                bool stillThere = false;
                for (int i = 0; i < views.Count; i++)
                {
                    if (views[i].Index == hoveredIndex)
                    {
                        stillThere = true;
                        break;
                    }
                }
                if (!stillThere)
                    hoveredIndex = -1;
            }
        }

        private void OnPointDestroyedHandler(MapPointUI point)
        {
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i].Point != point)
                    continue;
                int index = views[i].Index;
                views[i].Point = null;
                views[i].Bridge = null;
                OnPointDestroyed(index);
                break;
            }

            // Reconcile on the next frame: the fix marker stays suppressed,
            // the static markers are recreated (Delete-key safety net).
            reconcileTimer = 0f;
        }

        /// <summary>Called by the bridge from its LateUpdate (after the game's
        /// own point update): applies the interaction policy, the static
        /// position lock and the scale/lift compensation with live data.</summary>
        internal void ApplyBridgeFrame(MapMarkerPointBridge bridge)
        {
            if (bridge == null)
                return;
            MarkerView view = ViewFor(bridge);
            if (view == null || view.Point == null)
                return;
            bridge.ApplyFrame(lastIconPx, lastUnitsPerPixel, view.Interactive,
                view.PositionLocked, view.TruePosition, view.Key);
        }

        private MarkerView ViewFor(MapMarkerPointBridge bridge)
        {
            if (bridge == null || bridge.ViewSlot < 0 || bridge.ViewSlot >= views.Count)
                return null;
            MarkerView view = views[bridge.ViewSlot];
            return view.Bridge == bridge ? view : null;
        }

        // ---- per-frame view update ------------------------------------------

        private void UpdateViews()
        {
            bool declutter = DeclutterEnabled && lastUnitsPerPixel > 0.0;
            double declutterGap = 0.0;
            Vector3 sceneOrigin = Vector3.zero;
            bool runDeclutter = declutter && NeedsDeclutterRefresh(out declutterGap, out sceneOrigin);
            if (runDeclutter)
            {
                declutterItems.Clear();
                if (shownBuffer.Length < views.Count)
                    shownBuffer = new bool[views.Count];
            }

            bool pointsTool = charting != null && charting.CurrentTool == MapChartingUI.Tool.Points;
            bool anyMoved = false;
            for (int i = 0; i < views.Count; i++)
            {
                if (UpdateSingleView(i, views[i], pointsTool, declutter, runDeclutter))
                    anyMoved = true;
            }

            FinishDeclutterPass(declutter, runDeclutter, anyMoved, declutterGap, sceneOrigin);
        }

        private bool UpdateSingleView(int viewIndex, MarkerView view, bool pointsTool,
            bool declutter, bool runDeclutter)
        {
            if (view.Point == null)
                return false;

            view.TruePosition = GetEncounterPosition(view.Index);
            bool sourceMoved = !view.HasTruePosition || view.TruePosition != view.LastTruePosition;
            view.LastTruePosition = view.TruePosition;
            view.HasTruePosition = true;

            MapMarkerPolicy policy = MapMarkerPoints.Evaluate(
                PointKind(view.Index), PointSuppressed(view.Index), true, pointsTool);
            view.Interactive = policy.Interactive;
            view.PositionLocked = policy.PositionLocked;

            // Static markers keep their true position even while declutter hides
            // them. Dynamic markers (fix/LOP) preserve user drags until the
            // underlying source position changes.
            if (MapMarkerPoints.ShouldWritePosition(view.PositionLocked, sourceMoved,
                    view.Point.Position != view.TruePosition))
            {
                view.Point.Position = view.TruePosition;
            }

            Vector3 position = sandbox.EncounterToSceneSpace(view.TruePosition);
            OnMarkerPositioned(view.Index, position,
                (float)LighthouseMarkerSizing.MarkerScale(lastIconPx, lastUnitsPerPixel, 1f),
                lastIconPx);

            if (!declutter)
            {
                view.Visible = true;
                ApplyVisibility(view);
                return sourceMoved;
            }

            if (runDeclutter)
            {
                declutterItems.Add(new MarkerDeclutter.Item
                {
                    ViewIndex = viewIndex,
                    X = position.x,
                    Y = position.z,
                    Priority = Priority(view.Index),
                    Forced = view.Pinned || view.Index == hoveredIndex
                });
            }
            return sourceMoved;
        }

        private void FinishDeclutterPass(bool declutter, bool runDeclutter, bool anyMoved,
            double declutterGap, Vector3 sceneOrigin)
        {
            if (!declutter)
                return;
            if (runDeclutter)
                ApplyDeclutter(declutterGap, sceneOrigin);
            else
            {
                if (anyMoved)
                    declutterDirty = true;
                LogDeclutterStats(lastShownCount);
            }
        }

        private bool NeedsDeclutterRefresh(out double gap, out Vector3 sceneOrigin)
        {
            gap = MarkerDeclutter.DefaultGapFactor * lastIconPx * lastUnitsPerPixel;
            sceneOrigin = sandbox.EncounterToSceneSpace(Vector2.zero);
            if (declutterDirty || double.IsNaN(lastDeclutterGap))
                return true;
            if (Math.Abs(gap - lastDeclutterGap) > lastDeclutterGap * 0.005)
                return true;
            float dx = sceneOrigin.x - lastDeclutterOrigin.x;
            float dy = sceneOrigin.y - lastDeclutterOrigin.y;
            float dz = sceneOrigin.z - lastDeclutterOrigin.z;
            return dx * dx + dy * dy + dz * dz > 1e-4f;
        }

        /// <summary>
        /// Runs the greedy selection over the collected candidates and applies
        /// the shown/hidden state to the points. The gap is world units:
        /// screen px target × scene units per screen px.
        /// </summary>
        private void ApplyDeclutter(double gap, Vector3 sceneOrigin)
        {
            int shownCount = MarkerDeclutter.Select(declutterItems, gap, shownBuffer);
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i].Point == null)
                    continue;
                views[i].Visible = i < shownBuffer.Length && shownBuffer[i];
                ApplyVisibility(views[i]);
            }

            lastShownCount = shownCount;
            lastDeclutterGap = gap;
            lastDeclutterOrigin = sceneOrigin;
            declutterDirty = false;
            LogDeclutterStats(shownCount);
        }

        private void ApplyVisibility(MarkerView view)
        {
            if (view.Point == null)
                return;
            if (view.Point.gameObject.activeSelf == view.Visible)
                return;
            // The declutter hides the whole point (the bridge included): a
            // non-pinned tooltip must not come back dangling on re-activation.
            if (!view.Visible && !view.Pinned && view.Bridge != null)
                view.Bridge.HideTooltip();
            view.Point.gameObject.SetActive(view.Visible);
        }

        /// <summary>Throttled shown/hidden counter behind a diagnostics key.</summary>
        private void LogDeclutterStats(int shownCount)
        {
            if (!RadioNavDiagnostics.IsEnabledCached(
                    RadioNavDiagnostics.LighthouseDeclutterStatsKey, false))
            {
                return;
            }

            declutterLogTimer += Time.unscaledDeltaTime;
            if (declutterLogTimer < 2f)
                return;
            declutterLogTimer = 0f;
            Debug.Log(RadioNavDiagnostics.Stamp() + LogPrefix + " declutter shown=" + shownCount + "/" + views.Count);
        }

        // ---- hover / pin -----------------------------------------------------

        internal void OnBridgeHoverEnter(MapMarkerPointBridge bridge)
        {
            MarkerView view = ViewFor(bridge);
            if (view == null)
                return;
            hoveredIndex = view.Index;
            declutterDirty = true;
            RefreshTooltip(view);
            OnHoverEnter(view.Index);
        }

        internal void OnBridgeHoverExit(MapMarkerPointBridge bridge)
        {
            MarkerView view = ViewFor(bridge);
            if (view == null)
                return;
            if (hoveredIndex == view.Index)
            {
                hoveredIndex = -1;
                declutterDirty = true;
            }
            if (!view.Pinned && bridge != null)
                bridge.HideTooltip();
            OnHoverExit(view.Index);
        }

        internal void OnBridgeClick(MapMarkerPointBridge bridge)
        {
            MarkerView view = ViewFor(bridge);
            if (view == null)
                return;
            view.Pinned = !view.Pinned;
            declutterDirty = true;
            RefreshTooltip(view);
            OnClick(view.Index);
        }

        private void RefreshTooltip(MarkerView view)
        {
            if (view.Bridge == null)
                return;
            // Under the eraser the hover is a targeting gesture, not an
            // inspection one (the eraser removes the shapes anchored to the
            // marker) — do not pop a tooltip.
            if (charting != null && charting.CurrentTool == MapChartingUI.Tool.Eraser)
            {
                view.Bridge.HideTooltip();
                return;
            }
            view.Bridge.RefreshTooltip(
                view.Pinned ? PinnedText(view.Index) : HoverText(view.Index), view.Pinned);
        }

        // ---- shared art ------------------------------------------------------

        public static TMP_FontAsset GetTooltipFont()
        {
            if (tooltipFont != null && tooltipFontHasCyrillic)
                return tooltipFont;

            float now = Time.realtimeSinceStartup;
            if (tooltipFont != null && now - lastCyrillicFontProbeTime < 2f)
                return tooltipFont;

            lastCyrillicFontProbeTime = now;
            TMP_FontAsset defaults = TMP_Settings.defaultFontAsset;
            if (HasTooltipCyrillicGlyphs(defaults))
                return CacheTooltipFont(defaults, true);

            TMP_FontAsset cyrillic = FindLoadedCyrillicFont();
            if (cyrillic != null)
                return CacheTooltipFont(cyrillic, true);

            if (tooltipFont != null)
                return tooltipFont;

            if (defaults != null)
                return CacheTooltipFont(defaults, false);

            return CreateFallbackTooltipFont();
        }

        private static TMP_FontAsset CacheTooltipFont(TMP_FontAsset font, bool hasCyrillic)
        {
            tooltipFont = font;
            tooltipFontHasCyrillic = hasCyrillic;
            return tooltipFont;
        }

        private static TMP_FontAsset CreateFallbackTooltipFont()
        {
            Font arial = Font.CreateDynamicFontFromOSFont("Arial", TooltipFontSizeUnits).OrNull()
                ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (arial == null)
                return null;
            arial.hideFlags = HideFlags.DontSave;
            TMP_FontAsset created = TMP_FontAsset.CreateFontAsset(arial);
            if (created != null)
                created.hideFlags = HideFlags.DontSave;
            return CacheTooltipFont(created, HasTooltipCyrillicGlyphs(created));
        }

        public static bool TooltipFontSupportsCyrillic()
        {
            return HasTooltipCyrillicGlyphs(GetTooltipFont());
        }

        private static TMP_FontAsset FindLoadedCyrillicFont()
        {
            TMP_FontAsset[] loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            TMP_FontAsset best = null;
            int bestScore = int.MinValue;
            for (int i = 0; i < loaded.Length; i++)
            {
                TMP_FontAsset cand = loaded[i];
                if (!HasTooltipCyrillicGlyphs(cand))
                    continue;
                int score = ScoreTooltipFontCandidate(cand.name);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }
            return best;
        }

        private static int ScoreTooltipFontCandidate(string fontName)
        {
            if (string.IsNullOrEmpty(fontName))
                return 0;
            int score = 10;
            if (fontName.IndexOf("Regular", StringComparison.OrdinalIgnoreCase) >= 0)
                score += 6;
            if (fontName.IndexOf("Sans", StringComparison.OrdinalIgnoreCase) >= 0
                || fontName.IndexOf("Noto", StringComparison.OrdinalIgnoreCase) >= 0
                || fontName.IndexOf("Roboto", StringComparison.OrdinalIgnoreCase) >= 0
                || fontName.IndexOf("Arial", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                score += 4;
            }
            if (fontName.IndexOf("Italic", StringComparison.OrdinalIgnoreCase) >= 0)
                score -= 4;
            if (fontName.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0
                || fontName.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                score -= 2;
            }
            return score;
        }

        private static bool HasTooltipCyrillicGlyphs(TMP_FontAsset font)
        {
            if (font == null)
                return false;
            return font.HasCharacter('A', true)
                && font.HasCharacter('0', true)
                && font.HasCharacter('\u0412', true) // В
                && font.HasCharacter('\u043A', true) // к
                && font.HasCharacter('\u0433', true) // г
                && font.HasCharacter('\u043C', true); // м
        }

        /// <summary>Procedural fallback icon (core + ring) for markers whose
        /// bundle prefab is missing. Cached like the backdrop sprite.</summary>
        protected static Sprite GetFallbackIconSprite()
        {
            if (fallbackIconSprite != null)
                return fallbackIconSprite;

            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.name = "RadioNavMarkerFallbackIcon";
            texture.hideFlags = HideFlags.DontSave;
            texture.SetPixels32(MarkerArtPixels.RenderIconPixels(size));
            texture.Apply();
            fallbackIconSprite = Sprite.Create(texture,
                new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
            return fallbackIconSprite;
        }

        /// <summary>
        /// F229 fallback for the marker icons: the game's ResourceManager never
        /// registers the mod bundle on 2026.1-patch21, so every
        /// RetrieveAsset()/Resources.Load() for a mod asset returns null and
        /// the markers render as blank white squares. Load the icon straight
        /// from the already-loaded bundle (the same escape hatch as the ocular
        /// material and the star shader): the prefab first — its first UI
        /// <see cref="Image"/> (active or inactive child) then its
        /// <see cref="SpriteRenderer"/> — and, when a bare sub-asset name is
        /// given, a directly loadable <see cref="Sprite"/> or the
        /// <see cref="Texture2D"/> wrapped in a runtime sprite.
        /// </summary>
        protected static Sprite LoadBundleIconSprite(string prefabName, string spriteName)
        {
            GameObject prefab = ModBootstrapper.LoadBundleAsset(prefabName) as GameObject;
            if (prefab != null)
            {
                Image[] images = prefab.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < images.Length; i++)
                {
                    if (images[i] != null && images[i].sprite != null)
                        return images[i].sprite;
                }

                SpriteRenderer[] renderers = prefab.GetComponentsInChildren<SpriteRenderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null && renderers[i].sprite != null)
                        return renderers[i].sprite;
                }
            }

            if (string.IsNullOrEmpty(spriteName))
                return null;

            Sprite direct = ModBootstrapper.LoadBundleAsset(spriteName) as Sprite;
            if (direct != null)
                return direct;

            Texture2D texture = ModBootstrapper.LoadBundleAsset(spriteName) as Texture2D;
            if (texture != null)
            {
                return Sprite.Create(texture,
                    new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f));
            }
            return null;
        }

        internal static Sprite GetBackdropSprite()
        {
            if (backdropSprite != null)
                return backdropSprite;

            var texture = new Texture2D(BackdropTextureSize, BackdropTextureSize,
                TextureFormat.RGBA32, false);
            texture.name = "RadioNavMarkerBackdrop";
            texture.hideFlags = HideFlags.DontSave;
            texture.SetPixels32(MarkerArtPixels.RenderBackdropPixels(BackdropTextureSize));
            texture.Apply();
            backdropSprite = Sprite.Create(texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f));
            return backdropSprite;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i].Point != null)
                    views[i].Point.Destroyed -= OnPointDestroyedHandler;
            }
            views.Clear();
            OnMarkerDestroy();
        }

        protected virtual void OnMarkerDestroy() { }
    }
}
