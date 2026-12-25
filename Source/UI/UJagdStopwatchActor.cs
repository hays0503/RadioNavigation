using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UBOAT.Game.Scene.Camera;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Owns the U-Jagd-Stoppuhr AssetBundle instance, procedural hand rotation,
    /// dynamic ZnS night lume emission, mechanical SFX, walk-bob, native FPP body
    /// visibility, and temporary near-plane lease.
    /// </summary>
    internal sealed class UJagdStopwatchActor
    {
        private const string BundleName = "ujagd_stoppuhr";
        private const string EmissionKeyword = "_EMISSION";
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color DialAlbedoTint = new Color(0.76f, 0.74f, 0.70f, 1f);
        private static readonly Color ZnsLinearTint = new Color(0.78f, 1.00f, 0.52f, 1f);
        private const float MaxLinearEmission = 0.52f;
        private const float GlowFadeSpeed = 2.2f;

        private GameObject model;
        private UJagdAnimationPlayer player;
        private UJagdAnimStateMachine anim;
        private UJagdCalibrationData calibration;
        private AnimationClip[] clips;
        private Transform[] nodes;
        private Renderer[] renderers;
        private Transform mainHandBone;
        private Transform subHandBone;
        private Vector3 mainHandAxis;
        private Vector3 subHandAxis;
        private Quaternion mainAuthoredRot;
        private Quaternion subAuthoredRot;
        private Quaternion viewPitchOffset;
        private Material dialMaterialInstance;
        private AudioSource sfxSource;
        private AudioSource tickSource;
        private AudioClip drawClip;
        private AudioClip stowClip;
        private AudioClip clickClip;
        private AudioClip resetSnapClip;
        private AudioClip tickLoopClip;

        private readonly CPlathWalkBob walkBob = new CPlathWalkBob();
        private SkinnedMeshRenderer nativeBody;
        private Material boundNativeSkin;
        private bool nativeBodyWasEnabled;
        private bool ownsNativeVisibility;
        private bool initialized;
        private int appliedLayer = -1;
        private float lastGlow = -1f;
        private Camera leasedCamera;
        private float previousNear;
        private float leasedNear;

        internal static bool Installed
        {
            get { return File.Exists(ModPaths.Combine("UJagd", BundleName)); }
        }

        internal bool NeedsUpdate
        {
            get { return initialized && model != null && anim != null && (anim.DesiredHeld || anim.IsVisible); }
        }

        internal bool CanClick
        {
            get { return initialized && anim != null && anim.CanClick; }
        }

        internal void Take()
        {
            if (model == null)
                Create();
            if (!initialized)
            {
                model.SetActive(true);
                player.Initialize(clips[0], clips[1], clips[2], clips[3]);
                lastGlow = -1f;
                appliedLayer = -1;
                initialized = true;
            }
            anim.SetDesiredHeld(true);
            PlayOneShot(drawClip, 0.55f);
        }

        internal void Stow()
        {
            if (!initialized || anim == null)
                return;
            if (anim.DesiredHeld)
                PlayOneShot(stowClip, 0.50f);
            anim.SetDesiredHeld(false);
            StopTicking();
        }

        internal bool TriggerClick(bool isReset)
        {
            if (!initialized || anim == null || !anim.RequestClick())
                return false;
            PlayOneShot(isReset ? resetSnapClip : clickClip, 0.65f);
            return true;
        }

        private void Create()
        {
            string bundlePath = ModPaths.Combine("UJagd", BundleName);
            object bundle = AssetBundles.FindOrLoad(BundleName, bundlePath);
            if (bundle == null)
                throw new InvalidOperationException("U-Jagd bundle failed to load: " + bundlePath);

            string[] assets = AssetBundles.AssetNames(bundle);
            if (assets.Length == 0)
                throw new InvalidOperationException("U-Jagd asset inventory unavailable.");

            Func<string, UnityEngine.Object> load = suffix =>
            {
                string match = assets.FirstOrDefault(a => a.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase));
                return match != null ? AssetBundles.LoadAsset(bundle, match) : null;
            };

            GameObject prefab = load("UJagd_Animated_UBOAT.prefab") as GameObject;
            TextAsset calibText = load("ujagd_calibration.json") as TextAsset;
            clips = new[]
            {
                load("UJagd_Draw.anim") as AnimationClip,
                load("UJagd_Hold.anim") as AnimationClip,
                load("UJagd_CrownClick.anim") as AnimationClip,
                load("UJagd_Stow.anim") as AnimationClip
            };
            if (prefab == null || calibText == null || clips.Any(c => c == null))
                throw new InvalidOperationException("U-Jagd bundle assets incomplete.");
            if (prefab.GetComponentsInChildren<MonoBehaviour>(true).Length != 0)
                throw new InvalidOperationException("U-Jagd prefab is not script-free.");

            calibration = UJagdCalibrationReader.Read(calibText.text);
            anim = new UJagdAnimStateMachine(
                calibration.DrawDuration,
                calibration.HoldDuration,
                calibration.ClickDuration,
                calibration.StowDuration);
            mainHandAxis = new Vector3(calibration.MainAxisX, calibration.MainAxisY, calibration.MainAxisZ);
            subHandAxis = new Vector3(calibration.SubAxisX, calibration.SubAxisY, calibration.SubAxisZ);
            mainAuthoredRot = new Quaternion(calibration.MainAuthRotX, calibration.MainAuthRotY, calibration.MainAuthRotZ, calibration.MainAuthRotW);
            subAuthoredRot = new Quaternion(calibration.SubAuthRotX, calibration.SubAuthRotY, calibration.SubAuthRotZ, calibration.SubAuthRotW);
            viewPitchOffset = Quaternion.Euler(calibration.ViewPitchOffsetDeg, 0f, 0f);

            LoadAudioClips(load);
            InstantiateModel(prefab);
            Debug.Log("[RadioNav][UJagd] bundle loaded, pitchOffset=" + calibration.ViewPitchOffsetDeg.ToString("F1"));
        }

        private void LoadAudioClips(Func<string, UnityEngine.Object> load)
        {
            drawClip = load("UJagd_Draw.wav") as AudioClip;
            stowClip = load("UJagd_Stow.wav") as AudioClip;
            clickClip = load("UJagd_Click.wav") as AudioClip;
            resetSnapClip = load("UJagd_ResetSnap.wav") as AudioClip;
            tickLoopClip = load("UJagd_TickLoop.wav") as AudioClip;
        }

        private void InstantiateModel(GameObject prefab)
        {
            model = UnityEngine.Object.Instantiate(prefab);
            model.name = "RadioNav_UJagd_Animated";
            nodes = model.GetComponentsInChildren<Transform>(true);
            renderers = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].allowOcclusionWhenDynamic = false;
            }
            OcclusionExemptRenderers.Attach(model);

            mainHandBone = FindNode("stopwatch.hand_main");
            subHandBone = FindNode("stopwatch.hand_sub");
            if (mainHandBone == null || subHandBone == null)
                throw new InvalidOperationException("U-Jagd hand bones missing on prefab.");

            CacheDialMaterial();
            BuildAudioSources();
            player = model.AddComponent<UJagdAnimationPlayer>();
        }

        private void CacheDialMaterial()
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null && r.name == "Stopwatch_Dial")
                {
                    dialMaterialInstance = r.material;
                    dialMaterialInstance.SetColor(ColorId, DialAlbedoTint);
                    return;
                }
            }
        }

        private void BuildAudioSources()
        {
            sfxSource = model.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
            sfxSource.volume = 0.55f;

            tickSource = model.AddComponent<AudioSource>();
            tickSource.playOnAwake = false;
            tickSource.spatialBlend = 0f;
            tickSource.loop = true;
            tickSource.volume = 0.22f;
            tickSource.clip = tickLoopClip;
        }

        private Transform FindNode(string targetName)
        {
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i] != null && nodes[i].name == targetName)
                    return nodes[i];
            }
            return null;
        }

        internal void Tick(Camera viewCamera, UJagdStopwatchState state, float unscaledDt, bool isInsideBoat, double sunZenithDeg, int interiorLightSet)
        {
            if (!initialized || anim == null || player == null)
                return;
            if (viewCamera == null)
                throw new InvalidOperationException("Actual FPP view camera unavailable.");

            float dt = unscaledDt > 0f ? unscaledDt : 0f;
            anim.Advance(dt);
            player.Evaluate(anim.Phase, anim.ClipTime);

            ApplyWatchHands(state);
            AlignWithWalkBob(viewCamera, dt);
            UpdateEmission(isInsideBoat, sunZenithDeg, interiorLightSet, dt);

            bool visible = anim.IsVisible;
            ApplyViewLayer(viewCamera, isInsideBoat);
            SetRenderersVisible(visible);
            UpdateTickAudio(visible && state.IsRunning && Time.timeScale > 0f);

            if (visible)
            {
                AcquireNativeBody();
                LeaseNearPlane(viewCamera);
            }
            else
            {
                RestoreNativeBody();
                ReleaseNearPlane();
            }
        }

        private void ApplyWatchHands(UJagdStopwatchState state)
        {
            if (mainHandBone != null)
                mainHandBone.localRotation = mainAuthoredRot * Quaternion.AngleAxis((float)state.MainHandDegreesCw, mainHandAxis);
            if (subHandBone != null)
                subHandBone.localRotation = subAuthoredRot * Quaternion.AngleAxis((float)state.SubHandDegreesCw, subHandAxis);
        }

        private void AlignWithWalkBob(Camera viewCamera, float dt)
        {
            float attenuation = 0f;
            if (anim.IsVisible)
            {
                attenuation = anim.Phase == UJagdAnimPhase.Clicking ? 0.45f : 1f;
            }
            bool walking;
            bool running;
            CPlathFppMotionSampler.Sample(out walking, out running);
            float bobDt = Time.timeScale > 0f ? dt : 0f;
            CPlathWalkBobPose bob = walkBob.Step(bobDt, walking, running, attenuation);
            Vector3 bobPos = new Vector3(bob.OffsetX, bob.OffsetY, bob.OffsetZ);
            Quaternion bobRot = Quaternion.Euler(bob.PitchDeg, bob.YawDeg, bob.RollDeg);
            player.AlignToCamera(viewCamera.transform, viewPitchOffset * Quaternion.Inverse(bobRot), bobPos);
        }

        private void UpdateEmission(bool isInsideBoat, double sunZenithDeg, int interiorLightSet, float dt)
        {
            if (dialMaterialInstance == null)
                return;
            float targetGlow = UJagdStopwatchState.ComputeNightGlowIntensity(isInsideBoat, sunZenithDeg, interiorLightSet);
            float glow = lastGlow < 0f ? targetGlow : Mathf.MoveTowards(lastGlow, targetGlow, GlowFadeSpeed * dt);
            if (lastGlow >= 0f && Mathf.Abs(glow - lastGlow) <= 0.0005f)
                return;
            lastGlow = glow;
            dialMaterialInstance.EnableKeyword(EmissionKeyword);
            Color linearEmission = ZnsLinearTint * (glow * MaxLinearEmission);
            dialMaterialInstance.SetColor(EmissionColorId, glow > 0.001f ? linearEmission.gamma : Color.black);
        }

        private void ApplyViewLayer(Camera viewCamera, bool inside)
        {
            int layer = LayerMask.NameToLayer(inside ? "Interior" : "Default");
            if (layer < 0 || (viewCamera.cullingMask & (1 << layer)) == 0)
                throw new InvalidOperationException("U-Jagd actor layer missing from view camera.");
            if (layer == appliedLayer)
                return;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i] != null)
                    nodes[i].gameObject.layer = layer;
            }
            appliedLayer = layer;
        }

        private void SetRenderersVisible(bool visible)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                    continue;
                // Keep head mesh hidden in FPP so eye camera never clips inside face geometry.
                bool show = visible && r.name != "FPP_Head";
                if (r.enabled != show)
                    r.enabled = show;
            }
        }

        private void UpdateTickAudio(bool shouldTick)
        {
            if (tickSource == null || tickLoopClip == null)
                return;
            if (shouldTick && !tickSource.isPlaying)
                tickSource.Play();
            else if (!shouldTick && tickSource.isPlaying)
                tickSource.Stop();
        }

        private void StopTicking()
        {
            if (tickSource != null && tickSource.isPlaying)
                tickSource.Stop();
        }

        private void PlayOneShot(AudioClip clip, float volume)
        {
            if (sfxSource != null && clip != null)
                sfxSource.PlayOneShot(clip, volume);
        }

        private void AcquireNativeBody()
        {
            object main = MainCamera.Instance;
            object fpp = ReadMember(main, "FPPController");
            var body = ReadMember(fpp, "FPPBody") as SkinnedMeshRenderer;
            if (body == null)
                return;
            if (nativeBody != body)
            {
                RestoreNativeBody();
                nativeBody = body;
            }
            if (!ownsNativeVisibility)
            {
                nativeBodyWasEnabled = body.enabled;
                ownsNativeVisibility = true;
            }
            Material skin = body.sharedMaterial;
            if (skin != null && skin != boundNativeSkin)
            {
                player.BindNativeSkin(skin);
                boundNativeSkin = skin;
            }
            body.enabled = false;
        }

        private void RestoreNativeBody()
        {
            if (ownsNativeVisibility && nativeBody != null)
                nativeBody.enabled = nativeBodyWasEnabled;
            nativeBody = null;
            ownsNativeVisibility = false;
        }

        private void LeaseNearPlane(Camera viewCamera)
        {
            if (leasedCamera != viewCamera)
            {
                ReleaseNearPlane();
                leasedCamera = viewCamera;
                previousNear = viewCamera.nearClipPlane;
            }
            else if (!Mathf.Approximately(viewCamera.nearClipPlane, leasedNear))
            {
                previousNear = viewCamera.nearClipPlane;
            }
            leasedNear = Mathf.Min(previousNear, 0.01f);
            viewCamera.nearClipPlane = leasedNear;
        }

        private void ReleaseNearPlane()
        {
            if (leasedCamera != null && Mathf.Approximately(leasedCamera.nearClipPlane, leasedNear))
                leasedCamera.nearClipPlane = previousNear;
            leasedCamera = null;
        }

        internal void Suspend()
        {
            walkBob.Reset();
            StopTicking();
            RestoreNativeBody();
            ReleaseNearPlane();
            boundNativeSkin = null;
            lastGlow = -1f;
            if (anim != null)
                anim.ResetImmediate();
            if (model != null)
                model.SetActive(false);
            initialized = false;
        }

        internal void Destroy()
        {
            Suspend();
            if (dialMaterialInstance != null)
                UnityEngine.Object.Destroy(dialMaterialInstance);
            dialMaterialInstance = null;
            if (model != null)
                UnityEngine.Object.Destroy(model);
            model = null;
            player = null;
            anim = null;
            nodes = null;
            renderers = null;
            sfxSource = null;
            tickSource = null;
        }

        private static object ReadMember(object instance, string name)
        {
            if (instance == null)
                return null;
            MemberInfo member = TypeMemberCache.GetInstanceMember(instance.GetType(), name);
            if (member == null)
                return null;
            PropertyInfo prop = member as PropertyInfo;
            if (prop != null && prop.CanRead)
                return prop.GetValue(instance, null);
            FieldInfo field = member as FieldInfo;
            if (field != null)
                return field.GetValue(instance);
            return null;
        }
    }
}
