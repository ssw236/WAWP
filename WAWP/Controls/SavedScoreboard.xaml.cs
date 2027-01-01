using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WAWP.Helpers;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using WAWP.Objects;

namespace WAWP.Controls;

public partial class SavedScoreboard : UserControl
{
    public SavedScoreboard() => InitializeComponent();

    internal static void Open(object sender)
    {
        if (sender is not Button { DataContext: RecentMatch row } || row.Leaderboard() is not { } game) return;
        var owner = Application.Current.MainWindow;
        var window = new Window
        {
            Owner = owner, Title = $"WAWP · {game.Map} · {game.Score}",
            Width = System.Math.Min(1280, owner.ActualWidth),
            Height = System.Math.Min(740, owner.ActualHeight),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Background = (System.Windows.Media.Brush)owner.FindResource("Bg"),
            Content = new SavedScoreboard()
        };
        window.DataContext = new { SelectedGame = game, CloseGameCommand = new RelayCommand(window.Close) };
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        window.ShowDialog();
    }

    private void OpenProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SavedPlayer { Tracker: { } profile } }) return;
        try
        {
            Process.Start(new ProcessStartInfo(profile.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show("Windows couldn't open your browser.", "WAWP");
        }
    }
}
