using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Utilities;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    internal static class T3PLLa38AssetLoader
    {
        private const string BundleFileName = "t3plla38";
        private static object loadedBundle;
        private static GameObject cachedPrefab;
        private static Shader cachedStubShader;

        internal static bool TryLoadAssets(out GameObject prefab, out Shader stubCutoutShader)
        {
            prefab = cachedPrefab;
            stubCutoutShader = cachedStubShader;
            if (prefab != null && stubCutoutShader != null)
                return true;

            try
            {
                Type bundleType = GameTypeCache.Resolve("UnityEngine.AssetBundle", "UnityEngine.AssetBundleModule");
                if (bundleType == null)
                    return false;

                object bundle = FindOrLoadBundle(bundleType);
                if (bundle == null)
                    return false;

                MethodInfo loadAsset = FindSingleArgMethod(bundleType, "LoadAsset", typeof(string));
                if (loadAsset == null)
                    return false;

                if (cachedPrefab == null)
                    cachedPrefab = loadAsset.Invoke(bundle, new object[] { "Assets/T3PLLa38/T3PLLa38.prefab" }) as GameObject;
                if (cachedStubShader == null)
                    cachedStubShader = loadAsset.Invoke(bundle, new object[] { "Assets/T3PLLa38/Shaders/RadioNav_StubCutout.shader" }) as Shader;

                prefab = cachedPrefab;
                stubCutoutShader = cachedStubShader;
                return prefab != null && stubCutoutShader != null;
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][T3PLLa38] Bundle load failed: " + ex.Message);
                return false;
            }
        }

        private static MethodInfo FindSingleArgMethod(Type targetType, string name, Type argType)
        {
            MethodInfo[] methods = targetType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.IsGenericMethodDefinition || m.Name != name)
                    continue;
                ParameterInfo[] pars = m.GetParameters();
                if (pars.Length == 1 && pars[0].ParameterType == argType)
                    return m;
            }
            return null;
        }

        private static object FindOrLoadBundle(Type bundleType)
        {
            if (loadedBundle != null)
                return loadedBundle;

            MethodInfo getAll = bundleType.GetMethod("GetAllLoadedAssetBundles", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (getAll != null)
            {
                IEnumerable all = getAll.Invoke(null, null) as IEnumerable;
                if (all != null)
                {
                    foreach (object cand in all)
                    {
                        Object uo = cand as Object;
                        if (uo?.name == BundleFileName)
                        {
                            loadedBundle = cand;
                            return loadedBundle;
                        }
                    }
                }
            }

            string bundlePath = Path.Combine(Application.persistentDataPath, "Mods", "RadioNavigation", "T3PLLa38", BundleFileName);
            if (!File.Exists(bundlePath))
            {
                Debug.LogError("[RadioNav][T3PLLa38] AssetBundle missing: " + bundlePath);
                return null;
            }

            MethodInfo loadFromFile = bundleType.GetMethod("LoadFromFile", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (loadFromFile == null)
                return null;

            loadedBundle = loadFromFile.Invoke(null, new object[] { bundlePath });
            return loadedBundle;
        }
    }
}
