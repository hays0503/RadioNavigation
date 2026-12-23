using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>The observer and the state of the sky.</summary>
    public struct SkyView
    {
        public DateTime Utc;
        public float LatDeg;
        public float LonDeg;
        public double LstDeg;
        public double LimitingMag;
        public float Fogginess;
        public float Adaptation;
    }

    /// <summary>One visible star or planet: direction (ENU) and look.</summary>
    public struct SkyPoint
    {
        public double East, North, Up;
        public float SizePx;
        public float R, G, B, Alpha;
    }

    /// <summary>
    /// Light of the stars and planets as the observer sees it. StarsMesh and the
    /// Sternspreiz streaks both draw from here, so they show the same bodies
    /// with the same light. No Unity.
    /// </summary>
    public static class SkyPoints
    {
        private const float MinVisibilityFactor = 0.002f;

        /// <summary>A planet at the place the sextant identifies and reduces,
        /// with its magnitude of the day and the boost of a navigation star.</summary>
        public static bool TryPlanet(int planetId, SkyView view, out SkyPoint point)
        {
            point = default(SkyPoint);
            if (!CelestialEphemeris.ComputeForObserver(CelestialBody.Planet(planetId), view.Utc,
                    view.LatDeg, view.LonDeg, out double raRad, out double decRad))
                return false;
            double vmag = PlanetPhotometry.VisualMagnitude(planetId, AstroMath.ToJulianDay(view.Utc));
            return TryProject(raRad, decRad, (float)vmag, PlanetPhotometry.ColorIndex(planetId), true,
                view, out point);
        }

        /// <summary>False when the body is below the horizon or too faint for
        /// this sky. The place is apparent RA/Dec of date.</summary>
        public static bool TryProject(double raRad, double decRad, float vmag, float bv, bool isNav,
            SkyView view, out SkyPoint point)
        {
            point = default(SkyPoint);
            AstroMath.RaDecToEnu(raRad, decRad, view.LstDeg, view.LatDeg,
                out double altRad, out _, out point.East, out point.North, out point.Up);

            double altDeg = altRad * 180.0 / Math.PI;
            if (altDeg <= AtmosphericExtinction.CullAltitudeDeg)
                return false;

            double hazeLoss = SkyBrightness.HazeLoss(altDeg, view.Fogginess);
            float skyFactor = SkyBrightness.VisibilityFactor(view.LimitingMag, vmag, hazeLoss);
            if (skyFactor <= MinVisibilityFactor)
                return false;

            double vEff = vmag + AtmosphericExtinction.MagnitudeLoss(altDeg);
            double bvEff = bv + AtmosphericExtinction.BvShift(altDeg);

            // INV-ALPHA (P4): the alpha is assembled ONCE here - Pogson base,
            // sky visibility (moonwash/twilight), horizon fade, eye adaptation.
            // The day/night fade of the whole layer is the caller's (GetVisibility).
            StarBrightness.BrightnessFor((float)vEff, isNav, out point.SizePx, out point.Alpha);
            point.Alpha *= skyFactor * AtmosphericExtinction.HorizonFade(altDeg) * view.Adaptation;
            StarColor.FromBv((float)bvEff, out point.R, out point.G, out point.B);
            return true;
        }
    }
}
