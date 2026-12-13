using ApexRush.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApexRush.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly MenuViewModel _menu;

    [ObservableProperty] private ViewModelBase _currentPage;

    public MainWindowViewModel()
    {
        _menu = new MenuViewModel(StartRace, manual => CurrentPage = new ControlsViewModel(manual, () => CurrentPage = _menu));
        _currentPage = _menu;
    }

    private void StartRace(RaceSettings settings)
    {
        // "Qualify" start: run qualifying first, then the race with the qualifying order as the grid.
        if (settings is { Session: SessionType.Race, StartPosition: StartPosition.Qualify, Field: null })
        {
            var quali = settings with { Session = SessionType.Qualifying };
            CurrentPage = new RaceViewModel(quali, () => CurrentPage = _menu, () => StartRace(settings),
                grid => StartRace(settings with { Field = grid }));
            return;
        }

        CurrentPage = new RaceViewModel(settings, () => CurrentPage = _menu, () => StartRace(settings));
    }
}
