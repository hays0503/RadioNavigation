using UBOAT.Game.Scene.Camera;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Keeps the raised wristwatch out of the game's depth of field. FPPCameraController focuses on whatever a ray
    /// from the screen centre hits; the arm has no collider, so the focus lands on the wall behind it and the watch
    /// (a few centimetres from the lens) turns into a blur. Turning depth of field off in the settings only raises
    /// the f-number to 32, which is not enough at this distance. While the arm is up, this volume shortens the focal
    /// length so far that nothing is blurred; no other setting and no game profile is touched.
    /// </summary>
    internal sealed class KMWatchSharpFocus
    {
        // The game's "Quality Settings" volume has priority 1024.
        private const float Priority = 2048f;
        private const float SharpFocalLengthMm = 1f;
        private const float FadeInSpeed = 5f;

        private GameObject volumeGo;
        private PostProcessVolume volume;
        private PostProcessProfile profile;
        private DepthOfField depthOfField;

        internal void Tick(bool visible, float dt)
        {
            if (!visible)
            {
                Release();
                return;
            }
            if (volumeGo == null && !Create())
                return;
            volume.weight = volumeGo.activeSelf ? Mathf.MoveTowards(volume.weight, 1f, dt * FadeInSpeed) : 0f;
            volumeGo.SetActive(true);
        }

        internal void Release()
        {
            if (volumeGo != null)
                volumeGo.SetActive(false);
        }

        internal void Destroy()
        {
            if (volumeGo != null)
                Object.Destroy(volumeGo);
            // Neither ScriptableObject is owned by the GameObject.
            if (depthOfField != null)
                Object.Destroy(depthOfField);
            if (profile != null)
                Object.Destroy(profile);
            volumeGo = null;
            volume = null;
            profile = null;
            depthOfField = null;
        }

        private bool Create()
        {
            Destroy();
            MainCamera main = MainCamera.Instance;
            PostProcessLayer postLayer = main != null ? main.GetComponent<PostProcessLayer>() : null;
            int mask = postLayer != null ? postLayer.volumeLayer.value : 0;
            if (mask == 0)
            {
                if (WarnOnce.ShouldLog("KMWatchSharpFocus.NoPostLayer"))
                    Debug.LogWarning("[RadioNav][KMWatch] main camera has no post-process volumes; watch focus unchanged");
                return false;
            }
            int layer = 0;
            while ((mask & (1 << layer)) == 0)
                layer++;

            profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "RadioNavKMWatchSharpFocus";
            depthOfField = profile.AddSettings<DepthOfField>();
            // AddSettings enables ALL overrides; only the focal length belongs to us.
            depthOfField.SetAllOverridesTo(false);
            depthOfField.focalLength.Override(SharpFocalLengthMm);

            volumeGo = new GameObject("RadioNav_KMWatchSharpFocus");
            volumeGo.SetActive(false);
            volumeGo.layer = layer;
            volume = volumeGo.AddComponent<PostProcessVolume>();
            volume.isGlobal = true;
            volume.priority = Priority;
            volume.weight = 0f;
            volume.sharedProfile = profile;
            return true;
        }
    }
}
