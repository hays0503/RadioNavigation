using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Interior lights keep static shadow casters in a cached shadow map
    /// (<c>AdditionalShadowData.shadowmapRenderFlags</c> has CacheStaticRenderers; with DontRefresh
    /// the cached map is never redrawn). Geometry the mod moves inside the interior layer (the desk
    /// lamps) would otherwise leave its old shadow behind. This clears the cached faces of nearby
    /// lights; DontRefresh is lifted for the frames of the move and restored afterwards so the
    /// pipeline redraws once more with the final pose. The SRP type is not referenced by the game's
    /// mod compiler, so it is reached by reflection; a missing type or field simply disables this.
    /// </summary>
    internal sealed class CachedShadowRefresh
    {
        private const int CacheStaticRenderers = 2;
        private const int DontRefresh = 4;
        private const float ReachPaddingM = 0.6f;

        private static readonly Type ShadowDataType =
            GameTypeCache.Resolve("UnityEngine.Rendering.AdditionalShadowData", "Unity.RenderPipelines.Core.Runtime");
        private static readonly FieldInfo FacesField = FindField("cachedShadowmapFaces");
        private static readonly FieldInfo FlagsField = FindField("shadowmapRenderFlags");

        // Boxed once: the reflection setters run every frame of a move.
        private static readonly object NoCachedFaces = 0;

        private readonly List<Component> caches = new List<Component>();
        private readonly List<object> originalFlags = new List<object>();
        private readonly List<object> refreshFlags = new List<object>();
        private bool lifted;

        private static FieldInfo FindField(string name)
        {
            return ShadowDataType != null ? ShadowDataType.GetField(name, BindingFlags.Public | BindingFlags.Instance) : null;
        }

        /// <summary>Cached-shadow lights of the interior whose range reaches the point.</summary>
        internal static CachedShadowRefresh Collect(Transform interior, Vector3 worldPoint)
        {
            var refresh = new CachedShadowRefresh();
            if (interior == null || FacesField == null || FlagsField == null)
                return refresh;
            Light[] lights = interior.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if ((light.transform.position - worldPoint).magnitude > light.range + ReachPaddingM)
                    continue;
                Component data = light.GetComponent(ShadowDataType);
                if (data == null)
                    continue;
                int flags = Convert.ToInt32(FlagsField.GetValue(data));
                if ((flags & CacheStaticRenderers) == 0)
                    continue;
                refresh.caches.Add(data);
                refresh.originalFlags.Add(Enum.ToObject(FlagsField.FieldType, flags));
                refresh.refreshFlags.Add(Enum.ToObject(FlagsField.FieldType, flags & ~DontRefresh));
            }
            return refresh;
        }

        /// <summary>Call on every frame the moved geometry changes.</summary>
        internal void Invalidate()
        {
            for (int i = 0; i < caches.Count; i++)
            {
                if (caches[i] == null)
                    continue;
                FacesField.SetValue(caches[i], NoCachedFaces);
                FlagsField.SetValue(caches[i], refreshFlags[i]);
            }
            lifted = true;
        }

        /// <summary>Call on the first still frame after a move: restores the lights' own flags.</summary>
        internal void Settle()
        {
            if (!lifted)
                return;
            lifted = false;
            for (int i = 0; i < caches.Count; i++)
            {
                if (caches[i] == null)
                    continue;
                FacesField.SetValue(caches[i], NoCachedFaces);
                FlagsField.SetValue(caches[i], originalFlags[i]);
            }
        }
    }
}
