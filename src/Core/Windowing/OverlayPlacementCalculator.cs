using System;

namespace DeskDot.Core.Windowing;

public static class OverlayPlacementCalculator
{
    public static OverlayWindowPlacement Calculate(
        DisplayMonitorDescriptor monitor,
        double logicalWidth,
        double logicalHeight)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        if (!double.IsFinite(logicalWidth) || logicalWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalWidth), "Logical width must be positive.");
        }

        if (!double.IsFinite(logicalHeight) || logicalHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalHeight), "Logical height must be positive.");
        }

        double scale = monitor.ScaleFactor;
        if (!double.IsFinite(scale) || scale < 0.5)
        {
            scale = 1.0;
        }

        int physicalWidth = Math.Max(1, (int)Math.Round(logicalWidth * scale, MidpointRounding.AwayFromZero));
        int physicalHeight = Math.Max(1, (int)Math.Round(logicalHeight * scale, MidpointRounding.AwayFromZero));

        PixelRect horizontalArea = monitor.WorkArea.Width > 0 ? monitor.WorkArea : monitor.Bounds;
        double centerX = horizontalArea.Left + (horizontalArea.Width / 2.0);
        int rawX = (int)Math.Round(centerX - (physicalWidth / 2.0), MidpointRounding.AwayFromZero);

        int maxLeft = Math.Max(horizontalArea.Left, horizontalArea.Right - physicalWidth);
        int physicalX = Math.Clamp(rawX, horizontalArea.Left, maxLeft);

        // Sit flush on the physical top edge unless a top-docked taskbar occupies the top strip.
        bool hasTopTaskbar = monitor.WorkArea.Top > monitor.Bounds.Top;
        int physicalY = hasTopTaskbar ? monitor.WorkArea.Top : monitor.Bounds.Top;

        return new OverlayWindowPlacement(
            PhysicalX: physicalX,
            PhysicalY: physicalY,
            PhysicalWidth: physicalWidth,
            PhysicalHeight: physicalHeight,
            LogicalLeft: physicalX / scale,
            LogicalTop: physicalY / scale,
            LogicalWidth: logicalWidth,
            LogicalHeight: logicalHeight,
            DpiScale: scale);
    }
}
