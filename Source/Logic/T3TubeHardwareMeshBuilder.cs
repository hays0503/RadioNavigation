using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Procedural factory-proportioned hardware meshes for the 6 T3PLLa38 radio tubes
    /// (black bakelite base + brass contact pins, RE 084K ribbed contact ring + posts,
    /// RES 094 metallized screening bell + ribbed waist collar, static ceramic socket
    /// pin holes and RES 094 side anode wires). Parented per-slot to SlotRoot so each
    /// tube moves as a single solid 3D object during pull-out / insert replacement.
    /// </summary>
    internal static class T3TubeHardwareMeshBuilder
    {
        private const int InteriorLayer = 23;
        private const int RadialSegments = 32;
        private const int Re084kBeadCount = 22;
        private const int Res094BeadCount = 24;

        internal static void BuildStaticChassisDetails(
            Transform chassisRoot,
            Material bakeliteMat,
            Material darkMetalMat,
            List<Mesh> ownedMeshes)
        {
            var holeVerts = new List<Vector3>();
            var holeTris = new List<int>();
            var wireVerts = new List<Vector3>();
            var wireTris = new List<int>();

            for (int s = 0; s < 6; s++)
            {
                float cx = T3TubeVisualBuilder.SlotOriginX + T3TubeVisualBuilder.SlotStepX * s;
                float cy = T3TubeVisualBuilder.SlotOriginY;
                AppendSocketPinHoles(holeVerts, holeTris, cx, cy, 0.3033f);

                if (T3TubeVisualBuilder.IsSleevedSlot(s))
                {
                    float wx = cx - 0.0200f;
                    float wy = cy + 0.0035f;
                    T3TubeVisualBuilder.AppendPrism(wireVerts, wireTris,
                        new Vector3(wx, wy, 0.3025f), new Vector3(wx, wy, 0.3765f), 0.00125f, 8);
                    T3TubeVisualBuilder.AppendPrism(wireVerts, wireTris,
                        new Vector3(wx, wy, 0.3150f), new Vector3(wx, wy, 0.3245f), 0.00190f, 8);
                }
            }

            Mesh holeMesh = T3TubeVisualBuilder.FinalizeMesh("T3_CeramicPinHoles", holeVerts, holeTris, ownedMeshes);
            Mesh wireMesh = T3TubeVisualBuilder.FinalizeMesh("T3_Res094AnodeWires", wireVerts, wireTris, ownedMeshes);
            CreateChild(chassisRoot, "T3_CeramicPinHoles", holeMesh, bakeliteMat, ShadowCastingMode.Off);
            CreateChild(chassisRoot, "T3_Res094AnodeWires", wireMesh, darkMetalMat, ShadowCastingMode.On);
        }

        internal static void PopulateSlotHardware(
            T3TubeSlotVisual slot,
            Material bakeliteMat,
            Material brassPinMat,
            Material darkMetalMat,
            Material silverMetalMat,
            Mesh sharedBakeliteBase,
            Mesh sharedBrassPins,
            Mesh sharedRe084kDark,
            Mesh sharedRe084kRibs,
            Mesh sharedRes094Dark,
            Mesh sharedRes094Ribs)
        {
            if (slot?.SlotRoot == null)
                return;

            slot.SocketBaseRenderer = CreateChild(slot.SlotRoot, "SocketBase", sharedBakeliteBase, bakeliteMat, ShadowCastingMode.On);
            slot.SocketPinsRenderer = CreateChild(slot.SlotRoot, "SocketPins", sharedBrassPins, brassPinMat, ShadowCastingMode.Off);

            if (slot.IsSleeved)
            {
                slot.TopHardwareRenderer = CreateChild(slot.SlotRoot, "TopHardware", sharedRes094Dark, darkMetalMat, ShadowCastingMode.On);
                slot.TopTrimRenderer = CreateChild(slot.SlotRoot, "TopTrim", sharedRes094Ribs, silverMetalMat, ShadowCastingMode.On);
            }
            else
            {
                slot.TopHardwareRenderer = CreateChild(slot.SlotRoot, "TopHardware", sharedRe084kDark, darkMetalMat, ShadowCastingMode.On);
                slot.TopTrimRenderer = CreateChild(slot.SlotRoot, "TopTrim", sharedRe084kRibs, silverMetalMat, ShadowCastingMode.On);
            }
        }

        internal static Material BuildBakeliteMaterial(List<Material> ownedMaterials)
        {
            return CreateOpaqueMaterial("T3_TubeBakelite", new Color(0.055f, 0.055f, 0.060f, 1f), 0.06f, 0.56f, ownedMaterials);
        }

        internal static Material BuildBrassPinMaterial(List<Material> ownedMaterials)
        {
            return CreateOpaqueMaterial("T3_TubeBrassPins", new Color(0.80f, 0.68f, 0.36f, 1f), 0.90f, 0.72f, ownedMaterials);
        }

        internal static Material BuildDarkMetalMaterial(List<Material> ownedMaterials)
        {
            return CreateOpaqueMaterial("T3_TubeDarkMetal", new Color(0.22f, 0.23f, 0.25f, 1f), 0.78f, 0.68f, ownedMaterials);
        }

        internal static Material BuildSilverMetalMaterial(List<Material> ownedMaterials)
        {
            // Warm aged ivory steatite ceramic beads (Telefunken anti-microphonic bumper ring).
            return CreateOpaqueMaterial("T3_TubeCeramicBeads", new Color(0.84f, 0.81f, 0.74f, 1f), 0.02f, 0.30f, ownedMaterials);
        }

        internal static Mesh BuildBakeliteBaseMesh(List<Mesh> ownedMeshes)
        {
            // Relative to SlotBaseZ (0.318): spans z = [-0.0146, +0.0006] down to the white ceramic socket.
            float[] ringZ = { -0.0146f, -0.0138f, -0.0010f, 0.0002f, 0.0006f };
            float[] ringR = { 0.0124f, 0.0130f, 0.0130f, 0.0132f, 0.0122f };
            var verts = new List<Vector3>();
            var tris = new List<int>();
            AppendLatheWithCaps(verts, tris, ringZ, ringR, true, true);
            return T3TubeVisualBuilder.FinalizeMesh("T3_TubeBakeliteBase", verts, tris, ownedMeshes);
        }

        internal static Mesh BuildBrassPinsMesh(List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int k = 0; k < 4; k++)
            {
                float a = (k + 0.5f) * Mathf.PI * 0.5f;
                float px = Mathf.Cos(a) * 0.0062f;
                float py = Mathf.Sin(a) * 0.0062f;
                T3TubeVisualBuilder.AppendPrism(verts, tris,
                    new Vector3(px, py, -0.0142f), new Vector3(px, py, -0.0205f), 0.00105f, 6);
            }
            return T3TubeVisualBuilder.FinalizeMesh("T3_TubeBrassPins", verts, tris, ownedMeshes);
        }

        internal static Mesh BuildRe084kDarkMesh(List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();

            // Lower inner electrode collar + two straight dark anode/grid posts.
            T3TubeVisualBuilder.AppendPrism(verts, tris,
                new Vector3(0f, 0f, 0.0038f), new Vector3(0f, 0f, 0.0054f), 0.0108f, 18);
            T3TubeVisualBuilder.AppendPrism(verts, tris,
                new Vector3(-0.0054f, 0f, 0.0046f), new Vector3(-0.0054f, 0f, 0.0305f), 0.00125f, 8);
            T3TubeVisualBuilder.AppendPrism(verts, tris,
                new Vector3(0.0054f, 0f, 0.0046f), new Vector3(0.0054f, 0f, 0.0305f), 0.00125f, 8);

            // Thin dark spring-wire core threading the ceramic beads + rear pinch clasp.
            AppendWireCoreAndClasp(verts, tris, 0.0332f, 0.0168f);
            return T3TubeVisualBuilder.FinalizeMesh("T3_Re084kDarkHw", verts, tris, ownedMeshes);
        }

        internal static Mesh BuildRe084kRibsMesh(List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            AppendCeramicBeadRing(verts, tris, 0.0332f, 0.0170f, Re084kBeadCount, 0.00245f);
            return T3TubeVisualBuilder.FinalizeMesh("T3_Re084kCeramicBeads", verts, tris, ownedMeshes);
        }

        internal static Mesh BuildRes094DarkMesh(List<Mesh> ownedMeshes)
        {
            // Factory-measured metallized bell screening can (dz = 0.0130 .. 0.0562) + wire core for bead ring.
            float[] ringZ = { 0.0130f, 0.0150f, 0.0300f, 0.0390f, 0.0445f, 0.0470f, 0.0535f, 0.0562f };
            float[] ringR = { 0.0158f, 0.0164f, 0.0182f, 0.0188f, 0.0186f, 0.0158f, 0.0086f, 0.0080f };
            var verts = new List<Vector3>();
            var tris = new List<int>();
            AppendLatheWithCaps(verts, tris, ringZ, ringR, false, true);
            AppendWireCoreAndClasp(verts, tris, 0.0418f, 0.0198f);
            return T3TubeVisualBuilder.FinalizeMesh("T3_Res094DarkHw", verts, tris, ownedMeshes);
        }

        internal static Mesh BuildRes094RibsMesh(List<Mesh> ownedMeshes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            AppendCeramicBeadRing(verts, tris, 0.0418f, 0.0198f, Res094BeadCount, 0.00245f);
            return T3TubeVisualBuilder.FinalizeMesh("T3_Res094CeramicBeads", verts, tris, ownedMeshes);
        }

        private static void AppendSocketPinHoles(List<Vector3> verts, List<int> tris, float cx, float cy, float z)
        {
            for (int k = 0; k < 4; k++)
            {
                float a = (k + 0.5f) * Mathf.PI * 0.5f;
                float hx = cx + Mathf.Cos(a) * 0.0062f;
                float hy = cy + Mathf.Sin(a) * 0.0062f;
                T3TubeVisualBuilder.AppendPrism(verts, tris,
                    new Vector3(hx, hy, z - 0.0004f), new Vector3(hx, hy, z + 0.0004f), 0.0016f, 8);
            }
        }

        private static void AppendWireCoreAndClasp(
            List<Vector3> verts, List<int> tris, float centerZ, float ringRadius)
        {
            // Dark spring-steel wire ring passing through the center of the ceramic beads.
            const int segs = 28;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * Mathf.PI * 2f / segs;
                float a1 = (i + 1) * Mathf.PI * 2f / segs;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * ringRadius, Mathf.Sin(a0) * ringRadius, centerZ);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * ringRadius, Mathf.Sin(a1) * ringRadius, centerZ);
                T3TubeVisualBuilder.AppendPrism(verts, tris, p0, p1, 0.0010f, 6);
            }

            // Rear wire pinch clasp at +Y (facing chassis backplate, matching the Telefunken photo).
            T3TubeVisualBuilder.AppendPrism(verts, tris,
                new Vector3(-0.0032f, ringRadius - 0.0005f, centerZ),
                new Vector3(0.0032f, ringRadius - 0.0005f, centerZ),
                0.0018f, 6);
        }

        private static void AppendCeramicBeadRing(
            List<Vector3> verts, List<int> tris, float centerZ, float ringRadius, int beadCount, float beadRadius)
        {
            // Threaded steatite porcelain barrel beads aligned tangentially along the horizontal wire loop,
            // with narrow dark seams between adjacent beads and a small rear gap for the spring clasp.
            float stepRad = Mathf.PI * 2f / beadCount;
            float halfChord = ringRadius * Mathf.Sin(stepRad * 0.5f) * 0.90f;

            for (int i = 0; i < beadCount; i++)
            {
                float ang = -Mathf.PI * 0.5f + i * stepRad;
                // Leave a small opening at the very back (+PI/2) for the dark spring-wire clasp.
                float distFromBack = Mathf.Abs(Mathf.DeltaAngle(ang * Mathf.Rad2Deg, 90f));
                if (distFromBack < 14f)
                    continue;

                Vector3 center = new Vector3(Mathf.Cos(ang) * ringRadius, Mathf.Sin(ang) * ringRadius, centerZ);
                Vector3 tangent = new Vector3(-Mathf.Sin(ang), Mathf.Cos(ang), 0f);
                AppendBarrelBead(verts, tris, center, tangent, halfChord, beadRadius);
            }
        }

        private static void AppendBarrelBead(
            List<Vector3> verts, List<int> tris, Vector3 center, Vector3 tangent, float halfLen, float radius)
        {
            // Smooth 4-ring beveled porcelain barrel bead oriented along tangent, with end caps.
            const int sides = 12;
            Vector3 fwd = tangent.normalized;
            Vector3 refAxis = Mathf.Abs(fwd.z) < 0.9f ? Vector3.forward : Vector3.right;
            Vector3 right = Vector3.Cross(fwd, refAxis).normalized;
            Vector3 up = Vector3.Cross(right, fwd).normalized;

            float[] offsets = { -halfLen, -halfLen * 0.58f, halfLen * 0.58f, halfLen };
            float[] radii = { radius * 0.72f, radius, radius, radius * 0.72f };
            int startVert = verts.Count;
            int stride = sides + 1;

            for (int r = 0; r < offsets.Length; r++)
            {
                Vector3 ringCenter = center + fwd * offsets[r];
                float rad = radii[r];
                for (int s = 0; s <= sides; s++)
                {
                    float a = (s % sides) * Mathf.PI * 2f / sides;
                    verts.Add(ringCenter + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * rad);
                }
            }

            for (int r = 0; r < offsets.Length - 1; r++)
                T3TubeVisualBuilder.AppendRingQuads(tris, startVert + (r + 1) * stride, startVert + r * stride, sides);

            AppendBeadEndCap(verts, tris, startVert, center - fwd * halfLen, sides, false);
            AppendBeadEndCap(verts, tris, startVert + (offsets.Length - 1) * stride, center + fwd * halfLen, sides, true);
        }

        private static void AppendBeadEndCap(
            List<Vector3> verts, List<int> tris, int ringStart, Vector3 capCenter, int sides, bool flip)
        {
            int capIdx = verts.Count;
            verts.Add(capCenter);
            for (int s = 0; s < sides; s++)
            {
                if (flip)
                {
                    tris.Add(capIdx);
                    tris.Add(ringStart + s + 1);
                    tris.Add(ringStart + s);
                }
                else
                {
                    tris.Add(ringStart + s);
                    tris.Add(ringStart + s + 1);
                    tris.Add(capIdx);
                }
            }
        }

        private static void AppendLatheWithCaps(
            List<Vector3> verts, List<int> tris, float[] ringZ, float[] ringR, bool capBottom, bool capTop)
        {
            int startVert = verts.Count;
            int stride = RadialSegments + 1;
            for (int r = 0; r < ringZ.Length; r++)
            {
                for (int s = 0; s <= RadialSegments; s++)
                {
                    float a = (s % RadialSegments) * Mathf.PI * 2f / RadialSegments;
                    verts.Add(new Vector3(Mathf.Cos(a) * ringR[r], Mathf.Sin(a) * ringR[r], ringZ[r]));
                }
            }

            for (int r = 0; r < ringZ.Length - 1; r++)
                T3TubeVisualBuilder.AppendRingQuads(tris, startVert + r * stride, startVert + (r + 1) * stride, RadialSegments);

            if (capBottom && ringZ.Length > 0)
                T3TubeVisualBuilder.AppendCapFan(verts, tris, startVert, ringZ[0], RadialSegments, true);
            if (capTop && ringZ.Length > 0)
                T3TubeVisualBuilder.AppendCapFan(verts, tris, startVert + (ringZ.Length - 1) * stride, ringZ[ringZ.Length - 1], RadialSegments, false);
        }

        private static Renderer CreateChild(
            Transform parent, string name, Mesh mesh, Material mat, ShadowCastingMode shadowMode)
        {
            var go = new GameObject(name);
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (mat != null)
                mr.sharedMaterial = mat;
            mr.receiveShadows = true;
            mr.shadowCastingMode = shadowMode;
            return mr;
        }

        private static Material CreateOpaqueMaterial(
            string name, Color color, float metallic, float glossiness, List<Material> ownedMaterials)
        {
            Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
            var m = new Material(sh);
            m.name = name;
            m.color = color;
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", glossiness);
            m.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(m);
            ownedMaterials?.Add(m);
            return m;
        }
    }
}
