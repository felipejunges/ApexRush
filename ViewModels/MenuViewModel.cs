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
        var saved = MenuSettings.Load();
        _selectedTrack = Tracks.FirstOrDefault(t => t.Name == saved.Track) ?? Tracks[0];
        Select(saved);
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

    /// <summary>Selects the options saved when the last session started. Anything unknown or out of range falls back to a valid choice.</summary>
    private void Select(MenuSettings o)
    {
        IsRaceSession = o.Session != SessionType.Practice;
        IsStartFirst = o.StartPosition == StartPosition.First;
        IsStartLast = o.StartPosition == StartPosition.Last;
        IsStartRandom = o.StartPosition == StartPosition.Random;
        IsStartQualify = o.StartPosition == StartPosition.Qualify;
        IsStartMiddle = !(IsStartFirst || IsStartLast || IsStartRandom || IsStartQualify);
        IsEasy = o.Difficulty == Difficulty.Easy;
        IsHard = o.Difficulty == Difficulty.Hard;
        IsMedium = !(IsEasy || IsHard);
        Opponents = Math.Clamp(o.Opponents, 1, 21);
        IsLapsMode = o.Mode != RaceMode.Time;
        Laps = Math.Clamp(o.Laps, 1, 99);
        Minutes = Math.Clamp(o.Minutes, 1, 120);
        IsConsumption1 = o.Consumption == 1;
        IsConsumption2 = o.Consumption == 2;
        IsConsumption4 = !(IsConsumption1 || IsConsumption2);
        IsHardTyre = o.StartCompound == TyreCompound.Hard;
        IsWetTyre = o.StartCompound == TyreCompound.Wet;
        IsSoft = !(IsHardTyre || IsWetTyre);
        IsTrackWet = o.Conditions == TrackConditions.Wet;
        IsTrackRandom = o.Conditions == TrackConditions.Random;
        IsTrackCustom = o.Conditions == TrackConditions.Custom;
        IsTrackGodMode = o.Conditions == TrackConditions.GodMode;
        IsTrackDry = !(IsTrackWet || IsTrackRandom || IsTrackCustom || IsTrackGodMode);
        StartsWet = o.StartsWet;
        WeatherChangeMinutes = Math.Clamp(o.WeatherChangeMinutes, 0, 60);
        StartFuel = Math.Clamp(o.StartFuel, 10, 100);
        IsManual = o.ManualGearbox;
        IsAutomatic = !IsManual;
        IsVscLess = o.Vsc == VscSensitivity.Less;
        IsVscNone = o.Vsc == VscSensitivity.None;
        IsVscNormal = !(IsVscLess || IsVscNone);
        BrakingGuide = o.BrakingGuide;
        IsGhostSession = o.Ghost == GhostSource.Session;
        IsGhostNone = o.Ghost == GhostSource.None;
        IsGhostAllTimes = !(IsGhostSession || IsGhostNone);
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
    [NotifyPropertyChangedFor(nameof(TrackInfo), nameof(FuelHint), nameof(ConsumptionHint), nameof(QualifyingInfo), nameof(RecordInfo))]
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

    // Tyre wear and fuel consumption
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConsumptionHint), nameof(FuelHint))] private bool _isConsumption1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConsumptionHint), nameof(FuelHint))] private bool _isConsumption2;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConsumptionHint), nameof(FuelHint))] private bool _isConsumption4 = true;

    private int Consumption => IsConsumption1 ? 1 : IsConsumption2 ? 2 : RaceSettings.FullConsumption;
    private double ConsumptionRate => (double)Consumption / RaceSettings.FullConsumption;

    public string ConsumptionHint
    {
        get
        {
            var laps = Physics.FullTankRange / ConsumptionRate / SelectedTrack.FuelBurn / SelectedTrack.Build().Length;
            return $"How fast tyres wear and fuel burns, for everyone. A full tank lasts about {laps:0} laps here.";
        }
    }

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
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isWetTyre;

    // Track conditions
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackDry = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackWet;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackRandom;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackCustom;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackGodMode;

    /// <summary>Custom conditions: how it starts, and every how many minutes the rain starts or stops (0 = never).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StartsDry), nameof(ConditionsHint))] private bool _startsWet;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private decimal? _weatherChangeMinutes = 3;

    public bool StartsDry
    {
        get => !StartsWet;
        set => StartsWet = !value;
    }

    private TrackConditions Conditions => IsTrackWet ? TrackConditions.Wet
        : IsTrackRandom ? TrackConditions.Random
        : IsTrackCustom ? TrackConditions.Custom
        : IsTrackGodMode ? TrackConditions.GodMode
        : TrackConditions.Dry;

    public string ConditionsHint
    {
        get
        {
            var (text, wetStart) = Conditions switch
            {
                TrackConditions.Wet => ("It rains all the time.", (bool?)true),
                TrackConditions.Random => ("Dry or wet at the start, and it may change at any time. If your starting tyres do not suit the start, the team changes them.", null),
                TrackConditions.Custom => ((WeatherChangeMinutes ?? 0) == 0 ? "Stays like this for the whole session."
                    : $"The rain {(StartsWet ? "stops" : "starts")} after {WeatherChangeMinutes:0} min, and changes again every {WeatherChangeMinutes:0} min.", StartsWet),
                TrackConditions.GodMode => ("Starts dry. N starts and stops the rain while driving.", false),
                _ => ("No rain.", false)
            };
            var tyres = wetStart == true && !IsWetTyre ? " Your starting tyres are slicks: they stay cold in the wet."
                : wetStart == false && IsWetTyre ? " Your starting tyres are wets: they overheat on a dry track." : "";
            return text + tyres;
        }
    }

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
            var laps = FuelLog.Get(SelectedTrack.Name, t.Length, ConsumptionRate);
            var need = Race.FuelForDistance(t, distance, laps.Count > 0 ? laps.Average() : null, ConsumptionRate) * 100;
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
        var settings = new RaceSettings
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
            StartCompound = IsHardTyre ? TyreCompound.Hard : IsWetTyre ? TyreCompound.Wet : TyreCompound.Soft,
            StartFuel = StartFuel / 100.0,
            Consumption = Consumption,
            Conditions = Conditions,
            StartsWet = StartsWet,
            WeatherChangeMinutes = (int)Math.Clamp(WeatherChangeMinutes ?? 0, 0, 60),
            ManualGearbox = IsManual,
            Vsc = IsVscNone ? VscSensitivity.None : IsVscLess ? VscSensitivity.Less : VscSensitivity.Normal,
            BrakingGuide = BrakingGuide,
            Ghost = IsGhostNone ? GhostSource.None : IsGhostSession ? GhostSource.Session : GhostSource.AllTimes
        };
        new MenuSettings
        {
            Track = settings.Track.Name,
            Session = settings.Session,
            StartPosition = settings.StartPosition,
            Difficulty = settings.Difficulty,
            Opponents = settings.Opponents,
            Mode = settings.Mode,
            Laps = settings.Laps,
            Minutes = settings.Minutes,
            Consumption = settings.Consumption,
            Conditions = settings.Conditions,
            StartsWet = settings.StartsWet,
            WeatherChangeMinutes = settings.WeatherChangeMinutes,
            StartCompound = settings.StartCompound,
            StartFuel = StartFuel,
            ManualGearbox = settings.ManualGearbox,
            Vsc = settings.Vsc,
            BrakingGuide = settings.BrakingGuide,
            Ghost = settings.Ghost
        }.Save();
        _start(settings);
    }
}
