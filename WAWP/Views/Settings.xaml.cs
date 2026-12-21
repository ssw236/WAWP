using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WAWP.Helpers;
using WAWP.Properties;
using static WAWP.Helpers.Login;
using static WAWP.Helpers.ValApi;

namespace WAWP.Views;

public partial class Settings : UserControl
{
    private readonly List<CultureInfo> _languageList = new();

    public Settings()
    {
        InitializeComponent();
        SetStartup(null);
        CurrentVersion.Text = $"WAWP {Updater.Current}";
        // The list fills when it's opened; until then the box names the language in use.
        LanguageCombo.Tag = Thread.CurrentThread.CurrentUICulture is { IsNeutralCulture: false, Parent: { Name.Length: > 0 } parent }
            ? parent.NativeName
            : Thread.CurrentThread.CurrentUICulture.NativeName;
    }

    private void ChangeStartup(object sender, RoutedEventArgs e) => SetStartup(StartWithWindows.IsChecked);

    private void SetStartup(bool? enabled)
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Run";
        try
        {
            using var key = enabled == true
                ? Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path)
                : Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: enabled == false);
            var command = $"\"{Environment.ProcessPath}\"";
            if (enabled == true)
                key.SetValue("WAWP", command);
            else if (enabled == false)
                key?.DeleteValue("WAWP", false);
            // An older installation may have registered a different path under the same name.
            StartWithWindows.IsChecked = !string.IsNullOrWhiteSpace(key?.GetValue("WAWP") as string);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException)
        {
            StartWithWindows.IsChecked = enabled == false;
            StartWithWindows.IsEnabled = false;
            StartWithWindows.ToolTip = "Windows blocked access to startup settings.";
            Constants.Log.Warning(ex, "Could not access Windows startup settings");
        }
    }

    // The switches: saved as soon as they change.
    private void SaveSettings(object sender, RoutedEventArgs e) => WAWP.Properties.Settings.Default.Save();

    // Looks for a newer WAWP now and installs it; the line under the version says how it went.
    private async void CheckForUpdate(object sender, RoutedEventArgs e) =>
        await Updater.CheckAsync(asked: true).ConfigureAwait(false);

    private void OpenLink(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(((Button)sender).Tag.ToString()) { UseShellExecute = true });
        e.Handled = true;
    }

    // Touches the page from whichever thread the check finished on.
    private void ShowAuthStatus(string text) => Dispatcher.Invoke(() => AuthStatusBox.Text = text);

    private async Task CheckAuthAsync()
    {
        ShowAuthStatus(Properties.Resources.Refreshing);
        if (!await Checks.CheckLoginAsync().ConfigureAwait(false))
            ShowAuthStatus(Properties.Resources.AuthStatusFail);
        else
            ShowAuthStatus(
                $"{Properties.Resources.AuthStatusAuthAs} {await GetNameServiceGetUsernameAsync(Constants.Ppuuid).ConfigureAwait(false)}"
            );
    }

    private async void Button_Click2Async(object sender, RoutedEventArgs e)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            await CheckAuthAsync();
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private async void Button_Click3Async(object sender, RoutedEventArgs e)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            if (await Checks.CheckLocalAsync())
            {
                await FollowSignedInAccountAsync();
                await CheckAuthAsync();
            }
            else
            {
                ShowAuthStatus(Properties.Resources.NoValGame);
            }
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private async void Button_Click4Async(object sender, RoutedEventArgs e)
    {
        await CheckAndUpdateJsonAsync().ConfigureAwait(false);
    }

    private async void Button_Click5Async(object sender, RoutedEventArgs e)
    {
        await UpdateFilesAsync().ConfigureAwait(false);
    }

    private void ListBox_SelectedAsync(object sender, SelectionChangedEventArgs e)
    {
        var combo = (ComboBox)sender;
        var index = combo.SelectedIndex;
        if (index < 0 || index >= _languageList.Count)
            return;
        Thread.CurrentThread.CurrentCulture = _languageList[index];
        Thread.CurrentThread.CurrentUICulture = _languageList[index];
        Properties.Settings.Default.Language = _languageList[index].TwoLetterISOLanguageName;
        UpdateFilesAsync().ConfigureAwait(false);
        Application.Current.Shutdown();
        System.Windows.Forms.Application.Restart();
    }

    private static Task<IEnumerable<CultureInfo>> GetAvailableCulturesAsync()
    {
        var result = new List<CultureInfo>();
        var rm = new ResourceManager(typeof(Resources));

        var cultures = CultureInfo.GetCultures(CultureTypes.AllCultures);
        foreach (var culture in cultures)
            try
            {
                if (culture.Equals(CultureInfo.InvariantCulture))
                    continue;

                var rs = rm.GetResourceSet(culture, true, false);
                if (rs != null)
                    result.Add(culture);
            }
            catch (CultureNotFoundException) { }

        rm.ReleaseAllResources();
        return Task.FromResult<IEnumerable<CultureInfo>>(result);
    }

    private async void LanguageList_OnDropDownOpenedAsync(object sender, EventArgs e)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        if (LanguageCombo.Items.Count == 0)
            foreach (var language in await GetAvailableCulturesAsync())
            {
                LanguageCombo.Items.Add(language.NativeName);
                _languageList.Add(language);
            }

        Mouse.OverrideCursor = null;
    }
}
