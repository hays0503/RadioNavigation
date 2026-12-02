using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Hides the vanilla T3 PLLa 38 stub geometry baked inside 'Radio Room 2' and 'Meter (5)'
    /// without altering the surrounding speaker box, bulkhead wall, clock, or transceiver.
    /// Uses RadioNav/Standard (DWS, StubCutout) cloned materials and trims RR.BoxCollider[3] upward.
    /// </summary>
    internal static class RadioDFStubRemover
    {
        private const string StubMeshChildName = "Radio Room 2";
        private const string MeterMeshChildName = "Meter (5)";

        internal static Transform FindTypeIXVisualRoom(Transform radioRoom)
        {
            Transform officersRoom = radioRoom.parent;
            return officersRoom.IsNotNull() && officersRoom.name == "Officers Room"
                ? officersRoom.Find("Model/Battery Room./Radio Room.")
                : null;
        }

        private static readonly int StubCutEnabledId = Shader.PropertyToID("_StubCutEnabled");
        private static readonly int StubObjToRadioId = Shader.PropertyToID("_StubObjToRadio");
        private static readonly int StubCutMinId = Shader.PropertyToID("_StubCutMin");
        private static readonly int StubCutMaxId = Shader.PropertyToID("_StubCutMax");
        private static readonly int StubWireCutEnabledId = Shader.PropertyToID("_StubWireCutEnabled");
        private static readonly int StubWireMinId = Shader.PropertyToID("_StubWireMin");
        private static readonly int StubWireMaxId = Shader.PropertyToID("_StubWireMax");

        internal static bool Apply(Transform radioRoom, BoxCollider t3Collider, Shader cutoutShader, out T3StubCutoutBoxes boxes)
        {
            boxes = default(T3StubCutoutBoxes);
            if (radioRoom == null || t3Collider == null || cutoutShader == null)
                return false;

            boxes = T3PLLa38ControlMath.ComputeSlotGeometry(
                t3Collider.center.x, t3Collider.center.y, t3Collider.center.z,
                t3Collider.size.x, t3Collider.size.y, t3Collider.size.z);

            Vector4 cutMin = new Vector4(boxes.MinX, boxes.MinY, boxes.MinZ, 0f);
            Vector4 cutMax = new Vector4(boxes.MaxX, boxes.MaxY, boxes.MaxZ, 0f);
            Vector4 wireMin = new Vector4(boxes.WireMinX, boxes.WireMinY, boxes.WireMinZ, 0f);
            Vector4 wireMax = new Vector4(boxes.WireMaxX, boxes.WireMaxY, boxes.WireMaxZ, 0f);

            Transform visualRoom = FindTypeIXVisualRoom(radioRoom);
            Transform stub = visualRoom != null ? visualRoom.Find("Radio Room 01") : radioRoom.Find(StubMeshChildName);
            Transform meter = visualRoom != null ? visualRoom.Find("Radio Room Meter 01") : radioRoom.Find(MeterMeshChildName);
            Material[] unusedOrig;
            ApplyCutoutToChild(radioRoom, stub, cutoutShader, cutMin, cutMax, true, wireMin, wireMax, " (T3StubCut)", null, out unusedOrig);
            ApplyCutoutToChild(radioRoom, meter, cutoutShader, cutMin, cutMax, true, wireMin, wireMax, " (T3StubCut)", null, out unusedOrig);
            TrimT3ColliderToUpperSpeaker(t3Collider, boxes);
            return true;
        }

        internal static MeshRenderer ApplyCustomBoxCutout(
            Transform radioRoom,
            Transform target,
            Shader cutoutShader,
            Vector3 cutMinLocal,
            Vector3 cutMaxLocal,
            List<Material> ownedMaterials,
            out Material[] originalMaterials,
            int materialSlot = -1)
        {
            originalMaterials = null;
            if (radioRoom == null || cutoutShader == null)
                return null;

            Vector4 cutMin = new Vector4(cutMinLocal.x, cutMinLocal.y, cutMinLocal.z, 0f);
            Vector4 cutMax = new Vector4(cutMaxLocal.x, cutMaxLocal.y, cutMaxLocal.z, 0f);
            return ApplyCutoutToChild(
                radioRoom,
                target,
                cutoutShader,
                cutMin,
                cutMax,
                false,
                Vector4.zero,
                Vector4.zero,
                " (DeskCut)",
                ownedMaterials,
                out originalMaterials,
                materialSlot);
        }

        private static MeshRenderer ApplyCutoutToChild(
            Transform radioRoom,
            Transform target,
            Shader cutoutShader,
            Vector4 cutMin,
            Vector4 cutMax,
            bool enableWireCut,
            Vector4 wireMin,
            Vector4 wireMax,
            string suffix,
            List<Material> ownedMaterials,
            out Material[] originalMaterials,
            int materialSlot = -1)
        {
            originalMaterials = null;
            if (target == null)
                return null;

            MeshRenderer mr = target.GetComponent<MeshRenderer>();
            if (mr == null)
                return null;

            Material[] srcMats = mr.sharedMaterials;
            if (srcMats == null || srcMats.Length == 0 || materialSlot >= srcMats.Length)
                return null;

            originalMaterials = srcMats;
            Matrix4x4 objToRadio = radioRoom.worldToLocalMatrix * target.localToWorldMatrix;
            var cache = new Dictionary<Material, Material>(srcMats.Length);
            Material[] cloned = new Material[srcMats.Length];
            for (int i = 0; i < srcMats.Length; i++)
            {
                Material src = srcMats[i];
                if (src == null || (materialSlot >= 0 && i != materialSlot))
                {
                    cloned[i] = src;
                    continue;
                }

                Material inst;
                if (!cache.TryGetValue(src, out inst))
                {
                    inst = CreateCutoutMaterialInstance(
                        src,
                        cutoutShader,
                        suffix,
                        objToRadio,
                        cutMin,
                        cutMax,
                        enableWireCut,
                        wireMin,
                        wireMax);
                    cache[src] = inst;
                    ownedMaterials?.Add(inst);
                }
                cloned[i] = inst;
            }

            mr.sharedMaterials = cloned;
            return mr;
        }

        private static Material CreateCutoutMaterialInstance(
            Material src,
            Shader cutoutShader,
            string suffix,
            Matrix4x4 objToRadio,
            Vector4 cutMin,
            Vector4 cutMax,
            bool enableWireCut,
            Vector4 wireMin,
            Vector4 wireMax)
        {
            Material inst = new Material(src);
            inst.name = src.name + suffix;
            inst.shader = cutoutShader;
            inst.SetFloat(StubCutEnabledId, 1f);
            inst.SetMatrix(StubObjToRadioId, objToRadio);
            inst.SetVector(StubCutMinId, cutMin);
            inst.SetVector(StubCutMaxId, cutMax);
            inst.SetFloat(StubWireCutEnabledId, enableWireCut ? 1f : 0f);
            if (enableWireCut)
            {
                inst.SetVector(StubWireMinId, wireMin);
                inst.SetVector(StubWireMaxId, wireMax);
            }
            return inst;
        }

        private static void TrimT3ColliderToUpperSpeaker(BoxCollider t3Collider, T3StubCutoutBoxes boxes)
        {
            // Shrink only once if not already trimmed.
            if (t3Collider.size.y <= boxes.SpeakerColSizeY + 0.02f)
                return;

            Vector3 c = t3Collider.center;
            Vector3 s = t3Collider.size;
            t3Collider.center = new Vector3(c.x, boxes.SpeakerColCenterY, c.z);
            t3Collider.size = new Vector3(s.x, boxes.SpeakerColSizeY, s.z);
        }
    }
}
