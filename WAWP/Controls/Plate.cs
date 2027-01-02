using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WAWP.Controls;

// A panel with straight, angled edges, like the facets of WAWP's hood: corners cut off at 45
// degrees (Cut, one length for each corner) and sides that lean (LeanLeft and LeanRight). Its
// background and edge follow that shape; what's inside is laid out as in an ordinary border and
// isn't cut. Drawn as one plain shape, so it costs no more than a border to redraw.
public sealed class Plate : Decorator
{
    // Pictures shown in a plate are drawn much smaller than they are, so smoothly.
    public Plate() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    private static FrameworkPropertyMetadata Draws(object value) =>
        new(value, FrameworkPropertyMetadataOptions.AffectsRender);

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background), typeof(Brush), typeof(Plate),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(
        nameof(BorderBrush), typeof(Brush), typeof(Plate),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
        nameof(Edge), typeof(double), typeof(Plate), Draws(0d));

    public static readonly DependencyProperty CutProperty = DependencyProperty.Register(
        nameof(Cut), typeof(CornerRadius), typeof(Plate), Draws(default(CornerRadius)));

    public static readonly DependencyProperty LeanLeftProperty = DependencyProperty.Register(
        nameof(LeanLeft), typeof(double), typeof(Plate), Draws(0d));

    public static readonly DependencyProperty LeanRightProperty = DependencyProperty.Register(
        nameof(LeanRight), typeof(double), typeof(Plate), Draws(0d));

    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(
        nameof(Padding), typeof(Thickness), typeof(Plate),
        new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Brush Background { get => (Brush)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush BorderBrush { get => (Brush)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }

    // How thick the edge is drawn, inside the shape.
    public double Edge { get => (double)GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    // How much is cut off each corner: top left, top right, bottom right, bottom left.
    public CornerRadius Cut { get => (CornerRadius)GetValue(CutProperty); set => SetValue(CutProperty, value); }

    // How far a side leans in: at the bottom when it's more than 0, at the top when it's less.
    public double LeanLeft { get => (double)GetValue(LeanLeftProperty); set => SetValue(LeanLeftProperty, value); }
    public double LeanRight { get => (double)GetValue(LeanRightProperty); set => SetValue(LeanRightProperty, value); }

    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }

    protected override Size MeasureOverride(Size available)
    {
        var (across, down) = (Padding.Left + Padding.Right, Padding.Top + Padding.Bottom);
        if (Child is null)
            return new Size(across, down);
        Child.Measure(new Size(Math.Max(0, available.Width - across), Math.Max(0, available.Height - down)));
        return new Size(Child.DesiredSize.Width + across, Child.DesiredSize.Height + down);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(
            Padding.Left,
            Padding.Top,
            Math.Max(0, final.Width - Padding.Left - Padding.Right),
            Math.Max(0, final.Height - Padding.Top - Padding.Bottom)
        ));
        return final;
    }

    protected override void OnRender(DrawingContext context)
    {
        var inset = BorderBrush is null ? 0 : Edge / 2;
        if (ActualWidth <= 2 * inset || ActualHeight <= 2 * inset)
            return;
        var points = Outline(ActualWidth, ActualHeight, inset);
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(points[0], true, true);
            draw.PolyLineTo(points.GetRange(1, points.Count - 1), true, false);
        }
        shape.Freeze();
        Pen pen = null;
        if (inset > 0)
        {
            pen = new Pen(BorderBrush, Edge) { LineJoin = PenLineJoin.Miter };
            if (pen.CanFreeze)
                pen.Freeze();
        }
        context.DrawGeometry(Background, pen, shape);
    }

    // The shape's corners, clockwise from the top left.
    private List<Point> Outline(double width, double height, double inset)
    {
        var (top, bottom) = (inset, height - inset);
        var topLeft = inset + Math.Max(0, -LeanLeft);
        var bottomLeft = inset + Math.Max(0, LeanLeft);
        var topRight = width - inset - Math.Max(0, -LeanRight);
        var bottomRight = width - inset - Math.Max(0, LeanRight);
        var points = new List<Point>();
        void Corner(double cut, Point before, Point after)
        {
            points.Add(before);
            if (cut > 0)
                points.Add(after);
        }
        Corner(Cut.TopLeft, new(topLeft, top + Cut.TopLeft), new(topLeft + Cut.TopLeft, top));
        Corner(Cut.TopRight, new(topRight - Cut.TopRight, top), new(topRight, top + Cut.TopRight));
        Corner(Cut.BottomRight, new(bottomRight, bottom - Cut.BottomRight), new(bottomRight - Cut.BottomRight, bottom));
        Corner(Cut.BottomLeft, new(bottomLeft + Cut.BottomLeft, bottom), new(bottomLeft, bottom - Cut.BottomLeft));
        return points;
    }
}
