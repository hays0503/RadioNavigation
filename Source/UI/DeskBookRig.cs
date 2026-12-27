using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Universal interactive 3D desk book MonoBehaviour:
    /// rests closed on a table, slides to the seated reader closed on click,
    /// swings open to the title spread on second click, flips left/right with
    /// Skyrim-style diagonal page curl, highlights and jumps to TOC chapters
    /// on hover/click, and closes cleanly on Esc without exiting the station.
    /// </summary>
    internal sealed class DeskBookRig : MonoBehaviour
    {
        internal const string ElektraSonneObjectName = "RadioNav_ElektraSonneBook";
        internal const string OkmBookObjectName = "RadioNav_OKMFunkunterlagen";
        internal const string AstroNavObjectName = "RadioNav_AstroNavBook";
        internal const string AlmanacObjectName = "RadioNav_NautischesJahrbuch";
        internal const string LogbookObjectName = "RadioNav_SightLogbook";
        internal const string SlideRuleManualObjectName = "RadioNav_SlideRuleManual";
        private const int InteriorLayer = 23;
        private const float DefaultReadingDistanceM = 0.255f;
        /// <summary>
        /// Closest reading distance. At ~0.13 m a 0.165 m page spans about the full screen height,
        /// i.e. the 1024 px page texture is shown roughly 1:1 - closer would only magnify blur.
        /// </summary>
        private const float MinReadingDistanceM = 0.13f;
        private const float MaxReadingDistanceM = 0.34f;
        /// <summary>Fraction of the distance one wheel notch (axis 0.1) moves the book.</summary>
        private const float ReadingZoomPerNotch = 0.12f;
        /// <summary>Extra height of a volume while it is being dragged across the desk.</summary>
        private const float DragLiftM = 0.012f;
        private const float ReadingDownOffsetM = 0.032f;

        private float readingDistanceM = DefaultReadingDistanceM;
        private float smoothReadingDistanceM = DefaultReadingDistanceM;
        private float handPanRightM;
        private float handPanUpM;
        private float smoothPanRightM;
        private float smoothPanUpM;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>();
        private readonly Dictionary<int, Texture2D> pageTexCache = new Dictionary<int, Texture2D>();
        private readonly List<int> evictScratch = new List<int>();
        private const string SharedPagesFolder = "common";
        private const int MaxCachedPages = 12;
        private const int CacheKeepRadiusPages = 4;

        /// <summary>
        /// Optional painter applied to a page right after it is loaded from disk (readable RGBA32).
        /// The observation logbook writes the current sextant series onto its blank forms this way.
        /// </summary>
        internal Action<int, Texture2D> PageDecorator;

        private string bookId;
        private string compiledDir;
        private string activeLangCode;
        private BookMetadata metadata;
        private BookNavigationState nav;

        private Vector3 restLocalPos;
        private Quaternion restLocalRot;
        private Vector3 restOpenLocalPos;
        private Quaternion restOpenLocalRot;
        private int switchHotkey;

        // Table desk (Navigation Table volumes). Elektra-Sonne never configures it: no stacking, no drag.
        private Vector3 closedDeskLocalPos;
        private Quaternion closedDeskLocalRot;
        private Vector3[] openSpots = new Vector3[0];
        private bool openPlacementPinned;
        private bool hasTableBounds;
        private NavigationTableBookLayout tableLayout;
        private int pileSlot;
        private float pileStepY;
        private int stackOrder;
        private static int stackCounter = 100;
        private float targetLiftY;
        private float smoothLiftY;
        private bool snapLift;
        private bool isDragged;
        private bool hasRememberedLayout;
        private bool rememberOpen;
        private Vector3 rememberClosedPos;
        private Quaternion rememberClosedRot;
        private int rememberOrder;
        private Transform innerRoot;
        private Transform frontCoverPivot;
        private GameObject closedSpineGo;
        private GameObject openSpineGo;
        private GameObject spineCreaseGo;
        private Transform leftBlockTf;
        private Transform leftPageTf;
        private Transform rightPageTf;
        private Transform turningPageTf;
        private Transform tocHighlightTf;

        private Collider closedBookCollider;
        private MeshCollider leftPageCollider;
        private MeshCollider rightPageCollider;
        private Renderer[] coverHighlightRenderers;
        private Mesh leftPageMesh;
        private Mesh rightPageMesh;
        private Vector3[] leftPageScratch;
        private Vector3[] rightPageScratch;
        private Mesh leftBlockMesh;
        private Mesh rightBlockMesh;
        private Vector3[] leftBlockScratch;
        private Vector3[] rightBlockScratch;
        private Mesh turningMesh;
        private Vector3[] turningScratch;
        private Mesh tocHighlightMesh;

        private Material frontCoverMat;
        private Material backCoverMat;
        private Material spineCreaseMat;
        private Material pageEdgeMat;
        private Material leftPageMat;
        private Material rightPageMat;
        private Material turnFrontMat;
        private Material turnBackMat;
        private Material tocHighlightMat;

        private AudioSource audioSource;
        private AudioClip pageFlipClip;
        private AudioClip coverClip;
        private int hoveredTocIndex = -1;
        private int lastAppliedLeftPage = -1;
        private int lastAppliedRightPage = -1;
        private int lastAppliedTurnFront = -1;
        private int lastAppliedTurnBack = -1;
        private float cachedLeftEdgeH = -1f;
        private float cachedRightEdgeH = -1f;
        private float cachedArchScale = -1f;

        internal bool IsReadingOrTransitioning
        {
            get { return nav?.IsActiveForReader == true; }
        }

        internal bool IsOpenInteractive
        {
            get { return nav?.IsOpenInteractive == true; }
        }

        internal bool IsLyingOpenOnDesk
        {
            get { return nav?.IsLyingOpenOnDesk == true; }
        }

        internal bool IsOpeningToReader
        {
            get
            {
                return nav != null
                    && (nav.State == DeskBookState.MovingToReader || nav.State == DeskBookState.OpeningCover);
            }
        }

        /// <summary>True while the book lies closed in its rest pose (on the pile).</summary>
        internal bool IsRestingClosed
        {
            get { return nav != null && nav.State == DeskBookState.RestingClosed; }
        }

        /// <summary>
        /// True while the book is out on the desk: lying open, or in hands / in transit between
        /// hands and its open place (it returns there when laid down).
        /// </summary>
        internal bool OccupiesDeskSpot
        {
            get
            {
                if (nav == null)
                    return false;
                DeskBookState st = nav.State;
                return st != DeskBookState.RestingClosed
                    && st != DeskBookState.ReturningToDesk
                    && st != DeskBookState.ClosingCover
                    && st != DeskBookState.ClosingCoverOnDesk;
            }
        }

        /// <summary>
        /// Makes this a Navigation Table volume: it starts in pile <paramref name="slot"/> (one
        /// <paramref name="stepY"/> per slot above the base pose), offers <paramref name="spots"/>
        /// as default open places and may be dragged within the tabletop of <paramref name="layout"/>.
        /// </summary>
        internal void ConfigureTableDesk(int slot, float stepY, Vector3[] spots, NavigationTableBookLayout layout)
        {
            pileSlot = Math.Max(0, slot);
            pileStepY = stepY;
            openSpots = spots ?? new Vector3[0];
            hasTableBounds = layout.TableMaxX > layout.TableMinX && layout.TableMaxZ > layout.TableMinZ;
            tableLayout = layout;
            ResetToDeskImmediate();
        }

        internal DeskBookState State
        {
            get { return nav != null ? nav.State : DeskBookState.RestingClosed; }
        }

        internal int CurrentSpread
        {
            get { return nav != null ? nav.CurrentSpread : 0; }
        }

        /// <summary>
        /// World point on the spread (or closed cover): <paramref name="u"/> -1..1 across, <paramref name="v"/>
        /// -1..1 bottom to top of the page.
        /// </summary>
        internal Vector3 GetSpreadPoint(float u, float v)
        {
            float spreadW = BookMeshBuilder.PageWidthM + BookMeshBuilder.CoverOverhangM;
            float coverT = nav != null ? BookNavigationState.SmoothStep(nav.CoverOpen01) : 0f;
            float innerX = innerRoot != null ? innerRoot.localPosition.x : 0f;
            float lo = innerX - spreadW * coverT;
            float hi = innerX + spreadW;
            float x = Mathf.Lerp(lo, hi, (u + 1f) * 0.5f);
            float z = v * BookMeshBuilder.PageHeightM * 0.5f;
            return transform.TransformPoint(new Vector3(x, BookMeshBuilder.CoverThicknessM * 2f, z));
        }

        internal int StackOrder
        {
            get { return stackOrder; }
        }

        /// <summary>Puts the volume on top of the desk stacking order (it lands over anything it overlaps).</summary>
        internal void BringToTop()
        {
            stackOrder = ++stackCounter;
        }

        /// <summary>Default places for the open spread, in preference order.</summary>
        internal Vector3[] OpenSpots
        {
            get { return openSpots; }
        }

        /// <summary>True once the reader has dragged the open spread somewhere: it keeps that place.</summary>
        internal bool OpenPlacementPinned
        {
            get { return openPlacementPinned; }
        }

        /// <summary>Chooses where the spread will lie once opened (only while the book rests closed).</summary>
        internal void SetOpenPlacement(Vector3 localPos)
        {
            if (IsRestingClosed)
                restOpenLocalPos = localPos;
        }

        /// <summary>
        /// Tabletop footprint (four x/z corners, parent space) where the book lies or will lie, the
        /// height it adds to a book stacked on it, and whether it supports others right now
        /// (only while resting on the desk, not while held or moving).
        /// </summary>
        internal void GetDeskFootprint(float[] corners, out float thickness, out bool support)
        {
            bool open = nav?.CoverOpen01 >= 0.5f;
            if (open)
                FillFootprint(restOpenLocalPos, restOpenLocalRot, OpenHalfSpanM, corners);
            else
                FillFootprint(closedDeskLocalPos, closedDeskLocalRot, ClosedHalfSpanM, corners);
            thickness = open ? NavigationTableBookMath.OpenStackStepY : NavigationTableBookMath.RestPileStepY;
            DeskBookState st = State;
            support = nav != null && !isDragged
                && (st == DeskBookState.RestingClosed || st == DeskBookState.RestingOpenOnDesk);
        }

        /// <summary>Footprint the open spread would have at <paramref name="pivot"/>.</summary>
        internal void GetOpenFootprintAt(Vector3 pivot, float[] corners)
        {
            FillFootprint(pivot, restOpenLocalRot, OpenHalfSpanM, corners);
        }

        /// <summary>Height above the base desk pose the stacking order puts this volume at.</summary>
        internal void SetStackLift(float liftY)
        {
            targetLiftY = liftY;
        }

        internal bool CanDragOnDesk
        {
            get { return hasTableBounds && (IsRestingClosed || IsLyingOpenOnDesk); }
        }

        /// <summary>Current desk pivot (parent space) of the closed volume or of the open spread.</summary>
        internal Vector3 DeskPivotLocal
        {
            get
            {
                Vector3 p = IsRestingClosed ? closedDeskLocalPos : restOpenLocalPos;
                p.y = transform.localPosition.y;
                return p;
            }
        }

        /// <summary>Moves the lying volume's pivot (x/z only) to <paramref name="desired"/>, kept on the tabletop.</summary>
        internal void MoveDeskPivot(Vector3 desired)
        {
            MoveDeskPivot(desired, false, 0f);
        }

        internal void MoveDeskPivot(Vector3 desired, bool ruleOnDesk, float ruleExtensionM)
        {
            if (!CanDragOnDesk)
                return;
            bool closed = IsRestingClosed;
            Vector3 target = closed ? closedDeskLocalPos : restOpenLocalPos;
            target.x = desired.x;
            target.z = desired.z;
            ClampDeskTarget(closed, ruleOnDesk, ruleExtensionM, ref target);
            if (closed)
            {
                closedDeskLocalPos = target;
            }
            else
            {
                restOpenLocalPos = target;
                openPlacementPinned = true;
            }
        }

        internal void EnforceTableBounds(bool ruleOnDesk, float ruleExtensionM)
        {
            if (!CanDragOnDesk || isDragged)
                return;
            bool closed = IsRestingClosed;
            Vector3 target = closed ? closedDeskLocalPos : restOpenLocalPos;
            ClampDeskTarget(closed, ruleOnDesk, ruleExtensionM, ref target);
            if (closed)
                closedDeskLocalPos = target;
            else
                restOpenLocalPos = target;
        }

        private void ClampDeskTarget(bool closed, bool ruleOnDesk, float ruleExtensionM, ref Vector3 target)
        {
            Quaternion rot = closed ? closedDeskLocalRot : restOpenLocalRot;
            float hx = closed ? ClosedHalfSpanM : OpenHalfSpanM;
            Vector3 ax = rot * new Vector3(hx, 0f, 0f);
            Vector3 az = rot * new Vector3(0f, 0f, PageHalfLengthM);
            float ex = Mathf.Abs(ax.x) + Mathf.Abs(az.x);
            float ez = Mathf.Abs(ax.z) + Mathf.Abs(az.z);
            NavigationTableBookMath.ClampPivotToTable(tableLayout, ex, ez, ref target.x, ref target.z, ruleOnDesk, ruleExtensionM);
        }

        /// <summary>Lifts the volume a little while it is carried across the desk.</summary>
        internal void SetDragged(bool dragged)
        {
            isDragged = dragged;
            if (dragged)
                BringToTop();
        }

        private static float ClosedHalfSpanM
        {
            get { return (BookMeshBuilder.PageWidthM + BookMeshBuilder.CoverOverhangM) * 0.5f; }
        }

        private static float OpenHalfSpanM
        {
            get { return BookMeshBuilder.PageWidthM + BookMeshBuilder.CoverOverhangM; }
        }

        private static float PageHalfLengthM
        {
            get { return BookMeshBuilder.PageHeightM * 0.5f + BookMeshBuilder.CoverRimM; }
        }

        /// <summary>Book-local rectangle +-halfX (across the spread) by +-page half length, as parent-space x/z corners.</summary>
        private static void FillFootprint(Vector3 pivot, Quaternion rot, float halfX, float[] c)
        {
            Vector3 ax = rot * new Vector3(halfX, 0f, 0f);
            Vector3 az = rot * new Vector3(0f, 0f, PageHalfLengthM);
            c[0] = pivot.x + ax.x + az.x; c[1] = pivot.z + ax.z + az.z;
            c[2] = pivot.x - ax.x + az.x; c[3] = pivot.z - ax.z + az.z;
            c[4] = pivot.x - ax.x - az.x; c[5] = pivot.z - ax.z - az.z;
            c[6] = pivot.x + ax.x - az.x; c[7] = pivot.z + ax.z - az.z;
        }

        /// <summary>Digit shown in the pile tooltip for switching to this volume at the station (0 = none).</summary>
        internal int SwitchHotkey
        {
            get { return switchHotkey; }
            set { switchHotkey = value; }
        }

        /// <summary>
        /// Leaving the station: back to the pile, remembering whether the volume was out on the desk
        /// (in hands or lying open) so the next visit lays it out again at the same spot and spread.
        /// </summary>
        internal void ReturnToPileRememberingLayout()
        {
            hasRememberedLayout = true;
            rememberOpen = OccupiesDeskSpot;
            rememberClosedPos = closedDeskLocalPos;
            rememberClosedRot = closedDeskLocalRot;
            rememberOrder = stackOrder;
            ResetToDeskImmediate();
        }

        /// <summary>
        /// Puts a remembered volume back where it lay when the station was left (closed place,
        /// stacking order, open on its spread place) without animation; false when nothing to restore.
        /// </summary>
        internal bool RestoreDeskLayout()
        {
            if (!hasRememberedLayout || nav == null)
                return false;
            hasRememberedLayout = false;
            closedDeskLocalPos = rememberClosedPos;
            closedDeskLocalRot = rememberClosedRot;
            stackOrder = rememberOrder;
            snapLift = true;
            if (rememberOpen && nav.ForceOpenOnDesk())
                ApplyVisualState(true);
            return true;
        }

        internal string ActiveLangCode
        {
            get { return activeLangCode ?? "en"; }
        }

        internal static DeskBookRig InstallOnRadioDesk(
            Transform radioRoom,
            T3StubCutoutBoxes t3Boxes,
            float t3FrontSignZ,
            bool okm = false)
        {
            if (radioRoom == null)
                return null;

            Vector3 wallDir = new Vector3(0f, 0f, t3FrontSignZ < 0f ? 1f : -1f);
            Vector3 deskRight = Vector3.Cross(Vector3.up, wallDir).normalized;

            string interior = radioRoom.gameObject.scene.name;
            bool typeVII = radioRoom.name == "Radio Room" && radioRoom.Find("Desk (2)") != null &&
                (interior == "Type VIIB Interior" || interior == "Type VIIC Interior" ||
                 interior == "Type VIIC41 Interior" || interior == "Type VIIC/41 Interior");

            Vector3 anchor;
            float deskY;
            if (t3Boxes.HasDeskPosition)
            {
                anchor = new Vector3(t3Boxes.DeskX, t3Boxes.DeskY, t3Boxes.DeskZ);
                deskY = t3Boxes.DeskY;
            }
            else
            {
                anchor = new Vector3(t3Boxes.MountX, t3Boxes.MinY - 0.14f, t3Boxes.MountZ);
                deskY = anchor.y;
            }

            if (typeVII)
            {
                // Staggered upright pair on the open left wing of Desk (2), left of the
                // cipher sheet and below Walzenkasten — visible and clickable from the Enigma stool.
                float y = .6728f + BookMeshBuilder.CoverThicknessM + .0015f;
                Vector3 rest = okm
                    ? new Vector3(1.732f, y + .0185f, 7.724f)
                    : new Vector3(1.778f, y, 7.722f);
                Quaternion restAngle = Quaternion.LookRotation(wallDir, Vector3.up) *
                    Quaternion.Euler(0f, okm ? -92f : -88f, 0f);
                return InstallOnParent(radioRoom, okm ? "okm-funkunterlagen" : "elektra-sonne",
                    okm ? OkmBookObjectName : ElektraSonneObjectName,
                    rest, restAngle, rest, restAngle);
            }

            // Place cleanly on the open green desk to the left of Funkpeil.
            Vector3 pos = anchor - deskRight * 0.36f - wallDir * 0.02f;
            pos.y = deskY + BookMeshBuilder.CoverThicknessM + 0.0015f;
            Quaternion rot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, 14f, 0f);

            // When laid open on the desk (34 cm spread), shift slightly left so it sits clear of the sunken compass.
            Vector3 openPos = anchor - deskRight * 0.47f - wallDir * 0.01f;
            openPos.y = deskY + BookMeshBuilder.CoverThicknessM + 0.0015f;
            Quaternion openRot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, 8f, 0f);

            if (okm)
            {
                pos -= deskRight * 0.235f;
                rot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, -4f, 0f);
                return InstallOnParent(radioRoom, "okm-funkunterlagen", OkmBookObjectName, pos, rot, openPos, openRot);
            }
            return InstallOnParent(radioRoom, "elektra-sonne", ElektraSonneObjectName, pos, rot, openPos, openRot);
        }

        internal static DeskBookRig InstallOnParent(
            Transform parent,
            string targetBookId,
            string objectName,
            Vector3 restPos,
            Quaternion restRot,
            Vector3 openPos,
            Quaternion openRot)
        {
            if (parent == null || string.IsNullOrEmpty(targetBookId) || string.IsNullOrEmpty(objectName))
                return null;

            DestroyExisting(parent, objectName);

            string compiledRoot = ResolveCompiledDirectory(targetBookId);
            if (string.IsNullOrEmpty(compiledRoot))
                return null;

            GameObject go = new GameObject(objectName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            OcclusionExemptRenderers.Attach(go);
            go.transform.localPosition = restPos;
            go.transform.localRotation = restRot;

            DeskBookRig rig = go.AddComponent<DeskBookRig>();
            if (!rig.Build(targetBookId, compiledRoot, restPos, restRot, openPos, openRot))
            {
                go.SetActive(false);
                Object.Destroy(go);
                return null;
            }
            return rig;
        }

        internal Renderer[] GetCoverHighlightRenderers()
        {
            if (coverHighlightRenderers == null || coverHighlightRenderers.Length == 0)
                return new Renderer[0];
            List<Renderer> live = new List<Renderer>(coverHighlightRenderers.Length);
            for (int i = 0; i < coverHighlightRenderers.Length; i++)
            {
                if (coverHighlightRenderers[i].IsNotNull())
                    live.Add(coverHighlightRenderers[i]);
            }
            return live.ToArray();
        }

        internal static void DestroyExisting(Transform parent, string objectName)
        {
            if (parent == null)
                return;
            Transform stale = parent.Find(objectName);
            if (stale != null)
            {
                stale.gameObject.SetActive(false);
                Object.Destroy(stale.gameObject);
            }
        }

        internal static string ResolveCompiledDirectory(string targetBookId)
        {
            string dir = ModPaths.Combine("Books", targetBookId, "compiled");
            if (Directory.Exists(dir))
                return dir;
            if (WarnOnce.ShouldLog("DeskBookRig.MissingCompiled." + targetBookId))
                Debug.LogWarning("[RadioNav][Book] Compiled book folder missing: " + dir);
            return null;
        }

        private bool Build(
            string targetBookId,
            string compiledRoot,
            Vector3 deskPos,
            Quaternion deskRot,
            Vector3 openDeskPos,
            Quaternion openDeskRot)
        {
            bookId = targetBookId;
            compiledDir = compiledRoot;
            restLocalPos = deskPos;
            restLocalRot = deskRot;
            closedDeskLocalPos = deskPos;
            closedDeskLocalRot = deskRot;
            restOpenLocalPos = openDeskPos;
            restOpenLocalRot = openDeskRot;

            string langCode = BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage());
            if (!LoadLanguage(langCode))
                return false;

            BuildMaterials();
            BuildHierarchy();
            BuildAudio();
            ApplyVisualState(true);
            return true;
        }

        private bool LoadLanguage(string langCode)
        {
            string langDir = Path.Combine(compiledDir, langCode);
            string metaPath = Path.Combine(langDir, "meta.json");
            if (!File.Exists(metaPath))
            {
                langCode = "en";
                langDir = Path.Combine(compiledDir, langCode);
                metaPath = Path.Combine(langDir, "meta.json");
                if (!File.Exists(metaPath))
                    return false;
            }

            BookMetadata parsed;
            try
            {
                parsed = BookMetadataParser.Parse(File.ReadAllText(metaPath));
            }
            catch (Exception e)
            {
                // An unreadable or malformed meta.json keeps the current
                // language instead of breaking the book. StepBook retries every
                // frame, so warn once per file.
                if (WarnOnce.ShouldLog("DeskBookRig.Meta:" + metaPath))
                    Debug.LogWarning("[RadioNav][Book] cannot read " + metaPath + ": " + e.Message);
                return false;
            }
            if (parsed == null)
                return false;

            ClearPageTextureCache();
            activeLangCode = langCode;
            metadata = parsed;
            if (nav == null || nav.SpreadCount != parsed.SpreadCount)
                nav = new BookNavigationState(parsed.SpreadCount);

            if (frontCoverMat != null)
            {
                Texture2D coverTex = LoadTexture(Path.Combine(compiledDir, "cover_" + langCode + ".png"), false, true);
                if (coverTex != null)
                    frontCoverMat.mainTexture = coverTex;
                ApplyCoverSurfaceMaps(frontCoverMat, "cover_" + langCode);
            }
            lastAppliedLeftPage = -1;
            lastAppliedRightPage = -1;
            lastAppliedTurnFront = -1;
            lastAppliedTurnBack = -1;
            return true;
        }

        private void BuildMaterials()
        {
            Shader std = FunkpeilCompassRig.ResolveStandardDwsShader();
            Texture2D frontTex = LoadTexture(Path.Combine(compiledDir, "cover_" + activeLangCode + ".png"), false, true);
            Texture2D backTex = LoadTexture(Path.Combine(compiledDir, "cover_back.png"), false, true);
            Texture2D edgeTex = LoadTexture(Path.Combine(compiledDir, "page_edge.png"), false, true);

            // Cloth + hot-foil covers: Tools/build_cover_pbr.py derives a normal map (weave and
            // debossed foil) and a metallic/smoothness map (foil = metal) from each cover albedo.
            frontCoverMat = MakeStandardMat(std, frontTex, CoverClothSmoothness, 0f);
            backCoverMat = MakeStandardMat(std, backTex, CoverClothSmoothness, 0f);
            ApplyCoverSurfaceMaps(frontCoverMat, "cover_" + activeLangCode);
            ApplyCoverSurfaceMaps(backCoverMat, "cover_back");
            spineCreaseMat = MakeStandardMat(std, null, 0.05f, 0f);
            spineCreaseMat.color = new Color(0.24f, 0.19f, 0.15f);
            pageEdgeMat = MakeStandardMat(std, edgeTex, 0.10f, 0f);
            leftPageMat = MakePageMat(std);
            rightPageMat = MakePageMat(std);
            turnFrontMat = MakePageMat(std);
            turnBackMat = MakePageMat(std);
            tocHighlightMat = MakeHighlightMat();
        }

        private Material MakeStandardMat(Shader shader, Texture2D albedo, float smoothness, float metallic)
        {
            Material mat = new Material(shader);
            mat.mainTexture = albedo;
            mat.color = Color.white;
            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(mat);
            ownedMaterials.Add(mat);
            return mat;
        }

        /// <summary>Plain book-cloth smoothness used when a cover has no generated metallic/smoothness map.</summary>
        private const float CoverClothSmoothness = 0.27f;

        /// <summary>Uncoated paper: roughness ~0.9, a dielectric with no self-illumination.</summary>
        private const float PaperSmoothness = 0.10f;

        private static readonly Color PageTint = new Color(0.92f, 0.90f, 0.87f);

        /// <summary>
        /// Binds the cover's generated normal (RGB + opaque alpha, linear) and metallic/smoothness maps, the same
        /// Standard (DWS) keyword set the Funkpeil housing uses in game. Missing files keep plain cloth.
        /// </summary>
        private void ApplyCoverSurfaceMaps(Material mat, string coverName)
        {
            Texture2D normal = LoadSurfaceMap(Path.Combine(compiledDir, coverName + "_normal.png"), true);
            if (normal != null)
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1f);
            }
            Texture2D metGloss = LoadSurfaceMap(Path.Combine(compiledDir, coverName + "_metgloss.png"), false);
            if (metGloss != null)
            {
                mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetTexture("_MetallicGlossMap", metGloss);
                mat.SetFloat("_GlossMapScale", 1f);
            }
        }

        /// <summary>Linear data map, block-compressed on the GPU after load.</summary>
        private Texture2D LoadSurfaceMap(string path, bool highQuality)
        {
            Texture2D tex = LoadTexture(path, true, true);
            if (tex == null)
                return null;
            tex.Compress(highQuality);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>
        /// Paper brightness factor at full reading pose. Held under the station lamp the page
        /// rendered at 244/255 with the pale print at ~175-215 (measured 2026-12-08), i.e. squeezed
        /// into the tonemapper shoulder; dimming the paper in hands brings the print back out.
        /// </summary>
        internal const float HeldPageBrightness = 0.68f;

        private float appliedPageBrightness = -1f;

        private Material MakePageMat(Shader shader)
        {
            Material mat = new Material(shader);
            mat.color = PageTint;
            mat.SetFloat("_Glossiness", PaperSmoothness);
            mat.SetFloat("_Metallic", 0f);
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(mat);
            ownedMaterials.Add(mat);
            return mat;
        }

        private Material MakeHighlightMat()
        {
            Shader uiShader = Shader.Find("Sprites/Default");
            if (!uiShader.IsNotNull())
                uiShader = FunkpeilCompassRig.ResolveStandardDwsShader();
            Material mat = new Material(uiShader);
            mat.color = new Color(0.82f, 0.50f, 0.08f, 0.36f);
            mat.renderQueue = 3050;
            ownedMaterials.Add(mat);
            return mat;
        }

        private void BuildHierarchy()
        {
            float pw = BookMeshBuilder.PageWidthM;
            float ph = BookMeshBuilder.PageHeightM;
            float sideOh = BookMeshBuilder.CoverOverhangM;
            float vertOh = BookMeshBuilder.CoverRimM;
            float ct = BookMeshBuilder.CoverThicknessM;
            float bt = BookMeshBuilder.MaxBlockThicknessM;

            GameObject innerGo = CreateChild(transform, "BookInner");
            innerRoot = innerGo.transform;

            Mesh closedSpineMesh = RegisterMesh(BookMeshBuilder.CreateClosedSpineMesh(ph, vertOh, bt, ct));
            closedSpineGo = CreateMeshPart(innerRoot, "CoverSpineClosed", closedSpineMesh, backCoverMat, false);

            Mesh openSpineMesh = RegisterMesh(BookMeshBuilder.CreateOpenSpineMesh(ph, vertOh, ct));
            openSpineGo = CreateMeshPart(innerRoot, "CoverSpineOpen", openSpineMesh, backCoverMat, false);

            Mesh creaseMesh = RegisterMesh(BookMeshBuilder.CreateSpineCreaseMesh(ph));
            spineCreaseGo = CreateMeshPart(innerRoot, "SpineCrease", creaseMesh, spineCreaseMat, false);
            spineCreaseGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            Mesh backMesh = RegisterMesh(BookMeshBuilder.CreateCoverMesh(pw, ph, sideOh, vertOh, ct, false));
            GameObject backGo = CreateMeshPart(innerRoot, "CoverBack", backMesh, backCoverMat, false);

            GameObject frontPivotGo = CreateChild(innerRoot, "FrontCoverPivot");
            frontCoverPivot = frontPivotGo.transform;
            Mesh frontMesh = RegisterMesh(BookMeshBuilder.CreateCoverMesh(pw, ph, sideOh, vertOh, ct, true));
            GameObject frontGo = CreateMeshPart(frontCoverPivot, "CoverFront", frontMesh, frontCoverMat, true);
            MeshRenderer frontRenderer = frontGo.GetComponent<MeshRenderer>();
            frontRenderer.sharedMaterials = new[] { frontCoverMat, backCoverMat };
            closedBookCollider = frontGo.GetComponent<Collider>();
            coverHighlightRenderers = new Renderer[]
            {
                frontRenderer,
                backGo.GetComponent<MeshRenderer>(),
                closedSpineGo.GetComponent<MeshRenderer>()
            };

            leftBlockMesh = RegisterMesh(BookMeshBuilder.CreateFannedPageBlockMesh(pw, ph, true, out leftBlockScratch));
            leftBlockTf = CreateMeshPart(innerRoot, "PageBlockLeft", leftBlockMesh, pageEdgeMat, false).transform;

            rightBlockMesh = RegisterMesh(BookMeshBuilder.CreateFannedPageBlockMesh(pw, ph, false, out rightBlockScratch));
            _ = CreateMeshPart(innerRoot, "PageBlockRight", rightBlockMesh, pageEdgeMat, false);

            int staticVertCount = (BookMeshBuilder.StaticSegX + 1) * (BookMeshBuilder.StaticSegY + 1);
            leftPageScratch = new Vector3[staticVertCount];
            rightPageScratch = new Vector3[staticVertCount];

            leftPageMesh = RegisterMesh(BookMeshBuilder.CreateStaticPageMesh(pw, ph, true));
            GameObject leftPgGo = CreateMeshPart(innerRoot, "PageLeftStatic", leftPageMesh, leftPageMat, true);
            leftPageTf = leftPgGo.transform;
            leftPageCollider = leftPgGo.GetComponent<MeshCollider>();

            rightPageMesh = RegisterMesh(BookMeshBuilder.CreateStaticPageMesh(pw, ph, false));
            GameObject rightPgGo = CreateMeshPart(innerRoot, "PageRightStatic", rightPageMesh, rightPageMat, true);
            rightPageTf = rightPgGo.transform;
            rightPageCollider = rightPgGo.GetComponent<MeshCollider>();

            turningMesh = RegisterMesh(BookMeshBuilder.CreateTurningPageMesh(pw, ph));
            int vertCount = (BookMeshBuilder.TurningSegX + 1) * (BookMeshBuilder.TurningSegY + 1) * 2;
            turningScratch = new Vector3[vertCount];
            GameObject turnGo = CreateChild(innerRoot, "PageTurning");
            turningPageTf = turnGo.transform;
            turnGo.AddComponent<MeshFilter>().sharedMesh = turningMesh;
            MeshRenderer turnMr = turnGo.AddComponent<MeshRenderer>();
            turnMr.sharedMaterials = new[] { turnFrontMat, turnBackMat };
            turnMr.shadowCastingMode = ShadowCastingMode.Off;

            tocHighlightMesh = RegisterMesh(new Mesh { name = "TocHighlight" });
            GameObject hlGo = CreateMeshPart(innerRoot, "TocHighlight", tocHighlightMesh, tocHighlightMat, false);
            tocHighlightTf = hlGo.transform;
            hlGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            hlGo.SetActive(false);
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0f;
            audioSource.playOnAwake = false;
            audioSource.volume = 0.28f;
            pageFlipClip = CreatePaperRustleClip("BookPageFlip", 0.16f, 0.35f, 1800f);
            coverClip = CreatePaperRustleClip("BookCoverMove", 0.22f, 0.55f, 650f);
        }

        private static AudioClip CreatePaperRustleClip(string clipName, float durationSec, float peakGain, float lowpassHz)
        {
            const int sampleRate = 22050;
            int samples = Math.Max(256, (int)(sampleRate * durationSec));
            float[] data = new float[samples];
            uint state = clipName.Length > 10 ? 2463534242u : 1357924681u;
            float alpha = Mathf.Clamp01((2f * Mathf.PI * lowpassHz) / (sampleRate + 2f * Mathf.PI * lowpassHz));
            float prev = 0f;
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                float white = ((state & 0xFFFFu) / 32768f) - 1f;
                float hp = white - prev * 0.72f;
                prev = white;
                lp += alpha * (hp - lp);
                float t = (float)i / samples;
                float env = Mathf.Sin(t * Mathf.PI) * (1f - 0.35f * t);
                data[i] = lp * env * peakGain;
            }
            AudioClip clip = AudioClip.Create(clipName, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        internal void StepBook(float dt, UnityEngine.Camera readerCam)
        {
            if (nav == null)
                return;

            string desiredLang = BookNavigationState.ResolveLanguageCode(GameLanguageResolver.GetCurrentLanguage());
            if (!string.Equals(desiredLang, activeLangCode, StringComparison.Ordinal))
                LoadLanguage(desiredLang);

            float clampedDt = Mathf.Clamp(dt, 0f, 0.05f);
            float panLerp = 1f - Mathf.Exp(-24f * clampedDt);
            smoothPanRightM = Mathf.Lerp(smoothPanRightM, handPanRightM, panLerp);
            smoothPanUpM = Mathf.Lerp(smoothPanUpM, handPanUpM, panLerp);
            smoothReadingDistanceM = Mathf.Lerp(smoothReadingDistanceM, readingDistanceM, 1f - Mathf.Exp(-14f * clampedDt));
            float liftGoal = targetLiftY + (isDragged ? DragLiftM : 0f);
            smoothLiftY = snapLift ? liftGoal : Mathf.Lerp(smoothLiftY, liftGoal, 1f - Mathf.Exp(-16f * clampedDt));
            snapLift = false;
            BookStepResult step = nav.Step(clampedDt);
            if (step.StartedCoverOpen || step.StartedCoverClose)
                PlayClip(coverClip);
            if (step.StartedPageFlip)
                PlayClip(pageFlipClip);

            UpdatePoseTransform(readerCam);
            ApplyVisualState(step.VisualPagesChanged || step.CompletedPageFlip);
        }

        /// <summary>
        /// Distance at which this volume blocks <paramref name="ray"/> while it is out of the pile
        /// (in hands, moving, or lying open), including the spine gap that the page colliders miss.
        /// </summary>
        internal bool TryOccluderDistance(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            if (nav == null || nav.State == DeskBookState.RestingClosed || innerRoot == null)
                return false;
            float spreadW = BookMeshBuilder.PageWidthM + BookMeshBuilder.CoverOverhangM;
            float innerX = innerRoot.localPosition.x;
            float coverT = BookNavigationState.SmoothStep(nav.CoverOpen01);
            Vector3 o = transform.InverseTransformPoint(ray.origin);
            Vector3 d = transform.InverseTransformDirection(ray.direction);
            float t;
            if (!NavigationTableBookMath.TryHitBookFootprint(
                    o.x, o.y, o.z, d.x, d.y, d.z,
                    innerX - spreadW * coverT, innerX + spreadW,
                    BookMeshBuilder.PageHeightM * 0.5f + BookMeshBuilder.CoverRimM,
                    out t))
                return false;
            distance = Vector3.Distance(ray.origin, transform.TransformPoint(o + d * t));
            return true;
        }

        internal bool TryRaycastDistance(Ray ray, out float hitDistance)
        {
            hitDistance = float.MaxValue;
            if (nav == null)
                return false;

            if (nav.State == DeskBookState.RestingClosed || nav.State == DeskBookState.ClosedInHand)
            {
                RaycastHit hit;
                if (closedBookCollider.IsNotNull() && closedBookCollider.Raycast(ray, out hit, 2.5f))
                {
                    hitDistance = hit.distance;
                    return true;
                }
                return false;
            }

            if (!nav.IsOpenInteractive)
                return false;

            bool any = false;
            RaycastHit leftHit;
            if (leftPageCollider.IsNotNull() && leftPageCollider.Raycast(ray, out leftHit, 2.5f))
            {
                hitDistance = leftHit.distance;
                any = true;
            }
            RaycastHit rightHit;
            if (rightPageCollider.IsNotNull() && rightPageCollider.Raycast(ray, out rightHit, 2.5f)
                && rightHit.distance < hitDistance)
            {
                hitDistance = rightHit.distance;
                any = true;
            }
            return any;
        }

        internal bool TryHover(Ray ray, out string tooltipText)
        {
            tooltipText = null;
            if (nav == null)
                return false;

            if (nav.State == DeskBookState.RestingClosed || nav.State == DeskBookState.ClosedInHand)
            {
                ClearTocHighlight();
                RaycastHit hit;
                if (closedBookCollider.IsNotNull() && closedBookCollider.Raycast(ray, out hit, 2.5f))
                {
                    tooltipText = FormatCoverTooltip(nav.State == DeskBookState.RestingClosed);
                    return true;
                }
                return false;
            }

            if (!nav.IsOpenInteractive)
            {
                ClearTocHighlight();
                return false;
            }

            return TryHoverOpenPages(ray, out tooltipText);
        }

        internal bool TryClick(Ray ray)
        {
            if (nav == null)
                return false;

            if (nav.State == DeskBookState.RestingClosed)
            {
                RaycastHit hit;
                if (closedBookCollider.IsNotNull() && closedBookCollider.Raycast(ray, out hit, 2.5f))
                {
                    if (nav.ClickRestingBook())
                        PlayClip(coverClip);
                    return true;
                }
                return false;
            }

            if (nav.State == DeskBookState.ClosedInHand)
            {
                RaycastHit hit;
                if (closedBookCollider.IsNotNull() && closedBookCollider.Raycast(ray, out hit, 2.5f))
                {
                    if (nav.ClickClosedInHand())
                        PlayClip(coverClip);
                    return true;
                }
                nav.RequestClose();
                return true;
            }

            if (nav.IsOpenInteractive)
                return HandleOpenClick(ray);

            return nav.IsActiveForReader;
        }

        internal bool PickUpAndOpen()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            handPanRightM = 0f;
            handPanUpM = 0f;
            if (!nav.PickUpAndOpen())
                return false;
            BringToTop();
            PlayClip(coverClip);
            return true;
        }

        internal bool PlaceOpenOnDesk()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            handPanRightM = 0f;
            handPanUpM = 0f;
            if (!nav.PlaceOpenOnDesk())
                return false;
            BringToTop();
            PlayClip(coverClip);
            return true;
        }

        internal bool PickUpOpenFromDesk()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            if (!nav.PickUpOpenFromDesk())
                return false;
            PlayClip(coverClip);
            return true;
        }

        internal bool CloseOnDesk()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            handPanRightM = 0f;
            handPanUpM = 0f;
            if (!nav.CloseOnDesk())
                return false;
            BringToTop();
            PlayClip(coverClip);
            return true;
        }

        internal bool TryGetSpineButtonScreenPos(UnityEngine.Camera cam, out Vector2 screenPos)
        {
            screenPos = Vector2.zero;
            if (!cam.IsNotNull() || !innerRoot.IsNotNull())
                return false;
            Vector3 worldAnchor = innerRoot.TransformPoint(
                0f,
                BookMeshBuilder.SpineGutterY,
                -BookMeshBuilder.PageHeightM * 0.5f - BookMeshBuilder.CoverRimM - 0.006f);
            Vector3 pt = cam.WorldToScreenPoint(worldAnchor);
            if (pt.z <= 0.02f)
                return false;
            screenPos = new Vector2(pt.x, pt.y);
            return true;
        }

        internal bool RequestClose()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            handPanRightM = 0f;
            handPanUpM = 0f;
            bool closed = nav.RequestClose();
            if (closed)
            {
                BringToTop();
                PlayClip(coverClip);
            }
            return closed;
        }

        internal void PanInHands(float deltaPxX, float deltaPxY, float screenHeightPx, float cameraFovDeg)
        {
            if (nav?.IsActiveForReader != true)
                return;
            if (nav.State == DeskBookState.ClosingCover || nav.State == DeskBookState.ReturningToDesk)
                return;
            BookHandPanMath.StepPan(
                ref handPanRightM,
                ref handPanUpM,
                deltaPxX,
                deltaPxY,
                readingDistanceM,
                screenHeightPx,
                cameraFovDeg);
        }

        internal void ClearHoverHighlight()
        {
            ClearTocHighlight();
        }

        internal void AdjustReadingZoom(float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) <= 0.0001f)
                return;
            // Multiplicative: each notch moves the same share of the distance, fine control up close.
            float factor = 1f - Mathf.Clamp(scrollDelta * 10f, -3f, 3f) * ReadingZoomPerNotch;
            readingDistanceM = Mathf.Clamp(readingDistanceM * factor, MinReadingDistanceM, MaxReadingDistanceM);
        }

        internal void ResetToDeskImmediate()
        {
            if (nav == null)
                return;
            ClearTocHighlight();
            readingDistanceM = DefaultReadingDistanceM;
            smoothReadingDistanceM = DefaultReadingDistanceM;
            handPanRightM = 0f;
            handPanUpM = 0f;
            smoothPanRightM = 0f;
            smoothPanUpM = 0f;
            nav.ForceResetToDesk();
            closedDeskLocalPos = restLocalPos;
            closedDeskLocalRot = restLocalRot;
            stackOrder = pileSlot;
            isDragged = false;
            targetLiftY = pileSlot * pileStepY;
            smoothLiftY = targetLiftY;
            transform.localPosition = restLocalPos + new Vector3(0f, smoothLiftY, 0f);
            transform.localRotation = restLocalRot;
            ApplyVisualState(true);
        }

        internal string ProbeAction(string action)
        {
            if (nav == null || string.IsNullOrEmpty(action))
                return "not-ready";
            if (action == "pickup")
                return nav.ClickRestingBook() ? "pickup" : "ignored";
            if (action == "open")
                return nav.ClickClosedInHand() ? "open" : "ignored";
            if (action == "next")
                return nav.ClickRightPage(-1) ? "next" : "ignored";
            if (action == "prev")
                return nav.ClickLeftPage(-1) ? "prev" : "ignored";
            if (action == "close")
                return RequestClose() ? "close" : "ignored";
            if (action == "clear_hover")
            {
                ClearTocHighlight();
                return "cleared";
            }
            return ProbeParameterizedAction(action);
        }

        private string ProbeParameterizedAction(string action)
        {
            if (action == "lay_desk")
                return PlaceOpenOnDesk() ? "lay_desk" : "ignored";
            if (action == "pickup_open")
                return PickUpOpenFromDesk() ? "pickup_open" : "ignored";
            if (action == "close_desk")
                return CloseOnDesk() ? "close_desk" : "ignored";
            int idx;
            if (action.StartsWith("hover_toc:", StringComparison.Ordinal)
                && int.TryParse(action.Substring(10), out idx))
            {
                SetTocHighlight(idx, true);
                return "hover_toc:" + idx;
            }
            if (action.StartsWith("toc:", StringComparison.Ordinal)
                && int.TryParse(action.Substring(4), out idx))
            {
                ClearTocHighlight();
                return nav.ClickLeftPage(idx) ? "toc:" + idx : "ignored";
            }
            float delta;
            if (action.StartsWith("zoom:", StringComparison.Ordinal)
                && float.TryParse(action.Substring(5), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out delta))
            {
                AdjustReadingZoom(delta);
                return "zoom:" + readingDistanceM.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            }
            return "unknown";
        }

        private bool TryHoverOpenPages(Ray ray, out string tooltipText)
        {
            tooltipText = null;
            RaycastHit hit;
            if (leftPageCollider.IsNotNull() && leftPageCollider.Raycast(ray, out hit, 2.5f))
            {
                int tocIdx = metadata.FindTocEntryAtUv(nav.LeftStaticPageIndex, hit.textureCoord.x, hit.textureCoord.y);
                SetTocHighlight(tocIdx, true);
                tooltipText = tocIdx >= 0
                    ? metadata.TocEntries[tocIdx].Label
                    : FormatPageNavTooltip(true);
                return true;
            }

            if (rightPageCollider.IsNotNull() && rightPageCollider.Raycast(ray, out hit, 2.5f))
            {
                int tocIdx = metadata.FindTocEntryAtUv(nav.RightStaticPageIndex, hit.textureCoord.x, hit.textureCoord.y);
                SetTocHighlight(tocIdx, false);
                tooltipText = tocIdx >= 0
                    ? metadata.TocEntries[tocIdx].Label
                    : FormatPageNavTooltip(false);
                return true;
            }

            ClearTocHighlight();
            return false;
        }

        private bool HandleOpenClick(Ray ray)
        {
            RaycastHit hit;
            if (leftPageCollider.IsNotNull() && leftPageCollider.Raycast(ray, out hit, 2.5f))
            {
                int tocIdx = metadata.FindTocEntryAtUv(nav.LeftStaticPageIndex, hit.textureCoord.x, hit.textureCoord.y);
                int target = tocIdx >= 0 ? metadata.TocEntries[tocIdx].TargetSpread : -1;
                if (nav.ClickLeftPage(target))
                {
                    ClearTocHighlight();
                    PlayClip(nav.IsFlipping ? pageFlipClip : coverClip);
                }
                return true;
            }

            if (rightPageCollider.IsNotNull() && rightPageCollider.Raycast(ray, out hit, 2.5f))
            {
                int tocIdx = metadata.FindTocEntryAtUv(nav.RightStaticPageIndex, hit.textureCoord.x, hit.textureCoord.y);
                int target = tocIdx >= 0 ? metadata.TocEntries[tocIdx].TargetSpread : -1;
                if (nav.ClickRightPage(target))
                {
                    ClearTocHighlight();
                    PlayClip(pageFlipClip);
                }
                return true;
            }

            return false;
        }

        private void UpdatePoseTransform(UnityEngine.Camera readerCam)
        {
            float coverT = BookNavigationState.SmoothStep(nav.CoverOpen01);
            Vector3 deskPos = Vector3.Lerp(closedDeskLocalPos, restOpenLocalPos, coverT) + new Vector3(0f, smoothLiftY, 0f);
            Quaternion deskRot = Quaternion.Slerp(closedDeskLocalRot, restOpenLocalRot, coverT);

            float t = BookNavigationState.SmoothStep(nav.PoseLerp01);
            ApplyPageBrightness(Mathf.Lerp(1f, HeldPageBrightness, t));
            if (t <= 0.0001f || !readerCam.IsNotNull() || transform.parent == null)
            {
                transform.localPosition = deskPos;
                transform.localRotation = deskRot;
                return;
            }

            Transform camTf = readerCam.transform;
            Vector3 readWorldPos = camTf.position
                + camTf.forward * smoothReadingDistanceM
                + camTf.right * smoothPanRightM
                - camTf.up * (ReadingDownOffsetM - smoothPanUpM);
            // Book +Y (page normal) faces reader (-camTf.forward); Book +Z (page top) aligns with camTf.up.
            Quaternion readWorldRot = Quaternion.LookRotation(camTf.up, -camTf.forward) * Quaternion.Euler(-8f, 0f, 0f);

            Vector3 readLocalPos = transform.parent.InverseTransformPoint(readWorldPos);
            Quaternion readLocalRot = Quaternion.Inverse(transform.parent.rotation) * readWorldRot;

            transform.localPosition = Vector3.Lerp(deskPos, readLocalPos, t);
            transform.localRotation = Quaternion.Slerp(deskRot, readLocalRot, t);
        }

        private void ApplyPageBrightness(float brightness)
        {
            if (Mathf.Abs(brightness - appliedPageBrightness) < 0.002f)
                return;
            appliedPageBrightness = brightness;
            Color tint = PageTint * brightness;
            tint.a = 1f;
            SetPageTint(leftPageMat, tint);
            SetPageTint(rightPageMat, tint);
            SetPageTint(turnFrontMat, tint);
            SetPageTint(turnBackMat, tint);
        }

        private static void SetPageTint(Material mat, Color tint)
        {
            if (mat.IsNotNull())
                mat.color = tint;
        }

        private void ApplyVisualState(bool forcePages)
        {
            float coverT = BookNavigationState.SmoothStep(nav.CoverOpen01);
            float halfW = (BookMeshBuilder.PageWidthM + BookMeshBuilder.CoverOverhangM) * 0.5f;
            float bt = BookMeshBuilder.MaxBlockThicknessM;

            // Keep both the closed book and the open spread centered on the reader's gaze.
            innerRoot.localPosition = new Vector3(Mathf.Lerp(-halfW, 0f, coverT), 0f, 0f);

            // Front cover swings from right (+X, 0 deg) across top to flat left (-X, 180 deg) coplanar with back cover.
            float coverAngleDeg = coverT * BookPageCurlMath.CoverOpenAngleDeg;
            frontCoverPivot.localPosition = new Vector3(0f, Mathf.Lerp(bt, 0f, coverT), 0f);
            frontCoverPivot.localRotation = Quaternion.Euler(0f, 0f, coverAngleDeg);

            bool showRightOpen = coverT > 0.08f;
            bool showLeftOpen = coverT > 0.88f;
            closedSpineGo.SetActive(coverT <= 0.25f);
            openSpineGo.SetActive(coverT > 0.25f);
            spineCreaseGo.SetActive(showLeftOpen);

            float leftEdgeH, rightEdgeH;
            BookPageCurlMath.ComputeOpenEdgeHeights(nav.CurrentSpread, nav.SpreadCount, coverT, out leftEdgeH, out rightEdgeH);
            SyncOpenPageMeshes(leftEdgeH, rightEdgeH, coverT, forcePages);

            leftBlockTf.gameObject.SetActive(showLeftOpen);
            leftPageTf.gameObject.SetActive(showLeftOpen);
            rightPageTf.gameObject.SetActive(showRightOpen);

            if (closedBookCollider.IsNotNull())
                closedBookCollider.enabled = !showRightOpen;
            SetPageColliderEnabled(leftPageCollider, leftPageMesh, nav.IsOpenInteractive);
            SetPageColliderEnabled(rightPageCollider, rightPageMesh, nav.IsOpenInteractive);

            bool showTurning = nav.IsOpenInteractive && nav.IsFlipping;
            turningPageTf.gameObject.SetActive(showTurning);
            if (showTurning)
            {
                turningPageTf.localPosition = Vector3.zero;
                BookMeshBuilder.UpdateTurningPageMesh(
                    turningMesh, turningScratch,
                    BookMeshBuilder.PageWidthM, BookMeshBuilder.PageHeightM,
                    nav.TurningCurlT, rightEdgeH, leftEdgeH);
            }

            if (showRightOpen || forcePages)
                BindPageTextures(showTurning);
        }

        private void SyncOpenPageMeshes(float leftEdgeH, float rightEdgeH, float archScale, bool force)
        {
            bool changed = force
                || Mathf.Abs(leftEdgeH - cachedLeftEdgeH) > 0.0001f
                || Mathf.Abs(rightEdgeH - cachedRightEdgeH) > 0.0001f
                || Mathf.Abs(archScale - cachedArchScale) > 0.005f;
            if (!changed)
                return;

            cachedLeftEdgeH = leftEdgeH;
            cachedRightEdgeH = rightEdgeH;
            cachedArchScale = archScale;

            float pw = BookMeshBuilder.PageWidthM;
            float ph = BookMeshBuilder.PageHeightM;

            BookMeshBuilder.UpdateStaticPageMesh(leftPageMesh, leftPageScratch, pw, ph, true, leftEdgeH, archScale);
            BookMeshBuilder.UpdateStaticPageMesh(rightPageMesh, rightPageScratch, pw, ph, false, rightEdgeH, archScale);
            BookMeshBuilder.UpdateFannedPageBlockMesh(leftBlockMesh, leftBlockScratch, pw, ph, true, leftEdgeH, archScale);
            BookMeshBuilder.UpdateFannedPageBlockMesh(rightBlockMesh, rightBlockScratch, pw, ph, false, rightEdgeH, archScale);

            RefreshPageCollider(leftPageCollider, leftPageMesh);
            RefreshPageCollider(rightPageCollider, rightPageMesh);
        }

        /// <summary>
        /// Re-cooks a page collider after its mesh changed. A disabled MeshCollider drops a mesh
        /// assigned to it (sharedMesh reads back null, verified in game 2026-12-08), and the pages
        /// re-mesh during the cover animation while their colliders are off - so a disabled
        /// collider is skipped here and re-bound by <see cref="SetPageColliderEnabled"/>.
        /// </summary>
        private static void RefreshPageCollider(MeshCollider collider, Mesh mesh)
        {
            if (!collider.IsNotNull() || mesh == null || !collider.enabled)
                return;
            collider.sharedMesh = null;
            collider.sharedMesh = mesh;
        }

        private static void SetPageColliderEnabled(MeshCollider collider, Mesh mesh, bool enabledState)
        {
            if (!collider.IsNotNull())
                return;
            bool wasEnabled = collider.enabled;
            collider.enabled = enabledState;
            if (enabledState && (!wasEnabled || collider.sharedMesh == null))
                RefreshPageCollider(collider, mesh);
        }

        private void BindPageTextures(bool showTurning)
        {
            int leftIdx = nav.LeftStaticPageIndex;
            if (leftIdx != lastAppliedLeftPage)
            {
                ApplyPageTexture(leftPageMat, leftIdx);
                lastAppliedLeftPage = leftIdx;
            }

            int rightIdx = nav.RightStaticPageIndex;
            if (rightIdx != lastAppliedRightPage)
            {
                ApplyPageTexture(rightPageMat, rightIdx);
                lastAppliedRightPage = rightIdx;
            }

            if (!showTurning)
                return;

            int frontIdx = nav.TurningFrontPageIndex;
            if (frontIdx != lastAppliedTurnFront)
            {
                ApplyPageTexture(turnFrontMat, frontIdx);
                lastAppliedTurnFront = frontIdx;
            }

            int backIdx = nav.TurningBackPageIndex;
            if (backIdx != lastAppliedTurnBack)
            {
                ApplyPageTexture(turnBackMat, backIdx);
                lastAppliedTurnBack = backIdx;
            }
        }

        private void ApplyPageTexture(Material mat, int pageIndex)
        {
            if (mat == null)
                return;
            Texture2D tex = GetOrLoadPageTexture(pageIndex);
            mat.mainTexture = tex;
            mat.SetTexture("_EmissionMap", tex);
        }

        private Texture2D GetOrLoadPageTexture(int pageIndex)
        {
            if (pageIndex < 0 || metadata == null || pageIndex >= metadata.PageCount)
                return null;
            Texture2D cached;
            if (pageTexCache.TryGetValue(pageIndex, out cached) && cached.IsNotNull())
                return cached;

            string fileName = "p" + pageIndex.ToString("D2") + ".jpg";
            string path = Path.Combine(compiledDir, activeLangCode, fileName);
            // Language-neutral table pages are compiled once into compiled/common/ (build_books.py "shared").
            if (!File.Exists(path))
                path = Path.Combine(Path.Combine(compiledDir, SharedPagesFolder), fileName);
            Texture2D tex = LoadTexture(path, false, false);
            if (tex != null)
            {
                if (PageDecorator != null)
                    PageDecorator(pageIndex, tex);
                EvictDistantPages(pageIndex);
                pageTexCache[pageIndex] = tex;
            }
            return tex;
        }

        /// <summary>
        /// Bounds page-texture memory for long volumes (Nautisches Jahrbuch: 114 pages of ~8 MB each):
        /// drops cached pages far from the requested one unless a page material still shows them.
        /// </summary>
        private void EvictDistantPages(int centerIndex)
        {
            if (pageTexCache.Count < MaxCachedPages)
                return;
            evictScratch.Clear();
            foreach (KeyValuePair<int, Texture2D> kv in pageTexCache)
            {
                int idx = kv.Key;
                if (Math.Abs(idx - centerIndex) <= CacheKeepRadiusPages)
                    continue;
                if (idx == lastAppliedLeftPage || idx == lastAppliedRightPage
                    || idx == lastAppliedTurnFront || idx == lastAppliedTurnBack)
                    continue;
                evictScratch.Add(idx);
            }
            for (int i = 0; i < evictScratch.Count; i++)
            {
                Texture2D tex = pageTexCache[evictScratch[i]];
                if (tex.IsNotNull())
                    Object.Destroy(tex);
                pageTexCache.Remove(evictScratch[i]);
            }
        }

        private Texture2D LoadTexture(string path, bool linear, bool trackInOwned)
        {
            if (!File.Exists(path))
                return null;
            byte[] bytes = File.ReadAllBytes(path);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!tex.LoadImage(bytes))
            {
                Object.Destroy(tex);
                return null;
            }
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 8;
            tex.filterMode = FilterMode.Trilinear;
            if (trackInOwned)
                ownedTextures.Add(tex);
            return tex;
        }

        private void SetTocHighlight(int tocIdx, bool isLeft)
        {
            if (tocIdx < 0 || metadata == null || tocIdx >= metadata.TocEntries.Count)
            {
                ClearTocHighlight();
                return;
            }
            if (hoveredTocIndex == tocIdx && tocHighlightTf.gameObject.activeSelf)
                return;

            hoveredTocIndex = tocIdx;
            BookTocEntry entry = metadata.TocEntries[tocIdx];
            float edgeH = isLeft ? Mathf.Max(0f, cachedLeftEdgeH) : Mathf.Max(0f, cachedRightEdgeH);
            BookMeshBuilder.UpdateTocHighlightMesh(
                tocHighlightMesh,
                BookMeshBuilder.PageWidthM,
                BookMeshBuilder.PageHeightM,
                isLeft,
                edgeH,
                entry.UMin, entry.VMin, entry.UMax, entry.VMax);
            tocHighlightTf.localPosition = Vector3.zero;
            tocHighlightTf.gameObject.SetActive(true);
        }

        private void ClearTocHighlight()
        {
            hoveredTocIndex = -1;
            if (tocHighlightTf.IsNotNull() && tocHighlightTf.gameObject.activeSelf)
                tocHighlightTf.gameObject.SetActive(false);
        }

        private string FallbackTitle()
        {
            if (string.Equals(bookId, "astronav-ftafel", StringComparison.Ordinal))
                return "M.Dv. Nr. 655";
            if (string.Equals(bookId, "nautisches-jahrbuch", StringComparison.Ordinal))
                return "Nautisches Jahrbuch";
            if (string.Equals(bookId, "sight-logbook", StringComparison.Ordinal))
                return "Beobachtungsbuch";
            if (string.Equals(bookId, "mhr1-rechenschieber", StringComparison.Ordinal))
                return "Höhenrechenschieber MHR1";
            return "Elektra-Sonne";
        }

        private string FormatCoverTooltip(bool onDesk)
        {
            string title = metadata != null ? metadata.Title : FallbackTitle();
            string key = switchHotkey > 0 ? " · " + switchHotkey : string.Empty;
            if (activeLangCode == "ru")
                return title + (onDesk ? " [ЛКМ: взять" + key + (hasTableBounds ? " · ПКМ-удерж.: двигать" : string.Empty) + "]" : " [ЛКМ: открыть · ПКМ-удерж.: двигать · Esc: положить]");
            if (activeLangCode == "de")
                return title + (onDesk ? " [LMT: aufnehmen" + key + (hasTableBounds ? " · RMT halten: verschieben" : string.Empty) + "]" : " [LMT: aufschlagen · RMT halten: verschieben · Esc: ablegen]");
            return title + (onDesk ? " [LMB: pick up" + key + (hasTableBounds ? " · Hold RMB: move" : string.Empty) + "]" : " [LMB: open · Hold RMB: move · Esc: put down]");
        }

        private string FormatPageNavTooltip(bool isLeft)
        {
            if (isLeft)
            {
                if (nav.CurrentSpread <= 0)
                {
                    if (activeLangCode == "ru") return "Закрыть книгу [ЛКМ / Esc]";
                    if (activeLangCode == "de") return "Buch schließen [LMT / Esc]";
                    return "Close manual [LMB / Esc]";
                }
                if (activeLangCode == "ru") return "← Предыдущий разворот";
                if (activeLangCode == "de") return "← Vorherige Seite";
                return "← Previous page";
            }
            if (nav.CurrentSpread >= nav.SpreadCount - 1)
                return null;
            if (activeLangCode == "ru") return "Следующий разворот →";
            if (activeLangCode == "de") return "Nächste Seite →";
            return "Next page →";
        }

        private void PlayClip(AudioClip clip)
        {
            if (audioSource.IsNotNull() && clip.IsNotNull())
                audioSource.PlayOneShot(clip);
        }

        private Mesh RegisterMesh(Mesh mesh)
        {
            ownedMeshes.Add(mesh);
            return mesh;
        }

        private static GameObject CreateChild(Transform parent, string name)
        {
            GameObject go = new GameObject(name);
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            return go;
        }

        private static GameObject CreateMeshPart(Transform parent, string name, Mesh mesh, Material mat, bool withCollider)
        {
            GameObject go = CreateChild(parent, name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            if (withCollider)
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        /// <summary>Drops every cached page so the next bind reloads (and re-decorates) them.</summary>
        internal void RefreshPages()
        {
            ClearPageTextureCache();
            lastAppliedLeftPage = -1;
            lastAppliedRightPage = -1;
            lastAppliedTurnFront = -1;
            lastAppliedTurnBack = -1;
        }

        private void ClearPageTextureCache()
        {
            foreach (KeyValuePair<int, Texture2D> kv in pageTexCache)
            {
                if (kv.Value.IsNotNull())
                    Object.Destroy(kv.Value);
            }
            pageTexCache.Clear();
        }

        public void OnDestroy()
        {
            ClearPageTextureCache();
            for (int i = 0; i < ownedTextures.Count; i++)
                if (ownedTextures[i].IsNotNull()) Object.Destroy(ownedTextures[i]);
            ownedTextures.Clear();
            for (int i = 0; i < ownedMaterials.Count; i++)
                if (ownedMaterials[i].IsNotNull()) Object.Destroy(ownedMaterials[i]);
            ownedMaterials.Clear();
            for (int i = 0; i < ownedMeshes.Count; i++)
                if (ownedMeshes[i].IsNotNull()) Object.Destroy(ownedMeshes[i]);
            ownedMeshes.Clear();
            if (pageFlipClip.IsNotNull()) Object.Destroy(pageFlipClip);
            if (coverClip.IsNotNull()) Object.Destroy(coverClip);
        }
    }
}
