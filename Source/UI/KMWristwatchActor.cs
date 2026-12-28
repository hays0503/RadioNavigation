using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UBOAT.Game.Scene.Camera;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Owns the K.M. Geering wristwatch AssetBundle instance, live PUW 500 3-hand drive,
    /// dynamic radium lume emission on dial and hand infills, sleeve-pull SFX, walk-bob,
    /// native FPP body visibility swap, and temporary near-plane lease.
    /// </summary>
    internal sealed class KMWristwatchActor
    {
        private const string BundleName = "km_geering_watch";
        private const string EmissionKeyword = "_EMISSION";
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color RadiumLinearTint = new Color(0.66f, 0.84f, 0.45f, 1f);
        private const float MaxLinearEmission = 0.56f;
        private const float GlowFadeSpeed = 2.2f;
        private static readonly int DirectLightTintId = Shader.PropertyToID("_KMDirectLightTint");

        private const float DialTintFadeSpeed = 1.5f;

        private GameObject model;
        private KMWristwatchAnimationPlayer player;
        private KMWatchAnimStateMachine anim;
        private KMWatchCalibrationData calibration;
        private AnimationClip[] clips;
        private Transform[] nodes;
        private Renderer[] renderers;
        private Transform hourHandBone;
        private Transform minHandBone;
        private Transform secHandBone;
        private Vector3 hourHandAxis;
        private Vector3 minHandAxis;
        private Vector3 secHandAxis;
        private Quaternion hourAuthoredRot;
        private Quaternion minAuthoredRot;
        private Quaternion secAuthoredRot;
        private Quaternion viewPitchOffset;
        private Material dialMaterialInstance;
        private Material handsLumeMaterialInstance;
        private AudioSource sfxSource;
        private AudioSource tickSource;
        private AudioClip sleevePullClip;
        private AudioClip stowClip;
        private AudioClip tickLoopClip;

        private readonly CPlathWalkBob walkBob = new CPlathWalkBob();
        private readonly KMWatchInspectZoom inspectZoom = new KMWatchInspectZoom();
        private readonly KMWatchSharpFocus sharpFocus = new KMWatchSharpFocus();
        private SkinnedMeshRenderer nativeBody;
        private bool nativeBodyWasEnabled;
        private bool ownsNativeVisibility;
        private bool initialized;
        private int appliedLayer = -1;
        private float lastGlow = -1f;
        private float lastDialTint = -1f;
        private Camera leasedCamera;
        private float previousNear;
        private float leasedNear;

        internal static bool Installed
        {
            get { return File.Exists(ModPaths.Combine("KMWatch", BundleName)); }
        }

        internal bool NeedsUpdate
        {
            get { return initialized && model != null && anim != null && (anim.DesiredHeld || anim.IsVisible); }
        }

        internal bool IsHolding
        {
            get { return initialized && anim != null && anim.Phase == KMWatchAnimPhase.Holding; }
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
                lastDialTint = -1f;
                appliedLayer = -1;
                initialized = true;
            }
            anim.SetDesiredHeld(true);
            PlayOneShot(sleevePullClip, 0.58f);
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

        private void Create()
        {
            string bundlePath = ModPaths.Combine("KMWatch", BundleName);
            object bundle = AssetBundles.FindOrLoad(BundleName, bundlePath);
            if (bundle == null)
                throw new InvalidOperationException("KMWatch bundle failed to load: " + bundlePath);

            string[] assets = AssetBundles.AssetNames(bundle);
            if (assets.Length == 0)
                throw new InvalidOperationException("KMWatch asset inventory unavailable.");

            Func<string, UnityEngine.Object> load = suffix =>
            {
                string match = assets.FirstOrDefault(a => a.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase));
                return match != null ? AssetBundles.LoadAsset(bundle, match) : null;
            };

            GameObject prefab = load("KMWatch_Animated_UBOAT.prefab") as GameObject;
            TextAsset calibText = load("km_watch_calibration.json") as TextAsset;
            clips = new[]
            {
                load("KM_Watch_Draw.anim") as AnimationClip,
                load("KM_Watch_Hold.anim") as AnimationClip,
                load("KM_Watch_Stow.anim") as AnimationClip,
                load("KM_Watch_Inspect.anim") as AnimationClip
            };
            if (prefab == null || calibText == null || clips.Any(c => c == null))
                throw new InvalidOperationException("KMWatch bundle assets incomplete.");
            if (prefab.GetComponentsInChildren<MonoBehaviour>(true).Length != 0)
                throw new InvalidOperationException("KMWatch prefab is not script-free.");

            calibration = KMWatchCalibrationReader.Read(calibText.text);
            anim = new KMWatchAnimStateMachine(
                calibration.DrawDuration,
                calibration.HoldDuration,
                calibration.StowDuration);
            hourHandAxis = new Vector3(calibration.HourAxisX, calibration.HourAxisY, calibration.HourAxisZ);
            minHandAxis = new Vector3(calibration.MinuteAxisX, calibration.MinuteAxisY, calibration.MinuteAxisZ);
            secHandAxis = new Vector3(calibration.SecondAxisX, calibration.SecondAxisY, calibration.SecondAxisZ);
            hourAuthoredRot = new Quaternion(calibration.HourAuthRotX, calibration.HourAuthRotY, calibration.HourAuthRotZ, calibration.HourAuthRotW);
            minAuthoredRot = new Quaternion(calibration.MinuteAuthRotX, calibration.MinuteAuthRotY, calibration.MinuteAuthRotZ, calibration.MinuteAuthRotW);
            secAuthoredRot = new Quaternion(calibration.SecondAuthRotX, calibration.SecondAuthRotY, calibration.SecondAuthRotZ, calibration.SecondAuthRotW);
            viewPitchOffset = Quaternion.Euler(calibration.ViewPitchOffsetDeg, 0f, 0f);

            sleevePullClip = load("KMWatch_SleevePull.wav") as AudioClip;
            stowClip = load("KMWatch_Stow.wav") as AudioClip;
            tickLoopClip = load("KMWatch_TickLoop.wav") as AudioClip;

            InstantiateModel(prefab);
            Debug.Log("[RadioNav][KMWatch] bundle loaded, pitchOffset=" + calibration.ViewPitchOffsetDeg.ToString("F1"));
        }

        private void InstantiateModel(GameObject prefab)
        {
            model = UnityEngine.Object.Instantiate(prefab);
            model.name = "RadioNav_KMWristwatch_Animated";
            nodes = model.GetComponentsInChildren<Transform>(true);
            renderers = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].allowOcclusionWhenDynamic = false;
            }
            OcclusionExemptRenderers.Attach(model);

            hourHandBone = FindNode("watch.hand_hour");
            minHandBone = FindNode("watch.hand_minute");
            secHandBone = FindNode("watch.hand_second");
            if (hourHandBone == null || minHandBone == null || secHandBone == null)
                throw new InvalidOperationException("KMWatch hand bones missing on prefab.");

            CacheLumeMaterials();
            BuildAudioSources();
            player = model.AddComponent<KMWristwatchAnimationPlayer>();
        }

        private void CacheLumeMaterials()
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                    continue;
                if (r.name == "Watch_Dial")
                {
                    dialMaterialInstance = r.material;
                }
                else if (r.name == "Watch_Hand_Hour_Lume")
                {
                    handsLumeMaterialInstance = r.material;
                }
            }
            if (handsLumeMaterialInstance == null)
                return;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null && (r.name == "Watch_Hand_Minute_Lume" || r.name == "Watch_Hand_Second_Lume"))
                    r.sharedMaterial = handsLumeMaterialInstance;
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
            tickSource.volume = 0f;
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

        internal void Tick(Camera viewCamera, DateTime displayTime, float unscaledDt, bool isInsideBoat, double sunZenithDeg, int interiorLightSet, bool wantInspectZoom)
        {
            if (!initialized || anim == null || player == null)
                return;
            if (viewCamera == null)
                throw new InvalidOperationException("Actual FPP view camera unavailable.");

            float dt = unscaledDt > 0f ? unscaledDt : 0f;
            anim.Advance(dt);
            inspectZoom.Step(dt, wantInspectZoom && anim.Phase == KMWatchAnimPhase.Holding);
            player.Evaluate(anim.Phase, anim.ClipTime, inspectZoom.Blend);

            ApplyWatchHands(displayTime);
            AlignWithWalkBob(viewCamera, dt);
            UpdateEmission(isInsideBoat, sunZenithDeg, interiorLightSet, dt);
            UpdateDialTint(viewCamera, isInsideBoat, interiorLightSet, dt);

            bool visible = anim.IsVisible;
            ApplyViewLayer(viewCamera, isInsideBoat);
            SetRenderersVisible(visible);
            UpdateTickAudio(visible && Time.timeScale > 0f ? inspectZoom.TickVolume : 0f);
            sharpFocus.Tick(visible, dt);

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

        private void ApplyWatchHands(DateTime displayTime)
        {
            double hDeg;
            double mDeg;
            double sDeg;
            KMWristwatchClockMath.ComputeHandAnglesCw(displayTime, out hDeg, out mDeg, out sDeg);
            if (hourHandBone != null)
                hourHandBone.localRotation = hourAuthoredRot * Quaternion.AngleAxis((float)hDeg, hourHandAxis);
            if (minHandBone != null)
                minHandBone.localRotation = minAuthoredRot * Quaternion.AngleAxis((float)mDeg, minHandAxis);
            if (secHandBone != null)
                secHandBone.localRotation = secAuthoredRot * Quaternion.AngleAxis((float)sDeg, secHandAxis);
        }

        private void AlignWithWalkBob(Camera viewCamera, float dt)
        {
            float attenuation = anim.IsVisible ? inspectZoom.BobAttenuation : 0f;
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
            if (dialMaterialInstance == null && handsLumeMaterialInstance == null)
                return;
            float targetGlow = UJagdStopwatchState.ComputeNightGlowIntensity(isInsideBoat, sunZenithDeg, interiorLightSet);
            float glow = lastGlow < 0f ? targetGlow : Mathf.MoveTowards(lastGlow, targetGlow, GlowFadeSpeed * dt);
            if (lastGlow >= 0f && Mathf.Abs(glow - lastGlow) <= 0.0005f)
                return;
            lastGlow = glow;
            Color emission = glow > 0.001f ? (RadiumLinearTint * (glow * MaxLinearEmission)).gamma : Color.black;
            ApplyEmissionTo(dialMaterialInstance, emission);
            ApplyEmissionTo(handsLumeMaterialInstance, emission);
        }

        private void UpdateDialTint(Camera viewCamera, bool isInsideBoat, int interiorLightSet, float dt)
        {
            if (dialMaterialInstance == null)
                return;
            float target = KMWatchDialTint.Compute(isInsideBoat, interiorLightSet, DirectSunOnDial(viewCamera));
            float tint = lastDialTint < 0f ? target : Mathf.MoveTowards(lastDialTint, target, DialTintFadeSpeed * dt);
            if (Mathf.Approximately(tint, lastDialTint))
                return;
            lastDialTint = tint;
            dialMaterialInstance.SetFloat(DirectLightTintId, tint);
        }

        /// <summary>Sun intensity times the cosine of its angle to the dial; zero when the dial faces away.</summary>
        private float DirectSunOnDial(Camera viewCamera)
        {
            Light sun = RenderSettings.sun;
            if (sun == null || !sun.isActiveAndEnabled || hourHandBone == null)
                return 0f;
            // The rig is posed in the camera's local frame. The hands turn clockwise about this axis, so it points
            // out of the dial.
            Vector3 dialNormal = viewCamera.transform.rotation * (hourHandBone.rotation * hourHandAxis.normalized);
            return sun.intensity * Mathf.Max(0f, -Vector3.Dot(dialNormal, sun.transform.forward));
        }

        private static void ApplyEmissionTo(Material mat, Color emission)
        {
            if (mat == null)
                return;
            mat.EnableKeyword(EmissionKeyword);
            mat.SetColor(EmissionColorId, emission);
        }

        private void ApplyViewLayer(Camera viewCamera, bool inside)
        {
            int layer = LayerMask.NameToLayer(inside ? "Interior" : "Default");
            if (layer < 0 || (viewCamera.cullingMask & (1 << layer)) == 0)
                throw new InvalidOperationException("KMWatch actor layer missing from view camera.");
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
                bool show = visible && r.name != "FPP_Head";
                if (r.enabled != show)
                    r.enabled = show;
            }
        }

        private void UpdateTickAudio(float volume)
        {
            if (tickSource == null || tickLoopClip == null)
                return;
            bool shouldTick = volume > 0f;
            tickSource.volume = volume;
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
            player.MirrorNativeSkin(body.sharedMaterial);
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
            inspectZoom.Reset();
            StopTicking();
            RestoreNativeBody();
            ReleaseNearPlane();
            sharpFocus.Release();
            lastGlow = -1f;
            lastDialTint = -1f;
            if (anim != null)
                anim.ResetImmediate();
            if (player != null)
                player.DetachFromCamera();
            if (model != null)
                model.SetActive(false);
            initialized = false;
        }

        internal void Destroy()
        {
            sharpFocus.Destroy();
            Suspend();
            if (dialMaterialInstance != null)
                UnityEngine.Object.Destroy(dialMaterialInstance);
            if (handsLumeMaterialInstance != null)
                UnityEngine.Object.Destroy(handsLumeMaterialInstance);
            dialMaterialInstance = null;
            handsLumeMaterialInstance = null;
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
