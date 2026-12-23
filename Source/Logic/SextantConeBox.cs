using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Centred aiming reticle whose GAP equals the identification cone
    /// (author decisions 2026-09-22 / 2026-11-04): the four crosshair arms
    /// start at the cone's angular radius, so everything inside the gap is
    /// identifiable and the arms' inner ends mark the tolerance. The old
    /// square window lied at its corners (a body at 1.0° H + 1.0° V was
    /// inside the box but outside the cone). The projection is exact
    /// perspective (tan(cone)/tan(pipFov/2) — the linear form overstated the
    /// window by 12.3% at ×1); the render-target resolution cancels out. The
    /// arms run from the gap to the ocular edge (author 2026-11-05: "хочу,
    /// чтобы линии шли дальше по сторонам"), so the reticle reads like the
    /// classic split/sight lines with a tolerance hole in the middle. Pure,
    /// no Unity.
    /// </summary>
    public static class SextantConeBox
    {
        /// <summary>Diameter of the tolerance circle in canvas units for a
        /// cone, a PIP FOV (degrees) and the live ocular side — the gap
        /// between opposite arms. 0 when the FOV is unknown (the caller then
        /// leaves the reticle hidden).</summary>
        public static float DiameterUnits(double coneDeg, double pipFovDeg, float ocularSizeUnits)
        {
            if (!IsValidConeAngles(coneDeg, pipFovDeg))
                return 0f;
            float ocular = ocularSizeUnits > 0f && !float.IsNaN(ocularSizeUnits) && !float.IsInfinity(ocularSizeUnits)
                ? ocularSizeUnits : 600f;
            double halfFovRad = pipFovDeg * Math.PI / 360.0;
            double coneRad = coneDeg * Math.PI / 180.0;
            return (float)(Math.Tan(coneRad) / Math.Tan(halfFovRad) * ocular);
        }

        private static bool IsValidConeAngles(double coneDeg, double pipFovDeg)
        {
            return pipFovDeg > 0.0 && pipFovDeg < 180.0 && coneDeg > 0.0 && coneDeg < 90.0
                && !double.IsInfinity(pipFovDeg) && !double.IsInfinity(coneDeg);
        }

        /// <summary>Radius of the tolerance circle (half the diameter) — the
        /// distance from the ocular centre to each arm's inner end.</summary>
        public static float RadiusUnits(double coneDeg, double pipFovDeg, float ocularSizeUnits)
        {
            return DiameterUnits(coneDeg, pipFovDeg, ocularSizeUnits) * 0.5f;
        }

        /// <summary>Length of one crosshair arm: from the gap edge to the
        /// ocular rim (author 2026-11-05). A degenerate gap (negative/NaN, or
        /// wider than the ocular) returns 0 — the caller hides the arms.</summary>
        public static float ArmLengthUnits(float gapRadiusUnits, float ocularSizeUnits)
        {
            float ocular = ocularSizeUnits > 0f && !float.IsNaN(ocularSizeUnits)
                ? ocularSizeUnits : 600f;
            if (gapRadiusUnits < 0f || float.IsNaN(gapRadiusUnits))
                return 0f;
            float arm = ocular * 0.5f - gapRadiusUnits;
            return arm > 0f ? arm : 0f;
        }

        /// <summary>
        /// Thickness of the crosshair's hairlines: 1.5 pixels, in canvas units.
        /// The lines are centred on the middle of the screen, which lies between
        /// two pixel centres on an even side and on one on an odd side, so a line
        /// of a pixel or less can miss every centre and disappear (live at
        /// uiScale 0.99). 1.5 always covers two or one of them, the same on both
        /// sides, with a quarter of a pixel to spare for rounding.
        /// </summary>
        public static float HairlineUnits(float uiScale)
        {
            return 1.5f / uiScale;
        }
    }
}
