using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure camera-plane hand-panning math for holding and repositioning the 3D manual with RMB drag.
    /// </summary>
    internal static class BookHandPanMath
    {
        internal const float MaxPanRightM = 0.175f;
        internal const float MaxPanUpM = 0.125f;
        internal const float DragThresholdPx = 6f;

        internal static void StepPan(
            ref float panRightM,
            ref float panUpM,
            float deltaPxX,
            float deltaPxY,
            float readingDistanceM,
            float screenHeightPx,
            float cameraFovDeg)
        {
            if (float.IsNaN(deltaPxX) || float.IsInfinity(deltaPxX)
                || float.IsNaN(deltaPxY) || float.IsInfinity(deltaPxY)
                || float.IsNaN(readingDistanceM) || float.IsInfinity(readingDistanceM)
                || readingDistanceM <= 0.01f)
            {
                return;
            }

            float clampedFov = Clamp(cameraFovDeg, 15f, 110f);
            float fovRad = clampedFov * ((float)Math.PI / 180f);
            float visibleHeightM = 2f * readingDistanceM * (float)Math.Tan(fovRad * 0.5f);
            float metersPerPx = visibleHeightM / Math.Max(1f, screenHeightPx);

            panRightM = Clamp(panRightM + deltaPxX * metersPerPx, -MaxPanRightM, MaxPanRightM);
            panUpM = Clamp(panUpM + deltaPxY * metersPerPx, -MaxPanUpM, MaxPanUpM);
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

}
