using System.Windows;
using System.Windows.Media;

namespace WAWP.Controls;

// The side you start on as an emblem, in facets like WAWP's hood: a blade for attacking, a
// shield for defending, and a sight for modes without sides. Drawn in shades of one colour.
public sealed class SideEmblem : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(SideEmblem),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(
        nameof(Colour), typeof(Color), typeof(SideEmblem),
        new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.AffectsRender));

    // StartInfo's Kind: "Attacking", "Defending", "Solo" or "None".
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Color Colour { get => (Color)GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    private static readonly Color Ink = Color.FromRgb(0x0B, 0x06, 0x18);

    // Each facet, on a 100 by 120 grid, and its shade: above 0 mixes in white, below 0 ink.
    private static (string Shape, double Shade)[] Facets(string kind) => kind switch
    {
        "Attacking" => new[]
        {
            // The blade, over two chevrons pushing forward.
            ("M50,0 L24,58 L50,46 Z", 0.35), ("M50,0 L76,58 L50,46 Z", -0.18),
            ("M50,54 L8,76 L8,92 L50,72 Z", 0.0), ("M50,54 L92,76 L92,92 L50,72 Z", -0.38),
            ("M50,80 L20,96 L20,110 L50,96 Z", -0.3), ("M50,80 L80,96 L80,110 L50,96 Z", -0.58)
        },
        "Defending" => new[]
        {
            ("M50,0 L6,18 L6,62 L24,56 L24,31 L50,20 Z", 0.35), ("M50,0 L94,18 L94,62 L76,56 L76,31 L50,20 Z", 0.0),
            ("M6,62 L50,118 L50,92 L24,56 Z", -0.18), ("M94,62 L50,118 L50,92 L76,56 Z", -0.45),
            ("M50,28 L32,36 L32,53 L50,79 Z", -0.3), ("M50,28 L68,36 L68,53 L50,79 Z", -0.58)
        },
        _ => new[]
        {
            // Four blades pointing in at a diamond.
            ("M50,46 L38,10 L50,16 Z", 0.35), ("M50,46 L62,10 L50,16 Z", -0.18),
            ("M50,74 L38,110 L50,104 Z", -0.3), ("M50,74 L62,110 L50,104 Z", -0.58),
            ("M36,60 L0,48 L6,60 Z", 0.35), ("M36,60 L0,72 L6,60 Z", -0.3),
            ("M64,60 L100,48 L94,60 Z", -0.18), ("M64,60 L100,72 L94,60 Z", -0.58),
            ("M50,52 L42,60 L50,68 Z", 0.35), ("M50,52 L58,60 L50,68 Z", -0.3)
        }
    };

    protected override void OnRender(DrawingContext context)
    {
        if (Kind is null || ActualWidth <= 0 || ActualHeight <= 0)
            return;
        var scale = System.Math.Min(ActualWidth / 100, ActualHeight / 120);
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            (ActualWidth - 100 * scale) / 2, (ActualHeight - 120 * scale) / 2));
        foreach (var (shape, shade) in Facets(Kind))
        {
            var to = shade > 0 ? Colors.White : Ink;
            var by = (float)System.Math.Abs(shade);
            var brush = new SolidColorBrush(Color.FromRgb(Mix(Colour.R, to.R, by), Mix(Colour.G, to.G, by), Mix(Colour.B, to.B, by)));
            brush.Freeze();
            context.DrawGeometry(brush, null, Geometry.Parse(shape));
        }
        context.Pop();
    }

    private static byte Mix(byte from, byte to, float by) => (byte)(from + (to - from) * by);
}
