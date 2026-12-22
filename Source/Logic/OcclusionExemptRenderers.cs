using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Opts a mod prop hierarchy out of Unity occlusion culling. UBOAT's interior camera culls against
    /// baked boat data and, after save reloads, intermittently culls dynamic mod renderers: desk books
    /// and the Enigma vanish while their shadows remain (VIIB, 2026-12-20). Mod props are never valid
    /// occludees. Renderers added later (pages, sheets, pencil) are picked up by the periodic sweep.
    /// </summary>
    internal sealed class OcclusionExemptRenderers : MonoBehaviour
    {
        private const float SweepInterval = 1f;
        private readonly List<Renderer> buffer = new List<Renderer>();
        private float nextSweep;

        internal static void Attach(GameObject root)
        {
            if (root != null && root.GetComponent<OcclusionExemptRenderers>() == null)
                root.AddComponent<OcclusionExemptRenderers>().Sweep();
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime >= nextSweep) Sweep();
        }

        private void Sweep()
        {
            nextSweep = Time.unscaledTime + SweepInterval;
            GetComponentsInChildren(true, buffer);
            for (int i = 0; i < buffer.Count; i++)
                if (buffer[i].allowOcclusionWhenDynamic) buffer[i].allowOcclusionWhenDynamic = false;
            buffer.Clear();
        }
    }
}
