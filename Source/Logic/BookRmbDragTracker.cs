using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Distinguishes a short RMB click (close book) from RMB hold-and-drag (move book in hands).
    /// </summary>
    internal sealed class BookRmbDragTracker
    {
        private bool isHeld;
        private bool isDragging;
        private float accumulatedPx;
        private float lastX;
        private float lastY;

        internal bool IsHeld { get { return isHeld; } }
        internal bool IsDragging { get { return isDragging; } }

        internal void Begin(float mouseX, float mouseY)
        {
            isHeld = true;
            isDragging = false;
            accumulatedPx = 0f;
            lastX = mouseX;
            lastY = mouseY;
        }

        internal bool Move(float mouseX, float mouseY, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            if (!isHeld)
                return false;

            float stepX = mouseX - lastX;
            float stepY = mouseY - lastY;
            lastX = mouseX;
            lastY = mouseY;
            if (stepX == 0f && stepY == 0f)
                return isDragging;

            accumulatedPx += (float)Math.Sqrt(stepX * stepX + stepY * stepY);
            if (!isDragging && accumulatedPx >= BookHandPanMath.DragThresholdPx)
                isDragging = true;

            if (!isDragging)
                return false;

            dx = stepX;
            dy = stepY;
            return true;
        }

        internal bool End(out bool wasQuickClick)
        {
            wasQuickClick = isHeld && !isDragging;
            bool ended = isHeld;
            Reset();
            return ended;
        }

        internal void Reset()
        {
            isHeld = false;
            isDragging = false;
            accumulatedPx = 0f;
        }
    }

}
