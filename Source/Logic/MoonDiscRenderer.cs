using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Moon disc with a real terminator (CELESTIAL_REALISM_PLAN P2). The old
    /// Moon was a flat quad that faded to transparent at new moon; here the
    /// phase is baked into a texture (MoonPhaseDisc) and the disc is drawn at
    /// the topocentric Moon position, so a crescent looks like a crescent and
    /// the dark limb still hides the stars behind it.
    /// </summary>
    // After the view camera has moved for the last time, like StarsMesh.
    [DefaultExecutionOrder(6000)]
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class MoonDiscRenderer : MonoBehaviour
    {
        /// <summary>Texture resolution of the baked phase disc.</summary>
        private const int TextureSize = 128;

        private static MoonDiscRenderer instance;

        internal static Renderer MeasuringRenderer
        {
            get { return instance != null ? instance.meshRenderer : null; }
        }

        /// <summary>Phase change (radians) that triggers a texture rebake.</summary>
        private const double RebakePhaseDelta = 0.035; // ~2°

        private MeshFilter meshFilter;
        private MeshRenderer meshRenderer;
        private Material material;
        private Texture2D discTexture;
        private IPlayerPositionProvider positionProvider;

        private double lastPhaseAngle = double.NaN;
        private double lastLimbAngle = double.NaN;

        private void Awake()
        {
            instance = this;
            // Render the measuring Moon only in the sextant PIP cameras (same
            // PIP-only layer as SunDiscRenderer) so Main Camera shows the
            // crater-textured TOD_Sky Moon at its comfortable visual size
            // without double-moon artefacts, while sextant sights always see
            // the exact topocentric 0.48-0.58 deg disc.
            gameObject.layer = SunDiscRenderer.SunDiscLayer;
            meshFilter = GetComponent<MeshFilter>();
            meshRenderer = GetComponent<MeshRenderer>();
            positionProvider = new GamePlayerPositionProvider();

            BuildQuad(meshFilter);
            RebuildTexture(0.0, 0.0);

            // Celestial shader ladder (bundled -> Sprites/Default -> legacy
            // alpha blended). The bundled shader carries the Sky-stage pass so
            // the UniStorm clouds composite over the disc, and its material
            // blend is the premultiplied One/OneMinusSrcAlpha set below (the
            // Sprites/Default hard-coded blend also premultiplied, but in the
            // fragment, double-premultiplying the already-premultiplied disc).
            Shader shader = CelestialShaderResolver.ResolveShader(
                "Legacy Shaders/Particles/Alpha Blended");
            if (shader != null)
            {
                material = new Material(shader);
                material.mainTexture = discTexture;
                // Premultiplied alpha (the texture carries rgb·a): the lit limb
                // is opaque and the dark side still occludes the stars.
                material.SetFloat("_SrcBlend", (float)BlendMode.One);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                meshRenderer.sharedMaterial = material;
                bundledShaderResolved = CelestialShaderResolver.IsBundled(shader);
                SkyRenderQueuePolicy.ApplySkyStage(material, bundledShaderResolved);
            }
            else
            {
                Debug.LogWarning("[RadioNav][MoonDisc] no suitable shader found - disc hidden");
            }
        }

        private bool bundledShaderResolved;
        private int shaderUpgradeCountdown = 30;

        /// <summary>
        /// The mod bundle may not be loaded when the sky roots are created, so
        /// the material starts on the stock fallback and upgrades once the
        /// bundled shader becomes available (bounded retries, same ladder as
        /// StarsMesh). The upgrade also applies the Sky-stage queue.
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
                SkyRenderQueuePolicy.ApplySkyStage(material, true);
                Debug.Log("[RadioNav][MoonDisc] celestial shader resolved to bundled " + bundled.name);
                return;
            }
            shaderUpgradeCountdown--;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            if (discTexture != null)
                Destroy(discTexture);
            if (material != null)
                Destroy(material);
            if (meshFilter != null && meshFilter.sharedMesh != null
                && meshFilter.sharedMesh.name == "RadioNavMoonQuad")
                Destroy(meshFilter.sharedMesh);
        }

        private static void BuildQuad(MeshFilter filter)
        {
            Mesh mesh = new Mesh();
            mesh.name = "RadioNavMoonQuad";
            mesh.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            mesh.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            mesh.triangles = new int[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
        }

        private void RebuildTexture(double phaseAngle, double limbAngle)
        {
            if (discTexture != null)
                Destroy(discTexture);
            // MoonPhaseDisc measures angle +X->+Y in top-down array rows (py=0
            // at top), whereas Texture2D.SetPixels32 fills bottom-to-top and our
            // LookRotation quad places +u = celestial east, +v = celestial north.
            // Mapping pa -> pi/2 - pa and flipping py aligns N/E/S/W visually
            // while preserving MoonPhaseDisc's tested coordinate convention.
            float[] alpha = MoonPhaseDisc.BuildAlphaField(
                TextureSize, phaseAngle, Math.PI * 0.5 - limbAngle);
            float[] coverage = MoonPhaseDisc.BuildCoverageField(TextureSize);
            Color32[] pixels = new Color32[alpha.Length];
            for (int py = 0; py < TextureSize; py++)
            {
                int srcRow = py * TextureSize;
                int dstRow = (TextureSize - 1 - py) * TextureSize;
                for (int px = 0; px < TextureSize; px++)
                {
                    float a = alpha[srcRow + px];
                    float cov = coverage[srcRow + px];
                    // The lit side is bright grey; the unlit side stays a very dark
                    // disc (premultiplied, so it reads as a body, not a hole).
                    byte level = (byte)((0.06f * cov + 0.88f * a) * 255f + 0.5f);
                    byte alphaByte = (byte)(cov * 255f + 0.5f);
                    pixels[dstRow + px] = new Color32(level, level, level, alphaByte);
                }
            }
            discTexture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
            discTexture.name = "RadioNavMoonDisc";
            discTexture.hideFlags = HideFlags.DontSave;
            discTexture.wrapMode = TextureWrapMode.Clamp;
            discTexture.filterMode = FilterMode.Bilinear;
            discTexture.SetPixels32(pixels);
            discTexture.Apply();
            if (material != null)
                material.mainTexture = discTexture;

            lastPhaseAngle = phaseAngle;
            lastLimbAngle = limbAngle;
        }

        private void LateUpdate()
        {
            TryUpgradeToBundledShader();

            Camera cam;
            float lat, lon;
            if (!CameraResolver.TryResolve(out cam)
                || !positionProvider.TryGetPosition(out lat, out lon))
            {
                meshRenderer.enabled = false;
                return;
            }

            bool outside = SkyVisibilityResolver.IsPlayerOutside();
            if (!outside)
            {
                meshRenderer.enabled = false;
                return;
            }

            DateTime utc = GameTimeResolver.GetUtcNow();
            double jd = CelestialEphemeris.JdFor(CelestialBody.Moon(), utc);
            double lstDeg = AstroMath.LstDeg(jd, lon);
            if (!AstroMath.MoonTopocentricRaDec(jd, lat, lstDeg,
                    out double moonRa, out double moonDec))
            {
                meshRenderer.enabled = false;
                return;
            }
            AstroMath.RaDecToEnu(moonRa, moonDec, lstDeg, lat,
                out double altRad, out _, out double e, out double n, out double u);
            if (altRad <= 0.0)
            {
                meshRenderer.enabled = false;
                return;
            }

            // Phase from the same ephemerides the worksheet uses.
            AstroMath.SunRaDec(SunEphemerisCalibration.JdTt(utc),
                out double sunRa, out double sunDec);
            double phaseAngle = MoonPhaseDisc.PhaseAngle(sunRa, sunDec, moonRa, moonDec);
            double limbAngle = MoonPhaseDisc.BrightLimbAngle(sunRa, sunDec, moonRa, moonDec);
            if (double.IsNaN(lastPhaseAngle)
                || Math.Abs(phaseAngle - lastPhaseAngle) > RebakePhaseDelta
                || Math.Abs(limbAngle - lastLimbAngle) > RebakePhaseDelta)
                RebuildTexture(phaseAngle, limbAngle);

            if (material != null)
            {
                // Fade light, not the body's silhouette: otherwise the dark
                // half becomes transparent in daylight and stars leak through.
                float visibility = SkyVisibilityResolver.GetVisibility();
                material.color = new Color(visibility, visibility, visibility, 1f);
                // Live sky render-queue override (clouds must blend over us).
                SkyRenderQueuePolicy.TryApply(material, SkyRenderQueueSwitch.QueueOverride);
                // Live cloud occlusion (UniStorm writes no depth).
                CloudOcclusionBinding.Apply(material);
            }

            float radius = CameraResolver.SafeRadius(cam);
            double diameter = MoonDiscScale.AngularDiameterDeg(jd, altRad);
            float size = (float)CelestialDiscRaster.QuadSide(radius, diameter);
            Vector3 direction = new Vector3((float)e, (float)u, (float)n).normalized;
            double latRad = lat * (Math.PI / 180.0);
            Vector3 celestialNorth = new Vector3(0f, (float)Math.Sin(latRad), (float)Math.Cos(latRad));
            Vector3 quadUp = Vector3.ProjectOnPlane(celestialNorth, -direction);
            if (quadUp.sqrMagnitude < 1e-6f)
                quadUp = Vector3.up;
            else
                quadUp.Normalize();
            transform.position = cam.transform.position + direction * radius;
            transform.rotation = Quaternion.LookRotation(
                cam.transform.position - transform.position, quadUp);
            transform.localScale = new Vector3(size, size, 1f);
            meshRenderer.enabled = true;
        }
    }
}
