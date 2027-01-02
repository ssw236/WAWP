using System.Windows;
using System.Windows.Controls;

namespace WAWP.Controls;

public partial class ScoreBadge : UserControl
{
    public ScoreBadge() => InitializeComponent();

    private bool _large;

    // Bigger, for a player's own panel rather than a table's column.
    public bool Large
    {
        get => _large;
        set
        {
            _large = value;
            Crown.Width = Crown.Height = value ? 34 : 25;
            Points.FontSize = value ? 27 : 17;
            Points.Width = value ? 50 : 38;
            Points.Margin = new Thickness(value ? 6 : 5, 0, 0, 0);
        }
    }
}
