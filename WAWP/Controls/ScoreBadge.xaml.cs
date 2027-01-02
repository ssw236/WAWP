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
            Crown.Width = Crown.Height = value ? 42 : 25;
            Points.FontSize = value ? 34 : 17;
            Points.Width = value ? 62 : 38;
            Points.Margin = new Thickness(value ? 7 : 5, 0, 0, 0);
        }
    }
}
