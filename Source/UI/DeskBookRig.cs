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
        private const int InteriorLayer = 23;
        private const float DefaultReadingDistanceM = 0.255f;
        private const float MinReadingDistanceM = 0.20f;
        private const float MaxReadingDistanceM = 0.31f;
        private const float ReadingDownOffsetM = 0.032f;

        private float readingDistanceM = DefaultReadingDistanceM;
        private float handPanRightM;
        private float handPanUpM;
        private float smoothPanRightM;
        private float smoothPanUpM;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>();
        private readonly Dictionary<int, Texture2D> pageTexCache = new Dictionary<int, Texture2D>();

        private string bookId;
        private string compiledDir;
        private string activeLangCode;
        private BookMetadata metadata;
        private BookNavigationState nav;

        private Vector3 restLocalPos;
        private Quaternion restLocalRot;
        private Vector3 restOpenLocalPos;
        private Quaternion restOpenLocalRot;
        private Transform innerRoot;
        private Transform frontCoverPivot;
        private GameObject closedSpineGo;
        private GameObject openSpineGo;
        private GameObject spineCreaseGo;
        private Transform leftBlockTf;
        private Transform rightBlockTf;
        private Transform leftPageTf;
        private Transform rightPageTf;
        private Transform turningPageTf;
        private Transform tocHighlightTf;

        private Collider closedBookCollider;
        private MeshCollider leftPageCollider;
        private MeshCollider rightPageCollider;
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

        internal string ActiveLangCode
        {
            get { return activeLangCode ?? "en"; }
        }

        internal static DeskBookRig InstallOnRadioDesk(
            Transform radioRoom,
            T3StubCutoutBoxes t3Boxes,
            float t3FrontSignZ)
        {
            if (radioRoom == null)
                return null;

            DestroyExisting(radioRoom, ElektraSonneObjectName);

            string compiledRoot = ResolveCompiledDirectory("elektra-sonne");
            if (string.IsNullOrEmpty(compiledRoot))
                return null;

            Vector3 wallDir = new Vector3(0f, 0f, t3FrontSignZ < 0f ? 1f : -1f);
            Vector3 deskRight = Vector3.Cross(Vector3.up, wallDir).normalized;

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

            // Place cleanly on the open green desk to the left of Funkpeil.
            Vector3 pos = anchor - deskRight * 0.36f - wallDir * 0.02f;
            pos.y = deskY + BookMeshBuilder.CoverThicknessM + 0.0015f;
            Quaternion rot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, 14f, 0f);

            // When laid open on the desk (34 cm spread), shift slightly left so it sits clear of the sunken compass.
            Vector3 openPos = anchor - deskRight * 0.47f - wallDir * 0.01f;
            openPos.y = deskY + BookMeshBuilder.CoverThicknessM + 0.0015f;
            Quaternion openRot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, 8f, 0f);

            GameObject go = new GameObject(ElektraSonneObjectName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(radioRoom, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;

            DeskBookRig rig = go.AddComponent<DeskBookRig>();
            if (!rig.Build("elektra-sonne", compiledRoot, pos, rot, openPos, openRot))
            {
                go.SetActive(false);
                Object.Destroy(go);
                return null;
            }
            return rig;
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
            string dir = Path.Combine(Application.persistentDataPath, "Mods", "RadioNavigation", "Books", targetBookId, "compiled");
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

            BookMetadata parsed = BookMetadataParser.Parse(File.ReadAllText(metaPath));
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

            // Runtime PNG LoadImage does not DXT5nm-swizzle normal maps; cloth grain is baked into albedo.
            frontCoverMat = MakeStandardMat(std, frontTex, 0.14f, 0.02f);
            backCoverMat = MakeStandardMat(std, backTex, 0.14f, 0.02f);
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

        private Material MakePageMat(Shader shader)
        {
            Material mat = new Material(shader);
            mat.color = new Color(0.92f, 0.90f, 0.87f);
            mat.SetFloat("_Glossiness", 0.06f);
            mat.SetFloat("_Metallic", 0f);
            // Gentle self-illumination keeps Sonne tables legible in dim red/night lighting without blooming.
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.055f, 0.052f, 0.048f));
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
            _ = CreateMeshPart(innerRoot, "CoverBack", backMesh, backCoverMat, false);

            GameObject frontPivotGo = CreateChild(innerRoot, "FrontCoverPivot");
            frontCoverPivot = frontPivotGo.transform;
            Mesh frontMesh = RegisterMesh(BookMeshBuilder.CreateCoverMesh(pw, ph, sideOh, vertOh, ct, true));
            GameObject frontGo = CreateMeshPart(frontCoverPivot, "CoverFront", frontMesh, frontCoverMat, true);
            frontGo.GetComponent<MeshRenderer>().sharedMaterials = new[] { frontCoverMat, backCoverMat };
            closedBookCollider = frontGo.GetComponent<Collider>();

            leftBlockMesh = RegisterMesh(BookMeshBuilder.CreateFannedPageBlockMesh(pw, ph, true, out leftBlockScratch));
            leftBlockTf = CreateMeshPart(innerRoot, "PageBlockLeft", leftBlockMesh, pageEdgeMat, false).transform;

            rightBlockMesh = RegisterMesh(BookMeshBuilder.CreateFannedPageBlockMesh(pw, ph, false, out rightBlockScratch));
            rightBlockTf = CreateMeshPart(innerRoot, "PageBlockRight", rightBlockMesh, pageEdgeMat, false).transform;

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
            BookStepResult step = nav.Step(clampedDt);
            if (step.StartedCoverOpen || step.StartedCoverClose)
                PlayClip(coverClip);
            if (step.StartedPageFlip)
                PlayClip(pageFlipClip);

            UpdatePoseTransform(readerCam);
            ApplyVisualState(step.VisualPagesChanged || step.CompletedPageFlip);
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

        internal bool PlaceOpenOnDesk()
        {
            if (nav == null)
                return false;
            ClearTocHighlight();
            handPanRightM = 0f;
            handPanUpM = 0f;
            if (!nav.PlaceOpenOnDesk())
                return false;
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
                PlayClip(coverClip);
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
            readingDistanceM = Mathf.Clamp(readingDistanceM - scrollDelta * 0.10f, MinReadingDistanceM, MaxReadingDistanceM);
        }

        internal void ResetToDeskImmediate()
        {
            if (nav == null)
                return;
            ClearTocHighlight();
            readingDistanceM = DefaultReadingDistanceM;
            handPanRightM = 0f;
            handPanUpM = 0f;
            smoothPanRightM = 0f;
            smoothPanUpM = 0f;
            nav.ForceResetToDesk();
            transform.localPosition = restLocalPos;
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
            Vector3 deskPos = Vector3.Lerp(restLocalPos, restOpenLocalPos, coverT);
            Quaternion deskRot = Quaternion.Slerp(restLocalRot, restOpenLocalRot, coverT);

            float t = BookNavigationState.SmoothStep(nav.PoseLerp01);
            if (t <= 0.0001f || !readerCam.IsNotNull() || transform.parent == null)
            {
                transform.localPosition = deskPos;
                transform.localRotation = deskRot;
                return;
            }

            Transform camTf = readerCam.transform;
            Vector3 readWorldPos = camTf.position
                + camTf.forward * readingDistanceM
                + camTf.right * smoothPanRightM
                - camTf.up * (ReadingDownOffsetM - smoothPanUpM);
            // Book +Y (page normal) faces reader (-camTf.forward); Book +Z (page top) aligns with camTf.up.
            Quaternion readWorldRot = Quaternion.LookRotation(camTf.up, -camTf.forward) * Quaternion.Euler(-8f, 0f, 0f);

            Vector3 readLocalPos = transform.parent.InverseTransformPoint(readWorldPos);
            Quaternion readLocalRot = Quaternion.Inverse(transform.parent.rotation) * readWorldRot;

            transform.localPosition = Vector3.Lerp(deskPos, readLocalPos, t);
            transform.localRotation = Quaternion.Slerp(deskRot, readLocalRot, t);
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
            if (leftPageCollider.IsNotNull())
                leftPageCollider.enabled = nav.IsOpenInteractive;
            if (rightPageCollider.IsNotNull())
                rightPageCollider.enabled = nav.IsOpenInteractive;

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

        private static void RefreshPageCollider(MeshCollider collider, Mesh mesh)
        {
            if (!collider.IsNotNull() || mesh == null)
                return;
            collider.sharedMesh = null;
            collider.sharedMesh = mesh;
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

            string path = Path.Combine(compiledDir, activeLangCode, "p" + pageIndex.ToString("D2") + ".jpg");
            Texture2D tex = LoadTexture(path, false, false);
            if (tex != null)
                pageTexCache[pageIndex] = tex;
            return tex;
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

        private string FormatCoverTooltip(bool onDesk)
        {
            string title = metadata != null ? metadata.Title : "Elektra-Sonne";
            if (activeLangCode == "ru")
                return title + (onDesk ? " [ЛКМ: взять]" : " [ЛКМ: открыть · ПКМ-удерж.: двигать · Esc: положить]");
            if (activeLangCode == "de")
                return title + (onDesk ? " [LMB: aufnehmen]" : " [LMB: aufschlagen · RMB halten: verschieben · Esc: ablegen]");
            return title + (onDesk ? " [LMB: pick up]" : " [LMB: open · Hold RMB: move · Esc: put down]");
        }

        private string FormatPageNavTooltip(bool isLeft)
        {
            if (isLeft)
            {
                if (nav.CurrentSpread <= 0)
                {
                    if (activeLangCode == "ru") return "Закрыть книгу [ЛКМ / Esc]";
                    if (activeLangCode == "de") return "Buch schließen [LMB / Esc]";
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
