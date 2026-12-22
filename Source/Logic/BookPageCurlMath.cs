using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure Skyrim-style page-curl kinematics: computes 3D local vertex positions
    /// for a book leaf sweeping from right (+X, t=0) to left (-X, t=1) with natural
    /// diagonal corner peel and open-book spine arch. Zero Unity dependencies.
    /// </summary>
    internal static class BookPageCurlMath
    {
        internal const float OpenBookArchHeightM = 0.0085f;
        internal const float OpenMinEdgeHeightM = 0.0028f;
        internal const float OpenMaxEdgeHeightM = 0.0092f;
        internal const float OpenPagePullInM = 0.0105f;
        internal const float CoverOpenAngleDeg = 180f;
        internal const float CornerLagU = 0.16f;
        internal const float CornerLagV = 0.12f;

        internal static void ComputeOpenEdgeHeights(
            int spread,
            int totalSpreads,
            float coverOpen01,
            out float leftEdgeHeightM,
            out float rightEdgeHeightM)
        {
            float leftRatio, rightRatio;
            BookNavigationState.ComputeStackRatios(spread, totalSpreads, out leftRatio, out rightRatio);
            float open = BookNavigationState.Clamp01(coverOpen01);
            float span = OpenMaxEdgeHeightM - OpenMinEdgeHeightM;
            leftEdgeHeightM = (OpenMinEdgeHeightM + span * leftRatio) * open;
            rightEdgeHeightM = OpenMinEdgeHeightM + span * (1f - open + rightRatio * open);
        }

        internal static float ComputeEffectiveOpenPageWidth(float pageWidth, float archScale)
        {
            return pageWidth - OpenPagePullInM * BookNavigationState.Clamp01(archScale);
        }

        internal static void EvaluateStaticPagePoint(
            float pageWidth,
            float pageHeight,
            bool isLeftPage,
            float u,
            float v,
            out float x,
            out float y,
            out float z)
        {
            EvaluateStaticPagePoint(pageWidth, pageHeight, isLeftPage, u, v, 0f, 1f, out x, out y, out z);
        }

        internal static void EvaluateStaticPagePoint(
            float pageWidth,
            float pageHeight,
            bool isLeftPage,
            float u,
            float v,
            float sideEdgeHeight,
            float archScale,
            out float x,
            out float y,
            out float z)
        {
            // u in [0..1] left->right on the printed page; distance from spine is distU in [0..1].
            // Both left and right pages meet at y = 0 at distU = 0 (shared bound spine valley, zero cliff).
            // Curved open pages foreshorten horizontally by OpenPagePullInM so fanned lower pages show cleanly.
            float distU = isLeftPage ? (1f - u) : u;
            float sign = isLeftPage ? -1f : 1f;
            float effW = ComputeEffectiveOpenPageWidth(pageWidth, archScale);
            float inv = 1f - distU;
            float spineRise = 1f - inv * inv * inv;
            float arch = OpenBookArchHeightM * archScale * (float)Math.Sin(Math.PI * Math.Pow(distU, 0.72));
            x = sign * distU * effW;
            y = sideEdgeHeight * spineRise + arch;
            z = (v - 0.5f) * pageHeight;
        }

        internal static void EvaluateTurningPagePoint(
            float pageWidth,
            float pageHeight,
            float uFromSpine,
            float vBottomToTop,
            float curlT,
            out float x,
            out float y,
            out float z)
        {
            EvaluateTurningPagePoint(pageWidth, pageHeight, uFromSpine, vBottomToTop, curlT, 0f, 0f, out x, out y, out z);
        }

        internal static void EvaluateTurningPagePoint(
            float pageWidth,
            float pageHeight,
            float uFromSpine,
            float vBottomToTop,
            float curlT,
            float rightEdgeHeight,
            float leftEdgeHeight,
            out float x,
            out float y,
            out float z)
        {
            float t = BookNavigationState.Clamp01(curlT);
            // Outer edge (u=1) and bottom corner (v=0) trail the spine & top corner slightly (Skyrim peel).
            float lag = CornerLagU * uFromSpine + CornerLagV * (1f - vBottomToTop);
            float scale = 1f + CornerLagU + CornerLagV;
            float localT = BookNavigationState.Clamp01(t * scale - lag);
            float eased = BookNavigationState.SmoothStep(localT);

            // Base swing angle: 0 rad = flat right (+X), PI rad = flat left (-X)
            double angle = eased * Math.PI;
            double liftFactor = Math.Sin(angle);

            // Subtle flexible S-bend along u while mid-air
            double bendRad = 0.28 * liftFactor * Math.Sin(Math.PI * uFromSpine);
            double effAngle = angle - bendRad * (1.0 - 0.5 * uFromSpine);
            double r = uFromSpine * ComputeEffectiveOpenPageWidth(pageWidth, 1f);

            // Blend seamlessly into open-book spine valley + arch at both rest endpoints (t=0 and t=1)
            double inv = 1.0 - uFromSpine;
            double spineRise = 1.0 - inv * inv * inv;
            double targetEdgeH = rightEdgeHeight + (leftEdgeHeight - rightEdgeHeight) * eased;
            double restProfile = (targetEdgeH * spineRise + OpenBookArchHeightM * Math.Sin(Math.PI * Math.Pow(uFromSpine, 0.72))) * (1.0 - liftFactor);
            double dynamicLift = 0.012 * liftFactor * Math.Sin(Math.PI * uFromSpine);

            x = (float)(r * Math.Cos(effAngle));
            y = (float)(r * Math.Sin(effAngle) + restProfile + dynamicLift);
            // Slight organic diagonal Z-skew at mid-turn
            z = (vBottomToTop - 0.5f) * pageHeight + (float)(0.0045 * liftFactor * uFromSpine * (0.5 - vBottomToTop));
        }
    }

}
