using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CommunityToolkit.Mvvm.DependencyInjection;
using WAWP.ViewModels;

namespace WAWP;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var model = Ioc.Default.GetRequiredService<MainViewModel>();
        DataContext = model;
        model.PropertyChanged += (_, _) => RefreshPage();
        IsVisibleChanged += (_, _) => RefreshPage();
        StateChanged += (_, _) => RefreshPage();
        Loaded += (_, _) =>
        {
            RefreshPage();
            model.StartMonitoring();
        };
        ((App)Application.Current).WindowPlace.Register(this);
        SourceInitialized += (_, _) => DarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    // Keep the model (and detection) alive, but release the WPF controls, bitmaps
    // and animation clocks while hidden. Settings owns unsaved control state.
    private void RefreshPage()
    {
        if (DataContext is not MainViewModel model) return;
        var visible = IsVisible && WindowState != WindowState.Minimized;
        Backdrop.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Page.ViewModel = visible || model.SelectedViewModel is SettingsViewModel
            ? model.SelectedViewModel : null;
    }

    // Closing hides WAWP to the tray when that's turned on in its settings.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (Helpers.Tray.CloseToTray(this))
            e.Cancel = true;
        base.OnClosing(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;

    // The window's title bar in WAWP's own dark colours instead of the white of light mode.
    // Windows 10 (since 20H1) draws it dark; Windows 11 also takes the colour of the page.
    // Older Windows ignore both, and keep the usual title bar.
    private static void DarkTitleBar(IntPtr window)
    {
        try
        {
            var on = 1;
            DwmSetWindowAttribute(window, UseImmersiveDarkMode, ref on, sizeof(int));
            // COLORREF is 0x00BBGGRR: #0B0618.
            var colour = 0x0018060B;
            DwmSetWindowAttribute(window, CaptionColor, ref colour, sizeof(int));
        }
        catch (Exception e)
        {
            Helpers.Constants.Log?.Warning("Dark title bar not available: {Message}", e.Message);
        }
    }
}
