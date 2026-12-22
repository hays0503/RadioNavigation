using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UBOAT.Game.Core;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Serialization;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Entities;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Places the mod's "lighthouse" 3D prefab for the enabled lighthouse
    /// fleet (curated profiles + LeuchtfeuerRegistry theater subset) as
    /// decorative sandbox entities, with a distance gate: the map marker
    /// layer always draws every profile, but the expensive 3D model +
    /// rotator + glow only exist while the lighthouse is within
    /// LighthouseDistanceGate.SpawnRadiusKm of the submarine (despawn past
    /// the hysteresis radius, capped at MaxConcurrent3D nearest instances).
    ///
    /// Uses the runtime group/entity pattern proven by the "Expanded Ice"
    /// workshop mod: SandboxGroup.Create + SandboxEntity.Create with an
    /// EntityType/EntityBlueprint built at runtime from a constructed
    /// GameDataRow (prefab path resolved through ResourceManager, so the
    /// prefab from this mod's own AssetBundle is used). Parenting under the
    /// group's SceneSpawnContainer keeps the model glued to its map position
    /// when the game shifts the floating scene origin.
    ///
    /// Each instance is uniformly scaled so its lamp pivot lands at the
    /// profile's real fire height (LighthouseScale, H0 measured by
    /// rn_lighthouse_height). The scale is re-applied on every (re)spawn
    /// because save/load respawns the prefab unscaled.
    ///
    /// Spawning is asynchronous (terrain wait, then InstantiatePrefab), so
    /// each placement is a two-phase poll: resolve (or reuse) the sandbox
    /// group, then wait for the rotator child to appear under the group's
    /// SceneSpawnContainer and attach the rotation component. Reusing an
    /// existing group also covers save/load.
    /// </summary>
    [NonSerializedInGameState]
    public sealed partial class LighthousePlacer : MonoBehaviour
    {
        private const string LogPrefix = "[RadioNav][Lighthouse]";
        private const int MaxAttemptsPerProfile = 3600;
        private const int RotatorGracePeriodFrames = 600;

        /// <summary>
        /// Alignment corrections beyond this are treated as a pathological
        /// frame state and skipped (the next tick re-measures). Time-compressed
        /// travel legitimately drifts static groups by tens of kilometers
        /// (observed in-game), so the clamp only guards against nonsense.
        /// </summary>
        private const float MaxAlignmentShiftM = 100000f;

        /// <summary>Global log throttle for repeated alignment shifts.</summary>
        private const float MinAlignLogIntervalSeconds = 5f;

        private static float lastAlignLogTime = -60f;

        /// <summary>
        /// Safety valve for harbor clusters: never more than this many 3D
        /// lighthouses alive at once (the nearest win). The German Bight DB
        /// density can exceed this within the 30 km radius.
        /// </summary>
        public const int MaxConcurrent3D = 64;

        /// <summary>Distance-gate maintenance cadence (seconds).</summary>
        private const float GateIntervalSeconds = 0.5f;

        /// <summary>Scene-root name of the placer holder; also the
        /// copy-agnostic guard used by <see cref="EnsureRunning"/>.</summary>
        internal const string PlacerObjectName = "Lighthouse Placer";

        [Inject] private static ResourceManager resourceManager = null;
        [Inject] private static GameState gameState = null;

        private static LighthousePlacer instance;

        private sealed class Placement
        {
            public readonly LighthouseProfile Profile;
            public readonly string GroupName;
            public readonly Vector2 EncounterKm;
            public SandboxGroup Group;
            public GameObject GlowHolder;
            public Transform Rotator;
            public string ResolvedPrefab;
            public bool WantsSpawn;
            public bool Done;
            public bool Fatal;
            public int Attempts;
            public int RotatorWaitAttempts;

            public Placement(LighthouseProfile profile, string groupName)
            {
                Profile = profile;
                GroupName = groupName;
                EncounterKm = Coordinates.ToWorldPosition(profile.Latitude, profile.Longitude);
            }

            public bool Spawned
            {
                get { return Group != null; }
            }
        }

        private readonly List<Placement> placements = new List<Placement>();
        private readonly List<Placement> gateScratch = new List<Placement>();
        private readonly Dictionary<string, Placement> byGroupName =
            new Dictionary<string, Placement>(StringComparer.Ordinal);
        private readonly HashSet<string> fleetGroupNames = new HashSet<string>(StringComparer.Ordinal);
        private float gateTimer;
        private float staleCleanupTimer;
        private int staleCleanupPassesLeft;
        private bool staleCleanupArmed;
        // A failure that repeats every frame is logged once, not per frame.
        private string lastPlacementError;
        private int gameplayWaitAttempts;
        private bool dumpedStatics;

        /// <summary>
        /// Stale-group cleanup schedule: first pass on the first gate tick
        /// after Gameplay, then a few more (save restore and the game's own
        /// LoadStaticGroups can lag the transition), then stop.
        /// </summary>
        private const float StaleCleanupIntervalSeconds = 10f;
        private const int StaleCleanupPasses = 6;

        public static void EnsureRunning()
        {
            if (instance.IsNotNull())
            {
                return;
            }

            // Copy-agnostic guard (swarm 2026-09-25): a previous/parallel
            // assembly copy's placer answers to the same GameObject name, and
            // the per-copy static above cannot see it — without this check the
            // second copy built a duplicate fleet (double rotators/glow).
            if (GameObject.Find(PlacerObjectName) != null)
            {
                return;
            }

            var holder = new GameObject(PlacerObjectName);
            instance = holder.AddComponent<LighthousePlacer>();
            instance.BuildFleet();
        }

        /// <summary>Sandbox entity of a placed lighthouse by group name.</summary>
        public static SandboxEntity GetEntity(string groupName)
        {
            Placement placement;
            if (instance == null || !instance.byGroupName.TryGetValue(groupName, out placement))
            {
                return null;
            }

            return placement.Group != null && placement.Group.Entities.Count > 0
                ? placement.Group.Entities[0]
                : null;
        }

        public static void Reset()
        {
            // Hot-reload: destroy the holder GO too, not just null the
            // instance. Otherwise the old Update() loop keeps polling
            // placements while EnsureRunning spawns a second one.
            if (instance.IsNotNull())
                UnityEngine.Object.Destroy(instance.gameObject);
            instance = null;
        }

        private void BuildFleet()
        {
            placements.Clear();
            byGroupName.Clear();
            fleetGroupNames.Clear();
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (LighthouseProfile profile in LighthouseProfiles.EnabledFleet())
            {
                string groupName = GroupNameFor(profile);
                int suffix = 2;
                string unique = groupName;
                while (!usedNames.Add(unique))
                {
                    unique = groupName + "_" + suffix++;
                }

                var placement = new Placement(profile, unique);
                placements.Add(placement);
                byGroupName[unique] = placement;
                fleetGroupNames.Add(unique);
            }

            Debug.Log(LogPrefix + " fleet built: " + placements.Count + " profiles (3D gated at " +
                LighthouseDistanceGate.SpawnRadiusKm.ToString("F0", CultureInfo.InvariantCulture) +
                " km, cap " + MaxConcurrent3D + ")");
        }

        private static string GroupNameFor(LighthouseProfile profile)
        {
            // Curated MOD-* codes keep the historical name-only group (old
            // saves hold "Lighthouse Wangerooge"); registry entries use the
            // unique B-number because names repeat across harbors.
            if (string.IsNullOrEmpty(profile.Code) || profile.Code.StartsWith("MOD-"))
            {
                return "Lighthouse " + profile.Name;
            }

            return "Lighthouse " + profile.Code + " " + profile.Name;
        }

        private void Update()
        {
            try
            {
                if (!IsGameplayReady())
                {
                    return;
                }

                RunGate();

                for (int i = 0; i < placements.Count; i++)
                {
                    Placement placement = placements[i];
                    if (!placement.WantsSpawn || placement.Fatal || placement.Done)
                    {
                        continue;
                    }

                    if (placement.Group == null)
                    {
                        TryResolveGroup(placement);
                    }
                    else
                    {
                        TryAttachRotator(placement);
                    }
                }

                if (!staleCleanupArmed)
                {
                    // Arm on the first tick after Gameplay: save restore and
                    // the game's own LoadStaticGroups have run by then.
                    staleCleanupArmed = true;
                    staleCleanupPassesLeft = StaleCleanupPasses;
                }
            }
            catch (Exception e)
            {
                string error = e.GetType().FullName + ": " + e.Message;
                if (error == lastPlacementError)
                    return;
                lastPlacementError = error;
                Debug.LogError(LogPrefix + " placement error (repeats of it are not logged): " + e.Message);
                Debug.LogException(e);
            }
        }

        /// <summary>
        /// Distance-gate maintenance: spawn near profiles (nearest first,
        /// capped), despawn far ones. Runs on the GateIntervalSeconds timer,
        /// not per frame.
        /// </summary>
        private void RunGate()
        {
            gateTimer += Time.unscaledDeltaTime;
            if (gateTimer < GateIntervalSeconds)
            {
                return;
            }

            gateTimer = 0f;

            float lat;
            float lon;
            if (!TryGetPlayerLatLon(out lat, out lon))
            {
                return;
            }

            Vector2 playerKm = Coordinates.ToWorldPosition(lat, lon);

            gateScratch.Clear();
            int spawnedCount = 0;
            for (int i = 0; i < placements.Count; i++)
            {
                Placement placement = placements[i];
                double distanceKm = LighthouseDistanceGate.DistanceKm(
                    placement.EncounterKm.x, placement.EncounterKm.y, playerKm.x, playerKm.y);
                LighthouseGateAction action = LighthouseDistanceGate.Decide(
                    placement.Spawned || placement.WantsSpawn, distanceKm);

                if (action == LighthouseGateAction.Despawn)
                {
                    Teardown(placement, distanceKm);
                }
                else if (action == LighthouseGateAction.Spawn)
                {
                    gateScratch.Add(placement);
                }
                else if (!placement.Fatal && LighthouseSpawnBudget.Consumed(placement.Spawned, placement.WantsSpawn) == 1)
                {
                    // F222: a pending grant (WantsSpawn && !Spawned) also
                    // occupies a slot; counting only Spawned let the cap be
                    // exceeded across ticks.
                    spawnedCount++;
                }
            }

            // Nearest-first grant under the concurrency cap.
            if (gateScratch.Count > 0)
            {
                Vector2 playerRef = playerKm;
                gateScratch.Sort(delegate(Placement a, Placement b)
                {
                    double da = LighthouseDistanceGate.DistanceKm(
                        a.EncounterKm.x, a.EncounterKm.y, playerRef.x, playerRef.y);
                    double db = LighthouseDistanceGate.DistanceKm(
                        b.EncounterKm.x, b.EncounterKm.y, playerRef.x, playerRef.y);
                    int byDistance = da.CompareTo(db);
                    // Deterministic tie-break for co-distant lights.
                    return byDistance != 0 ? byDistance : a.GroupName.CompareTo(b.GroupName);
                });

                for (int i = 0; i < gateScratch.Count; i++)
                {
                    Placement placement = gateScratch[i];

                    if (!LighthouseSpawnBudget.CanGrant(spawnedCount, MaxConcurrent3D))
                    {
                        break;
                    }

                    placement.WantsSpawn = true;
                    spawnedCount++;
                    Debug.Log(LogPrefix + " '" + placement.GroupName + "' entering 3D range (" +
                        LighthouseDistanceGate.DistanceKm(
                            placement.EncounterKm.x, placement.EncounterKm.y, playerRef.x, playerRef.y)
                            .ToString("F1", CultureInfo.InvariantCulture) + " km)");
                }
            }

            RealignSpawned();
            RunStaleGroupCleanup();
        }

        /// <summary>
        /// Removes sandbox groups left behind by old saves for beacons that
        /// are no longer in the fleet (excluded from Leuchtfeuer.json by
        /// land curation). Groups are DontDestroyIfEmpty, so without this
        /// the 3D model of an excluded beacon would survive every load.
        /// Runs on a short schedule after Gameplay: save restore and the
        /// game's own LoadStaticGroups can lag the state transition.
        /// </summary>
        private void RunStaleGroupCleanup()
        {
            if (staleCleanupPassesLeft <= 0)
            {
                return;
            }

            staleCleanupTimer += Time.unscaledDeltaTime;
            if (staleCleanupTimer < StaleCleanupIntervalSeconds)
            {
                return;
            }

            staleCleanupTimer = 0f;
            staleCleanupPassesLeft--;
            if (CleanupStaleGroups())
            {
                // A pass that found and removed something is followed by one
                // more pass to confirm the sandbox is clean.
                staleCleanupPassesLeft = Math.Max(staleCleanupPassesLeft, 1);
            }
        }

        /// <summary>True when at least one stale group was destroyed.</summary>
        private bool CleanupStaleGroups()
        {
            Sandbox sandbox = Sandbox.Instance;
            if (sandbox == null)
            {
                return false;
            }

            List<SandboxGroup> groups = sandbox.GetGroupsDirect();
            if (groups == null || groups.Count == 0)
            {
                return false;
            }

            // Snapshot first: DestroyGroup mutates the sandbox collection.
            List<SandboxGroup> doomed = null;
            for (int i = 0; i < groups.Count; i++)
            {
                SandboxGroup group = groups[i];
                if (group == null)
                {
                    continue;
                }

                if (LighthouseStaleGroupPolicy.ShouldDestroy(group.name, fleetGroupNames))
                {
                    if (doomed == null)
                    {
                        doomed = new List<SandboxGroup>();
                    }

                    doomed.Add(group);
                }
            }

            if (doomed == null)
            {
                return false;
            }

            for (int i = 0; i < doomed.Count; i++)
            {
                string groupName = doomed[i].name;
                try
                {
                    doomed[i].DestroyGroup();
                    Debug.Log(LogPrefix + " removed stale group '" + groupName +
                        "' (beacon excluded from the fleet by data curation)");
                }
                catch (Exception e)
                {
                    Debug.LogError(LogPrefix + " stale group '" + groupName + "' removal failed: " + e.Message);
                }
            }

            return true;
        }

        /// <summary>
        /// Re-anchors every spawned light to the current floating-origin frame
        /// on each gate tick. Teleports and time skips rebase the world without
        /// moving our mid-session-spawned static groups (observed in-game: the
        /// lamp stays kilometers behind the ship while the distance gate keeps
        /// reporting chart proximity). AlignToWorldFrame is idempotent with a
        /// ~1 m dead zone, so the steady state costs two transform reads per
        /// light per tick.
        /// </summary>
        private void RealignSpawned()
        {
            for (int i = 0; i < placements.Count; i++)
            {
                Placement placement = placements[i];
                if (!placement.Spawned || !placement.Done || placement.Rotator.IsNull())
                {
                    continue;
                }

                SceneSpawnContainer container = placement.Group.SceneSpawnContainer;
                if (container.IsNull())
                {
                    continue;
                }

                AlignToWorldFrame(placement, container.transform, placement.Rotator);
            }
        }

        private bool TryGetPlayerLatLon(out float lat, out float lon)
        {
            lat = 0f;
            lon = 0f;
            var provider = new GamePlayerPositionProvider();
            return provider.TryGetPosition(out lat, out lon);
        }

        /// <summary>Removes the 3D presence of a placement (group + glow).</summary>
        private void Teardown(Placement placement, double distanceKm)
        {
            bool had = placement.Spawned || placement.GlowHolder != null;
            placement.WantsSpawn = false;
            placement.Done = false;
            placement.Attempts = 0;
            placement.RotatorWaitAttempts = 0;
            if (placement.GlowHolder != null)
            {
                UnityEngine.Object.Destroy(placement.GlowHolder);
                placement.GlowHolder = null;
            }

            if (placement.Group != null)
            {
                try
                {
                    placement.Group.DestroyGroup();
                }
                catch (Exception e)
                {
                    Debug.LogError(LogPrefix + " '" + placement.GroupName + "' despawn failed: " + e.Message);
                }

                placement.Group = null;
            }

            if (had)
            {
                Debug.Log(LogPrefix + " '" + placement.GroupName + "' left 3D range (" +
                    distanceKm.ToString("F1", CultureInfo.InvariantCulture) + " km) — despawned");
            }
        }
    }
}
