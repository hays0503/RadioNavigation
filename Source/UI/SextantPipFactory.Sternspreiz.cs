using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using PlayWay.Water;
using UBOAT.Game.Scene.Camera;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class SextantPipFactory
    {
        /// <summary>
        /// Ensures the opt-in Sternspreiz diagnostic before SextantPipPose
        /// writes this frame's culling masks. Safe per frame: setup is
        /// idempotent and the default preference remains OFF.
        /// </summary>
        internal void PrepareSternspreizPhase0(Camera viewCamera)
        {
            int mode = SternspreizPipProbeEffect.CurrentMode;
            if (mode == 0)
            {
                if (phase0Ready)
                {
                    UnregisterPhase0RenderTarget();
                    SetPhase0SourcesEnabled(false);
                    SetPhase0EffectsEnabled(false);
                }
                return;
            }

            if (!phase0Ready && !phase0SetupAttempted)
            {
                phase0SetupAttempted = true;
                TryCreateSternspreizPhase0(viewCamera);
            }

            if (phase0Ready)
            {
                // Modes 3/4 are actual-source diagnostics. Keep the disposable
                // fixture completely out of Main and both PIPs.
                SetPhase0SourcesEnabled(mode != SternspreizPipProbeEffect.StarSourceSuppressionMode
                    && mode != SternspreizPipProbeEffect.StarRedrawMode);
                SetPhase0EffectsEnabled(true);
                MeshFilter liveStarsFilter = FindStarsMeshFilter();
                if (liveStarsFilter != phase0StarsMeshFilter)
                {
                    phase0StarsMeshFilter = liveStarsFilter;
                    ConfigurePhase0Effect(leftPhase0Effect, false);
                    ConfigurePhase0Effect(rightPhase0Effect, true);
                }
                SetPhase0RenderTarget(mode);
                UpdateSternspreizPhase0Pose(viewCamera);
            }
        }

        /// <summary>
        /// Per-frame driver of the Sternspreiz lens (production feature):
        /// attaches the streak effect to the ALIDADE PIP only (RightCamera is
        /// the one pitched by the arc) because the glass sits in the index
        /// (star) beam: the real instrument stretches the reflected star and
        /// leaves the direct horizon view untouched. Safe per frame; the
        /// preference gate keeps it OFF by default.
        /// </summary>
        internal void PrepareLens()
        {
            if (!SternspreizLensEffect.Enabled)
            {
                SuspendLens();
                lensSetupFailed = false;
                return;
            }

            if (lensSetupFailed)
                return;

            if (rightLensEffect == null)
                rightLensEffect = EnsureAndConfigureLens(RightCamera, true);
            if (rightLensEffect == null)
            {
                lensSetupFailed = true;
                if (WarnOnce.ShouldLog("SextantPipFactory.LensSetup"))
                    Debug.LogWarning(LogPrefix + " lens effect setup failed; the lens stays off until the preference is toggled");
                return;
            }
            SetLensEffectsEnabled(true);
        }

        private Component EnsureAndConfigureLens(Camera camera, bool isRightEye)
        {
            Component component = EnsureLensEffect(camera);
            if (component == null)
                return null;
            if (!ConfigureLensEffect(component, isRightEye))
                return null;
            return component;
        }

        private static Component EnsureLensEffect(Camera camera)
        {
            if (camera == null)
                return null;
            MonoBehaviour[] behaviours = camera.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || behaviour.GetType().Name != SternspreizLensEffect.ComponentName)
                    continue;
                return behaviour;
            }
            return camera.gameObject.AddComponent<SternspreizLensEffect>();
        }

        private static bool ConfigureLensEffect(Component component, bool isRightEye)
        {
            if (component == null)
                return false;
            SternspreizLensEffect typed = component as SternspreizLensEffect;
            if (typed != null)
                return typed.ConfigureLens(isRightEye);

            // A second loaded copy of the mod sees the first copy's component
            // only by type name; configure it through reflection.
            MethodInfo configure = component.GetType().GetMethod("ConfigureLens",
                BindingFlags.Public | BindingFlags.Instance);
            if (configure == null)
                return false;
            object result = configure.Invoke(component, new object[] { isRightEye });
            return result is bool && (bool)result;
        }

        internal void SuspendLens()
        {
            SetLensEffectsEnabled(false);
            SternspreizLensEffect typed = rightLensEffect as SternspreizLensEffect;
            if (typed != null)
                typed.NotifySuspended();
        }

        private void SetLensEffectsEnabled(bool enabled)
        {
            // Only the alidade (right) PIP carries the glass; the direct
            // horizon half stays untouched, exactly like the real instrument.
            SetPhase0EffectEnabled(rightLensEffect, enabled);
        }

        private void DestroyLens()
        {
            SuspendLens();
            RemoveLensEffect(RightCamera);
            rightLensEffect = null;
            lensSetupFailed = false;
        }

        private static void RemoveLensEffect(Camera camera)
        {
            if (camera == null)
                return;
            MonoBehaviour[] behaviours = camera.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || behaviour.GetType().Name != SternspreizLensEffect.ComponentName)
                    continue;
                behaviour.enabled = false;
                UnityEngine.Object.Destroy(behaviour);
            }
        }

        private void TryCreateSternspreizPhase0(Camera viewCamera)
        {
            if (viewCamera == null || LeftCamera == null || RightCamera == null)
            {
                FailSternspreizPhase0("view-or-pip-camera-missing");
                return;
            }

            if (!ResolvePhase0Fixture(viewCamera))
                return;
            AttachPhase0Effects();
        }

        private bool ResolvePhase0Fixture(Camera viewCamera)
        {
            GameObject existingRoot = GameObject.Find(Phase0RootName);
            GameObject existingSource = GameObject.Find(Phase0SourceName);
            GameObject existingOccluder = GameObject.Find(Phase0OccluderName);
            if (existingRoot != null || existingSource != null || existingOccluder != null)
            {
                if (existingRoot == null || existingSource == null || existingOccluder == null)
                {
                    FailSternspreizPhase0("partial-existing-fixture");
                    return false;
                }
                phase0Root = existingRoot;
                phase0Source = existingSource;
                phase0Occluder = existingOccluder;
                if (!ReadExistingPhase0Fixture() || !CanRoutePhase0Fixture(viewCamera))
                    return false;
                ownsPhase0Fixture = false;
                return true;
            }

            phase0Layer = Phase0FixtureLayer;
            phase0OccluderLayer = Phase0FixtureLayer;
            if (!CanRoutePhase0Fixture(viewCamera))
                return false;
            if (!CreateSternspreizPhase0Fixture(phase0Layer, phase0OccluderLayer))
            {
                DestroySternspreizPhase0Fixture();
                return false;
            }
            ownsPhase0Fixture = true;
            return true;
        }

        private bool ReadExistingPhase0Fixture()
        {
            MeshFilter sourceFilter = phase0Source.GetComponent<MeshFilter>();
            MeshFilter occluderFilter = phase0Occluder.GetComponent<MeshFilter>();
            MeshRenderer sourceRenderer = phase0Source.GetComponent<MeshRenderer>();
            MeshRenderer occluderRenderer = phase0Occluder.GetComponent<MeshRenderer>();
            if (phase0Source.layer != Phase0FixtureLayer
                || phase0Occluder.layer != Phase0FixtureLayer)
                return FailPhase0Fixture("existing-fixture-not-on-default-layer");
            if (sourceFilter == null || occluderFilter == null
                || sourceFilter.sharedMesh == null || sourceFilter.sharedMesh != occluderFilter.sharedMesh)
                return FailPhase0Fixture("existing-fixture-mesh-mismatch");
            if (sourceRenderer == null || occluderRenderer == null)
                return FailPhase0Fixture("existing-fixture-renderer-missing");
            phase0Mesh = sourceFilter.sharedMesh;
            phase0Layer = phase0Source.layer;
            phase0OccluderLayer = phase0Occluder.layer;
            phase0SourceMaterial = sourceRenderer.sharedMaterial;
            phase0OccluderMaterial = occluderRenderer.sharedMaterial;
            return true;
        }

        private bool CanRoutePhase0Fixture(Camera viewCamera)
        {
            int bit = 1 << Phase0FixtureLayer;
            if (viewCamera == null || (viewCamera.cullingMask & bit) == 0
                || LeftCamera == null || (LeftCamera.cullingMask & bit) == 0
                || RightCamera == null || (RightCamera.cullingMask & bit) == 0)
            {
                FailSternspreizPhase0("default-layer-not-included-by-main-and-both-pips");
                return false;
            }
            if (!PassesContainLayer(leftData, bit) || !PassesContainLayer(rightData, bit))
            {
                FailSternspreizPhase0("default-layer-not-included-by-both-pip-passes");
                return false;
            }
            return true;
        }

        private bool FailPhase0Fixture(string reason)
        {
            FailSternspreizPhase0(reason);
            return false;
        }

        private void AttachPhase0Effects()
        {
            phase0StarsMeshFilter = FindStarsMeshFilter();
            leftPhase0Effect = EnsurePhase0Effect(LeftCamera);
            rightPhase0Effect = EnsurePhase0Effect(RightCamera);
            bool leftConfigured = ConfigurePhase0Effect(leftPhase0Effect, false);
            bool rightConfigured = ConfigurePhase0Effect(rightPhase0Effect, true);
            Renderer sourceRenderer = phase0Source != null
                ? phase0Source.GetComponent<Renderer>() : null;
            bool leftRegistered = leftConfigured
                && SternspreizPipRenderScopePatch.Register(LeftCamera, sourceRenderer);
            bool rightRegistered = rightConfigured
                && SternspreizPipRenderScopePatch.Register(RightCamera, sourceRenderer);
            if (leftPhase0Effect == null || rightPhase0Effect == null
                || !leftConfigured || !rightConfigured || !leftRegistered || !rightRegistered)
            {
                FailSternspreizPhase0("pip-effect-or-render-scope-registration-failed");
                SternspreizPipRenderScopePatch.Unregister(LeftCamera, sourceRenderer);
                SternspreizPipRenderScopePatch.Unregister(RightCamera, sourceRenderer);
                RemovePhase0Effect(LeftCamera);
                RemovePhase0Effect(RightCamera);
                if (ownsPhase0Fixture)
                    DestroySternspreizPhase0Fixture();
                phase0Source = null;
                phase0Occluder = null;
                phase0Root = null;
                phase0Mesh = null;
                phase0SourceMaterial = null;
                phase0OccluderMaterial = null;
                phase0Layer = -1;
                phase0OccluderLayer = -1;
                ownsPhase0Fixture = false;
                return;
            }

            phase0Ready = true;
            phase0RegisteredRenderer = sourceRenderer;
            phase0Error = null;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} PROBE READY layer={1} bit=0x{2:X8} mesh={3} starsFilter={4} effects=1/1 mode={5} renderScope={6}",
                LogPrefix, phase0Layer, 1 << phase0Layer,
                phase0Mesh != null ? phase0Mesh.GetInstanceID() : 0,
                phase0StarsMeshFilter != null,
                SternspreizPipProbeEffect.CurrentMode,
                SternspreizPipRenderScopePatch.IsAvailable));
        }

        private static bool PassesContainLayer(
            UBOAT.Game.Scene.Rendering.AdditionalCameraData data, int bit)
        {
            if (data == null || !(data.Passes is Array passes) || passes.Length == 0)
                return false;
            for (int i = 0; i < passes.Length; i++)
            {
                object pass = passes.GetValue(i);
                if (pass == null)
                    return false;
                MemberInfo member = TypeMemberCache.GetInstanceMember(pass.GetType(), "CullingMask");
                PropertyInfo property = member as PropertyInfo;
                FieldInfo field = member as FieldInfo;
                object value = null;
                if (property != null)
                    value = property.GetValue(pass, null);
                else if (field != null)
                    value = field.GetValue(pass);
                if (!(value is int mask) || (mask & bit) != bit)
                    return false;
            }
            return true;
        }

        private bool CreateSternspreizPhase0Fixture(int sourceLayer, int occluderLayer)
        {
            Shader shader = SternspreizPipProbeEffect.ResolveProbeShader();
            if (shader == null)
            {
                FailSternspreizPhase0("no-compatible-built-in-color-shader");
                return false;
            }

            phase0Root = new GameObject(Phase0RootName);
            phase0Root.hideFlags = HideFlags.DontSave;
            phase0Mesh = CreatePhase0SentinelMesh();
            phase0SourceMaterial = CreatePhase0Material(shader,
                "RadioNavSternspreizPhase0_Source", new Color(1f, 0.35f, 0f, 1f));
            phase0OccluderMaterial = CreatePhase0Material(shader,
                "RadioNavSternspreizPhase0_Occluder", new Color(1f, 0.9f, 0f, 1f));
            if (phase0Mesh == null || phase0SourceMaterial == null || phase0OccluderMaterial == null)
            {
                FailSternspreizPhase0("sentinel-mesh-or-material-create-failed");
                return false;
            }

            phase0Source = CreatePhase0Marker(Phase0SourceName, sourceLayer,
                phase0Mesh, phase0SourceMaterial, phase0Root.transform);
            phase0Occluder = CreatePhase0Marker(Phase0OccluderName, occluderLayer,
                phase0Mesh, phase0OccluderMaterial, phase0Root.transform);
            if (phase0Source == null || phase0Occluder == null)
            {
                FailSternspreizPhase0("sentinel-gameobject-create-failed");
                return false;
            }
            ownsPhase0Fixture = true;
            return true;
        }

        private static Mesh CreatePhase0SentinelMesh()
        {
            Mesh mesh = new Mesh();
            mesh.name = "RadioNavSternspreizPhase0SharedMesh";
            mesh.hideFlags = HideFlags.DontSave;
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            // Both windings make the test quad visible from either side.
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 1, 2, 0, 2, 3, 0 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material CreatePhase0Material(Shader shader, string name, Color color)
        {
            Material material = new Material(shader);
            material.name = name;
            material.hideFlags = HideFlags.DontSave;
            material.color = color;
            return material;
        }

        private static GameObject CreatePhase0Marker(string name, int layer,
            Mesh mesh, Material material, Transform parent)
        {
            GameObject marker = new GameObject(name);
            marker.hideFlags = HideFlags.DontSave;
            marker.layer = layer;
            MeshFilter filter = marker.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = marker.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            marker.transform.SetParent(parent, true);
            return marker;
        }

        private Component EnsurePhase0Effect(Camera camera)
        {
            if (camera == null)
                return null;
            MonoBehaviour[] behaviours = camera.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || behaviour.GetType().Name != SternspreizPipProbeEffect.ComponentName)
                    continue;
                return behaviour;
            }
            return camera.gameObject.AddComponent<SternspreizPipProbeEffect>();
        }

        private bool ConfigurePhase0Effect(Component component, bool isRightEye)
        {
            if (component == null || phase0Source == null || phase0Mesh == null)
                return false;
            SternspreizPipProbeEffect typed = component as SternspreizPipProbeEffect;
            if (typed != null)
                return typed.ConfigureProbe(phase0Source.transform,
                    phase0Occluder.transform, phase0Mesh, phase0StarsMeshFilter, isRightEye);

            // A second loaded copy of this mod can see the first copy's
            // component only by type name. Configure that existing instance
            // rather than adding a second callback to the same PIP camera.
            MethodInfo configure = component.GetType().GetMethod("ConfigureProbe",
                BindingFlags.Public | BindingFlags.Instance);
            if (configure == null)
                return false;
            object result = configure.Invoke(component, new object[]
            {
                phase0Source.transform, phase0Occluder.transform, phase0Mesh,
                phase0StarsMeshFilter, isRightEye
            });
            return result is bool && (bool)result;
        }

        private static MeshFilter FindStarsMeshFilter()
        {
            GameObject root = GameObject.Find("StarSkyRoot");
            return root != null ? root.GetComponent<MeshFilter>() : null;
        }

        private static Renderer FindStarsMeshRenderer()
        {
            MeshFilter filter = FindStarsMeshFilter();
            return filter != null ? filter.GetComponent<MeshRenderer>() : null;
        }

        private bool SetPhase0RenderTarget(int mode)
        {
            Renderer target = null;
            if (mode == SternspreizPipProbeEffect.StarSourceSuppressionMode
                || mode == SternspreizPipProbeEffect.StarRedrawMode)
                target = FindStarsMeshRenderer();
            else if (phase0Source != null)
                target = phase0Source.GetComponent<Renderer>();

            if (target == phase0RegisteredRenderer)
                return target != null;

            UnregisterPhase0RenderTarget();
            if (target == null)
            {
                FailSternspreizPhase0(mode == SternspreizPipProbeEffect.StarSourceSuppressionMode
                    || mode == SternspreizPipProbeEffect.StarRedrawMode
                    ? "StarSkyRoot-MeshRenderer-not-found"
                    : "fixture-source-renderer-not-found");
                return false;
            }

            bool leftRegistered = SternspreizPipRenderScopePatch.Register(LeftCamera, target);
            bool rightRegistered = SternspreizPipRenderScopePatch.Register(RightCamera, target);
            if (!leftRegistered || !rightRegistered)
            {
                SternspreizPipRenderScopePatch.Unregister(LeftCamera, target);
                SternspreizPipRenderScopePatch.Unregister(RightCamera, target);
                FailSternspreizPhase0("source-render-scope-registration-failed");
                return false;
            }

            phase0RegisteredRenderer = target;
            phase0Error = null;
            return true;
        }

        private void UnregisterPhase0RenderTarget()
        {
            if (phase0RegisteredRenderer == null)
                return;
            SternspreizPipRenderScopePatch.Unregister(LeftCamera, phase0RegisteredRenderer);
            SternspreizPipRenderScopePatch.Unregister(RightCamera, phase0RegisteredRenderer);
            phase0RegisteredRenderer = null;
        }

        private void UpdateSternspreizPhase0Pose(Camera viewCamera)
        {
            if (!phase0Ready || viewCamera == null)
                return;
            phase0ViewMask = viewCamera.cullingMask;
            UpdatePhase0Marker(phase0Source, viewCamera, 25f, 0.22f);
            UpdatePhase0Marker(phase0Occluder, viewCamera, 5f, -0.22f);
        }

        private static void UpdatePhase0Marker(GameObject marker, Camera camera,
            float requestedDistance, float viewportY)
        {
            if (marker == null || camera == null)
                return;
            float distance = Mathf.Max(requestedDistance, camera.nearClipPlane * 8f);
            float halfHeight = distance * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float size = Mathf.Max(0.01f, halfHeight * 2f * 0.035f);
            marker.transform.position = camera.transform.TransformPoint(
                new Vector3(0f, viewportY * halfHeight, distance));
            marker.transform.rotation = camera.transform.rotation;
            marker.transform.localScale = Vector3.one * size;
        }

        private void SetPhase0SourcesEnabled(bool enabled)
        {
            if (phase0Source != null)
            {
                MeshRenderer renderer = phase0Source.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.enabled = enabled;
            }
            if (phase0Occluder != null)
            {
                MeshRenderer renderer = phase0Occluder.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.enabled = enabled;
            }
        }

        internal void SuspendSternspreizPhase0()
        {
            if (!phase0Ready)
                return;
            // Unregister first: Unregister restores a renderer if a render
            // scope was active, then fixture teardown may safely leave it off.
            UnregisterPhase0RenderTarget();
            SetPhase0SourcesEnabled(false);
            SetPhase0EffectsEnabled(false);
        }

        private void SetPhase0EffectsEnabled(bool enabled)
        {
            SetPhase0EffectEnabled(leftPhase0Effect, enabled);
            SetPhase0EffectEnabled(rightPhase0Effect, enabled);
        }

        private static void SetPhase0EffectEnabled(Component component, bool enabled)
        {
            MonoBehaviour behaviour = component as MonoBehaviour;
            if (behaviour != null)
                behaviour.enabled = enabled;
        }

        private void FailSternspreizPhase0(string reason)
        {
            phase0Error = reason;
            Debug.LogWarning(LogPrefix + " PROBE BLOCKED: " + reason);
        }

        private static void RemovePhase0Effect(Camera camera)
        {
            if (camera == null)
                return;
            MonoBehaviour[] behaviours = camera.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || behaviour.GetType().Name != SternspreizPipProbeEffect.ComponentName)
                    continue;
                behaviour.enabled = false;
                UnityEngine.Object.Destroy(behaviour);
            }
        }

        private void DestroySternspreizPhase0()
        {
            UnregisterPhase0RenderTarget();
            RemovePhase0Effect(LeftCamera);
            RemovePhase0Effect(RightCamera);
            if (ownsPhase0Fixture)
                DestroySternspreizPhase0Fixture();
            phase0Source = null;
            phase0Occluder = null;
            phase0Root = null;
            phase0Mesh = null;
            phase0SourceMaterial = null;
            phase0OccluderMaterial = null;
            phase0StarsMeshFilter = null;
            phase0RegisteredRenderer = null;
            leftPhase0Effect = null;
            rightPhase0Effect = null;
            phase0Layer = -1;
            phase0OccluderLayer = -1;
            phase0Ready = false;
            phase0SetupAttempted = false;
            ownsPhase0Fixture = false;
        }

        private void DestroySternspreizPhase0Fixture()
        {
            if (phase0Source != null)
            {
                MeshRenderer renderer = phase0Source.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.enabled = false;
                UnityEngine.Object.Destroy(phase0Source);
            }
            if (phase0Occluder != null)
            {
                MeshRenderer renderer = phase0Occluder.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.enabled = false;
                UnityEngine.Object.Destroy(phase0Occluder);
            }
            if (phase0Mesh != null)
                UnityEngine.Object.Destroy(phase0Mesh);
            if (phase0SourceMaterial != null)
                UnityEngine.Object.Destroy(phase0SourceMaterial);
            if (phase0OccluderMaterial != null)
                UnityEngine.Object.Destroy(phase0OccluderMaterial);
            if (phase0Root != null)
                UnityEngine.Object.Destroy(phase0Root);
        }

        internal string SternspreizPhase0Snapshot()
        {
            string left = SnapshotPhase0Effect(leftPhase0Effect);
            string right = SnapshotPhase0Effect(rightPhase0Effect);
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"requested\":{0},\"mode\":{1},\"ready\":{2},\"layer\":{3},"
                + "\"layerBit\":{4},\"occluderLayer\":{5},\"occluderBit\":{6},"
                + "\"viewMask\":{7},\"leftMask\":{8},\"rightMask\":{9},"
                + "\"sourceId\":{10},\"occluderId\":{11},\"meshId\":{12},"
                + "\"effectCountLeft\":{13},\"effectCountRight\":{14},"
                + "\"sourceScopeLeft\":{15},\"sourceScopeRight\":{16},"
                + "\"lens\":{17},"
                + "\"effects\":{{\"left\":{18},\"right\":{19}}},\"error\":\"{20}\"}}",
                SternspreizPipProbeEffect.CurrentMode == 0 ? "false" : "true",
                SternspreizPipProbeEffect.CurrentMode, phase0Ready ? "true" : "false",
                phase0Layer, phase0Layer >= 0 ? 1 << phase0Layer : 0,
                phase0OccluderLayer,
                phase0OccluderLayer >= 0 ? 1 << phase0OccluderLayer : 0,
                phase0ViewMask,
                LeftCamera != null ? LeftCamera.cullingMask : 0,
                RightCamera != null ? RightCamera.cullingMask : 0,
                phase0Source != null ? phase0Source.GetInstanceID() : 0,
                phase0Occluder != null ? phase0Occluder.GetInstanceID() : 0,
                phase0Mesh != null ? phase0Mesh.GetInstanceID() : 0,
                CountPhase0Effects(LeftCamera), CountPhase0Effects(RightCamera),
                SternspreizPipRenderScopePatch.SnapshotJson(LeftCamera),
                SternspreizPipRenderScopePatch.SnapshotJson(RightCamera),
                SnapshotLens(rightLensEffect),
                left, right, RadioNavProbeJson.Escape(phase0Error ?? string.Empty));
        }

        /// <summary>Lens telemetry: "null" when the effect is absent, so the
        /// snapshot stays valid while the lens preference is off.</summary>
        private static string SnapshotLens(Component component)
        {
            if (component == null)
                return "null";
            SternspreizLensEffect typed = component as SternspreizLensEffect;
            if (typed != null)
                return typed.SnapshotJson();

            MethodInfo snapshot = component.GetType().GetMethod("SnapshotJson",
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (snapshot == null)
                return "null";
            object result = snapshot.Invoke(component, null);
            return result as string ?? "null";
        }

        private static int CountPhase0Effects(Camera camera)
        {
            if (camera == null)
                return 0;
            int count = 0;
            MonoBehaviour[] behaviours = camera.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] != null
                    && behaviours[i].GetType().Name == SternspreizPipProbeEffect.ComponentName)
                    count++;
            }
            return count;
        }

        private static string SnapshotPhase0Effect(Component component)
        {
            if (component == null)
                return "null";
            SternspreizPipProbeEffect typed = component as SternspreizPipProbeEffect;
            if (typed != null)
                return typed.SnapshotJson();
            MethodInfo snapshot = component.GetType().GetMethod("SnapshotJson",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (snapshot == null)
                return "null";
            object result = snapshot.Invoke(component, null);
            return result as string ?? "null";
        }
    }
}
