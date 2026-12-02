using System;
using System.Collections.Generic;
using UBOAT.Game.Scene;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Plays pre-synthesized mechanical switch, detent, cover latch, and binding-post audio clips
    /// on the Unity main thread via AudioSource.PlayOneShot (zero audio-thread allocations).
    /// </summary>
    internal sealed class T3PLLa38AudioFx : IDisposable
    {
        private static readonly float[] PitchVariations = { 0.985f, 1.015f, 0.972f, 1.028f, 1.000f };

        private readonly Dictionary<T3MechanicalSoundKind, AudioClip> clips = new Dictionary<T3MechanicalSoundKind, AudioClip>();
        private readonly AudioSource audioSource;
        private int pitchIndex;
        private bool disposed;

        internal bool HasAudioMixerGroup =>
            audioSource.IsNotNull() && audioSource.outputAudioMixerGroup.IsNotNull();

        internal T3PLLa38AudioFx(Transform parent)
        {
            if (parent == null)
                return;

            GameObject go = new GameObject("T3_MechanicalAudioFx");
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);

            audioSource = go.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.loop = false;
            audioSource.spatialBlend = 0f;
            audioSource.ignoreListenerPause = true;
            audioSource.volume = 1f;
            TryBindAudioMixer();

            int sr = T3PLLa38AudioFxMath.ClampSampleRate(AudioSettings.outputSampleRate);
            CreateAndCacheClip(T3MechanicalSoundKind.Toggle, sr);
            CreateAndCacheClip(T3MechanicalSoundKind.RotaryDetent, sr);
            CreateAndCacheClip(T3MechanicalSoundKind.MetalLatch, sr);
            CreateAndCacheClip(T3MechanicalSoundKind.BindingPost, sr);
            CreateAndCacheClip(T3MechanicalSoundKind.TubeBurnout, sr);
            CreateAndCacheClip(T3MechanicalSoundKind.TubeShatter, sr);
        }

        internal void PlayForControl(T3ControlKind kind)
        {
            Play(T3PLLa38AudioFxMath.ResolveSoundKind(kind));
        }

        internal void Play(T3MechanicalSoundKind kind)
        {
            if (disposed || !audioSource.IsNotNull() || kind == T3MechanicalSoundKind.None)
                return;

            TryBindAudioMixer();

            AudioClip clip;
            if (!clips.TryGetValue(kind, out clip) || !clip.IsNotNull())
                return;

            audioSource.pitch = PitchVariations[pitchIndex];
            pitchIndex = (pitchIndex + 1) % PitchVariations.Length;
            audioSource.PlayOneShot(clip, T3PLLa38AudioFxMath.GetPlaybackVolume(kind));
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            if (audioSource.IsNotNull())
            {
                audioSource.Stop();
                if (audioSource.gameObject.IsNotNull())
                    Object.Destroy(audioSource.gameObject);
            }

            foreach (AudioClip clip in clips.Values)
            {
                if (clip.IsNotNull())
                    Object.Destroy(clip);
            }
            clips.Clear();
        }

        private void TryBindAudioMixer()
        {
            if (audioSource.IsNull() || audioSource.outputAudioMixerGroup.IsNotNull())
                return;
            Globals globals = Globals.Instance;
            if (globals.IsNotNull() && globals.InteriorAudioMixerGroup.IsNotNull())
                audioSource.outputAudioMixerGroup = globals.InteriorAudioMixerGroup;
        }

        private void CreateAndCacheClip(T3MechanicalSoundKind kind, int sampleRate)
        {
            float[] samples = T3PLLa38AudioFxMath.BuildSamples(kind, sampleRate);
            if (samples.Length == 0)
                return;

            AudioClip clip = AudioClip.Create("T3_Mech_" + kind, samples.Length, 1, sampleRate, false);
            if (clip == null)
                return;

            clip.hideFlags = HideFlags.DontSave;
            clip.SetData(samples, 0);
            clips[kind] = clip;
        }
    }
}
