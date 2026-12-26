using System;
using ApexRush.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApexRush.ViewModels;

/// <summary>One line of the custom weather list in the menu: from this minute on, this weather.</summary>
public partial class WeatherChangeViewModel(WeatherChange change, Action<WeatherChangeViewModel> remove) : ViewModelBase
{
    /// <summary>Minutes from the start of the session (null while the box is empty).</summary>
    [ObservableProperty] private decimal? _minute = (decimal)change.Minute;

    /// <summary>Index in <see cref="MenuViewModel.WeatherNames"/>, the order of <see cref="WeatherStage"/>.</summary>
    [ObservableProperty] private int _stageIndex = (int)change.Stage;

    /// <summary>The line as a change; null while it has no time.</summary>
    public WeatherChange? Change => Minute is { } m ? new WeatherChange((double)m, (WeatherStage)Math.Max(0, StageIndex)) : null;

    [RelayCommand]
    private void Remove() => remove(this);
}
