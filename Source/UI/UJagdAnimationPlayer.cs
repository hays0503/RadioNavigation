using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// PlayableGraph driver for the four Generic stopwatch clips (Draw, Hold, CrownClick, Stow).
    /// Added dynamically after instantiating the script-free AssetBundle prefab.
    /// </summary>
    public sealed class UJagdAnimationPlayer : MonoBehaviour
    {
        private PlayableGraph graph;
        private AnimationMixerPlayable mixer;
        private AnimationClipPlayable[] playables;
        private Renderer[] ownedRenderers;
        private bool initialized;

        public Transform EyeAnchor { get; private set; }

        public void Initialize(AnimationClip draw, AnimationClip hold, AnimationClip click, AnimationClip stow)
        {
            if (initialized)
                throw new InvalidOperationException("U-Jagd player already initialized.");
            if (draw == null || hold == null || click == null || stow == null)
                throw new ArgumentNullException("U-Jagd animation clips must be non-null.");

            var animator = GetComponentInChildren<Animator>(true);
            if (animator == null)
                throw new InvalidOperationException("Generic Animator missing on U-Jagd prefab.");

            Transform[] nodes = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].name == "UJagd_EyeAnchor")
                {
                    EyeAnchor = nodes[i];
                    break;
                }
            }
            if (EyeAnchor == null)
                throw new InvalidOperationException("UJagd_EyeAnchor missing on U-Jagd prefab.");

            ownedRenderers = GetComponentsInChildren<Renderer>(true);
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            AnimationClip[] clips = { draw, hold, click, stow };
            graph = PlayableGraph.Create("UJagdStopwatchPlayer");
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
            AnimationPlayableOutput.Create(graph, "UJagd", animator).SetSourcePlayable(mixer);
            graph.Play();
            initialized = true;
            Evaluate(UJagdAnimPhase.Stowed, 0.0);
        }

        public void Evaluate(UJagdAnimPhase phase, double clipTime)
        {
            if (!initialized || !graph.IsValid())
                return;

            int active = ResolveClipIndex(phase);
            for (int i = 0; i < playables.Length; i++)
                mixer.SetInputWeight(i, i == active ? 1f : 0f);

            double clamped = clipTime > 0.0 ? clipTime : 0.0;
            playables[active].SetTime(clamped);
            playables[active].SetDone(false);
            graph.Evaluate(0f);
        }

        public void AlignToCamera(Transform cameraTransform, Quaternion eyeLocalViewOffset, Vector3 cameraRelativeEyeOffset)
        {
            if (!initialized || cameraTransform == null || EyeAnchor == null)
                return;
            Vector3 localEye = transform.InverseTransformPoint(EyeAnchor.position);
            Quaternion localRotation = Quaternion.Inverse(transform.rotation) * EyeAnchor.rotation * eyeLocalViewOffset;
            Quaternion rotation = cameraTransform.rotation * Quaternion.Inverse(localRotation);
            Vector3 eyePosition = cameraTransform.TransformPoint(cameraRelativeEyeOffset);
            transform.SetPositionAndRotation(eyePosition - rotation * localEye, rotation);
        }

        public void BindNativeSkin(Material skin)
        {
            if (skin == null || ownedRenderers == null)
                return;
            for (int i = 0; i < ownedRenderers.Length; i++)
            {
                var smr = ownedRenderers[i] as SkinnedMeshRenderer;
                if (smr != null && smr.name == "FPP_Body")
                    smr.sharedMaterial = skin;
            }
        }

        private static int ResolveClipIndex(UJagdAnimPhase phase)
        {
            switch (phase)
            {
                case UJagdAnimPhase.Holding: return 1;
                case UJagdAnimPhase.Clicking: return 2;
                case UJagdAnimPhase.Stowing: return 3;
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
            if (graph.IsValid())
                graph.Destroy();
            initialized = false;
        }
    }
}
