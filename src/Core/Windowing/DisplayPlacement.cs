namespace DeskDot.Core.Windowing;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;
}

public sealed record DisplayMonitorDescriptor(
    string DeviceName,
    bool IsPrimary,
    PixelRect Bounds,
    PixelRect WorkArea,
    uint DpiX,
    uint DpiY)
{
    public double ScaleFactor => DpiX > 0 ? DpiX / 96.0 : 1.0;

    public string DisplaySummary =>
        $"{(IsPrimary ? "Primary · " : string.Empty)}{Bounds.Width}×{Bounds.Height} @ {Math.Round(ScaleFactor * 100)}%";
}

public sealed record OverlayWindowPlacement(
    int PhysicalX,
    int PhysicalY,
    int PhysicalWidth,
    int PhysicalHeight,
    double LogicalLeft,
    double LogicalTop,
    double LogicalWidth,
    double LogicalHeight,
    double DpiScale);
