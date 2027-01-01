using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;

namespace WAWP.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private ObservableObject? _selectedViewModel;

    private bool _monitoring;
    internal void StartMonitoring()
    {
        if (_monitoring) return;
        _monitoring = true;
        Activate(SelectedViewModel);
    }

    partial void OnSelectedViewModelChanged(ObservableObject? value)
    {
        if (_monitoring) Activate(value);
    }

    // Navigation follows the selected model even when no page is being rendered.
    private void Activate(ObservableObject? model)
    {
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        if (model is HomeViewModel home)
        {
            home.GoMatchEvent += () => dispatcher.InvokeAsync(() =>
            {
                if (SelectedViewModel == home) NavigateMatch();
            });
            home.PassiveLoadCheckCommand.Execute(null);
        }
        else if (model is MatchViewModel match)
        {
            match.GoHomeEvent += () => dispatcher.InvokeAsync(() =>
            {
                if (SelectedViewModel == match) NavigateHome();
            });
            match.PassiveLoadCheckCommand.Execute(null);
        }
    }

    partial void OnSelectedViewModelChanging(ObservableObject? oldValue, ObservableObject? newValue)
    {
        if (oldValue is HomeViewModel home) home.Deactivate();
        if (oldValue is MatchViewModel match) match.Deactivate();
    }

    public MainViewModel()
    {
        SelectedViewModel = Ioc.Default.GetRequiredService<HomeViewModel>();
    }

    [RelayCommand]
    public void NavigateHome()
    {
        SelectedViewModel = Ioc.Default.GetRequiredService<HomeViewModel>();
    }

    [RelayCommand]
    public void NavigateSettings()
    {
        SelectedViewModel = Ioc.Default.GetRequiredService<SettingsViewModel>();
    }

    [RelayCommand]
    public void NavigateMatch()
    {
        var match = Ioc.Default.GetRequiredService<MatchViewModel>();
        match.InitialMatch = (SelectedViewModel as HomeViewModel)?.Detected;
        SelectedViewModel = match;
    }
}
