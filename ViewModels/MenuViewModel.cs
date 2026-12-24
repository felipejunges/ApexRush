using System;
using System.Collections.Generic;
using System.Linq;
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
        FuelLog.Changed += track =>
        {
            if (track == SelectedTrack.Name) OnPropertyChanged(nameof(FuelHint));
        };
        RadioSettings.Changed += () => // + / - or B while driving
        {
            foreach (var name in new[] { nameof(IsRadioOff), nameof(IsRadioNecessary), nameof(IsRadioNormal), nameof(IsRadioEverything), nameof(RadioVoice) })
                OnPropertyChanged(name);
        };
        Audio.CarAudio.MutedChanged += () => OnPropertyChanged(nameof(CarSound)); // M while driving
    }

    /// <summary>Car sounds on or off; the same switch as M while driving, and remembered between runs.</summary>
    public bool CarSound
    {
        get => !Audio.CarAudio.Muted;
        set => Audio.CarAudio.Muted = !value;
    }

    // Team radio: how much the engineer talks, and whether the messages are spoken. Remembered between runs.
    public bool IsRadioOff { get => RadioSettings.Level == RadioLevel.Off; set => SetRadio(RadioLevel.Off, value); }
    public bool IsRadioNecessary { get => RadioSettings.Level == RadioLevel.Necessary; set => SetRadio(RadioLevel.Necessary, value); }
    public bool IsRadioNormal { get => RadioSettings.Level == RadioLevel.Normal; set => SetRadio(RadioLevel.Normal, value); }
    public bool IsRadioEverything { get => RadioSettings.Level == RadioLevel.Everything; set => SetRadio(RadioLevel.Everything, value); }

    private static void SetRadio(RadioLevel level, bool selected)
    {
        if (selected) RadioSettings.Level = level;
    }

    public bool RadioVoice
    {
        get => RadioSettings.Voice;
        set => RadioSettings.Voice = value;
    }

    /// <summary>The project version (Version in ApexRush.csproj), shown next to the title.</summary>
    public static string VersionText { get; } = $"v{typeof(MenuViewModel).Assembly.GetName().Version?.ToString(3)}";

    public string RadioHint => Audio.RadioVoice.Available
        ? "+ and - change how much the engineer talks while driving."
        : "+ and - change how much the engineer talks while driving. No voice found on this computer (Flite or eSpeak NG): the radio is text only.";

    public IReadOnlyList<TrackDefinition> Tracks => TrackLibrary.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackInfo), nameof(FuelHint), nameof(QualifyingInfo), nameof(RecordInfo))]
    private TrackDefinition _selectedTrack;

    // Session
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsPractice), nameof(StartButtonText), nameof(HasGhostOption))]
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

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StartButtonText), nameof(HasGhostOption))]
    private bool _isStartQualify;

    // Ghost in practice / qualifying (V changes it while driving)
    [ObservableProperty] private bool _isGhostAllTimes = true;
    [ObservableProperty] private bool _isGhostSession;
    [ObservableProperty] private bool _isGhostNone;

    public bool HasGhostOption => !IsRaceSession || IsStartQualify;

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

    // Virtual safety car: how easily it comes out
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscNormal = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscLess;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscNone;

    public string VscHint => IsVscNone ? "Never comes out. Drive past stopped cars with care."
        : IsVscLess ? $"Only when a car is stopped on track for {Physics.VscLessStopTime:0} s, or {Physics.VscLessSpinningCars} cars spin at once."
        : $"When a car is stopped on track for {Physics.VscStopTime:0.#} s, or {Physics.VscSpinningCars} cars spin at once.";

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
            var distance = IsLapsMode ? (double)(Laps ?? 1) * t.Length : (double)(Minutes ?? 1) * 60 * SelectedTrack.RaceSpeed + t.Length;
            // From the player's own clean laps here when there are any, like the estimate during the race.
            var laps = FuelLog.Get(SelectedTrack.Name, t.Length);
            var need = Race.FuelForDistance(t, distance, laps.Count > 0 ? laps.Average() : null) * 100;
            var source = laps.Count == 0 ? "typical for this track" : laps.Count == 1 ? "from your last clean lap" : $"from your last {laps.Count} clean laps";
            var verdict = need <= StartFuel ? "enough to go non-stop" : need > 100 ? "a pit stop will be needed" : "not enough - pit or add fuel";
            return $"Estimated fuel for the race: ~{need:0}%, {source}  ({verdict}). Less fuel = lighter car.";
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
            Vsc = IsVscNone ? VscSensitivity.None : IsVscLess ? VscSensitivity.Less : VscSensitivity.Normal,
            BrakingGuide = BrakingGuide,
            Ghost = IsGhostNone ? GhostSource.None : IsGhostSession ? GhostSource.Session : GhostSource.AllTimes
        });
    }
}
