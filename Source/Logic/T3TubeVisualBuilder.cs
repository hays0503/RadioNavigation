using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Per-slot runtime 3D tube visual assembly behind Door_Tubes:
    /// - Working: clear factory-profile glass bulb + glowing twin-leg tungsten filament
    /// - BurnedOut: smoky glass + smooth silvery-milky oxidized getter dome (visible even when AUS) + dark filament
    /// - Broken: asymmetric shattered glass crown + glass pinch stem + rim shards + crumpled hollow anode box
    ///   + tilted horizontal mica wafer + gleaming bent nickel leads &amp; snapped filament curl
    /// Also owns movable SocketBase, SocketPins, TopHardware, and TopTrim children parented
    /// to SlotRoot so the entire physical tube lifts out of and seats into its white ceramic socket.
    /// </summary>
    internal sealed class T3TubeSlotVisual
    {
        private const float BaseGetterAlpha = 0.64f;
        private static readonly Color BaseGetterRgb = new Color(0.62f, 0.66f, 0.70f, BaseGetterAlpha);

        public Transform SlotRoot;
        public Vector3 RestLocalPosition;
        public bool IsSleeved;
        public Renderer SocketBaseRenderer;
        public Renderer SocketPinsRenderer;
        public Renderer TopHardwareRenderer;
        public Renderer TopTrimRenderer;
        public Renderer FilamentRenderer;
        public Material FilamentMaterial;
        public Renderer IntactGlassRenderer;
        public Material IntactGlassMaterial;
        public Material BurnedGlassMaterial;
        public Renderer BurnedGetterRenderer;
        public Material BurnedGetterMaterial;
        public Renderer BrokenGlassRenderer;
        public Renderer BrokenCoreRenderer;
        public Renderer BrokenWireRenderer;

        public void ApplyCondition(
            T3TubeCondition condition,
            Color filamentEmissionColor,
            float getterOpacity01 = 1f,
            bool visible = true)
        {
            bool broken = condition == T3TubeCondition.Broken;
            bool burned = condition == T3TubeCondition.BurnedOut;
            bool showTopHw = visible && (IsSleeved || !broken);
            bool showIntact = visible && !broken;
            bool showBroken = visible && broken;

            SetEnabled(SocketBaseRenderer, visible);
            SetEnabled(SocketPinsRenderer, visible);
            SetEnabled(TopHardwareRenderer, showTopHw);
            SetEnabled(TopTrimRenderer, showTopHw);
            ApplyIntactGlass(showIntact, burned);
            ApplyBurnedGetter(visible && burned, getterOpacity01);
            SetEnabled(BrokenGlassRenderer, showBroken);
            SetEnabled(BrokenCoreRenderer, showBroken);
            SetEnabled(BrokenWireRenderer, showBroken);
            SetEnabled(FilamentRenderer, showIntact);

            FilamentMaterial.OrNull()?.SetColor("_EmissionColor", filamentEmissionColor);
        }

        private void ApplyIntactGlass(bool showIntact, bool burned)
        {
            if (IntactGlassRenderer == null)
                return;
            IntactGlassRenderer.enabled = showIntact;
            Material targetGlass = burned ? BurnedGlassMaterial : IntactGlassMaterial;
            if (targetGlass != null && !ReferenceEquals(IntactGlassRenderer.sharedMaterial, targetGlass))
                IntactGlassRenderer.sharedMaterial = targetGlass;
        }

        private void ApplyBurnedGetter(bool showGetter, float getterOpacity01)
        {
            if (BurnedGetterRenderer == null)
                return;
            float alpha = BaseGetterAlpha * Mathf.Clamp01(getterOpacity01);
            BurnedGetterRenderer.enabled = showGetter && alpha > 0.01f;
            if (BurnedGetterMaterial != null)
                BurnedGetterMaterial.color = new Color(BaseGetterRgb.r, BaseGetterRgb.g, BaseGetterRgb.b, alpha);
        }

        private static void SetEnabled(Renderer renderer, bool enabled)
        {
            if (renderer != null)
                renderer.enabled = enabled;
        }
    }

    /// <summary>
    /// Permanently masks the static baked tube bases, RE 084K rings, and RES 094 bells inside
    /// Chassis_Assembly_Tubes_Surface via one static StubCutout box while keeping the wooden
    /// backplate, white ceramic sockets, and RES 094 top anode caps intact. Because the cutout
    /// box never changes at runtime, there is zero motion-vector or TAA ghosting.
    /// </summary>
    internal sealed class T3TubeSurfaceCutout
    {
        private static readonly int StubCutEnabledId = Shader.PropertyToID("_StubCutEnabled");
        private static readonly int StubObjToRadioId = Shader.PropertyToID("_StubObjToRadio");
        private static readonly int StubCutMinId = Shader.PropertyToID("_StubCutMin");
        private static readonly int StubCutMaxId = Shader.PropertyToID("_StubCutMax");
        private static readonly int StubWireCutEnabledId = Shader.PropertyToID("_StubWireCutEnabled");

        private static readonly Vector4 StaticTubeZoneMin = new Vector4(-0.1450f, -0.0755f, 0.3033f, 0f);
        private static readonly Vector4 StaticTubeZoneMax = new Vector4(0.1450f, -0.0365f, 0.3746f, 0f);

        internal bool TryAttach(
            MeshRenderer tubesSurfaceRenderer,
            Shader stubCutoutShader,
            List<Material> ownedMaterials)
        {
            if (tubesSurfaceRenderer == null || stubCutoutShader == null)
                return false;

            Material[] srcMats = tubesSurfaceRenderer.sharedMaterials;
            if (srcMats == null || srcMats.Length == 0)
                return false;

            Material[] cloned = new Material[srcMats.Length];
            bool any = false;
            for (int i = 0; i < srcMats.Length; i++)
            {
                Material src = srcMats[i];
                if (src == null)
                    continue;
                var inst = new Material(src);
                inst.name = src.name + "_StaticTubeCutout";
                inst.shader = stubCutoutShader;
                inst.SetMatrix(StubObjToRadioId, Matrix4x4.identity);
                inst.SetFloat(StubCutEnabledId, 1f);
                inst.SetVector(StubCutMinId, StaticTubeZoneMin);
                inst.SetVector(StubCutMaxId, StaticTubeZoneMax);
                inst.SetFloat(StubWireCutEnabledId, 0f);
                cloned[i] = inst;
                ownedMaterials?.Add(inst);
                any = true;
            }

            if (!any)
                return false;

            tubesSurfaceRenderer.sharedMaterials = cloned;
            return true;
        }
    }

    /// <summary>
    /// Replaces the single shared tube glass, filament, and baked tube hardware with 6 independent
    /// per-slot 3D assemblies so each tube I–VI renders distinct Working, BurnedOut
    /// (silvery-milky getter deposit), and Broken (shattered glass + bent internal anode/leads)
    /// states and animates cleanly as a complete solid tube during replacement.
    /// </summary>
    internal static class T3TubeVisualBuilder
    {
        internal const float SlotOriginX = 0.118f;
        internal const float SlotStepX = -0.0472f;
        internal const float SlotOriginY = -0.056f;
        internal const float SlotBaseZ = 0.318f;

        private const int TubeCount = 6;
        private const int InteriorLayer = 23;
        private const int RadialSegments = 32;
        private const int BrokenSegments = 28;

        internal static bool TryBuild(
            Transform chassisRoot,
            Material intactGlassTemplate,
            Material filamentTemplate,
            bool buildMovableHardware,
            T3TubeSlotVisual[] slots,
            List<Mesh> ownedMeshes,
            List<Material> ownedMaterials)
        {
            if (chassisRoot == null || filamentTemplate == null || slots == null || slots.Length != TubeCount)
                return false;

            Material sharedIntactGlass = BuildIntactGlassMaterial(intactGlassTemplate, ownedMaterials);
            Material sharedBurnedGlass = BuildBurnedGlassMaterial(intactGlassTemplate, ownedMaterials);
            Material sharedBurnedGetterTemplate = BuildBurnedGetterMaterial(intactGlassTemplate, ownedMaterials);
            Material sharedBrokenGlass = BuildBrokenGlassMaterial(intactGlassTemplate, ownedMaterials);
            Material sharedBrokenCore = BuildBrokenCoreMaterial(ownedMaterials);
            Material sharedBrokenWire = BuildBrokenWireMaterial(ownedMaterials);

            Material bakeliteMat = null;
            Material brassPinMat = null;
            Material darkMetalMat = null;
            Material silverMetalMat = null;
            Mesh sharedBakeliteBase = null;
            Mesh sharedBrassPins = null;
            Mesh sharedRe084kDark = null;
            Mesh sharedRe084kRibs = null;
            Mesh sharedRes094Dark = null;
            Mesh sharedRes094Ribs = null;

            if (buildMovableHardware)
            {
                bakeliteMat = T3TubeHardwareMeshBuilder.BuildBakeliteMaterial(ownedMaterials);
                brassPinMat = T3TubeHardwareMeshBuilder.BuildBrassPinMaterial(ownedMaterials);
                darkMetalMat = T3TubeHardwareMeshBuilder.BuildDarkMetalMaterial(ownedMaterials);
                silverMetalMat = T3TubeHardwareMeshBuilder.BuildSilverMetalMaterial(ownedMaterials);
                sharedBakeliteBase = T3TubeHardwareMeshBuilder.BuildBakeliteBaseMesh(ownedMeshes);
                sharedBrassPins = T3TubeHardwareMeshBuilder.BuildBrassPinsMesh(ownedMeshes);
                sharedRe084kDark = T3TubeHardwareMeshBuilder.BuildRe084kDarkMesh(ownedMeshes);
                sharedRe084kRibs = T3TubeHardwareMeshBuilder.BuildRe084kRibsMesh(ownedMeshes);
                sharedRes094Dark = T3TubeHardwareMeshBuilder.BuildRes094DarkMesh(ownedMeshes);
                sharedRes094Ribs = T3TubeHardwareMeshBuilder.BuildRes094RibsMesh(ownedMeshes);
                T3TubeHardwareMeshBuilder.BuildStaticChassisDetails(chassisRoot, bakeliteMat, darkMetalMat, ownedMeshes);
            }

            for (int i = 0; i < TubeCount; i++)
            {
                bool isSleeved = IsSleevedSlot(i);
                Vector3 restPos = new Vector3(SlotOriginX + SlotStepX * i, SlotOriginY, SlotBaseZ);
                Transform slotRoot = CreateSlotRoot(chassisRoot, i, restPos);

                Material filMat = new Material(filamentTemplate);
                filMat.name = "T3_Filament_" + (i + 1);
                ownedMaterials.Add(filMat);

                Material getterMat = new Material(sharedBurnedGetterTemplate);
                getterMat.name = "T3_BurnedTubeGetter_" + (i + 1);
                ownedMaterials.Add(getterMat);

                var slot = new T3TubeSlotVisual
                {
                    SlotRoot = slotRoot,
                    RestLocalPosition = restPos,
                    IsSleeved = isSleeved,
                    FilamentRenderer = CreateMeshChild(slotRoot, "Filament",
                        BuildFilamentMesh(isSleeved, ownedMeshes), filMat, ShadowCastingMode.Off),
                    FilamentMaterial = filMat,
                    IntactGlassRenderer = CreateMeshChild(slotRoot, "IntactGlass",
                        BuildIntactGlassMesh(isSleeved, ownedMeshes), sharedIntactGlass, ShadowCastingMode.Off),
                    IntactGlassMaterial = sharedIntactGlass,
                    BurnedGlassMaterial = sharedBurnedGlass,
                    BurnedGetterRenderer = CreateMeshChild(slotRoot, "BurnedGetter",
                        BuildBurnedGetterMesh(isSleeved, ownedMeshes), getterMat, ShadowCastingMode.Off),
                    BurnedGetterMaterial = getterMat,
                    BrokenGlassRenderer = CreateMeshChild(slotRoot, "BrokenGlass",
                        BuildBrokenGlassMesh(i, isSleeved, ownedMeshes), sharedBrokenGlass, ShadowCastingMode.Off),
                    BrokenCoreRenderer = CreateMeshChild(slotRoot, "BrokenCore",
                        BuildBrokenCoreMesh(i, isSleeved, ownedMeshes), sharedBrokenCore, ShadowCastingMode.Off),
                    BrokenWireRenderer = CreateMeshChild(slotRoot, "BrokenWire",
                        BuildBrokenWireMesh(i, isSleeved, ownedMeshes), sharedBrokenWire, ShadowCastingMode.Off)
                };

                if (buildMovableHardware)
                {
                    T3TubeHardwareMeshBuilder.PopulateSlotHardware(
                        slot, bakeliteMat, brassPinMat, darkMetalMat, silverMetalMat,
                        sharedBakeliteBase, sharedBrassPins,
                        sharedRe084kDark, sharedRe084kRibs, sharedRes094Dark, sharedRes094Ribs);
                }

                slots[i] = slot;
            }

            return true;
        }

        private static Transform CreateSlotRoot(Transform chassisRoot, int index, Vector3 restPos)
        {
            var slotRoot = new GameObject("T3_TubeVisual_" + (index + 1));
            slotRoot.layer = InteriorLayer;
            slotRoot.transform.SetParent(chassisRoot, false);
            slotRoot.transform.localPosition = restPos;
            slotRoot.transform.localRotation = Quaternion.identity;
            return slotRoot.transform;
        }

        internal static bool IsSleevedSlot(int slotIndex)
        {
            return slotIndex == 0 || slotIndex == 2 || slotIndex == 3;
        }

        private static Renderer CreateMeshChild(
            Transform parent, string name, Mesh mesh, Material mat, ShadowCastingMode shadowMode)
        {
            var go = new GameObject(name);
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (mat != null)
                mr.sharedMaterial = mat;
            mr.receiveShadows = true;
            mr.shadowCastingMode = shadowMode;
            return mr;
        }

        private static Material CloneGlassBase(Material glassTemplate, string name, List<Material> ownedMaterials)
        {
            Material m;
            if (glassTemplate != null)
            {
                m = new Material(glassTemplate);
            }
            else
            {
                Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
                m = new Material(sh);
                FunkpeilCompassRig.ApplyDwsDefaults(m);
            }
            m.name = name;
            ownedMaterials.Add(m);
            return m;
        }

        private static Material BuildIntactGlassMaterial(Material template, List<Material> ownedMaterials)
        {
            return CloneGlassBase(template, "T3_TubeGlass_Slot", ownedMaterials);
        }

        private static Material BuildBurnedGlassMaterial(Material glassTemplate, List<Material> ownedMaterials)
        {
            Material m = CloneGlassBase(glassTemplate, "T3_BurnedTubeGlass", ownedMaterials);
            m.color = new Color(0.24f, 0.25f, 0.28f, 0.42f);
            m.SetFloat("_Glossiness", 0.64f);
            return m;
        }

        private static Material BuildBurnedGetterMaterial(Material glassTemplate, List<Material> ownedMaterials)
        {
            Material m = CloneGlassBase(glassTemplate, "T3_BurnedTubeGetter", ownedMaterials);
            m.color = new Color(0.62f, 0.66f, 0.70f, 0.64f);
            m.SetFloat("_Glossiness", 0.44f);
            m.SetFloat("_Metallic", 0.18f);
            return m;
        }

        private static Material BuildBrokenGlassMaterial(Material glassTemplate, List<Material> ownedMaterials)
        {
            Material m = CloneGlassBase(glassTemplate, "T3_BrokenTubeGlass", ownedMaterials);
            m.color = new Color(0.76f, 0.87f, 0.91f, 0.36f);
            m.SetFloat("_Glossiness", 0.94f);
            return m;
        }

        private static Material BuildBrokenCoreMaterial(List<Material> ownedMaterials)
        {
            Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
            var m = new Material(sh);
            m.name = "T3_BrokenTubeCore";
            m.color = new Color(0.20f, 0.21f, 0.23f, 1f);
            m.SetFloat("_Metallic", 0.62f);
            m.SetFloat("_Glossiness", 0.36f);
            m.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(m);
            ownedMaterials.Add(m);
            return m;
        }

        private static Material BuildBrokenWireMaterial(List<Material> ownedMaterials)
        {
            Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
            var m = new Material(sh);
            m.name = "T3_BrokenTubeWire";
            m.color = new Color(0.74f, 0.70f, 0.62f, 1f);
            m.SetFloat("_Metallic", 0.88f);
            m.SetFloat("_Glossiness", 0.72f);
            m.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(m);
            ownedMaterials.Add(m);
            return m;
        }

        private static Mesh BuildFilamentMesh(bool isSleeved, List<Mesh> ownedMeshes)
        {
            float baseZ = isSleeved ? 0.0010f : 0.0025f;
            float topZ = isSleeved ? 0.0118f : 0.0270f;
            const float dy = -0.0014f;
            var verts = new List<Vector3>();
            var tris = new List<int>();

            AppendPrism(verts, tris, new Vector3(0f, dy + 0.0004f, baseZ), new Vector3(0f, dy + 0.0004f, topZ * 0.92f), 0.00095f, 8);
            AppendPrism(verts, tris, new Vector3(-0.0018f, dy, baseZ), new Vector3(-0.0011f, dy - 0.0003f, topZ), 0.00062f, 6);
            AppendPrism(verts, tris, new Vector3(0.0018f, dy, baseZ), new Vector3(0.0011f, dy - 0.0003f, topZ), 0.00062f, 6);
            AppendPrism(verts, tris, new Vector3(-0.0011f, dy - 0.0003f, topZ), new Vector3(0.0011f, dy - 0.0003f, topZ), 0.00058f, 6);
            return FinalizeMesh("T3_TubeFilamentMesh", verts, tris, ownedMeshes);
        }

        private static Mesh BuildIntactGlassMesh(bool isSleeved, List<Mesh> ownedMeshes)
        {
            float[] ringZ = isSleeved
                ? new[] { 0f, 0.0065f, 0.0130f }
                : new[] { 0f, 0.0140f, 0.0300f, 0.0345f, 0.0378f, 0.0394f };
            float[] ringR = isSleeved
                ? new[] { 0.0130f, 0.0146f, 0.0160f }
                : new[] { 0.0125f, 0.0155f, 0.0165f, 0.0148f, 0.0112f, 0.0052f };

            return BuildLatheMesh("T3_IntactTubeGlass", ringZ, ringR, !isSleeved, 0.0400f, ownedMeshes);
        }

        private static Mesh BuildBurnedGetterMesh(bool isSleeved, List<Mesh> ownedMeshes)
        {
            float[] ringZ = isSleeved
                ? new[] { 0.0010f, 0.0068f, 0.0126f }
                : new[] { 0.0145f, 0.0225f, 0.0298f, 0.0342f, 0.0372f, 0.0387f };
            float[] ringR = isSleeved
                ? new[] { 0.0123f, 0.0139f, 0.0151f }
                : new[] { 0.0145f, 0.0150f, 0.0154f, 0.0138f, 0.0102f, 0.0046f };

            return BuildLatheMesh("T3_BurnedGetterDome", ringZ, ringR, !isSleeved, 0.0392f, ownedMeshes);
        }

        private static Mesh BuildLatheMesh(
            string name, float[] ringZ, float[] ringR, bool capTop, float capApexZ, List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int ringStride = RadialSegments + 1;

            for (int ring = 0; ring < ringZ.Length; ring++)
            {
                for (int s = 0; s <= RadialSegments; s++)
                {
                    float a = (s % RadialSegments) * Mathf.PI * 2f / RadialSegments;
                    verts.Add(new Vector3(Mathf.Cos(a) * ringR[ring], Mathf.Sin(a) * ringR[ring], ringZ[ring]));
                }
            }

            for (int ring = 0; ring < ringZ.Length - 1; ring++)
                AppendRingQuads(tris, ring * ringStride, (ring + 1) * ringStride, RadialSegments);

            if (capTop && ringZ.Length > 0)
                AppendCapFan(verts, tris, (ringZ.Length - 1) * ringStride, capApexZ, RadialSegments, false);

            return FinalizeMesh(name, verts, tris, ownedMeshes);
        }

        private static Mesh BuildBrokenGlassMesh(int slotIndex, bool isSleeved, List<Mesh> ownedMeshes)
        {
            float baseOuterR = isSleeved ? 0.0130f : 0.0126f;
            const float topOuterR = 0.0156f;
            const float wall = 0.0012f;
            float maxShard = isSleeved ? 0.0118f : 0.0220f;
            var verts = new List<Vector3>();
            var tris = new List<int>();

            float[] topHeights = ComputeAsymmetricShardProfile(slotIndex, maxShard);
            AppendBrokenGlassCrown(verts, tris, baseOuterR, topOuterR, wall, maxShard, topHeights);
            AppendPrism(verts, tris, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0.0080f), 0.0048f, 8);
            AppendSocketShards(verts, tris, slotIndex, baseOuterR);

            return FinalizeMesh("T3_BrokenTubeGlass_" + (slotIndex + 1), verts, tris, ownedMeshes);
        }

        private static float[] ComputeAsymmetricShardProfile(int slotIndex, float maxShard)
        {
            float[] heights = new float[BrokenSegments + 1];
            float phase = slotIndex * 1.37f;
            float spikeA = -0.35f + (slotIndex % 3) * 0.45f;
            float spikeB = 2.55f - (slotIndex % 2) * 0.65f;

            for (int s = 0; s <= BrokenSegments; s++)
            {
                int idx = s % BrokenSegments;
                float a = idx * Mathf.PI * 2f / BrokenSegments;
                float frontDot = -Mathf.Sin(a);
                float baseFrac = frontDot > 0.20f ? 0.10f : 0.34f;
                float toothA = Mathf.Exp(-Mathf.Pow(DeltaRad(a, spikeA) / 0.34f, 2f)) * 0.85f;
                float toothB = Mathf.Exp(-Mathf.Pow(DeltaRad(a, spikeB) / 0.40f, 2f)) * 0.72f;
                float microJag = 0.16f * Mathf.Abs(Mathf.Sin(idx * 3.1f + phase));
                float raw = maxShard * (baseFrac + toothA + toothB + microJag);
                heights[s] = Mathf.Clamp(raw, 0.0014f, maxShard);
            }
            return heights;
        }

        private static void AppendBrokenGlassCrown(
            List<Vector3> verts,
            List<int> tris,
            float baseOuterR,
            float topOuterR,
            float wall,
            float maxShard,
            float[] topHeights)
        {
            float baseInnerR = baseOuterR - wall;
            for (int s = 0; s <= BrokenSegments; s++)
            {
                float a = (s % BrokenSegments) * Mathf.PI * 2f / BrokenSegments;
                float cx = Mathf.Cos(a);
                float sy = Mathf.Sin(a);
                float t = Mathf.Clamp01(topHeights[s] / Mathf.Max(maxShard, 0.001f));
                float rTop = Mathf.Lerp(baseOuterR, topOuterR, t);
                float rTopIn = rTop - wall;
                verts.Add(new Vector3(cx * baseOuterR, sy * baseOuterR, 0f));
                verts.Add(new Vector3(cx * rTop, sy * rTop, topHeights[s]));
                verts.Add(new Vector3(cx * rTopIn, sy * rTopIn, topHeights[s] * 0.94f));
                verts.Add(new Vector3(cx * baseInnerR, sy * baseInnerR, 0f));
            }

            for (int s = 0; s < BrokenSegments; s++)
            {
                int i0 = s * 4;
                int i1 = (s + 1) * 4;
                AddQuad(tris, i0 + 0, i1 + 0, i1 + 1, i0 + 1);
                AddQuad(tris, i0 + 1, i1 + 1, i1 + 2, i0 + 2);
                AddQuad(tris, i0 + 2, i1 + 2, i1 + 3, i0 + 3);
            }
        }

        private static void AppendSocketShards(List<Vector3> verts, List<int> tris, int slotIndex, float baseR)
        {
            float baseAng = -1.95f + (slotIndex % 3) * 0.32f;
            for (int k = 0; k < 4; k++)
            {
                float ang = baseAng + k * 0.55f;
                float r = baseR * (0.76f + 0.14f * (k & 1));
                Vector3 p0 = new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0.0005f);
                Vector3 p1 = p0 + new Vector3(Mathf.Cos(ang + 0.7f) * 0.0040f, Mathf.Sin(ang + 0.7f) * 0.0040f, 0.0016f);
                Vector3 p2 = p0 + new Vector3(Mathf.Cos(ang - 0.6f) * 0.0034f, Mathf.Sin(ang - 0.6f) * 0.0034f, 0.0009f);
                AppendDoubleSidedTri(verts, tris, p0, p1, p2);
            }
        }

        private static Mesh BuildBrokenCoreMesh(int slotIndex, bool isSleeved, List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float sign = (slotIndex & 1) == 0 ? 1f : -1f;
            float boxTop = isSleeved ? 0.0118f : 0.0255f;
            float boxBase = 0.0042f;

            AppendAnodeWall(verts, tris,
                new Vector3(-0.0056f, 0.0040f, boxBase), new Vector3(0.0056f, 0.0040f, boxBase),
                new Vector3(-0.0050f + 0.0012f * sign, 0.0046f, boxTop), new Vector3(0.0058f + 0.0012f * sign, 0.0036f, boxTop));
            AppendAnodeWall(verts, tris,
                new Vector3(-0.0056f, -0.0034f, boxBase), new Vector3(-0.0056f, 0.0040f, boxBase),
                new Vector3(-0.0066f, -0.0028f, boxTop * 0.90f), new Vector3(-0.0050f + 0.0012f * sign, 0.0046f, boxTop));
            AppendAnodeWall(verts, tris,
                new Vector3(0.0056f, 0.0040f, boxBase), new Vector3(0.0056f, -0.0034f, boxBase),
                new Vector3(0.0058f + 0.0012f * sign, 0.0036f, boxTop), new Vector3(0.0072f, -0.0042f, boxTop * 0.78f));

            float micaZ = isSleeved ? 0.0092f : 0.0195f;
            AppendPrism(verts, tris,
                new Vector3(0f, 0f, micaZ),
                new Vector3(0.00025f * sign, -0.00022f, micaZ + 0.0011f),
                0.0086f, 8);

            return FinalizeMesh("T3_BrokenTubeCore_" + (slotIndex + 1), verts, tris, ownedMeshes);
        }

        private static Mesh BuildBrokenWireMesh(int slotIndex, bool isSleeved, List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float sign = (slotIndex & 1) == 0 ? 1f : -1f;
            float h = isSleeved ? 0.0122f : 0.0285f;

            AppendPrism(verts, tris, new Vector3(-0.0030f, -0.0010f, 0.0050f),
                new Vector3(-0.0078f * sign, -0.0058f, h * 0.86f), 0.00072f, 6);
            AppendPrism(verts, tris, new Vector3(0.0028f, -0.0012f, 0.0050f),
                new Vector3(0.0066f * sign, -0.0074f, h * 0.74f), 0.00072f, 6);
            AppendPrism(verts, tris, new Vector3(0f, 0.0020f, 0.0055f),
                new Vector3(0.0020f * sign, -0.0018f, h * 0.96f), 0.00078f, 6);

            Vector3 w0 = new Vector3(-0.0014f * sign, -0.0014f, 0.0060f);
            Vector3 w1 = new Vector3(0.0020f * sign, -0.0050f, h * 0.46f);
            Vector3 w2 = new Vector3(-0.0034f * sign, -0.0082f, h * 0.62f);
            Vector3 w3 = new Vector3(0.0009f * sign, -0.0102f, h * 0.36f);
            AppendPrism(verts, tris, w0, w1, 0.00045f, 5);
            AppendPrism(verts, tris, w1, w2, 0.00045f, 5);
            AppendPrism(verts, tris, w2, w3, 0.00042f, 5);

            return FinalizeMesh("T3_BrokenTubeWire_" + (slotIndex + 1), verts, tris, ownedMeshes);
        }

        private static void AppendAnodeWall(
            List<Vector3> verts, List<int> tris, Vector3 b0, Vector3 b1, Vector3 t0, Vector3 t1)
        {
            int front = verts.Count;
            verts.Add(b0);
            verts.Add(b1);
            verts.Add(t1);
            verts.Add(t0);
            AddQuad(tris, front, front + 1, front + 2, front + 3);

            int back = verts.Count;
            verts.Add(b0);
            verts.Add(b1);
            verts.Add(t1);
            verts.Add(t0);
            AddQuad(tris, back + 3, back + 2, back + 1, back);
        }

        private static void AppendDoubleSidedTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int front = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            tris.Add(front);
            tris.Add(front + 1);
            tris.Add(front + 2);

            int back = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            tris.Add(back);
            tris.Add(back + 2);
            tris.Add(back + 1);
        }

        internal static void AppendPrism(List<Vector3> verts, List<int> tris, Vector3 start, Vector3 end, float radius, int sides)
        {
            Vector3 dir = end - start;
            if (sides < 3 || dir.sqrMagnitude < 1e-10f)
                return;

            Vector3 fwd = dir.normalized;
            Vector3 refAxis = Mathf.Abs(fwd.z) < 0.9f ? Vector3.forward : Vector3.right;
            Vector3 right = Vector3.Cross(fwd, refAxis).normalized * radius;
            Vector3 up = Vector3.Cross(right, fwd).normalized * radius;

            int baseStart = verts.Count;
            for (int i = 0; i <= sides; i++)
            {
                float a = (i % sides) * Mathf.PI * 2f / sides;
                Vector3 offset = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                verts.Add(start + offset);
                verts.Add(end + offset);
            }

            for (int i = 0; i < sides; i++)
            {
                int i0 = baseStart + i * 2;
                int i1 = baseStart + (i + 1) * 2;
                AddQuad(tris, i0, i1, i1 + 1, i0 + 1);
            }

            int capIdx = verts.Count;
            verts.Add(end);
            for (int i = 0; i < sides; i++)
            {
                int a = baseStart + i * 2 + 1;
                int b = baseStart + (i + 1) * 2 + 1;
                tris.Add(a);
                tris.Add(b);
                tris.Add(capIdx);
            }
        }

        internal static void AppendRingQuads(List<int> tris, int rowA, int rowB, int segments)
        {
            for (int s = 0; s < segments; s++)
                AddQuad(tris, rowA + s, rowA + s + 1, rowB + s + 1, rowB + s);
        }

        internal static void AppendCapFan(List<Vector3> verts, List<int> tris, int ringStart, float apexZ, int segments, bool flip)
        {
            int apexIdx = verts.Count;
            verts.Add(new Vector3(0f, 0f, apexZ));
            for (int s = 0; s < segments; s++)
            {
                if (flip)
                {
                    tris.Add(apexIdx);
                    tris.Add(ringStart + s + 1);
                    tris.Add(ringStart + s);
                }
                else
                {
                    tris.Add(ringStart + s);
                    tris.Add(ringStart + s + 1);
                    tris.Add(apexIdx);
                }
            }
        }

        private static float DeltaRad(float a, float b)
        {
            float d = (a - b) % (Mathf.PI * 2f);
            if (d > Mathf.PI) d -= Mathf.PI * 2f;
            else if (d < -Mathf.PI) d += Mathf.PI * 2f;
            return d;
        }

        private static void AddQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
            tris.Add(a);
            tris.Add(c);
            tris.Add(d);
        }

        internal static Mesh FinalizeMesh(string name, List<Vector3> verts, List<int> tris, List<Mesh> ownedMeshes)
        {
            var mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ownedMeshes.Add(mesh);
            return mesh;
        }
    }
}
