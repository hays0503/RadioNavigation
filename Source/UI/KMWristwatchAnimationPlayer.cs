using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// PlayableGraph driver for the three Generic wristwatch clips (Draw, Hold, Stow).
    /// Attached dynamically after instantiating the script-free AssetBundle prefab.
    /// </summary>
    public sealed class KMWristwatchAnimationPlayer : MonoBehaviour
    {
        private PlayableGraph graph;
        private AnimationMixerPlayable mixer;
        private AnimationClipPlayable[] playables;
        private Renderer[] ownedRenderers;
        private bool initialized;
        private SkinnedMeshRenderer bodyRenderer;
        private Material skinInstance;

        private const float ViewBoundsSize = 2f;
        private static readonly int ViewCameraPosId = Shader.PropertyToID("_KMViewCameraPos");

        public Transform EyeAnchor { get; private set; }

        public void Initialize(AnimationClip draw, AnimationClip hold, AnimationClip stow, AnimationClip inspect)
        {
            if (initialized)
                throw new InvalidOperationException("KMWatch player already initialized.");
            if (draw == null)
                throw new ArgumentNullException(nameof(draw));
            if (hold == null)
                throw new ArgumentNullException(nameof(hold));
            if (stow == null)
                throw new ArgumentNullException(nameof(stow));
            if (inspect == null)
                throw new ArgumentNullException(nameof(inspect));

            var animator = GetComponentInChildren<Animator>(true);
            if (animator == null)
                throw new InvalidOperationException("Generic Animator missing on KMWatch prefab.");

            Transform[] nodes = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].name == "KMWatch_EyeAnchor")
                {
                    EyeAnchor = nodes[i];
                    break;
                }
            }
            if (EyeAnchor == null)
                throw new InvalidOperationException("KMWatch_EyeAnchor missing on KMWatch prefab.");

            ownedRenderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < ownedRenderers.Length; i++)
            {
                var smr = ownedRenderers[i] as SkinnedMeshRenderer;
                if (smr == null)
                    continue;
                smr.updateWhenOffscreen = false; // bounds are placed at the camera explicitly
                if (smr.name == "FPP_Body")
                    bodyRenderer = smr;
            }
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            AnimationClip[] clips = { draw, hold, stow, inspect };
            graph = PlayableGraph.Create("KMWristwatchPlayer");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, clips.Length);
            playables = new AnimationClipPlayable[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                playables[i] = AnimationClipPlayable.Create(graph, clips[i]);
                playables[i].SetSpeed(0.0);
                playables[i].SetApplyFootIK(false);
                playables[i].SetApplyPlayableIK(false);
                graph.Connect(playables[i], 0, mixer, i);
            }
            AnimationPlayableOutput.Create(graph, "KMWatch", animator).SetSourcePlayable(mixer);
            graph.Play();
            initialized = true;
            Evaluate(KMWatchAnimPhase.Stowed, 0.0, 0f);
        }

        public void Evaluate(KMWatchAnimPhase phase, double clipTime, float inspectBlend = 0f)
        {
            if (!initialized || !graph.IsValid())
                return;

            float b = Mathf.Clamp01(inspectBlend);
            double clamped = clipTime > 0.0 ? clipTime : 0.0;
            for (int i = 0; i < playables.Length; i++)
                mixer.SetInputWeight(i, 0f);

            if (phase == KMWatchAnimPhase.Holding && b > 0.001f)
            {
                mixer.SetInputWeight(1, 1f - b);
                mixer.SetInputWeight(3, b);
                playables[1].SetTime(clamped);
                playables[1].SetDone(false);
                playables[3].SetTime(clamped);
                playables[3].SetDone(false);
            }
            else if (phase == KMWatchAnimPhase.Stowing && b > 0.001f)
            {
                mixer.SetInputWeight(2, 1f - b);
                mixer.SetInputWeight(3, b);
                playables[2].SetTime(clamped);
                playables[2].SetDone(false);
                playables[3].SetTime(0.0);
                playables[3].SetDone(false);
            }
            else
            {
                int active = ResolveClipIndex(phase);
                mixer.SetInputWeight(active, 1f);
                playables[active].SetTime(clamped);
                playables[active].SetDone(false);
            }
            graph.Evaluate(0f);
        }

        /// <summary>
        /// Poses the rig in the camera's local frame while keeping it at the world origin. The boat sails
        /// kilometres from the origin, where float steps of ~0.5 mm made a camera-parented rig tremble by
        /// several pixels. The KMWristwatch/View Space shaders draw these coordinates straight into the view
        /// of the camera at _KMViewCameraPos.
        /// </summary>
        public void AlignToCamera(Transform cameraTransform, Quaternion eyeLocalViewOffset, Vector3 cameraRelativeEyeOffset)
        {
            if (!initialized || cameraTransform == null || EyeAnchor == null)
                return;
            if (transform.parent != null)
                transform.SetParent(null, false);
            transform.localScale = Vector3.one;

            Vector3 localEye;
            Quaternion localEyeRot;
            ComputeAnchorLocalPose(out localEye, out localEyeRot);

            Quaternion rootLocalRot = Quaternion.Inverse(localEyeRot * eyeLocalViewOffset);
            transform.localRotation = rootLocalRot;
            transform.localPosition = cameraRelativeEyeOffset - rootLocalRot * localEye;

            Shader.SetGlobalVector(ViewCameraPosId, cameraTransform.position);
            PlaceRendererBounds(cameraTransform);
        }

        /// <summary>Culling and light probes must see the arm where it is drawn, not at the origin.</summary>
        private void PlaceRendererBounds(Transform cameraTransform)
        {
            for (int i = 0; i < ownedRenderers.Length; i++)
            {
                Renderer r = ownedRenderers[i];
                if (r == null)
                    continue;
                var smr = r as SkinnedMeshRenderer;
                Transform space = smr != null && smr.rootBone != null ? smr.rootBone : r.transform;
                float scale = Mathf.Max(1e-4f, Mathf.Abs(space.lossyScale.x));
                r.localBounds = new Bounds(
                    space.InverseTransformPoint(cameraTransform.position),
                    Vector3.one * (ViewBoundsSize / scale));
                r.probeAnchor = cameraTransform;
            }
        }

        public void DetachFromCamera()
        {
            if (transform.parent != null)
                transform.SetParent(null, false);
        }

        private void ComputeAnchorLocalPose(out Vector3 localPos, out Quaternion localRot)
        {
            localPos = Vector3.zero;
            localRot = Quaternion.identity;
            Transform current = EyeAnchor;
            while (current != null && current != transform)
            {
                localPos = Vector3.Scale(localPos, current.localScale);
                localPos = current.localRotation * localPos + current.localPosition;
                localRot = current.localRotation * localRot;
                current = current.parent;
            }
        }

        /// <summary>
        /// Mirrors the active character's complexion onto the arm. The native shader draws in world space, so
        /// only its properties are taken and the bundled view-space twin of that shader stays in place.
        /// </summary>
        public void MirrorNativeSkin(Material skin)
        {
            if (skin == null || bodyRenderer == null)
                return;
            if (skinInstance == null)
                skinInstance = bodyRenderer.material;
            skinInstance.CopyPropertiesFromMaterial(skin);
        }

        private static int ResolveClipIndex(KMWatchAnimPhase phase)
        {
            switch (phase)
            {
                case KMWatchAnimPhase.Holding: return 1;
                case KMWatchAnimPhase.Stowing: return 2;
                default: return 0;
            }
        }

        public void OnDisable()
        {
            if (graph.IsValid())
                graph.Destroy();
            initialized = false;
        }

        public void OnDestroy()
        {
            if (skinInstance != null)
                Destroy(skinInstance);
            if (graph.IsValid())
                graph.Destroy();
            initialized = false;
        }
    }
}
