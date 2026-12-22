using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The one way the mod reaches UnityEngine.AssetBundle (testui, t3plla38,
    /// C. Plath bundles). The type is only reflected: AssetBundleModule is not in
    /// the mod's compile references and may be missing from the game's mod
    /// compiler, so it must not be named directly.
    ///
    /// A bundle is looked up among the loaded ones first (another assembly copy
    /// after a hot reload, or the game, may have loaded it), then from disk. A
    /// cached handle whose bundle was unloaded is a destroyed Unity object: it is
    /// dropped and resolved again instead of failing every later load.
    /// </summary>
    internal static class AssetBundles
    {
        private static readonly Dictionary<string, object> loaded = new Dictionary<string, object>(StringComparer.Ordinal);
        private static Type bundleType;
        private static MethodInfo getAllLoaded, loadFromFile, loadAsset, getAllAssetNames;

        /// <summary>The bundle named <paramref name="bundleName"/>, loaded from
        /// <paramref name="path"/> when no loaded copy exists; null (and one
        /// warning) when the file is missing or the API is unavailable.</summary>
        internal static object FindOrLoad(string bundleName, string path)
        {
            object cached;
            if (loaded.TryGetValue(bundleName, out cached) && (cached as UnityEngine.Object) != null)
                return cached;
            loaded.Remove(bundleName);
            if (!ResolveApi())
                return null;

            object bundle = FindLoaded(bundleName);
            if (bundle == null)
            {
                if (!File.Exists(path))
                {
                    if (WarnOnce.ShouldLog("AssetBundles.Missing:" + bundleName))
                        Debug.LogWarning("[RadioNav][Bundles] bundle missing: " + path);
                    return null;
                }
                bundle = loadFromFile.Invoke(null, new object[] { path });
            }
            if ((bundle as UnityEngine.Object) == null)
                return null;
            loaded[bundleName] = bundle;
            return bundle;
        }

        /// <summary>One asset by name or full bundle path; null when absent.</summary>
        internal static UnityEngine.Object LoadAsset(object bundle, string assetName)
        {
            if (bundle == null || !ResolveApi())
                return null;
            return loadAsset.Invoke(bundle, new object[] { assetName }) as UnityEngine.Object;
        }

        /// <summary>The bundle's asset paths (lower case, as Unity stores them).</summary>
        internal static string[] AssetNames(object bundle)
        {
            if (bundle == null || !ResolveApi())
                return new string[0];
            return getAllAssetNames.Invoke(bundle, null) as string[] ?? new string[0];
        }

        private static object FindLoaded(string bundleName)
        {
            var all = getAllLoaded.Invoke(null, null) as IEnumerable;
            if (all == null)
                return null;
            foreach (object candidate in all)
            {
                var unity = candidate as UnityEngine.Object;
                if (unity != null && unity.name == bundleName)
                    return candidate;
            }
            return null;
        }

        private static bool ResolveApi()
        {
            if (bundleType != null)
                return true;
            Type type = GameTypeCache.Resolve("UnityEngine.AssetBundle", "UnityEngine.AssetBundleModule");
            if (type == null)
            {
                if (WarnOnce.ShouldLog("AssetBundles.Api"))
                    Debug.LogWarning("[RadioNav][Bundles] UnityEngine.AssetBundle unavailable");
                return false;
            }
            getAllLoaded = Find(type, "GetAllLoadedAssetBundles", true, 0);
            loadFromFile = Find(type, "LoadFromFile", true, 1);
            loadAsset = Find(type, "LoadAsset", false, 1);
            getAllAssetNames = Find(type, "GetAllAssetNames", false, 0);
            if (getAllLoaded == null || loadFromFile == null || loadAsset == null || getAllAssetNames == null)
            {
                if (WarnOnce.ShouldLog("AssetBundles.Members"))
                    Debug.LogWarning("[RadioNav][Bundles] AssetBundle members not found (Unity API changed?)");
                return false;
            }
            bundleType = type;
            return true;
        }

        /// <summary>First non-generic public method with this name, static-ness
        /// and arity (LoadAsset has a generic twin and a typed overload).</summary>
        private static MethodInfo Find(Type type, string name, bool isStatic, int parameterCount)
        {
            BindingFlags flags = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (method.Name != name || method.IsGenericMethodDefinition)
                    continue;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != parameterCount)
                    continue;
                if (parameterCount == 1 && parameters[0].ParameterType != typeof(string))
                    continue;
                return method;
            }
            return null;
        }
    }
}
