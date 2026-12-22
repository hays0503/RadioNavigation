using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Makes a stock scissor-arm wall lamp movable and switchable. The lamp is baked into shared
    /// interior meshes, so the stock copy is removed (carved out of the navigation table mesh, or
    /// clipped by the StubCutout shader in the radio room) and a standalone lamp built from the
    /// navigation table's geometry takes its place: one object per scissor link, pin, arm and shade,
    /// posed by <see cref="DeskLampLinkage"/> so the pantograph folds while the lamp swivels along
    /// the wall. Off and parked aside by default; nothing is saved.
    /// </summary>
    internal sealed class DeskLampRig : MonoBehaviour
    {
        private const int InteriorLayer = 23;
        private const float ReapplyIntervalSeconds = 0.5f;
        private const float WeldScale = 10000f;

        private static readonly int StubCutEnabledId = Shader.PropertyToID("_StubCutEnabled");
        private static readonly int StubObjToRadioId = Shader.PropertyToID("_StubObjToRadio");
        private static readonly int StubCutMinId = Shader.PropertyToID("_StubCutMin");
        private static readonly int StubCutMaxId = Shader.PropertyToID("_StubCutMax");
        private static readonly int StubWireCutEnabledId = Shader.PropertyToID("_StubWireCutEnabled");
        private static readonly int StubWireMinId = Shader.PropertyToID("_StubWireMin");
        private static readonly int StubWireMaxId = Shader.PropertyToID("_StubWireMax");

        private static readonly List<DeskLampRig> Active = new List<DeskLampRig>();
        private static Transform scannedInterior;
        private static Mesh[] partMeshes;

        private readonly DeskLampPartPose[] poses = new DeskLampPartPose[DeskLampLinkage.PartCount];
        private DeskLampSpec spec;
        private MeshRenderer stock;
        private MeshFilter stockFilter;
        private Mesh stockOriginalMesh;
        private Mesh carvedMesh;
        private Shader stubShader;
        private Material stockReplaced;
        private Material stockPatched;
        private Transform[] parts;
        private MeshRenderer[] partRenderers;
        private Vector3 foldAxis;
        private Vector3 swivelAxis;
        private Vector3 swivelPoint;
        private CachedShadowRefresh shadowRefresh;
        private Light bulb;
        private bool lit;
        private bool stowed = true;
        private bool rendered = true;
        private float swing = 1f;
        private float appliedSwing = -1f;
        private float nextReapplyTime;

        internal bool IsLit { get { return lit; } }
        internal bool IsStowed { get { return stowed; } }
        internal string SpecId { get { return spec != null ? spec.Id : string.Empty; } }

        /// <summary>Installs the lamps of this interior once; cheap no-op on later polls.</summary>
        internal static void EnsureInstalled(Transform interior)
        {
            if (interior == null || ReferenceEquals(interior, scannedInterior))
                return;
            scannedInterior = interior;
            RemoveAll();

            MeshRenderer[] matched = MatchStations(interior);
            MeshRenderer source = matched[0];
            StockMeshData data = source != null ? StockMeshData.TryRead(source.GetComponent<MeshFilter>().sharedMesh) : null;
            if (data == null)
            {
                if (source != null)
                    Debug.LogWarning("[RadioNav][DeskLamp] Lamp source mesh refused GPU readback; lamps left stock.");
                return;
            }

            List<int>[] split = SplitLampTriangles(data);
            partMeshes = BuildPartMeshes(data, split[0]);
            if (partMeshes == null)
            {
                Debug.LogWarning("[RadioNav][DeskLamp] Lamp geometry does not match the measured linkage; lamps left stock.");
                return;
            }

            for (int i = 0; i < matched.Length; i++)
            {
                if (matched[i] != null)
                    Create(interior, matched[i], DeskLampMath.Specs[i], i == 0 ? CreateCarvedSource(data, split[1]) : null);
            }
            Debug.Log("[RadioNav][DeskLamp] Installed " + Active.Count + " lamp(s), " + (split[0].Count / 3)
                + " lamp triangles in " + DeskLampLinkage.PartCount + " parts.");
        }

        private static MeshRenderer[] MatchStations(Transform interior)
        {
            MeshRenderer[] renderers = interior.GetComponentsInChildren<MeshRenderer>(true);
            var matched = new MeshRenderer[DeskLampMath.Specs.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                int index = MatchSpec(renderers[i]);
                if (index >= 0)
                    matched[index] = renderers[i];
            }
            return matched;
        }

        private static int MatchSpec(MeshRenderer renderer)
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                return -1;
            for (int i = 0; i < DeskLampMath.Specs.Length; i++)
            {
                DeskLampSpec s = DeskLampMath.Specs[i];
                if (s.MeshName != mesh.name || s.Slot >= mesh.subMeshCount)
                    continue;
                Vector3 c = mesh.GetSubMesh(s.Slot).bounds.center;
                return DeskLampMath.FindSpec(mesh.name, mesh.subMeshCount, c.x, c.y, c.z);
            }
            return -1;
        }

        /// <summary>Source submesh triangles split into [lamp, rest].</summary>
        private static List<int>[] SplitLampTriangles(StockMeshData data)
        {
            DeskLampSpec nav = DeskLampMath.Specs[0];
            List<int> triangles = data.ReadTriangles(DeskLampMath.SourceSlot);
            var lamp = new List<int>();
            var rest = new List<int>(triangles.Count);
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                bool inside = true;
                for (int k = 0; k < 3 && inside; k++)
                {
                    Vector3 p = data.Positions[triangles[i + k]];
                    inside = DeskLampMath.InBox(nav.PartMin, nav.PartMax, p.x, p.y, p.z);
                }
                List<int> target = inside ? lamp : rest;
                target.Add(triangles[i]);
                target.Add(triangles[i + 1]);
                target.Add(triangles[i + 2]);
            }
            return new[] { lamp, rest };
        }

        /// <summary>One mesh per linkage part, or null when the pieces do not match the measured lamp.</summary>
        private static Mesh[] BuildPartMeshes(StockMeshData data, List<int> lamp)
        {
            List<int>[] perPart = AssignPieces(data, lamp);
            if (perPart == null)
                return null;
            var meshes = new Mesh[perPart.Length];
            for (int i = 0; i < perPart.Length; i++)
                meshes[i] = data.CreateCompactMesh("RadioNav Desk Lamp " + DeskLampLinkage.PartNames[i], perPart[i]);
            return meshes;
        }

        /// <summary>Lamp triangles grouped by part through their connected piece's bounds centre.</summary>
        private static List<int>[] AssignPieces(StockMeshData data, List<int> lamp)
        {
            Dictionary<int, List<int>> pieces = ConnectedPieces(data, lamp);
            if (pieces.Count != DeskLampLinkage.ComponentCenters.Length)
                return null;
            var seen = new bool[DeskLampLinkage.ComponentCenters.Length];
            var perPart = new List<int>[DeskLampLinkage.PartCount];
            for (int i = 0; i < perPart.Length; i++)
                perPart[i] = new List<int>();
            foreach (List<int> piece in pieces.Values)
            {
                Vector3 c = PieceBounds(data, piece).center;
                int component = DeskLampLinkage.FindComponent(c.x, c.y, c.z);
                if (component < 0 || seen[component])
                    return null;
                seen[component] = true;
                perPart[DeskLampLinkage.ComponentPart[component]].AddRange(piece);
            }
            return perPart;
        }

        /// <summary>Triangles keyed by connected piece; vertices are welded by position (the mesh splits them at seams).</summary>
        private static Dictionary<int, List<int>> ConnectedPieces(StockMeshData data, List<int> lamp)
        {
            var weld = new Dictionary<Vector3Int, int>();
            var parent = new List<int>();
            var welded = new int[lamp.Count];
            for (int i = 0; i < lamp.Count; i++)
                welded[i] = WeldIndex(data.Positions[lamp[i]], weld, parent);
            for (int i = 0; i + 2 < lamp.Count; i += 3)
            {
                Union(parent, welded[i], welded[i + 1]);
                Union(parent, welded[i], welded[i + 2]);
            }
            var pieces = new Dictionary<int, List<int>>();
            for (int i = 0; i + 2 < lamp.Count; i += 3)
            {
                int root = Find(parent, welded[i]);
                List<int> piece;
                if (!pieces.TryGetValue(root, out piece))
                {
                    piece = new List<int>();
                    pieces.Add(root, piece);
                }
                piece.Add(lamp[i]);
                piece.Add(lamp[i + 1]);
                piece.Add(lamp[i + 2]);
            }
            return pieces;
        }

        private static int WeldIndex(Vector3 p, Dictionary<Vector3Int, int> weld, List<int> parent)
        {
            var key = new Vector3Int(Mathf.RoundToInt(p.x * WeldScale), Mathf.RoundToInt(p.y * WeldScale), Mathf.RoundToInt(p.z * WeldScale));
            int index;
            if (!weld.TryGetValue(key, out index))
            {
                index = parent.Count;
                parent.Add(index);
                weld.Add(key, index);
            }
            return index;
        }

        private static int Find(List<int> parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static void Union(List<int> parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb)
                parent[rb] = ra;
        }

        private static Bounds PieceBounds(StockMeshData data, List<int> piece)
        {
            var bounds = new Bounds(data.Positions[piece[0]], Vector3.zero);
            for (int i = 1; i < piece.Count; i++)
                bounds.Encapsulate(data.Positions[piece[i]]);
            return bounds;
        }

        private static Mesh CreateCarvedSource(StockMeshData data, List<int> sourceRest)
        {
            var lists = new List<int>[data.Source.subMeshCount];
            for (int i = 0; i < lists.Length; i++)
                lists[i] = i == DeskLampMath.SourceSlot ? sourceRest : data.ReadTriangles(i);
            Mesh carved = data.CreateMesh(data.Source.name + " (LampCut)", lists);
            carved.bounds = data.Source.bounds;
            return carved;
        }

        private static void RemoveAll()
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                if (Active[i].IsNotNull())
                    Object.DestroyImmediate(Active[i].gameObject);
            }
            Active.Clear();
            if (partMeshes != null)
            {
                for (int i = 0; i < partMeshes.Length; i++)
                    Object.Destroy(partMeshes[i]);
            }
            partMeshes = null;
        }

        private static void Create(Transform interior, MeshRenderer stockRenderer, DeskLampSpec lampSpec, Mesh carved)
        {
            Shader shader = null;
            if (!lampSpec.CarveMesh)
            {
                GameObject unusedPrefab;
                if (!T3PLLa38AssetLoader.TryLoadAssets(out unusedPrefab, out shader) || shader == null)
                    return;
            }
            var go = new GameObject("RadioNav_DeskLamp_" + lampSpec.Id);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = stockRenderer.gameObject.layer;
            go.transform.SetParent(stockRenderer.transform, false);
            DeskLampRig rig = go.AddComponent<DeskLampRig>();
            rig.Initialize(interior, stockRenderer, lampSpec, carved, shader);
            Active.Add(rig);
        }

        /// <summary>Installed lamp by spec id ("nav", "radio"), or null.</summary>
        internal static DeskLampRig Find(string id)
        {
            for (int i = 0; i < Active.Count; i++)
            {
                if (Active[i].IsNotNull() && Active[i].SpecId == id)
                    return Active[i];
            }
            return null;
        }

        /// <summary>Centre of the shade in its current pose (world space).</summary>
        internal Vector3 WorldCenter
        {
            get
            {
                Transform shade = parts != null ? parts[DeskLampLinkage.ShadePart] : null;
                return shade.IsNotNull() ? shade.TransformPoint(partMeshes[DeskLampLinkage.ShadePart].bounds.center) : transform.position;
            }
        }

        /// <summary>Nearest lamp whose parts the ray hits.</summary>
        internal static DeskLampRig Pick(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            DeskLampRig best = null;
            for (int i = 0; i < Active.Count; i++)
            {
                DeskLampRig rig = Active[i];
                float d;
                if (rig.IsNotNull() && rig.TryRaycast(ray, out d) && d < distance)
                {
                    best = rig;
                    distance = d;
                }
            }
            return best;
        }

        private void Initialize(Transform interior, MeshRenderer stockRenderer, DeskLampSpec lampSpec, Mesh carved, Shader shader)
        {
            spec = lampSpec;
            stock = stockRenderer;
            stockFilter = stockRenderer.GetComponent<MeshFilter>();
            stubShader = shader;
            foldAxis = ToVector(DeskLampLinkage.FoldAxis).normalized;
            swivelAxis = ToVector(DeskLampLinkage.SwivelAxis());
            swivelPoint = ToVector(DeskLampLinkage.Anchor(spec.SwivelLambda));

            if (carved != null)
            {
                carvedMesh = carved;
                stockOriginalMesh = stockFilter.sharedMesh;
                stockFilter.sharedMesh = carved;
            }

            Transform align = CreateAlign();
            CreateParts(align, LampMaterial(stockRenderer), stockRenderer);
            CreateBulb(parts[DeskLampLinkage.ShadePart]);

            ReapplyClip();
            ApplyPose();
            shadowRefresh = CachedShadowRefresh.Collect(interior, WorldCenter);
            // Drops the stock lamp from shadow maps cached before it was carved or clipped.
            shadowRefresh.Invalidate();
        }

        private static Material LampMaterial(MeshRenderer stockRenderer)
        {
            for (int i = 0; i < Active.Count; i++)
            {
                MeshRenderer first = Active[i].partRenderers?[0];
                if (first.IsNotNull())
                    return first.sharedMaterial;
            }
            return stockRenderer.sharedMaterials[DeskLampMath.SourceSlot];
        }

        private Transform CreateAlign()
        {
            var align = new GameObject("Align").transform;
            align.gameObject.layer = gameObject.layer;
            align.SetParent(transform, false);
            Quaternion yaw = Quaternion.AngleAxis(spec.AlignYawDeg, Vector3.up);
            Quaternion tilt = Quaternion.AngleAxis(spec.AlignTiltDeg, foldAxis);
            Vector3 wallMid = ToVector(DeskLampLinkage.WallMid());
            align.localRotation = yaw * tilt;
            align.localPosition = yaw * (wallMid - tilt * wallMid) + ToVector(spec.AlignOffset);
            return align;
        }

        private void CreateParts(Transform align, Material material, MeshRenderer stockRenderer)
        {
            parts = new Transform[DeskLampLinkage.PartCount];
            partRenderers = new MeshRenderer[DeskLampLinkage.PartCount];
            for (int i = 0; i < parts.Length; i++)
            {
                var go = new GameObject(DeskLampLinkage.PartNames[i]);
                go.layer = gameObject.layer;
                go.transform.SetParent(align, false);
                go.AddComponent<MeshFilter>().sharedMesh = partMeshes[i];
                MeshRenderer r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = stockRenderer.shadowCastingMode;
                r.receiveShadows = stockRenderer.receiveShadows;
                r.lightProbeUsage = stockRenderer.lightProbeUsage;
                r.reflectionProbeUsage = stockRenderer.reflectionProbeUsage;
                parts[i] = go.transform;
                partRenderers[i] = r;
            }
        }

        private void CreateBulb(Transform shade)
        {
            var bulbGo = new GameObject("Bulb");
            bulbGo.layer = InteriorLayer;
            bulbGo.transform.SetParent(shade, false);
            bulbGo.transform.localPosition = ToVector(DeskLampMath.LightPos);
            bulbGo.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            bulb = bulbGo.AddComponent<Light>();
            bulb.type = LightType.Spot;
            bulb.color = new Color(1f, 0.86f, 0.64f);
            bulb.range = 1.6f;
            bulb.spotAngle = 105f;
            bulb.intensity = 4.5f;
            bulb.shadows = LightShadows.None;
            // Movable things on the desk, the Enigma and its papers among them, are on "Interior".
            bulb.cullingMask = 1 << InteriorLayer | 1 << LayerMask.NameToLayer("Interior");
            bulb.enabled = false;
        }

        internal void ToggleLight()
        {
            lit = !lit;
            if (bulb.IsNotNull())
                bulb.enabled = lit;
        }

        internal void ToggleStowed()
        {
            stowed = !stowed;
        }

        internal string Tooltip(string langCode)
        {
            return DeskLampMath.FormatTooltip(langCode, lit, stowed);
        }

        /// <summary>Ray hit against the parts' bounds in their current pose.</summary>
        internal bool TryRaycast(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            if (parts == null || !rendered || !gameObject.activeInHierarchy)
                return false;
            for (int i = 0; i < parts.Length; i++)
            {
                float d;
                if (parts[i].IsNotNull() && RaycastPart(parts[i], partMeshes[i].bounds, ray, out d) && d < distance)
                    distance = d;
            }
            return distance < float.MaxValue;
        }

        private static bool RaycastPart(Transform part, Bounds bounds, Ray ray, out float distance)
        {
            distance = 0f;
            var local = new Ray(part.InverseTransformPoint(ray.origin), part.InverseTransformDirection(ray.direction));
            float localDistance;
            if (!bounds.IntersectRay(local, out localDistance))
                return false;
            distance = Vector3.Distance(ray.origin, part.TransformPoint(local.GetPoint(localDistance)));
            return true;
        }

        public void Update()
        {
            if (!stock.IsNotNull())
            {
                Object.Destroy(gameObject);
                return;
            }
            // The game culls interior rooms by toggling their renderers; the lamp follows the stock one.
            SetRendered(stock.enabled);
            swing = DeskLampMath.StepSwing(swing, stowed, Time.unscaledDeltaTime);
            if (ApplyPose())
                shadowRefresh.Invalidate();
            else
                shadowRefresh.Settle();
            if (Time.unscaledTime >= nextReapplyTime)
            {
                nextReapplyTime = Time.unscaledTime + ReapplyIntervalSeconds;
                ReapplyClip();
            }
        }

        private void SetRendered(bool visible)
        {
            if (visible == rendered)
                return;
            rendered = visible;
            for (int i = 0; i < partRenderers.Length; i++)
            {
                if (partRenderers[i].IsNotNull())
                    partRenderers[i].enabled = visible;
            }
        }

        /// <summary>Poses the linkage for the current swing; false when nothing changed.</summary>
        private bool ApplyPose()
        {
            if (Mathf.Approximately(swing, appliedSwing) || parts == null)
                return false;
            appliedSwing = swing;
            float eased = DeskLampMath.Ease(swing);
            DeskLampLinkage.Solve(spec.StowFoldDeg * eased, spec.FoldAnchorLambda, poses);
            Quaternion swivel = Quaternion.AngleAxis(spec.StowSwingDeg * eased, swivelAxis);
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].IsNotNull())
                    continue;
                DeskLampPartPose pose = poses[i];
                parts[i].localRotation = swivel * Quaternion.AngleAxis(pose.FoldDeg, foldAxis);
                parts[i].localPosition = swivelPoint + swivel * (new Vector3(pose.X, pose.Y, pose.Z) - swivelPoint);
            }
            return true;
        }

        /// <summary>
        /// Radio room: keeps the stock lamp clipped by a StubCutout box. The T3 rig may already use
        /// both boxes (receiver stub + wires); they are then merged into the cut box so the wire box
        /// can hold the lamp. Re-checked periodically because other rigs swap the stock materials.
        /// </summary>
        private void ReapplyClip()
        {
            if (spec.CarveMesh)
                return;
            Material[] mats = stock.sharedMaterials;
            if (spec.Slot >= mats.Length || mats[spec.Slot] == null || ReferenceEquals(mats[spec.Slot], stockPatched))
                return;

            Material current = mats[spec.Slot];
            Material patched = new Material(current) { name = current.name + " (LampCut)" };
            if (current.shader != stubShader)
            {
                patched.shader = stubShader;
                patched.SetFloat(StubCutEnabledId, 0f);
                patched.SetFloat(StubWireCutEnabledId, 0f);
                patched.SetMatrix(StubObjToRadioId, Matrix4x4.identity);
            }
            else
            {
                // The matrix is not a declared shader property, so the material copy drops it.
                patched.SetMatrix(StubObjToRadioId, current.GetMatrix(StubObjToRadioId));
            }
            AddLampBox(patched);

            if (stockPatched != null)
                Object.Destroy(stockPatched);
            stockReplaced = current;
            stockPatched = patched;
            mats[spec.Slot] = patched;
            stock.sharedMaterials = mats;
        }

        private void AddLampBox(Material m)
        {
            Vector3 lampMin, lampMax;
            BoxInClipSpace(m.GetMatrix(StubObjToRadioId), out lampMin, out lampMax);
            if (m.GetFloat(StubCutEnabledId) < 0.5f)
            {
                m.SetVector(StubCutMinId, lampMin);
                m.SetVector(StubCutMaxId, lampMax);
                m.SetFloat(StubCutEnabledId, 1f);
                m.SetFloat(StubWireCutEnabledId, 0f);
                return;
            }
            if (m.GetFloat(StubWireCutEnabledId) > 0.5f)
            {
                m.SetVector(StubCutMinId, Vector4.Min(m.GetVector(StubCutMinId), m.GetVector(StubWireMinId)));
                m.SetVector(StubCutMaxId, Vector4.Max(m.GetVector(StubCutMaxId), m.GetVector(StubWireMaxId)));
            }
            m.SetVector(StubWireMinId, lampMin);
            m.SetVector(StubWireMaxId, lampMax);
            m.SetFloat(StubWireCutEnabledId, 1f);
        }

        private void BoxInClipSpace(Matrix4x4 toClip, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = -min;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 p = new Vector3(
                    (corner & 1) == 0 ? spec.PartMin[0] : spec.PartMax[0],
                    (corner & 2) == 0 ? spec.PartMin[1] : spec.PartMax[1],
                    (corner & 4) == 0 ? spec.PartMin[2] : spec.PartMax[2]);
                Vector3 q = toClip.MultiplyPoint3x4(p);
                min = Vector3.Min(min, q);
                max = Vector3.Max(max, q);
            }
        }

        public void OnDestroy()
        {
            Active.Remove(this);
            shadowRefresh?.Settle();
            if (stockFilter.IsNotNull() && carvedMesh != null && ReferenceEquals(stockFilter.sharedMesh, carvedMesh))
                stockFilter.sharedMesh = stockOriginalMesh;
            if (carvedMesh != null)
                Object.Destroy(carvedMesh);
            if (stock.IsNotNull() && stockPatched != null)
            {
                Material[] mats = stock.sharedMaterials;
                if (spec.Slot < mats.Length && ReferenceEquals(mats[spec.Slot], stockPatched))
                {
                    mats[spec.Slot] = stockReplaced;
                    stock.sharedMaterials = mats;
                }
            }
            if (stockPatched != null)
                Object.Destroy(stockPatched);
        }

        private static Vector3 ToVector(float[] v)
        {
            return new Vector3(v[0], v[1], v[2]);
        }
    }
}
