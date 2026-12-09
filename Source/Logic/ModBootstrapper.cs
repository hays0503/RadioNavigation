using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using HarmonyLib;
using System;
using System.IO;
using System.Reflection;
using UBOAT.Game.Core.Serialization;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Owns the mod's bootstrap lifecycle (P5.5, extracted from Main.cs):
    /// Harmony patch installation, scene-event subscription, per-scene DI
    /// injection, and Main-Scene radio-panel construction. Scene content
    /// itself (map components, sky roots, runners) lives in
    /// SceneContentBuilder. Main is now a thin IUserMod facade that
    /// delegates here.
    /// </summary>
    [NonSerializedInGameState]
    public sealed class ModBootstrapper
    {
        /// <summary>F240: the game version this build was verified against.
        /// Harmony targets fail SILENTLY on a game update, so a mismatch must
        /// be loud in the log even when nothing crashes.</summary>
        private const string VerifiedGameVersion = "2026.1-patch21";

        // F176: single source of truth for the game UI container lookup.
        private const string MainSceneViewportPath = "/GUI/Viewport";
        private const string RadioRootName = "RadioNavigationRoot";
        private const string LegacyRadioPanelName = "RadioNavigationPanel";

        private ResourceManager resourceManager;
        private Harmony harmony;
        // Stable identity of the bootstrap type across hot-reload assemblies
        // (AssemblyQualifiedName changes per load; FullName does not).
        private const string BootstrapTypeFullName = "UBOAT.Mods.RadioNavigation.ModBootstrapper";
        public ModBootstrapper(ResourceManager resourceManager)
        {
            this.resourceManager = resourceManager;
        }

        public void OnLoaded()
        {
            Debug.Log("[RadioNav][Main] RadioNavigation v" + Assembly.GetExecutingAssembly().GetName().Version + ", UBOAT " + Application.version);

            // Reset cross-scene state on EVERY load. The game creates a new
            // Main instance per hot reload (Mod.InitializeAssembly), so an
            // instance 'loaded' flag is never true on the second call — the old
            // guard was dead and left stale statics/hooks behind.
            //
            // The unpatch must be unconditional: Harmony keys patches by patch
            // method, not by owner instance, so a previous assembly copy's
            // patches survive an instance-level guard (swarm 2026-09-25) and
            // stack a second prefix/postfix set on every reload. UnpatchAll(id)
            // is owner-string based and therefore copy-agnostic; 0Harmony 2.2.2
            // has no UnpatchSelf, and a bare UnpatchAll() would remove other
            // mods' patches (F139).
            Harmony owner = new Harmony("UBOAT.Mods.RadioNavigation");
            GameStarLayerSuppressor.ResetForReload();
            GameCelestialSizePatch.ResetForReload();
            owner.UnpatchAll(owner.Id);
            T3BatteryTooltipPatch.ResetCache();
            LighthousePlacer.Reset();
            LighthouseBeamGlow.ResetStatics(); // ADR-017: GPU + hook утечка маяка
            GameTimeResolver.Reset();
            ClockSecondsDriver.EnsureRunning();
            MapWindDirectionDriver.EnsureRunning();
            MapCurrentVectorsDriver.EnsureRunning();
            SceneContentBuilder.EnsureWorldSource();
            // Lifecycle sweep (risk register iter2): stale cross-scene
            // state that the four resets above do not cover — camera hook
            // + cached cameras, radio power latch, type/member caches
            // (game update may rename), stale fix pin.
            CameraResolver.ResetForReload();
            RadioPowerBus.Reset();
            GameTypeCache.Clear();
            TypeMemberCache.Clear();
            SkyVisibilityResolver.Reset();
            CloudOcclusionBinding.Reset();
            SkyMaterialProbe.Reset();
            WarnOnce.Reset();
            FixMapMarker.Clear();
            CurrentBallisticsAdapter.Reset();
            Debug.Log("[RadioNav][Main] Previous patches removed, runtime state reset (reload)");

            harmony = owner;
            HarmonyPatchInstaller.Apply(harmony);

            // Current transport adapter: enabled by default using the bundled ORA-20C 1939-1945 atlas unless opted out via CurrentSettings.
            // (PlayerPrefs or RADIONAV_* env).
            // Default-on unless opted out (PlayerPrefs or RADIONAV_* env).
            CurrentRuntimeAdapter.EnsureRunning(harmony);
            CurrentRouteRuntime.TryInstall(harmony);
            CurrentStrategicDrift.TryInstall(harmony);
            CurrentBallisticsAdapter.TryInstall(harmony);

            // Save/load hygiene for the native map points: prune duplicate
            // owned rows before the game's restore (Loaded) and before every
            // serialization (SavingStarted). Retried on scene start until the
            // SavesManager singleton resolves.
            MapSaveSanitizer.TryInstall();
            SextantSavePersistence.TryInstall();
            CurrentRouteRuntime.TryInstallLoadingListener();

            // Dev-console diagnostics (calibration probe: rn_lighthouse_height)
            LighthouseHeightProbe.EnsureRegistered();

            // Dev-console diagnostic (land/water sweep: rn_lighthouse_landprobe)
            LighthouseLandSweep.EnsureRegistered();

            // Leuchtfeuer fleet registry (map markers for all, 3D gated by
            // LighthousePlacer). Same data directory as the Sonne tables.
            // Dedupe only against ENABLED curated profiles — a disabled
            // curated entry must not shadow its own DB twin.
            var enabledCurated = new System.Collections.Generic.List<LighthouseProfile>();
            for (int i = 0; i < LighthouseProfiles.All.Length; i++)
            {
                if (LighthouseProfiles.All[i].Enabled)
                {
                    enabledCurated.Add(LighthouseProfiles.All[i]);
                }
            }

            string lighthouseDataDirectory = System.IO.Path.Combine(
                Application.persistentDataPath,
                "Mods",
                "RadioNavigation",
                "Source",
                "Data");
            if (!Sh5SunAlmanac.Initialize(lighthouseDataDirectory))
                Debug.LogError("[RadioNav][Sun] SH5 almanac unavailable: " + Sh5SunAlmanac.LastError);
            if (!LeuchtfeuerRegistry.Initialize(lighthouseDataDirectory, enabledCurated))
            {
                Debug.LogError("[RadioNav][Lighthouse] Leuchtfeuer registry failed: " +
                    LeuchtfeuerRegistry.LastLoadError + " — continuing with curated profiles only");
            }
            else
            {
                Debug.Log("[RadioNav][Lighthouse] Leuchtfeuer registry loaded: " +
                    LeuchtfeuerRegistry.Profiles.Count + " theater profiles");
            }

            // A hot reload loads a NEW assembly without unloading the old one;
            // the old instance's SceneEventsListener handlers survive and root
            // it. Purge them before re-subscribing (F219).
            PurgeStaleSceneHandlers();
            SceneEventsListener.OnSceneStart -= SceneEventsListener_OnSceneStart;
            SceneEventsListener.OnSceneAwake -= SceneEventsListener_OnSceneAwake;
            SceneEventsListener.OnSceneStart += SceneEventsListener_OnSceneStart;
            SceneEventsListener.OnSceneAwake += SceneEventsListener_OnSceneAwake;

            // F240: the in-game assembly carries no version stamp (the game
            // compiles Source/*.cs itself → always 0.0.0.0), so the manifest
            // version plus a content fingerprint is the only way to tell which
            // build a log belongs to. The log also has no timestamps (measured:
            // 29 of 34 lines in a 90 s window were mod diagnostics), which is
            // why a "which build / when" answer took dozens of manual probes.
            Debug.Log("[RadioNav][DIAG] version=" + Assembly.GetExecutingAssembly().GetName().Version +
                " manifest=" + ManifestVersion() +
                " fingerprint=leuchtfeuer:" + LeuchtfeuerRegistry.Profiles.Count +
                " game=" + Application.version +
                " di=" + (InjectionFramework.Instance.IsNotNull() ? "ok" : "null") +
                " resourceManager=" + (resourceManager.IsNotNull() ? "ok" : "null"));

            if (!string.Equals(Application.version, VerifiedGameVersion, StringComparison.Ordinal))
            {
                Debug.LogWarning("[RadioNav][DIAG] game version drift: running " + Application.version +
                    ", verified against " + VerifiedGameVersion +
                    ". Re-verify ResourceGUI.GetTooltipContents and the reflected map/save APIs —" +
                    " a target rename fails SILENTLY.");
            }
        }

        /// <summary>F240: manifest version as a string ("2.1"). The game compiles
        /// the mod itself, so the assembly version is always 0.0.0.0 and useless
        /// for identifying a build; the manifest is the only version the project
        /// actually maintains. Read at runtime (IO permission is granted) so no
        /// build step has to inject a constant into a game-compiled source file.
        /// Returns "?" when the file cannot be read — never throws.</summary>
        private static string ManifestVersion()
        {
            try
            {
                string path = Path.Combine(
                    Application.persistentDataPath, "Mods", "RadioNavigation", "Manifest.json");
                if (!File.Exists(path))
                    return "?";
                const string marker = "\"version\"";
                string json = File.ReadAllText(path);
                int at = json.IndexOf(marker, StringComparison.Ordinal);
                if (at < 0)
                    return "?";
                at = json.IndexOf(':', at + marker.Length);
                if (at < 0)
                    return "?";
                at++;
                while (at < json.Length && char.IsWhiteSpace(json[at]))
                    at++;
                int end = at;
                while (end < json.Length && json[end] != ',' && json[end] != '}'
                    && !char.IsWhiteSpace(json[end]))
                    end++;
                return at < end ? json.Substring(at, end - at).Trim('"') : "?";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RadioNav][DIAG] manifest version unreadable: " + e.GetType().Name);
                return "?";
            }
        }

        /// <summary>
        /// Remove stale <see cref="SceneEventsListener"/> handlers left by a
        /// previous hot-reload assembly. The game loads a new assembly on
        /// recompile but never unloads the old one, so its subscriptions stay
        /// alive and would build a duplicate panel each reload.
        /// </summary>
        private static void PurgeStaleSceneHandlers()
        {
            PurgeEvent(typeof(SceneEventsListener), "OnSceneStart", "SceneEventsListener_OnSceneStart");
            PurgeEvent(typeof(SceneEventsListener), "OnSceneAwake", "SceneEventsListener_OnSceneAwake");
        }

        private static void PurgeEvent(Type eventOwner, string eventName, string handlerName)
        {
            try
            {
                FieldInfo field = eventOwner.GetField(eventName,
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null)
                    return;

                if (!(field.GetValue(null) is Delegate current))
                    return;

                Delegate kept = SceneEventHandlerPurge.RemoveAll(current, BootstrapTypeFullName, handlerName);
                if (!ReferenceEquals(kept, current))
                {
                    field.SetValue(null, kept);
                    Debug.Log("[RadioNav][Main] purged stale " + eventName + " handler(s) from a previous reload");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RadioNav][Main] stale handler purge failed for " + eventName + ": " + e.Message);
            }
        }

        private void SceneEventsListener_OnSceneAwake(Scene scene)
        {
            SceneContentBuilder.EnsureWorldSource();
            if (InjectionFramework.Instance.IsNull())
            {
                Debug.LogError("[RadioNav][Main] InjectionFramework.Instance is null \u2014 DI not initialized. Ensure 'Injection' or 'Reflection' permission in Manifest.json");
                return;
            }

            try
            {
                InjectionFramework.Instance.InjectIntoAssembly(Assembly.GetExecutingAssembly());
                Debug.Log("[RadioNav][Main] DI injection completed");
            }
            catch (Exception e)
            {
                Debug.LogError("[RadioNav][Main] Injection failed (Awake): " + e.Message);
                Debug.LogException(e);
            }

            // Retry the save-sanitizer install until the SavesManager
            // singleton is resolvable (LoadSingleton returns null early).
            MapSaveSanitizer.TryInstall();
            SextantSavePersistence.TryInstall();
            CurrentRouteRuntime.TryInstallLoadingListener();
            // A scene transition may expose a new decorative star dome; ask
            // the suppressor for one discovery scan instead of polling every
            // second (a full renderer scan costs ~25 ms).
            GameStarLayerSuppressor.RequestRendererScan();
            // Opt-in live wind/cost measurement; no-op without its env flag.
            WindProbeRuntime.EnsureRunning();
        }

        /// Self-recovery for a missing/evicted DI registration of the
        /// ResourceManager singleton: DI only registers SO singletons from
        /// "uboat"-filtered assemblies at framework init and never
        /// re-registers after UnloadUnusedAssets destroys the instance.
        /// LoadSingleton is the game's own resolution path (public API).
        private bool EnsureResourceManager()
        {
            if (resourceManager.IsNotNull())
                return true;
            if (InjectionFramework.Instance.IsNotNull())
            {
                ResourceManager viaDi = InjectionFramework.Instance.GetInstance<ResourceManager>();
                if (viaDi.IsNotNull())
                {
                    resourceManager = viaDi;
                    return true;
                }
            }
            ResourceManager direct = ScriptableObjectSingleton.LoadSingleton<ResourceManager>();
            if (direct.IsNotNull())
            {
                resourceManager = direct;
                if (InjectionFramework.Instance.IsNotNull())
                {
                    InjectionFramework.Instance.AddInjectableInstance(direct);
                    InjectionFramework.Instance.InjectIntoAssembly(Assembly.GetExecutingAssembly());
                }
                Debug.LogWarning("[RadioNav][Main] ResourceManager resolved via LoadSingleton fallback (DI registration missing)");
                return true;
            }
            return false;
        }

        private void SceneEventsListener_OnSceneStart(Scene scene)
        {
            try
            {
                Transform viewport = EnsureViewport(scene);
                if (viewport.IsNull())
                    return;

                if (!EnsureResourceManager())
                    Debug.LogWarning("[RadioNav][Main] ResourceManager not injected yet \u2014 continuing with programmatic scene host");

                if (HasExistingRoot(viewport))
                    return;

                GameObject radio = CreateSceneHostRoot(viewport);
                if (radio == null)
                    return;

                SceneContentBuilder.Build(radio);
                RadioDirectionFinderInstaller.EnsureRunning();
                NavigationBookInstaller.EnsureRunning();

                int hCount = radio.GetComponents<MonoBehaviour>().Length;
                Debug.Log("[RadioNav][DIAG] scene=" + scene.name +
                    " root=created handlers=" + hCount);
            }
            catch (Exception e)
            {
                Debug.LogError("[RadioNav][Main] Error: " + e.Message);
                Debug.LogException(e);
            }
        }

        private Transform EnsureViewport(Scene scene)
        {
            if (scene.name != "Main Scene")
            {
                Debug.Log("[RadioNav][Main] Scene '" + scene.name + "' is not Main Scene, skipping");
                return null;
            }

            // F176: the GUI hierarchy path is a single source of truth
            // here; keep it in one constant and fail loudly if the game
            // renames the container.
            Transform viewport = GameObject.Find(MainSceneViewportPath)?.transform;
            if (viewport.IsNull())
            {
                Debug.LogWarning("[RadioNav][Main] '" + MainSceneViewportPath + "' not found \u2014 GUI hierarchy may have changed in this UBOAT version");
                return null;
            }
            return viewport;
        }

        private static bool HasExistingRoot(Transform viewport)
        {
            bool foundCurrent = false;
            for (int i = viewport.childCount - 1; i >= 0; i--)
            {
                Transform child = viewport.GetChild(i);
                if (child.IsNull())
                    continue;
                if (child.name == LegacyRadioPanelName)
                {
                    RetireStaleHost(child, LegacyRadioPanelName + "_Stale");
                    continue;
                }
                if (child.name != RadioRootName)
                    continue;
                if (!foundCurrent && child.GetComponent<SonneController>().IsNotNull())
                {
                    Debug.Log("[RadioNav][Main] Existing stable RadioNavigationRoot found");
                    foundCurrent = true;
                }
                else
                {
                    RetireStaleHost(child, RadioRootName + "_Stale");
                }
            }
            return foundCurrent;
        }

        private static void RetireStaleHost(Transform host, string staleName)
        {
            host.gameObject.name = staleName;
            host.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(host.gameObject);
        }

        private const string BundleFileName = "testui";
        // Reflection handle: AssetBundle lives in UnityEngine.AssetBundleModule,
        // which the mod's compile reference set (and possibly the game's mod
        // compiler) does not include, so the type must not be named directly.
        private static object fallbackBundle;

        private GameObject CreateSceneHostRoot(Transform viewport)
        {
            GameObject root = new GameObject(RadioRootName);
            root.transform.SetParent(viewport, false);
            root.AddComponent<AudioSource>();
            root.AddComponent<SonneController>();
            root.AddComponent<ChronometerOverlayHandler>();
            return root;
        }

        private static void EnsureFallbackBundleLoaded(Type bundleType)
        {
            if (bundleType == null)
                return;

            if (fallbackBundle == null)
                fallbackBundle = FindLoadedBundle(bundleType);

            if (fallbackBundle != null)
                return;

            string path = System.IO.Path.Combine(
                Application.persistentDataPath, "Mods", "RadioNavigation", "Bundles", BundleFileName);
            if (!System.IO.File.Exists(path))
            {
                if (WarnOnce.ShouldLog("ModBootstrapper.FallbackBundleMissing"))
                    Debug.LogWarning("[RadioNav][Main] bundle missing: " + path);
                return;
            }

            MethodInfo loadFromFile = FindMethod(bundleType, "LoadFromFile", isStatic: true, parameterCount: 1);
            if (loadFromFile != null)
                fallbackBundle = loadFromFile.Invoke(null, new object[] { path });
        }

        private static object FindLoadedBundle(Type bundleType)
        {
            MethodInfo all = FindMethod(bundleType, "GetAllLoadedAssetBundles", isStatic: true, parameterCount: 0);
            if (all == null)
                return null;
            if (!(all.Invoke(null, null) is System.Collections.IEnumerable bundles))
                return null;
            PropertyInfo nameProperty = bundleType.GetProperty(
                "name", BindingFlags.Public | BindingFlags.Instance, null, typeof(string), Type.EmptyTypes, null);
            foreach (object bundle in bundles)
            {
                if (bundle == null)
                    continue;
                string name = nameProperty != null ? nameProperty.GetValue(bundle) as string : null;
                if (name == BundleFileName)
                    return bundle;
            }
            return null;
        }

        /// <summary>
        /// Loads a single asset (by name, then by full bundle path) from the
        /// mod's already-loaded AssetBundle. F229: on 2026.1-patch21 the game
        /// never registers the mod bundle in the ResourceManager, so every
        /// ResourceManager.RetrieveAsset() call degrades to Resources.Load()
        /// and returns null for mod assets (GPU-verified 2026-09-17: the
        /// ocular views lost their opaque material and were alpha-gated by the
        /// stock UI shader). This is the direct-bundle escape hatch for such
        /// callers; the bundle itself is loaded by InstantiateFromBundleFallback.
        /// </summary>
        internal static UnityEngine.Object LoadBundleAsset(string assetName)
        {
            try
            {
                Type bundleType = GameTypeCache.Resolve("UnityEngine.AssetBundle", "UnityEngine.AssetBundleModule");
                if (bundleType == null)
                    return null;

                EnsureFallbackBundleLoaded(bundleType);
                if (fallbackBundle == null)
                    return null;

                MethodInfo loadAsset = FindMethod(bundleType, "LoadAsset", isStatic: false, parameterCount: 1);
                if (loadAsset == null)
                    return null;

                // Unity accepts both the asset name and its full project path.
                UnityEngine.Object asset = loadAsset.Invoke(fallbackBundle, new object[] { assetName }) as UnityEngine.Object
                    ?? loadAsset.Invoke(fallbackBundle, new object[] { "Assets/Packages/testui/" + assetName }) as UnityEngine.Object;
                if (asset != null)
                    return asset;

                // Neither the bare name nor the project path hit: Unity names
                // the bundle entries after the build root, so the icon prefabs
                // live under "Sprite/IconLighthouse" (container key) and
                // LoadAsset("IconLighthouse") misses them. Match the asset's
                // leaf name against GetAllAssetNames() and load by that path.
                MethodInfo allNames = FindMethod(bundleType, "GetAllAssetNames", isStatic: false, parameterCount: 0);
                if (allNames == null)
                    return null;
                string[] names = allNames.Invoke(fallbackBundle, null) as string[];
                if (names == null)
                    return null;
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i] == null || !BundleLeafMatches(names[i], assetName))
                        continue;
                    asset = loadAsset.Invoke(fallbackBundle, new object[] { names[i] }) as UnityEngine.Object;
                    if (asset != null)
                        return asset;
                }
                return null;
            }
            catch (Exception e)
            {
                if (WarnOnce.ShouldLog("ModBootstrapper.LoadBundleAsset"))
                    Debug.LogWarning("[RadioNav][Main] LoadBundleAsset('" + assetName + "') failed: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// True when the last path segment of a bundle container key equals the
        /// requested asset name (case-insensitive), e.g. "Sprite/IconSonne"
        /// matches "IconSonne". Tolerates an optional file extension on either
        /// side ("IconSonne.prefab").
        /// </summary>
        private static bool BundleLeafMatches(string bundlePath, string assetName)
        {
            if (string.IsNullOrEmpty(bundlePath) || string.IsNullOrEmpty(assetName))
                return false;

            int slash = bundlePath.LastIndexOf('/');
            string leaf = slash >= 0 ? bundlePath.Substring(slash + 1) : bundlePath;
            if (string.Equals(leaf, assetName, StringComparison.OrdinalIgnoreCase))
                return true;

            int leafDot = leaf.LastIndexOf('.');
            if (leafDot > 0 && string.Equals(leaf.Substring(0, leafDot), assetName, StringComparison.OrdinalIgnoreCase))
                return true;

            int nameDot = assetName.LastIndexOf('.');
            return nameDot > 0
                && string.Equals(leaf, assetName.Substring(0, nameDot), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// First non-generic public method with the given name/static/arity.
        /// Avoids Type.GetMethod AmbiguousMatchException when an overload shares
        /// the name (e.g. AssetBundle.LoadAsset vs LoadAsset&lt;T&gt;).
        /// </summary>
        private static MethodInfo FindMethod(Type type, string name, bool isStatic, int parameterCount)
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (method.Name != name || method.IsGenericMethodDefinition)
                    continue;
                if (method.IsStatic != isStatic)
                    continue;
                if (method.GetParameters().Length != parameterCount)
                    continue;
                return method;
            }
            return null;
        }
    }
}
