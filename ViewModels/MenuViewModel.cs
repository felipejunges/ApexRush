using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        PlayerName = RaceSettings.CleanPlayerName(o.PlayerName);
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
        IsInterTyre = o.StartCompound == TyreCompound.Intermediate;
        IsSoft = !(IsHardTyre || IsWetTyre || IsInterTyre);
        RainChance = Math.Clamp(o.RainChance, 0, 100);
        IsTrackCustom = o.Conditions == TrackConditions.Custom;
        IsTrackGodMode = o.Conditions == TrackConditions.GodMode;
        IsTrackRain = !(IsTrackCustom || IsTrackGodMode);
        StartWeatherIndex = Math.Clamp((int)o.StartWeather, 0, WeatherNames.Count - 1);
        WeatherChanges.Clear();
        foreach (var c in (o.WeatherChanges ?? []).Where(c => c != null && Enum.IsDefined(c.Stage)).OrderBy(c => c.Minute))
            AddWeatherChange(c with { Minute = Math.Clamp(c.Minute, 0, MaxWeatherMinute) });
        StartFuel = Math.Clamp(o.StartFuel, 10, 100);
        BothDryTyres = o.BothDryTyres;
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
    [NotifyPropertyChangedFor(nameof(TrackInfo), nameof(FuelHint), nameof(ConsumptionHint), nameof(QualifyingInfo), nameof(RecordInfo), nameof(ConditionsHint))]
    private TrackDefinition _selectedTrack;

    // Driver
    [ObservableProperty] private string? _playerName = RaceSettings.DefaultPlayerName;

    // Session
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsPractice), nameof(StartButtonText), nameof(HasGhostOption), nameof(ConditionsHint))]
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

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StartButtonText), nameof(HasGhostOption), nameof(ConditionsHint))]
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

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelHint), nameof(IsTimeMode), nameof(ConditionsHint))]
    private bool _isLapsMode = true;

    public bool IsTimeMode
    {
        get => !IsLapsMode;
        set => IsLapsMode = !value;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelHint), nameof(ConditionsHint))]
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
            return $"How fast tyres wear and fuel burns, for everyone. A full tank ({Physics.TankLiters:0} L) lasts about {laps:0} laps here.";
        }
    }

    /// <summary>Rule: both dry compounds must be used in a race without rain (<see cref="RaceSettings.BothDryTyres"/>).</summary>
    [ObservableProperty] private bool _bothDryTyres;

    public static string BothDryTyresHint { get; } =
        $"For everyone, computer drivers too: this takes at least one pit stop. Not done by the flag: +{Physics.TyreRulePenaltyTime:0} s. " +
        "The rule is dropped as soon as it rains during the race, and in a race of a single lap.";

    // Virtual safety car: how easily it comes out
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscNormal = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscLess;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VscHint))] private bool _isVscNone;

    public string VscHint => IsVscNone ? "Neither the VSC nor the safety car comes out: only yellow sectors, limited to 130 km/h."
        : $"VSC when a sector has been yellow for {(IsVscLess ? Physics.VscLessYellowTime : Physics.VscYellowTime):0} s. Safety car when a car loses a wheel.";

    [ObservableProperty] private bool _isAutomatic = true;
    [ObservableProperty] private bool _isManual;

    [ObservableProperty] private bool _isSoft = true;
    [ObservableProperty] private bool _isHardTyre;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isInterTyre;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isWetTyre;

    // Track conditions
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackRain = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackCustom;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private bool _isTrackGodMode;

    /// <summary>Percent of the time that it rains.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint), nameof(RainChanceText))] private double _rainChance;

    public string RainChanceText => $"{RainChance:0}%";

    // Custom conditions: the weather at the start, and the list of changes
    public static IReadOnlyList<string> WeatherNames { get; } = ["Sunny", "Cloudy", "Light rain", "Rain", "Thunderstorm"]; // as WeatherStage
    private const double MaxWeatherMinute = 180;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConditionsHint))] private int _startWeatherIndex;

    public ObservableCollection<WeatherChangeViewModel> WeatherChanges { get; } = [];

    /// <summary>A new line in the list: a few minutes after the last one, one stage worse (or better after a thunderstorm).</summary>
    [RelayCommand]
    private void AddWeather()
    {
        var last = SortedWeatherChanges().LastOrDefault() ?? new WeatherChange(0, StartWeather);
        AddWeatherChange(new WeatherChange(Math.Min(MaxWeatherMinute, last.Minute + 3),
            last.Stage == WeatherStage.Thunderstorm ? WeatherStage.Rain : last.Stage + 1));
    }

    private void AddWeatherChange(WeatherChange change)
    {
        WeatherChanges.Add(new WeatherChangeViewModel(change, line =>
        {
            WeatherChanges.Remove(line);
            OnPropertyChanged(nameof(ConditionsHint));
        }));
        OnPropertyChanged(nameof(ConditionsHint));
    }

    private List<WeatherChange> SortedWeatherChanges() => WeatherChanges.Select(l => l.Change).OfType<WeatherChange>().OrderBy(c => c.Minute).ToList();

    private WeatherStage StartWeather => (WeatherStage)Math.Max(0, StartWeatherIndex);

    private TyreCompound StartCompound => IsHardTyre ? TyreCompound.Hard
        : IsInterTyre ? TyreCompound.Intermediate
        : IsWetTyre ? TyreCompound.Wet
        : TyreCompound.Soft;

    private TrackConditions Conditions => IsTrackCustom ? TrackConditions.Custom
        : IsTrackGodMode ? TrackConditions.GodMode
        : TrackConditions.RainChance;

    /// <summary>How long a race over laps takes: the changes of the weather are set in minutes.</summary>
    private string RaceTimeText => IsRaceSession && IsLapsMode
        ? $" The race takes about {Math.Max(1, (double)(Laps ?? 1) * SelectedTrack.Build().Length / SelectedTrack.RaceSpeed / 60):0} min."
        : "";

    public string ConditionsHint
    {
        get
        {
            var (text, start) = Conditions switch
            {
                TrackConditions.RainChance when RainChance > 0 => ((RainChance >= 100 ? "It rains all the time, from light rain to a thunderstorm."
                    : $"It rains about {RainChanceText} of the time, drawn by lot: it may be dry or wet at the start and change at any time.")
                    + " Your crew has the forecast. If your starting tyres do not suit the start, the team changes them.", (WeatherStage?)null),
                TrackConditions.Custom => (WeatherChanges.Count == 0 ? "Stays like this for the whole session."
                    : "Minutes count from the start of the session, in any order." + (IsRaceSession && IsStartQualify ? " Qualifying and the race both follow the list." : "") + RaceTimeText,
                    StartWeather),
                TrackConditions.GodMode => ("Starts sunny. 9 makes the weather better and 0 makes it worse while driving.", WeatherStage.Sunny),
                _ => ("Sunny all the time.", WeatherStage.Sunny)
            };
            var tyres = (start, StartCompound) switch
            {
                (null, _) => "",
                ( <= WeatherStage.Cloudy, TyreCompound.Wet or TyreCompound.Intermediate) => " Your starting tyres are for the rain: they overheat on a dry track.",
                (WeatherStage.LightRain, TyreCompound.Wet) => " Your starting tyres are wets: intermediates are faster in light rain.",
                (WeatherStage.LightRain, TyreCompound.Soft or TyreCompound.Hard) => " Your starting tyres are slicks: intermediates are faster in light rain.",
                ( >= WeatherStage.Rain, TyreCompound.Intermediate) => " Your starting tyres are intermediates: wets are faster in this much rain.",
                ( >= WeatherStage.Rain, not TyreCompound.Wet) => " Your starting tyres are slicks: they stay cold in the wet.",
                _ => ""
            };
            return text + tyres;
        }
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FuelText), nameof(FuelHint))]
    private double _startFuel = 100; // percent of a full tank

    public string OpponentsText => $"{(int)Opponents} opponents";
    public string FuelText => $"{StartFuel / 100 * Physics.TankLiters:0} L";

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
            return $"Estimated fuel for the race: ~{need / 100 * Physics.TankLiters:0} L, {source}  ({verdict}). Less fuel = lighter car.";
        }
    }

    [RelayCommand]
    private void ShowControls() => _showControls(IsManual);

    [RelayCommand]
    private void StartRace()
    {
        var difficulty = IsEasy ? Difficulty.Easy : IsHard ? Difficulty.Hard : Difficulty.Medium;
        PlayerName = RaceSettings.CleanPlayerName(PlayerName); // show what is really used
        var settings = new RaceSettings
        {
            PlayerName = PlayerName,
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
            StartCompound = StartCompound,
            StartFuel = StartFuel / 100.0,
            Consumption = Consumption,
            Conditions = Conditions,
            RainChance = (int)Math.Round(RainChance),
            StartWeather = StartWeather,
            WeatherChanges = SortedWeatherChanges(),
            BothDryTyres = BothDryTyres,
            ManualGearbox = IsManual,
            Vsc = IsVscNone ? VscSensitivity.None : IsVscLess ? VscSensitivity.Less : VscSensitivity.Normal,
            BrakingGuide = BrakingGuide,
            Ghost = IsGhostNone ? GhostSource.None : IsGhostSession ? GhostSource.Session : GhostSource.AllTimes
        };
        new MenuSettings
        {
            Track = settings.Track.Name,
            PlayerName = settings.PlayerName,
            Session = settings.Session,
            StartPosition = settings.StartPosition,
            Difficulty = settings.Difficulty,
            Opponents = settings.Opponents,
            Mode = settings.Mode,
            Laps = settings.Laps,
            Minutes = settings.Minutes,
            Consumption = settings.Consumption,
            Conditions = settings.Conditions,
            RainChance = settings.RainChance,
            StartWeather = settings.StartWeather,
            WeatherChanges = settings.WeatherChanges,
            StartCompound = settings.StartCompound,
            StartFuel = StartFuel,
            BothDryTyres = settings.BothDryTyres,
            ManualGearbox = settings.ManualGearbox,
            Vsc = settings.Vsc,
            BrakingGuide = settings.BrakingGuide,
            Ghost = settings.Ghost
        }.Save();
        _start(settings);
    }
}
