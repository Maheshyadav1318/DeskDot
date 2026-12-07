using DeskDot.Core.Windowing;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class OverlayPlacementCalculatorTests
{
    [Fact]
    public void Calculate_Primary1080pBottomTaskbar_PlacesFlushTopCenter()
    {
        DisplayMonitorDescriptor monitor = new(
            DeviceName: @"\\.\DISPLAY1",
            IsPrimary: true,
            Bounds: new PixelRect(0, 0, 1920, 1080),
            WorkArea: new PixelRect(0, 0, 1920, 1032),
            DpiX: 96,
            DpiY: 96);

        OverlayWindowPlacement placement = OverlayPlacementCalculator.Calculate(monitor, 704, 236);

        Assert.Equal(608, placement.PhysicalX); // (1920 - 704) / 2
        Assert.Equal(0, placement.PhysicalY);
        Assert.Equal(704, placement.PhysicalWidth);
        Assert.Equal(236, placement.PhysicalHeight);
        Assert.Equal(1.0, placement.DpiScale);
    }

    [Fact]
    public void Calculate_HighDpiMonitor_ScalesPhysicalDimensionsAndPositionsAccurately()
    {
        DisplayMonitorDescriptor monitor = new(
            DeviceName: @"\\.\DISPLAY1",
            IsPrimary: true,
            Bounds: new PixelRect(0, 0, 3840, 2160),
            WorkArea: new PixelRect(0, 0, 3840, 2088),
            DpiX: 144,
            DpiY: 144);

        OverlayWindowPlacement placement = OverlayPlacementCalculator.Calculate(monitor, 704, 236);

        Assert.Equal(1.5, placement.DpiScale);
        Assert.Equal(1056, placement.PhysicalWidth);
        Assert.Equal(354, placement.PhysicalHeight);
        Assert.Equal(1392, placement.PhysicalX); // (3840 - 1056) / 2
        Assert.Equal(0, placement.PhysicalY);
    }

    [Fact]
    public void Calculate_SecondaryNegativeCoordinateMonitor_PositionsRelativeToMonitorBounds()
    {
        DisplayMonitorDescriptor monitor = new(
            DeviceName: @"\\.\DISPLAY2",
            IsPrimary: false,
            Bounds: new PixelRect(-1920, 120, 0, 1200),
            WorkArea: new PixelRect(-1920, 120, 0, 1152),
            DpiX: 96,
            DpiY: 96);

        OverlayWindowPlacement placement = OverlayPlacementCalculator.Calculate(monitor, 704, 236);

        Assert.Equal(-1312, placement.PhysicalX); // -1920 + (1920 - 704) / 2
        Assert.Equal(120, placement.PhysicalY);
    }

    [Fact]
    public void Calculate_TopDockedTaskbar_OffsetsBelowTaskbarWorkArea()
    {
        DisplayMonitorDescriptor monitor = new(
            DeviceName: @"\\.\DISPLAY1",
            IsPrimary: true,
            Bounds: new PixelRect(0, 0, 1920, 1080),
            WorkArea: new PixelRect(0, 48, 1920, 1080),
            DpiX: 96,
            DpiY: 96);

        OverlayWindowPlacement placement = OverlayPlacementCalculator.Calculate(monitor, 704, 236);

        Assert.Equal(48, placement.PhysicalY);
    }

    [Fact]
    public void Calculate_LeftAndRightTaskbars_CentersWithinWorkArea()
    {
        DisplayMonitorDescriptor leftTaskbar = new(
            DeviceName: @"\\.\DISPLAY1",
            IsPrimary: true,
            Bounds: new PixelRect(0, 0, 1920, 1080),
            WorkArea: new PixelRect(64, 0, 1920, 1080),
            DpiX: 96,
            DpiY: 96);

        OverlayWindowPlacement leftPlacement = OverlayPlacementCalculator.Calculate(leftTaskbar, 704, 236);
        Assert.Equal(640, leftPlacement.PhysicalX); // 64 + (1856 - 704) / 2

        DisplayMonitorDescriptor rightTaskbar = new(
            DeviceName: @"\\.\DISPLAY1",
            IsPrimary: true,
            Bounds: new PixelRect(0, 0, 1920, 1080),
            WorkArea: new PixelRect(0, 0, 1856, 1080),
            DpiX: 96,
            DpiY: 96);

        OverlayWindowPlacement rightPlacement = OverlayPlacementCalculator.Calculate(rightTaskbar, 704, 236);
        Assert.Equal(576, rightPlacement.PhysicalX); // (1856 - 704) / 2
    }
}
