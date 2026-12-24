using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Renders the stars of StarCatalog and the four planets as billboards
    /// (STAR_SKY_PLAN §9). The mesh is rebuilt only when the light of the sky
    /// or the projection changes; it follows the eye and the turning sky every
    /// frame without a rebuild and without allocations.
    /// </summary>
    // After the view camera has moved for the last time in the frame
    // (MainCamera.LateUpdate 0, CameraShakeEffect 400).
    [DefaultExecutionOrder(6000)]
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class StarsMesh : MonoBehaviour
    {
        // NOTE: no local WorldRadiusM — the single source of truth lives in
        // CameraResolver (SafeRadius); the dead duplicate was removed (iter6).
        // Photometry (size, alpha, colour) lives in SkyPoints; the gaussian PSF
        // field lives in StarSpriteMath (both unit-tested).

        private MeshFilter meshFilter;
        private MeshRenderer meshRenderer;
        private Material material;
        private Texture2D spriteTexture;
        private IPlayerPositionProvider positionProvider;

        // Sky brightness / adaptation rebuild triggers (P4).
        private const double MaxLimitingDriftMag = 0.1;
        private const float AdaptationRebuildInterval = 0.2f; // 5 Hz while ramping
        private readonly DarkAdaptationState adaptation = new DarkAdaptationState();
        private const float MaxFogDrift = 0.02f;
        private double lastLimitingMag = double.NaN;
        private float lastAdaptationRebuildTime;
        private float lastRebuildRealtime;
        private static StarsMesh instance;

        /// <summary>Shade filters / red light preserve dark adaptation (P4).
        /// Set by SextantController while any filter is down.</summary>
        public static bool Shielded { get; set; }

        /// <summary>The star layer while it is drawn, otherwise null. Its
        /// rotation brings <see cref="Points"/> to the present sky.</summary>
        internal static StarsMesh Shown
        {
            get { return instance != null && instance.meshRenderer.enabled ? instance : null; }
        }

        /// <summary>What the layer draws, in the sky of the last rebuild: the
        /// planets, then the stars by brightness.</summary>
        internal List<SkyPoint> Points
        {
            get { return points; }
        }

        /// <summary>White flash / sun glare resets dark adaptation (P4).
        /// Called from the glare coordinator's pain rising edge.</summary>
        public static void NotifyWhiteFlash()
        {
            if (instance != null)
                instance.adaptation.Reset();
        }

        // The mesh does not depend on the place or direction of the view: quads
        // face the star direction and the bundled shader rebuilds the sprite in
        // clip space. Only another camera or projection changes the fallback
        // quad size.
        private int lastCamId;
        private float lastFov = float.NaN;
        private int lastPixelHeight;

        // Precessed + nutated catalog positions, refreshed once per game hour:
        // the whole correction moves a star by well under 0.1" in that time,
        // so recomputing it for ~5000 stars on every rebuild was pure waste.
        private const double PrecessionCacheDays = 1.0 / 24.0;
        private double[] precessedRaRad;
        private double[] precessedDecRad;
        private double precessedJd = double.NaN;
        private double lastLstDeg;
        private float lastLat;
        private float lastFogginess = float.NaN;
        private float lastLogTime;
        private bool hasBuiltMesh;

        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<SkyPoint> points = new List<SkyPoint>();
        // Per-star world center of this frame + intended rendered pixel diameter,
        // once per vertex. The bundled PointSky shader uses this stream to
        // rebuild the sprite in clip space for the camera currently drawing it
        // (main view or either sextant PIP) and ignores the vertices, which
        // remain for stock shaders.
        private readonly List<Vector4> screenSizeData = new List<Vector4>();

        private void Awake()
        {
            instance = this;
            meshFilter = GetComponent<MeshFilter>();
            meshRenderer = GetComponent<MeshRenderer>();
            positionProvider = new GamePlayerPositionProvider();
            meshFilter.mesh.MarkDynamic(); // the star centers change every frame

            material = CreateStarMaterial();
            if (material != null)
            {
                meshRenderer.material = material;
                // Sky-stage default queue: under the UniStorm cloud composite.
                // Only applies when the bundled shader (Sky pass) is in use.
                SkyRenderQueuePolicy.ApplySkyStage(material,
                    CelestialShaderResolver.IsBundled(material.shader));
            }
            UsesBundledStarShader = material != null && material.shader != null
                && material.shader.name == CelestialShaderResolver.BundledShaderName;
            bundledShaderResolved = UsesBundledStarShader;

            Debug.Log("[RadioNav][StarsMesh] Initialized with " + StarCatalog.Stars.Length + " stars");
        }

        /// <summary>
        /// Star material ladder: the mod's bundled shader first (it carries the
        /// scene passes the Deep pipeline actually draws - live 2026-09-28 the
        /// stock sprite shader contributed zero pixels), then the built-in
        /// sprite shader, then the legacy additive one. The bundled shader also
        /// honors _SrcBlend/_DstBlend/_ZWrite, so the additive star light below
        /// is real instead of a silent no-op on Sprites/Default.
        /// </summary>
        private Material CreateStarMaterial()
        {
            Shader shader = ResolveStarShader();
            if (shader == null)
            {
                Debug.LogWarning("[RadioNav][StarsMesh] No suitable shader found, using default");
                return null;
            }

            var created = new Material(shader);
            created.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            created.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            created.SetFloat("_ZWrite", 0f);
            // Gaussian PSF sprite: without a texture the quads rendered as
            // solid squares (P3). Straight white + SrcAlpha/One blend.
            spriteTexture = BuildSpriteTexture();
            created.mainTexture = spriteTexture;
            return created;
        }

        /// <summary>True once the star layer actually draws with the bundled
        /// star shader (the one the Deep pipeline renders). The game's
        /// decorative star sphere is hidden only in that state, so a loading or
        /// shader failure can never leave an empty sky.</summary>
        public static bool UsesBundledStarShader { get; private set; }

        private bool bundledShaderResolved;
        private int shaderUpgradeCountdown = 30;

        private static Shader ResolveStarShader()
        {
            return CelestialShaderResolver.ResolveShader();
        }

        /// <summary>
        /// The mod bundle may not be loaded when the sky roots are created, so
        /// the star material starts on the built-in fallback and upgrades once
        /// the bundled shader becomes available (bounded retries, no per-frame
        /// reflection storm after that).
        /// </summary>
        private void TryUpgradeToBundledShader()
        {
            if (bundledShaderResolved || material == null || shaderUpgradeCountdown <= 0)
                return;

            Shader bundled = CelestialShaderResolver.LoadBundled();
            if (bundled != null)
            {
                material.shader = bundled;
                bundledShaderResolved = true;
                UsesBundledStarShader = true;
                SkyRenderQueuePolicy.ApplySkyStage(material, true);
                Debug.Log("[RadioNav][StarsMesh] star shader resolved to bundled " + bundled.name);
                return;
            }
            shaderUpgradeCountdown--;
        }

        /// <summary>Builds the 64² sharp-core / soft-halo PSF sprite.</summary>
        private static Texture2D BuildSpriteTexture()
        {
            float[] field = StarSpriteMath.BuildOpticalPsfField(StarSpriteMath.SpriteSize);
            Color32[] pixels = new Color32[field.Length];
            for (int i = 0; i < field.Length; i++)
            {
                byte a = (byte)(field[i] * 255f + 0.5f);
                pixels[i] = new Color32(255, 255, 255, a);
            }
            Texture2D tex = new Texture2D(StarSpriteMath.SpriteSize, StarSpriteMath.SpriteSize,
                TextureFormat.RGBA32, false);
            tex.name = "RadioNavStarSprite";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontSave;
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            UsesBundledStarShader = false;
            Shielded = false;
            willRenderLogged = false;
            if (spriteTexture != null)
                Destroy(spriteTexture);
            if (material != null)
                Destroy(material);
            if (meshFilter != null && meshFilter.sharedMesh != null)
                Destroy(meshFilter.sharedMesh);

        }

        /// <summary>One-shot evidence that the star renderer is actually
        /// submitted to a camera: it fires only for cameras that render this
        /// object. Without it a silent sky is indistinguishable from a culled
        /// one (live 2026-09-28: the layer was believed invisible until the
        /// shader pass and the quad scale were fixed).</summary>
        private static bool willRenderLogged;

        private void OnWillRenderObject()
        {
            if (willRenderLogged)
                return;
            willRenderLogged = true;
            Camera current = Camera.current;
            Debug.Log("[RadioNav][StarsMesh] OnWillRenderObject camera="
                + (current != null ? current.name : "none")
                + " shader=" + (material != null && material.shader != null ? material.shader.name : "none"));
        }

        private void LateUpdate()
        {
            Camera cam;
            if (!CameraResolver.TryResolve(out cam))
            {
                if (meshRenderer != null && meshRenderer.enabled)
                    meshRenderer.enabled = false;
                return;
            }

            TryUpgradeToBundledShader();

            // Star sky is visible only from outside the boat (bridge/deck):
            // hidden inside (periscope, interior) and on the map.
            bool outside = SkyVisibilityResolver.IsPlayerOutside();
            if (meshRenderer.enabled != outside)
                meshRenderer.enabled = outside;
            if (!outside)
                return;

            float lat, lon;
            if (!positionProvider.TryGetPosition(out lat, out lon))
            {
                meshRenderer.enabled = false;
                return;
            }

            if (material != null)
            {
                material.color = new Color(1f, 1f, 1f, SkyVisibilityResolver.GetVisibility());
                // Live sky render-queue override (clouds must blend over us).
                SkyRenderQueuePolicy.TryApply(material, SkyRenderQueueSwitch.QueueOverride);
                // Live cloud occlusion (UniStorm writes no depth).
                CloudOcclusionBinding.Apply(material);
            }

            DateTime utc = GameTimeResolver.GetUtcNow();
            double jd = AstroMath.ToJulianDay(utc);
            double lstDeg = AstroMath.LstDeg(jd, lon);

            // Sky brightness (P4): twilight and moonwash raise the limiting
            // magnitude, marine haze eats low stars, and the eye adaptation
            // ramps the whole layer after stepping onto the bridge.
            float fogginess = SkyVisibilityResolver.GetFogginess();
            double limitingMag = ComputeLimitingMagnitude(utc, lat, lon);
            adaptation.Step(Time.unscaledDeltaTime, true, Shielded);
            float adapt = (float)adaptation.Value;

            bool adapting = adaptation.IsRamping
                && Time.unscaledTime - lastAdaptationRebuildTime > AdaptationRebuildInterval;

            if (!hasBuiltMesh || NeedsRebuild(cam, lstDeg, lat, limitingMag, fogginess, adapting))
            {
                lastCamId = cam.GetInstanceID();
                lastFov = cam.fieldOfView;
                lastPixelHeight = cam.pixelHeight;
                lastLstDeg = lstDeg;
                lastLat = lat;
                lastLimitingMag = limitingMag;
                lastFogginess = fogginess;
                lastRebuildRealtime = Time.realtimeSinceStartup;
                if (adapting)
                    lastAdaptationRebuildTime = Time.unscaledTime;

                RebuildMesh(cam, new SkyView
                {
                    Utc = utc,
                    LatDeg = lat,
                    LonDeg = lon,
                    LstDeg = lstDeg,
                    LimitingMag = limitingMag,
                    Fogginess = fogginess,
                    Adaptation = adapt
                });
            }

            SkyShell.Place(transform, cam, SkyTurn.Between(lastLstDeg, lastLat, lstDeg, lat));
            PlaceStarCenters();
        }

        /// <summary>Rebuild decision (P7): another projection rebuilds at once,
        /// while the time-driven drift is throttled to MinRebuildIntervalSeconds
        /// so the 5049-star mesh is not rebuilt ~1.3×/s at ×32. A rebuild
        /// refreshes only the light and the horizon cut (LST/latitude, moonwash,
        /// the adaptation ramp): the stars keep their places without it.</summary>
        private bool NeedsRebuild(Camera cam, double lstDeg, float lat,
            double limitingMag, float fogginess, bool adapting)
        {
            if (cam.GetInstanceID() != lastCamId
                || cam.fieldOfView != lastFov
                || cam.pixelHeight != lastPixelHeight)
                return true;

            bool timeDrift = RebuildDrift.LstLatDrifted(lstDeg, lastLstDeg, lat, lastLat)
                || double.IsNaN(lastLimitingMag)
                || Math.Abs(limitingMag - lastLimitingMag) > MaxLimitingDriftMag
                || float.IsNaN(lastFogginess)
                || Math.Abs(fogginess - lastFogginess) > MaxFogDrift
                || adapting;
            return timeDrift && RebuildDrift.RebuildIntervalElapsed(
                lastRebuildRealtime, Time.realtimeSinceStartup);
        }

        /// <summary>Fills the precession cache for <paramref name="jd"/> unless
        /// it already holds positions from within PrecessionCacheDays.</summary>
        private void EnsurePrecessed(StarEntry[] stars, double jd)
        {
            if (precessedRaRad != null && precessedRaRad.Length == stars.Length
                && Math.Abs(jd - precessedJd) <= PrecessionCacheDays)
                return;
            if (precessedRaRad == null || precessedRaRad.Length != stars.Length)
            {
                precessedRaRad = new double[stars.Length];
                precessedDecRad = new double[stars.Length];
            }
            for (int i = 0; i < stars.Length; i++)
            {
                CelestialEphemeris.PrecessCatalog(stars[i].RaDeg, stars[i].DecDeg, jd,
                    out precessedRaRad[i], out precessedDecRad[i]);
            }
            precessedJd = jd;
        }

        /// <summary>Limiting V magnitude for the current sky. Delegates to the
        /// Unity-free StarSkyConditions helper so the point layer and the
        /// Sternspreiz streak field share one condition model.</summary>
        private static double ComputeLimitingMagnitude(DateTime utc, float lat, float lon)
        {
            return StarSkyConditions.LimitingMagnitude(utc, lat, lon);
        }

        private void RebuildMesh(Camera cam, SkyView view)
        {
            // StarBrightness reports a SCREEN size in pixels; the quad lives on
            // the unit sphere, so its size must come through the projection:
            // unitsPerPixel = 2*tan(fov/2)/viewportHeight. Without this the
            // old "sizePx * 0.1" built quads of ~0.2-2 m at ~3825 m, i.e. ~0.05
            // screen pixels - the layer contributed no visible pixels at all
            // (measured live 2026-09-28, see docs/sternspreiz-lens-v1.md).
            if (cam.pixelHeight <= 0 || !(cam.fieldOfView > 0f) || cam.fieldOfView >= 179f)
            {
                meshRenderer.enabled = false;
                return;
            }
            float unitsPerPixel = StarQuadScale.WorldUnitsPerPixel(
                1.0, cam.fieldOfView, cam.pixelHeight);

            vertices.Clear();
            triangles.Clear();
            colors.Clear();
            uvs.Clear();
            points.Clear();

            // The brightest first: the Sternspreiz lens takes as many as it can.
            AddPlanets(view, unitsPerPixel);
            int planetCount = points.Count;
            StarEntry[] stars = StarCatalog.Stars;
            EnsurePrecessed(stars, AstroMath.ToJulianDay(view.Utc));
            for (int i = 0; i < stars.Length; i++)
            {
                StarEntry star = stars[i];
                // Hip=0 is the no-HIP sentinel (17 rows): rendering it shows a
                // star that can never be identified (P3).
                if (star.Hip == 0)
                    continue;

                // Catalog epoch is 1926.0, not the intended 1942:
                // every row is precessed to the sight date (P1b), see EnsurePrecessed.
                if (SkyPoints.TryProject(precessedRaRad[i], precessedDecRad[i], star.Vmag, star.Bv,
                        star.IsNav, view, out SkyPoint point))
                    AddPoint(point, unitsPerPixel);
            }
            int starCount = points.Count - planetCount;

            // Build mesh
            Mesh mesh = meshFilter.mesh;
            if (mesh == null)
                mesh = meshFilter.mesh = new Mesh();

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.RecalculateBounds();
            // The bundled shader expands the point in clip space. Keep a small
            // guard for frustum culling, covering PIP targets that are denser
            // than the view camera used for the fallback quad.
            Bounds bounds = mesh.bounds;
            bounds.Expand(unitsPerPixel * StarBrightness.MaxSizePx * StarSpriteMath.OpticalQuadScale);
            mesh.bounds = bounds;
            hasBuiltMesh = true;

            if (vertices.Count > 0 && Time.time - lastLogTime > 5f)
            {
                lastLogTime = Time.time;
                float radius = CameraResolver.SafeRadius(cam);
                Debug.Log("[RadioNav][StarsMesh] Rendered "
                    + starCount.ToString(CultureInfo.InvariantCulture) + "/"
                    + StarCatalog.Stars.Length.ToString(CultureInfo.InvariantCulture) + " stars "
                    + "planets=" + planetCount.ToString(CultureInfo.InvariantCulture) + " "
                    + "pxScale=" + (unitsPerPixel * radius).ToString("F2", CultureInfo.InvariantCulture) + " "
                    + "verts=" + vertices.Count.ToString(CultureInfo.InvariantCulture) + " "
                    + "radius=" + radius.ToString("F0", CultureInfo.InvariantCulture) + " "
                    + "fov=" + cam.fieldOfView.ToString("F1", CultureInfo.InvariantCulture) + " "
                    + "h=" + cam.pixelHeight.ToString(CultureInfo.InvariantCulture) + " "
                    + "adapt=" + view.Adaptation.ToString("F2", CultureInfo.InvariantCulture) + " "
                    + "tint=" + (material != null ? material.color.a.ToString("F2", CultureInfo.InvariantCulture) : "0") + " "
                    + "shader=" + (material != null && material.shader != null ? material.shader.name : "none"));
            }
        }

        private void AddPlanets(SkyView view, float unitsPerPixel)
        {
            for (int planetId = 0; planetId < CelestialBody.PlanetCount; planetId++)
            {
                if (SkyPoints.TryPlanet(planetId, view, out SkyPoint point))
                    AddPoint(point, unitsPerPixel);
            }
        }

        /// <summary>Adds the quad of one star or planet on the unit sphere.</summary>
        private void AddPoint(SkyPoint point, float unitsPerPixel)
        {
            Vector3 dir = Direction(point);
            BillboardQuadBuilder.AddQuad(vertices, triangles, colors, uvs, dir, dir,
                QuadPx(point) * unitsPerPixel, new Color(point.R, point.G, point.B, point.Alpha));
            points.Add(point);
        }

        // ENU to Unity axes: X=east, Y=up, Z=north.
        private static Vector3 Direction(SkyPoint point)
        {
            return new Vector3((float)point.East, (float)point.Up, (float)point.North);
        }

        private static float QuadPx(SkyPoint point)
        {
            return point.SizePx * StarSpriteMath.OpticalQuadScale;
        }

        /// <summary>PointSky reads world centers and not the transform, so the
        /// stars go through its matrix here.</summary>
        private void PlaceStarCenters()
        {
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            screenSizeData.Clear();
            for (int i = 0; i < points.Count; i++)
            {
                SkyPoint point = points[i];
                Vector4 centerAndPixelSize = toWorld.MultiplyPoint3x4(Direction(point));
                centerAndPixelSize.w = QuadPx(point);
                screenSizeData.Add(centerAndPixelSize);
                screenSizeData.Add(centerAndPixelSize);
                screenSizeData.Add(centerAndPixelSize);
                screenSizeData.Add(centerAndPixelSize);
            }
            meshFilter.mesh.SetUVs(1, screenSizeData);
        }
    }
}
