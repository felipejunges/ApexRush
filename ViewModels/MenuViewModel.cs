using System;
using System.Collections.Generic;
using ApexRush.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApexRush.ViewModels;

public partial class MenuViewModel : ViewModelBase
{
    private readonly Action<RaceSettings> _start;
    private readonly Action<bool> _showControls;

    public MenuViewModel(Action<RaceSettings> start, Action<bool> showControls)
    {
        _start = start;
        _showControls = showControls;
        _selectedTrack = Tracks[0];
        LapRecords.Changed += track =>
        {
            if (track == SelectedTrack.Name) OnPropertyChanged(nameof(RecordInfo));
        };
        Audio.CarAudio.MutedChanged += () => OnPropertyChanged(nameof(CarSound)); // M while driving
    }

    /// <summary>Car sounds on or off; the same switch as M while driving, and remembered between runs.</summary>
    public bool CarSound
    {
        get => !Audio.CarAudio.Muted;
        set => Audio.CarAudio.Muted = !value;
    }

    public IReadOnlyList<TrackDefinition> Tracks => TrackLibrary.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackInfo), nameof(FuelHint), nameof(QualifyingInfo), nameof(RecordInfo))]
    private TrackDefinition _selectedTrack;

    // Session
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsPractice), nameof(StartButtonText))]
    private bool _isRaceSession = true;

    public bool IsPractice
    {
        get => !IsRaceSession;
        set => IsRaceSession = !value;
    }

    public string StartButtonText => !IsRaceSession ? "START PRACTICE" : IsStartQualify ? "START QUALIFYING" : "START RACE";

    /// <summary>Corner braking guide on at the start of the session (H toggles it while driving).</summary>
    [ObservableProperty] private bool _brakingGuide = true;

    // Start position
    [ObservableProperty] private bool _isStartFirst;
    [ObservableProperty] private bool _isStartMiddle = true;
    [ObservableProperty] private bool _isStartLast;
    [ObservableProperty] private bool _isStartRandom;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StartButtonText))]
    private bool _isStartQualify;

    public string QualifyingInfo
    {
        get
        {
            var t = SelectedTrack.Build();
            return $"Qualifying takes {Race.QualifyingMinutes(t)} minutes before the race. Everyone starts in the pits; " +
                   "only your best clean lap counts. The qualifying order is the starting grid.";
        }
    }

    [ObservableProperty] private bool _isEasy;
    [ObservableProperty] private bool _isMedium = true;
    [ObservableProperty] private bool _isHard;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OpponentsText))]
    private double _opponents = 7;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelHint), nameof(IsTimeMode))]
    private bool _isLapsMode = true;

    public bool IsTimeMode
    {
        get => !IsLapsMode;
        set => IsLapsMode = !value;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelHint))]
    private decimal? _laps = 5;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelHint))]
    private decimal? _minutes = 5;

    [ObservableProperty] private bool _isAutomatic = true;
    [ObservableProperty] private bool _isManual;

    [ObservableProperty] private bool _isSoft = true;
    [ObservableProperty] private bool _isHardTyre;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelText), nameof(FuelHint))]
    private double _startFuel = 100;

    public string OpponentsText => $"{(int)Opponents} opponents";
    public string FuelText => $"{(int)StartFuel}%";

    /// <summary>The player's fastest lap on the selected track, with how it was set.</summary>
    public string RecordInfo => LapRecords.Get(SelectedTrack.Name) is { } r
        ? $"Your record: {MathUtil.FormatTime(r.Time)}  ·  {r.Date:yyyy-MM-dd}  ·  {r.Session}, {r.Compound.ToLowerInvariant()} tyres, {r.Gearbox.ToLowerInvariant()} gearbox"
        : "Your record: no lap yet";

    public string TrackInfo
    {
        get
        {
            var t = SelectedTrack.Build();
            return $"{t.Length / 1000:0.00} km  ·  {t.CornerCount} corners  ·  width {t.Width:0} m";
        }
    }

    public string FuelHint
    {
        get
        {
            var t = SelectedTrack.Build();
            var distance = IsLapsMode ? (double)(Laps ?? 1) * t.Length : (double)(Minutes ?? 1) * 60 * 48 + t.Length;
            var need = distance / Physics.FullTankRange * 0.85 * 100;
            var verdict = need <= StartFuel ? "enough to go non-stop" : need > 100 ? "a pit stop will be needed" : "not enough - pit or add fuel";
            return $"Estimated fuel for the race: ~{need:0}%  ({verdict}). Less fuel = lighter car.";
        }
    }

    [RelayCommand]
    private void ShowControls() => _showControls(IsManual);

    [RelayCommand]
    private void StartRace()
    {
        var difficulty = IsEasy ? Difficulty.Easy : IsHard ? Difficulty.Hard : Difficulty.Medium;
        _start(new RaceSettings
        {
            Session = IsRaceSession ? SessionType.Race : SessionType.Practice,
            StartPosition = IsStartFirst ? StartPosition.First
                : IsStartLast ? StartPosition.Last
                : IsStartRandom ? StartPosition.Random
                : IsStartQualify ? StartPosition.Qualify
                : StartPosition.Middle,
            Track = SelectedTrack,
            Difficulty = difficulty,
            Opponents = (int)Opponents,
            Mode = IsLapsMode ? RaceMode.Laps : RaceMode.Time,
            Laps = (int)Math.Clamp(Laps ?? 5, 1, 99),
            Minutes = (int)Math.Clamp(Minutes ?? 5, 1, 120),
            StartCompound = IsHardTyre ? TyreCompound.Hard : TyreCompound.Soft,
            StartFuel = StartFuel / 100.0,
            ManualGearbox = IsManual,
            BrakingGuide = BrakingGuide
        });
    }
}
