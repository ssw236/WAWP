using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;

namespace WAWP.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private ObservableObject? _selectedViewModel;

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
