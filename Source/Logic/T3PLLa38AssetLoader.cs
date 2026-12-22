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
                object bundle = AssetBundles.FindOrLoad(BundleFileName, ModPaths.Combine("T3PLLa38", BundleFileName));
                if (bundle == null)
                    return false;

                if (cachedPrefab == null)
                    cachedPrefab = AssetBundles.LoadAsset(bundle, "Assets/T3PLLa38/T3PLLa38.prefab") as GameObject;
                if (cachedStubShader == null)
                    cachedStubShader = AssetBundles.LoadAsset(bundle, "Assets/T3PLLa38/Shaders/RadioNav_StubCutout.shader") as Shader;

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

    }
}
