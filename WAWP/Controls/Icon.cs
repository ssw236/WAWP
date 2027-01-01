using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WAWP.Controls;

// The few icons WAWP shows, drawn here instead of coming from an icon font package. Drawn on a
// 24 by 24 grid in the text colour, as big as the font (or, with Stretch, as big as the space).
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(string),
        typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender)
    );

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon),
        new FrameworkPropertyMetadata(
            Brushes.White,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender
        )
    );

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(Icon),
        new FrameworkPropertyMetadata(
            SystemFonts.MessageFontSize,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure
        )
    );

    public static readonly DependencyProperty StretchProperty = DependencyProperty.Register(
        nameof(Stretch),
        typeof(bool),
        typeof(Icon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure)
    );

    public static readonly DependencyProperty SpinProperty = DependencyProperty.Register(
        nameof(Spin),
        typeof(bool),
        typeof(Icon),
        new PropertyMetadata(false, (d, _) => ((Icon)d).UpdateSpin())
    );

    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    // Fill the space given instead of being as big as the font.
    public bool Stretch
    {
        get => (bool)GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    // Turn round and round, for "loading".
    public bool Spin
    {
        get => (bool)GetValue(SpinProperty);
        set => SetValue(SpinProperty, value);
    }

    // Each icon: lines drawn with a round pen, then shapes filled in.
    private sealed record Drawing(Geometry Lines, Geometry Filled);

    private static readonly Dictionary<string, Drawing> Drawings = new()
    {
        ["ArrowLeft"] = Make("M19,12 H5 M11,6 L5,12 L11,18"),
        ["ChevronDown"] = Make("M6,9 L12,15 L18,9"),
        ["Xmark"] = Make("M6,6 L18,18 M18,6 L6,18"),
        ["Pause"] = Make(null, "M6.5,4.5 H10.5 V19.5 H6.5 Z M13.5,4.5 H17.5 V19.5 H13.5 Z"),
        ["Rotate"] = Make("M19.5,12 A7.5,7.5 0 1 1 16.9,6.3 L19.5,8.6 M19.5,3.8 V8.6 H14.7"),
        ["Gear"] = Make(GearOutline() + " M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 Z"),
        ["CircleNotch"] = Make("M12,3.5 A8.5,8.5 0 1 1 3.5,12"),
        ["CircleArrowUp"] = Make(
            "M20.5,12 A8.5,8.5 0 1 1 3.5,12 A8.5,8.5 0 1 1 20.5,12 Z M12,16.5 V8 M8.5,11.3 L12,7.8 L15.5,11.3"
        ),
        ["ClockRotateLeft"] = Make("M4,12 A8,8 0 1 0 6.4,6.3 L4,8.6 M4,3.8 V8.6 H8.8 M12,7.8 V12 L15,14"),
        ["HourglassHalf"] = Make(
            "M6.5,3.5 H17.5 M6.5,20.5 H17.5 M8,3.5 C8,8.5 12,9.5 12,12 C12,14.5 8,15.5 8,20.5 M16,3.5 C16,8.5 12,9.5 12,12 C12,14.5 16,15.5 16,20.5",
            "M9,20.5 C9.5,17.8 12,16.5 12,16.5 C12,16.5 14.5,17.8 15,20.5 Z"
        ),
        ["ShieldHalved"] = Make(
            "M12,3 L19.5,6 V11.5 C19.5,16 16.5,19.5 12,21 C7.5,19.5 4.5,16 4.5,11.5 V6 Z",
            "M12,3 L4.5,6 V11.5 C4.5,16 7.5,19.5 12,21 Z"
        ),
        ["Bomb"] = Make(
            "M14.8,9.2 L17.6,6.4 M19.8,2.6 V4.2 M21.4,4.2 H19.8 M21,3 L19.9,4.1",
            "M17,14.5 A6.5,6.5 0 1 1 4,14.5 A6.5,6.5 0 1 1 17,14.5 Z"
        ),
        // A sight: a ring with four ticks and a dot, for modes without sides.
        ["Crosshairs"] = Make(
            "M18.5,12 A6.5,6.5 0 1 1 5.5,12 A6.5,6.5 0 1 1 18.5,12 Z M12,2 V7.5 M12,16.5 V22 M2,12 H7.5 M16.5,12 H22",
            "M13.4,12 A1.4,1.4 0 1 1 10.6,12 A1.4,1.4 0 1 1 13.4,12 Z"
        ),
        ["UserSecret"] = Make(
            "M3,9.5 H21 M10.8,14 H13.2 M10.6,14 A2.1,2.1 0 1 1 6.4,14 A2.1,2.1 0 1 1 10.6,14 Z M17.6,14 A2.1,2.1 0 1 1 13.4,14 A2.1,2.1 0 1 1 17.6,14 Z M5,21 C5,19 6.3,17.8 8,17.6 M19,21 C19,19 17.7,17.8 16,17.6",
            "M6.3,8.6 L8.2,3.6 L12,4.6 L15.8,3.6 L17.7,8.6 Z"
        )
    };

    public static IEnumerable<string> Kinds => Drawings.Keys;

    private static Drawing Make(string lines, string filled = null)
    {
        Geometry Parse(string data)
        {
            if (data is null)
                return null;
            var geometry = Geometry.Parse(data);
            geometry.Freeze();
            return geometry;
        }
        return new Drawing(Parse(lines), Parse(filled));
    }

    // A cog with eight teeth around the middle of the grid.
    private static string GearOutline()
    {
        const int teeth = 8;
        var text = new StringBuilder();
        for (var i = 0; i < teeth * 4; i++)
        {
            // Each tooth: up the side, across the top, down the side, across the gap.
            var radius = (i % 4) is 1 or 2 ? 9.6 : 7.2;
            var angle = (i - 0.5) * Math.PI * 2 / (teeth * 4);
            var x = 12 + radius * Math.Cos(angle);
            var y = 12 + radius * Math.Sin(angle);
            text.Append(i == 0 ? "M" : " L")
                .Append(x.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(',')
                .Append(y.ToString("0.##", CultureInfo.InvariantCulture));
        }
        return text.Append(" Z").ToString();
    }

    protected override Size MeasureOverride(Size available)
    {
        if (Stretch && !double.IsInfinity(available.Width) && !double.IsInfinity(available.Height))
            return new Size(Math.Min(available.Width, available.Height), Math.Min(available.Width, available.Height));
        return new Size(FontSize, FontSize);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (Kind is null || !Drawings.TryGetValue(Kind, out var drawing))
            return;
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
            return;
        var scale = size / 24;
        context.PushTransform(
            new MatrixTransform(scale, 0, 0, scale, (ActualWidth - size) / 2, (ActualHeight - size) / 2)
        );
        if (drawing.Filled is not null)
            context.DrawGeometry(Foreground, null, drawing.Filled);
        if (drawing.Lines is not null)
            context.DrawGeometry(
                null,
                new Pen(Foreground, 2.3)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                },
                drawing.Lines
            );
        context.Pop();
    }

    private void UpdateSpin()
    {
        if (RenderTransform is RotateTransform old && !old.IsFrozen)
            old.BeginAnimation(RotateTransform.AngleProperty, null);
        if (!Spin)
        {
            RenderTransform = Transform.Identity;
            return;
        }
        var turn = new RotateTransform();
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = turn;
        turn.BeginAnimation(
            RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever }
        );
    }
}
