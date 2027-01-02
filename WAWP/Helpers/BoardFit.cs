using System;
using System.Windows;
using System.Windows.Controls;

namespace WAWP.Helpers;

// Sizes a page laid out in a Viewbox so it fills its window and its text stays readable. The
// page's shape follows the window's: in a tall window it's laid out narrower, so everything on
// it shows larger, and in a wide one it's laid out wider, so it isn't shrunk to fit the height.
// The height still left over goes to the page, whose GrowStack shares it between the players.
public static class BoardFit
{
    // The least the players' names and figures need side by side.
    public const double Narrowest = 1280;

    // Wider than this, the parts of a row are too far apart.
    public const double Widest = 1500;

    // A page shorter than this is sized as if it were this tall, so pages keep one size.
    private const double Shortest = 690;

    // The most a page is stretched by: taller, its rows would look empty.
    private const double MostExtra = 240;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled",
        typeof(bool),
        typeof(BoardFit),
        new PropertyMetadata(false, OnEnabledChanged)
    );

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    // How wide to lay a page out, and at least how tall, for the space it has. Natural is how
    // tall its contents are by themselves.
    public static Size Layout(Size space, double natural)
    {
        var content = Math.Max(natural, Shortest);
        var width = Math.Clamp(content * space.Width / space.Height, Narrowest, Widest);
        var tall = space.Height * width / space.Width - 1;
        return new Size(width, Math.Clamp(tall, 0, content + MostExtra));
    }

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Viewbox box || e.NewValue is not true)
            return;
        // The contents' own height changes as a page loads or moves on to the match.
        void Changed(object sender, EventArgs args) => Fit(box);
        box.Loaded += (_, _) =>
        {
            Fit(box);
            box.LayoutUpdated -= Changed;
            box.LayoutUpdated += Changed;
        };
        box.Unloaded += (_, _) => box.LayoutUpdated -= Changed;
        box.SizeChanged += (_, _) => Fit(box);
        if (box.Parent is FrameworkElement parent)
            parent.SizeChanged += (_, _) => Fit(box);
    }

    private static void Fit(Viewbox box)
    {
        if (!box.IsVisible && box.IsLoaded
            || box.Child is not Panel { Children: [FrameworkElement contents, ..] } page
            || box.Parent is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } parent)
            return;
        var across = Math.Min(parent.ActualWidth - box.Margin.Left - box.Margin.Right, box.MaxWidth);
        var down = parent.ActualHeight - box.Margin.Top - box.Margin.Bottom;
        if (across <= 0 || down <= 0)
            return;
        var layout = Layout(new Size(across, down), contents.DesiredSize.Height);
        if (Math.Abs(page.Width - layout.Width) > 0.5)
            page.Width = layout.Width;
        if (Math.Abs(page.MinHeight - layout.Height) > 0.5)
            page.MinHeight = layout.Height;
    }
}
