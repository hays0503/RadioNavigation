using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Moves the eye's shadow over the ocular ("lune in the ocular"). It is fed
    /// with the turn rate of the view (SextantPipPose.AimRate), not with the mouse
    /// and not with the alidade: a view that stands still has no shadow. One layer
    /// lies over both halves, so they share one offset. Motion and shape are in
    /// <see cref="SextantLuneMath"/>.
    /// </summary>
    internal sealed class SextantLuneOverlay
    {
        private const string LogPrefix = "[RadioNav][Sextant]";
        private const float PollSeconds = 1f;
        private const float LogSeconds = 1f;

        /// <summary>A smaller move of the centre (0.05 pixels) is not drawn.</summary>
        private const double MinMoveUnits = 1e-4;

        private static readonly int ShaderOffsetId = Shader.PropertyToID("_LuneOffset");
        private static readonly int ShaderStrengthId = Shader.PropertyToID("_LuneStrength");
        private static readonly int ShaderRimLightId = Shader.PropertyToID("_LuneRimLight");
        private static readonly int ApertureCoverageVersionId =
            Shader.PropertyToID("_ApertureCoverageVersion");

        private Image layer;
        private SextantLuneState state;
        private SextantLuneOffset drawn;
        private bool shadowOn = true;
        private int probePercent;
        private bool bundleHasCoverageFix;
        private float settingsTimer;
        private float logTimer;

        /// <summary>Takes over a new ocular: its shadow layer and the aperture
        /// material of the views.</summary>
        public void Bind(Image shadowLayer, Material apertureMaterial)
        {
            layer = shadowLayer;
            SwitchOffShaderShadow(apertureMaterial);
            ReportBundleVersion(apertureMaterial);
            Reset();
        }

        /// <summary>Brings the eye back to the axis (sextant closed or rebuilt).
        /// The preferences are read again on the next open frame.</summary>
        public void Reset()
        {
            state = default(SextantLuneState);
            Draw(default(SextantLuneOffset));
            settingsTimer = 0f;
        }

        /// <summary>One frame: dt in seconds, the turn rate of the view in deg/s.</summary>
        public void Tick(float dt, bool open, double yawRateDegPerSec, double pitchRateDegPerSec)
        {
            PollSettings();
            if (!open || !shadowOn)
            {
                state = default(SextantLuneState);
                MoveTo(default(SextantLuneOffset));
                return;
            }

            state = SextantLuneMath.Step(state, yawRateDegPerSec, pitchRateDegPerSec, dt);
            SextantLuneOffset offset = probePercent > 0
                ? SextantLuneMath.ProbeOffset(probePercent)
                : SextantLuneMath.Offset(state);
            if (MoveTo(offset))
                LogRateLimited(yawRateDegPerSec, pitchRateDegPerSec);
        }

        private bool MoveTo(SextantLuneOffset offset)
        {
            if (Math.Abs(offset.X - drawn.X) < MinMoveUnits
                && Math.Abs(offset.Y - drawn.Y) < MinMoveUnits)
                return false;
            Draw(offset);
            return true;
        }

        /// <summary>Puts centre and size into the anchors of the layer, so that it
        /// follows the ocular through every UI scale and window size.</summary>
        private void Draw(SextantLuneOffset offset)
        {
            drawn = offset;
            if (layer == null)
                return;
            Vector2 centre = new Vector2(
                0.5f + 0.5f * (float)offset.X, 0.5f + 0.5f * (float)offset.Y);
            Vector2 half = Vector2.one * (0.5f * (float)SextantLuneMath.QuadHalfSideUnits);
            layer.rectTransform.anchorMin = centre - half;
            layer.rectTransform.anchorMax = centre + half;
        }

        private void PollSettings()
        {
            settingsTimer -= Time.unscaledDeltaTime;
            if (settingsTimer > 0f)
                return;
            settingsTimer = PollSeconds;
            shadowOn = PlayerPrefs.GetInt(SextantLuneMath.StrengthPrefsKey, 1) != 0;
            probePercent = PlayerPrefs.GetInt(SextantLuneMath.ProbePrefsKey, 0);
            if (layer != null)
                layer.enabled = shadowOn;
        }

        /// <summary>The bundled aperture shader has a hard-edged shadow of its own.
        /// The layer replaces it.</summary>
        private static void SwitchOffShaderShadow(Material material)
        {
            if (material == null || !material.HasProperty(ShaderStrengthId))
                return;
            material.SetVector(ShaderOffsetId, Vector4.zero);
            material.SetFloat(ShaderStrengthId, 0f);
            material.SetFloat(ShaderRimLightId, 0f);
        }

        /// <summary>
        /// Unity strips the shader's text from the AssetBundle, so a marker
        /// property tells whether the loaded one has the inward-only aperture edge.
        /// </summary>
        private void ReportBundleVersion(Material material)
        {
            if (material == null)
                return;
            bundleHasCoverageFix = material.HasProperty(ApertureCoverageVersionId)
                && material.GetFloat(ApertureCoverageVersionId) >= 0.5f;
            if (!bundleHasCoverageFix)
                Debug.LogWarning(LogPrefix + " _ApertureCoverageVersion is missing or 0 in the "
                    + "bundled aperture shader: the bundle is older than the inward-only "
                    + "aperture edge. Rebuild Bundles/testui in the Unity project.");
        }

        private void LogRateLimited(double yawRateDegPerSec, double pitchRateDegPerSec)
        {
            logTimer -= Time.unscaledDeltaTime;
            if (logTimer > 0f)
                return;
            logTimer = LogSeconds;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} LUNE offset={1} rate={2:F1},{3:F1}deg/s probe={4} aperturefix={5}",
                LogPrefix, drawn, yawRateDegPerSec, pitchRateDegPerSec, probePercent,
                bundleHasCoverageFix ? 1 : 0));
        }
    }
}
