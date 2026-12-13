using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApexRush.ViewModels;

/// <summary>The CONTROLS screen: a keyboard drawing showing what every key does.</summary>
public partial class ControlsViewModel : ViewModelBase
{
    private readonly Action _back;

    public ControlsViewModel(bool manualGearbox, Action back)
    {
        _isManual = manualGearbox;
        _back = back;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsAuto))]
    private bool _isManual;

    public bool IsAuto
    {
        get => !IsManual;
        set => IsManual = !value;
    }

    [RelayCommand]
    private void Back() => _back();
}
