using System.Reflection;
using HarmonyLib;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Items;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>A runtime-only renderer under the original animated antenna mount.</summary>
    internal sealed class ExteriorLoopVisual
    {
        private static readonly int HideId = Animator.StringToHash("Hide");
        private static ExteriorLoopVisual activeVisual;
        private readonly MeshRenderer original;
        private readonly MeshRenderer replacement;
        private readonly bool originalForceRenderingOff;
        private readonly Renderer[] highlightRenderers;
        private readonly Antenna antenna;
        private readonly Animator animator;
        private float currentVisualDeg;
        private bool visualAngleInitialized;
        private bool isAligning;
        private bool pendingLower;

        internal Transform Node { get; }

        internal bool IsStowed
        {
            get
            {
                return !antenna.IsNotNull()
                    || antenna.Hidden
                    || antenna.transform.localPosition.y < T3PLLa38DfMath.IntegratedLoopRaisedMinY;
            }
        }

        private ExteriorLoopVisual(Antenna antenna, MeshRenderer original, MeshRenderer replacement)
        {
            this.antenna = antenna;
            animator = antenna.GetComponent<Animator>();
            this.original = original;
            this.replacement = replacement;
            Node = replacement.transform;
            originalForceRenderingOff = original.forceRenderingOff;
            replacement.forceRenderingOff = originalForceRenderingOff;
            HighlightEffect highlight = original.GetComponent<HighlightEffect>();
            highlightRenderers = highlight.IsNotNull() ? highlight.Renderers : null;
            RedirectHighlight(original, replacement);
            SyncVisibility();
            original.forceRenderingOff = true;
            activeVisual = this;
        }

        internal static void ApplyStowPatch(Harmony harmony)
        {
            var setter = typeof(Antenna).GetMethod("set_Hidden", BindingFlags.Instance | BindingFlags.Public);
            var postfix = typeof(ExteriorLoopVisual).GetMethod(nameof(AfterSetHidden), BindingFlags.Static | BindingFlags.NonPublic);
            if (setter == null || postfix == null)
            {
                Debug.LogWarning("[RadioNav][DF] Antenna.Hidden setter patch target unavailable.");
                return;
            }

            try
            {
                harmony.Patch(setter, postfix: new HarmonyMethod(postfix));
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[RadioNav][DF] Antenna.Hidden setter patch failed: " + ex.Message);
            }
        }

        private static void AfterSetHidden(Antenna __instance)
        {
            ExteriorLoopVisual visual = activeVisual;
            if (visual != null && ReferenceEquals(visual.antenna, __instance))
                visual.HoldMountUntilAligned();
        }

        private void HoldMountUntilAligned()
        {
            // Hidden and Unmounted are set by the game. Delay only the animator's descent.
            pendingLower = antenna.Hidden && animator.IsNotNull() && animator.isActiveAndEnabled
                && antenna.transform.localPosition.y >= T3PLLa38DfMath.IntegratedLoopRaisedMinY
                && currentVisualDeg != 0f;
            if (pendingLower)
                animator.SetBool(HideId, false);
        }

        internal static ExteriorLoopVisual TryCreate(Antenna antenna)
        {
            Transform mount = antenna.transform;
            MeshRenderer source = mount.GetComponent<MeshRenderer>();
            MeshFilter sourceFilter = mount.GetComponent<MeshFilter>();
            if (source == null || sourceFilter == null || sourceFilter.sharedMesh == null)
                return null;

            var go = new GameObject("RadioNav_ExteriorVisual");
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = mount.gameObject.layer;
            go.transform.SetParent(mount, false);
            go.AddComponent<MeshFilter>().sharedMesh = sourceFilter.sharedMesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            CopyRenderSettings(source, renderer);
            return new ExteriorLoopVisual(antenna, source, renderer);
        }

        internal float ResolveAngle(float handwheelDeg, float deltaTimeSec)
        {
            if (!antenna.IsNotNull())
                return 0f;

            currentVisualDeg = T3PLLa38DfMath.StepIntegratedLoopVisualAngle(
                antenna.Hidden,
                antenna.transform.localPosition.y,
                handwheelDeg,
                currentVisualDeg,
                visualAngleInitialized,
                ref isAligning,
                deltaTimeSec);
            visualAngleInitialized = true;
            return currentVisualDeg;
        }

        private static void CopyRenderSettings(MeshRenderer source, MeshRenderer target)
        {
            target.sharedMaterials = source.sharedMaterials;
            target.shadowCastingMode = source.shadowCastingMode;
            target.receiveShadows = source.receiveShadows;
            target.lightProbeUsage = source.lightProbeUsage;
            target.reflectionProbeUsage = source.reflectionProbeUsage;
            target.probeAnchor = source.probeAnchor;
            target.lightProbeProxyVolumeOverride = source.lightProbeProxyVolumeOverride;
            target.motionVectorGenerationMode = source.motionVectorGenerationMode;
            target.allowOcclusionWhenDynamic = source.allowOcclusionWhenDynamic;
            target.renderingLayerMask = source.renderingLayerMask;
            target.sortingLayerID = source.sortingLayerID;
            target.sortingOrder = source.sortingOrder;
            if (source.HasPropertyBlock())
            {
                var properties = new MaterialPropertyBlock();
                source.GetPropertyBlock(properties);
                target.SetPropertyBlock(properties);
            }
        }

        internal void SyncVisibility()
        {
            if (original.IsNotNull() && replacement.IsNotNull())
                replacement.enabled = original.enabled;
        }

        internal void FinishAlignment()
        {
            if (pendingLower && currentVisualDeg == 0f)
                ResumeMountAnimation();
        }

        private void ResumeMountAnimation()
        {
            pendingLower = false;
            if (animator.IsNotNull() && antenna.IsNotNull())
                animator.SetBool(HideId, antenna.Hidden);
        }

        internal void Release()
        {
            if (pendingLower)
                ResumeMountAnimation();
            if (ReferenceEquals(activeVisual, this))
                activeVisual = null;
            RedirectHighlight(replacement, original);
            if (replacement.IsNotNull())
            {
                replacement.enabled = false;
                Object.Destroy(replacement.gameObject);
            }
            if (original.IsNotNull())
                original.forceRenderingOff = originalForceRenderingOff;
        }

        private void RedirectHighlight(Renderer from, Renderer to)
        {
            if (highlightRenderers == null)
                return;
            for (int i = 0; i < highlightRenderers.Length; i++)
            {
                if (ReferenceEquals(highlightRenderers[i], from))
                    highlightRenderers[i] = to;
            }
        }
    }
}
