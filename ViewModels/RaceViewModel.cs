using System;
using System.Collections.Generic;
using ApexRush.Models;

namespace ApexRush.ViewModels;

public class RaceViewModel : ViewModelBase
{
    private readonly Action _exit;
    private readonly Action _restart;
    private readonly Action<IReadOnlyList<DriverEntry>>? _startRaceFromGrid;

    /// <param name="startRaceFromGrid">For qualifying: starts the race with the qualifying order as the grid.</param>
    public RaceViewModel(RaceSettings settings, Action exit, Action restart, Action<IReadOnlyList<DriverEntry>>? startRaceFromGrid = null)
    {
        Settings = settings;
        Race = new Race(settings);
        _exit = exit;
        _restart = restart;
        _startRaceFromGrid = startRaceFromGrid;
    }

    /// <summary>After qualifying: go on to the race (or back to the menu if there is no race to go to).</summary>
    public void Continue()
    {
        if (_startRaceFromGrid != null) _startRaceFromGrid(Race.QualifyingGrid);
        else _exit();
    }

    public RaceSettings Settings { get; }
    public Race Race { get; }

    public void Exit() => _exit();
    public void Restart() => _restart();
}
