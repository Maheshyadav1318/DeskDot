using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using MediaGeometry = System.Windows.Media.Geometry;
using MediaPoint = System.Windows.Point;
using MediaSize = System.Windows.Size;

namespace DeskDot.App.Controls;

public sealed class NotchShape : Shape
{
    public static readonly DependencyProperty BodyWidthProperty = DependencyProperty.Register(
        nameof(BodyWidth),
        typeof(double),
        typeof(NotchShape),
        new FrameworkPropertyMetadata(
            200.0,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure,
            OnGeometryPropertyChanged));

    public static readonly DependencyProperty BodyHeightProperty = DependencyProperty.Register(
        nameof(BodyHeight),
        typeof(double),
        typeof(NotchShape),
        new FrameworkPropertyMetadata(
            32.0,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure,
            OnGeometryPropertyChanged));

    public static readonly DependencyProperty TopConcaveRadiusProperty = DependencyProperty.Register(
        nameof(TopConcaveRadius),
        typeof(double),
        typeof(NotchShape),
        new FrameworkPropertyMetadata(
            10.0,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnGeometryPropertyChanged));

    public static readonly DependencyProperty BottomCornerRadiusProperty = DependencyProperty.Register(
        nameof(BottomCornerRadius),
        typeof(double),
        typeof(NotchShape),
        new FrameworkPropertyMetadata(
            14.0,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnGeometryPropertyChanged));

    public event EventHandler? GeometryUpdated;

    private static void OnGeometryPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NotchShape shape)
        {
            shape.GeometryUpdated?.Invoke(shape, EventArgs.Empty);
        }
    }

    public double BodyWidth
    {
        get => (double)GetValue(BodyWidthProperty);
        set => SetValue(BodyWidthProperty, value);
    }

    public double BodyHeight
    {
        get => (double)GetValue(BodyHeightProperty);
        set => SetValue(BodyHeightProperty, value);
    }

    public double TopConcaveRadius
    {
        get => (double)GetValue(TopConcaveRadiusProperty);
        set => SetValue(TopConcaveRadiusProperty, value);
    }

    public double BottomCornerRadius
    {
        get => (double)GetValue(BottomCornerRadiusProperty);
        set => SetValue(BottomCornerRadiusProperty, value);
    }

    protected override MediaGeometry DefiningGeometry
    {
        get
        {
            double canvasWidth = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? BodyWidth + (TopConcaveRadius * 2) : Width);
            return BuildNotchGeometry(canvasWidth, BodyWidth, BodyHeight, TopConcaveRadius, BottomCornerRadius, strokeTopEdge: false);
        }
    }

    protected override MediaSize MeasureOverride(MediaSize constraint)
    {
        double targetWidth = BodyWidth + (TopConcaveRadius * 2);
        double targetHeight = BodyHeight;

        if (!double.IsInfinity(constraint.Width))
        {
            targetWidth = Math.Max(targetWidth, constraint.Width);
        }

        if (!double.IsInfinity(constraint.Height))
        {
            targetHeight = Math.Max(targetHeight, constraint.Height);
        }

        return new MediaSize(targetWidth, targetHeight);
    }

    public static PathGeometry BuildNotchGeometry(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double topConcaveRadius,
        double bottomCornerRadius,
        bool strokeTopEdge = false)
    {
        double safeBodyWidth = Math.Max(24.0, bodyWidth);
        double safeBodyHeight = Math.Max(16.0, bodyHeight);
        double safeCanvasWidth = Math.Max(safeBodyWidth + 8.0, canvasWidth);

        double maxTopRadius = Math.Min(safeBodyHeight * 0.45, Math.Max(2.0, (safeCanvasWidth - safeBodyWidth) * 0.45));
        double rt = Math.Clamp(topConcaveRadius, 2.0, Math.Max(2.0, maxTopRadius));

        double maxBottomRadius = Math.Min(safeBodyHeight - rt - 1.0, safeBodyWidth * 0.45);
        double rb = Math.Clamp(bottomCornerRadius, 2.0, Math.Max(2.0, maxBottomRadius));

        double centerX = safeCanvasWidth / 2.0;
        double xLeft = centerX - (safeBodyWidth / 2.0);
        double xRight = centerX + (safeBodyWidth / 2.0);
        double xLeftOuter = xLeft - rt;
        double xRightOuter = xRight + rt;

        PathFigure figure = new()
        {
            StartPoint = new MediaPoint(xLeftOuter, 0.0),
            IsClosed = true,
            IsFilled = true,
        };

        // Top flat edge flush with screen bezel
        figure.Segments.Add(new LineSegment(new MediaPoint(xRightOuter, 0.0), strokeTopEdge));

        // Right concave inverse top corner curving inward into right flank
        figure.Segments.Add(new ArcSegment(
            new MediaPoint(xRight, rt),
            new MediaSize(rt, rt),
            0.0,
            isLargeArc: false,
            SweepDirection.Counterclockwise,
            isStroked: true));

        // Right vertical flank
        figure.Segments.Add(new LineSegment(new MediaPoint(xRight, safeBodyHeight - rb), isStroked: true));

        // Bottom-right rounded corner
        figure.Segments.Add(new ArcSegment(
            new MediaPoint(xRight - rb, safeBodyHeight),
            new MediaSize(rb, rb),
            0.0,
            isLargeArc: false,
            SweepDirection.Clockwise,
            isStroked: true));

        // Bottom flat edge
        figure.Segments.Add(new LineSegment(new MediaPoint(xLeft + rb, safeBodyHeight), isStroked: true));

        // Bottom-left rounded corner
        figure.Segments.Add(new ArcSegment(
            new MediaPoint(xLeft, safeBodyHeight - rb),
            new MediaSize(rb, rb),
            0.0,
            isLargeArc: false,
            SweepDirection.Clockwise,
            isStroked: true));

        // Left vertical flank
        figure.Segments.Add(new LineSegment(new MediaPoint(xLeft, rt), isStroked: true));

        // Left concave inverse top corner curving outward to screen bezel
        figure.Segments.Add(new ArcSegment(
            new MediaPoint(xLeftOuter, 0.0),
            new MediaSize(rt, rt),
            0.0,
            isLargeArc: false,
            SweepDirection.Counterclockwise,
            isStroked: true));

        PathGeometry geometry = new();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }
}
