using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace ApexRush.Models;

public enum RaceMode
{
    Laps,
    Time
}

public enum RaceState
{
    Countdown,
    Running,
    Finished
}

public enum SessionType
{
    Race,

    /// <summary>Free practice: no time limit; cars come and go from the pits.</summary>
    Practice,

    /// <summary>Timed session before the race: the best lap sets the grid.</summary>
    Qualifying
}

public enum StartPosition
{
    First,
    Middle,
    Last,
    Random,
    Qualify
}

/// <summary>How easily the virtual safety car comes out.</summary>
public enum VscSensitivity
{
    Normal,

    /// <summary>Only when a sector stays yellow for longer.</summary>
    Less,

    /// <summary>Never, and no safety car either: only yellow sectors.</summary>
    None
}

/// <summary>A driver of the field: kept between qualifying and the race (same name, colour and personality).</summary>
public sealed record DriverEntry(string Name, Color Color, bool IsPlayer, int Seed);

public sealed record RaceSettings
{
    public SessionType Session { get; init; } = SessionType.Race;
    public StartPosition StartPosition { get; init; } = StartPosition.Middle;

    /// <summary>The field in grid order (from qualifying). Null: drivers are generated.</summary>
    public IReadOnlyList<DriverEntry>? Field { get; init; }

    public required TrackDefinition Track { get; init; }
    public Difficulty Difficulty { get; init; } = Difficulty.Medium;
    public int Opponents { get; init; } = 7;

    public const string DefaultPlayerName = "Player";
    public const int MaxPlayerNameLength = 12;

    /// <summary>The player's driver name, as chosen in the menu.</summary>
    public string PlayerName { get; init; } = DefaultPlayerName;

    /// <summary>A name that can be shown: no extra spaces, not too long, and the default when nothing was typed.</summary>
    public static string CleanPlayerName(string? name)
    {
        var clean = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > MaxPlayerNameLength) clean = clean[..MaxPlayerNameLength].TrimEnd();
        return clean.Length == 0 ? DefaultPlayerName : clean;
    }

    public RaceMode Mode { get; init; } = RaceMode.Laps;
    public int Laps { get; init; } = 5;
    public int Minutes { get; init; } = 5;
    public TyreCompound StartCompound { get; init; } = TyreCompound.Soft;
    public double StartFuel { get; init; } = 1.0;

    /// <summary>Rule: everyone must race at least a lap on soft and a lap on hard tyres. Dropped once it rains (<see cref="Race.TyreRuleActive"/>).</summary>
    public bool BothDryTyres { get; init; }
    public bool ManualGearbox { get; init; }
    public VscSensitivity Vsc { get; init; } = VscSensitivity.Normal;

    /// <summary>How fast the tyres wear and the fuel burns: 1x, 2x or 4x. 4x is the full rate of the constants in <see cref="Physics"/>.</summary>
    public int Consumption { get; init; } = FullConsumption;

    public const int FullConsumption = 4;

    /// <summary>Share of the full wear and fuel rate (4x = 1).</summary>
    public double ConsumptionRate => (double)Consumption / FullConsumption;

    public TrackConditions Conditions { get; init; } = TrackConditions.RainChance;

    /// <summary>Percent of the time that it rains, on average (0 = never, 100 = always); see <see cref="TrackConditions.RainChance"/>.</summary>
    public int RainChance { get; init; }

    /// <summary>Custom conditions: the weather at the start.</summary>
    public WeatherStage StartWeather { get; init; }

    /// <summary>Custom conditions: when the weather changes, and to what (in any order).</summary>
    public IReadOnlyList<WeatherChange> WeatherChanges { get; init; } = [];

    /// <summary>Show the corner braking guide (braking zone on the track, target speed badge). H toggles it in the race.</summary>
    public bool BrakingGuide { get; init; } = true;

    /// <summary>The ghost in practice / qualifying. A race starts without one. V changes it while driving.</summary>
    public GhostSource Ghost { get; init; } = GhostSource.AllTimes;
}

public readonly record struct RaceMessage(string Text, Color Color, double Until);

public sealed class Race
{
    public const double FixedStep = 1.0 / 120;
    /// <summary>Maximum gap to the car ahead at the detection line for DRS to be allowed.</summary>
    public const double DrsGapSeconds = 1.5;

    private static readonly string[] DriverNames =
    [
        "Vega", "Okafor", "Lindqvist", "Moreau", "Tanaka", "Ferreira", "Kowal", "Brandt", "Haddad", "Novak", "Reyes",
        "Castillo", "Ivers", "Mbeki", "Sato", "Romano", "Kaur", "Dubois", "Nakamura", "Silva", "Petrov", "Larsen", "Oduya",
        "Quinn", "Abara"
    ];

    private static readonly Color[] Colors =
    [
        Color.FromRgb(40, 110, 230), Color.FromRgb(30, 180, 90), Color.FromRgb(240, 140, 20), Color.FromRgb(160, 60, 220),
        Color.FromRgb(20, 200, 210), Color.FromRgb(230, 60, 150), Color.FromRgb(250, 250, 250), Color.FromRgb(120, 80, 40),
        Color.FromRgb(40, 40, 50), Color.FromRgb(150, 200, 40), Color.FromRgb(90, 140, 200), Color.FromRgb(200, 170, 120),
        Color.FromRgb(255, 215, 0), Color.FromRgb(0, 120, 110), Color.FromRgb(255, 120, 90), Color.FromRgb(110, 40, 140),
        Color.FromRgb(140, 150, 160), Color.FromRgb(20, 60, 140), Color.FromRgb(200, 255, 140), Color.FromRgb(120, 20, 40),
        Color.FromRgb(255, 170, 210)
    ];

    private readonly Random _rnd = new();
    private double _accumulator;
    private readonly double _startHold;
    private int _finishCounter;
    private bool _timeExpired;
    private readonly List<RaceMessage> _messages = new();

    public Race(RaceSettings settings)
    {
        Settings = settings;
        Track = settings.Track.Build();
        _startHold = 0.3 + _rnd.NextDouble() * 1.0;
        Weather = new Weather(settings, settings.Session switch
        {
            SessionType.Qualifying => SessionLength,
            SessionType.Practice => 600,
            _ => settings.Mode == RaceMode.Time ? settings.Minutes * 60 : settings.Laps * Track.Length / settings.Track.RaceSpeed
        }, _rnd);
        _lastWeather = Weather.Stage;

        // The field in grid order: from qualifying, or generated and ordered by the chosen start position.
        var field = settings.Field?.ToList() ?? OrderGrid(GenerateField(settings), settings.StartPosition);
        for (var g = 0; g < field.Count; g++)
        {
            var e = field[g];
            Car car;
            if (e.IsPlayer)
            {
                car = new Car(e.Name, e.Color, true)
                {
                    Compound = StartTyres(settings),
                    Fuel = Math.Clamp(settings.StartFuel, 0.05, 1),
                    ManualGearbox = settings.ManualGearbox
                };
                car.NextCompound = SuggestTyres(car);
                Player = car;
            }
            else
            {
                car = new Car(e.Name, e.Color, false)
                {
                    Ai = new AiDriver(settings.Difficulty, e.Seed),
                    Compound = RainTyres ?? (_rnd.NextDouble() < 0.7 ? TyreCompound.Soft : TyreCompound.Hard)
                };
            }

            car.Entry = e;
            car.ConsumptionRate = settings.ConsumptionRate;
            car.Number = g + 1;
            Cars.Add(car);
            if (IsOpenSession)
            {
                PlaceInGarage(car, g);
            }
            else
            {
                var (s, lateral) = GridSlot(g);
                car.PlaceAt(Track, s, lateral, s);
            }
        }

        if (IsOpenSession)
        {
            // No start lights: the session is live and cars leave the garage when they want.
            State = RaceState.Running;
            Message(Settings.Session == SessionType.Practice
                    ? "FREE PRACTICE - press UP to leave the garage. ESC to finish."
                    : $"QUALIFYING - {SessionLength / 60:0} min. Set your best lap! Press UP to leave the garage. To skip it: ESC, then E.",
                Color.FromRgb(255, 220, 80), 6);
        }
        else
        {
            foreach (var c in Cars.Where(c => !c.IsPlayer))
                c.Fuel = Math.Clamp(EstimateRemainingDistance(c) / FullTankRange * 1.06 + 0.02, 0.1, 1);
        }

        SafetyCar = new SafetyCar(Track);
        RoadCars = Cars.Append(SafetyCar.Car).ToList();
        _sectorDanger = new double[Track.SectorCount];
        _sectorClear = Enumerable.Repeat(double.PositiveInfinity, Track.SectorCount).ToArray();
        Standings = Cars.ToList();
        Ghost = new GhostRecorder(Track) { Source = IsOpenSession ? settings.Ghost : GhostSource.None };
        Radio = new TeamRadio(this);
        Player.FuelLapHistory.AddRange(FuelLog.Get(Track.Definition.Name, Track.Length, settings.ConsumptionRate));
    }

    /// <summary>Distance (m) a full tank lasts at average consumption in this session.</summary>
    public double FullTankRange => Physics.FullTankRange / Settings.ConsumptionRate;

    /// <summary>Grid slot <paramref name="g"/> (0 = pole): lap distance behind the line and lateral offset.</summary>
    private (double S, double Lateral) GridSlot(int g) =>
        (-(14 + g * 8.5), (g % 2 == 0 ? -1 : 1) * Math.Min(3.5, Track.HalfWidth - 2.5));

    private List<DriverEntry> GenerateField(RaceSettings settings)
    {
        // No computer driver with the player's name.
        var names = DriverNames.Where(n => !n.Equals(settings.PlayerName, StringComparison.OrdinalIgnoreCase)).OrderBy(_ => _rnd.Next()).ToList();
        var field = new List<DriverEntry> { new(settings.PlayerName, Color.FromRgb(230, 30, 30), true, 0) };
        for (var i = 0; i < settings.Opponents; i++)
            field.Add(new DriverEntry(names[i % names.Count], Colors[i % Colors.Length], false, _rnd.Next()));
        return field;
    }

    /// <summary>Puts the player at the chosen grid slot; the computer drivers keep their (random) order.</summary>
    private List<DriverEntry> OrderGrid(List<DriverEntry> field, StartPosition start)
    {
        var player = field.First(e => e.IsPlayer);
        var others = field.Where(e => !e.IsPlayer).ToList();
        var slot = start switch
        {
            StartPosition.First => 0,
            StartPosition.Last => others.Count,
            StartPosition.Random => _rnd.Next(others.Count + 1),
            _ => (others.Count + 1) / 2
        };
        others.Insert(slot, player);
        return others;
    }

    // ------------------------------------------------------------------ practice / qualifying

    public bool IsOpenSession => Settings.Session != SessionType.Race;

    /// <summary>Rough lap time (s) used to size qualifying and the AI's runs.</summary>
    public static double EstimatedLapTime(Track track) => track.Length / 55;

    /// <summary>Qualifying length: room for about eight laps (two runs each), at least 5 minutes.</summary>
    public static int QualifyingMinutes(Track track) => Math.Max(5, (int)Math.Ceiling(EstimatedLapTime(track) * 8 / 60));

    /// <summary>Session length in seconds (infinite for practice).</summary>
    public double SessionLength => Settings.Session switch
    {
        SessionType.Qualifying => QualifyingMinutes(Track) * 60,
        _ => double.PositiveInfinity
    };

    private bool _sessionOver;

    private void PlaceInGarage(Car car, int slot)
    {
        var s = Track.PitBoxS(slot);
        car.PlaceAt(Track, s, Track.PitBoxLateral, s);
        car.PitBox = slot % Track.PitBoxCount;
        car.Pit = PitPhase.Garage;
        car.LapValid = false;
        if (car.Ai == null) return;
        car.Compound = RainTyres ?? TyreCompound.Soft;
        // Go out at random moments; in qualifying spread over the first half of the session.
        car.GarageUntil = Settings.Session == SessionType.Qualifying
            ? 3 + _rnd.NextDouble() * SessionLength * 0.45
            : 3 + _rnd.NextDouble() * 90;
    }

    /// <summary>Leaves the garage for a run. Computer drivers get fresh tyres, fuel for the run and a lap plan.</summary>
    private void LeaveGarage(Car car)
    {
        if (car.IsPlayer) _limiterOffSaid = false;
        car.Pit = PitPhase.ToExit;
        car.Speed = 2;
        car.LapValid = false;
        car.RunCrossings = 0;
        car.TyreTemp = Physics.TyreColdTemp;
        if (car.Ai == null)
        {
            Message("Out lap - your first flying lap starts at the line", Color.FromRgb(255, 220, 80), 3);
            return;
        }

        var quali = Settings.Session == SessionType.Qualifying;
        car.RunPlannedLaps = quali ? 1 + _rnd.Next(3) : 2 + _rnd.Next(5); // flying laps
        car.FitNewTyres(RainTyres ?? (quali || _rnd.NextDouble() < 0.6 ? TyreCompound.Soft : TyreCompound.Hard));
        // Fuel for the out lap, the flying laps and the in lap, plus a margin (a bit more in practice).
        var runFuel = (car.RunPlannedLaps + 2.5) * Track.Length / FullTankRange * 0.95 + 0.02;
        car.Fuel = Math.Min(1, quali ? runFuel : runFuel * (1.1 + _rnd.NextDouble() * 0.2));
    }

    private void UpdateSession()
    {
        if (Settings.Session != SessionType.Qualifying) return;
        // The player is out: the others finish the session, as after skipping it, for the grid.
        if (Player.Disqualified && Time - PlayerFinishedAt >= ResultsDelay && !Cars.All(c => c.Finished)) Skipping = true;
        if (!_sessionOver && Time >= SessionLength)
        {
            _sessionOver = true;
            FlagOut = true;
            Message("CHEQUERED FLAG - complete your lap", Color.FromRgb(255, 255, 255), 5);
        }

        // After the flag, whoever is in the pits (including cars coming in on an in-lap) is done.
        if (_sessionOver)
            foreach (var c in Cars)
                if (!c.Finished && c.InPitLane) FinishSessionCar(c);
    }

    private void OnSessionLap(Car car)
    {
        if (Limits.SkippedCheckpoint(car)) Disqualify(car);
        if (car.Disqualified) return;
        car.LapsCompleted++;
        if (car.InPitLane) car.StintStartLap++; // finished in the pit lane: not a lap of this stint, nor of the next one
        var lapTime = Time - car.LapStartTime;
        if (Limits.Cutting(car) && car is { LapValid: true, InPitLane: false }) // across the line: neither this lap nor the next one counts
        {
            car.LapValid = false;
            if (car.IsPlayer) Message("CORNER CUT - lap deleted", Color.FromRgb(255, 80, 80), 4);
        }

        car.LapCut = false;
        if (car.LapValid && !car.InPitLane)
        {
            car.LastLap = lapTime;
            var best = double.IsNaN(car.BestLap) || lapTime < car.BestLap;
            if (best) car.BestLap = lapTime;
            if (car.IsPlayer)
            {
                UpdateStandings();
                Message($"Lap {MathUtil.FormatTime(lapTime)}{(best ? $"  (personal best - P{PositionOf(car)})" : "")}",
                    best ? Color.FromRgb(120, 255, 120) : Color.FromRgb(255, 255, 255));
                CheckTrackRecord(car, lapTime);
            }
        }
        else if (car.IsPlayer && !car.InPitLane && !_sessionOver)
        {
            Message("Flying lap started", Color.FromRgb(255, 220, 80), 2);
        }

        car.LapStartTime = Time;
        car.LapValid = !car.InPitLane;
        if (!car.InPitLane) car.RunCrossings++;

        if (_sessionOver && !car.Finished) FinishSessionCar(car);
        else if (car.Ai != null && !car.Finished && !car.InPitLane && car.RunCrossings >= car.RunPlannedLaps + 1)
            car.PitRequested = true; // run done: in-lap
    }

    /// <summary>The player skipped the rest of qualifying: the other drivers finish it at full computing speed.</summary>
    public bool Skipping { get; private set; }

    /// <summary>The player can still skip to the end of qualifying.</summary>
    public bool CanSkip => Settings.Session == SessionType.Qualifying && !Skipping && !Player.Finished;

    /// <summary>
    /// Qualifying: the player is done. The best lap so far stands, a lap in progress is given up and the car goes back to
    /// the garage; <see cref="Update"/> then runs the rest of the session for the others as fast as it can.
    /// </summary>
    public void SkipToEnd()
    {
        if (!CanSkip) return;
        Paused = false;
        Skipping = true;
        PlaceInGarage(Player, Cars.IndexOf(Player));
        Player.Stranded = false;
        Player.TowRequested = false;
        Player.PitRequested = false;
        Player.BlueFlagFor = null;
    }

    /// <summary>Simulates for about <paramref name="budgetMs"/> ms of real time, until everyone is done and the results can be shown.</summary>
    private void FastForward(double budgetMs)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Skipping && clock.Elapsed.TotalMilliseconds < budgetMs)
        {
            Step(FixedStep);
            // Nobody watches the cool-down laps: straight to the garage.
            foreach (var c in Cars)
                if (c.Finished && !c.InPitLane) PlaceInGarage(c, Cars.IndexOf(c));
            if (Time > SessionLength + SkipOvertime) // somebody is stuck for good
                foreach (var c in Cars.Where(c => !c.Finished))
                    FinishSessionCar(c);
            if (!Cars.All(c => c.Finished) || Time - PlayerFinishedAt < ResultsDelay) continue;
            UpdateStandings();
            _messages.Clear(); // all about the time that was skipped
            Skipping = false;
        }
    }

    /// <summary>Skipping qualifying waits at most this long (s of session time) after the flag for the last laps.</summary>
    private const double SkipOvertime = 240;

    /// <summary>The results come up this long (s) after the player finished.</summary>
    public const double ResultsDelay = 2.5;

    private void FinishSessionCar(Car car)
    {
        car.Finished = true;
        car.FinishTime = Time;
        car.FinishOrder = ++_finishCounter;
        car.PitRequested = false;
        car.DrsAllowed = false;
        car.LapValid = false;
        if (!car.InPitLane) car.GhostTimer = 1e9;
        if (!car.IsPlayer) return;
        PlayerFinishedAt = Time;
        if (!car.InPitLane) car.Ai = new AiDriver(Difficulty.Easy, 1);
        UpdateStandings();
        Message(double.IsNaN(car.BestLap) ? "Session over - no lap time set" : $"Session over - you qualified P{PositionOf(car)}",
            Color.FromRgb(255, 255, 255), 6);
    }

    /// <summary>
    /// Out of the session, whichever it is, for skipping a checkpoint (<see cref="TrackLimits.SkippedCheckpoint"/>): last in the
    /// classification, lap times deleted. The car goes on as a ghost, like one that has finished. After qualifying it starts from the back.
    /// </summary>
    public void Disqualify(Car car)
    {
        if (car.Finished) return;
        car.Disqualified = car.Finished = true;
        car.FinishTime = Time;
        car.FinishOrder = ++_finishCounter;
        car.FinishLaps = Math.Max(0, car.LapsCompleted);
        car.BestLap = double.NaN;
        car.LapValid = false;
        car.PitRequested = car.DriveThroughPlanned = car.DrsAllowed = car.Stranded = car.TowRequested = false;
        car.DriveThroughs = 0;
        car.BlueFlagFor = null;
        if (!car.InPitLane) car.GhostTimer = 1e9;
        if (!car.IsPlayer) return;
        PlayerFinishedAt = Time;
        if (!car.InPitLane || !IsOpenSession) car.Ai = new AiDriver(Difficulty.Easy, 1);
        UpdateStandings();
        Message("DISQUALIFIED - you skipped a checkpoint", Color.FromRgb(255, 70, 70), 6);
    }

    /// <summary>Qualifying order (best lap first, no time at the back), to use as the race grid.</summary>
    public IReadOnlyList<DriverEntry> QualifyingGrid => Standings.Select(c => c.Entry!).ToList();

    public RaceSettings Settings { get; }

    /// <summary>The player's lap being recorded, and the ghost it is compared with.</summary>
    public GhostRecorder Ghost { get; }

    /// <summary>The player's race engineer.</summary>
    public TeamRadio Radio { get; }

    public Track Track { get; }
    public List<Car> Cars { get; } = new();
    public Car Player { get; } = null!;
    public RaceState State { get; private set; } = RaceState.Countdown;
    public double CountdownTime { get; private set; }
    public double Time { get; private set; }
    public bool FlagOut { get; private set; }
    public List<Car> Standings { get; private set; }
    public bool Paused { get; set; }
    public double PlayerFinishedAt { get; private set; } = double.NaN;

    /// <summary>Level crossing: another car will reach the junction at about the same time as the player.</summary>
    public bool PlayerCrossingWarning { get; private set; }

    /// <summary>Seconds until the player reaches the level crossing (NaN when not approaching it).</summary>
    public double PlayerCrossingEta { get; private set; } = double.NaN;

    /// <summary>
    /// Level crossing etiquette for the AI: the car that would reach the junction later gives way (plans to stop short of it)
    /// when its passage would overlap another car's; a car stuck in the junction blocks everyone. Returns a speed cap.
    /// </summary>
    public double CrossingSpeedLimit(Car car, double decel, bool careless = false)
    {
        var t = Track;
        if (!t.HasLevelCrossing || car.InPitLane || car.GhostTimer > 0) return double.PositiveInfinity;
        var zone = t.CrossingZoneHalf;
        var d1 = t.WrapS(t.CrossingS1 - car.TrackS + zone);
        var d2 = t.WrapS(t.CrossingS2 - car.TrackS + zone);
        // Distance to the junction centre (negative: already inside it) and the other section's junction point.
        var (dc, other) = d1 < d2 ? (d1 - zone, t.CrossingS2) : (d2 - zone, t.CrossingS1);
        var toEntry = dc - zone;
        if (toEntry < 0.5 || toEntry > 250) return double.PositiveInfinity; // committed, or still far away

        var v = Math.Max(car.Speed, 8);
        var myEnter = toEntry / v;
        var myExit = (dc + zone) / v;
        foreach (var o in RoadCars)
        {
            if (o == car || o.InPitLane || o.GhostTimer > 0 || o.Finished && o.Speed < 1) continue;
            var since = t.SignedDelta(o.TrackS, other); // < 0: still to come, > 0: past the centre
            if (since > zone || since < -350) continue;
            // A driver who did not look only reacts to a car standing still in the junction.
            if (careless && o != SafetyCar.Car && !(Math.Abs(since) <= zone && o.Speed < 5)) continue;
            var vo = Math.Max(o.Speed, 0.5);
            var oEnter = Math.Max(0, (-since - zone) / vo);
            var oExit = (zone - since) / vo;
            var overlap = myEnter < oExit + 0.5 && oEnter < myExit + 0.5;
            if (!overlap) continue;
            // The car that gets there first has the right of way (ties: lower number).
            var iYield = oEnter < myEnter - 0.05 || Math.Abs(oEnter - myEnter) <= 0.05 && o.Number < car.Number;
            if (!iYield) continue;
            return Math.Sqrt(2 * decel * Math.Max(0, toEntry - 3)); // be able to stop before the junction
        }
        return double.PositiveInfinity;
    }

    private void UpdateCrossingWarning()
    {
        PlayerCrossingWarning = false;
        PlayerCrossingEta = double.NaN;
        var t = Track;
        var p = Player;
        if (!t.HasLevelCrossing || p.InPitLane || p.Finished || State != RaceState.Running) return;

        // Which junction point is the player heading for, and the other section's point.
        var d1 = t.WrapS(t.CrossingS1 - p.TrackS);
        var d2 = t.WrapS(t.CrossingS2 - p.TrackS);
        var (dp, other) = d1 < d2 ? (d1, t.CrossingS2) : (d2, t.CrossingS1);
        if (dp > 220) return;
        var etaP = dp / Math.Max(p.Speed, 5);
        PlayerCrossingEta = etaP;

        foreach (var o in RoadCars)
        {
            if (o == p || o.InPitLane || o.GhostTimer > 0) continue;
            var since = t.SignedDelta(o.TrackS, other); // < 0: still to arrive, 0..12: inside the junction
            double etaO;
            if (since >= -0.5 && since < 12) etaO = 0;
            else if (since < 0 && -since < 300) etaO = -since / Math.Max(o.Speed, 5);
            else continue;
            if (Math.Abs(etaP - etaO) < 1.0 && etaP < 3.5)
            {
                PlayerCrossingWarning = true;
                return;
            }
        }
    }

    /// <summary>Corner speed hint for the player (updated every step).</summary>
    public CornerAdvice PlayerAdvice { get; private set; }

    /// <summary>Number of red start lights currently lit (0-5); -1 after the start.</summary>
    public int Lights => State != RaceState.Countdown ? -1 : Math.Min(5, (int)(CountdownTime / 0.8));

    /// <summary>Race time of the green light.</summary>
    public double GreenAt { get; private set; }

    public double TimeRemaining => Settings.Session switch
    {
        SessionType.Qualifying => Math.Max(0, SessionLength - Time),
        SessionType.Practice => double.NaN,
        _ => Settings.Mode == RaceMode.Time ? Math.Max(0, Settings.Minutes * 60 - Time) : double.NaN
    };

    public IEnumerable<RaceMessage> Messages => _messages.Where(m => m.Until > Time + CountdownTime);

    // Player input
    public bool InputLeft, InputRight, InputThrottle, InputBrake, InputDrs;

    public void TogglePitRequest()
    {
        if (Player.Pit == PitPhase.Service)
        {
            RequestPitRelease();
            return;
        }

        if (Player.Finished || Player.InPitLane) return;
        Player.PitRequested = !Player.PitRequested;
        Message(Player.PitRequested
            ? $"Pit stop requested - crew ready in {Player.CrewReadyIn:0}s. Take the pit entry on the {Track.PitSideText} before the line"
            : "Pit stop cancelled", Color.FromRgb(255, 220, 80));
    }

    public void ShiftUp()
    {
        if (!Paused) Player.ShiftUp();
    }

    public void ShiftDown()
    {
        if (!Paused && !Player.ShiftDown() && Player.ManualGearbox && !Player.AutoShifting && Player.Gear > 1)
            Message("Too fast to change down - over-rev!", Color.FromRgb(255, 80, 80), 1.2);
    }

    // ------------------------------------------------------------------ weather

    public Weather Weather { get; }

    /// <summary>Track wetness at which intermediates become faster than slicks, and wet tyres faster than intermediates.</summary>
    public const double InterWetness = 0.4, FullWetWetness = 0.75;

    /// <summary>New tyres are chosen for the wetness this long from now (s), which the crew knows from the forecast: about the time to pit and get them warm.</summary>
    private const double TyreOutlook = 90;

    /// <summary>The tyres to fit now for the rain; null: slicks.</summary>
    public TyreCompound? RainTyres => Weather.WetnessIn(TyreOutlook) switch
    {
        > FullWetWetness => TyreCompound.Wet,
        > InterWetness => TyreCompound.Intermediate,
        _ => null
    };

    /// <summary>These are the tyres to fit now (either slick on a dry track).</summary>
    public bool SuitsWeather(TyreCompound c) => RainTyres is { } rain ? c == rain : Physics.IsSlick(c);

    /// <summary>
    /// The car is on the wrong tyres for the weather, enough to be worth a stop: others will be better soon, and the track is
    /// already close to where they take over. <paramref name="patience"/>: how much longer than usual this driver waits for the
    /// track to change (wetness).
    /// </summary>
    public bool WrongTyres(Car car, double patience = 0)
    {
        if (SuitsWeather(car.Compound)) return false;
        var wet = Weather.Wetness;
        if (Weather.WetnessIn(TyreOutlook) > TooWetFor(car.Compound)) return wet > TooWetFor(car.Compound) - 0.1 + patience;
        return wet < TooDryFor(car.Compound) - 0.05 - patience;
    }

    private static double TooWetFor(TyreCompound c) => c switch
    {
        TyreCompound.Wet => double.PositiveInfinity,
        TyreCompound.Intermediate => FullWetWetness,
        _ => InterWetness
    };

    private static double TooDryFor(TyreCompound c) => c switch
    {
        TyreCompound.Wet => FullWetWetness,
        TyreCompound.Intermediate => InterWetness,
        _ => double.NegativeInfinity
    };

    /// <summary>The tyres the player starts on. When the weather is drawn by lot the choice was made blind: the team fits what the start needs.</summary>
    private TyreCompound StartTyres(RaceSettings settings) =>
        settings.Conditions != TrackConditions.RainChance || settings.RainChance <= 0 || SuitsWeather(settings.StartCompound) ? settings.StartCompound
        : RainTyres ?? TyreCompound.Soft;

    private bool _rained; // at any time in this session

    /// <summary>Both dry compounds must be used in this race: chosen in the menu, no rain so far, and more than one lap.</summary>
    public bool TyreRuleActive =>
        Settings.BothDryTyres && !IsOpenSession && !_rained && !Weather.Raining && (Settings.Mode == RaceMode.Time || Settings.Laps > 1);

    private bool RacedOn(Car car, TyreCompound c) =>
        (c == TyreCompound.Soft ? car.SoftDistance : car.HardDistance) >= Physics.TyreRuleLap * Track.Length;

    /// <summary>The dry compound the car must still fit to meet the rule; null: none (or it is on it now, see <see cref="TyreRuleMet"/>).</summary>
    public TyreCompound? TyreRuleNeeds(Car car)
    {
        if (!TyreRuleActive) return null;
        if (car.Compound != TyreCompound.Hard && !RacedOn(car, TyreCompound.Hard)) return TyreCompound.Hard;
        if (car.Compound != TyreCompound.Soft && !RacedOn(car, TyreCompound.Soft)) return TyreCompound.Soft;
        return null;
    }

    /// <summary>A lap done on both dry compounds.</summary>
    public bool TyreRuleMet(Car car) => RacedOn(car, TyreCompound.Soft) && RacedOn(car, TyreCompound.Hard);

    /// <summary>The car must stop at the next pit entry for the rule: later there is no full lap left for the tyres.</summary>
    public bool TyreRuleLastChance(Car car) =>
        TyreRuleNeeds(car) != null && !car.Finished && (EstimateRemainingDistance(car) - Track.DistanceToPitEntry(car.TrackS)) / Track.Length is var laps && laps >= Physics.TyreRuleLap &&
        laps < (Settings.Mode == RaceMode.Time ? 2.9 : 1.9); // a lap earlier in a race over time: the number of laps is only an estimate

    /// <summary>The forecast (always right) has rain well before this car finishes: the rule will be dropped.</summary>
    public bool RainBeforeFinish(Car car)
    {
        var seconds = 0.8 * EstimateRemainingDistance(car) / Track.Definition.RaceSpeed;
        return Weather.Plan.Any(c => c.Stage >= WeatherStage.LightRain && c.Minute * 60 > Time && c.Minute * 60 < Time + seconds);
    }

    /// <summary>The plan for the player's next stop: rain tyres in the wet, then what the tyre rule asks for, otherwise the other slick.</summary>
    private TyreCompound SuggestTyres(Car car) => RainTyres ?? TyreRuleNeeds(car) ?? (car.Compound == TyreCompound.Soft ? TyreCompound.Hard : TyreCompound.Soft);

    /// <summary>9 / 0 in "God mode": the weather gets one stage better (-1) or worse (+1).</summary>
    public void ChangeWeather(int step)
    {
        if (!Paused && State != RaceState.Countdown) Weather.Change(step);
    }

    private void UpdateWeather(double dt)
    {
        Weather.Update(Time, dt);
        if (Weather.Raining && !_rained)
        {
            if (TyreRuleActive && !Player.Finished) Message("RAIN - no need to use both dry tyres any more", Color.FromRgb(120, 190, 255), 4);
            _rained = true;
        }

        foreach (var car in Cars) car.TrackWetness = Weather.Wetness;
        if (Weather.Stage != _lastWeather)
        {
            var track = Weather.TargetWetness > Weather.Wetness ? " - the track is getting wetter"
                : Weather.TargetWetness < Weather.Wetness ? " - the track is drying" : "";
            Message(Weather.StageName(Weather.Stage) + track, Color.FromRgb(120, 190, 255), 4);
            _lastWeather = Weather.Stage;
        }

        var p = Player;
        if (!p.NextTyresChosen && p.Pit != PitPhase.Service && !SuitsWeather(p.NextCompound)) p.NextCompound = SuggestTyres(p);
    }

    private WeatherStage _lastWeather;

    /// <summary>Tyres for the player's next stop: hard, soft, intermediate, wet, none (keep these). Fixed once the crew is at work.</summary>
    public void ToggleNextTyres()
    {
        var p = Player;
        if (p.Pit == PitPhase.Service) return;
        p.NextTyresChosen = true;
        if (p.KeepTyres) (p.KeepTyres, p.NextCompound) = (false, TyreCompound.Hard);
        else if (p.NextCompound == TyreCompound.Hard) p.NextCompound = TyreCompound.Soft;
        else if (p.NextCompound == TyreCompound.Soft) p.NextCompound = TyreCompound.Intermediate;
        else if (p.NextCompound == TyreCompound.Intermediate) p.NextCompound = TyreCompound.Wet;
        else p.KeepTyres = true;
    }

    public void Message(string text, Color color, double duration = 3)
    {
        _messages.Add(new RaceMessage(text, color, Time + CountdownTime + duration));
        if (_messages.Count > 20) _messages.RemoveAt(0);
    }

    public void Update(double dt)
    {
        if (Paused) return;
        if (Skipping)
        {
            FastForward(40); // the screen still refreshes to show how far it is
            return;
        }
        _accumulator += Math.Min(dt, 0.1);
        while (_accumulator >= FixedStep)
        {
            Step(FixedStep);
            _accumulator -= FixedStep;
        }
    }

    private void Step(double dt)
    {
        if (State == RaceState.Countdown)
        {
            CountdownTime += dt;
            if (CountdownTime >= 4.0 + _startHold)
            {
                State = RaceState.Running;
                GreenAt = Time;
                Message("GO! GO! GO!", Color.FromRgb(80, 255, 80), 1.5);
            }

            return;
        }

        Time += dt;
        UpdateWeather(dt);
        ApplyPlayerInput(dt);
        if (IsOpenSession) UpdateSession();

        UpdateVsc(dt);
        foreach (var car in Cars)
        {
            car.Slipstream = MathUtil.MoveTowards(car.Slipstream, SlipstreamTarget(car), 2.5 * dt);
            if (car.InPitLane) DrivePitLane(car, dt);
            else if (car.Stranded && (car.TowRequested || car.EngineStopped)) HoldStill(car);
            else if (car.Ai != null && car.Stranded) car.Ai.Recover(car, Track, RoadCars, dt, this);
            else if (car.Ai != null) car.Ai.Drive(car, Track, RoadCars, dt, this);
            car.Update(dt, Track, true);

            var (prevS, prevProgress) = (car.TrackS, car.Progress);
            var crossed = car.UpdateTrackPosition(Track);
            Limits.Update(car, car.Progress - prevProgress, dt);
            if (!car.Finished && car.Compound == TyreCompound.Soft) car.SoftDistance += car.Progress - prevProgress;
            else if (!car.Finished && car.Compound == TyreCompound.Hard) car.HardDistance += car.Progress - prevProgress;
            HoldBehindPitExitLine(car, dt);
            HitWalls(car);
            car.RecordCheckpoints(Time);
            UpdateDrs(car, prevS);
            if (crossed) EndFuelLap(car);
            // Towed past the line: the lap only counts once the tow penalty has been served.
            if (crossed && car.Pit != PitPhase.TowPenalty)
            {
                if (IsOpenSession) OnSessionLap(car);
                else OnLapCompleted(car);
            }
            if (!car.InPitLane) CheckPitEntry(car);
        }

        UpdateBlueFlags();
        ResolveCollisions();
        foreach (var car in Cars)
        {
            HitWalls(car); // a car pushed into the barrier by another one
            UpdateStranded(car, dt);
            if (FuelLapSpoiled(car)) car.LapFuelDirty = true;
        }

        UpdateStuckCarWarning();
        UpdateYellowMessages();

        if (!IsOpenSession && Settings.Mode == RaceMode.Time && !_timeExpired && Time >= Settings.Minutes * 60)
        {
            _timeExpired = true;
            Message("Time is up! Final lap for the leader", Color.FromRgb(255, 255, 255), 4);
        }

        UpdateStandings();
        PlayerAdvice = Player.Finished || Skipping ? default : CornerAdvisor.Compute(Player, Track);
        if (!Skipping) UpdateCrossingWarning();
        foreach (var car in Cars)
        {
            car.CoolDown(dt);
            car.UpdateCrew(dt);
        }

        Ghost.Update(Player, Time, Player.Ai == null && !Player.Finished && (!IsOpenSession || Player.LapValid));
        if (!Skipping) Radio.Update();
        if (Player.Finished && State == RaceState.Running) State = RaceState.Finished;
    }

    /// <summary>
    /// Steering assist for the keyboard: full lock asks the tyres for just their available grip, so holding
    /// the key turns as tightly as possible without sliding and scrubbing the tyres. Turning that hard would
    /// not be any faster anyway, because the car only understeers.
    /// </summary>
    public double LimitPlayerSteer(double steer)
    {
        var p = Player;
        if (p.Speed < 5) return steer;
        var fullLockLateral = Physics.YawPerSteer(p.Speed) * p.Speed;
        var max = Math.Min(1, p.MaxLateral(p.OnGrass) * SteerAssistMargin / fullLockLateral);
        return Math.Clamp(steer, -max, max);
    }

    /// <summary>Lets full lock ask for slightly more than the grip, so the car still feels on the limit.</summary>
    public const double SteerAssistMargin = 1.03;

    private void ApplyPlayerInput(double dt)
    {
        if (Player.Finished || Player.InPitLane || Player.Ai != null || Player.Stranded && Player.TowRequested) return; // cool-down lap AI / pit lane autopilot / waiting for the tow
        var target = (InputRight ? 1 : 0) - (InputLeft ? 1 : 0);
        var rate = Math.Sign(target) != Math.Sign(Player.Steer) || target == 0 ? 7.0 : 4.0;
        Player.Steer = LimitPlayerSteer(MathUtil.MoveTowards(Player.Steer, target, rate * dt));
        UpdatePlayerReverse(dt);
        // In reverse gear the brake key drives the car backwards, and the throttle key brakes until it goes forwards again.
        Player.Throttle = (Player.Reverse ? InputBrake : InputThrottle) ? 1 : 0;
        Player.Brake = Player.Reverse ? 0 : InputBrake ? Player.BrakePressure : 0;
        Player.DrsRequested = InputDrs;
    }

    private bool _brakeWasDown;
    private double _brakeHeldStopped;

    /// <summary>
    /// Reverse gear: press the brake key once the car stands still. Held on from the stop it only brakes (to call the tow,
    /// say), unless the car is against a wall or another car. The throttle key takes the reverse gear out again.
    /// </summary>
    private void UpdatePlayerReverse(double dt)
    {
        var p = Player;
        var pressed = InputBrake && !_brakeWasDown;
        _brakeWasDown = InputBrake;
        var stopped = p.Velocity.Length < Physics.ReverseMaxEntrySpeed;
        _brakeHeldStopped = InputBrake && stopped ? _brakeHeldStopped + dt : 0;
        if (InputThrottle || p.EngineStopped || p.LostControl) p.Reverse = false;
        else if (!p.Reverse && stopped && (pressed || _brakeHeldStopped > Physics.ReverseHoldTime && (p.Stranded || IsTouching(p)))) p.Reverse = true;
    }

    /// <summary>Against a wall or another car within the last second.</summary>
    private bool IsTouching(Car car) => Time - Math.Max(car.LastWallContact, car.LastCarContact) < 1;

    /// <summary>
    /// How much tow a car gets: the strongest wake cone its nose is in (<see cref="Car.WakeAt"/>).
    /// Only from cars going the same way, on the same level of a bridge.
    /// </summary>
    private double SlipstreamTarget(Car car)
    {
        if (car.InPitLane || car.OffTrack || car.Speed < Physics.SlipstreamMinSpeed) return 0;
        var nose = car.Position + car.Forward * Physics.CarNose;
        var best = 0.0;
        foreach (var other in Cars)
        {
            if (other == car) continue;
            var tow = other.WakeAt(nose);
            if (tow <= best || Vec2.Dot(car.Forward, other.WakeDirection) > -0.7) continue;
            if (Track.HasBridge && Track.OnBridge(car.TrackS) != Track.OnBridge(other.TrackS)) continue;
            best = tow;
        }

        return best;
    }

    /// <summary>
    /// Blue flags: a car must let a faster one through when
    /// - it is about to be lapped (race), or
    /// - it is on a slow lap (out lap / in lap in practice and qualifying, cool-down after the flag)
    ///   and the car behind is pushing (racing, or on a flying lap),
    /// and that car is within <see cref="Physics.BlueFlagRange"/> metres behind. Never under the VSC.
    /// </summary>
    /// <summary>Simulation switch (always on in the game).</summary>
    public static bool BlueFlagsEnabled = true;

    private void UpdateBlueFlags()
    {
        var wasPlayer = Player.BlueFlag;
        if (!BlueFlagsEnabled)
        {
            foreach (var c in Cars) c.BlueFlagFor = null;
            return;
        }
        foreach (var car in Cars)
        {
            car.BlueFlagFor = null;
            if (car.InPitLane || State != RaceState.Running || Neutralised) continue; // no blue flags under the VSC or SC, until the green flag
            var slowLap = car.Finished || IsOpenSession && (!car.LapValid || car.PitRequested);
            var bestGap = double.MaxValue;
            foreach (var other in Cars)
            {
                if (other == car || other.InPitLane || other.Finished) continue;
                var gap = Track.SignedDelta(car.TrackS, other.TrackS); // how far 'other' is behind us
                if (gap <= 0 || gap > Physics.BlueFlagRange || gap >= bestGap) continue;
                if (Track.HasBridge && Track.OnBridge(car.TrackS) != Track.OnBridge(other.TrackS)) continue;
                var pushing = IsOpenSession ? other.LapValid && !other.PitRequested : true;
                var lapping = !IsOpenSession && !car.Finished && other.Progress > car.Progress + 10;
                if (lapping || slowLap && pushing)
                {
                    bestGap = gap;
                    car.BlueFlagFor = other;
                }
            }
        }

        if (Player.BlueFlag && !wasPlayer && !Player.Finished)
            Message(Player.BlueFlagFor!.Progress > Player.Progress + 10
                    ? $"BLUE FLAG - {Player.BlueFlagFor.Name} is lapping you: let them through"
                    : $"BLUE FLAG - {Player.BlueFlagFor.Name} is on a fast lap: let them through",
                Color.FromRgb(80, 150, 255), 3);
    }

    /// <summary>True when the racing line is a straight here and for the next stretch (no corner to defend).</summary>
    public bool OnStraight(Car car)
    {
        var steps = (int)(Physics.BlueFlagStraightLookahead / Track.Spacing);
        for (var k = -2; k <= steps; k++)
            if (Track.LineRadiusAtIndex(car.TrackIndex + k) < Physics.BlueFlagStraightRadius) return false;
        return true;
    }

    private void UpdateDrs(Car car, double prevS)
    {
        if (Track.CrossedForward(prevS, car.TrackS, Track.DrsDetectionS))
        {
            // Detection line before the zone: the time gap to the car ahead decides (from lap 1 on).
            var gap = TimeGapToCarAhead(car);
            car.DrsAllowed = IsOpenSession
                ? !FlagOut && !car.InPitLane && !Neutralised // practice / qualifying: DRS free to use in the zone
                : !FlagOut && !car.InPitLane && !Neutralised && gap <= DrsGapSeconds;
            if (IsOpenSession) return;
            if (car.IsPlayer && car.DrsAllowed)
                Message($"DRS ENABLED ({gap:0.0}s) - press SPACE in the DRS zone", Color.FromRgb(80, 220, 255), 2.5);
            else if (car.IsPlayer && !FlagOut && gap < 4)
                Message($"No DRS - {gap:0.0}s behind at detection (need {DrsGapSeconds:0.0}s)", Color.FromRgb(170, 175, 185), 2);
        }
        else if (car.DrsAllowed && !Track.InDrsZone(car.TrackS) &&
                 Track.WrapS(car.TrackS - Track.DrsDetectionS) > Track.DrsDetectionDistance + 1)
        {
            car.DrsAllowed = false; // the zone is over
        }
    }

    /// <summary>
    /// Time gap (s) to the nearest car physically ahead on track (lapped cars included): how long ago it passed
    /// the point where <paramref name="car"/> is now. Infinity if there is none.
    /// </summary>
    public double TimeGapToCarAhead(Car car)
    {
        var best = double.PositiveInfinity;
        foreach (var o in Cars)
        {
            if (o == car || o.InPitLane || o.Finished) continue;
            var d = Track.WrapS(o.TrackS - car.TrackS);
            if (d < 0.5 || d > Track.Length / 2) continue;
            var t = Time - o.TimeAtProgress(o.Progress - d);
            if (!double.IsNaN(t) && t < best) best = t;
        }

        return best;
    }

    public void ToggleAutoCharge()
    {
        Player.AutoCharge = !Player.AutoCharge;
        Message(Player.AutoCharge ? "KERS auto charge ON - charges whenever you lift off the throttle" : "KERS auto charge OFF - charges only under braking",
            Color.FromRgb(255, 170, 60), 2.5);
    }

    public void KersModeUp() => Player.KersMode = Math.Min(Physics.KersMaxMode, Player.KersMode + 1);
    public void KersModeDown() => Player.KersMode = Math.Max(0, Player.KersMode - 1);

    /// <summary>One step more (+1) or less (-1) brake pressure for the player.</summary>
    public void ChangeBrakePressure(int steps)
    {
        // Rounded, so that 80% is exactly the lock-up limit and not a hair above it.
        Player.BrakePressure = Math.Round(Math.Clamp(Player.BrakePressure + steps * Physics.BrakePressureStep,
            Physics.MinBrakePressure, Physics.MaxBrakePressure), 2);
        var locks = Player.BrakePressure > Physics.LockUpBrake;
        _messages.RemoveAll(m => m.Text.StartsWith("Brake pressure ")); // several presses: only the last one shows
        Message($"Brake pressure {Player.BrakePressure * 100:0}%{(locks ? " - locks the tyres at speed" : "")}",
            locks ? Color.FromRgb(255, 120, 80) : Color.FromRgb(200, 200, 200), 1.5);
    }

    /// <summary>Distance (m) along the track to the nearest car physically ahead.</summary>
    public double GapToCarAhead(Car car)
    {
        var best = double.MaxValue;
        foreach (var o in Cars)
        {
            if (o == car || o.InPitLane) continue;
            var g = Track.WrapS(o.TrackS - car.TrackS);
            if (g > 0.5 && g < best) best = g;
        }

        return best;
    }

    /// <summary>The player's all-time fastest lap on this track (NaN if none yet), as it was when the session started or improved since.</summary>
    public double TrackRecord => LapRecords.Get(Track.Definition.Name)?.Time ?? double.NaN;

    /// <summary>Saves the player's lap if it is a new all-time best on this track (only laps the player actually drove).</summary>
    private void CheckTrackRecord(Car car, double lapTime)
    {
        if (car.Ai != null) return; // autopilot (tests) does not count
        Ghost.LapDone(lapTime);
        var previous = LapRecords.Submit(Track.Definition.Name, lapTime, Settings.Session, car.Compound, car.ManualGearbox);
        if (previous is not { } prev) return;
        Message(double.IsNaN(prev)
                ? $"TRACK RECORD SET: {MathUtil.FormatTime(lapTime)}"
                : $"NEW TRACK RECORD! {MathUtil.FormatTime(lapTime)}  ({lapTime - prev:0.000}s)",
            Color.FromRgb(200, 120, 255), 4);
    }

    private void OnLapCompleted(Car car)
    {
        if (Limits.SkippedCheckpoint(car)) Disqualify(car); // over the line in the middle of the cut
        if (car.Disqualified) return;
        car.LapsCompleted++;
        if (car.InPitLane && car.Pit != PitPhase.DriveThrough) car.StintStartLap++; // finished in the pit lane: not a lap of this stint, nor of the next one
        var lapTime = Time - car.LapStartTime;
        car.LastLap = lapTime;
        car.LapStartTime = Time;
        // A lap the tow or a cut corner helped with is not timed.
        var towed = (car.LapsCompleted - 1) * Track.Length < car.UntimedUntil;
        var timed = !towed && !car.LapCut && !Limits.Cutting(car);
        car.LapCut = false;
        var best = timed && (double.IsNaN(car.BestLap) || lapTime < car.BestLap);
        if (best) car.BestLap = lapTime;
        if (car.IsPlayer && !timed)
            Message($"Lap {car.LapsCompleted} ({(towed ? "towed" : "corner cut")} - not timed)", Color.FromRgb(255, 160, 60));
        else if (car.IsPlayer)
        {
            Message($"Lap {car.LapsCompleted}: {MathUtil.FormatTime(lapTime)}{(best ? "  (personal best)" : "")}", best ? Color.FromRgb(120, 255, 120) : Color.FromRgb(255, 255, 255));
            CheckTrackRecord(car, lapTime);
        }

        if (car.Finished) return;

        if (!FlagOut)
        {
            var leaderDone = Settings.Mode == RaceMode.Laps
                ? car.LapsCompleted >= Settings.Laps
                : _timeExpired && Standings.FirstOrDefault(c => !c.Finished) == car;
            if (leaderDone) FlagOut = true;
        }

        if (FlagOut)
        {
            car.Finished = true;
            car.TimePenalty = car.DriveThroughs * Physics.UnservedPenaltyTime + Limits.AtFlag(car); // too late to serve them now
            // Not for a car lapped so often that it had no time for both.
            var tyreRule = TyreRuleActive && !TyreRuleMet(car) && car.LapsCompleted > 1;
            var unserved = car.TimePenalty > 0;
            if (tyreRule) car.TimePenalty += Physics.TyreRulePenaltyTime;
            if (tyreRule && !car.IsPlayer) Message($"{car.Name}: +{Physics.TyreRulePenaltyTime:0}s (both dry tyres not used)", Color.FromRgb(255, 160, 60), 4);
            car.DriveThroughs = 0;
            car.DriveThroughPlanned = false;
            car.FinishTime = Time + car.TimePenalty;
            car.FinishOrder = ++_finishCounter;
            car.FinishLaps = car.LapsCompleted;
            car.PitRequested = false;
            car.GhostTimer = 1e9;
            car.DrsAllowed = false;
            if (car.IsPlayer)
            {
                PlayerFinishedAt = Time;
                car.Ai = new AiDriver(Difficulty.Easy, 1);
                UpdateStandings();
                Message($"CHEQUERED FLAG - you finished P{PositionOf(car)}{(car.TimePenalty > 0 ? $" (+{car.TimePenalty:0.#}s: {(tyreRule ? "both dry tyres not used" : "")}{(tyreRule && unserved ? ", " : "")}{(unserved ? "penalty not served" : "")})" : "")}", Color.FromRgb(255, 255, 255), 6);
            }

        }
    }

    public double EstimateRemainingDistance(Car car)
    {
        if (Settings.Mode == RaceMode.Laps)
            return Math.Max(0, Settings.Laps * Track.Length - car.Progress);

        var avgSpeed = Time > 30 && car.Progress > 200 ? car.Progress / Time : 45;
        var remainingTime = Math.Max(0, Settings.Minutes * 60 - Time);
        var dist = remainingTime * avgSpeed;
        // After the time expires, the lap in progress must be completed.
        var finishLine = Math.Ceiling((car.Progress + dist) / Track.Length) * Track.Length;
        return Math.Max(0, finishLine - car.Progress);
    }

    // ------------------------------------------------------------------ pit lane

    private bool _playerWasInEntryGate;

    public int PlayerPitBox => PitBoxOf(Player);

    public int PitBoxOf(Car car) => Cars.IndexOf(car) % Track.PitBoxCount;

    /// <summary>
    /// A car enters the pit lane by leaving the track on the pit side inside the entry zone.
    /// AI-driven cars that requested a stop always take it; the human player has to steer in.
    /// </summary>
    private void CheckPitEntry(Car car)
    {
        if (car.Finished) return;
        var inGate = Track.InPitEntryGate(car.TrackS);
        if (car.IsPlayer)
        {
            if (_playerWasInEntryGate && !inGate && car.PitRequested && Track.SignedS(car.TrackS) > Track.PitEntryS)
                Message("Missed the pit entry! Request still active - box next lap", Color.FromRgb(255, 120, 60), 4);
            _playerWasInEntryGate = inGate;
        }

        if (!inGate) return;
        var turnedIn = car.Lateral * Track.PitSign > Track.HalfWidth + Track.PitTurnInDepth;
        // Straight on past a corner: decided where the two roads part, by which one the car points along more. Otherwise it only runs wide.
        if (!Track.PitBesideTrack(car.TrackS))
        {
            double road = Track.PitTangentAt(car.TrackS).Angle, track = Track.TangentAt(car.TrackS).Angle;
            turnedIn &= Track.OnPitEntryRoad(car.TrackS, car.Lateral, car.Position) && Math.Abs(MathUtil.WrapAngle(track - road)) > 0.4 &&
                        Math.Abs(MathUtil.WrapAngle(car.Heading - road)) < Math.Abs(MathUtil.WrapAngle(car.Heading - track));
        }
        // Human drivers must steer in; computer drivers take the entry when they planned a stop.
        if (car.Ai == null ? turnedIn : car.PitRequested || car.DriveThroughPlanned && DriveThroughDue(car)) EnterPitLane(car);
    }

    /// <summary>
    /// The car has a drive-through penalty and can serve it now: only under the green flag, and before its final lap. It drives into the
    /// pit lane without a stop requested and goes straight through. A requested stop does not count as the drive-through.
    /// </summary>
    public bool DriveThroughDue(Car car) =>
        car.DriveThroughs > 0 && !IsOpenSession && State != RaceState.Countdown && !Neutralised && !FlagOut && !car.Finished && !OnFinalLap(car);

    private void EnterPitLane(Car car)
    {
        if (car.IsPlayer) _limiterOffSaid = false;
        car.DriveThroughPlanned = false;
        if (DriveThroughDue(car) && !car.PitRequested)
        {
            car.Pit = PitPhase.DriveThrough;
            car.PitBox = PitBoxOf(car);
            car.LapValid = false;
            car.DrsAllowed = false;
            if (car.IsPlayer)
            {
                _playerWasInEntryGate = false;
                Message("DRIVE-THROUGH - limiter on, straight through the pit lane", Color.FromRgb(255, 160, 60), 4);
            }
            return;
        }

        if (car.IsPlayer && car.DriveThroughs > 0)
            Message(Neutralised ? "Penalty NOT served: the drive-through only counts under the green flag" : "This is a pit stop: the drive-through penalty is still to serve",
                Color.FromRgb(255, 80, 80), 5);
        car.Pit = PitPhase.ToBox;
        car.LapValid = false; // an in-lap never counts
        car.PitBox = PitBoxOf(car);
        var requested = car.PitRequested;
        car.PitRequested = true; // a driver who forgot to request the stop does it by driving in: the crew only starts now
        car.DrsAllowed = false;
        if (car.IsPlayer)
        {
            _playerWasInEntryGate = false;
            var ready = car.CrewReady >= 1;
            Message(ready ? "Pit lane - limiter on. Crew is ready!"
                    : requested ? $"Pit lane - limiter on. Crew ready in {car.CrewReadyIn:0}s"
                    : $"No stop requested! The crew comes out now - ready in {car.CrewReadyIn:0}s",
                ready ? Color.FromRgb(255, 220, 80) : Color.FromRgb(255, 120, 60), 4);
        }
    }

    /// <summary>Autopilot in the pit lane: limiter, stop in the box, service, drive to the exit.</summary>
    private void DrivePitLane(Car car, double dt)
    {
        var s = Track.SignedS(car.TrackS);
        var boxS = Track.PitBoxS(car.PitBox);
        car.DrsRequested = false;

        switch (car.Pit)
        {
            case PitPhase.ToBox:
            {
                var toBox = boxS - s;
                if (toBox < 0.6 || toBox < 3 && car.Speed < 1.5)
                {
                    StartService(car, boxS);
                    return;
                }

                var target = Math.Min(Physics.PitSpeedLimit, Math.Sqrt(2 * 7 * Math.Max(0, toBox - 0.5)));
                var lateralAt = (double ss) => boxS - ss < 28 ? Track.PitBoxLateral : Track.PitRoadLateral(ss, Track.PitDriveLateral);
                SteerAlong(car, s, lateralAt);
                SetSpeed(car, target);
                break;
            }
            case PitPhase.Service:
                UpdateService(car, dt);
                break;
            case PitPhase.TowPenalty:
                car.Throttle = 0;
                car.Brake = 1;
                car.Steer = 0;
                car.PitTimer += dt;
                if (car.PitTimer >= car.TowPenaltyTime)
                {
                    // In the box at last: a normal stop (fuel, tyres, repairs), and the car rejoins from there.
                    car.TowPenaltyTime = 0;
                    StartService(car, boxS);
                }
                break;
            case PitPhase.Garage:
                car.Throttle = 0;
                car.Brake = 1;
                car.Steer = 0;
                if (car.Finished || car.IsPlayer && Skipping) break;
                if (car.IsPlayer ? InputThrottle && car.Ai == null : Time >= car.GarageUntil) LeaveGarage(car);
                break;
            case PitPhase.DriveThrough:
                if (s >= Track.PitReleaseS)
                {
                    car.Pit = PitPhase.None;
                    car.OnPitExit = true;
                    if (car.DriveThroughs == 0) return; // took the flag in the pit lane: already added to its time
                    car.DriveThroughs--;
                    if (car.IsPlayer)
                        Message(car.DriveThroughs > 0 ? $"Penalty served - {car.DriveThroughs} more to go" : $"PENALTY SERVED - stay {Track.PitSideText} of the white line until it ends",
                            Color.FromRgb(120, 255, 120), 4);
                    return;
                }

                SteerAlong(car, s, ss => ss < Track.PitLaneEndS ? Track.PitRoadLateral(ss, Track.PitDriveLateral) : Track.PitExitPath(ss));
                SetSpeed(car, PitRoadSpeed(car));
                break;
            case PitPhase.ToExit:
            {
                if (s >= Track.PitReleaseS)
                {
                    car.Pit = PitPhase.None; // solid from here on, still beside the track
                    car.OnPitExit = true;
                    car.StintStartLap = car.LapsCompleted;
                    if (car.IsPlayer && car.Ai == null)
                        Message($"Pit exit - stay {Track.PitSideText} of the white line until it ends", Color.FromRgb(255, 220, 80), 3);
                    return;
                }

                var lateralAt = (double ss) => ss - boxS < 12 && ss < Track.PitLaneEndS
                    ? Track.PitDriveLateral + (Track.PitBoxLateral - Track.PitDriveLateral) * Math.Clamp(1 - (ss - boxS) / 12, 0, 1)
                    : Track.PitExitPath(ss);
                SteerAlong(car, s, lateralAt);
                SetSpeed(car, PitRoadSpeed(car));
                break;
            }
        }
    }

    /// <summary>
    /// The pit exit line: a car coming out of the pits cannot cross it. It is held on its side and turned along the line, without losing
    /// speed. Only a car that has been hit and spins may be thrown over it. The cars on the track are free to cross it.
    /// </summary>
    private void HoldBehindPitExitLine(Car car, double dt)
    {
        if (!car.OnPitExit) return;
        var s = Track.SignedS(car.TrackS);
        if (car.InPitLane || s > Track.PitExitLineEndS || s < Track.PitExitLineStartS - 10)
        {
            car.OnPitExit = false;
            return;
        }

        if (car.LostControl) return;
        var side = Track.PitSign;
        var along = (Track.PointAt(s + 2, Track.PitExitLineLateral(s + 2)) - Track.PointAt(s, Track.PitExitLineLateral(s))).Normalized();
        var room = (car.Lateral - Track.PitExitLineLateral(s)) * side - Physics.CarRadius;
        // Turn it along the line just in time.
        var towardsLine = MathUtil.WrapAngle(along.Angle - car.Heading) * side;
        if (!car.InReverse && towardsLine is > 0 and < Math.PI / 2 &&
            room < car.Speed * towardsLine * towardsLine / (2 * Physics.PitExitLineTurn))
            car.Heading = MathUtil.WrapAngle(car.Heading + side * Math.Min(towardsLine, Physics.PitExitLineTurn * dt));
        if (room >= 0) return;
        car.Position -= Track.Normals[car.TrackIndex] * (side * room);
        car.Lateral -= side * room;
        var across = along.Perp * side; // away from the track
        var sliding = Vec2.Dot(car.Knock, across);
        if (sliding < 0) car.Knock -= across * sliding;
    }

    private void SteerAlong(Car car, double s, Func<double, double> lateralAt)
    {
        var look = 6 + car.Speed * 0.3;
        var target = Track.PitPointAt(s + look, lateralAt(s + look));
        var to = target - car.Position;
        var alpha = MathUtil.WrapAngle(to.Angle - car.Heading);
        var kappa = 2 * Math.Sin(alpha) / Math.Max(to.Length, 1);
        var v = Math.Max(car.Speed, 0.5);
        car.Steer = MathUtil.Clamp(kappa * v / Physics.YawPerSteer(v), -1, 1);
    }

    /// <summary>The limit, and after its end (a long exit road) what the bends allow.</summary>
    private double PitRoadSpeed(Car car)
    {
        if (!car.PastPitLimit(Track)) return Physics.PitSpeedLimit;
        if (car.IsPlayer && car.Ai == null && !_limiterOffSaid && Track.PitLimitEndS < Track.PitReleaseS)
        {
            _limiterOffSaid = true;
            Message("Limiter off", Color.FromRgb(120, 255, 120), 2);
        }

        return Track.PitExitSpeed(Track.SignedS(car.TrackS), car.MaxLateral(false) * 0.7, 8);
    }

    private bool _limiterOffSaid; // on this visit to the pits

    private static void SetSpeed(Car car, double target)
    {
        if (car.Speed > target + 0.3)
        {
            car.Throttle = 0;
            car.Brake = MathUtil.Clamp((car.Speed - target) / 4, 0.1, 1);
        }
        else
        {
            car.Brake = 0;
            car.Throttle = MathUtil.Clamp((target - car.Speed) / 3, 0.2, 1);
        }
    }

    /// <summary>
    /// Fuel (tank fraction) the car should need to reach the finish: from its average use on its last clean laps (plus
    /// <see cref="Physics.FuelMeasuredMargin"/>) when there are any, otherwise from the track's typical burn.
    /// </summary>
    public double FuelNeededToFinish(Car car)
    {
        if (IsOpenSession) return double.NaN;
        return FuelForDistance(Track, EstimateRemainingDistance(car), FuelPerLap(car), Settings.ConsumptionRate);
    }

    /// <summary>
    /// Fuel (tank fraction, may be more than 1) for <paramref name="distance"/> metres, safety margin included.
    /// <paramref name="perLap"/>: measured use per lap; null: the track's typical burn at <paramref name="consumptionRate"/>. Also used by the menu.
    /// </summary>
    public static double FuelForDistance(Track track, double distance, double? perLap, double consumptionRate) => perLap is { } used
        ? distance / track.Length * used * (1 + Physics.FuelMeasuredMargin)
        : distance / Physics.FullTankRange * consumptionRate * track.Definition.FuelBurn * (1 + Physics.FuelEstimateMargin);

    /// <summary>Average fuel used per lap (tank fraction) over the car's last clean laps; null until one has been measured.</summary>
    public static double? FuelPerLap(Car car) => car.FuelLapHistory.Count > 0 ? car.FuelLapHistory.Average() : null;

    /// <summary>Anything this step that makes the lap unrepresentative for fuel use.</summary>
    private bool FuelLapSpoiled(Car car) =>
        Neutralised || SpeedLimited(car) || State != RaceState.Running || car.InPitLane || car.OffTrack || car.Spinning || car.Stranded ||
        car.EngineStopped || car.LastCarContact == Time || car.LastWallContact == Time;

    /// <summary>
    /// The car crossed the line: a clean lap's fuel use goes into its history (and, for the player, onto disk). The
    /// cool-down lap burns no fuel and is never counted.
    /// </summary>
    private void EndFuelLap(Car car)
    {
        var used = car.LapFuelStart - car.Fuel;
        if (!car.LapFuelDirty && !car.Finished && used > 0)
        {
            car.FuelLapHistory.Add(used);
            if (car.FuelLapHistory.Count > FuelLog.MaxLaps) car.FuelLapHistory.RemoveAt(0);
            if (car == Player && car.Ai == null) FuelLog.Add(Track.Definition.Name, Track.Length, used, Settings.ConsumptionRate);
        }
        car.LapFuelStart = car.Fuel;
        car.LapFuelDirty = false;
    }

    // ------------------------------------------------------------------ pit stop plan (player)

    /// <summary>Fuel steps for the next stop (tank fraction).</summary>
    public const double PitFuelStep = 0.05;

    /// <summary>Fuel the car should use per lap, without a safety margin: measured, or the track's typical burn.</summary>
    public double ExpectedFuelPerLap(Car car) => FuelPerLap(car) ?? Track.Length / FullTankRange * Track.Definition.FuelBurn;

    /// <summary>
    /// The fuel side of the player's next stop, for the HUD. Arrive: fuel expected in the tank at the box. Need: fuel needed
    /// from there to the finish (NaN in practice / qualifying). Add: fuel asked for, which may be more than fits. Target: tank level after the stop, at most a full tank.
    /// </summary>
    public readonly record struct FuelPlan(double Arrive, double Need, double Add, bool Auto)
    {
        public double Target => Math.Min(1, Arrive + Add);
        public bool AddsFuel => Target > Arrive + 0.005;
        public bool Enough => double.IsNaN(Need) || Target >= Need;
    }

    public FuelPlan PlayerFuelPlan()
    {
        var p = Player;
        if (p.Pit == PitPhase.Service) return new FuelPlan(p.Fuel, FuelNeededToFinish(p), Math.Max(0, p.PitRefuelTarget - p.Fuel), false);
        var boxS = Track.PitBoxS(PlayerPitBox);
        var toBox = p.Pit switch
        {
            PitPhase.ToBox => Math.Max(0, boxS - Track.SignedS(p.TrackS)),
            PitPhase.TowPenalty => 0,
            _ => Track.DistanceToPitEntry(p.TrackS) + boxS - Track.PitEntryS
        };
        var arrive = Math.Max(0, p.Fuel - toBox / Track.Length * ExpectedFuelPerLap(p));
        var need = IsOpenSession ? double.NaN : FuelForDistance(Track, Math.Max(0, EstimateRemainingDistance(p) - toBox), FuelPerLap(p), Settings.ConsumptionRate);
        return new FuelPlan(arrive, need, p.NextFuelAdd ?? AutoFuelAdd(arrive, need), p.NextFuelAdd == null);
    }

    /// <summary>Just enough to finish plus a small margin, in steps of 5 L up to 100 L, whether it fits or not; nothing when there is enough (or no race distance to cover).</summary>
    private static double AutoFuelAdd(double fuel, double need) =>
        double.IsNaN(need) || need <= fuel ? 0 : Math.Min(1, Math.Ceiling((need + 0.02 - fuel) / PitFuelStep - 1e-6) * PitFuelStep);

    /// <summary>More / less fuel at the player's next stop, in steps of 5 L (<see cref="PitFuelStep"/>) up to a full tank, whatever is still in it; also while the crew is fuelling (then up to what fits).</summary>
    public void ChangeNextFuel(int direction)
    {
        var p = Player;
        if (p.Finished || p.PitReleaseRequested) return;
        var plan = PlayerFuelPlan();
        double Step(double value) => Math.Clamp(direction > 0
            ? (Math.Floor(value / PitFuelStep + 1e-6) + 1) * PitFuelStep
            : (Math.Ceiling(value / PitFuelStep - 1e-6) - 1) * PitFuelStep, 0, 1);
        if (p.Pit == PitPhase.Service)
        {
            p.PitRefuelTarget = Math.Max(p.Fuel, Step(plan.Target));
            if (!IsOpenSession) p.PitDuration = Math.Max(p.PitTimer, ServiceTime(p));
            return;
        }
        p.NextFuelAdd = Step(plan.Add);
    }

    /// <summary>Back to automatic: just the fuel needed to finish. In the box: fuel up to that level.</summary>
    public void AutoNextFuel()
    {
        var p = Player;
        if (p.Finished || p.PitReleaseRequested) return;
        if (p.Pit == PitPhase.Service)
        {
            p.PitRefuelTarget = Math.Min(1, p.Fuel + AutoFuelAdd(p.Fuel, FuelNeededToFinish(p)));
            if (!IsOpenSession) p.PitDuration = Math.Max(p.PitTimer, ServiceTime(p));
            return;
        }
        p.NextFuelAdd = null;
    }

    /// <summary>Time in the box until all the work is done; 0 when there is nothing to do.</summary>
    private static double ServiceTime(Car car)
    {
        var fuel = Math.Max(0, car.PitRefuelTarget - car.Fuel) / Physics.RefuelRate;
        var fuelDone = fuel > 0 ? Math.Max(car.PitTimer, car.CrewDelay) + fuel : 0;
        var work = Math.Max(fuelDone, Math.Max(car.TyresDoneAt, car.RepairDoneAt));
        return work > car.CrewDelay ? work : 0;
    }

    /// <summary>Player in the box: stop fuelling now and release the car as soon as the tyres and repairs are done.</summary>
    private void RequestPitRelease()
    {
        var p = Player;
        if (p.PitReleaseRequested) return;
        p.PitReleaseRequested = true;
        p.PitRefuelTarget = p.Fuel;
        p.PitDuration = Math.Max(p.PitTimer, Math.Max(p.TyresDoneAt, p.RepairDoneAt));
        var shortOfFuel = p.Fuel < FuelNeededToFinish(p);
        if (p.PitTimer < p.RepairDoneAt)
            Message("Fuelling stopped - releasing after the repairs (accelerate to skip them)", Color.FromRgb(255, 220, 80), 2.5);
        else if (p.PitTimer < p.TyresDoneAt)
            Message("Fuelling stopped - releasing as soon as the tyres are on", Color.FromRgb(255, 220, 80), 2.5);
        if (shortOfFuel)
            Message($"Warning: {p.Fuel * Physics.TankLiters:0} L may not be enough to finish (need ~{FuelNeededToFinish(p) * Physics.TankLiters:0} L)",
                Color.FromRgb(255, 120, 60), 4);
    }

    private void StartService(Car car, double boxS)
    {
        if (IsOpenSession && car.Ai != null)
        {
            // Practice / qualifying: back to the garage for a while.
            car.Pit = PitPhase.Garage;
            car.Repair(); // fixed in the garage
            car.Speed = 0;
            car.PitRequested = false;
            car.Position = Track.PointAt(boxS, Track.PitBoxLateral);
            car.Heading = Track.TangentAt(boxS).Angle;
            var quali = Settings.Session == SessionType.Qualifying;
            car.GarageUntil = Time + (quali ? 30 + _rnd.NextDouble() * SessionLength * 0.2 : 20 + _rnd.NextDouble() * 60);
            // Not enough time left in qualifying for another out lap + flying lap: stay in.
            if (quali && SessionLength - car.GarageUntil < EstimatedLapTime(Track) * 2.3) car.GarageUntil = double.PositiveInfinity;
            return;
        }

        var remaining = EstimateRemainingDistance(car);
        // Computer drivers take what they need and always fit tyres; the player follows the plan set on the HUD (P still
        // stops fuelling early). Damage is always repaired.
        if (car.IsPlayer && car.Ai == null)
        {
            var need = FuelNeededToFinish(car);
            car.PitRefuelTarget = Math.Min(1, car.Fuel + (car.NextFuelAdd ?? AutoFuelAdd(car.Fuel, need))); // what does not fit is left out
            if (car.PitRefuelTarget < car.Fuel + 0.005) car.PitRefuelTarget = car.Fuel;
            car.PitChangeTyres = !car.KeepTyres;
        }
        else
        {
            car.PitRefuelTarget = Math.Clamp(remaining / FullTankRange * 1.08 + 0.03, car.Fuel, 1);
            car.PitChangeTyres = true;
            // The weather may have changed since the stop was planned.
            if (!SuitsWeather(car.NextCompound) || TyreRuleNeeds(car) != null) car.NextCompound = TyresFor(car, remaining);
        }
        car.PitFitWheel = car.HasLostWheel;
        car.PitDamage = car.Damage;
        car.PitThrottleArmed = false;
        car.PitReleaseRequested = false;
        car.FuelEnoughAnnounced = false;
        car.Pit = PitPhase.Service;
        car.Speed = 0;
        car.PitTimer = 0;
        car.PitRepairTime = car.Damage * Physics.FullRepairTime;
        car.CrewDelay = car.CrewReadyIn; // set before ServiceTime, which counts from it
        car.PitDuration = ServiceTime(car); // nothing to do: drive straight through the box
        // Practice / qualifying: no hurry - the car stays in the box until the driver presses P.
        if (IsOpenSession && car.IsPlayer) car.PitDuration = double.PositiveInfinity;
        car.PitStops++;
        // Park neatly in the box.
        car.Position = Track.PointAt(boxS, Track.PitBoxLateral);
        car.Heading = Track.TangentAt(boxS).Angle;
        if (car.IsPlayer)
            Message((car.CrewDelay > 0 ? $"Crew not ready yet - {car.CrewDelay:0.0}s! " : "Box! ") +
                    ServicePlanText(car),
                car.CrewDelay > 0 ? Color.FromRgb(255, 120, 60) : Color.FromRgb(255, 220, 80), 4);
    }

    /// <summary>Hard tyres for long remaining stints, softs for a short sprint to the end (computer drivers).</summary>
    public static TyreCompound SlicksFor(Car car, double remaining) =>
        remaining > 0.7 / (Physics.CompoundWear(TyreCompound.Soft) * car.ConsumptionRate * 1.4) ? TyreCompound.Hard : TyreCompound.Soft;

    /// <summary>What a computer driver fits now: tyres for the rain, or the slicks for the distance left.</summary>
    public TyreCompound TyresFor(Car car, double remaining) => RainTyres ?? TyreRuleNeeds(car) ?? SlicksFor(car, remaining);

    private static string ServicePlanText(Car car)
    {
        var work = new List<string>();
        if (car.PitChangeTyres) work.Add($"{Physics.CompoundName(car.NextCompound)} tyres");
        if (car.PitRefuelTarget > car.Fuel + 1e-6) work.Add($"fuel to {car.PitRefuelTarget * Physics.TankLiters:0} L");
        if (car.PitRepairTime > 0.05) work.Add("repairs");
        return work.Count == 0 ? "No work planned" : string.Join(", ", work);
    }

    private void UpdateService(Car car, double dt)
    {
        car.Throttle = 0;
        car.Brake = 1;
        car.Steer = 0;
        car.PitTimer += dt;
        if (car.PitTimer > car.CrewDelay) car.Fuel = MathUtil.MoveTowards(car.Fuel, car.PitRefuelTarget, Physics.RefuelRate * dt);
        // The missing wheel goes on with the tyres; the rest of the damage is worked off steadily, so a driver who leaves early
        // keeps what has been fixed so far.
        if (car.HasLostWheel && car.PitTimer >= car.TyresDoneAt) car.LostWheel = WheelPosition.None;
        if (car.Damage > 0 && car.PitTimer > car.CrewDelay)
        {
            car.Damage = car.PitDamage * Math.Clamp((car.RepairDoneAt - car.PitTimer) / car.PitRepairTime, 0, 1);
            if (car.Damage <= 0 && car.IsPlayer && car.PitRepairTime > 0.05) Message("Repairs done - car fixed", Color.FromRgb(120, 255, 120), 2);
        }

        if (car.IsPlayer && car.Ai == null)
        {
            // Accelerating skips the rest of the repairs once the tyres are on and the fuel is in. A throttle still held from
            // the drive in does not count.
            if (!InputThrottle) car.PitThrottleArmed = true;
            else if (car.PitThrottleArmed && car.PitCanLeave)
            {
                car.PitDuration = car.PitTimer;
                if (car.Damage > 0.005)
                    Message($"Repairs cut short - {car.Damage * 100:0}% damage left", Color.FromRgb(255, 160, 60), 3);
            }
        }

        if (car.IsPlayer && !car.FuelEnoughAnnounced && !car.PitReleaseRequested && car.PitRefuelTarget > car.Fuel + 1e-6 &&
            car.Fuel >= FuelNeededToFinish(car))
        {
            car.FuelEnoughAnnounced = true;
            Message("ENOUGH FUEL TO FINISH (in theory) - press P to release", Color.FromRgb(80, 255, 120), 4);
        }

        if (car.PitTimer < car.PitDuration) return;

        if (car.PitChangeTyres) car.FitNewTyres(car.NextCompound);

        car.Fuel = Math.Max(car.Fuel, car.PitRefuelTarget);
        car.PitRequested = false;
        car.PitReleaseRequested = false;
        car.Pit = PitPhase.ToExit;
        car.StintStartLap = car.LapsCompleted;
        car.Speed = 2;
        if (car.IsPlayer)
        {
            Message($"Stationary {car.PitDuration:0.0}s - go go go! Follow the lane to the exit", Color.FromRgb(255, 220, 80));
            // A new plan for the next stop: the other compound (rain tyres in the wet), fuel automatic.
            car.NextCompound = SuggestTyres(car);
            car.NextTyresChosen = false;
            car.KeepTyres = false;
            car.NextFuelAdd = null;
        }
    }

    // ------------------------------------------------------------------ barriers, virtual safety car

    /// <summary>The virtual safety car is out (also while it is ending): speed limit, no overtaking.</summary>
    public bool VscActive => _phase is Phase.VscDanger or Phase.VscClear or Phase.VscEnding;

    /// <summary>"VSC ending": the green flag comes in a few seconds.</summary>
    public bool VscEnding => _phase == Phase.VscEnding;

    /// <summary>The safety car (SC) is needed: a car has lost a wheel. There is no VSC meanwhile.</summary>
    public bool ScActive => _phase >= Phase.ScLeader;

    /// <summary>The safety car waits for the leader: everyone else may go past it.</summary>
    public bool ScWaitsForLeader => _phase == Phase.ScLeader;

    /// <summary>"Safety car in this lap": green flag when the leader passes the line after it.</summary>
    public bool ScComingIn => _phase == Phase.ScIn;

    /// <summary>VSC or safety car: no racing until the green flag.</summary>
    public bool Neutralised => _phase != Phase.None;

    /// <summary>The safety car itself, always there (mostly parked).</summary>
    public SafetyCar SafetyCar { get; }

    /// <summary>All cars on the road that a driver has to watch: the field and the safety car.</summary>
    public IReadOnlyList<Car> RoadCars { get; }

    private bool _playerInYellow;

    /// <summary>Tells the player when the car comes into a yellow sector and when it is out again.</summary>
    private void UpdateYellowMessages()
    {
        var inside = InYellowSector(Player) && !Player.Finished;
        if (inside == _playerInYellow) return;
        _playerInYellow = inside;
        if (inside) Message($"YELLOW SECTOR - limited to {Physics.VscSpeed * 3.6:0} km/h", Color.FromRgb(255, 225, 40), 2.5);
        else if (!SpeedLimited(Player) && !Player.InPitLane && !Player.Finished) Message(ScActive ? "Out of the yellow sector - no limit, no overtaking" : "Out of the yellow sector - no limit", Color.FromRgb(80, 255, 80), 2);
    }

    /// <summary>The yellow sector this car is in, or else the next one when that is yellow; null when both are clear.</summary>
    public int? YellowAhead(Car car)
    {
        if (car.InPitLane) return null;
        var here = Track.SectorAt(car.TrackS);
        var next = (here + 1) % Track.SectorCount;
        return IsYellow(here) ? here : IsYellow(next) ? next : null;
    }

    // Yellow sectors: how long there has been danger in each one, and for how long it has been gone.
    private readonly double[] _sectorDanger;
    private readonly double[] _sectorClear;

    /// <summary>Danger in this sector (0-based): everyone in it is held to <see cref="Physics.VscSpeed"/>.</summary>
    public bool IsYellow(int sector) => _sectorClear[sector] < Physics.YellowClearTime;

    public bool AnyYellow => _sectorClear.Any(t => t < Physics.YellowClearTime);
    public bool InYellowSector(Car car) => !car.InPitLane && IsYellow(Track.SectorAt(car.TrackS));

    /// <summary>The marked order counts and places gained must be given back: under the VSC once the danger is gone, and all the time behind the safety car.</summary>
    public bool VscOrdering => (_phase is Phase.VscClear or Phase.VscEnding || ScActive) && !IsOpenSession;

    /// <summary>The car that leads the field under the VSC or SC (first in the marked order), or null.</summary>
    public Car? VscLeader => Neutralised ? _vscOrder.FirstOrDefault() : null;

    /// <summary>The car that <paramref name="car"/> must be behind when the green flag comes: the one ahead of it in the marked order. Null for the leader, a car being waved by, or one that is out of the order (pits, stopped).</summary>
    public Car? VscCarToFollow(Car car) => VscOrdering && !VscWavedBy(car) && _vscOrder.IndexOf(car) is > 0 and var i ? _vscOrder[i - 1] : null;

    /// <summary>The car in front of this one on the road that it must stay behind (VSC or SC), or null.</summary>
    public Car? MustStayBehind(Car car) =>
        Neutralised && NearestAhead(car, 150, o => Track.SignedDelta(o.TrackS, car.TrackS) > 2, out _) is { } ahead && !VscMayPass(car, ahead) ? ahead : null;

    /// <summary>
    /// Held to <see cref="Physics.VscSpeed"/>: everyone under the VSC, everyone in a yellow sector (always, also behind the safety
    /// car), and the leader behind the safety car until the green flag.
    /// </summary>
    public bool SpeedLimited(Car car) => !car.InPitLane && State != RaceState.Countdown && (VscActive || InYellowSector(car) || HeldBySafetyCar(car));

    private bool HeldBySafetyCar(Car car) =>
        ScActive && !ScWaitsForLeader && !FlagOut && car == VscLeader &&
        (!SafetyCar.OnTrack || Track.SignedDelta(SafetyCar.Car.TrackS, car.TrackS) < Physics.ScWaitGap);

    /// <summary>
    /// VSC. Danger: a sector is yellow. Clear: the danger is gone, places gained are given back. Ending: green flag in a few seconds.
    /// SC. Leader: it waits for the leader, the others go past. Gather: the field closes up. WaveBy: lapped cars go past the
    /// leader. Extra: time for them to come round. In: it goes to the pits, green flag when the leader passes the line.
    /// </summary>
    private enum Phase { None, VscDanger, VscClear, VscEnding, ScLeader, ScGather, ScWaveBy, ScExtra, ScIn }

    private Phase _phase;
    private double _phaseSince;
    private double _vscEndAt;
    private bool _scTurnsIn; // far enough from the pit entry when it was called in

    /// <summary>Times the safety car was deployed in this race.</summary>
    public int ScCount { get; private set; }

    /// <summary>Times the VSC was deployed in this session.</summary>
    public int VscCount { get; private set; }

    /// <summary>
    /// Running order marked when the VSC came out, leader first. Cars that pit, stop or finish drop out; a car that
    /// (re)joins the track is added where it is then.
    /// </summary>
    private readonly List<Car> _vscOrder = new();

    /// <summary>Car that gained places under the VSC → the car (nearest behind it) it must let back past.</summary>
    private readonly Dictionary<Car, Car> _vscGiveBack = new();

    /// <summary>Car that gained places → the car it owes the nearest one to, and how long (s) it has had to give it back (<see cref="Physics.VscGiveBackTime"/>).</summary>
    private readonly Dictionary<Car, (Car To, double Time)> _vscOwed = new();

    /// <summary>Drive-through penalties given in this race.</summary>
    public int PenaltyCount { get; private set; }

    /// <summary>Seconds left to give the place back before the penalty.</summary>
    public double VscGiveBackTimeLeft(Car car) => Math.Max(0, Physics.VscGiveBackTime - _vscOwed.GetValueOrDefault(car).Time);

    /// <summary>Race time a car was last stopped or spun round on track.</summary>
    private double _vscDangerAt;

    /// <summary>Race time the danger under the VSC was gone.</summary>
    private double _vscOrderSince;

    /// <summary>
    /// Lapped cars waved by under this VSC (once each) → the whole laps the car was behind the leader then, or 0 once it
    /// has passed the leader on the road and so has a lap back.
    /// </summary>
    private readonly Dictionary<Car, int> _vscWaveBy = new();

    /// <summary>Lapped car that may overtake the queue and the leader now, to get a lap back.</summary>
    public bool VscWavedBy(Car car) => VscOrdering && !FlagOut && _vscWaveBy.TryGetValue(car, out var laps) && laps > 0;

    /// <summary><paramref name="car"/> is waved by and <paramref name="other"/> is a lap (or more) ahead of it in the race: passing it gains no place.</summary>
    public bool VscWavingPast(Car car, Car other) => VscWavedBy(car) && (other == SafetyCar.Car || other.Progress - car.Progress > Track.Length / 2);

    /// <summary>Waved-by cars on track that have not passed the leader yet: the VSC waits for them.</summary>
    private bool VscWaveByPending => _vscOrder.Any(VscWavedBy);

    private double _lastGiveBackMessage = double.NegativeInfinity;

    /// <summary>The car <paramref name="car"/> must let past to give back a place it gained under the VSC, or null. Nobody gives a place back while there is danger under the VSC, or in a yellow sector. It is the safety car itself for a leader that went past it.</summary>
    public Car? VscGiveBackTo(Car car) => VscOrdering && !InYellowSector(car) ? _vscGiveBack.GetValueOrDefault(car) : null;

    /// <summary>
    /// Under the VSC, <paramref name="car"/> may pass <paramref name="other"/> only when it is a hazard (stopped, spun:
    /// <see cref="Car.Hazard"/>) or limps on three wheels or, once
    /// the danger is gone, to take back a place it lost, to get past a finished car, or when it is
    /// waved by and <paramref name="other"/> is a lap (or more) ahead of it. A waved-by car is not passed back, unless it crawls.
    /// </summary>
    public bool VscMayPass(Car car, Car other)
    {
        if (other == SafetyCar.Car) return MayPassSafetyCar(car);
        if (other.Hazard || other.HasLostWheel) return true;
        if (!VscOrdering) return false;
        if (other.Finished || VscGiveBackTo(other) == car) return true;
        if (_vscGiveBack.ContainsKey(car)) return false;
        return VscWavingPast(car, other); // nobody else, not even past a lapped car
    }

    /// <summary>
    /// Everyone but the leader while the safety car waits for the leader; then only waved-by cars, and any car that is still between
    /// the safety car and the leader (it drives round to the back of the queue).
    /// </summary>
    private bool MayPassSafetyCar(Car car)
    {
        if (car.Finished || FlagOut || VscLeader is not { } leader) return true;
        if (car == leader) return false;
        return ScWaitsForLeader || VscWavedBy(car) || Track.SignedDelta(car.TrackS, leader.TrackS) is > 0 and < 200;
    }

    private static bool InVscOrder(Car c) => !c.Finished && !c.InPitLane && !c.Hazard && !c.Stranded && !c.HasLostWheel;

    private void SetPhase(Phase phase)
    {
        _phase = phase;
        _phaseSince = Time;
    }

    private double InPhase => Time - _phaseSince;

    /// <summary>
    /// Danger on the track: a hazard (<see cref="Car.Hazard"/>: stopped, spinning, stuck, out of fuel) or a car on three wheels turns its
    /// sector yellow. Everyone in a yellow sector is held to <see cref="Physics.VscSpeed"/>, in every session, whatever the menu says.
    /// </summary>
    private void UpdateSectors(double dt)
    {
        foreach (var c in Cars)
        {
            var racing = !c.Finished && !c.InPitLane;
            // Sliding backwards is not stopped. The timer always runs: stuck cars need it (gridlock).
            var stopped = racing && (c.Stranded || c.Velocity.Length < Physics.VscStopSpeed);
            c.StoppedTimer = stopped ? c.StoppedTimer + dt : 0;
        }

        for (var i = 0; i < _sectorClear.Length; i++) _sectorClear[i] += dt;
        var starting = !IsOpenSession && Time - GreenAt < Physics.YellowStartGrace;
        var danger = 0L; // one bit per sector
        foreach (var c in Cars)
        {
            var racing = !c.Finished && !c.InPitLane;
            // A real spin: turned more than 90° away from the direction of the track (a brief yaw kick from a bump does not count).
            var spunRound = racing && Vec2.Dot(c.Forward, Track.Tangents[c.TrackIndex]) < 0;
            c.Hazard = racing && (c.Stranded || c.StoppedTimer > Physics.HazardStopTime && (c.StoppedTimer > Physics.HazardWaitTime || !IsWaiting(c)) || spunRound || c.LostControl || c.EngineStopped ||
                                  c.Hazard && c.Velocity.Length < Physics.HazardClearSpeed);
            if (racing && !starting && (c.Hazard || c.HasLostWheel)) danger |= 1L << Track.SectorAt(c.TrackS);
        }

        for (var i = 0; i < _sectorClear.Length; i++)
        {
            if ((danger >> i & 1) != 0)
            {
                _sectorDanger[i] += dt;
                _sectorClear[i] = 0;
            }
            else if (!IsYellow(i)) _sectorDanger[i] = 0;
        }
    }

    /// <summary>
    /// Yellow sectors, virtual safety car and safety car.
    /// <para>VSC: comes out when a sector has been yellow for <see cref="Physics.VscYellowTime"/> s (<see cref="RaceSettings.Vsc"/> raises that, or
    /// switches it off). Everyone is held to <see cref="Physics.VscSpeed"/> until the green flag, so nobody closes up on the leader, and
    /// keeps its place. "VSC ending" follows <see cref="Physics.VscGreenDelay"/> s after the danger has gone, once places gained have been given back.</para>
    /// <para>SC (races only): comes out when a car has lost a wheel, and replaces the VSC. See <see cref="UpdateSafetyCar"/>.</para>
    /// </summary>
    private void UpdateVsc(double dt)
    {
        UpdateSectors(dt);
        var enabled = Settings.Vsc != VscSensitivity.None;
        var danger = AnyYellow;
        if (danger) _vscDangerAt = Time;

        var threeWheeled = Cars.FirstOrDefault(c => c.HasLostWheel && !c.Finished && !c.InPitLane);
        if (enabled && threeWheeled != null && !IsOpenSession && !FlagOut && (!ScActive || ScComingIn && !SafetyCar.OnTrack))
        {
            if (!Neutralised) MarkOrder();
            ScCount++;
            _vscWaveBy.Clear();
            SetPhase(Phase.ScLeader);
            Message($"SAFETY CAR ({(threeWheeled.IsPlayer ? "you" : threeWheeled.Name)} lost a wheel) - no overtaking", Color.FromRgb(255, 210, 40), 5);
        }
        else if (enabled && !Neutralised && _sectorDanger.Max() >= (Settings.Vsc == VscSensitivity.Less ? Physics.VscLessYellowTime : Physics.VscYellowTime))
        {
            MarkOrder();
            VscCount++;
            SetPhase(Phase.VscDanger);
            Message($"VIRTUAL SAFETY CAR (danger in sector {Array.IndexOf(_sectorDanger, _sectorDanger.Max()) + 1}) - no overtaking", Color.FromRgb(255, 210, 40), 4);
        }
        else if (danger && (_phase is Phase.VscClear or Phase.VscEnding))
        {
            SetPhase(Phase.VscDanger);
            Message("VSC: danger on track again", Color.FromRgb(255, 210, 40), 3);
        }

        UpdateScPasses();
        UpdateVscOrder();
        UpdateGiveBackPenalties(dt);
        UpdateWaveBy();

        switch (_phase)
        {
            case Phase.VscDanger when Time - _vscDangerAt >= Physics.VscClearTime:
                SetPhase(Phase.VscClear);
                _vscOrderSince = Time;
                break;
            case Phase.VscClear when Time - _vscDangerAt >= Physics.VscGreenDelay:
                if (!IsOpenSession && _vscGiveBack.Count > 0)
                {
                    if (Time - _vscOrderSince < Physics.VscOrderMaxTime) break;
                    AcceptOrder();
                }
                SetPhase(Phase.VscEnding);
                _vscEndAt = Time + Physics.VscEndingTime;
                Message("VSC ENDING - get ready", Color.FromRgb(255, 210, 40), 3);
                break;
            case Phase.VscEnding when !IsOpenSession && _vscGiveBack.Count > 0:
                SetPhase(Phase.VscClear);
                break;
            case Phase.VscEnding when Time >= _vscEndAt:
                GreenFlag();
                break;
        }

        UpdateSafetyCar(dt, danger || threeWheeled != null);

        foreach (var c in Cars)
        {
            var limited = SpeedLimited(c);
            c.KersBlocked = limited;
            c.SpeedCap = limited
                ? Math.Max(Physics.VscSpeed, Math.Min(c.SpeedCap, c.Speed + 1) - Physics.VscSlowRate * dt)
                : double.PositiveInfinity;
        }
    }

    /// <summary>
    /// The phases of the safety car: it waits in the pits until the leader is about to come past and goes out in front of it (others in between go past it), the field closes up, lapped cars are waved by
    /// (<see cref="WaveLappedCarsBy"/>), <see cref="Physics.VscWaveByExtraTime"/> s more for them, and it goes to the pits. The green flag comes when the
    /// leader passes the line after that. As long as there is danger it stays out, and yellow sectors keep their speed limit.
    /// </summary>
    private void UpdateSafetyCar(double dt, bool danger)
    {
        var leader = VscLeader;
        if (ScActive && FlagOut && !ScComingIn) SetPhase(Phase.ScIn); // the race ends behind it
        if (ScComingIn && !FlagOut && danger && SafetyCar.OnTrack)
        {
            SetPhase(Phase.ScGather);
            Message("SAFETY CAR STAYS OUT - danger on track", Color.FromRgb(255, 210, 40), 4);
        }

        var gap = leader == null || !SafetyCar.OnTrack ? double.NaN : Track.SignedDelta(SafetyCar.Car.TrackS, leader.TrackS); // how far the leader is behind it
        if (ScWaitsForLeader && SafetyCar.Parked && TimeToLeave(leader))
        {
            SafetyCar.Deploy();
            Message(leader == Player ? "SAFETY CAR COMES OUT in front of you - slow down and stay behind it" : "Safety car leaves the pits in front of the leader", Color.FromRgb(255, 210, 40), 4);
        }

        switch (_phase)
        {
            case Phase.ScLeader when gap is > 0 and < Physics.ScReachGap:
                SetPhase(Phase.ScGather);
                Message(leader == Player ? "You are behind the safety car: stay there while the field closes up" : $"{leader!.Name} leads behind the safety car: close up in order", Color.FromRgb(255, 210, 40), 4);
                break;
            case Phase.ScGather when !danger && (InPhase >= Physics.ScGatherMaxTime || _vscGiveBack.Count == 0 && FieldTogether()):
                var wavedBy = WaveLappedCarsBy();
                if (wavedBy.Count == 0)
                {
                    CallSafetyCarIn();
                    break;
                }
                SetPhase(Phase.ScWaveBy);
                Message(wavedBy.Contains(Player) ? "YOU ARE WAVED BY: pass the queue, the leader and the safety car to get a lap back"
                    : wavedBy.Count == 1 ? $"{wavedBy[0].Name} is waved by: let it pass" : $"{wavedBy.Count} lapped cars are waved by: let them pass", Color.FromRgb(255, 210, 40), 5);
                break;
            case Phase.ScWaveBy when !VscWaveByPending || InPhase >= Physics.VscWaveByMaxTime:
                foreach (var c in _vscWaveBy.Keys.ToList()) _vscWaveBy[c] = 0; // too late for the rest
                SetPhase(Phase.ScExtra);
                break;
            case Phase.ScExtra when !danger && InPhase >= Physics.VscWaveByExtraTime:
                CallSafetyCarIn();
                break;
            case Phase.ScIn when FlagOut:
                if (Cars.All(c => c.Finished)) EndNeutralisation(); // no passing up to the flag
                break;
            case Phase.ScIn when !SafetyCar.OnTrack:
                // In the pit lane: the leader brings the field to the line.
                if (leader == null || Track.SignedS(leader.TrackS) is >= 0 and var past && past < Track.Length / 4) GreenFlag();
                break;
        }

        if (ScComingIn && !_scTurnsIn) _scTurnsIn = Track.DistanceToPitEntry(SafetyCar.Car.TrackS) > Physics.ScInNotice;
        var speed = !ScWaitsForLeader && !FlagOut && gap is > Physics.ScWaitGap ? Physics.VscSpeed * 0.6 : double.PositiveInfinity;
        speed = Math.Min(speed, CrossingSpeedLimit(SafetyCar.Car, 4));
        var wasOnTrack = SafetyCar.OnTrack;
        SafetyCar.Update(dt, Cars, ScWaitsForLeader, !ScActive || ScComingIn && _scTurnsIn, speed, Physics.WetGripFactor(Weather.Wetness));
        if (wasOnTrack && !SafetyCar.OnTrack && ScActive && !FlagOut)
            Message(leader == Player ? "SAFETY CAR IS IN - you lead: green flag at the line" : "SAFETY CAR IS IN - no overtaking before the green flag", Color.FromRgb(255, 210, 40), 4);
    }

    private void CallSafetyCarIn()
    {
        SetPhase(Phase.ScIn);
        _scTurnsIn = false;
        Message("SAFETY CAR IN THIS LAP - get ready", Color.FromRgb(255, 210, 40), 4);
    }

    /// <summary>The running order is marked when the VSC or SC comes out; cars stopped on track are left out.</summary>
    private void MarkOrder()
    {
        ClearVscOrder();
        _vscWaveBy.Clear();
    }

    private void AcceptOrder()
    {
        Message("Places not given back - order accepted as it is", Color.FromRgb(255, 160, 60), 3);
        ClearVscOrder();
        UpdateVscOrder();
    }

    private void EndNeutralisation()
    {
        SetPhase(Phase.None);
        ClearVscOrder();
        Array.Clear(_sectorDanger);
    }

    private void GreenFlag()
    {
        EndNeutralisation();
        Message("GREEN FLAG - racing resumes", Color.FromRgb(80, 255, 80), 2.5);
    }

    /// <summary>
    /// Every car a lap or more behind the leader is waved by, once per safety car. It may overtake the queue, the leader and the safety car
    /// (<see cref="VscMayPass"/>), which puts it a lap less behind, and then drives round to the back of
    /// the queue. A car in the pits may do so when it comes out. Not after the chequered flag. Returns the cars waved by.
    /// </summary>
    private List<Car> WaveLappedCarsBy()
    {
        if (IsOpenSession || FlagOut || VscLeader is not { } leader) return new List<Car>();
        var lapped = Cars.Where(c => !c.Finished && leader.Progress - c.Progress >= Track.Length && !_vscWaveBy.ContainsKey(c)).ToList();
        foreach (var c in lapped) _vscWaveBy[c] = (int)((leader.Progress - c.Progress) / Track.Length);
        return lapped;
    }

    /// <summary>Waved-by cars that are past the leader on the road have their lap back.</summary>
    private void UpdateWaveBy()
    {
        if (VscLeader is not { } leader) return;
        foreach (var c in Cars)
        {
            if (!VscWavedBy(c) || leader.Progress - c.Progress > _vscWaveBy[c] * Track.Length - 8) continue;
            _vscWaveBy[c] = 0;
            if (c == Player) Message("YOU GOT YOUR LAP BACK - drive round and join the back of the queue", Color.FromRgb(80, 255, 80), 4);
        }
    }

    /// <summary>
    /// The whole field runs in one line behind the leader: nobody further than <see cref="Physics.ScQueueGap"/> m behind the next car on
    /// the road. Lapped cars and cars that have been in the pits count too; those in the pit lane now do not.
    /// </summary>
    private bool FieldTogether()
    {
        if (VscLeader is not { } leader) return true;
        var last = 0.0;
        foreach (var behind in _vscOrder.Select(c => Track.WrapS(leader.TrackS - c.TrackS)).Order())
        {
            if (behind - last > Physics.ScQueueGap) return false;
            last = behind;
        }
        return true;
    }

    /// <summary>The leader is about to come past the pits: the safety car goes now to come out just in front of it.</summary>
    private bool TimeToLeave(Car? leader)
    {
        if (leader == null) return false;
        var toExit = Track.WrapS(Track.PitReleaseS - leader.TrackS);
        // Far from the exit (a long pit exit road, as in Canada) its speed right now says little when it is in a slow corner.
        var seconds = toExit / Math.Max(leader.Speed, toExit > 400 ? Track.Definition.RaceSpeed : 30);
        var needed = SafetyCar.TimeToTrack;
        return seconds > needed + Physics.ScTooLateMargin && (seconds < needed + Physics.ScLeaveMargin || toExit < Track.PitReleaseS - Track.PitEntryS);
    }

    private void ClearVscOrder()
    {
        _vscOrder.Clear();
        _vscGiveBack.Clear();
        _vscOwed.Clear();
        _scPassed.Clear();
        _scPairs.Clear();
    }

    /// <summary>Behind the safety car: car → the lapped car it went past without being allowed to, and has to let past again.</summary>
    private readonly Dictionary<Car, Car> _scPassed = new();

    /// <summary>Pairs of cars close together on the road (first one behind), and whether the first may pass.</summary>
    private readonly Dictionary<(Car Behind, Car Ahead), bool> _scPairs = new();

    /// <summary>
    /// Nobody passes anybody behind the safety car. A place gained shows in the marked order; passing a car that is a lap
    /// (or more) down does not, so those passes are watched on the road.
    /// </summary>
    private void UpdateScPasses()
    {
        if (!ScActive || FlagOut)
        {
            _scPassed.Clear();
            _scPairs.Clear();
            return;
        }

        foreach (var (car, passed) in _scPassed.ToList())
            if (!InVscOrder(car) || !InVscOrder(passed) || VscWavedBy(passed) || Track.SignedDelta(passed.TrackS, car.TrackS) is > 0 or < -400)
                _scPassed.Remove(car);

        foreach (var a in Cars)
        foreach (var b in Cars)
        {
            if (a == b || a.Progress - b.Progress < Track.Length / 2) continue; // only a car that is laps ahead of b
            var pair = (a, b);
            var ahead = Track.SignedDelta(b.TrackS, a.TrackS); // b is this far in front on the road
            if (!InVscOrder(a) || !InVscOrder(b) || Math.Abs(ahead) > 40) _scPairs.Remove(pair);
            else if (ahead > 3) _scPairs[pair] = VscMayPass(a, b);
            else if (_scPairs.TryGetValue(pair, out var allowed))
            {
                if (VscMayPass(a, b)) _scPairs[pair] = allowed = true;
                if (ahead > -5) continue;
                _scPairs.Remove(pair);
                if (!allowed && !VscWavedBy(b)) _scPassed[a] = b;
            }
        }
    }

    /// <summary>
    /// A car that has not given a place back within <see cref="Physics.VscGiveBackTime"/> s (counted per place, only once the track is
    /// clear) gets a drive-through penalty and keeps the place. The time stands still in a yellow sector, and while it has slowed down to let the other car
    /// past and that one does not come.
    /// </summary>
    private void UpdateGiveBackPenalties(double dt)
    {
        if (!VscOrdering) return;
        List<Car>? late = null;
        foreach (var car in Cars)
        {
            if (!_vscGiveBack.TryGetValue(car, out var to))
            {
                _vscOwed.Remove(car);
                continue;
            }

            var time = _vscOwed.TryGetValue(car, out var owed) && (owed.To == to || _vscOrder.Contains(owed.To) && owed.To.Progress < car.Progress)
                ? owed.Time
                : 0; // the first place, or the next one after giving one back
            var waiting = InYellowSector(car) || car.Speed <= Physics.VscGiveBackSpeed + 2 && to.Speed <= car.Speed + 1;
            if (!waiting) time += dt;
            _vscOwed[car] = (to, time);
            if (time >= Physics.VscGiveBackTime) (late ??= new List<Car>()).Add(car);
        }

        if (late == null) return;
        foreach (var car in late)
        {
            var to = _vscOwed[car].To;
            _vscOwed.Remove(car);
            _scPassed.Remove(car);
            if (to == SafetyCar.Car) SetPhase(Phase.ScLeader); // it is a lap ahead of the safety car now
            else _vscOrder.Remove(car); // put back in where it is now: it pays with the penalty instead
            GiveDriveThrough(car, 1, to == SafetyCar.Car ? "overtook the safety car" : $"place not given back to {to.Name}", "for not giving the place back");
        }
        UpdateVscOrder();
    }

    /// <param name="why">For the message on the screen.</param>
    /// <param name="reason">For the engineer ("We have a drive-through penalty, ...").</param>
    public void GiveDriveThrough(Car car, int count, string why, string reason)
    {
        car.DriveThroughs += count;
        car.DriveThroughReason = reason;
        PenaltyCount += count;
        Message(car.IsPlayer
                ? $"{(count > 1 ? $"{count} DRIVE-THROUGH PENALTIES" : "DRIVE-THROUGH PENALTY")} - {why}. Serve it under the green flag"
                : $"{car.Name}: drive-through penalty ({why})",
            car.IsPlayer ? Color.FromRgb(255, 80, 80) : Color.FromRgb(255, 160, 60), car.IsPlayer ? 6 : 4);
    }

    /// <summary>Corner cutting: time gained off the track, to be given back.</summary>
    public TrackLimits Limits => _limits ??= new TrackLimits(this);

    private TrackLimits? _limits;

    /// <summary>
    /// Under the VSC: which cars are ahead of a car they were behind when it came out, and must give the place back.
    /// Each one lets back past the nearest of those cars first. The player is told about it.
    /// </summary>
    private void UpdateVscOrder()
    {
        _vscGiveBack.Clear();
        if (!Neutralised) return;
        _vscOrder.RemoveAll(c => !InVscOrder(c)); // pitted, stopped or finished since: out of the order
        foreach (var c in Cars)
        {
            // Just marked, or back on track: takes the place where it is now.
            if (!InVscOrder(c) || c.Velocity.Length < Physics.VscStopSpeed || _vscOrder.Contains(c)) continue;
            var at = _vscOrder.FindIndex(o => o.Progress < c.Progress);
            if (at < 0) at = _vscOrder.Count;
            _vscOrder.Insert(at, c);
        }
        for (var j = 1; j < _vscOrder.Count; j++)
        {
            var b = _vscOrder[j];
            Car? to = null;
            for (var i = 0; i < j; i++)
            {
                var a = _vscOrder[i]; // was ahead of b
                if (b.Progress > a.Progress && (to == null || a.Progress > to.Progress)) to = a;
            }
            if (to != null) _vscGiveBack[b] = to;
        }

        // Went past a lapped car behind the safety car: no place gained in the race, but it goes back as well.
        foreach (var (car, passed) in _scPassed)
            if (!_vscGiveBack.ContainsKey(car) && _vscOrder.Contains(car)) _vscGiveBack[car] = passed;

        // The leader went past the safety car.
        if (ScActive && !ScWaitsForLeader && !FlagOut && SafetyCar.OnTrack && VscLeader is { } leader &&
            Track.SignedDelta(leader.TrackS, SafetyCar.Car.TrackS) is > 4 and < 400) _vscGiveBack[leader] = SafetyCar.Car;

        if (Player.Ai != null || IsOpenSession || Time - _lastGiveBackMessage < (VscOrdering ? 3 : 8)) return;
        if (_vscGiveBack.TryGetValue(Player, out var owed))
        {
            _lastGiveBackMessage = Time;
            Message(VscOrdering
                ? $"{(ScActive ? "SC" : "VSC")}: {(owed == SafetyCar.Car ? "you are ahead of the safety car" : "no overtaking")} - slow down and let {owed.Name} back past, {Math.Ceiling(VscGiveBackTimeLeft(Player)):0}s to a penalty"
                : $"VSC: no overtaking - you give the place back to {owed.Name} once the track is clear", Color.FromRgb(255, 160, 60), 3);
        }
        else if (VscOrdering && _vscGiveBack.FirstOrDefault(kv => kv.Value == Player).Key is { } giver)
        {
            _lastGiveBackMessage = Time;
            Message($"{(ScActive ? "SC" : "VSC")}: {giver.Name} gives your place back - pass it", Color.FromRgb(255, 210, 40), 3);
        }
    }

    /// <summary>
    /// Barriers: a car whose body reaches a wall is pushed back out of it. The speed into the wall is lost (and
    /// damages the car); the car keeps sliding along the wall with what is left, turned parallel to it.
    /// </summary>
    private void HitWalls(Car car)
    {
        var t = Track;
        if (car.InPitLane) return;
        const double axle = 1.3;
        var nrm = t.Normals[car.TrackIndex];
        var reachAlong = axle * Math.Abs(Vec2.Dot(car.Forward, nrm)) + Physics.CarRadius;
        foreach (var side in new[] { -1, 1 })
        {
            var wall = t.WallAt(car.TrackIndex, side);
            if (double.IsNaN(wall)) continue;
            var pen = side * car.Lateral + reachAlong - Math.Abs(wall);
            if (pen <= -0.3) continue;
            if (pen > 2.5 && t.Definition.WallSections.Length > 0) continue; // came round the end of a wall: behind it, not in it
            var newContact = Time - car.LastWallContact > 0.5;
            car.LastWallContact = Time; // touching, or resting right against it
            if (pen <= 0) continue;
            HitWall(car, nrm * side, t.WallsHaveEnds ? Math.Min(pen, MaxWallPush) : pen, newContact);
        }

        // The pit walls: solid all round, whichever side the car is on.
        foreach (var line in t.PitWalls)
        {
            if (line.Nearest(car.Position, 4) is not { } nearest) continue;
            var away = nearest - car.Position;
            if (away.Length < 1e-6) continue;
            var n = away.Normalized();
            var pen = axle * Math.Abs(Vec2.Dot(car.Forward, n)) + Physics.CarRadius + Track.WallThickness / 2 - away.Length;
            if (pen <= -0.3) continue;
            var newContact = Time - car.LastWallContact > 0.5;
            car.LastWallContact = Time;
            if (pen > 0) HitWall(car, n, Math.Min(pen, MaxWallPush), newContact);
        }
    }

    /// <summary>A car that ran into the end of a wall is pushed aside by at most this much (m) per step, not moved there at once; more than a car drives in one.</summary>
    private const double MaxWallPush = 0.7;

    /// <summary>The car is <paramref name="pen"/> metres into a wall that lies in direction <paramref name="n"/>: out again, bounce or scrape, damage.</summary>
    private void HitWall(Car car, Vec2 n, double pen, bool newContact)
    {
        const double axle = 1.3;
        car.Position -= n * pen;
        car.Lateral -= Vec2.Dot(n, Track.Normals[car.TrackIndex]) * pen;
        var vn = Vec2.Dot(car.Velocity, n);
        if (vn <= 0) return;
        var vt = car.Velocity - n * vn;
        if (vn < Physics.ReboundMinImpact)
        {
            // Glancing: scrape along the wall, turned parallel to it.
            if (vt.Length > 2 && !car.LostControl && !car.InReverse) car.Heading = vt.Angle;
            car.SetVelocity(vt * Physics.WallScrape);
        }
        else
        {
            // A real hit: bounce off, and the corner that hit the wall spins the car.
            var corner = car.Forward * (axle * Math.Sign(Vec2.Dot(car.Forward, n))) + n * Physics.CarRadius;
            car.ApplyImpact(-n * (vn * (1 + Physics.WallRestitution)) - vt * (1 - Physics.WallScrape), corner);
        }
        if (newContact && vn > 2) ContactStarted?.Invoke(car, car, vn);
        var hit = Math.Min(Physics.MaxDamagePerHit, Physics.WallDamageFactor * Physics.ImpactDamage(vn));
        if (hit <= 0) return;
        car.Damage = Math.Min(1, car.Damage + hit);
        if (car.IsPlayer && Time - _lastDamageMessage > 1.0)
        {
            _lastDamageMessage = Time;
            Message($"Into the wall! Damage {car.Damage * 100:0}% (-{car.Damage * Physics.DamageTopSpeedLoss * 100:0.0}% top speed)",
                hit > 0.1 ? Color.FromRgb(255, 70, 70) : Color.FromRgb(255, 160, 60), 3);
        }
        CheckWheelLoss(car, n, hit);
    }

    /// <summary>Wheels torn off in this race that are still rolling or lying around (only for show: the cars do not hit them).</summary>
    public List<LooseWheel> LooseWheels { get; } = new();

    /// <summary>Wheels lost by all cars in this race.</summary>
    public int WheelsLost { get; private set; }

    /// <summary>
    /// A big hit (<see cref="Physics.WheelLossHit"/>) that leaves the car badly damaged (<see cref="Physics.WheelLossDamage"/>)
    /// tears off the wheel nearest to it. <paramref name="toImpact"/> points from the car to what it hit.
    /// </summary>
    private void CheckWheelLoss(Car car, Vec2 toImpact, double hit)
    {
        if (hit < Physics.WheelLossHit || car.Damage < Physics.WheelLossDamage || car.HasLostWheel || car.InPitLane) return;
        var front = Vec2.Dot(toImpact, car.Forward) >= 0;
        var right = Vec2.Dot(toImpact, car.Forward.Perp) >= 0;
        car.LostWheel = front
            ? right ? WheelPosition.FrontRight : WheelPosition.FrontLeft
            : right ? WheelPosition.RearRight : WheelPosition.RearLeft;
        WheelsLost++;
        var side = car.Forward.Perp * (right ? 1 : -1);
        LooseWheels.Add(new LooseWheel
        {
            Position = car.Position + car.Forward * (front ? 1.35 : -1.5) + side * 0.925,
            Velocity = car.Velocity * 0.9 - toImpact.Normalized() * 5 + car.Forward * 3,
            Angle = car.Heading,
            TrackIndex = car.TrackIndex,
            LostAt = Time
        });
        Message(car.IsPlayer
                ? "WHEEL LOST! Limp to the pits, or stop and press G for the tow"
                : $"{car.Name} has lost a wheel!",
            car.IsPlayer ? Color.FromRgb(255, 70, 70) : Color.FromRgb(255, 160, 60), 4);
    }

    private void UpdateLooseWheels(double dt)
    {
        LooseWheels.RemoveAll(w => Time - w.LostAt > Physics.LooseWheelTime);
        foreach (var w in LooseWheels)
        {
            var speed = w.Velocity.Length;
            if (speed < 0.1) continue;
            w.Position += w.Velocity * dt;
            w.Velocity *= Math.Max(0, 1 - 6 * dt / speed);
            w.Angle += speed * 0.25 * dt;
            foreach (var line in Track.PitWalls)
            {
                if (line.Nearest(w.Position, 0.9) is not { } q || (q - w.Position).Length < 1e-6) continue;
                var toWall = (q - w.Position).Normalized();
                var speedIn = Vec2.Dot(w.Velocity, toWall);
                if (speedIn > 0) w.Velocity -= toWall * (speedIn * 1.5);
            }

            w.TrackIndex = Track.FindNearest(w.Position, w.TrackIndex);
            var (_, lateral) = Track.Project(w.Position, w.TrackIndex);
            var side = lateral < 0 ? -1 : 1;
            var wall = Track.WallAt(w.TrackIndex, side);
            if (double.IsNaN(wall) || Math.Abs(lateral) + 0.4 <= Math.Abs(wall) || Track.WallsHaveEnds && Math.Abs(lateral) > Math.Abs(wall) + 1.5) continue; // (behind it)
            var n = Track.Normals[w.TrackIndex] * side;
            w.Position -= n * (Math.Abs(lateral) + 0.4 - Math.Abs(wall));
            var into = Vec2.Dot(w.Velocity, n);
            if (into > 0) w.Velocity -= n * (into * 1.5);
        }
    }

    /// <summary>Less than a lap to go: a crippled car may as well limp to the flag.</summary>
    public bool OnFinalLap(Car car) => !IsOpenSession && EstimateRemainingDistance(car) < Track.Length;

    /// <summary>The car's next tow holds it in the box for this many times the drive there: more after every tow it has had.</summary>
    public static double TowFactor(Car car) => Physics.TowPenaltyFactor + Physics.TowPenaltyStep * car.Tows;

    /// <summary>
    /// A car on three wheels: is it quicker to stop and call it than to limp on to the pits (or
    /// to the finish, when that comes first)?
    /// </summary>
    public bool TowPaysOff(Car car)
    {
        var drive = TimeToPitBox(car, car.TrackS, out var distance);
        var lane = distance - Track.DistanceToPitEntry(car.TrackS);
        var limp = OnFinalLap(car)
            ? EstimateRemainingDistance(car) / Physics.WheelLossLimpSpeed
            : (distance - lane) / Physics.WheelLossLimpSpeed + lane / Physics.PitSpeedLimit;
        const double stopping = 4;
        return stopping + Physics.TowDelay + TowFactor(car) * drive < limp;
    }

    /// <summary>
    /// A car crawling against a wall or another car for a while, or stopped out of fuel, is stranded.
    /// Nobody puts it back on the track: its driver reverses out (<see cref="Car.Reverse"/>, <see cref="AiDriver.Recover"/>) or calls the
    /// tow (<see cref="RequestTow"/>). It is no longer stranded once it drives freely. A car out of fuel cannot go on: only the tow helps.
    /// </summary>
    private void UpdateStranded(Car car, double dt)
    {
        // Also once the player has finished (State is Finished then): the others are still racing.
        if (car.InPitLane || State == RaceState.Countdown)
        {
            car.StuckTimer = 0;
            return;
        }

        if (car.Stranded)
        {
            var waited = Time - car.StrandedAt;
            if (car.TowRequested)
            {
                if (Time - car.TowCalledAt >= Physics.TowDelay) TowToPit(car);
                return;
            }

            if (car.Speed > Physics.FreeSpeed && !IsTouching(car))
            {
                car.Stranded = false; // free again
                car.StuckTimer = car.StoppedTimer = 0;
            }
            else if (car.Ai != null && !car.Finished && (car.Fuel <= 0 || car.HasLostWheel || car.Damage >= Physics.AiTowDamage || waited > Physics.AiTowAfter))
                RequestTow(car);
            return;
        }

        var atWall = Time - car.LastWallContact < 1.0;
        var atCar = Time - car.LastCarContact < 1.0;
        var dry = car.EngineStopped;
        car.StuckTimer = (atWall || atCar || dry) && car.Velocity.Length < Physics.StuckSpeed ? car.StuckTimer + dt : 0;
        var gridlocked = car.Ai != null && car.StoppedTimer > Physics.GridlockTime;
        if (car.StuckTimer < Physics.StuckTime && !gridlocked) return;
        Strand(car);
        if (dry)
            Message(car.IsPlayer
                    ? "OUT OF FUEL - the engine has stopped. Press G to call the tow"
                    : $"{car.Name} has run out of fuel",
                car.IsPlayer ? Color.FromRgb(255, 80, 80) : Color.FromRgb(255, 210, 40), 4);
        else if (car.IsPlayer)
            Message("STUCK - hold the brake key to reverse out, or press G for the tow",
                Color.FromRgb(255, 80, 80), 4);
        else if (car.Ai != null && !car.HasLostWheel && car.Damage < Physics.AiTowDamage)
            Message(gridlocked && !atCar && !atWall ? $"{car.Name} is stopped on track" : atCar ? $"{car.Name} is stuck with {car.LastCarContactWith?.Name ?? "another car"}" : $"{car.Name} is stuck in the wall",
                Color.FromRgb(255, 210, 40), 3);
    }

    private void Strand(Car car)
    {
        car.Stranded = true;
        car.StrandedAt = Time;
        car.StuckTimer = 0;
        if (!car.Finished) car.GhostTimer = 0; // a solid obstacle: the others are warned and have to drive around it
    }

    /// <summary>
    /// The driver calls the tow: stuck, too damaged to go on, or out of fuel. Only with the car (almost) stopped
    /// on the track. The car is stranded meanwhile (calling the tow does not bring out the VSC by itself); it is moved to its pit box after <see cref="Physics.TowDelay"/>.
    /// </summary>
    public void RequestTow(Car car)
    {
        if (car.TowRequested || car.Finished || car.InPitLane || State == RaceState.Countdown) return;
        if (!car.Stranded && car.Velocity.Length > Physics.TowRequestSpeed)
        {
            if (car.IsPlayer) Message("Stop the car first to call the tow (G)", Color.FromRgb(255, 160, 60), 2);
            return;
        }

        if (!car.Stranded) Strand(car);
        car.TowRequested = true;
        car.TowCalledAt = Time;
        var why = car.Fuel <= 0 ? "out of fuel" : car.HasLostWheel ? "lost a wheel" : car.Damage >= 0.5 ? $"{car.Damage * 100:0}% damage" : "stuck";
        Message(car.IsPlayer
                ? $"TOW called - to your pit box in {Physics.TowDelay:0}s, plus {TowFactor(car):0.##}x the drive there as a penalty"
                : $"{car.Name} calls the tow ({why})",
            car.IsPlayer ? Color.FromRgb(255, 160, 60) : Color.FromRgb(255, 210, 40), 3);
    }

    /// <summary>G: the player calls the tow.</summary>
    public void RequestPlayerTow()
    {
        if (Paused || Player.Ai != null) return;
        if (Player.InPitLane || Player.Finished || State != RaceState.Running) return;
        if (Player.TowRequested)
        {
            Message($"Tow in: {Math.Max(0, Physics.TowDelay - (Time - Player.TowCalledAt)):0}s", Color.FromRgb(255, 160, 60), 2);
            return;
        }
        RequestTow(Player);
    }

    /// <summary>Times a car was towed in this race.</summary>
    public int TowCount { get; private set; }

    /// <summary>
    /// Seconds <paramref name="car"/> would need from lap distance <paramref name="s"/> to its pit box: to the pit
    /// entry at its race pace, then down the pit lane at the limiter. Also returns that distance along the lap.
    /// </summary>
    public double TimeToPitBox(Car car, double s, out double distance)
    {
        var boxS = Track.PitBoxS(PitBoxOf(car));
        var toEntry = Track.DistanceToPitEntry(s);
        var lane = Math.Max(0, boxS - Track.PitEntryS);
        distance = toEntry + lane;
        var lap = !double.IsNaN(car.BestLap) ? car.BestLap
            : Cars.Where(c => !double.IsNaN(c.BestLap)).Select(c => c.BestLap).DefaultIfEmpty(Track.Length / 40).Average();
        return toEntry / (Track.Length / lap) + lane / Physics.PitSpeedLimit;
    }

    /// <summary>
    /// The car is moved to its pit box at once. The penalty: it waits there <see cref="TowFactor"/>
    /// times the time it would have needed to drive there, then gets a normal pit stop (fuel, tyres, repairs). Its race
    /// distance moves on to the box; if that is past the line, the lap is completed only when that time has passed, and it
    /// is not timed.
    /// </summary>
    private void TowToPit(Car car)
    {
        car.PitBox = PitBoxOf(car);
        var drive = TimeToPitBox(car, car.TrackS, out var distance);
        car.TowedFrom = car.Progress;
        var progress = car.Progress + distance;
        car.PlaceAt(Track, Track.PitBoxS(car.PitBox), Track.PitBoxLateral, progress);
        car.UntimedUntil = progress;
        car.Stranded = false;
        car.TowRequested = false;
        car.StuckTimer = 0;
        car.LastWallContact = car.LastCarContact = double.NegativeInfinity;
        car.GhostTimer = 0;
        car.DrsAllowed = false;
        car.BlueFlagFor = null;
        car.LapValid = false;
        car.Pit = PitPhase.TowPenalty;
        car.PitTimer = 0;
        var factor = TowFactor(car);
        car.TowPenaltyTime = Math.Max(1, factor * drive);
        // The crew has been getting ready since the tow was called.
        car.Tows++;
        TowCount++;
        Message(car.IsPlayer
                ? $"TOWED TO THE PITS - {car.TowPenaltyTime:0.0}s ({factor:0.##}x the {drive:0.0}s drive), then the crew takes over"
                : $"{car.Name} towed to the pits: {car.TowPenaltyTime:0}s",
            car.IsPlayer ? Color.FromRgb(255, 80, 80) : Color.FromRgb(255, 160, 60), 4);
    }

    /// <summary>Out of fuel, or waiting for the tow.</summary>
    private static void HoldStill(Car car)
    {
        car.Reverse = false;
        car.Throttle = 0;
        car.Brake = 1;
        car.Steer = 0;
        car.DrsRequested = false;
    }

    /// <summary>The nearest stranded car (other than <paramref name="car"/>) ahead within <paramref name="range"/> m, or alongside.</summary>
    public Car? StrandedAhead(Car car, double range, out double gap) => NearestAhead(car, range, o => o.Stranded, out gap);

    /// <summary>The same for a car to drive around: stranded or, under the VSC, any hazard that is (nearly) stopped.</summary>
    public Car? ObstacleAhead(Car car, double range, out double gap) => NearestAhead(car, range, IsObstacle, out gap);

    /// <summary>Stopped behind another slow car, not the cause of the trouble.</summary>
    private bool IsWaiting(Car car) => NearestAhead(car, 25, o => o.Velocity.Length < Physics.HazardClearSpeed && Track.SignedDelta(o.TrackS, car.TrackS) > 3, out _) != null;

    public bool IsObstacle(Car car) => !car.InPitLane && (car.Stranded || (Neutralised || InYellowSector(car)) && car.Hazard && car.Velocity.Length < Physics.HazardClearSpeed);

    private Car? NearestAhead(Car car, double range, Func<Car, bool> counts, out double gap)
    {
        Car? found = null;
        gap = double.PositiveInfinity;
        if (car.InPitLane) return null;
        foreach (var o in Cars)
        {
            if (o == car || o.InPitLane || !counts(o)) continue;
            var ds = Track.SignedDelta(o.TrackS, car.TrackS);
            if (ds < -6 || ds > range || ds >= gap) continue;
            gap = ds;
            found = o;
        }

        return found;
    }

    /// <summary>Double yellow for the player: a stranded car ahead (null if none) and how far ahead it is (m).</summary>
    public Car? PlayerStuckCarAhead { get; private set; }

    public double PlayerStuckCarGap { get; private set; }

    private void UpdateStuckCarWarning()
    {
        var p = Player;
        var gap = double.NaN;
        PlayerStuckCarAhead = p.Finished || p.Stranded ? null : StrandedAhead(p, Physics.StuckCarWarningDistance, out gap);
        PlayerStuckCarGap = PlayerStuckCarAhead != null ? Math.Max(0, gap) : double.NaN;
    }

    private void ResolveCollisions()
    {
        foreach (var c in Cars) c.LastVelocity = c.Velocity; // before any impact: tells who drove into whom

        // Each car is approximated by two circles (front and rear axle).
        const double r = Physics.CarRadius;
        const double axle = 1.3;
        for (var i = 0; i < Cars.Count; i++)
        {
            var a = Cars[i];
            if (a.InPitLane || a.GhostTimer > 0) continue;
            for (var j = i + 1; j < Cars.Count; j++)
            {
                var b = Cars[j];
                if (b.InPitLane || b.GhostTimer > 0) continue;
                if ((b.Position - a.Position).LengthSquared > 49) continue;
                // Close in space but far apart along the lap: different levels at a crossover bridge.
                // (At a level crossing they do collide.)
                if (Track.HasBridge && Math.Abs(Track.SignedDelta(a.TrackS, b.TrackS)) > 40) continue;
                var impact = -1.0;
                foreach (var oa in new[] { -axle, axle })
                foreach (var ob in new[] { -axle, axle })
                    impact = Math.Max(impact, ResolvePair(a, b, oa, ob, r));
                if (impact >= 0) RegisterContact(a, b, impact);
            }

            // The safety car does not give way: it is back on its path in the next step.
            if (SafetyCar.OnTrack && (SafetyCar.Car.Position - a.Position).LengthSquared < 49 &&
                (!Track.HasBridge || Math.Abs(Track.SignedDelta(a.TrackS, SafetyCar.Car.TrackS)) < 40))
                foreach (var oa in new[] { -axle, axle })
                foreach (var ob in new[] { -axle, axle })
                    ResolvePair(a, SafetyCar.Car, oa, ob, r);
        }
    }

    // Last time each pair of cars was touching: a contact (one hit or a long rub) only counts once.
    private readonly Dictionary<(int, int), double> _contactSeen = new();
    private readonly Dictionary<(int, int), double> _contactPeak = new();

    /// <summary>Raised once when two cars start touching (for the contact sound): the cars and the impact speed (m/s).</summary>
    public event Action<Car, Car, double>? ContactStarted;

    /// <summary>Bodywork damage: the hardest impact of a contact counts, sustained rubbing adds nothing more.</summary>
    private void RegisterContact(Car a, Car b, double impact)
    {
        a.LastCarContact = b.LastCarContact = Time;
        a.LastCarContactWith = b;
        b.LastCarContactWith = a;
        var key = (Math.Min(a.Number, b.Number), Math.Max(a.Number, b.Number));
        var newContact = !_contactSeen.TryGetValue(key, out var seen) || Time - seen > 0.5;
        _contactSeen[key] = Time;
        if (newContact) ContactStarted?.Invoke(a, b, impact);
        var peak = newContact ? 0 : _contactPeak.GetValueOrDefault(key);
        if (impact <= peak) return;
        _contactPeak[key] = impact;

        if (newContact) HoldGrudge(a, b, impact);

        // Only the part of this impact harder than anything already counted for this contact.
        var hit = Physics.ImpactDamage(impact) - Physics.ImpactDamage(peak);
        if (hit <= 0) return;
        a.Damage = Math.Min(1, a.Damage + hit);
        b.Damage = Math.Min(1, b.Damage + hit);
        var fullHit = Physics.ImpactDamage(impact); // the contact as a whole, not just the last bit of it
        CheckWheelLoss(a, b.Position - a.Position, fullHit);
        CheckWheelLoss(b, a.Position - b.Position, fullHit);
        if ((a.IsPlayer || b.IsPlayer) && a.Damage + b.Damage > 0 && Time - _lastDamageMessage > 1.5 && (newContact || hit > 0.02))
        {
            _lastDamageMessage = Time;
            var p = a.IsPlayer ? a : b;
            var other = a.IsPlayer ? b : a;
            Message($"Contact with {other.Name}! Damage {p.Damage * 100:0}% (-{p.Damage * Physics.DamageTopSpeedLoss * 100:0.0}% top speed)",
                hit > 0.1 ? Color.FromRgb(255, 70, 70) : Color.FromRgb(255, 160, 60), 3);
        }
    }

    /// <summary>
    /// A hard contact: the driver who was hit remembers who did it. To blame is the car that was moving towards the other
    /// one clearly faster (a dive from behind, a swerve, a T-bone); when both were at it, nobody is.
    /// </summary>
    private void HoldGrudge(Car a, Car b, double impact)
    {
        if (impact < Physics.GrudgeMinImpact) return;
        var n = (b.Position - a.Position).Normalized();
        var (fromA, fromB) = (Vec2.Dot(a.LastVelocity, n), -Vec2.Dot(b.LastVelocity, n));
        if (Math.Abs(fromA - fromB) < Physics.GrudgeBlameMargin) return;
        var (guilty, victim) = fromA > fromB ? (a, b) : (b, a);
        var before = victim.GrudgeAgainst(guilty);
        victim.AddGrudge(guilty, Math.Max(Physics.GrudgeMin, Physics.GrudgePerSpeed * (impact - Physics.GrudgeMinImpact)));
        if (guilty == Player && Player.Ai == null && victim.Ai != null && before < Physics.GrudgeRival &&
            victim.GrudgeAgainst(guilty) >= Physics.GrudgeRival)
            Radio.RivalAngry(victim);
    }

    private double _lastDamageMessage = -10;

    /// <summary>Pushes two touching circles apart; returns the closing speed of the contact (0 if separating), -1 if not touching.</summary>
    private static double ResolvePair(Car a, Car b, double offA, double offB, double r)
    {
        var pa = a.Position + a.Forward * offA;
        var pb = b.Position + b.Forward * offB;
        var d = pb - pa;
        var distSq = d.LengthSquared;
        if (distSq >= 4 * r * r || distSq < 1e-6) return -1;
        var dist = Math.Sqrt(distSq);
        var n = d / dist;
        var overlap = 2 * r - dist;
        a.Position -= n * (overlap / 2);
        b.Position += n * (overlap / 2);

        var rel = Vec2.Dot(b.Velocity - a.Velocity, n);
        if (rel >= 0) return 0;
        var closing = -rel;
        if (closing < Physics.BounceMinClosing)
        {
            // Just rubbing: inelastic impulse along the contact normal, projected back onto each car's heading.
            var va = a.Velocity + n * (rel * 0.6);
            var vb = b.Velocity - n * (rel * 0.6);
            a.SetSpeedAlong(Vec2.Dot(va, a.Forward));
            b.SetSpeedAlong(Vec2.Dot(vb, b.Forward));
        }
        else
        {
            // A real contact: the cars bounce apart (always noticeably), and a hard blow off the centre line spins them.
            var separation = Math.Max(Physics.CarRestitution * closing, Math.Min(Physics.CarMinBounce, 3 * closing));
            var j = (closing + separation) / 2; // velocity change of each car along the contact normal
            var spin = closing >= Physics.SpinMinImpact;
            a.ApplyImpact(n * -j, spin ? a.Forward * offA + n * r : Vec2.Zero);
            b.ApplyImpact(n * j, spin ? b.Forward * offB - n * r : Vec2.Zero);
        }
        var damage = Math.Max(0, Math.Abs(rel) - 6) * 0.004; // only real impacts hurt the tyres
        a.TyreWear = Math.Min(1, a.TyreWear + damage);
        b.TyreWear = Math.Min(1, b.TyreWear + damage);
        return -rel;
    }

    private void UpdateStandings()
    {
        if (IsOpenSession)
        {
            Standings = Cars
                .OrderBy(c => c.Disqualified ? 2 : double.IsNaN(c.BestLap) ? 1 : 0)
                .ThenBy(c => double.IsNaN(c.BestLap) ? c.Number : c.BestLap)
                .ToList();
            return;
        }

        // Race classification: distance first (laps, then position on the lap); finishers on the same lap by
        // finish time. A lapped car that takes the flag just before you is still a lap behind.
        Standings = Cars
            .OrderBy(c => c.Disqualified)
            .ThenByDescending(ClassifiedDistance)
            .ThenBy(c => c.Finished ? c.FinishTime : double.MaxValue)
            .ToList();
    }

    /// <summary>
    /// Race distance that counts for the classification: frozen at the line once a car has finished, and where the
    /// car got stuck while it serves a tow penalty.
    /// </summary>
    public double ClassifiedDistance(Car c) =>
        c.Finished && !IsOpenSession ? c.FinishLaps * Track.Length
        : c.Pit == PitPhase.TowPenalty ? c.TowedFrom
        : c.Progress;

    /// <summary>Laps completed for the classification (not counting the cool-down lap).</summary>
    public int ClassifiedLaps(Car c) => Math.Max(0, c.Finished && !IsOpenSession ? c.FinishLaps : c.LapsCompleted);

    /// <summary>The lap a car is on (1-based); for finishers, the laps they completed.</summary>
    public int CurrentLap(Car c) => c.Finished && !IsOpenSession ? c.FinishLaps : Math.Max(1, c.LapsCompleted + 1);

    /// <summary>Whole laps between two cars by classified distance (positive: <paramref name="a"/> is ahead).</summary>
    private int LapsBetween(Car a, Car b) =>
        a.Finished && b.Finished ? a.FinishLaps - b.FinishLaps : (int)Math.Truncate((ClassifiedDistance(a) - ClassifiedDistance(b)) / Track.Length);

    public int PositionOf(Car car) => Standings.IndexOf(car) + 1;

    /// <summary>
    /// Time gap of <paramref name="car"/> to <paramref name="to"/>: negative when it is ahead, positive when behind.
    /// Measured as the time between both cars passing the same point. NaN when not known yet.
    /// </summary>
    public double TimeGap(Car car, Car to)
    {
        if (car == to || State == RaceState.Countdown) return double.NaN;
        if (car.Finished && to.Finished && car.FinishLaps == to.FinishLaps) return car.FinishTime - to.FinishTime;
        var dc = ClassifiedDistance(car);
        var dt = ClassifiedDistance(to);
        return dc >= dt
            ? -(Time - car.TimeAtProgress(dt))
            : Time - to.TimeAtProgress(dc);
    }

    /// <summary>Standings text relative to <paramref name="to"/> (the player or the leader): "-1.4" (ahead), "+0.8" (behind), or whole laps.</summary>
    public string TimeGapText(Car car, Car to)
    {
        if (car == to || car.Disqualified || to.Disqualified) return "--";
        var laps = LapsBetween(car, to);
        if (laps != 0) return $"{(laps > 0 ? "-" : "+")}{Math.Abs(laps)} lap{(Math.Abs(laps) > 1 ? "s" : "")}";
        var gap = TimeGap(car, to);
        if (double.IsNaN(gap)) return "--";
        return gap < 0 ? $"-{-gap:0.0}" : $"+{gap:0.0}";
    }

    /// <summary>Results: finishing time of the winner, gap to it for the others.</summary>
    public string GapText(Car car)
    {
        if (car.Disqualified) return "disqualified";
        var leader = Standings[0];
        if (car == leader) return car.Finished ? MathUtil.FormatTime(car.FinishTime) : "Leader";
        var laps = LapsBetween(leader, car);
        if (laps >= 1) return $"+{laps} lap{(laps > 1 ? "s" : "")}";
        if (car.Finished && leader.Finished) return $"+{car.FinishTime - leader.FinishTime:0.000}";
        var avg = Time > 10 && leader.Progress > 100 ? Math.Max(leader.Progress / Time, 20) : 40;
        return $"+{(ClassifiedDistance(leader) - ClassifiedDistance(car)) / avg:0.0}";
    }
}

/// <summary>A wheel torn off a car: it rolls away and lies there until it is cleared away.</summary>
public sealed class LooseWheel
{
    public Vec2 Position { get; set; }
    public Vec2 Velocity { get; set; }
    public double Angle { get; set; }
    public int TrackIndex { get; set; }
    public double LostAt { get; init; }
}
