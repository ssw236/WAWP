using System.Windows;
using System.Windows.Controls;
using WAWP.Controls;
using System.Windows.Input;

namespace WAWP.Views;

/// <summary>
///     Interaction logic for Match.xaml
/// </summary>
public partial class Match : UserControl
{
    public Match()
    {
        InitializeComponent();
        DetailLayer.SizeChanged += (_, _) => PositionDetails();
        PreviewMouseDown += (_, _) =>
        {
            if (_owner != null && !_owner.IsMouseOver && !DetailLayer.IsMouseOver)
                CloseDetails();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _owner == null) return;
            CloseDetails();
            e.Handled = true;
        };
    }

    private PlayerControl _owner;

    internal void ShowDetails(PlayerControl row, PlayerDetails details)
    {
        CloseDetails();
        _owner = row;
        row.Unloaded += OwnerUnloaded;
        DetailLayer.Children.Add(details);
        PositionDetails();
    }

    private void OwnerUnloaded(object sender, RoutedEventArgs e) => CloseDetails();

    internal void CloseDetails()
    {
        if (_owner == null) return;
        _owner.Unloaded -= OwnerUnloaded;
        _owner.ReleaseDetails();
        _owner = null;
        DetailLayer.Children.Clear();
    }

    // The overlay shares the board's scale without increasing its measured height.
    private void PositionDetails()
    {
        if (_owner == null || !IsAncestorOf(_owner)) return;
        var panel = (PlayerDetails)DetailLayer.Children[0];
        var row = _owner.TransformToAncestor(this).TransformBounds(new Rect(_owner.RenderSize));
        var top = TransformToDescendant(DetailLayer).Transform(row.TopLeft).Y;
        // As wide as the page, over both teams.
        panel.Width = DetailLayer.ActualWidth;
        // And at least as tall as a row with its gap, so it covers the one under it whole.
        panel.MinHeight = _owner.ActualHeight + _owner.Margin.Bottom;
        panel.Measure(new Size(panel.Width, double.PositiveInfinity));
        Canvas.SetLeft(panel, 0);
        var below = top + _owner.ActualHeight;
        Canvas.SetTop(panel, below + panel.DesiredSize.Height <= DetailLayer.ActualHeight
            ? below : System.Math.Max(0, top - panel.DesiredSize.Height));
    }

}
