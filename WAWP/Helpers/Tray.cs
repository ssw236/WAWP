using System;
using System.Linq;
using System.Windows;
using WAWP.Properties;
using Forms = System.Windows.Forms;

namespace WAWP.Helpers;

// WAWP's icon in the system tray. It keeps WAWP within reach when its window is closed to the
// tray, and shows a Windows notification when agent select starts while you're tabbed out.
public static class Tray
{
    private static Forms.NotifyIcon _icon;
    private static Guid _notifiedMatch;
    private static bool _exiting;

    public static void Start()
    {
        if (_icon is not null)
            return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open WAWP", null, (_, _) => ShowWindow());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        _icon = new Forms.NotifyIcon
        {
            Text = "WAWP",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                ShowWindow();
        };
        _icon.BalloonTipClicked += (_, _) => ShowWindow();
    }

    public static void Stop()
    {
        if (_icon is null)
            return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
    }

    // Windows is shutting down, or you chose Exit: the window really closes.
    public static void MarkExiting() => _exiting = true;

    public static void Exit()
    {
        _exiting = true;
        Application.Current?.Shutdown();
    }

    // Whether WAWP's window is hidden in the tray (or minimized): nobody is looking at it, so
    // only what's needed to notice a match is checked.
    public static bool Hidden =>
        Application.Current?.Dispatcher.Invoke(
            () => Application.Current.MainWindow is not { IsVisible: true } w || w.WindowState == WindowState.Minimized
        ) ?? false;

    public static void StartWindow(Window window, bool minimized)
    {
        if (minimized)
        {
            // Load the lobby and its timer without flashing a taskbar button.
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Minimized;
            window.Loaded += HideOnFirstLoad;
        }
        window.Show();
    }

    private static void HideOnFirstLoad(object sender, RoutedEventArgs e)
    {
        var window = (Window)sender;
        window.Loaded -= HideOnFirstLoad;
        // Let WPF finish attaching the visual tree before hiding the native window.
        // An explicit open while this is queued takes precedence.
        window.Dispatcher.InvokeAsync(() =>
        {
            if (window.ShowActivated || !window.IsVisible) return;
            window.Hide();
            window.WindowState = WindowState.Normal;
            window.ShowActivated = true;
            window.ShowInTaskbar = true;
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    public static void ShowWindow()
    {
        var window = Application.Current?.MainWindow;
        if (window is null)
            return;
        // Opening WAWP from the tray is when an update that's ready takes effect.
        if (!window.IsVisible && Updater.RestartIfReady())
            return;
        window.Loaded -= HideOnFirstLoad;
        window.Opacity = 1;
        window.ShowActivated = true;
        window.ShowInTaskbar = true;
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    // Closing the window hides it to the tray instead, if that's turned on. The first time,
    // a notification says where WAWP went. Returns whether it was hidden.
    public static bool CloseToTray(Window window)
    {
        if (_exiting || _icon is null || !Settings.Default.CloseToTray)
            return false;
        window.Hide();
        if (!Settings.Default.TrayHintShown)
        {
            _icon.ShowBalloonTip(
                5000,
                "WAWP is still running",
                "It's in the system tray: click its icon to open it, or right-click it to exit.",
                Forms.ToolTipIcon.None
            );
            Settings.Default.TrayHintShown = true;
            Settings.Default.Save();
        }
        return true;
    }

    // Once per agent select, when WAWP isn't the window you're looking at.
    public static void NotifyAgentSelect(Guid matchId, string map, string mode)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_icon is null || matchId == Guid.Empty || matchId == _notifiedMatch)
                return;
            _notifiedMatch = matchId;
            if (!Settings.Default.NotifyAgentSelect)
                return;
            var window = Application.Current.MainWindow;
            if (window is { IsVisible: true, IsActive: true } && window.WindowState != WindowState.Minimized)
                return;
            var where = string.Join(" · ", new[] { map, mode }.Where(s => !string.IsNullOrEmpty(s)));
            _icon.ShowBalloonTip(
                5000,
                "Agent select started",
                (where == "" ? "" : where + ". ") + "Click to see who's in your match.",
                Forms.ToolTipIcon.None
            );
        });
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo.ico"));
            if (resource is not null)
                using (resource.Stream)
                    return new System.Drawing.Icon(resource.Stream);
        }
        catch (Exception e)
        {
            Constants.Log?.Warning("Tray icon unreadable: {e}", e.Message);
        }
        return System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)
            ?? System.Drawing.SystemIcons.Application;
    }
}
