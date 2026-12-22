using System;
using System.Collections.Generic;
using UBOAT.Game.Scene.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class T3PLLa38Rig
    {
        private void CacheNodesAndColliders()
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (!nodes.ContainsKey(t.name))
                    nodes[t.name] = t;
                RegisterColliderNode(t);
            }

            Transform lidNode;
            if (nodes.TryGetValue("Lid_Front", out lidNode) && lidNode != null)
            {
                Renderer[] rList = lidNode.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rList.Length; i++)
                    lidRenderers.Add(rList[i]);
            }
            ApplyLidVisibility();
            RegisterTubeInspectionZones();
        }

        private void RegisterTubeInspectionZones()
        {
            Transform tubes;
            if (!nodes.TryGetValue("Chassis_Assembly_Tubes_Surface", out tubes) || tubes == null)
                return;

            // In the bundle's tube mesh space, positive X is the left end of the row.
            for (int i = 0; i < 6; i++)
            {
                var zone = new GameObject("T3_TubeInspect_" + (i + 1));
                zone.layer = InteriorLayer;
                zone.transform.SetParent(tubes, false);
                BoxCollider col = zone.AddComponent<BoxCollider>();
                col.center = new Vector3(0.118f - 0.0472f * i, -0.055f, 0.342f);
                col.size = new Vector3(0.045f, 0.066f, 0.100f);
                col.enabled = false;
                colliderMap[col] = T3ControlKind.TubeI + i;
                controlColliders.Add(col);
            }
        }

        private void RegisterColliderNode(Transform t)
        {
            BoxCollider bc = t.GetComponent<BoxCollider>();
            if (bc == null && t.name == "Handle_Side_Left_Body_Surface")
                bc = AddFallbackBoxCollider(t);
            if (bc == null)
                return;

            T3ControlKind kind = ResolveAncestorKind(t);
            if (kind == T3ControlKind.None)
                return;

            Vector3 raw = bc.size;
            float padX, padY, padZ;
            T3PLLa38ControlMath.PadControlColliderSize(kind, raw.x, raw.y, raw.z, out padX, out padY, out padZ);
            bc.size = new Vector3(padX, padY, padZ);
            colliderMap[bc] = kind;
            controlColliders.Add(bc);
            if (t.parent.OrNull()?.name == "Lid_Front")
                lidCollider = bc;
        }

        private static T3ControlKind ResolveAncestorKind(Transform t)
        {
            Transform cur = t.parent != null ? t.parent : t;
            for (int depth = 0; depth < 3 && cur != null; depth++)
            {
                T3ControlKind kind = T3PLLa38ControlMath.ClassifyControlNode(cur.name);
                if (kind != T3ControlKind.None)
                    return kind;
                cur = cur.parent;
            }
            return T3ControlKind.None;
        }

        private static BoxCollider AddFallbackBoxCollider(Transform t)
        {
            MeshFilter mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                return null;

            BoxCollider bc = t.gameObject.AddComponent<BoxCollider>();
            bc.center = mf.sharedMesh.bounds.center;
            bc.size = Vector3.Max(mf.sharedMesh.bounds.size, Vector3.one * 0.015f);
            bc.enabled = false;
            return bc;
        }

        private void ApplyLidVisibility()
        {
            for (int i = 0; i < lidRenderers.Count; i++)
            {
                if (lidRenderers[i] != null)
                    lidRenderers[i].enabled = lidAttached;
            }
            ApplyColliderStates();
        }

        private void CloneEmissiveMaterials()
        {
            MeshRenderer[] mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr.name == "Chassis_Assembly_Tubes_Filament")
                    combinedTubeFilamentRenderer = mr;
                else if (mr.name == "Chassis_Assembly_Tubes_TubeGlass")
                    combinedTubeGlassRenderer = mr;
                else if (mr.name == "Chassis_Assembly_Tubes_Surface")
                    combinedTubeSurfaceRenderer = mr;

                Material[] mats = mr.sharedMaterials;
                if (mats == null)
                    continue;

                if (ReplaceEmissiveSlotMaterials(mats))
                    mr.sharedMaterials = mats;
            }
        }

        private bool ReplaceEmissiveSlotMaterials(Material[] mats)
        {
            bool changed = false;
            for (int j = 0; j < mats.Length; j++)
            {
                Material m = mats[j];
                if (m == null)
                    continue;
                if (m.name.StartsWith("T3_Dial", StringComparison.Ordinal))
                {
                    if (dialMat == null) dialMat = new Material(m);
                    mats[j] = dialMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_VoltmeterFace", StringComparison.Ordinal))
                {
                    if (voltmeterMat == null) voltmeterMat = new Material(m);
                    mats[j] = voltmeterMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_Filament", StringComparison.Ordinal))
                {
                    if (filamentMat == null) filamentMat = new Material(m);
                    mats[j] = filamentMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_TubeGlass", StringComparison.Ordinal) && tubeGlassTemplateMat == null)
                {
                    tubeGlassTemplateMat = m;
                }
            }
            return changed;
        }

        private void BuildTubeVisuals(Shader stubCutoutShader)
        {
            Transform chassisRoot;
            if (!nodes.TryGetValue("Chassis_Assembly", out chassisRoot) || chassisRoot == null)
                return;

            bool cutStaticTubes = tubeSurfaceCutout.TryAttach(
                combinedTubeSurfaceRenderer, stubCutoutShader, ownedTubeMaterials);
            tubeSlotVisualsBuilt = T3TubeVisualBuilder.TryBuild(
                chassisRoot,
                tubeGlassTemplateMat,
                filamentMat,
                cutStaticTubes,
                tubeSlotVisuals,
                ownedTubeMeshes,
                ownedTubeMaterials);
            if (!tubeSlotVisualsBuilt)
                return;

            if (combinedTubeFilamentRenderer != null)
                combinedTubeFilamentRenderer.enabled = false;
            if (combinedTubeGlassRenderer != null)
                combinedTubeGlassRenderer.enabled = false;
            tubeAnimator.Initialize(chassisRoot, tubeGlassTemplateMat, ownedTubeMeshes, ownedTubeMaterials);
            playTubeSeatClickAction = PlayTubeSeatClick;

            Vector3 worldTip = chassisRoot.TransformPoint(new Vector3(0.1f, 0f, 0f));
            Vector3 inRig = transform.InverseTransformPoint(worldTip);
            tubeSlotsRightOnPositiveX = inRig.x >= 0f;
        }

        private static void DestroyOwnedObjects<T>(List<T> items) where T : Object
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                    Destroy(items[i]);
            }
            items.Clear();
        }

        private void ConfigureLightingAndProbes(Transform radioRoom)
        {
            LightProbeProxyVolume roomLppv = radioRoom.GetComponentInChildren<LightProbeProxyVolume>(true);
            MeshRenderer[] mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                mr.receiveShadows = true;
                if (mr.shadowCastingMode != ShadowCastingMode.Off)
                    mr.shadowCastingMode = ShadowCastingMode.On;
                if (roomLppv != null)
                {
                    mr.lightProbeUsage = LightProbeUsage.UseProxyVolume;
                    mr.lightProbeProxyVolumeOverride = roomLppv.gameObject;
                }
            }

            float frontSignZ = -1f;
            Transform doorNode;
            if (nodes.TryGetValue("Door_Tubes", out doorNode) && doorNode != null)
            {
                Vector3 inRig = transform.InverseTransformPoint(doorNode.position);
                if (Mathf.Abs(inRig.z) > 0.01f)
                    frontSignZ = inRig.z >= 0f ? 1f : -1f;
            }

            dialLight = CreatePointLight("T3_DialBacklight", new Vector3(0f, 0.21f, frontSignZ * 0.115f), new Color(1.0f, 0.72f, 0.34f), 0.45f);
            tubeLightLeft = CreatePointLight("T3_TubeGlow_L", new Vector3(-0.072f, 0.340f, frontSignZ * 0.068f), new Color(1.0f, 0.36f, 0.05f), 0.28f);
            tubeLightRight = CreatePointLight("T3_TubeGlow_R", new Vector3(0.072f, 0.340f, frontSignZ * 0.068f), new Color(1.0f, 0.36f, 0.05f), 0.28f);
        }

        private void BuildPostErdeInteractive()
        {
            postErdeFrontSignZ = ResolveFrontSignZ();
            Vector3 anchorLocal = ComputePostErdeLocalPos(postErdeFrontSignZ);

            GameObject go = new GameObject("T3_Post_Erde_Interactive");
            go.layer = InteriorLayer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = anchorLocal;
            go.transform.localRotation = Quaternion.identity;

            BoxCollider col = go.AddComponent<BoxCollider>();
            float px, py, pz;
            T3PLLa38ControlMath.PadControlColliderSize(T3ControlKind.GroundPost, 0.014f, 0.014f, 0.014f, out px, out py, out pz);
            col.size = new Vector3(px, py, pz);
            col.enabled = false;
            colliderMap[col] = T3ControlKind.GroundPost;
            controlColliders.Add(col);

            CreatePostErdePrimitives(go.transform);
            UpdatePostErdeVisual();
        }

        private float ResolveFrontSignZ()
        {
            Transform doorNode;
            if (nodes.TryGetValue("Door_Tubes", out doorNode) && doorNode != null)
            {
                Vector3 inRig = transform.InverseTransformPoint(doorNode.position);
                if (Mathf.Abs(inRig.z) > 0.01f)
                    return inRig.z >= 0f ? 1f : -1f;
            }
            return -1f;
        }

        private Vector3 ComputePostErdeLocalPos(float frontSignZ)
        {
            Transform bandNode;
            Transform volNode;
            if (nodes.TryGetValue("Ctrl_Band_Selector", out bandNode) && bandNode != null)
            {
                Vector3 bandLocal = transform.InverseTransformPoint(bandNode.position);
                float rightSign = 1f;
                if (nodes.TryGetValue("Ctrl_Lautstaerke", out volNode) && volNode != null)
                {
                    Vector3 volLocal = transform.InverseTransformPoint(volNode.position);
                    rightSign = volLocal.x >= bandLocal.x ? 1f : -1f;
                }
                return new Vector3(
                    bandLocal.x + rightSign * (-0.0075f),
                    bandLocal.y - 0.0595f,
                    bandLocal.z + frontSignZ * 0.0155f);
            }
            return new Vector3(-0.123f, 0.037f, frontSignZ * 0.104f);
        }

        private void CreatePostErdePrimitives(Transform parent)
        {
            erdeStudMat = CreateUnlitOrStandardMaterial(new Color(0.76f, 0.78f, 0.80f), 0.75f, 0.35f);
            erdeNutMat = CreateUnlitOrStandardMaterial(new Color(0.08f, 0.085f, 0.095f), 0.1f, 0.55f);
            erdeLugMat = CreateUnlitOrStandardMaterial(new Color(0.72f, 0.58f, 0.24f), 0.85f, 0.35f);

            postErdeStudVisual = CreatePrimitivePart("Post_Erde_Stud", PrimitiveType.Cylinder, parent, erdeStudMat);
            postErdeStudVisual.localPosition = new Vector3(0f, 0f, -postErdeFrontSignZ * 0.001f);
            postErdeStudVisual.localRotation = Quaternion.Euler(90f, 0f, 0f);
            postErdeStudVisual.localScale = new Vector3(0.0068f, 0.0040f, 0.0068f);

            postErdeNutVisual = CreatePrimitivePart("Post_Erde_KnurledCap", PrimitiveType.Cylinder, parent, erdeNutMat);
            postErdeNutTightLocalPos = Vector3.zero;
            postErdeNutVisual.localPosition = postErdeNutTightLocalPos;
            postErdeNutVisual.localRotation = Quaternion.Euler(90f, 0f, 0f);
            postErdeNutVisual.localScale = new Vector3(0.0108f, 0.0022f, 0.0108f);

            postErdeLugVisual = CreatePrimitivePart("Post_Erde_SpadeLug", PrimitiveType.Cube, parent, erdeLugMat);
            postErdeLugVisual.localPosition = new Vector3(0f, -0.006f, -postErdeFrontSignZ * 0.0022f);
            postErdeLugVisual.localRotation = Quaternion.identity;
            postErdeLugVisual.localScale = new Vector3(0.0048f, 0.010f, 0.0012f);
        }

        private static Transform CreatePrimitivePart(string partName, PrimitiveType type, Transform parent, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = partName;
            part.layer = InteriorLayer;
            Collider primCol = part.GetComponent<Collider>();
            if (primCol != null)
                Destroy(primCol);
            Renderer r = part.GetComponent<Renderer>();
            if (r != null && mat != null)
                r.sharedMaterial = mat;
            part.transform.SetParent(parent, false);
            return part.transform;
        }

        private static Material CreateUnlitOrStandardMaterial(Color albedo, float metallic, float smoothness)
        {
            Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
            Material mat = sh != null ? new Material(sh) : null;
            if (mat != null)
            {
                mat.color = albedo;
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Glossiness", smoothness);
                FunkpeilCompassRig.ApplyDwsDefaults(mat);
            }
            return mat;
        }

        private static void DestroyMaterial(ref Material mat)
        {
            if (mat != null)
            {
                Destroy(mat);
                mat = null;
            }
        }

        private void UpdatePostErdeVisual()
        {
            if (postErdeStudVisual != null)
                postErdeStudVisual.gameObject.SetActive(!groundConnected);

            if (postErdeNutVisual != null)
            {
                postErdeNutVisual.localPosition = groundConnected
                    ? postErdeNutTightLocalPos
                    : postErdeNutTightLocalPos + new Vector3(0f, 0f, postErdeFrontSignZ * 0.006f);
                postErdeNutVisual.localRotation = Quaternion.Euler(90f, 0f, 0f)
                    * Quaternion.Euler(0f, groundConnected ? 0f : 120f, 0f);
            }

            if (postErdeLugVisual != null)
            {
                postErdeLugVisual.localRotation = Quaternion.Euler(groundConnected ? 0f : 14f, 0f, groundConnected ? 0f : -18f);
            }
        }

        private Light CreatePointLight(string objName, Vector3 localPos, Color color, float range)
        {
            GameObject lightGo = new GameObject(objName);
            lightGo.layer = InteriorLayer;
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = localPos;
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << InteriorLayer;
            return l;
        }

        private void ApplyAllTransformsImmediate()
        {
            ApplyBlenderZ("Ctrl_Power_Aus_Ein", T3PLLa38ControlMath.ComputePowerSwitchBlenderDeg(powerOn));
            ApplyBandTransform();
            ApplyDialTransform();
            ApplyBlenderY("Ctrl_Lautstaerke", volumeDeg);
            ApplyBlenderY("Ctrl_Rueckkopplung", feedbackDeg);
            ApplyBlenderY("Ctrl_Regler_Peilen", reglerPeilenDeg);
            ApplyBlenderY("Ctrl_Regler_Seite", reglerSeiteDeg);
            ApplyBlenderY("Ctrl_Seite_Peilen", T3PLLa38ControlMath.ComputeSeitePeilenBlenderDeg(seiteMode));
            ApplyBlenderZ("Ctrl_Rund_Empfang", T3PLLa38ControlMath.ComputeRundSwitchBlenderDeg(rundEmpfangOn));
            ApplyBlenderY("Ctrl_H_Trimmer", hTrimmerDeg);
            ApplyBlenderY("Ctrl_Batterie_Rohren", T3PLLa38ControlMath.BattTestAnglesBlenderDeg[battTestIndex]);
            ApplyBlenderZ("Ctrl_Crank_Handle", crankHandleCurrentDeg);
            lidCurrentDeg = lidOpen ? 162f : 0f;
            doorCurrentDeg = doorTubesOpen ? 95f : 0f;
            capCurrentDeg = capBatteryOpen ? 105f : 0f;
            coverCurrentDeg = coverAntennaOpen ? 90f : 0f;
            ApplyDoorRotations();
            UpdateVoltmeterNeedle();
            UpdateLighting();
        }

        private void StepDoorHinges()
        {
            float dt = Time.unscaledDeltaTime * 280f;
            lidCurrentDeg = Mathf.MoveTowards(lidCurrentDeg, lidOpen ? 162f : 0f, dt);
            doorCurrentDeg = Mathf.MoveTowards(doorCurrentDeg, doorTubesOpen ? 95f : 0f, dt);
            capCurrentDeg = Mathf.MoveTowards(capCurrentDeg, capBatteryOpen ? 105f : 0f, dt);
            coverCurrentDeg = Mathf.MoveTowards(coverCurrentDeg, coverAntennaOpen ? 90f : 0f, dt);
            ApplyDoorRotations();
        }

        private void ApplyDoorRotations()
        {
            ApplyBlenderZ("Lid_Front", -lidCurrentDeg);
            ApplyBlenderX("Door_Tubes", doorCurrentDeg);
            ApplyBlenderZ("Cap_Battery", capCurrentDeg);
            ApplyBlenderX("Cover_Top_Antenna", T3PLLa38ControlMath.ComputeTopAntennaCoverBlenderDeg(coverCurrentDeg));
        }

        private void ApplyBandTransform()
        {
            ApplyBlenderY("Ctrl_Band_Selector", T3PLLa38ControlMath.BandIndexToBlenderAngle(bandIndex));
            Transform slider;
            if (nodes.TryGetValue("Ctrl_Cursor_Band_Slider", out slider) && slider != null)
            {
                Vector3 lp = slider.localPosition;
                lp.z = T3PLLa38ControlMath.BandIndexToSliderLocalZ(bandIndex);
                slider.localPosition = lp;
            }
        }

        private void ApplyDialTransform()
        {
            ApplyBlenderY("Ctrl_Dial_Cursor", dialBlenderDeg);
            ApplyBlenderY("Ctrl_Tuning_Crank", dialBlenderDeg * T3PLLa38ControlMath.TuningCrankGearRatio);
        }

        private void UpdateVoltmeterNeedle()
        {
            bool activePower = powerOn && !equipmentOutage;
            int tube = battTestIndex - 3;
            float tubeHealth = tube >= 0 && tube < 6
                && T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tube) != T3TubeCondition.Working ? 0f : 1f;
            float needleDeg = T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                activePower, battTestIndex, hTrimmerDeg, warmup01, heaterBattery01, anodeBattery01, screenGridHealth01, tubeHealth);
            ApplyBlenderY("Needle_Voltmeter", needleDeg * warmup01 + (-50.5f) * (1f - warmup01));
        }

        private void StepCrankHandle()
        {
            bool moved = crankMovedThisFrame;
            crankMovedThisFrame = false;
            T3PLLa38ControlMath.StepCrankHandle(
                Time.unscaledDeltaTime, collidersActive, moved,
                ref crankIdleTimerSec, ref crankHandleCurrentDeg);
            ApplyBlenderZ("Ctrl_Crank_Handle", crankHandleCurrentDeg);
        }

        private void StepInteriorLightingAdapt()
        {
            float targetRed = 0f;
            float targetBlue = 0f;
            if (cachedInteriorLighting.IsNotNull())
            {
                float[] presets = cachedInteriorLighting.Presets;
                if (presets?.Length >= 3)
                {
                    targetRed = presets[1];
                    targetBlue = presets[2];
                }
                else
                {
                    PlayerShipInteriorLighting.LightSet dom = cachedInteriorLighting.DominantPreset;
                    targetRed = dom == PlayerShipInteriorLighting.LightSet.Red ? 1f : 0f;
                    targetBlue = dom == PlayerShipInteriorLighting.LightSet.Blue ? 1f : 0f;
                }
            }

            float step = 2.2f * Time.unscaledDeltaTime;
            currentRedLight01 = Mathf.MoveTowards(currentRedLight01, targetRed, step);
            currentBlueLight01 = Mathf.MoveTowards(currentBlueLight01, targetBlue, step);
        }

        private void PlayTubeSeatClick()
        {
            audioFx?.Play(T3MechanicalSoundKind.RotaryDetent);
        }

        private void UpdateLighting()
        {
            UpdateLighting(0f);
        }

        private void UpdateLighting(float animDt)
        {
            bool activePower = powerOn && !equipmentOutage;
            T3LightingState ls = T3PLLa38ControlMath.ComputeLighting(
                activePower, warmup01, hTrimmerDeg, currentRedLight01, currentBlueLight01);

            Color dialTint = new Color(ls.DialColorR, ls.DialColorG, ls.DialColorB);
            Color voltTint = new Color(ls.VoltmeterColorR, ls.VoltmeterColorG, ls.VoltmeterColorB);
            Color pointTint = new Color(ls.PointLightColorR, ls.PointLightColorG, ls.PointLightColorB);
            float lidLightFactor = T3PLLa38ControlMath.ComputeFrontLidLightFactor(lidAttached, lidCurrentDeg);
            float frontMask = 0.15f + 0.85f * lidLightFactor;

            dialMat.OrNull()?.SetColor(EmissionColorId, dialTint * (ls.DialEmission * frontMask));
            voltmeterMat.OrNull()?.SetColor(EmissionColorId, voltTint * (ls.VoltmeterEmission * frontMask));
            Color litFilament = new Color(1.0f, 0.36f, 0.05f) * ls.FilamentEmission;
            if (tubeSlotVisualsBuilt)
            {
                tubeAnimator.StepAndApply(
                    animDt, doorCurrentDeg > 25f, tubeConditions, litFilament, tubeSlotVisuals, playTubeSeatClickAction);
            }
            else
            {
                filamentMat.OrNull()?.SetColor(EmissionColorId, litFilament);
            }

            if (dialLight != null)
            {
                dialLight.color = pointTint;
                dialLight.intensity = ls.PointLightIntensity * lidLightFactor;
            }
            compassRig.OrNull()?.SetBacklight(ls.DialEmission, ls.PointLightIntensity * 0.45f, dialTint);

            float doorFactor = T3PLLa38ControlMath.ComputeTubeDoorLightFactor(doorCurrentDeg);
            float tubeInt = ls.TubeLightIntensity * (0.04f + 0.96f * doorFactor);
            float lowFactor = T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(tubeConditions, 0, 3);
            float highFactor = T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(tubeConditions, 3, 3);
            if (tubeLightLeft != null)
                tubeLightLeft.intensity = tubeInt * (tubeSlotsRightOnPositiveX ? highFactor : lowFactor);
            if (tubeLightRight != null)
                tubeLightRight.intensity = tubeInt * (tubeSlotsRightOnPositiveX ? lowFactor : highFactor);
        }

        private void ApplyBlenderX(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(deg, 0f, 0f);
        }

        private void ApplyBlenderY(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(0f, -deg, 0f);
        }

        private void ApplyBlenderZ(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(0f, 0f, -deg);
        }

        private static void SetLayerRecursive(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
                SetLayerRecursive(root.GetChild(i), layer);
        }
    }
}
