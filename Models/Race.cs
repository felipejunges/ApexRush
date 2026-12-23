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
    public RaceMode Mode { get; init; } = RaceMode.Laps;
    public int Laps { get; init; } = 5;
    public int Minutes { get; init; } = 5;
    public TyreCompound StartCompound { get; init; } = TyreCompound.Soft;
    public double StartFuel { get; init; } = 1.0;
    public bool ManualGearbox { get; init; }

    /// <summary>Show the corner braking guide (braking zone on the track, target speed badge). H toggles it in the race.</summary>
    public bool BrakingGuide { get; init; } = true;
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

        // The field in grid order: from qualifying, or generated and ordered by the chosen start position.
        var field = settings.Field?.ToList() ?? OrderGrid(GenerateField(settings), settings.StartPosition);
        for (var g = 0; g < field.Count; g++)
        {
            var e = field[g];
            Car car;
            if (e.IsPlayer)
            {
                car = new Car("YOU", e.Color, true)
                {
                    Compound = settings.StartCompound,
                    Fuel = Math.Clamp(settings.StartFuel, 0.05, 1),
                    ManualGearbox = settings.ManualGearbox,
                    NextCompound = settings.StartCompound == TyreCompound.Soft ? TyreCompound.Hard : TyreCompound.Soft
                };
                Player = car;
            }
            else
            {
                car = new Car(e.Name, e.Color, false)
                {
                    Ai = new AiDriver(settings.Difficulty, e.Seed),
                    Compound = _rnd.NextDouble() < 0.7 ? TyreCompound.Soft : TyreCompound.Hard
                };
            }

            car.Entry = e;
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
                    : $"QUALIFYING - {SessionLength / 60:0} min. Set your best lap! Press UP to leave the garage.",
                Color.FromRgb(255, 220, 80), 6);
        }
        else
        {
            foreach (var c in Cars.Where(c => !c.IsPlayer))
                c.Fuel = Math.Clamp(EstimateRemainingDistance(c) / Physics.FullTankRange * 1.06 + 0.02, 0.1, 1);
        }

        Standings = Cars.ToList();
        Ghost = new GhostRecorder(Track);
        Radio = new TeamRadio(this);
        Player.FuelLapHistory.AddRange(FuelLog.Get(Track.Definition.Name, Track.Length));
    }

    /// <summary>Grid slot <paramref name="g"/> (0 = pole): lap distance behind the line and lateral offset.</summary>
    private (double S, double Lateral) GridSlot(int g) =>
        (-(14 + g * 8.5), (g % 2 == 0 ? -1 : 1) * Math.Min(3.5, Track.HalfWidth - 2.5));

    private List<DriverEntry> GenerateField(RaceSettings settings)
    {
        var names = DriverNames.OrderBy(_ => _rnd.Next()).ToList();
        var field = new List<DriverEntry> { new("YOU", Color.FromRgb(230, 30, 30), true, 0) };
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
        car.Compound = TyreCompound.Soft;
        // Go out at random moments; in qualifying spread over the first half of the session.
        car.GarageUntil = Settings.Session == SessionType.Qualifying
            ? 3 + _rnd.NextDouble() * SessionLength * 0.45
            : 3 + _rnd.NextDouble() * 90;
    }

    /// <summary>Leaves the garage for a run. Computer drivers get fresh tyres, fuel for the run and a lap plan.</summary>
    private void LeaveGarage(Car car)
    {
        car.Pit = PitPhase.ToExit;
        car.Speed = 2;
        car.LapValid = false;
        car.RunCrossings = 0;
        if (car.Ai == null)
        {
            Message("Out lap - your first flying lap starts at the line", Color.FromRgb(255, 220, 80), 3);
            return;
        }

        var quali = Settings.Session == SessionType.Qualifying;
        car.RunPlannedLaps = quali ? 1 + _rnd.Next(3) : 2 + _rnd.Next(5); // flying laps
        car.Compound = quali || _rnd.NextDouble() < 0.6 ? TyreCompound.Soft : TyreCompound.Hard;
        car.TyreWear = 0;
        // Fuel for the out lap, the flying laps and the in lap, plus a margin (a bit more in practice).
        var runFuel = (car.RunPlannedLaps + 2.5) * Track.Length / Physics.FullTankRange * 0.95 + 0.02;
        car.Fuel = Math.Min(1, quali ? runFuel : runFuel * (1.1 + _rnd.NextDouble() * 0.2));
    }

    private void UpdateSession()
    {
        if (Settings.Session != SessionType.Qualifying) return;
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
        car.LapsCompleted++;
        var lapTime = Time - car.LapStartTime;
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

    /// <summary>Qualifying order (best lap first, no time at the back), to use as the race grid.</summary>
    public IReadOnlyList<DriverEntry> QualifyingGrid => Standings.Select(c => c.Entry!).ToList();

    public RaceSettings Settings { get; }

    /// <summary>The player's lap being recorded, and the ghost of the fastest one.</summary>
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
        foreach (var o in Cars)
        {
            if (o == car || o.InPitLane || o.GhostTimer > 0 || o.Finished && o.Speed < 1) continue;
            var since = t.SignedDelta(o.TrackS, other); // < 0: still to come, > 0: past the centre
            if (since > zone || since < -350) continue;
            // A driver who did not look only reacts to a car standing still in the junction.
            if (careless && !(Math.Abs(since) <= zone && o.Speed < 5)) continue;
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

        foreach (var o in Cars)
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
    public int Lights => State != RaceState.Countdown ? -1 : Math.Min(5, (int)((CountdownTime - _lightsFrom) / 0.8));

    /// <summary>Race time of the latest green light (0, or the red-flag restart).</summary>
    public double GreenAt { get; private set; }

    // CountdownTime when the current start sequence began (it accumulates over the start and every restart).
    private double _lightsFrom;

    public double TimeRemaining => Settings.Session switch
    {
        SessionType.Qualifying => Math.Max(0, SessionLength - Time),
        SessionType.Practice => double.NaN,
        _ => Settings.Mode == RaceMode.Time ? Math.Max(0, Settings.Minutes * 60 - Time) : double.NaN
    };

    public IEnumerable<RaceMessage> Messages => _messages.Where(m => m.Until > Time + CountdownTime);

    // Player input
    public bool InputLeft, InputRight, InputThrottle, InputBrake, InputDrs;

    /// <summary>X: brake as hard as possible (locks the tyres: marks and extra wear).</summary>
    public bool InputStrongBrake;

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
            ? $"Pit stop requested - take the pit entry on the {Track.PitSideText} before the line"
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

    public void ToggleNextCompound()
    {
        Player.NextCompound = Player.NextCompound == TyreCompound.Soft ? TyreCompound.Hard : TyreCompound.Soft;
    }

    public void Message(string text, Color color, double duration = 3)
    {
        _messages.Add(new RaceMessage(text, color, Time + CountdownTime + duration));
        if (_messages.Count > 20) _messages.RemoveAt(0);
    }

    public void Update(double dt)
    {
        if (Paused || PitDialog != null) return;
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
            if (CountdownTime - _lightsFrom >= 4.0 + _startHold)
            {
                State = RaceState.Running;
                GreenAt = Time;
                Message("GO! GO! GO!", Color.FromRgb(80, 255, 80), 1.5);
            }

            return;
        }

        Time += dt;
        ApplyPlayerInput(dt);
        if (IsOpenSession) UpdateSession();

        UpdateVsc(dt);
        foreach (var car in Cars)
        {
            car.Slipstream = MathUtil.MoveTowards(car.Slipstream, SlipstreamTarget(car), 2.5 * dt);
            if (car.InPitLane) DrivePitLane(car, dt);
            else if (car.Stranded) WaitForMarshals(car);
            else if (car.Ai != null) car.Ai.Drive(car, Track, Cars, dt, this);
            car.Update(dt, Track, true);

            var prevS = car.TrackS;
            var crossed = car.UpdateTrackPosition(Track);
            HitWalls(car);
            car.RecordCheckpoints(Time);
            UpdateDrs(car, prevS);
            if (crossed) EndFuelLap(car);
            // Towed past the line: the lap only counts once the tow penalty has been served.
            if (crossed && !RedFlag && car.Pit != PitPhase.TowPenalty)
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

        CheckPileUp(dt);
        if (RedFlag && Time - _redFlagAt >= Physics.RedFlagStopTime)
        {
            RestartAfterRedFlag();
            return;
        }
        UpdateStuckCarWarning();

        if (!IsOpenSession && Settings.Mode == RaceMode.Time && !_timeExpired && Time >= Settings.Minutes * 60)
        {
            _timeExpired = true;
            Message("Time is up! Final lap for the leader", Color.FromRgb(255, 255, 255), 4);
        }

        UpdateStandings();
        PlayerAdvice = Player.Finished ? default : CornerAdvisor.Compute(Player, Track);
        UpdateCrossingWarning();
        foreach (var car in Cars) car.CoolDown(dt);
        Ghost.Update(Player, Time, Player.Ai == null && !Player.Finished && !RedFlag && (!IsOpenSession || Player.LapValid));
        Radio.Update();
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
        var max = Math.Min(1, p.MaxLateral(p.OffTrack) * SteerAssistMargin / fullLockLateral);
        return Math.Clamp(steer, -max, max);
    }

    /// <summary>Lets full lock ask for slightly more than the grip, so the car still feels on the limit.</summary>
    public const double SteerAssistMargin = 1.03;

    private void ApplyPlayerInput(double dt)
    {
        if (Player.Finished || Player.InPitLane || Player.Stranded) return; // cool-down lap AI / pit lane autopilot / marshals
        var target = (InputRight ? 1 : 0) - (InputLeft ? 1 : 0);
        var rate = Math.Sign(target) != Math.Sign(Player.Steer) || target == 0 ? 7.0 : 4.0;
        Player.Steer = LimitPlayerSteer(MathUtil.MoveTowards(Player.Steer, target, rate * dt));
        Player.Throttle = InputThrottle ? 1 : 0;
        Player.Brake = InputStrongBrake ? 1 : InputBrake ? Physics.NormalBrake : 0;
        Player.DrsRequested = InputDrs;
    }

    /// <summary>
    /// How much tow a car gets from the cars ahead: strongest right behind and in line,
    /// fading to nothing at <see cref="Physics.SlipstreamRange"/> metres back or
    /// <see cref="Physics.SlipstreamWidth"/> metres to the side.
    /// </summary>
    private double SlipstreamTarget(Car car)
    {
        if (car.InPitLane || car.OffTrack || car.Speed < Physics.SlipstreamMinSpeed) return 0;
        var best = 0.0;
        foreach (var other in Cars)
        {
            if (other == car || other.InPitLane || other.Speed < Physics.SlipstreamMinSpeed) continue;
            var gap = Track.SignedDelta(other.TrackS, car.TrackS);
            if (gap < 3 || gap > Physics.SlipstreamRange) continue;
            if (Track.HasBridge && Track.OnBridge(car.TrackS) != Track.OnBridge(other.TrackS)) continue;
            var side = Math.Abs(other.Lateral - car.Lateral);
            if (side >= Physics.SlipstreamWidth) continue;
            var strength = (1 - gap / Physics.SlipstreamRange) * (1 - side / Physics.SlipstreamWidth);
            best = Math.Max(best, strength);
        }

        return Math.Min(1, best * 1.4); // full tow within the closest ~third of the range
    }

    /// <summary>
    /// Blue flags: a car must let a faster one through when
    /// - it is about to be lapped (race), or
    /// - it is on a slow lap (out lap / in lap in practice and qualifying, cool-down after the flag)
    ///   and the car behind is pushing (racing, or on a flying lap),
    /// and that car is within <see cref="Physics.BlueFlagRange"/> metres behind.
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
            if (car.InPitLane || State != RaceState.Running) continue;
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
                ? !FlagOut && !car.InPitLane && !VscActive && !RedFlag // practice / qualifying: DRS free to use in the zone
                : !FlagOut && !car.InPitLane && !VscActive && !RedFlag && gap <= DrsGapSeconds;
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
        car.LapsCompleted++;
        var lapTime = Time - car.LapStartTime;
        car.LastLap = lapTime;
        car.LapStartTime = Time;
        // A lap the tow truck helped with is not timed.
        var timed = (car.LapsCompleted - 1) * Track.Length >= car.UntimedUntil;
        var best = timed && (double.IsNaN(car.BestLap) || lapTime < car.BestLap);
        if (best) car.BestLap = lapTime;
        if (car.IsPlayer && !timed)
            Message($"Lap {car.LapsCompleted} (towed - not timed)", Color.FromRgb(255, 160, 60));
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
            car.FinishTime = Time;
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
                Message($"CHEQUERED FLAG - you finished P{PositionOf(car)}", Color.FromRgb(255, 255, 255), 6);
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

    public int PlayerPitBox => Cars.IndexOf(Player) % Track.PitBoxCount;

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
        var turnedIn = car.Lateral * Track.PitSign > Track.HalfWidth + 0.3;
        // Human drivers must steer in; computer drivers take the entry when they planned a stop.
        if (car.Ai == null ? turnedIn : car.PitRequested) EnterPitLane(car);
    }

    private void EnterPitLane(Car car)
    {
        car.Pit = PitPhase.ToBox;
        car.LapValid = false; // an in-lap never counts
        car.PitBox = Cars.IndexOf(car) % Track.PitBoxCount;
        car.CrewDelay = car.PitRequested ? 0 : Physics.UnplannedCrewDelay;
        car.DrsAllowed = false;
        if (car.IsPlayer)
        {
            _playerWasInEntryGate = false;
            if (car.Ai == null) OpenPitDialog(); // only a human driver gets the pit window
            Message(car.PitRequested
                    ? "Pit lane - limiter on. Crew is ready!"
                    : $"Unplanned stop! The crew needs {Physics.UnplannedCrewDelay:0}s to get ready",
                car.PitRequested ? Color.FromRgb(255, 220, 80) : Color.FromRgb(255, 120, 60), 4);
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
                if (car.Finished) break;
                if (car.IsPlayer ? InputThrottle && car.Ai == null : Time >= car.GarageUntil) LeaveGarage(car);
                break;
            case PitPhase.ToExit:
            {
                if (s >= Track.PitExitS - 1)
                {
                    car.Pit = PitPhase.None;
                    car.StintStartLap = car.LapsCompleted;
                    car.GhostTimer = 1.5;
                    return;
                }

                var lateralAt = (double ss) => ss - boxS < 12 && ss < Track.PitLaneEndS
                    ? Track.PitDriveLateral + (Track.PitBoxLateral - Track.PitDriveLateral) * Math.Clamp(1 - (ss - boxS) / 12, 0, 1)
                    : Track.PitRoadLateral(ss, Track.PitDriveLateral);
                SteerAlong(car, s, lateralAt);
                SetSpeed(car, Physics.PitSpeedLimit);
                break;
            }
        }
    }

    private void SteerAlong(Car car, double s, Func<double, double> lateralAt)
    {
        var look = 6 + car.Speed * 0.3;
        var target = Track.PointAt(s + look, lateralAt(s + look));
        var to = target - car.Position;
        var alpha = MathUtil.WrapAngle(to.Angle - car.Heading);
        var kappa = 2 * Math.Sin(alpha) / Math.Max(to.Length, 1);
        var v = Math.Max(car.Speed, 0.5);
        car.Steer = MathUtil.Clamp(kappa * v / Physics.YawPerSteer(v), -1, 1);
    }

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
    /// <see cref="Physics.FuelMeasuredMargin"/>) when there are any, otherwise from the nominal burn rate.
    /// </summary>
    public double FuelNeededToFinish(Car car)
    {
        if (IsOpenSession) return double.NaN;
        var laps = EstimateRemainingDistance(car) / Track.Length;
        return FuelPerLap(car) is { } perLap
            ? laps * perLap * (1 + Physics.FuelMeasuredMargin)
            : laps * Track.Length / Physics.FullTankRange * Physics.FuelBurnEstimate;
    }

    /// <summary>Average fuel used per lap (tank fraction) over the car's last clean laps; null until one has been measured.</summary>
    public static double? FuelPerLap(Car car) => car.FuelLapHistory.Count > 0 ? car.FuelLapHistory.Average() : null;

    /// <summary>Anything this step that makes the lap unrepresentative for fuel use.</summary>
    private bool FuelLapSpoiled(Car car) =>
        VscActive || RedFlag || State != RaceState.Running || car.InPitLane || car.OffTrack || car.Spinning || car.Stranded ||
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
            if (car == Player && car.Ai == null) FuelLog.Add(Track.Definition.Name, Track.Length, used);
        }
        car.LapFuelStart = car.Fuel;
        car.LapFuelDirty = false;
    }

    // ------------------------------------------------------------------ pit stop plan (player)

    /// <summary>The pit window shown when the player enters the pit lane; the race is frozen while it is open.</summary>
    public PitPlan? PitDialog { get; private set; }

    private PitPlan? _playerPlan;

    /// <summary>Fuel steps offered in the pit window (tank fraction).</summary>
    public const double PitFuelStep = 0.05;

    private PitPlan DefaultPitPlan()
    {
        var p = Player;
        var need = FuelNeededToFinish(p);
        double fuel;
        if (double.IsNaN(need)) fuel = p.Fuel; // practice / qualifying: no race distance to cover
        else if (need <= p.Fuel) fuel = p.Fuel; // already enough
        else fuel = Math.Min(1, Math.Ceiling((need + 0.02) / PitFuelStep) * PitFuelStep); // enough plus a small margin
        return new PitPlan
        {
            Tyres = p.NextCompound == TyreCompound.Soft ? PitTyreChoice.Soft : PitTyreChoice.Hard,
            FuelTarget = fuel,
            Repair = p.Damage > 0.005
        };
    }

    private void OpenPitDialog()
    {
        if (State != RaceState.Running) return;
        PitDialog = DefaultPitPlan();
    }

    /// <summary>Stationary time the plan would take (crew delay included).</summary>
    public double PitPlanTime(PitPlan plan)
    {
        var p = Player;
        var tyres = plan.Tyres == PitTyreChoice.NoChange ? 0 : Physics.TyreChangeTime;
        var repair = plan.Repair ? p.Damage * Physics.FullRepairTime : 0;
        var fuel = Math.Max(0, plan.FuelTarget - p.Fuel) / Physics.RefuelRate;
        var work = Math.Max(tyres, Math.Max(repair, fuel));
        return work > 0 ? p.CrewDelay + work : 0;
    }

    public void PitDialogMove(int delta)
    {
        if (PitDialog is not { } d) return;
        d.Row = (d.Row + delta + PitPlan.Rows) % PitPlan.Rows;
    }

    public void PitDialogChange(int delta)
    {
        if (PitDialog is not { } d) return;
        switch (d.Row)
        {
            case 0:
                d.Tyres = (PitTyreChoice)(((int)d.Tyres + delta + 3) % 3);
                break;
            case 1:
            {
                var min = Player.Fuel;
                // Snap to the 5% grid, never below what is already in the tank.
                var next = delta > 0
                    ? Math.Floor((d.FuelTarget + 1e-6) / PitFuelStep) * PitFuelStep + PitFuelStep
                    : Math.Ceiling((d.FuelTarget - 1e-6) / PitFuelStep) * PitFuelStep - PitFuelStep;
                d.FuelTarget = Math.Clamp(next, min, 1);
                break;
            }
            case 2:
                if (Player.Damage > 0.005 && !Player.HasLostWheel) d.Repair = !d.Repair; // a missing wheel must be fitted
                break;
        }
    }

    /// <summary>Fuel row shortcut: exactly what is needed to finish (plus a small margin).</summary>
    public void PitDialogFuelNeeded()
    {
        if (PitDialog is not { } d) return;
        d.FuelTarget = DefaultPitPlan().FuelTarget;
    }

    public void PitDialogConfirm()
    {
        if (PitDialog is not { } d) return;
        _playerPlan = d;
        PitDialog = null;
        var work = new List<string>();
        if (d.Tyres != PitTyreChoice.NoChange) work.Add($"{d.Tyres.ToString().ToUpperInvariant()} tyres");
        if (d.FuelTarget > Player.Fuel + 1e-6) work.Add($"fuel to {d.FuelTarget * 100:0}%");
        if (d.Repair) work.Add("repairs");
        Message(work.Count == 0 ? "Plan: drive through - no work" : "Plan: " + string.Join(", ", work), Color.FromRgb(255, 220, 80), 3);
    }

    /// <summary>Player in the box: stop fuelling now and release the car as soon as the tyres are on.</summary>
    private void RequestPitRelease()
    {
        var p = Player;
        if (p.PitReleaseRequested) return;
        p.PitReleaseRequested = true;
        p.PitRefuelTarget = p.Fuel;
        p.PitDuration = Math.Max(p.PitTimer, Math.Max(p.TyresDoneAt, p.RepairDoneAt));
        var shortOfFuel = p.Fuel < FuelNeededToFinish(p);
        if (p.PitTimer < p.TyresDoneAt || p.PitTimer < p.RepairDoneAt)
            Message("Fuelling stopped - releasing as soon as the tyres and repairs are done", Color.FromRgb(255, 220, 80), 2.5);
        if (shortOfFuel)
            Message($"Warning: {p.Fuel * 100:0}% may not be enough to finish (need ~{FuelNeededToFinish(p) * 100:0}%)",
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
        // Computer drivers take what they need and always fit tyres and repair; the player follows the plan
        // chosen in the pit window (P still stops fuelling early).
        if (car.IsPlayer && car.Ai == null)
        {
            var plan = _playerPlan ?? DefaultPitPlan();
            car.PitRefuelTarget = Math.Max(car.Fuel, plan.FuelTarget);
            // "No fuel" chosen at the pit entry: ignore what was burnt driving down the lane.
            if (car.PitRefuelTarget < car.Fuel + 0.005) car.PitRefuelTarget = car.Fuel;
            car.PitChangeTyres = plan.Tyres != PitTyreChoice.NoChange;
            if (car.PitChangeTyres) car.NextCompound = plan.Tyres == PitTyreChoice.Soft ? TyreCompound.Soft : TyreCompound.Hard;
            car.PitDoRepair = plan.Repair && car.Damage > 0 || car.HasLostWheel; // never sent out on three wheels
            _playerPlan = null;
        }
        else
        {
            car.PitRefuelTarget = Math.Clamp(remaining / Physics.FullTankRange * 1.08 + 0.03, car.Fuel, 1);
            car.PitChangeTyres = true;
            car.PitDoRepair = true;
        }
        car.PitReleaseRequested = false;
        car.FuelEnoughAnnounced = false;
        car.Pit = PitPhase.Service;
        car.Speed = 0;
        car.PitTimer = 0;
        car.PitRepairTime = car.PitDoRepair ? car.Damage * Physics.FullRepairTime : 0;
        var work = Math.Max(Math.Max(car.PitChangeTyres ? Physics.TyreChangeTime : 0, car.PitRepairTime),
            (car.PitRefuelTarget - car.Fuel) / Physics.RefuelRate);
        car.PitDuration = work > 0 ? car.CrewDelay + work : 0; // nothing to do: drive straight through the box
        // Practice / qualifying: no hurry - the car stays in the box until the driver presses P.
        if (IsOpenSession && car.IsPlayer) car.PitDuration = double.PositiveInfinity;
        car.PitStops++;
        // Park neatly in the box.
        car.Position = Track.PointAt(boxS, Track.PitBoxLateral);
        car.Heading = Track.TangentAt(boxS).Angle;
        if (car.IsPlayer)
            Message((car.CrewDelay > 0 ? $"Crew wasn't ready - +{car.CrewDelay:0}s! " : "Box! ") +
                    (car.PitRefuelTarget > car.Fuel + 1e-6 ? "P stops fuelling and releases the car" : "Release as soon as the work is done"),
                car.CrewDelay > 0 ? Color.FromRgb(255, 120, 60) : Color.FromRgb(255, 220, 80), 4);
    }

    private void UpdateService(Car car, double dt)
    {
        car.Throttle = 0;
        car.Brake = 1;
        car.Steer = 0;
        car.PitTimer += dt;
        if (car.PitTimer > car.CrewDelay) car.Fuel = MathUtil.MoveTowards(car.Fuel, car.PitRefuelTarget, Physics.RefuelRate * dt);
        if (car.PitDoRepair && car.Damage > 0 && car.PitTimer >= car.RepairDoneAt)
        {
            car.Repair();
            if (car.IsPlayer && car.PitRepairTime > 0.05) Message("Repairs done - car fixed", Color.FromRgb(120, 255, 120), 2);
        }

        if (car.IsPlayer && !car.FuelEnoughAnnounced && !car.PitReleaseRequested && car.PitRefuelTarget > car.Fuel + 1e-6 &&
            car.Fuel >= FuelNeededToFinish(car))
        {
            car.FuelEnoughAnnounced = true;
            Message("ENOUGH FUEL TO FINISH (in theory) - press P to release", Color.FromRgb(80, 255, 120), 4);
        }

        if (car.PitTimer < car.PitDuration) return;

        if (car.PitChangeTyres)
        {
            car.Compound = car.NextCompound;
            car.TyreWear = 0;
        }

        if (car.PitDoRepair) car.Repair();
        car.Fuel = Math.Max(car.Fuel, car.PitRefuelTarget);
        car.PitRequested = false;
        car.PitReleaseRequested = false;
        car.Pit = PitPhase.ToExit;
        car.Speed = 2;
        if (car.IsPlayer)
        {
            Message($"Stationary {car.PitDuration:0.0}s - go go go! Follow the lane to the exit", Color.FromRgb(255, 220, 80));
            if (car.PitChangeTyres) car.NextCompound = car.Compound == TyreCompound.Soft ? TyreCompound.Hard : TyreCompound.Soft;
        }
    }

    // ------------------------------------------------------------------ barriers, marshals, virtual safety car

    /// <summary>The virtual safety car is out (also while it is ending): speed limit, no overtaking.</summary>
    public bool VscActive => _vsc != VscPhase.None;

    /// <summary>"VSC ending": the green flag comes in a few seconds.</summary>
    public bool VscEnding => _vsc == VscPhase.Ending;

    private enum VscPhase { None, Deployed, Ending }

    private VscPhase _vsc;
    private double _vscEndAt;

    /// <summary>Times the VSC was deployed in this session.</summary>
    public int VscCount { get; private set; }

    /// <summary>Race time the VSC was last deployed (or re-triggered by a new incident).</summary>
    private double _vscSince;

    /// <summary>Running order marked when the VSC came out, leader first (cars stopped then are left out; cars that pit or stop later drop out).</summary>
    private readonly List<Car> _vscOrder = new();

    /// <summary>Car that gained places under the VSC → the car (nearest behind it) it must let back past.</summary>
    private readonly Dictionary<Car, Car> _vscGiveBack = new();

    /// <summary>Race time the VSC could have ended if the places had been given back (NaN: not waiting).</summary>
    private double _vscWaitSince = double.NaN;

    private double _lastGiveBackMessage = double.NegativeInfinity;

    /// <summary>The car <paramref name="car"/> must let past to give back a place it gained under the VSC, or null.</summary>
    public Car? VscGiveBackTo(Car car) => _vscGiveBack.GetValueOrDefault(car);

    /// <summary>Under the VSC, <paramref name="car"/> may pass <paramref name="other"/> only to take back a place it lost, or when it limps on three wheels.</summary>
    public bool VscMayPass(Car car, Car other) => other.HasLostWheel || _vscGiveBack.TryGetValue(other, out var to) && to == car;

    private static bool InVscOrder(Car c) => !c.Finished && !c.InPitLane && !c.Stranded && !c.HasLostWheel;

    /// <summary>Cars spun round (facing more than 90° off the track direction) in the last step (the trigger fires when the count reaches <see cref="Physics.VscSpinningCars"/>).</summary>
    private int _spinningCars;

    /// <summary>
    /// Virtual safety car. It comes out when a car (still racing, on track) has been stopped for more than
    /// <see cref="Physics.VscStopTime"/> s, or when <see cref="Physics.VscSpinningCars"/> or more cars have spun round on
    /// track at the same time (turned more than 90° away from the direction of the track). It stays out while any car on track is stopped, and for at least
    /// <see cref="Physics.VscMinTime"/> s in all, and until every car is back in the running order marked when it came
    /// out (<see cref="UpdateVscOrder"/>); then "VSC ending" and the green flag. While it is out, every car on track is
    /// held to <see cref="Physics.VscSpeed"/>, slowing down to it gradually, and runs single file (<see cref="AiDriver"/>).
    /// </summary>
    private void UpdateVsc(double dt)
    {
        if (RedFlag)
        {
            _vsc = VscPhase.None;
            ClearVscOrder();
            _spinningCars = 0;
            foreach (var c in Cars)
            {
                c.StoppedTimer = 0;
                c.DrsAllowed = false;
                c.KersVscCharge = false;
                c.SpeedCap = c.InPitLane ? double.PositiveInfinity : Math.Max(0, Math.Min(c.SpeedCap, c.Speed + 1) - Physics.RedFlagSlowRate * dt);
            }
            return;
        }

        // Danger: a car stopped on the track. A long stop (or several cars spinning at once) is a new incident.
        var danger = false;
        Car? stoppedCar = null;
        foreach (var c in Cars)
        {
            var stopped = !c.Finished && !c.InPitLane && (c.Stranded || c.Velocity.Length < Physics.VscStopSpeed); // sliding backwards is not stopped
            var before = c.StoppedTimer;
            c.StoppedTimer = stopped ? c.StoppedTimer + dt : 0;
            danger |= stopped;
            if (before <= Physics.VscStopTime && c.StoppedTimer > Physics.VscStopTime) stoppedCar = c;
        }
        // A real spin: the car ends up turned more than 90° away from the direction of the track (a brief yaw kick
        // from a bump does not count; both cars in an ordinary hit "spin" for a moment).
        var spinning = Cars.Count(c => !c.Finished && !c.InPitLane && Vec2.Dot(c.Forward, Track.Tangents[c.TrackIndex]) < 0);
        var pileUp = spinning >= Physics.VscSpinningCars && _spinningCars < Physics.VscSpinningCars;
        _spinningCars = spinning;

        if (stoppedCar != null || pileUp)
        {
            if (_vsc == VscPhase.None)
            {
                VscCount++;
                // Mark the running order; cars stopped on track are left out.
                _vscOrder.Clear();
                _vscOrder.AddRange(Cars.Where(c => InVscOrder(c) && c.Velocity.Length >= Physics.VscStopSpeed).OrderByDescending(c => c.Progress));
                var why = pileUp ? "cars spinning" : stoppedCar!.IsPlayer ? "you are stopped on track" : $"{stoppedCar.Name} stopped on track";
                Message($"VIRTUAL SAFETY CAR ({why}) - limit {Physics.VscSpeed * 3.6:0} km/h, no overtaking", Color.FromRgb(255, 210, 40), 4);
            }
            else if (_vsc == VscPhase.Ending)
                Message("VSC - back out, new incident", Color.FromRgb(255, 210, 40), 3);
            _vsc = VscPhase.Deployed;
            _vscSince = Time;
        }

        UpdateVscOrder();
        var minTimeDone = Time - _vscSince >= Physics.VscMinTime - Physics.VscEndingTime;
        if (_vsc == VscPhase.Deployed && !danger && minTimeDone && _vscGiveBack.Count > 0)
        {
            // Everything is safe, but places gained under the VSC have not been given back yet: wait (not for ever).
            if (double.IsNaN(_vscWaitSince)) _vscWaitSince = Time;
            else if (Time - _vscWaitSince >= Physics.VscGiveBackMaxTime)
            {
                Message("VSC: places not given back - order accepted as it is", Color.FromRgb(255, 160, 60), 3);
                ClearVscOrder();
            }
        }
        else _vscWaitSince = double.NaN;

        switch (_vsc)
        {
            // Ending early enough that the green flag comes no sooner than VscMinTime after the incident,
            // and only once everyone is back in the order marked when it came out.
            case VscPhase.Deployed when !danger && minTimeDone && _vscGiveBack.Count == 0:
                _vsc = VscPhase.Ending;
                _vscEndAt = Time + Physics.VscEndingTime;
                Message("VSC ENDING - get ready", Color.FromRgb(255, 210, 40), 3);
                break;
            case VscPhase.Ending when danger || _vscGiveBack.Count > 0:
                _vsc = VscPhase.Deployed;
                break;
            case VscPhase.Ending when Time >= _vscEndAt:
                _vsc = VscPhase.None;
                ClearVscOrder();
                Message("GREEN FLAG - racing resumes", Color.FromRgb(80, 255, 80), 2.5);
                break;
        }

        foreach (var c in Cars)
        {
            c.KersVscCharge = VscActive;
            c.SpeedCap = VscActive && !c.InPitLane
                ? Math.Max(Physics.VscSpeed, Math.Min(c.SpeedCap, c.Speed + 1) - Physics.VscSlowRate * dt)
                : double.PositiveInfinity;
        }
    }

    private void ClearVscOrder()
    {
        _vscOrder.Clear();
        _vscGiveBack.Clear();
        _vscWaitSince = double.NaN;
    }

    /// <summary>
    /// Under the VSC: which cars are ahead of a car they were behind when it came out, and must give the place back.
    /// Each one lets back past the nearest of those cars first. The player is told about it.
    /// </summary>
    private void UpdateVscOrder()
    {
        _vscGiveBack.Clear();
        if (!VscActive) return;
        _vscOrder.RemoveAll(c => !InVscOrder(c)); // pitted, stopped or finished since: out of the order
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

        if (Player.Ai != null || Time - _lastGiveBackMessage < 3) return;
        if (_vscGiveBack.TryGetValue(Player, out var owed))
        {
            _lastGiveBackMessage = Time;
            Message($"VSC: you gained a place - slow down and let {owed.Name} back past", Color.FromRgb(255, 160, 60), 3);
        }
        else if (_vscGiveBack.FirstOrDefault(kv => kv.Value == Player).Key is { } giver)
        {
            _lastGiveBackMessage = Time;
            Message($"VSC: {giver.Name} gives your place back - pass it", Color.FromRgb(255, 210, 40), 3);
        }
    }

    /// <summary>
    /// Barriers: a car whose body reaches a wall is pushed back out of it. The speed into the wall is lost (and
    /// damages the car); the car keeps sliding along the wall with what is left, turned parallel to it.
    /// </summary>
    private void HitWalls(Car car)
    {
        var t = Track;
        if (!t.HasWalls || car.InPitLane) return;
        const double axle = 1.3;
        var nrm = t.Normals[car.TrackIndex];
        var reachAlong = axle * Math.Abs(Vec2.Dot(car.Forward, nrm)) + Physics.CarRadius;
        foreach (var side in new[] { -1, 1 })
        {
            var wall = t.WallAt(car.TrackIndex, side);
            if (double.IsNaN(wall)) continue;
            var pen = side * car.Lateral + reachAlong - Math.Abs(wall);
            if (pen <= -0.3) continue;
            var newContact = Time - car.LastWallContact > 0.5;
            car.LastWallContact = Time; // touching, or resting right against it
            if (pen <= 0) continue;
            var n = nrm * side; // out of the track, into the wall
            car.Position -= n * pen;
            car.Lateral -= side * pen;
            var vn = Vec2.Dot(car.Velocity, n);
            if (vn <= 0) continue;
            var vt = car.Velocity - n * vn;
            if (vn < Physics.ReboundMinImpact)
            {
                // Glancing: scrape along the wall, turned parallel to it.
                if (vt.Length > 2 && !car.LostControl) car.Heading = vt.Angle;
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
            if (hit <= 0) continue;
            car.Damage = Math.Min(1, car.Damage + hit);
            if (car.IsPlayer && Time - _lastDamageMessage > 1.0)
            {
                _lastDamageMessage = Time;
                Message($"Into the wall! Damage {car.Damage * 100:0}% (-{car.Damage * Physics.DamageTopSpeedLoss * 100:0.0}% top speed)",
                    hit > 0.1 ? Color.FromRgb(255, 70, 70) : Color.FromRgb(255, 160, 60), 3);
            }
            CheckWheelLoss(car, n, hit);
        }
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
                ? "WHEEL LOST! Limp to the pits, or stop and press G for the tow truck"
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
            if (!Track.HasWalls) continue;
            w.TrackIndex = Track.FindNearest(w.Position, w.TrackIndex);
            var (_, lateral) = Track.Project(w.Position, w.TrackIndex);
            var side = lateral < 0 ? -1 : 1;
            var wall = Track.WallAt(w.TrackIndex, side);
            if (double.IsNaN(wall) || Math.Abs(lateral) + 0.4 <= Math.Abs(wall)) continue;
            var n = Track.Normals[w.TrackIndex] * side;
            w.Position -= n * (Math.Abs(lateral) + 0.4 - Math.Abs(wall));
            var into = Vec2.Dot(w.Velocity, n);
            if (into > 0) w.Velocity -= n * (into * 1.5);
        }
    }

    /// <summary>Less than a lap to go: a crippled car may as well limp to the flag.</summary>
    public bool OnFinalLap(Car car) => !IsOpenSession && EstimateRemainingDistance(car) < Track.Length;

    /// <summary>
    /// A computer driver on three wheels: is it quicker to stop and call the tow truck than to limp on to the pits (or
    /// to the finish, when that comes first)?
    /// </summary>
    public bool TowPaysOff(Car car)
    {
        var drive = TimeToPitBox(car, car.TrackS, out _);
        var limpTo = OnFinalLap(car) ? EstimateRemainingDistance(car) : Track.DistanceToPitEntry(car.TrackS);
        var limp = limpTo / Physics.WheelLossLimpSpeed;
        const double stopping = 4;
        return stopping + Physics.TowDelay + Physics.TowPenaltyFactor * drive < limp;
    }

    /// <summary>
    /// A car crawling against a wall or another car for a while, or stopped out of fuel, is stranded (the VSC comes out once it has been stopped <see cref="Physics.VscStopTime"/> s).
    /// The marshals put a stuck car back on the track after a few seconds, unless its driver calls the tow truck
    /// (<see cref="RequestTow"/>). A car out of fuel cannot go on: it waits for the tow truck.
    /// </summary>
    private void UpdateStranded(Car car, double dt)
    {
        // Also once the player has finished (State is Finished then): the others are still racing.
        if (car.InPitLane || State == RaceState.Countdown || RedFlag)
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
            }
            else if (car.Ai != null && !car.Finished && (car.Fuel <= 0 || car.HasLostWheel || car.Damage >= Physics.AiTowDamage))
                RequestTow(car);
            else if (car.EngineStopped)
            {
                if (waited >= Physics.TowAutoCallTime)
                {
                    if (car.IsPlayer) Message("The marshals called the tow truck for you", Color.FromRgb(255, 160, 60), 3);
                    RequestTow(car);
                }
            }
            else if (waited >= Physics.MarshalRecoveryTime) RecoverCar(car);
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
                    ? "OUT OF FUEL - the engine has stopped. Press G to call the tow truck"
                    : $"{car.Name} has run out of fuel",
                car.IsPlayer ? Color.FromRgb(255, 80, 80) : Color.FromRgb(255, 210, 40), 4);
        else if (car.IsPlayer)
            Message($"STUCK - the marshals will put you back in {Physics.MarshalRecoveryTime:0}s, or press G for the tow truck",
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
        car.GhostTimer = 0; // a solid obstacle: the others are warned and have to drive around it
    }

    /// <summary>
    /// The driver calls the tow truck: stuck, too damaged to go on, or out of fuel. Only with the car (almost) stopped
    /// on the track. The car is stranded meanwhile (calling the tow does not bring out the VSC by itself); the truck takes it to its pit box after <see cref="Physics.TowDelay"/>.
    /// </summary>
    public void RequestTow(Car car)
    {
        if (car.TowRequested || car.Finished || car.InPitLane || State == RaceState.Countdown || RedFlag) return;
        if (!car.Stranded && car.Velocity.Length > Physics.TowRequestSpeed)
        {
            if (car.IsPlayer) Message("Stop the car first to call the tow truck (G)", Color.FromRgb(255, 160, 60), 2);
            return;
        }

        if (!car.Stranded) Strand(car);
        car.TowRequested = true;
        car.TowCalledAt = Time;
        var why = car.Fuel <= 0 ? "out of fuel" : car.HasLostWheel ? "lost a wheel" : car.Damage >= 0.5 ? $"{car.Damage * 100:0}% damage" : "stuck";
        Message(car.IsPlayer
                ? $"TOW TRUCK called - here in {Physics.TowDelay:0}s, then to your pit box"
                : $"{car.Name} calls the tow truck ({why})",
            car.IsPlayer ? Color.FromRgb(255, 160, 60) : Color.FromRgb(255, 210, 40), 3);
    }

    /// <summary>G: the player calls the tow truck.</summary>
    public void RequestPlayerTow()
    {
        if (Paused || Player.Ai != null) return;
        if (Player.InPitLane || Player.Finished || State != RaceState.Running) return;
        if (Player.TowRequested)
        {
            Message($"Tow truck on its way: {Math.Max(0, Physics.TowDelay - (Time - Player.TowCalledAt)):0}s", Color.FromRgb(255, 160, 60), 2);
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
        var boxS = Track.PitBoxS(car.PitBox);
        var toEntry = Track.DistanceToPitEntry(s);
        var lane = Math.Max(0, boxS - Track.PitEntryS);
        distance = toEntry + lane;
        var lap = !double.IsNaN(car.BestLap) ? car.BestLap
            : Cars.Where(c => !double.IsNaN(c.BestLap)).Select(c => c.BestLap).DefaultIfEmpty(Track.Length / 40).Average();
        return toEntry / (Track.Length / lap) + lane / Physics.PitSpeedLimit;
    }

    /// <summary>
    /// The tow truck takes the car to its pit box. The truck is slow: the car waits there <see cref="Physics.TowPenaltyFactor"/>
    /// times the time it would have needed to drive there, then gets a normal pit stop (fuel, tyres, repairs). Its race
    /// distance moves on to the box; if that is past the line, the lap is completed only when that time has passed, and it
    /// is not timed.
    /// </summary>
    private void TowToPit(Car car)
    {
        car.PitBox = Cars.IndexOf(car) % Track.PitBoxCount;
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
        car.Pit = PitPhase.TowPenalty;
        car.PitTimer = 0;
        car.TowPenaltyTime = Math.Max(1, Physics.TowPenaltyFactor * drive);
        car.CrewDelay = 0; // the crew saw it coming
        car.Tows++;
        TowCount++;
        Message(car.IsPlayer
                ? $"TOWED TO THE PITS - {car.TowPenaltyTime:0.0}s ({Physics.TowPenaltyFactor:0.#}x the {drive:0.0}s drive), then the crew takes over"
                : $"{car.Name} towed to the pits: {car.TowPenaltyTime:0}s",
            car.IsPlayer ? Color.FromRgb(255, 80, 80) : Color.FromRgb(255, 160, 60), 4);
        // The player plans the stop while the car is on the truck (the race is frozen while the window is open).
        if (car.IsPlayer && car.Ai == null && !IsOpenSession) OpenPitDialog();
    }

    private static void WaitForMarshals(Car car)
    {
        car.Throttle = 0;
        car.Brake = 1;
        car.Steer = 0;
        car.DrsRequested = false;
    }

    /// <summary>The marshals lift the car back onto the track, on the side where it crashed, pointing the right way.</summary>
    private void RecoverCar(Car car)
    {
        var lateral = Math.Sign(car.Lateral) * Math.Max(0, Track.HalfWidth - 1.8);
        car.PlaceAt(Track, car.TrackS, lateral, car.Progress);
        car.Stranded = false;
        car.StuckTimer = 0;
        car.StoppedTimer = 0; // or it would count as gridlocked again at once, for ever
        car.LastWallContact = double.NegativeInfinity;
        // A ghost until the track is clear around it (see ResolveCollisions); finished cars stay ghosts.
        car.GhostTimer = car.Finished ? 1e9 : 2;
        if (car.IsPlayer) Message("Back on track - go!", Color.FromRgb(80, 255, 80), 2);
    }

    /// <summary>The nearest stranded car (other than <paramref name="car"/>) ahead within <paramref name="range"/> m, or alongside.</summary>
    public Car? StrandedAhead(Car car, double range, out double gap)
    {
        Car? found = null;
        gap = double.PositiveInfinity;
        if (car.InPitLane) return null;
        foreach (var o in Cars)
        {
            if (o == car || !o.Stranded || o.InPitLane) continue;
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
        PlayerStuckCarAhead = p.Finished || p.Stranded || RedFlag ? null : StrandedAhead(p, Physics.StuckCarWarningDistance, out gap);
        PlayerStuckCarGap = PlayerStuckCarAhead != null ? Math.Max(0, gap) : double.NaN;
    }

    // ------------------------------------------------------------------ red flag

    /// <summary>Red flag: the race is suspended, every car stops, then the field is put back on the grid.</summary>
    public bool RedFlag { get; private set; }

    /// <summary>Times the red flag came out in this race.</summary>
    public int RedFlagCount { get; private set; }

    private double _redFlagAt;
    private double _pileUpTimer;

    /// <summary>
    /// A stranded car that has caused a pile-up (several cars stopped around it) brings out the red flag.
    /// Races only, and never once the chequered flag is out.
    /// </summary>
    private void CheckPileUp(double dt)
    {
        if (IsOpenSession || RedFlag || FlagOut || State != RaceState.Running)
        {
            _pileUpTimer = 0;
            return;
        }

        Car? cause = null;
        foreach (var s in Cars)
        {
            if (!s.Stranded || s.Finished) continue;
            var stopped = 1; // the stranded car itself
            foreach (var o in Cars)
            {
                if (o == s || o.InPitLane || o.Finished || o.Speed >= Physics.PileUpSpeed) continue;
                if ((o.Position - s.Position).Length >= Physics.PileUpRadius) continue;
                if (Track.HasBridge && Math.Abs(Track.SignedDelta(o.TrackS, s.TrackS)) > 60) continue; // other level
                stopped++;
            }

            if (stopped >= Physics.PileUpCars) cause = s;
        }

        _pileUpTimer = cause != null ? _pileUpTimer + dt : 0;
        if (_pileUpTimer < Physics.PileUpTime) return;

        _pileUpTimer = 0;
        RedFlag = true;
        RedFlagCount++;
        _redFlagAt = Time;
        Message($"RED FLAG - pile-up at {cause!.Name}'s car! Race suspended, return to the grid", Color.FromRgb(255, 60, 60), 5);
    }

    /// <summary>
    /// After the red flag: the field lines up on the grid in the order of the last lap completed (laps first, then
    /// who crossed the line first; nobody yet: the starting grid) and the race restarts from the lights. Each car
    /// keeps its laps; the run to the line does not count as a lap, like at the start.
    /// </summary>
    private void RestartAfterRedFlag()
    {
        var order = Cars.Where(c => !c.Finished)
            .OrderByDescending(c => c.LapsCompleted)
            .ThenBy(c => c.LapStartTime)
            .ThenBy(c => c.Number)
            .ToList();
        for (var g = 0; g < order.Count; g++)
        {
            var (s, lateral) = GridSlot(g);
            var c = order[g];
            c.PlaceOnGridForRestart(Track, s, lateral, c.LapsCompleted * Track.Length + s, Time);
        }

        RedFlag = false;
        _vsc = VscPhase.None;
        ClearVscOrder();
        _pileUpTimer = 0;
        _playerWasInEntryGate = false;
        _contactSeen.Clear();
        _contactPeak.Clear();
        LooseWheels.Clear();
        PlayerStuckCarAhead = null;
        State = RaceState.Countdown;
        _lightsFrom = CountdownTime;
        UpdateStandings();
        Message($"RESTART - you line up P{PositionOf(Player)}. Wait for the lights!", Color.FromRgb(255, 220, 80), 5);
    }

    private void ResolveCollisions()
    {
        foreach (var c in Cars) c.LastVelocity = c.Velocity; // before any impact: tells who drove into whom

        // A ghost (pit exit, unstuck) only becomes solid again once it is clear of every other car:
        // never materialise inside, or right in front of, someone.
        foreach (var g in Cars)
        {
            if (g.GhostTimer <= 0 || g.GhostTimer > 0.1 || g.InPitLane) continue;
            foreach (var o in Cars)
            {
                if (o == g || o.InPitLane) continue;
                var d = (o.Position - g.Position).Length;
                if (d < 7 || d < 25 && Vec2.Dot(g.Position - o.Position, o.Forward) > 0 && o.Speed > g.Speed + 8)
                {
                    g.GhostTimer = 0.1;
                    break;
                }
            }
        }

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
            a.Speed = Math.Max(0, Vec2.Dot(va, a.Forward));
            b.Speed = Math.Max(0, Vec2.Dot(vb, b.Forward));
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
                .OrderBy(c => double.IsNaN(c.BestLap) ? 1 : 0)
                .ThenBy(c => double.IsNaN(c.BestLap) ? c.Number : c.BestLap)
                .ToList();
            return;
        }

        // Race classification: distance first (laps, then position on the lap); finishers on the same lap by
        // finish time. A lapped car that takes the flag just before you is still a lap behind.
        Standings = Cars
            .OrderByDescending(ClassifiedDistance)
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

    /// <summary>Approximate time gap (s) between a car and the leader.</summary>
    /// <summary>
    /// Time gap of <paramref name="car"/> to the player: negative when it is ahead, positive when behind.
    /// Measured as the time between both cars passing the same point. NaN when not known yet.
    /// </summary>
    public double GapToPlayer(Car car)
    {
        var p = Player;
        if (car == p || State == RaceState.Countdown) return double.NaN;
        if (car.Finished && p.Finished && car.FinishLaps == p.FinishLaps) return car.FinishTime - p.FinishTime;
        var dc = ClassifiedDistance(car);
        var dp = ClassifiedDistance(p);
        return dc >= dp
            ? -(Time - car.TimeAtProgress(dp))
            : Time - p.TimeAtProgress(dc);
    }

    /// <summary>Standings text relative to the player: "-1.4" (ahead), "+0.8" (behind), or whole laps.</summary>
    public string GapToPlayerText(Car car)
    {
        if (car == Player) return "--";
        var laps = LapsBetween(car, Player);
        if (laps != 0) return $"{(laps > 0 ? "-" : "+")}{Math.Abs(laps)} lap{(Math.Abs(laps) > 1 ? "s" : "")}";
        var gap = GapToPlayer(car);
        if (double.IsNaN(gap)) return "--";
        return gap < 0 ? $"-{-gap:0.0}" : $"+{gap:0.0}";
    }

    public string GapText(Car car)
    {
        var leader = Standings[0];
        if (car == leader) return car.Finished ? MathUtil.FormatTime(car.FinishTime) : "Leader";
        var laps = LapsBetween(leader, car);
        if (laps >= 1) return $"+{laps} lap{(laps > 1 ? "s" : "")}";
        if (car.Finished && leader.Finished) return $"+{car.FinishTime - leader.FinishTime:0.000}";
        var avg = Time > 10 && leader.Progress > 100 ? Math.Max(leader.Progress / Time, 20) : 40;
        return $"+{(ClassifiedDistance(leader) - ClassifiedDistance(car)) / avg:0.0}";
    }
}

public enum PitTyreChoice
{
    NoChange,
    Soft,
    Hard
}

/// <summary>What the player asks the crew to do at this stop.</summary>
public sealed class PitPlan
{
    public const int Rows = 3;

    /// <summary>Highlighted row in the pit window: 0 tyres, 1 fuel, 2 repairs.</summary>
    public int Row { get; set; }

    public PitTyreChoice Tyres { get; set; }

    /// <summary>Tank level (fraction) to fill up to.</summary>
    public double FuelTarget { get; set; }

    public bool Repair { get; set; }
}

/// <summary>A wheel torn off a car: it rolls away and lies there until the marshals clear it.</summary>
public sealed class LooseWheel
{
    public Vec2 Position { get; set; }
    public Vec2 Velocity { get; set; }
    public double Angle { get; set; }
    public int TrackIndex { get; set; }
    public double LostAt { get; init; }
}
