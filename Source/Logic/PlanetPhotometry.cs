using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Brightness and drawn colour of the four planets. V magnitudes follow
    /// Mallama and Hilton 2018 (arXiv:1808.01973), equations 3, 6, 8 and 10:
    /// the scale of the star catalogue and the formulas of JPL Horizons. Left
    /// out are the spin and seasons of Mars (up to 0.13 mag) and Venus less than
    /// 12 degrees from the Sun (equation 4). No Unity.
    /// </summary>
    public static class PlanetPhotometry
    {
        // North pole of Saturn, ecliptic J2000 (RA 40.59, Dec 83.54).
        private const double PoleX = 0.085479;
        private const double PoleY = 0.462442;
        private const double PoleZ = 0.882520;

        /// <summary>V magnitude seen from the Earth; planetId is 0 Venus,
        /// 1 Mars, 2 Jupiter, 3 Saturn.</summary>
        public static double VisualMagnitude(int planetId, double jd)
        {
            AstroMath.PlanetVectorsJ2000(planetId, jd, out double sx, out double sy, out double sz,
                out double x, out double y, out double z);
            double distances = Math.Sqrt((sx * sx + sy * sy + sz * sz) * (x * x + y * y + z * z));
            double light = 5.0 * Math.Log10(distances);
            // Phase angle Sun-planet-Earth, degrees.
            double a = Math.Acos(Math.Min(1.0, (sx * x + sy * y + sz * z) / distances)) * 180.0 / Math.PI;
            switch (planetId)
            {
                case 0:
                    return light - 4.384 + a * (-1.044e-3 + a * (3.687e-4 + a * (-2.814e-6 + a * 8.938e-9)));
                case 1:
                    return light - 1.601 + a * (0.02267 - a * 1.302e-4);
                case 2:
                    return light - 9.395 + a * (-3.7e-4 + a * 6.16e-4);
                default:
                    // The rings are lit for us only with the Sun and the Earth on one side.
                    double tilt = (sx * PoleX + sy * PoleY + sz * PoleZ)
                        * (x * PoleX + y * PoleY + z * PoleZ) / distances;
                    double ring = Math.Sqrt(Math.Max(0.0, tilt));
                    return light - 8.914 - 1.825 * ring + 0.026 * a - 0.378 * ring * Math.Exp(-2.25 * a);
            }
        }

        /// <summary>Colour index for StarColor that keeps the former planet
        /// colours. The measured B-V (0.8, 1.4, 0.8, 1.0) holds the tint of
        /// sunlight itself and would paint Venus and Jupiter orange.</summary>
        public static float ColorIndex(int planetId)
        {
            switch (planetId)
            {
                case 0: return 0.2f; // Venus, white
                case 1: return 1.4f; // Mars, reddish
                case 2: return 0.6f; // Jupiter, cream
                default: return 0.8f; // Saturn, yellowish
            }
        }
    }
}
