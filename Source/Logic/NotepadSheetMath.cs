using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure geometry math for top-bound notepad page flip and perforated tear-out deformation.
    /// Coordinate frame: X right (-W/2..+W/2), Y up (above pad surface), Z toward top binding (-H/2..+H/2).
    /// </summary>
    internal static class NotepadSheetMath
    {
        internal static void EvaluateFlipPoint(
            float u,
            float v,
            float progress01,
            bool forward,
            float sheetW,
            float sheetH,
            out float x,
            out float y,
            out float z)
        {
            float t = Clamp01(progress01);
            float s = SmoothStep(t);
            float fold = forward ? s : (1f - s);

            // Hinge along top edge (v = 1, z = +sheetH * 0.5f).
            float distFromHinge = (1f - Clamp01(v)) * sheetH;
            float angle = fold * 3.00f; // 0..~172 deg over the top binding strip
            float sinPi = (float)Math.Sin(fold * Math.PI);
            float curlLag = sinPi * (1f - Clamp01(v)) * (1f - Clamp01(v)) * 0.022f;

            x = (Clamp01(u) - 0.5f) * sheetW;
            z = sheetH * 0.5f - distFromHinge * (float)Math.Cos(angle);
            y = distFromHinge * (float)Math.Sin(angle) + curlLag + 0.0008f;
        }

        internal static void EvaluateTearPoint(
            float u,
            float v,
            float progress01,
            float sheetW,
            float sheetH,
            out float x,
            out float y,
            out float z)
        {
            float t = Clamp01(progress01);
            float cu = Clamp01(u);
            float cv = Clamp01(v);

            float baseX = (cu - 0.5f) * sheetW;
            float baseZ = (cv - 0.5f) * sheetH;

            // Phase 1 (0..0.38): progressive rip from top-left across top perforation to top-right.
            float ripWave = Clamp01((t - cu * 0.24f) / 0.22f);
            float ripLift = SmoothStep(ripWave) * (0.012f + cv * 0.024f);

            // Phase 2 (0.30..1.0): sheet lifts, curls diagonally, tilts, and drifts off to the right-front.
            float fly = SmoothStep(Clamp01((t - 0.28f) / 0.72f));
            float twistAngle = fly * 0.55f;
            float cosA = (float)Math.Cos(twistAngle);
            float sinA = (float)Math.Sin(twistAngle);
            float rotX = baseX * cosA - baseZ * sinA;
            float rotZ = baseX * sinA + baseZ * cosA;

            float diagCurl = fly * (cu - 0.5f) * (cv - 0.5f) * 0.055f;
            float shrink = 1f - fly * 0.35f;

            x = rotX * shrink + fly * 0.14f;
            z = rotZ * shrink - fly * 0.09f;
            y = 0.0012f + ripLift + fly * 0.075f - fly * fly * 0.045f + diagCurl;
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f)
                return 0f;
            if (value >= 1f)
                return 1f;
            return value;
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }
    }

}
