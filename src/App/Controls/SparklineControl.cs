using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using MediaPoint = System.Windows.Point;

namespace DeskDot.App.Controls;

public sealed class SparklineControl : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples),
        typeof(IReadOnlyList<double>),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FixedMaximumProperty = DependencyProperty.Register(
        nameof(FixedMaximum),
        typeof(double),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(
        nameof(AutoScale),
        typeof(bool),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush),
        typeof(MediaBrush),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(System.Windows.Media.Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Samples
    {
        get => (IReadOnlyList<double>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public double FixedMaximum
    {
        get => (double)GetValue(FixedMaximumProperty);
        set => SetValue(FixedMaximumProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public MediaBrush StrokeBrush
    {
        get => (MediaBrush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 2 || height <= 2)
        {
            return;
        }

        IReadOnlyList<double>? samples = Samples;
        if (samples is null || samples.Count < 2)
        {
            return;
        }

        double maxVal = FixedMaximum;
        if (AutoScale)
        {
            double observedMax = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (double.IsFinite(samples[i]) && samples[i] > observedMax)
                {
                    observedMax = samples[i];
                }
            }

            maxVal = Math.Max(1.0, observedMax * 1.15);
        }
        else if (!double.IsFinite(maxVal) || maxVal <= 0)
        {
            maxVal = 100.0;
        }

        int count = samples.Count;
        double stepX = width / Math.Max(1, count - 1);
        double padY = 2.0;
        double plotHeight = Math.Max(2.0, height - (padY * 2));

        StreamGeometry lineGeometry = new();
        StreamGeometry fillGeometry = new();

        using (StreamGeometryContext lineCtx = lineGeometry.Open())
        using (StreamGeometryContext fillCtx = fillGeometry.Open())
        {
            MediaPoint first = ComputePoint(0, samples[0], stepX, height, padY, plotHeight, maxVal);
            lineCtx.BeginFigure(first, isFilled: false, isClosed: false);

            fillCtx.BeginFigure(new MediaPoint(first.X, height), isFilled: true, isClosed: true);
            fillCtx.LineTo(first, isStroked: false, isSmoothJoin: false);

            MediaPoint last = first;
            for (int i = 1; i < count; i++)
            {
                MediaPoint pt = ComputePoint(i, samples[i], stepX, height, padY, plotHeight, maxVal);
                lineCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                fillCtx.LineTo(pt, isStroked: false, isSmoothJoin: true);
                last = pt;
            }

            fillCtx.LineTo(new MediaPoint(last.X, height), isStroked: false, isSmoothJoin: false);
        }

        lineGeometry.Freeze();
        fillGeometry.Freeze();

        MediaBrush stroke = StrokeBrush ?? System.Windows.Media.Brushes.DeepSkyBlue;
        if (stroke is SolidColorBrush scb)
        {
            MediaColor soft = MediaColor.FromArgb(0x2A, scb.Color.R, scb.Color.G, scb.Color.B);
            SolidColorBrush fillBrush = new(soft);
            fillBrush.Freeze();
            drawingContext.DrawGeometry(fillBrush, null, fillGeometry);
        }

        MediaPen pen = new(stroke, 1.5)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, lineGeometry);
    }

    private static MediaPoint ComputePoint(
        int index,
        double value,
        double stepX,
        double height,
        double padY,
        double plotHeight,
        double maxVal)
    {
        double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.0, maxVal) : 0.0;
        double norm = clamped / maxVal;
        double x = index * stepX;
        double y = (height - padY) - (norm * plotHeight);
        return new MediaPoint(x, y);
    }
}
