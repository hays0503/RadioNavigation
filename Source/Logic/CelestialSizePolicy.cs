using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Policy and angular-diameter calibration for resizing UBOAT's main-sky
    /// TOD_Sky Sun and Moon meshes without affecting sextant optics or ephemeris
    /// calculations.
    ///
    /// Separation of concerns:
    ///  - Sextant PIP cameras render ONLY our physically exact measuring discs
    ///    (SunDiscRenderer and MoonDiscRenderer on PIP-only layer 7, ~0.52-0.54 deg
    ///    Sun and ~0.48-0.58 deg Moon) while SextantCelestialRenderScopePatch
    ///    hides the native TOD_Sky discs during PIP passes.
    ///  - Main Camera shows UBOAT's native TOD_Sky Sun and crater-textured Moon
    ///    scaled by MainSkyVisualMultiplier (2.0x true angular diameter -> ~1.05 deg
    ///    Sun and ~1.04 deg Moon), shrinking stock UBOAT's bloated ~2.0 deg Sun and
    ///    ~2.88 deg Moon while keeping both bodies clearly readable on a wide
    ///    ~66 deg deck FOV.
    ///
    /// Live-measured TOD_Sky geometry (2026-12-02, com.uboat.dependencies.dll):
    ///  - UpdateCelestials places Sun and Moon at unit dome distance (r = 1) with
    ///    SunTransform.localScale  = 8 * tan(pi/360 * Sun.MeshSize)
    ///    MoonTransform.localScale = 4 * tan(pi/360 * Moon.MeshSize)
    ///  - Both shipping meshes have local bounds extent = 1.0 (radius = 1.0).
    /// </summary>
    public static class CelestialSizePolicy
    {
        /// <summary>PlayerPrefs toggle (1 = calibrated main-sky sizes, 0 = stock UBOAT sizes).</summary>
        public const string PrefsKey = "RadioNav.TrueCelestialScale";

        /// <summary>Visual scale multiplier applied ONLY to Main Camera TOD_Sky discs
        /// relative to true physical angular diameter (~0.52-0.54 deg * 2 = ~1.05 deg).
        /// Never applied to sextant measuring discs.</summary>
        public const double MainSkyVisualMultiplier = 2.0;

        /// <summary>Mean solar angular diameter (degrees) used if ephemeris input is invalid.</summary>
        public const float DefaultSunDiameterDeg = 0.533f;

        /// <summary>Mean lunar angular diameter (degrees) used if ephemeris input is invalid.</summary>
        public const float DefaultMoonDiameterDeg = 0.518f;

        /// <summary>Physical solar diameter envelope (~31.4' aphelion to ~32.6' perihelion + margin).</summary>
        public const float MinSunDiameterDeg = 0.50f;
        public const float MaxSunDiameterDeg = 0.57f;

        /// <summary>Physical lunar diameter envelope (~29.0' apogee to ~33.9' perigee + margin).</summary>
        public const float MinMoonDiameterDeg = 0.46f;
        public const float MaxMoonDiameterDeg = 0.60f;

        /// <summary>Default local-space mesh radius measured on UBOAT's TOD_Sky Sun/Moon meshes.</summary>
        public const float DefaultMeshExtent = 1.0f;

        /// <summary>TOD_Sky.UpdateCelestials scale multiplier for SunTransform.localScale.</summary>
        public const double TodSunScaleFactor = 8.0;

        /// <summary>TOD_Sky.UpdateCelestials scale multiplier for MoonTransform.localScale.</summary>
        public const double TodMoonScaleFactor = 4.0;

        /// <summary>Fraction of the Sun quad half-extent occupied by the bright solar disc
        /// (measured live 2026-12-02: ~56-64 px core inside ~120 px FWHM quad).</summary>
        public const double TodSunCoreFraction = 0.5;

        private const double DegToHalfRad = Math.PI / 360.0;

        public static bool ShouldApplyScale(bool preferenceOn)
        {
            return preferenceOn;
        }

        /// <summary>
        /// Converts a physical solar angular diameter (degrees) into the TOD_Sky
        /// Sun.MeshSize parameter for Main Camera (~1.05 deg visual disc).
        /// </summary>
        public static float ResolveSunMeshSize(double physicalDiameterDeg, float meshExtent = DefaultMeshExtent)
        {
            double targetDeg = ClampDiameter(
                physicalDiameterDeg, MinSunDiameterDeg, MaxSunDiameterDeg, DefaultSunDiameterDeg)
                * MainSkyVisualMultiplier;
            double effectiveGain = TodSunScaleFactor * TodSunCoreFraction * SanitizeExtent(meshExtent);
            return InverseTodMeshSize(targetDeg, effectiveGain);
        }

        /// <summary>
        /// Converts a physical lunar angular diameter (degrees) into the TOD_Sky
        /// Moon.MeshSize parameter for Main Camera (~1.04 deg visual disc with craters).
        /// </summary>
        public static float ResolveMoonMeshSize(double physicalDiameterDeg, float meshExtent = DefaultMeshExtent)
        {
            double targetDeg = ClampDiameter(
                physicalDiameterDeg, MinMoonDiameterDeg, MaxMoonDiameterDeg, DefaultMoonDiameterDeg)
                * MainSkyVisualMultiplier;
            double effectiveGain = TodMoonScaleFactor * SanitizeExtent(meshExtent);
            return InverseTodMeshSize(targetDeg, effectiveGain);
        }

        private static float InverseTodMeshSize(double targetDiameterDeg, double effectiveGain)
        {
            double tanHalfTarget = Math.Tan(targetDiameterDeg * DegToHalfRad);
            double meshSizeDeg = Math.Atan(tanHalfTarget / effectiveGain) / DegToHalfRad;
            return (float)meshSizeDeg;
        }

        private static double SanitizeExtent(float meshExtent)
        {
            if (float.IsNaN(meshExtent) || float.IsInfinity(meshExtent) || meshExtent <= 0.05f || meshExtent > 10f)
                return DefaultMeshExtent;
            return meshExtent;
        }

        private static double ClampDiameter(double value, float min, float max, float fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
                return fallback;
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }
}
