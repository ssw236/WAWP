using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace WAWP.Controls;

// A stack that uses the height it's given. Its children sit one under the other at their own
// height, as in a StackPanel, and any height left over is shared between the ones marked Grow
// (or all of them, with GrowAll), so a page fills a tall window instead of ending partway down.
public sealed class GrowStack : Panel
{
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached(
        "Grow", typeof(bool), typeof(GrowStack),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static bool GetGrow(DependencyObject element) => (bool)element.GetValue(GrowProperty);
    public static void SetGrow(DependencyObject element, bool value) => element.SetValue(GrowProperty, value);

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(GrowStack),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool GrowAll { get; set; }

    // The most a line grows by.
    public double Most { get; set; } = double.PositiveInfinity;

    // How many children sit side by side on a line, as wide as one another.
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    private UIElement[][] Lines() => InternalChildren.Cast<UIElement>().Chunk(Math.Max(1, Columns)).ToArray();

    private static double HeightOf(UIElement[] line) => line.Max(c => c.DesiredSize.Height);

    private bool Grows(UIElement[] line) => HeightOf(line) > 0 && (GrowAll || line.Any(GetGrow));

    protected override Size MeasureOverride(Size available)
    {
        var columns = Math.Max(1, Columns);
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(available.Width / columns, double.PositiveInfinity));
        var lines = Lines();
        return lines.Length == 0
            ? new Size()
            : new Size(lines.Max(l => l.Max(c => c.DesiredSize.Width)) * columns, lines.Sum(HeightOf));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var lines = Lines();
        var growing = lines.Count(Grows);
        var extra = growing == 0 ? 0 : Math.Clamp((final.Height - lines.Sum(HeightOf)) / growing, 0, Most);
        var width = final.Width / Math.Max(1, Columns);
        var top = 0.0;
        foreach (var line in lines)
        {
            var height = HeightOf(line) + (Grows(line) ? extra : 0);
            for (var i = 0; i < line.Length; i++)
                line[i].Arrange(new Rect(i * width, top, width, height));
            top += height;
        }
        return final;
    }
}
