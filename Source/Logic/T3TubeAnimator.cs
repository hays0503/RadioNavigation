using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Drives runtime 3D animations for the 6 radio tubes behind Door_Tubes:
    /// - Shatter: electric arc flash, recoil shudder, 3D tumbling glass shards bouncing off the shelf/door, smoke wisp
    /// - Burnout: white-amber filament surge flash followed by progressive milky getter fogging
    /// - Swap: unseat wiggle, pull-out of old tube, brief empty ceramic socket, insert &amp; click of new tube, filament warmup
    /// All shard/smoke meshes and materials are pre-pooled at Initialize() for zero Update allocations.
    /// </summary>
    internal sealed class T3TubeAnimator
    {
        private const int TubeCount = 6;
        private const int ShardPoolCount = 24;
        private const int ShardsPerBurst = 14;
        private const int InteriorLayer = 23;

        private enum SlotAnimKind
        {
            None = 0,
            Shatter = 1,
            Burnout = 2,
            Swap = 3
        }

        private struct SlotAnimState
        {
            public SlotAnimKind Kind;
            public float ElapsedSec;
            public bool WasPowered;
            public T3TubeCondition OldCondition;
            public bool SeatClickFired;
            public float PostSwapWarmupSec;
        }

        private readonly SlotAnimState[] slotAnims = new SlotAnimState[TubeCount];
        private readonly T3ShardState[] shards = new T3ShardState[ShardPoolCount];
        private readonly Transform[] shardTransforms = new Transform[ShardPoolCount];
        private readonly Renderer[] shardRenderers = new Renderer[ShardPoolCount];
        private readonly Transform[] smokeTransforms = new Transform[TubeCount];
        private readonly Renderer[] smokeRenderers = new Renderer[TubeCount];
        private readonly Material[] smokeMaterials = new Material[TubeCount];
        private Light arcFlashLight;
        private int nextShardCursor;
        private int burstCounter;
        private bool initialized;

        internal void Initialize(
            Transform chassisRoot,
            Material glassTemplate,
            List<Mesh> ownedMeshes,
            List<Material> ownedMaterials)
        {
            if (chassisRoot == null)
                return;

            for (int i = 0; i < TubeCount; i++)
                slotAnims[i].PostSwapWarmupSec = -1f;

            Transform fxRoot = new GameObject("T3_TubeAnimFX").transform;
            fxRoot.gameObject.layer = InteriorLayer;
            fxRoot.SetParent(chassisRoot, false);
            fxRoot.localPosition = Vector3.zero;
            fxRoot.localRotation = Quaternion.identity;

            BuildShardPool(fxRoot, glassTemplate, ownedMeshes, ownedMaterials);
            BuildSmokePool(fxRoot, glassTemplate, ownedMeshes, ownedMaterials);
            BuildArcFlashLight(fxRoot);
            initialized = true;
        }

        internal bool IsSwapping(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < TubeCount && slotAnims[slotIndex].Kind == SlotAnimKind.Swap;
        }

        internal void TriggerShatter(int slotIndex, bool wasPowered)
        {
            if (!initialized || slotIndex < 0 || slotIndex >= TubeCount)
                return;

            slotAnims[slotIndex] = new SlotAnimState
            {
                Kind = SlotAnimKind.Shatter,
                ElapsedSec = 0f,
                WasPowered = wasPowered,
                PostSwapWarmupSec = -1f
            };
            SpawnShardBurst(slotIndex);
        }

        internal void TriggerBurnout(int slotIndex, bool wasPowered)
        {
            if (!initialized || slotIndex < 0 || slotIndex >= TubeCount)
                return;

            slotAnims[slotIndex] = new SlotAnimState
            {
                Kind = SlotAnimKind.Burnout,
                ElapsedSec = 0f,
                WasPowered = wasPowered,
                PostSwapWarmupSec = -1f
            };
        }

        internal void TriggerSwap(int slotIndex, T3TubeCondition oldCondition)
        {
            if (!initialized || slotIndex < 0 || slotIndex >= TubeCount)
                return;

            slotAnims[slotIndex] = new SlotAnimState
            {
                Kind = SlotAnimKind.Swap,
                ElapsedSec = 0f,
                OldCondition = oldCondition,
                SeatClickFired = false,
                PostSwapWarmupSec = -1f
            };
        }

        internal void ResetAll(T3TubeSlotVisual[] slots)
        {
            for (int i = 0; i < TubeCount; i++)
            {
                slotAnims[i] = new SlotAnimState { PostSwapWarmupSec = -1f };
                if (smokeRenderers[i] != null)
                    smokeRenderers[i].enabled = false;
                if (slots != null && i < slots.Length && slots[i]?.SlotRoot != null)
                {
                    slots[i].SlotRoot.localPosition = slots[i].RestLocalPosition;
                    slots[i].SlotRoot.localRotation = Quaternion.identity;
                    slots[i].SlotRoot.localScale = Vector3.one;
                }
            }
            for (int i = 0; i < ShardPoolCount; i++)
            {
                shards[i].Active = false;
                if (shardRenderers[i] != null)
                    shardRenderers[i].enabled = false;
            }
            if (arcFlashLight != null)
                arcFlashLight.intensity = 0f;
        }

        internal int StepAndApply(
            float dt,
            bool doorOpen,
            int tubeConditions,
            Color baseLitFilament,
            T3TubeSlotVisual[] slots,
            Action onSeatClick)
        {
            if (slots == null)
                return tubeConditions;

            float clampedDt = Mathf.Clamp(dt, 0f, 0.05f);
            float peakArc = 0f;
            int peakArcSlot = -1;
            bool peakArcElectric = false;
            int displayedConditions = tubeConditions;

            for (int i = 0; i < TubeCount && i < slots.Length; i++)
            {
                T3TubeSlotVisual slot = slots[i];
                if (slot == null)
                    continue;

                T3TubeCondition actual = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, i);
                T3TubeCondition shown = StepSlot(i, clampedDt, actual, baseLitFilament, slot, onSeatClick,
                    ref peakArc, ref peakArcSlot, ref peakArcElectric);
                displayedConditions = T3PLLa38ControlMath.SetTubeCondition(displayedConditions, i, shown);
            }

            StepShardPool(clampedDt, doorOpen);
            ApplyArcFlashLight(peakArc, peakArcSlot, peakArcElectric);
            return displayedConditions;
        }

        private T3TubeCondition StepSlot(
            int i,
            float dt,
            T3TubeCondition actual,
            Color baseLitFilament,
            T3TubeSlotVisual slot,
            Action onSeatClick,
            ref float peakArc,
            ref int peakArcSlot,
            ref bool peakArcElectric)
        {
            T3TubeCondition shown = actual;
            bool visible = true;
            float getterOpacity = 1f;
            Vector3 posOffset = Vector3.zero;
            Quaternion rot = Quaternion.identity;
            Vector3 scale = Vector3.one;
            Color filamentColor = actual == T3TubeCondition.Working ? baseLitFilament : Color.black;

            if (slotAnims[i].Kind == SlotAnimKind.Swap)
            {
                ApplySwapStep(i, dt, baseLitFilament, slot.IsSleeved, onSeatClick,
                    ref shown, ref visible, ref posOffset, ref rot, ref scale, ref filamentColor);
            }
            else if (slotAnims[i].Kind == SlotAnimKind.Burnout)
            {
                ApplyBurnoutStep(i, dt, ref getterOpacity, ref filamentColor,
                    ref peakArc, ref peakArcSlot, ref peakArcElectric);
            }
            else if (slotAnims[i].Kind == SlotAnimKind.Shatter)
            {
                ApplyShatterStep(i, dt, ref posOffset, ref peakArc, ref peakArcSlot, ref peakArcElectric);
            }
            else
            {
                HideSmoke(i);
                filamentColor = ApplyPostSwapWarmup(i, dt, actual, baseLitFilament);
            }

            if (slot.SlotRoot != null)
            {
                slot.SlotRoot.localPosition = slot.RestLocalPosition + posOffset;
                slot.SlotRoot.localRotation = rot;
                slot.SlotRoot.localScale = scale;
            }
            slot.ApplyCondition(shown, filamentColor, getterOpacity, visible);
            return visible ? shown : T3TubeCondition.Broken;
        }

        private void ApplySwapStep(
            int i,
            float dt,
            Color baseLitFilament,
            bool isSleeved,
            Action onSeatClick,
            ref T3TubeCondition shown,
            ref bool visible,
            ref Vector3 posOffset,
            ref Quaternion rot,
            ref Vector3 scale,
            ref Color filamentColor)
        {
            HideSmoke(i);
            slotAnims[i].ElapsedSec += dt;
            float t = slotAnims[i].ElapsedSec;

            if (!slotAnims[i].SeatClickFired && t >= T3TubeAnimationMath.SwapSeatClickSec)
            {
                slotAnims[i].SeatClickFired = true;
                slotAnims[i].PostSwapWarmupSec = 0f;
                onSeatClick?.Invoke();
            }

            T3TubeSwapPose pose = T3TubeAnimationMath.EvaluateSwapPose(t, isSleeved);
            if (!pose.Active)
            {
                slotAnims[i].Kind = SlotAnimKind.None;
                filamentColor = ApplyPostSwapWarmup(i, 0f, shown, baseLitFilament);
                return;
            }

            visible = pose.Visible;
            shown = pose.ShowNewTube ? T3TubeCondition.Working : slotAnims[i].OldCondition;
            posOffset = new Vector3(pose.OffsetX, pose.OffsetY, pose.OffsetZ);
            rot = Quaternion.Euler(pose.TiltXDeg, pose.RockYDeg, 0f);
            scale = Vector3.one * pose.Scale01;
            filamentColor = pose.ShowNewTube && slotAnims[i].PostSwapWarmupSec >= 0f
                ? ApplyPostSwapWarmup(i, dt, T3TubeCondition.Working, baseLitFilament)
                : Color.black;
        }

        private void ApplyBurnoutStep(
            int i,
            float dt,
            ref float getterOpacity,
            ref Color filamentColor,
            ref float peakArc,
            ref int peakArcSlot,
            ref bool peakArcElectric)
        {
            HideSmoke(i);
            slotAnims[i].ElapsedSec += dt;
            T3TubeBurnoutVisual vis = T3TubeAnimationMath.EvaluateBurnout(slotAnims[i].ElapsedSec, slotAnims[i].WasPowered);
            if (!vis.Active)
            {
                slotAnims[i].Kind = SlotAnimKind.None;
                return;
            }

            getterOpacity = vis.GetterOpacity01;
            if (vis.FlashIntensity01 > 0.001f)
            {
                filamentColor = new Color(1.0f, 0.78f, 0.36f) * (vis.FlashIntensity01 * 5.2f);
                if (vis.FlashIntensity01 > peakArc)
                {
                    peakArc = vis.FlashIntensity01;
                    peakArcSlot = i;
                    peakArcElectric = false;
                }
            }
        }

        private void ApplyShatterStep(
            int i,
            float dt,
            ref Vector3 posOffset,
            ref float peakArc,
            ref int peakArcSlot,
            ref bool peakArcElectric)
        {
            slotAnims[i].ElapsedSec += dt;
            T3TubeShatterVisual vis = T3TubeAnimationMath.EvaluateShatter(slotAnims[i].ElapsedSec, slotAnims[i].WasPowered);
            if (!vis.Active)
            {
                slotAnims[i].Kind = SlotAnimKind.None;
                HideSmoke(i);
                return;
            }

            posOffset = new Vector3(0f, vis.RecoilY, vis.RecoilZ);
            if (vis.ArcFlash01 > peakArc)
            {
                peakArc = vis.ArcFlash01;
                peakArcSlot = i;
                peakArcElectric = true;
            }
            ApplySmoke(i, vis.SmokeAlpha01, vis.SmokeHeightZ, vis.SmokeScale);
        }

        private Color ApplyPostSwapWarmup(int i, float dt, T3TubeCondition actual, Color baseLitFilament)
        {
            if (actual != T3TubeCondition.Working)
            {
                slotAnims[i].PostSwapWarmupSec = -1f;
                return Color.black;
            }

            if (slotAnims[i].PostSwapWarmupSec < 0f)
                return baseLitFilament;

            slotAnims[i].PostSwapWarmupSec += dt;
            float w = T3TubeAnimationMath.ComputeNewTubeWarmup01(slotAnims[i].PostSwapWarmupSec);
            if (w >= 1f)
                slotAnims[i].PostSwapWarmupSec = -1f;
            return baseLitFilament * w;
        }

        private void SpawnShardBurst(int slotIndex)
        {
            float cx = T3TubeVisualBuilder.SlotOriginX + T3TubeVisualBuilder.SlotStepX * slotIndex;
            float cy = T3TubeVisualBuilder.SlotOriginY;
            float cz = T3TubeVisualBuilder.SlotBaseZ;
            bool sleeved = T3TubeVisualBuilder.IsSleevedSlot(slotIndex);
            float maxZ = sleeved ? 0.011f : 0.032f;
            burstCounter++;

            for (int k = 0; k < ShardsPerBurst; k++)
            {
                int idx = nextShardCursor % ShardPoolCount;
                nextShardCursor++;

                float frac = (k + 0.5f) / ShardsPerBurst;
                float seed = (burstCounter * 17 + slotIndex * 7 + k * 13) * 0.73f;
                // Bias spray mostly toward camera (-Y => angle around -PI/2) so shards fly visibly out.
                float ang = -Mathf.PI * 0.5f + (frac - 0.5f) * Mathf.PI * 1.15f + Mathf.Sin(seed) * 0.22f;
                float r = 0.011f + 0.004f * Mathf.Abs(Mathf.Cos(seed));
                float speed = 0.24f + 0.34f * Mathf.Abs(Mathf.Sin(seed * 1.7f));
                float upV = 0.14f + 0.32f * Mathf.Abs(Mathf.Cos(seed * 2.1f));

                shards[idx] = new T3ShardState
                {
                    Active = true,
                    X = cx + Mathf.Cos(ang) * r,
                    Y = cy + Mathf.Sin(ang) * r,
                    Z = cz + 0.004f + maxZ * Mathf.Abs(Mathf.Sin(seed * 0.9f)),
                    Vx = Mathf.Cos(ang) * speed,
                    Vy = Mathf.Sin(ang) * speed - 0.16f,
                    Vz = upV,
                    RotX = seed * 57f,
                    RotY = seed * 91f,
                    RotZ = seed * 37f,
                    SpinX = 280f * Mathf.Sin(seed * 1.3f),
                    SpinY = 340f * Mathf.Cos(seed * 1.9f),
                    SpinZ = 260f * Mathf.Sin(seed * 2.7f),
                    AgeSec = 0f,
                    LifetimeSec = 1.65f + 0.70f * Mathf.Abs(Mathf.Cos(seed * 1.1f)),
                    BaseScale = 0.75f + 0.65f * Mathf.Abs(Mathf.Sin(seed * 2.3f))
                };
            }
        }

        private void StepShardPool(float dt, bool doorOpen)
        {
            for (int i = 0; i < ShardPoolCount; i++)
            {
                if (!shards[i].Active)
                {
                    Renderer sr = shardRenderers[i];
                    if (sr != null)
                        sr.enabled = false;
                    continue;
                }

                T3TubeAnimationMath.StepShard(ref shards[i], dt, doorOpen);
                float sc = T3TubeAnimationMath.ComputeShardScale(ref shards[i]);
                bool show = shards[i].Active && sc > 0.01f;
                if (shardRenderers[i] != null)
                    shardRenderers[i].enabled = show;
                if (show && shardTransforms[i] != null)
                {
                    shardTransforms[i].localPosition = new Vector3(shards[i].X, shards[i].Y, shards[i].Z);
                    shardTransforms[i].localRotation = Quaternion.Euler(shards[i].RotX, shards[i].RotY, shards[i].RotZ);
                    shardTransforms[i].localScale = Vector3.one * sc;
                }
            }
        }

        private void ApplySmoke(int i, float alpha01, float heightZ, float scale)
        {
            Renderer r = smokeRenderers[i];
            if (r == null)
                return;

            bool show = alpha01 > 0.01f;
            r.enabled = show;
            if (!show)
                return;

            float cx = T3TubeVisualBuilder.SlotOriginX + T3TubeVisualBuilder.SlotStepX * i;
            float cy = T3TubeVisualBuilder.SlotOriginY - 0.012f;
            smokeTransforms[i].localPosition = new Vector3(cx, cy, T3TubeVisualBuilder.SlotBaseZ + heightZ);
            smokeTransforms[i].localScale = Vector3.one * (0.024f * scale);
            if (smokeMaterials[i] != null)
                smokeMaterials[i].color = new Color(0.84f, 0.86f, 0.88f, 0.54f * alpha01);
        }

        private void HideSmoke(int i)
        {
            Renderer sr = smokeRenderers[i];
            if (sr != null)
                sr.enabled = false;
        }

        private void ApplyArcFlashLight(float peakArc, int slotIndex, bool electricBlue)
        {
            if (arcFlashLight == null)
                return;

            if (peakArc <= 0.01f || slotIndex < 0)
            {
                arcFlashLight.intensity = 0f;
                return;
            }

            float cx = T3TubeVisualBuilder.SlotOriginX + T3TubeVisualBuilder.SlotStepX * slotIndex;
            arcFlashLight.transform.localPosition = new Vector3(cx, T3TubeVisualBuilder.SlotOriginY - 0.022f, T3TubeVisualBuilder.SlotBaseZ + 0.020f);
            arcFlashLight.color = electricBlue
                ? new Color(0.76f, 0.90f, 1.0f)
                : new Color(1.0f, 0.78f, 0.38f);
            arcFlashLight.intensity = peakArc * (electricBlue ? 1.8f : 1.4f);
        }

        private void BuildShardPool(
            Transform fxRoot, Material glassTemplate, List<Mesh> ownedMeshes, List<Material> ownedMaterials)
        {
            Material shardMat = CloneTransparentMaterial(
                glassTemplate, "T3_FlyingShardGlass", new Color(0.84f, 0.93f, 0.96f, 0.54f), 0.96f, ownedMaterials);
            Mesh[] shardMeshes =
            {
                BuildShardMesh(0, ownedMeshes),
                BuildShardMesh(1, ownedMeshes),
                BuildShardMesh(2, ownedMeshes)
            };

            for (int i = 0; i < ShardPoolCount; i++)
            {
                var go = new GameObject("T3_GlassShard_" + i);
                go.layer = InteriorLayer;
                go.transform.SetParent(fxRoot, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = shardMeshes[i % shardMeshes.Length];
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = shardMat;
                mr.receiveShadows = false;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.enabled = false;
                shardTransforms[i] = go.transform;
                shardRenderers[i] = mr;
            }
        }

        private void BuildSmokePool(
            Transform fxRoot, Material glassTemplate, List<Mesh> ownedMeshes, List<Material> ownedMaterials)
        {
            Mesh puffMesh = BuildSmokePuffMesh(ownedMeshes);
            for (int i = 0; i < TubeCount; i++)
            {
                Material mat = CloneTransparentMaterial(
                    glassTemplate, "T3_TubeSmoke_" + (i + 1), new Color(0.76f, 0.79f, 0.82f, 0f), 0.15f, ownedMaterials);
                var go = new GameObject("T3_TubeSmoke_" + (i + 1));
                go.layer = InteriorLayer;
                go.transform.SetParent(fxRoot, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = puffMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.receiveShadows = false;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.enabled = false;
                smokeTransforms[i] = go.transform;
                smokeRenderers[i] = mr;
                smokeMaterials[i] = mat;
            }
        }

        private void BuildArcFlashLight(Transform fxRoot)
        {
            var go = new GameObject("T3_TubeArcFlash");
            go.layer = InteriorLayer;
            go.transform.SetParent(fxRoot, false);
            arcFlashLight = go.AddComponent<Light>();
            arcFlashLight.type = LightType.Point;
            arcFlashLight.range = 0.28f;
            arcFlashLight.intensity = 0f;
            arcFlashLight.shadows = LightShadows.None;
            arcFlashLight.cullingMask = 1 << InteriorLayer;
        }

        private static Material CloneTransparentMaterial(
            Material template, string name, Color color, float gloss, List<Material> ownedMaterials)
        {
            Material m;
            if (template != null)
            {
                m = new Material(template);
            }
            else
            {
                Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
                m = new Material(sh);
                FunkpeilCompassRig.ApplyDwsDefaults(m);
            }
            m.name = name;
            m.color = color;
            m.SetFloat("_Glossiness", gloss);
            ownedMaterials?.Add(m);
            return m;
        }

        private static readonly float[] ShardWidths = { 0.0058f, 0.0046f, 0.0068f };
        private static readonly float[] ShardHeights = { 0.0084f, 0.0066f, 0.0048f };

        private static Mesh BuildShardMesh(int variant, List<Mesh> ownedMeshes)
        {
            int idx = variant % ShardWidths.Length;
            float w = ShardWidths[idx];
            float h = ShardHeights[idx];
            const float th = 0.0007f;

            Vector3 a = new Vector3(-w * 0.55f, -h * 0.45f, th);
            Vector3 b = new Vector3(w * 0.65f, -h * 0.25f, th);
            Vector3 c = new Vector3(w * 0.05f, h * 0.65f, th);
            Vector3 a2 = new Vector3(a.x, a.y, -th);
            Vector3 b2 = new Vector3(b.x, b.y, -th);
            Vector3 c2 = new Vector3(c.x, c.y, -th);

            var verts = new List<Vector3>
            {
                a, b, c,
                a2, c2, b2
            };
            var tris = new List<int> { 0, 1, 2, 3, 4, 5 };

            var mesh = new Mesh { name = "T3_ShardMesh_" + variant };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ownedMeshes?.Add(mesh);
            return mesh;
        }

        private static Mesh BuildSmokePuffMesh(List<Mesh> ownedMeshes)
        {
            const int segs = 24;
            const int rings = 10;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int stride = segs + 1;

            for (int r = 0; r <= rings; r++)
            {
                float phi = Mathf.PI * r / rings;
                float z = Mathf.Cos(phi);
                float rad = Mathf.Sin(phi);
                for (int s = 0; s <= segs; s++)
                {
                    float theta = (s % segs) * Mathf.PI * 2f / segs;
                    verts.Add(new Vector3(Mathf.Cos(theta) * rad, Mathf.Sin(theta) * rad, z));
                }
            }

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int i0 = r * stride + s;
                    int i1 = (r + 1) * stride + s;
                    tris.Add(i0);
                    tris.Add(i1);
                    tris.Add(i1 + 1);
                    tris.Add(i0);
                    tris.Add(i1 + 1);
                    tris.Add(i0 + 1);
                }
            }

            var mesh = new Mesh { name = "T3_TubeSmokePuff" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ownedMeshes?.Add(mesh);
            return mesh;
        }
    }
}
