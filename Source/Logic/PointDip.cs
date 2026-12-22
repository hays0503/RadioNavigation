using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Dip of the sea horizon for point-body sights (stars, planets, Moon
    /// centre). The eyepiece draws the horizon depressed by the eye height and
    /// the water curvature (<see cref="SolarSeaHorizon"/>, ≈4.35′ at 5.1 m), so
    /// a sextant reading is that much too high. The Sun's F VIII already holds
    /// the dip; every other body subtracts the rendered depression here, the
    /// same horizon the player brought the body down to.
    /// </summary>
    public static class PointDip
    {
        /// <summary>Largest dip accepted (′): 14 m eye ≈ 6.6′ plus margin.</summary>
        public const double MaxArcMin = 10.0;

        public static bool TryArcMin(SunDiscSighting horizon, out double dipArcMin)
        {
            dipArcMin = 0.0;
            if (!horizon.HorizonKnown)
                return false;
            double dip = -horizon.HorizonAltitudeDeg * 60.0;
            if (double.IsNaN(dip) || double.IsInfinity(dip) || dip < 0.0 || dip > MaxArcMin
                || double.IsNaN(horizon.EyeHeightM) || horizon.EyeHeightM < 0.0)
                return false;
            dipArcMin = dip;
            return true;
        }
    }
}
