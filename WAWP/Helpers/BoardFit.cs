using System;
using System.Windows;
using System.Windows.Controls;

namespace WAWP.Helpers;

// Sizes a page laid out in a Viewbox so its text stays readable in a window. The page is laid
// out as wide as the window, so in a window of an ordinary size everything shows at its real
// size and the name column takes up what's spare. Only in a window narrower than Narrowest does
// it shrink as one, and only in one wider than Widest does it grow, so the columns never spread
// too far apart on a big screen. In a ScrollViewer the page scrolls rather than shrinking to fit
// the window's height, and it's laid out to the width beside the scroll bar.
public static class BoardFit
{
    // The least the tables' columns and the players' names need side by side.
    public const double Narrowest = 1280;

    // Wider than this, the page grows rather than spreading its columns further apart.
    public const double Widest = 1500;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled",
        typeof(bool),
        typeof(BoardFit),
        new PropertyMetadata(false, OnEnabledChanged)
    );

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    // How wide to lay the page out for a window this wide.
    public static double LayoutWidth(double available) => Math.Clamp(available, Narrowest, Widest);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Viewbox box || e.NewValue is not true)
            return;
        // The Viewbox is as wide as its parent gives it, less its margin.
        box.Loaded += (_, _) => Fit(box);
        box.SizeChanged += (_, _) => Fit(box);
        if (box.Parent is FrameworkElement parent)
            parent.SizeChanged += (_, _) => Fit(box);
        if (box.Parent is ScrollViewer scroller)
            scroller.ScrollChanged += (_, e) =>
            {
                if (e.ViewportWidthChange != 0)
                    Fit(box);
            };
    }

    private static void Fit(Viewbox box)
    {
        if (box.Child is not FrameworkElement page || box.Parent is not FrameworkElement parent || parent.ActualWidth <= 0)
            return;
        var outer = parent is ScrollViewer { ViewportWidth: > 0 } scroller ? scroller.ViewportWidth : parent.ActualWidth;
        var available = outer - box.Margin.Left - box.Margin.Right;
        var width = LayoutWidth(available);
        if (Math.Abs(page.Width - width) > 0.5)
            page.Width = width;
    }
}
