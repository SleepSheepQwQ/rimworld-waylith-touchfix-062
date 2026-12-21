using System;

namespace AgentTouchFix
{
    /// <summary>
    /// Pure placement math for touch-originated FloatMenus. Coordinates match vanilla
    /// FloatMenu.SetInitialSizeAndPosition: add the 4 px horizontal shift, then clamp inside the
    /// logical screen. The raw input point is in top-left physical pixels.
    /// </summary>
    internal static class TouchMenuPlacement
    {
        internal const float HorizontalShift = 4f;

        internal static bool TryCompute(
            float rawX,
            float rawY,
            float uiScale,
            float screenWidth,
            float screenHeight,
            float menuWidth,
            float menuHeight,
            out float x,
            out float y)
        {
            x = 0f;
            y = 0f;
            if (!Finite(rawX) || !Finite(rawY) || !Finite(uiScale)
                || !Finite(screenWidth) || !Finite(screenHeight)
                || !Finite(menuWidth) || !Finite(menuHeight))
                return false;
            if (uiScale <= 0f || screenWidth <= 0f || screenHeight <= 0f
                || menuWidth <= 0f || menuHeight <= 0f)
                return false;

            float maxX = Math.Max(0f, screenWidth - menuWidth);
            float maxY = Math.Max(0f, screenHeight - menuHeight);
            x = Clamp(rawX / uiScale + HorizontalShift, 0f, maxX);
            y = Clamp(rawY / uiScale, 0f, maxY);
            return true;
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
