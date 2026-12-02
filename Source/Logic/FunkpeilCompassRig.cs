using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// 3D Funkpeil-Tochterkompass mit Peilrahmenantrieb installed in the Radio Room in place
    /// of the vanilla GyrocompassRepeater. Loads FPK1 mesh + PBR textures, syncs inner
    /// Kreiselrose with PlayerShip's Gyrocompass, and drives rotatable Ø320 handwheel &amp; Peilzeiger.
    /// </summary>
    internal sealed class FunkpeilCompassRig : MonoBehaviour
    {
        internal const string RigObjectName = "RadioNav_FunkpeilTochterkompass";
        private const string WheelColliderName = "RadioNav_Funkpeil_WheelCollider";
        private const string AssetRelDir = "T3PLLa38/Funkpeil";
        private const int InteriorLayer = 23;
        private const string EmissionKeyword = "_EMISSION";
        // Start inside the bowl, below the lowest edge of the handwheel.
        private static readonly Vector3 ShaftStart = new Vector3(0f, -0.127f, 0.010f);

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int WetnessBiasScaleId = Shader.PropertyToID("_WetnessBiasScale");
        private static readonly int GlossMapScaleId = Shader.PropertyToID("_GlossMapScale");

        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>();
        private readonly List<Renderer> hiddenRepeaterRenderers = new List<Renderer>();
        private readonly List<bool> hiddenRepeaterStates = new List<bool>();
        private readonly List<Collider> hiddenRepeaterColliders = new List<Collider>();
        private readonly List<bool> hiddenRepeaterColliderStates = new List<bool>();

        private GyrocompassRepeater hiddenRepeater;
        private bool hiddenRepeaterEnabled;
        private Transform handwheelPivot;
        private Transform needlePivot;
        private Transform rosePivot;
        private Material outerDialMat;
        private Material gyroRoseMat;
        private Material needleCreamMat;
        private Material needleRedMat;
        private Material needleBlueMat;
        private Light dialLight;
        private Gyrocompass gyrocompass;
        private PlayerShip cachedShip;
        private float cachedHeadingDeg;
        private float currentLoopDeg;
        // Keep the field contract for older saves that serialized the compass component.
        private readonly RaycastHit[] wallHits = new RaycastHit[16];
        private MeshRenderer modifiedDeskRenderer;
        private Material[] originalDeskMaterials;

        internal Collider WheelCollider { get; private set; }

        internal float CurrentHeadingDeg
        {
            get { return cachedHeadingDeg; }
        }

        internal bool IsGyroOperational
        {
            get { return HeadingSource == T3HeadingSource.GyroLive; }
        }

        internal T3HeadingSource HeadingSource
        {
            get
            {
                if (!gyrocompass.IsNotNull())
                    return T3HeadingSource.HullFallback;
                return gyrocompass.enabled ? T3HeadingSource.GyroLive : T3HeadingSource.GyroDisabled;
            }
        }

        internal static FunkpeilCompassRig Install(Transform radioRoom, T3StubCutoutBoxes t3Boxes, float t3FrontSignZ)
        {
            if (radioRoom == null)
                return null;

            DestroyExisting(radioRoom);

            string assetDir = ResolveAssetDirectory();
            if (string.IsNullOrEmpty(assetDir))
            {
                Debug.LogWarning("[RadioNav][Funkpeil] Asset directory unavailable \u2014 deferring compass build.");
                return null;
            }

            GameObject go = new GameObject(RigObjectName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(radioRoom, false);

            FunkpeilCompassRig rig = go.AddComponent<FunkpeilCompassRig>();
            if (!rig.Build(radioRoom, assetDir, t3Boxes, t3FrontSignZ))
            {
                rig.RestoreRepeaterVisualsImmediate();
                go.SetActive(false);
                Object.Destroy(go);
                return null;
            }
            return rig;
        }

        private static void DestroyExisting(Transform radioRoom)
        {
            Transform stale = radioRoom.Find(RigObjectName);
            if (stale != null)
            {
                FunkpeilCompassRig staleRig = stale.GetComponent<FunkpeilCompassRig>();
                if (staleRig.IsNotNull())
                    staleRig.RestoreRepeaterVisualsImmediate();
                stale.gameObject.SetActive(false);
                Object.Destroy(stale.gameObject);
            }
        }

        private static string ResolveAssetDirectory()
        {
            string dir = Path.Combine(Application.persistentDataPath, "Mods", "RadioNavigation", "T3PLLa38", "Funkpeil");
            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "funkpeil_tochterkompass.bin")))
                return dir;
            Debug.LogError("[RadioNav][Funkpeil] Missing runtime asset folder: " + dir + " (expected " + AssetRelDir + ")");
            return null;
        }

        private bool Build(Transform radioRoom, string assetDir, T3StubCutoutBoxes t3Boxes, float t3FrontSignZ)
        {
            try
            {
                return BuildCore(radioRoom, assetDir, t3Boxes, t3FrontSignZ);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[RadioNav][Funkpeil] Build failed: " + ex.Message);
                RestoreRepeaterVisualsImmediate();
                return false;
            }
        }

        private bool BuildCore(Transform radioRoom, string assetDir, T3StubCutoutBoxes t3Boxes, float t3FrontSignZ)
        {
            GyrocompassRepeater repeater = radioRoom.GetComponentInChildren<GyrocompassRepeater>(true);
            HideRepeaterVisuals(radioRoom, repeater);
            RemoveDeskFrontBlankingPanel(radioRoom, t3Boxes);

            Vector3 wallDirLocal = new Vector3(0f, 0f, t3FrontSignZ < 0f ? 1f : -1f);
            bool hasRepeater = repeater != null;
            Vector3 repLocal = hasRepeater ? radioRoom.InverseTransformPoint(repeater.transform.position) : Vector3.zero;
            FunkpeilRecessedPlacement placement = T3PLLa38DfMath.ComputeFunkpeilRecessedPlacement(
                hasRepeater,
                repLocal.x,
                repLocal.y,
                repLocal.z,
                t3Boxes.MountX,
                t3Boxes.MinY,
                t3Boxes.MountZ,
                t3Boxes.MountScale,
                wallDirLocal.z);

            if (t3Boxes.HasDeskPosition)
            {
                placement.LocalX = t3Boxes.DeskX;
                placement.LocalY = t3Boxes.DeskY + T3PLLa38DfMath.FunkpeilSeatOffsetAboveWoodM;
                placement.LocalZ = t3Boxes.DeskZ;
                placement.Scale = t3Boxes.DeskCompassScale;
            }

            transform.localPosition = new Vector3(placement.LocalX, placement.LocalY, placement.LocalZ);
            transform.localRotation = Quaternion.LookRotation(wallDirLocal, Vector3.up);
            transform.localScale = Vector3.one * placement.Scale;

            Dictionary<string, Material> matLookup;
            if (!CreateMaterials(assetDir, out matLookup))
                return false;

            Transform dialRoot = CreateChildPivot(transform, "DialRoot", Vector3.zero, Quaternion.Euler(placement.TiltDeg, 0f, 0f));
            float handwheelY = t3Boxes.HasDeskPosition ? -0.065f : -0.045f;
            handwheelPivot = CreateChildPivot(dialRoot, "HandwheelPivot", new Vector3(0f, handwheelY, 0f), Quaternion.identity);
            needlePivot = CreateChildPivot(dialRoot, "NeedlePivot", Vector3.zero, Quaternion.identity);
            rosePivot = CreateChildPivot(dialRoot, "RosePivot", Vector3.zero, Quaternion.identity);

            float wallZ;
            Transform wallDrive = CreateWallDrive(radioRoom, out wallZ);
            if (!LoadBinaryGroups(Path.Combine(assetDir, "funkpeil_tochterkompass.bin"), dialRoot, wallDrive, matLookup, t3Boxes.HasDeskPosition))
                return false;
            FitWallDrive(wallDrive, wallZ);

            ConfigureColliderAndLighting(radioRoom, dialRoot, t3Boxes.HasDeskPosition);
            BindShipAndHeading();
            ApplyRoseRotation();
            SetLoopAngle(currentLoopDeg);
            SetBacklight(0f, 0f);
            return true;
        }

        private Transform CreateWallDrive(Transform radioRoom, out float wallZ)
        {
            // Points and normals come from the visible wall triangles. The
            // compartment's gameplay colliders don't follow these surfaces.
            Vector3 wallPoint;
            Vector3 intoWall;
            if (radioRoom.name == "Radio.")
            {
                wallPoint = new Vector3(-0.4282f, -0.235f, 0.1474f);
                intoWall = new Vector3(-0.733f, 0f, -0.680f);
            }
            else if (RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom).IsNotNull())
            {
                wallPoint = new Vector3(0.3602f, 0.5702f, 6.0014f);
                intoWall = new Vector3(0.046f, 0.029f, -0.999f);
            }
            else
            {
                wallPoint = new Vector3(0f, 0f, 6.5949f);
                intoWall = Vector3.back;
            }

            Quaternion rotation = Quaternion.Inverse(transform.localRotation)
                * Quaternion.LookRotation(intoWall, Vector3.up);
            Vector3 localWallPoint = transform.InverseTransformPoint(radioRoom.TransformPoint(wallPoint));
            // Sink the back face slightly into the wall to leave no light gap.
            wallZ = (Quaternion.Inverse(rotation) * localWallPoint).z + 0.001f;
            if (wallZ <= ShaftStart.z + 0.025f)
            {
                if (WarnOnce.ShouldLog("FunkpeilCompassRig.WallDriveClearance"))
                    Debug.LogWarning("[RadioNav][Funkpeil] Not enough clearance for the wall drive.");
                return null;
            }
            return CreateChildPivot(transform, "WallDrive", Vector3.zero, rotation);
        }

        private static void FitWallDrive(Transform drive, float wallZ)
        {
            if (drive == null)
                return;

            Transform shaft = drive.Find("ShaftRod");
            Transform flange = drive.Find("WallFlange");
            if (shaft == null || flange == null)
                return;

            shaft.localPosition = ShaftStart;
            shaft.localScale = new Vector3(1.15f, 1.15f, wallZ - ShaftStart.z);
            flange.localPosition = new Vector3(ShaftStart.x, ShaftStart.y, wallZ);
        }

        private void RemoveDeskFrontBlankingPanel(Transform radioRoom, T3StubCutoutBoxes t3Boxes)
        {
            Transform target = radioRoom.Find("Desk (2)");
            Vector3 min = new Vector3(
                T3PLLa38DfMath.RadioDeskFrontCutMinX,
                T3PLLa38DfMath.RadioDeskFrontCutMinY,
                T3PLLa38DfMath.RadioDeskFrontCutMinZ);
            Vector3 max = new Vector3(
                T3PLLa38DfMath.RadioDeskFrontCutMaxX,
                T3PLLa38DfMath.RadioDeskFrontCutMaxY,
                T3PLLa38DfMath.RadioDeskFrontCutMaxZ);

            int materialSlot = -1;
            Transform visualRoom = RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom);
            if (visualRoom != null && t3Boxes.HasDeskPosition)
            {
                target = visualRoom.Find("Radio Room Desk");
                materialSlot = ResolveTypeIXCompassHousingSlot(target);
                if (materialSlot < 0)
                    return;
                // The stock tilted housing, brackets and shaft are baked into
                // their own submesh. Keep the wood surround and telegraph key.
                Vector3 center = new Vector3(t3Boxes.DeskX, t3Boxes.DeskY, t3Boxes.DeskZ);
                min = center + new Vector3(-0.135f, -0.285f, -0.220f);
                max = center + new Vector3(0.135f, 0.025f, 0.095f);
            }
            if (target == null)
                return;

            Shader cutoutShader;
            if (!T3PLLa38AssetLoader.TryLoadAssets(out _, out cutoutShader))
                return;
            Material[] origMats;
            MeshRenderer mr = RadioDFStubRemover.ApplyCustomBoxCutout(
                radioRoom, target, cutoutShader, min, max, ownedMaterials, out origMats, materialSlot);
            if (mr.IsNotNull() && origMats != null)
            {
                modifiedDeskRenderer = mr;
                originalDeskMaterials = origMats;
            }
        }

        private static int ResolveTypeIXCompassHousingSlot(Transform desk)
        {
            MeshFilter filter = desk != null ? desk.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            const int housingSlot = 3;
            const uint housingIndexCount = 25620;
            if (mesh.IsNotNull() && mesh.subMeshCount == 4 && mesh.GetIndexCount(housingSlot) == housingIndexCount)
                return housingSlot;

            if (WarnOnce.ShouldLog("FunkpeilCompassRig.TypeIXCompassHousing"))
                Debug.LogWarning("[RadioNav][Funkpeil] Type IX desk compass submesh could not be verified.");
            return -1;
        }

        private void HideRepeaterVisuals(Transform radioRoom, GyrocompassRepeater repeater)
        {
            if (repeater != null)
            {
                hiddenRepeater = repeater;
                hiddenRepeaterEnabled = repeater.enabled;
                repeater.enabled = false;
                HideRenderersUnder(repeater.transform);
                HideCollidersUnder(repeater.transform);
            }

            if (radioRoom != null)
            {
                HideSiblingRepeaterChildren(radioRoom);
                Transform visualRoom = RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom);
                Transform compass = visualRoom != null ? visualRoom.Find("Compass Radio Room") : null;
                if (compass != null)
                {
                    HideRenderersUnder(compass);
                    HideCollidersUnder(compass);
                }
            }
        }

        private void HideSiblingRepeaterChildren(Transform radioRoom)
        {
            Transform[] nodes = radioRoom.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < nodes.Length; i++)
            {
                Transform node = nodes[i];
                if (node == null)
                    continue;
                string nodeName = node.name;
                if (string.Equals(nodeName, "Gyrocompass Repeater Radio Room", StringComparison.Ordinal)
                    || string.Equals(nodeName, "Compass 1 (2)", StringComparison.Ordinal)
                    || string.Equals(nodeName, "Compass 2 (2)", StringComparison.Ordinal))
                {
                    HideRenderersUnder(node);
                    HideCollidersUnder(node);
                }
            }
        }

        private void HideRenderersUnder(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || hiddenRepeaterRenderers.Contains(r))
                    continue;
                hiddenRepeaterRenderers.Add(r);
                hiddenRepeaterStates.Add(r.enabled);
                r.enabled = false;
            }
        }

        private void HideCollidersUnder(Transform root)
        {
            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider col = colliders[i];
                if (col == null || hiddenRepeaterColliders.Contains(col))
                    continue;
                hiddenRepeaterColliders.Add(col);
                hiddenRepeaterColliderStates.Add(col.enabled);
                col.enabled = false;
            }
        }

        private static Transform CreateChildPivot(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            GameObject go = new GameObject(name);
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go.transform;
        }

        internal static Shader ResolveStandardDwsShader()
        {
            Shader dws = Shader.Find("Standard (DWS)");
            if (dws != null)
                return dws;

            T3PLLa38Rig t3Rig = T3PLLa38Rig.Instance;
            if (t3Rig.IsNotNull())
            {
                Renderer[] renderers = t3Rig.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    Material m = r.IsNotNull() ? r.sharedMaterial : null;
                    Shader sh = m.IsNotNull() ? m.shader : null;
                    if (sh.IsNotNull() && sh.name == "Standard (DWS)")
                        return sh;
                }
            }

            return Shader.Find("Standard");
        }

        internal static void ApplyDwsDefaults(Material m)
        {
            if (m == null)
                return;
            m.SetVector(WetnessBiasScaleId, Vector4.zero);
            m.SetFloat(GlossMapScaleId, 1f);
        }

        private bool CreateMaterials(string assetDir, out Dictionary<string, Material> lookup)
        {
            lookup = new Dictionary<string, Material>(StringComparer.Ordinal);
            Shader std = ResolveStandardDwsShader();
            if (std == null)
                return false;

            Texture2D albedo = LoadTexture(Path.Combine(assetDir, "funkpeil_housing_albedo.png"), false, false);
            Texture2D normal = LoadTexture(Path.Combine(assetDir, "funkpeil_housing_normal_dxt5nm.png"), true, false);
            Texture2D metGloss = LoadTexture(Path.Combine(assetDir, "funkpeil_housing_metgloss.png"), true, false);
            Texture2D ao = LoadTexture(Path.Combine(assetDir, "funkpeil_housing_ao.png"), true, false);
            Texture2D outerTex = LoadTexture(Path.Combine(assetDir, "funkpeil_outer_scale.png"), false, true);
            Texture2D roseTex = LoadTexture(Path.Combine(assetDir, "funkpeil_gyro_rose.png"), false, true);
            if (albedo == null || normal == null || metGloss == null || ao == null || outerTex == null || roseTex == null)
                return false;

            Material housingLight = BuildHousingMaterial(std, Color.white, albedo, normal, metGloss, ao);
            Material housingDarkGear = BuildHousingMaterial(std, new Color(0.86f, 0.86f, 0.88f), albedo, normal, metGloss, ao);
            Material housingDivider = BuildHousingMaterial(std, new Color(0.78f, 0.78f, 0.80f), albedo, normal, metGloss, ao);

            RegisterHousingAliases(lookup, housingLight, housingDarkGear, housingDivider);
            BuildDialAndNeedleMaterials(std, outerTex, roseTex, lookup);
            return true;
        }

        private Material BuildHousingMaterial(Shader std, Color tint, Texture2D albedo, Texture2D normal, Texture2D metGloss, Texture2D ao)
        {
            Material m = new Material(std);
            m.color = tint;
            m.mainTexture = albedo;
            m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 0.65f);
            m.EnableKeyword("_METALLICGLOSSMAP");
            m.SetTexture("_MetallicGlossMap", metGloss);
            m.SetFloat("_Glossiness", 0.5f);
            m.SetTexture("_OcclusionMap", ao);
            m.SetFloat("_OcclusionStrength", 0.85f);
            m.SetColor(EmissionColorId, Color.black);
            ApplyDwsDefaults(m);
            ownedMaterials.Add(m);
            return m;
        }

        private static void RegisterHousingAliases(Dictionary<string, Material> lookup, Material standard, Material darkGear, Material divider)
        {
            string[] lightNames = { "bracket_steel", "painted_grey_bowl", "painted_grey_flange", "gunmetal_bezel", "chrome_handwheel", "chrome_steel", "brass_collar", "brass_screw" };
            for (int i = 0; i < lightNames.Length; i++)
                lookup[lightNames[i]] = standard;
            lookup["dark_steel_gear"] = darkGear;
            lookup["inner_divider_dark"] = divider;
        }

        private void BuildDialAndNeedleMaterials(Shader std, Texture2D outerTex, Texture2D roseTex, Dictionary<string, Material> lookup)
        {
            outerDialMat = BuildEmissiveDialMaterial(std, outerTex, true);
            gyroRoseMat = BuildEmissiveDialMaterial(std, roseTex, false);
            needleCreamMat = BuildFlatNeedleMaterial(std, new Color(0.88f, 0.85f, 0.74f), 0.32f);
            needleRedMat = BuildFlatNeedleMaterial(std, new Color(0.82f, 0.24f, 0.17f), 0.36f);
            needleBlueMat = BuildFlatNeedleMaterial(std, new Color(0.22f, 0.46f, 0.73f), 0.36f);
            Material glassMat = BuildGlassMaterial(std);

            lookup["outer_dial_mat"] = outerDialMat;
            lookup["gyro_rose_mat"] = gyroRoseMat;
            lookup["needle_cream"] = needleCreamMat;
            lookup["red_indicator"] = needleRedMat;
            lookup["blue_indicator"] = needleBlueMat;
            lookup["glass_mat"] = glassMat;
        }

        private Material BuildGlassMaterial(Shader std)
        {
            Material template = FindT3InstrumentGlassTemplate();
            Material glassMat;
            if (template != null)
            {
                glassMat = new Material(template);
                glassMat.SetColor(EmissionColorId, Color.black);
            }
            else
            {
                glassMat = new Material(std);
                glassMat.color = new Color(0.83f, 0.88f, 0.90f, 0.055f);
                glassMat.SetOverrideTag("RenderType", "Transparent");
                glassMat.SetFloat("_Mode", 2f);
                glassMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                glassMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                glassMat.SetInt("_ZWrite", 0);
                glassMat.DisableKeyword("_ALPHATEST_ON");
                glassMat.DisableKeyword("_ALPHABLEND_ON");
                glassMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                glassMat.SetFloat("_Metallic", 0.0f);
                glassMat.SetFloat("_Glossiness", 0.80f);
                glassMat.SetColor(EmissionColorId, Color.black);
                glassMat.renderQueue = 3000;
                ApplyDwsDefaults(glassMat);
            }
            ownedMaterials.Add(glassMat);
            return glassMat;
        }

        private static Material FindT3InstrumentGlassTemplate()
        {
            T3PLLa38Rig t3Rig = T3PLLa38Rig.Instance;
            if (!t3Rig.IsNotNull())
                return null;
            Renderer[] renderers = t3Rig.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material found = FindNamedGlassMaterial(renderers[i]);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static Material FindNamedGlassMaterial(Renderer renderer)
        {
            if (!renderer.IsNotNull())
                return null;
            Material[] mats = renderer.sharedMaterials;
            if (mats == null)
                return null;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                string matName = m.IsNotNull() ? m.name : null;
                if (string.IsNullOrEmpty(matName))
                    continue;
                if (matName.IndexOf("T3_InstrumentGlass", StringComparison.OrdinalIgnoreCase) >= 0)
                    return m;
            }
            return null;
        }

        private Material BuildEmissiveDialMaterial(Shader std, Texture2D tex, bool cutout)
        {
            Material m = new Material(std);
            m.mainTexture = tex;
            m.SetFloat("_Metallic", 0.0f);
            m.SetFloat("_Glossiness", 0.26f);
            if (cutout)
            {
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.SetFloat("_Mode", 1f);
                m.SetFloat("_Cutoff", 0.45f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = 2450;
            }
            m.DisableKeyword(EmissionKeyword);
            m.SetTexture(EmissionMapId, tex);
            m.SetColor(EmissionColorId, Color.black);
            ApplyDwsDefaults(m);
            ownedMaterials.Add(m);
            return m;
        }

        private Material BuildFlatNeedleMaterial(Shader std, Color col, float smoothness)
        {
            Material m = new Material(std);
            m.color = col;
            m.SetFloat("_Metallic", 0.04f);
            m.SetFloat("_Glossiness", smoothness);
            m.DisableKeyword(EmissionKeyword);
            m.SetColor(EmissionColorId, Color.black);
            ApplyDwsDefaults(m);
            ownedMaterials.Add(m);
            return m;
        }

        private Texture2D LoadTexture(string path, bool linear, bool clampEdge)
        {
            if (!File.Exists(path))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!ImageConversion.LoadImage(tex, bytes))
            {
                Object.Destroy(tex);
                return null;
            }
            tex.wrapMode = clampEdge ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            tex.anisoLevel = 4;
            ownedTextures.Add(tex);
            return tex;
        }

        private bool LoadBinaryGroups(
            string binPath,
            Transform dialRoot,
            Transform wallDrive,
            Dictionary<string, Material> matLookup,
            bool showMountingFlange)
        {
            if (!File.Exists(binPath))
                return false;

            using (BinaryReader br = new BinaryReader(File.OpenRead(binPath), Encoding.UTF8))
            {
                byte[] magic = br.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != 'F' || magic[1] != 'P' || magic[2] != 'K' || magic[3] != '1')
                    return false;

                int groupCount = br.ReadInt32();
                for (int g = 0; g < groupCount; g++)
                    ReadGroupRecord(br, dialRoot, wallDrive, matLookup, showMountingFlange);
            }
            return true;
        }

        private void ReadGroupRecord(
            BinaryReader br,
            Transform dialRoot,
            Transform wallDrive,
            Dictionary<string, Material> matLookup,
            bool showMountingFlange)
        {
            string name = ReadUtf8String(br);
            bool isTilted = br.ReadByte() != 0;
            int vertCount = br.ReadInt32();

            Transform parent = ResolveGroupParent(name, isTilted, dialRoot, wallDrive, showMountingFlange);
            if (parent == null)
            {
                SkipGroupGeometry(br, vertCount);
                return;
            }

            Vector3[] pos = new Vector3[vertCount];
            Vector3[] norms = new Vector3[vertCount];
            Vector2[] uvs = new Vector2[vertCount];
            for (int i = 0; i < vertCount; i++)
            {
                pos[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                norms[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
            }

            int subCount = br.ReadInt32();
            Mesh mesh = new Mesh();
            ownedMeshes.Add(mesh);
            mesh.name = "Funkpeil_" + name;
            mesh.vertices = pos;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.subMeshCount = subCount;

            Material[] mats = new Material[subCount];
            for (int s = 0; s < subCount; s++)
            {
                string matName = ReadUtf8String(br);
                int idxCount = br.ReadInt32();
                int[] tris = new int[idxCount];
                for (int k = 0; k < idxCount; k++)
                    tris[k] = br.ReadUInt16();
                mesh.SetTriangles(tris, s);
                Material resolved;
                mats[s] = matLookup.TryGetValue(matName, out resolved) ? resolved : matLookup["bracket_steel"];
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            SpawnMeshObject(name, parent, mesh, mats, name == "GlassDisk");
        }

        private static void SkipGroupGeometry(BinaryReader br, int vertCount)
        {
            br.BaseStream.Seek((long)vertCount * 32L, SeekOrigin.Current);
            int subCount = br.ReadInt32();
            for (int s = 0; s < subCount; s++)
            {
                int matNameLen = br.ReadInt32();
                br.BaseStream.Seek((long)matNameLen, SeekOrigin.Current);
                int idxCount = br.ReadInt32();
                br.BaseStream.Seek((long)idxCount * 2L, SeekOrigin.Current);
            }
        }

        private static string ReadUtf8String(BinaryReader br)
        {
            int len = br.ReadInt32();
            byte[] bytes = br.ReadBytes(len);
            return Encoding.UTF8.GetString(bytes);
        }

        private Transform ResolveGroupParent(string name, Transform dialRoot)
        {
            if (name == "HandwheelAssembly")
                return handwheelPivot;
            if (name == "PeilzeigerNeedle")
                return needlePivot;
            if (name == "GyroRoseDisk")
                return rosePivot;
            return dialRoot;
        }

        private Transform ResolveGroupParent(string name, bool isTilted, Transform dialRoot, Transform wallDrive, bool showMountingFlange)
        {
            if (!isTilted)
                return name == "ShaftRod" || name == "WallFlange" ? wallDrive : null;

            return T3PLLa38DfMath.IsFunkpeilGroupVisibleInRecessedMount(name, showMountingFlange)
                ? ResolveGroupParent(name, dialRoot)
                : null;
        }

        private static Transform SpawnMeshObject(string name, Transform parent, Mesh mesh, Material[] mats, bool isGlass)
        {
            GameObject part = new GameObject(name);
            part.layer = InteriorLayer;
            part.transform.SetParent(parent, false);
            MeshFilter mf = part.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = part.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            if (isGlass)
            {
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return part.transform;
        }

        private void ConfigureColliderAndLighting(Transform radioRoom, Transform dialRoot, bool hasDeskPosition)
        {
            LightProbeProxyVolume roomLppv = radioRoom.GetComponentInChildren<LightProbeProxyVolume>(true);
            MeshRenderer[] mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                if (roomLppv != null)
                {
                    mrs[i].lightProbeUsage = LightProbeUsage.UseProxyVolume;
                    mrs[i].lightProbeProxyVolumeOverride = roomLppv.gameObject;
                }
            }

            GameObject wheelColGo = new GameObject(WheelColliderName);
            wheelColGo.layer = InteriorLayer;
            wheelColGo.transform.SetParent(dialRoot, false);
            BoxCollider bc = wheelColGo.AddComponent<BoxCollider>();
            // Keep the top of the hit box at the dial and extend its lower edge
            // to cover the Type II handwheel below the thick tabletop.
            float lowerExtension = hasDeskPosition ? 0.020f : 0f;
            bc.center = new Vector3(0f, -0.042f - lowerExtension * 0.5f, 0f);
            bc.size = new Vector3(0.340f, 0.112f + lowerExtension, 0.340f);
            bc.enabled = false;
            WheelCollider = bc;

            GameObject lightGo = new GameObject("Funkpeil_DialBacklight");
            lightGo.layer = InteriorLayer;
            lightGo.transform.SetParent(dialRoot, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.045f, 0f);
            dialLight = lightGo.AddComponent<Light>();
            dialLight.type = LightType.Point;
            dialLight.color = new Color(1.0f, 0.72f, 0.34f);
            dialLight.range = 0.20f;
            dialLight.intensity = 0f;
            dialLight.shadows = LightShadows.None;
            dialLight.cullingMask = 1 << InteriorLayer;

            GameObject underFillGo = new GameObject("Funkpeil_UnderDeskFillLight");
            underFillGo.layer = InteriorLayer;
            underFillGo.transform.SetParent(dialRoot, false);
            underFillGo.transform.localPosition = new Vector3(0f, -0.10f, -0.22f);
            Light underFill = underFillGo.AddComponent<Light>();
            underFill.type = LightType.Point;
            underFill.color = new Color(0.95f, 0.88f, 0.78f);
            underFill.range = 0.55f;
            underFill.intensity = 0.32f;
            underFill.shadows = LightShadows.None;
            underFill.cullingMask = 1 << InteriorLayer;
        }

        public void Update()
        {
            BindShipAndHeading();
            ApplyRoseRotation();
        }

        private void ApplyRoseRotation()
        {
            if (rosePivot != null)
                rosePivot.localRotation = Quaternion.Euler(0f, T3PLLa38DfMath.ComputeCompassRoseLocalYawDeg(cachedHeadingDeg), 0f);
        }

        private void BindShipAndHeading()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            PlayerShip ship = null;
            if (framework != null)
            {
                IPlayerShipProxy proxy = framework.GetInstance<IPlayerShipProxy>();
                ship = proxy != null ? proxy.CurrentShip : framework.GetInstance<PlayerShip>();
            }

            if (ship == null)
            {
                cachedShip = null;
                gyrocompass = null;
                return;
            }

            if (!ReferenceEquals(ship, cachedShip) || gyrocompass == null)
            {
                cachedShip = ship;
                gyrocompass = ship.GetDevice<Gyrocompass>();
            }

            bool hasGyro = gyrocompass != null;
            bool gyroEnabled = false;
            if (gyrocompass != null)
                gyroEnabled = gyrocompass.enabled;
            float gyroIndication = gyrocompass != null ? gyrocompass.Indication : 0f;
            T3PLLa38DfMath.ResolveCompassHeading(
                hasGyro,
                gyroEnabled,
                gyroIndication,
                ship.transform.eulerAngles.y,
                out cachedHeadingDeg);
        }

        internal void SetLoopAngle(float loopRelativeDeg)
        {
            currentLoopDeg = T3PLLa38DfMath.Normalize360(loopRelativeDeg);
            Quaternion rot = Quaternion.Euler(0f, currentLoopDeg, 0f);
            if (handwheelPivot != null)
                handwheelPivot.localRotation = rot;
            if (needlePivot != null)
                needlePivot.localRotation = rot;
        }

        internal void SetBacklight(float dialEmission, float pointIntensity)
        {
            SetBacklight(dialEmission, pointIntensity, new Color(1.0f, 0.76f, 0.40f));
        }

        internal void SetBacklight(float dialEmission, float pointIntensity, Color tint)
        {
            float clampedEmission = Mathf.Max(0f, dialEmission);
            bool lit = clampedEmission > 0.001f;
            Color dialGlow = lit ? tint * (clampedEmission * 0.72f) : Color.black;
            Color needleGlow = lit ? tint * (clampedEmission * 0.32f) : Color.black;

            ApplyMaterialEmission(outerDialMat, dialGlow, lit);
            ApplyMaterialEmission(gyroRoseMat, dialGlow, lit);
            ApplyMaterialEmission(needleCreamMat, needleGlow * 0.65f, lit);
            ApplyMaterialEmission(needleRedMat, needleGlow * 0.55f, lit);
            ApplyMaterialEmission(needleBlueMat, needleGlow * 0.45f, lit);
            if (dialLight != null)
            {
                dialLight.color = new Color(tint.r, Mathf.Clamp01(tint.g * 0.95f), Mathf.Clamp01(tint.b * 0.85f));
                dialLight.intensity = Mathf.Max(0f, pointIntensity);
            }
        }

        private static void ApplyMaterialEmission(Material mat, Color emissionColor, bool lit)
        {
            if (mat == null)
                return;
            if (lit)
                mat.EnableKeyword(EmissionKeyword);
            else
                mat.DisableKeyword(EmissionKeyword);
            mat.SetColor(EmissionColorId, emissionColor);
        }

        internal void RestoreRepeaterVisualsImmediate()
        {
            for (int i = 0; i < hiddenRepeaterRenderers.Count; i++)
            {
                Renderer r = hiddenRepeaterRenderers[i];
                if (r.IsNotNull())
                    r.enabled = hiddenRepeaterStates[i];
            }
            hiddenRepeaterRenderers.Clear();
            hiddenRepeaterStates.Clear();

            for (int i = 0; i < hiddenRepeaterColliders.Count; i++)
            {
                Collider col = hiddenRepeaterColliders[i];
                if (col.IsNotNull())
                    col.enabled = hiddenRepeaterColliderStates[i];
            }
            hiddenRepeaterColliders.Clear();
            hiddenRepeaterColliderStates.Clear();

            if (hiddenRepeater.IsNotNull())
                hiddenRepeater.enabled = hiddenRepeaterEnabled;
            hiddenRepeater = null;

            if (modifiedDeskRenderer.IsNotNull() && originalDeskMaterials != null)
                modifiedDeskRenderer.sharedMaterials = originalDeskMaterials;
            modifiedDeskRenderer = null;
            originalDeskMaterials = null;
        }

        public void OnDestroy()
        {
            if ((gameObject.hideFlags & HideFlags.DontSaveInBuild) == 0)
                return; // Legacy save copies do not own the original room visuals.
            RestoreRepeaterVisualsImmediate();

            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null)
                    Destroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();

            for (int i = 0; i < ownedTextures.Count; i++)
            {
                if (ownedTextures[i] != null)
                    Destroy(ownedTextures[i]);
            }
            ownedTextures.Clear();

            for (int i = 0; i < ownedMeshes.Count; i++)
            {
                if (ownedMeshes[i] != null)
                    Destroy(ownedMeshes[i]);
            }
            ownedMeshes.Clear();

            if (wallHits != null)
                Array.Clear(wallHits, 0, wallHits.Length);
        }
    }
}
