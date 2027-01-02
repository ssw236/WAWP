using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WAWP.Controls;

// A small badge in the shape of WAWP's hood with an icon in it: you, someone you've met before, a
// possible smurf. Its colour and icon say which; hovering it gives the details.
public sealed class Crest : Decorator
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(Crest),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Crest),
        new PropertyMetadata(null, (d, e) => ((Crest)d)._icon.Kind = (string)e.NewValue));

    // Drawn on a 22 by 24 grid: a peak at the top, straight shoulders and a point at the bottom.
    private static readonly Geometry Shape = Parse("M11,0 L22,5.5 V15.5 L11,24 L0,15.5 V5.5 Z");
    private static readonly Geometry Shine = Parse("M11,0 L22,5.5 V10 L11,4.5 L0,10 V5.5 Z");
    private static readonly Brush ShineFill = Frozen("#47FFFFFF");
    private static readonly Brush Ink = Frozen("#0B0618");

    private readonly Icon _icon = new() { Stretch = true, Foreground = Ink };

    public Crest()
    {
        Width = 24;
        Height = 26;
        VerticalAlignment = VerticalAlignment.Center;
        FlowDirection = FlowDirection.LeftToRight;
        Child = _icon;
    }

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    // One of Icon's kinds.
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private static Geometry Parse(string data)
    {
        var shape = Geometry.Parse(data);
        shape.Freeze();
        return shape;
    }

    private static Brush Frozen(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }

    // The icon fills most of the shape, in its middle.
    private const double Share = 0.66;

    protected override Size MeasureOverride(Size available)
    {
        var size = Math.Min(available.Width, 1000) * Share;
        Child.Measure(new Size(size, size));
        return new Size();
    }

    protected override Size ArrangeOverride(Size final)
    {
        var size = final.Width * Share;
        Child.Arrange(new Rect((final.Width - size) / 2, (final.Height - size) / 2, size, size));
        return final;
    }

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
            return;
        context.PushTransform(new ScaleTransform(ActualWidth / 22, ActualHeight / 24));
        context.DrawGeometry(Fill, null, Shape);
        context.DrawGeometry(ShineFill, null, Shine);
        context.Pop();
    }
}
