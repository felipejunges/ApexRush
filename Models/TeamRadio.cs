using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexRush.Models;

/// <summary>
/// The player's race engineer: short messages about gaps, tyres, fuel, the pit window and angry rivals. One message at a
/// time, with a pause between them; urgent ones jump the queue, and old news is dropped.
/// </summary>
public sealed class TeamRadio
{
    private const double ShowTime = 6;
    private const double Pause = 5;
    private const double MaxAge = 6;

    private readonly Race _race;
    private readonly List<(string Text, bool Urgent, double At)> _queue = new();
    private readonly Dictionary<string, double> _lastSaid = new();
    private double _shownAt = double.NegativeInfinity;
    private int _lap;
    private bool _halfLapDone;
    private bool _pitWindowDone;
    private bool _vscOn;
    private bool _vscEnding;
    private bool _finished;
    private Car? _gapTo;
    private double _gapBefore = double.NaN;

    public TeamRadio(Race race) => _race = race;

    /// <summary>The last message sent (it stays readable after <see cref="IsTalking"/> ends).</summary>
    public string Text { get; private set; } = "";

    public bool IsTalking => Text.Length > 0 && _race.Time - _shownAt < ShowTime;

    /// <summary>Raised when a message goes out.</summary>
    public event Action<string>? Said;

    /// <summary>Queues a message, unless the same <paramref name="topic"/> came up less than <paramref name="every"/> seconds ago.</summary>
    private void Say(string topic, string text, double every = 45, bool urgent = false)
    {
        if (_lastSaid.TryGetValue(topic, out var last) && _race.Time - last < every) return;
        _lastSaid[topic] = _race.Time;
        if (urgent) _queue.Insert(_queue.Count(m => m.Urgent), (text, true, _race.Time)); // before the ordinary ones
        else _queue.Add((text, false, _race.Time));
    }

    /// <summary>A computer driver now holds a grudge against the player.</summary>
    public void RivalAngry(Car rival)
    {
        Say("angry" + rival.Name, $"{rival.Name} is furious about that contact. Expect a fight.", 60, true);
        _lastSaid["lunge"] = _lastSaid["block"] = _race.Time; // that says it all for now
    }

    public void Update()
    {
        var p = _race.Player;
        if (p.Finished)
        {
            if (!_finished && !_race.IsOpenSession)
            {
                var place = _race.PositionOf(p);
                _queue.Clear();
                Say("end", place == 1 ? "P1! You won it! Brilliant drive!" : place <= 3 ? $"P{place}! That's a podium. Great job!" : $"P{place}. Good effort, bring it home.", 0, true);
            }
            _finished = true;
        }
        else if (p.Ai == null)
        {
            Watch(p);
            if (_race.IsOpenSession) SessionLap(p);
            else WatchRace(p);
        }

        // Send the next message.
        _queue.RemoveAll(m => _race.Time - m.At > MaxAge + (m.Urgent ? ShowTime : 0));
        if (_queue.Count == 0 || _race.Time - _shownAt < (_queue[0].Urgent ? 2 : ShowTime + Pause)) return;
        Text = _queue[0].Text;
        _queue.RemoveAt(0);
        _shownAt = _race.Time;
        Said?.Invoke(Text);
    }

    /// <summary>State of the car: any session.</summary>
    private void Watch(Car p)
    {
        if (p.InPitLane || p.Stranded) return;
        if (p.HasLostWheel) Say("wheel", "We've lost a wheel. Bring it in slowly, or stop and call the truck.", 40, true);
        else if (p.Damage >= 0.25)
            Say("damage", $"The car is damaged, about {p.Damage * Physics.DamageTopSpeedLoss * Physics.TopSpeed * 3.6:0} km/h down. " +
                          $"Repairs take {p.Damage * Physics.FullRepairTime:0} s.", 90);
        if (p.TyreWear > 0.6) Say("tyres", "Your tyres are going off. Brake earlier, and think about a stop.", 100);
    }

    private void SessionLap(Car p)
    {
        if (p.LapsCompleted == _lap) return;
        _lap = p.LapsCompleted;
        if (!p.LapValid || double.IsNaN(p.LastLap) || _race.Standings.Count < 2) return;
        var place = _race.PositionOf(p);
        var best = _race.Standings[0].BestLap;
        if (place == 1) Say("time", $"P1! {_race.Standings[1].Name} is next.", 0);
        else if (!double.IsNaN(p.BestLap)) Say("time", $"P{place}, {p.BestLap - best:0.000} s off {_race.Standings[0].Name}.", 0);
    }

    private void WatchRace(Car p)
    {
        if (_race.RedFlag) return;
        if (_race.VscActive != _vscOn)
        {
            _vscOn = _race.VscActive;
            if (_vscOn)
                Say("vsc", NeedsStop(p) && !p.InPitLane ? "Virtual safety car. A stop is cheaper now: box if you can."
                    : "Virtual safety car. Hold your place, the battery is charging.", 0, true);
        }
        if (_race.VscEnding && !_vscEnding) Say("green", "Get ready, green flag coming.", 0, true);
        _vscEnding = _race.VscEnding;

        var place = _race.PositionOf(p);
        var ahead = place > 1 ? _race.Standings[place - 2] : null;
        var behind = place < _race.Standings.Count ? _race.Standings[place] : null;
        if (ahead is { InPitLane: true } or { Finished: true }) ahead = null;
        if (behind is { InPitLane: true } or { Finished: true }) behind = null;

        if (_lap == 0 && p.LapsCompleted == 0 && _race.Time > 12)
            Say("start", place == 1 ? "Good start, you lead." : $"You're P{place}. {_race.Standings[0].Name} leads.", 1e9);
        if (p.LapsCompleted != _lap)
        {
            _lap = p.LapsCompleted;
            _halfLapDone = _pitWindowDone = false;
            if (_race.Settings.Mode == RaceMode.Laps && _lap == _race.Settings.Laps - 1)
                Say("last", ahead != null && Gap(p, ahead) is < 2 and var g ? $"Last lap! {ahead.Name} is only {g:0.0} s ahead. Go!" : "Last lap. Keep it clean.", 0, true);
        }

        if (p.InPitLane || p.Stranded) return;
        var into = p.Progress / _race.Track.Length - p.LapsCompleted;
        if (into > 0.45 && !_halfLapDone && p.LapsCompleted >= 0)
        {
            _halfLapDone = true;
            Fuel(p);
            if (!_race.VscActive) Gaps(p, ahead, behind);
        }

        var toEntry = _race.Track.DistanceToPitEntry(p.TrackS);
        if (toEntry is > 250 and < 700 && !_pitWindowDone)
        {
            _pitWindowDone = true;
            PitWindow(p);
        }

        if (_race.VscActive) return;
        if (behind != null && behind.GrudgeAgainst(p) >= Physics.GrudgeRival && Gap(behind, p) < 1.2)
            Say("lunge", $"{behind.Name} is right behind and still angry. Watch for a lunge.", 50, true);
        if (ahead != null && ahead.GrudgeAgainst(p) >= Physics.GrudgeRival && Gap(p, ahead) < 1.2)
            Say("block", $"{ahead.Name} has a grudge. Expect them to block you.", 50, true);
    }

    /// <summary>Seconds <paramref name="car"/> is behind <paramref name="ahead"/> in the race.</summary>
    private double Gap(Car car, Car ahead)
    {
        var t = _race.Time - ahead.TimeAtProgress(car.Progress);
        return double.IsNaN(t) ? double.PositiveInfinity : t;
    }

    /// <summary>Worth a mention only when the other car's tyres are clearly older or fresher than ours.</summary>
    private string Tyres(Car c) => (c.TyreWear - _race.Player.TyreWear) switch
    {
        > 0.25 => ", on older tyres",
        < -0.25 => ", on fresher tyres",
        _ => ""
    };

    private void Gaps(Car p, Car? ahead, Car? behind)
    {
        var gapAhead = ahead != null ? Gap(p, ahead) : double.PositiveInfinity;
        var gapBehind = behind != null ? Gap(behind, p) : double.PositiveInfinity;
        var gained = ahead == _gapTo ? _gapBefore - gapAhead : double.NaN;
        _gapTo = ahead;
        _gapBefore = gapAhead;
        if (gapBehind < 1 && gapBehind < gapAhead)
            Say("gaps", $"{behind!.Name} is {gapBehind:0.0} s behind{Tyres(behind)}. Defend.", 20);
        else if (gapAhead < 30)
            Say("gaps", $"{ahead!.Name} is {gapAhead:0.0} s ahead{Tyres(ahead)}." +
                        (Math.Abs(gained) > 5 ? "" : gained > 0.15 ? $" You took {gained:0.0} s last lap." : gained < -0.15 ? $" You lost {-gained:0.0} s last lap." : ""), 20);
        else if (gapBehind < 30) Say("gaps", $"{behind!.Name} is {gapBehind:0.0} s behind{Tyres(behind)}.", 20);
    }

    private double LapsLeft(Car p) => _race.EstimateRemainingDistance(p) / _race.Track.Length;

    private bool ShortOfFuel(Car p) => p.Fuel < _race.FuelNeededToFinish(p);

    private bool NeedsStop(Car p) => LapsLeft(p) > 1 && (ShortOfFuel(p) || p.TyreWear > 0.55 && LapsLeft(p) > 2 || p.Damage >= 0.3 || p.HasLostWheel);

    private double FuelLaps(Car p) => p.Fuel / (_race.FuelNeededToFinish(p) / Math.Max(0.1, LapsLeft(p)));

    private void Fuel(Car p)
    {
        if (p.LapsCompleted < 1 || !ShortOfFuel(p)) return;
        Say("fuel", $"Fuel for {FuelLaps(p):0.0} laps, {LapsLeft(p):0.0} to go. We need a stop.", 150);
    }

    /// <summary>Just before the pit entry, when a stop is needed: where in the traffic would the car rejoin?</summary>
    private void PitWindow(Car p)
    {
        if (p.PitRequested || !NeedsStop(p)) return;
        // Short of fuel only: no hurry while there is enough for this lap and the next one.
        if (p.TyreWear <= 0.55 && p.Damage < 0.3 && !p.HasLostWheel && FuelLaps(p) > 1.8) return;
        var t = _race.Track;
        var pace = !double.IsNaN(p.BestLap) ? t.Length / p.BestLap : 45;
        var lane = t.PitExitS - t.PitEntryS;
        var fuel = Math.Max(0, Math.Min(1, _race.FuelNeededToFinish(p)) - p.Fuel) / Physics.RefuelRate;
        var stop = Math.Max(Physics.TyreChangeTime, Math.Max(fuel, p.Damage * Physics.FullRepairTime)) + 3; // slowing down and pulling away
        var lost = lane / Physics.PitSpeedLimit - lane / pace + stop;
        var rejoin = t.WrapS(p.TrackS - lost * pace); // where it will be among the cars that stay out
        var traffic = _race.Cars.Where(c => c != p && !c.InPitLane && !c.Finished && Math.Abs(t.SignedDelta(c.TrackS, rejoin)) < 1.5 * pace)
            .OrderBy(c => Math.Abs(t.SignedDelta(c.TrackS, rejoin))).FirstOrDefault();
        var place = 1 + _race.Cars.Count(c => c != p && _race.ClassifiedDistance(c) > p.Progress - lost * pace);
        Say("window", traffic == null
            ? $"Box now! You'd come out P{place} in clear air."
            : $"If you box now you'd come out P{place}, near {traffic.Name}.", 0, true);
    }
}
