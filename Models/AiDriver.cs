using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexRush.Models;

/// <summary>
/// Computer driver: follows the optimised racing line with pure-pursuit steering, plans braking
/// from the curvature ahead (taking its own tyre wear into account), overtakes, uses DRS and KERS, and pits.
/// </summary>
public sealed class AiDriver
{
    private readonly Random _rnd;
    private double _laneOffset;
    private bool _yieldGentle;
    private double _liftTimer;
    private bool _liftUsed;

    /// <summary>
    /// Lift and coast: shortly before the braking point of a real braking zone (not small corrections
    /// mid-corner) come off the throttle so the generator charges the battery. Each driver has their own habit
    /// (see <see cref="LiftTime"/>, <see cref="LiftChance"/>, <see cref="LiftBelowBattery"/>) and decides once per
    /// braking zone; in a fight with the car ahead, aggressive drivers keep their foot down.
    /// </summary>
    private bool Lifting(Car car, Track track, double liftSpeed, double cornerSpeed, bool fighting, double dt)
    {
        if (_liftTimer > 0)
        {
            _liftTimer -= dt;
            return _liftTimer > 0;
        }

        var inWindow = car.Speed > liftSpeed + 0.4 && car.Speed - cornerSpeed > 10;
        _liftWindowTime = inWindow ? _liftWindowTime : 0;
        if (!inWindow)
        {
            _liftUsed = false; // re-armed for the next braking zone
            return false;
        }

        if (_liftUsed || LiftTime <= 0 || !car.AutoCharge || car.InPitLane || track.LineRadiusAtIndex(car.TrackIndex) <= 150)
            return false;
        // The window opens AiLiftWindow seconds before the braking point; a driver who lifts for less waits
        // inside it, so the lift still ends at the braking point.
        _liftWindowTime += dt;
        if (_liftWindowTime < Physics.AiLiftWindow - LiftTime) return false;
        _liftUsed = true; // one decision per braking zone
        if (car.KersBattery >= LiftBelowBattery) return false;
        if (_rnd.NextDouble() > LiftChance) return false;
        if (fighting && _rnd.NextDouble() < Aggression) return false;
        _liftTimer = LiftTime * (0.85 + 0.3 * _rnd.NextDouble());
        return true;
    }

    private double _liftWindowTime;

    /// <summary>How long this driver lifts before braking to charge the battery (s); 0 = never does it.</summary>
    public double LiftTime { get; }

    /// <summary>Chance of lifting at any one braking zone.</summary>
    public double LiftChance { get; }

    /// <summary>Only lifts while the battery is below this level.</summary>
    public double LiftBelowBattery { get; }
    private double _laneTarget;
    private double _mistakeTimer;
    private double _mistakeSteer;
    private double _nextMistake;

    // Form: a slowly drifting pace multiplier, so a driver has good and bad spells during the race.
    private double _form = 1;
    private double _formTarget = 1;
    private double _formTimer;

    public AiDriver(Difficulty difficulty, int seed)
    {
        Difficulty = difficulty;
        _rnd = new Random(seed);
        (CornerSkill, TopSpeedFactor, BrakeSkill, MistakeInterval) = difficulty switch
        {
            Difficulty.Easy => (0.74, 0.93, 0.70, 18.0),
            Difficulty.Medium => (0.86, 0.97, 0.82, 40.0),
            _ => (0.95, 1.0, 0.93, 120.0)
        };

        // Personality: every driver gets their own talent mix, so the field spreads out instead of
        // running as a train. A shared "talent" makes some drivers generally quicker than others.
        var talent = Spread();
        CornerSkill = Math.Min(0.975, CornerSkill * (1 + 0.055 * talent + 0.025 * Spread()));
        TopSpeedFactor = Math.Min(1.015, TopSpeedFactor * (1 + 0.025 * talent + 0.015 * Spread()));
        BrakeSkill = Math.Clamp(BrakeSkill * (1 + 0.06 * talent + 0.05 * Spread()), 0.55, 0.98);
        MistakeInterval *= 0.6 + 0.8 * _rnd.NextDouble();
        Consistency = 0.4 + 0.6 * _rnd.NextDouble();
        Aggression = _rnd.NextDouble();
        ReactionTime = 0.12 + 0.5 * _rnd.NextDouble();
        TyreLimit = 0.62 + 0.16 * _rnd.NextDouble();
        WeatherPatience = -0.1 + 0.25 * new Random(seed ^ 0x5EA).NextDouble();
        TyreRuleStop = 0.3 + 0.4 * new Random(seed ^ 0x7E2).NextDouble();
        // Lift-and-coast habit: about one driver in five never does it; the others lift for 0.4-1.5 s,
        // at some or all braking zones, some only when the battery is getting low.
        LiftTime = _rnd.NextDouble() < 0.2 ? 0 : 0.4 + 1.1 * _rnd.NextDouble();
        LiftChance = 0.4 + 0.6 * _rnd.NextDouble();
        LiftBelowBattery = 0.45 + 0.55 * _rnd.NextDouble();
        _nextMistake = MistakeInterval * (0.5 + _rnd.NextDouble());
    }

    /// <summary>Random value in [-1, 1], weighted towards the middle.</summary>
    private double Spread() => _rnd.NextDouble() + _rnd.NextDouble() - 1;

    public Difficulty Difficulty { get; }

    /// <summary>Fraction of the available grip the AI is willing to use in corners.</summary>
    public double CornerSkill { get; }

    public double TopSpeedFactor { get; }
    public double BrakeSkill { get; }
    public double MistakeInterval { get; }

    /// <summary>1 = metronome, lower = bigger swings of form during the race.</summary>
    public double Consistency { get; }

    /// <summary>0..1: how early it pulls out to overtake and how closely it follows.</summary>
    public double Aggression { get; }

    // Level crossing: on each approach the driver may simply not look (aggressive drivers more often).
    private bool _junctionCareless;
    private bool _nearJunction;

    /// <summary>Chance of ignoring crossing traffic on one approach to a level crossing.</summary>
    public double JunctionMissChance => 0.12 + 0.28 * Aggression;

    /// <summary>Seconds before reacting to the lights at the start.</summary>
    public double ReactionTime { get; }

    /// <summary>Tyre wear at which it decides to pit for new tyres.</summary>
    public double TyreLimit { get; }

    /// <summary>When the weather changes, some stop early and others wait (added to the wetness they react at).</summary>
    public double WeatherPatience { get; }

    /// <summary>Stopping only to use both dry compounds (<see cref="Race.TyreRuleNeeds"/>): after this share of the race.</summary>
    public double TyreRuleStop { get; }

    // Corner-to-corner variation: no driver hits every braking point and apex the same way. A small random
    // change of the grip and braking used, re-rolled every few seconds; inconsistent drivers vary more.
    private double _noise;
    private double _noiseTarget;
    private double _noiseTimer;

    private void UpdateForm(double dt)
    {
        _noiseTimer -= dt;
        if (_noiseTimer <= 0)
        {
            _noiseTimer = 1.5 + _rnd.NextDouble() * 3.5;
            _noiseTarget = Spread() * 0.03 * (1.3 - Consistency);
        }

        _noise = MathUtil.MoveTowards(_noise, _noiseTarget, 0.02 * dt);

        _formTimer -= dt;
        if (_formTimer <= 0)
        {
            _formTimer = 4 + _rnd.NextDouble() * 10;
            _formTarget = 1 + (_rnd.NextDouble() * 2 - 1) * 0.035 * (1.2 - Consistency);
        }

        _form = MathUtil.MoveTowards(_form, _formTarget, 0.004 * dt);
    }


    // Lost wheel: decided once, when it happens - stop and call the tow, or limp to the pits / the finish (Race.TowPaysOff).
    private bool _wheelLossDecided;
    private bool _stopForTow;

    private void DecideOnLostWheel(Car car, Race race)
    {
        if (!car.HasLostWheel || car.InPitLane || car.Finished)
        {
            _wheelLossDecided = _stopForTow = false;
            return;
        }

        if (!_wheelLossDecided && race.State != RaceState.Countdown)
        {
            _wheelLossDecided = true;
            _stopForTow = race.TowPaysOff(car);
            car.PitRequested = !_stopForTow && !race.OnFinalLap(car);
        }

        if (_stopForTow && car.Velocity.Length < Physics.TowRequestSpeed) race.RequestTow(car);
    }

    /// <summary>
    /// Under the VSC: speed that keeps the car in a single file. Alongside a car that is ahead in the race, drop back
    /// behind it (cars side by side when the VSC came out would otherwise stay that way, both held to the same limit);
    /// in line behind a car, keep <paramref name="followRoom"/> to it. Closing up on the queue (or on a car it may
    /// pass), brake in time: the speeds can be very different, as only the leader is held to the limit then.
    /// </summary>
    private static double VscSingleFileSpeed(Car car, Track track, IReadOnlyList<Car> cars, Race race, Car? ahead, double aheadGap, double followRoom, double decel)
    {
        var speed = double.PositiveInfinity;
        foreach (var other in cars)
        {
            if (other == car || other.InPitLane || other.Stranded || other.GhostTimer > 0 || car.GhostTimer > 0) continue;
            var ds = track.SignedDelta(other.TrackS, car.TrackS);
            if (ds < -8 || ds > (race.VscOrdering ? Physics.VscQueueLook : 40)) continue;
            var mayPass = race.VscMayPass(car, other);
            var inLine = Math.Abs(other.Lateral - car.Lateral) < 2.8;
            // A (nearly) stopped car off our line is driven past: queueing up behind it would block the track.
            var queueing = !mayPass && !other.OffTrack && other.Speed > 12 && (!race.VscWavedBy(other) || race.VscWavedBy(car)); // a waved-by car is only passing through
            if (ds > 8 && (inLine || queueing))
                speed = Math.Min(speed, Math.Sqrt(other.Speed * other.Speed + 1.4 * decel * Math.Max(0, ds - (mayPass ? 25 : followRoom))) + (mayPass ? 5 : 0));
            // Alongside: ahead in the race, or on the road when they are laps apart (and the safety car always).
            var isAhead = other == race.SafetyCar.Car || (Math.Abs(other.Progress - car.Progress) > track.Length / 2 ? ds > 0 : other.Progress > car.Progress);
            if (ds > 8 || mayPass || inLine || other.Finished || !isAhead) continue;
            speed = Math.Min(speed, other.Speed - 4); // alongside, and it is ahead: slot in behind it
        }

        if (ahead != null && !race.VscMayPass(car, ahead) && Math.Abs(ahead.Lateral - car.Lateral) < 2.8 && aheadGap < followRoom)
            speed = Math.Min(speed, ahead.Speed - 1 - (followRoom - aheadGap) * 0.3);
        return Math.Max(speed, 0);
    }

    // Pit exit
    private bool _joining; // out of the pits, not yet among the others
    private double _roomForExit; // 0..1: how far it has moved over for a car coming out of the pits

    /// <summary>Out of the pits: along the exit line, then on beside the edge while faster cars come from behind (on the straight only).</summary>
    private bool StayAtPitExit(Car car, Track track, IReadOnlyList<Car> cars)
    {
        if (car.OnPitExit) return _joining = true;
        if (!_joining) return false;
        var past = track.SignedS(car.TrackS) - track.PitExitLineEndS;
        _joining = past is >= 0 and < 120 && track.LineRadius[track.Wrap(car.TrackIndex + 20)] > 200 && track.LineRadius[car.TrackIndex] > 200 &&
                   cars.Any(o => o != car && !o.InPitLane && o.GhostTimer <= 0 && track.SignedDelta(car.TrackS, o.TrackS) is > -7 and var gap &&
                                 gap < 8 + Math.Max(0, o.Speed - car.Speed) * 2.5);
        if (_joining) return true;
        _laneOffset = car.Lateral - track.LineOffsetAt(car.TrackS); // from here over to the racing line, gradually
        return false;
    }

    /// <summary>A car is coming out of the pits just ahead or alongside: the lane beside the exit line belongs to it.</summary>
    private static bool PitExitBusy(Car car, Track track, IReadOnlyList<Car> cars)
    {
        var s = track.SignedS(car.TrackS);
        if (s < track.PitExitLineStartS - 160 || s > track.PitExitLineEndS) return false;
        foreach (var o in cars)
            if (o != car && (o.OnPitExit || o.Pit is PitPhase.ToExit or PitPhase.DriveThrough && track.SignedS(o.TrackS) > track.PitLaneEndS - 30) &&
                track.SignedDelta(o.TrackS, car.TrackS) is > -10 and < 160) return true;
        return false;
    }

    // Stuck: back out, then drive on; again, a bit further, when that was not enough.
    private double _recoveringSince = double.NaN;
    private bool _backing;
    private double _recoverTime; // in this phase
    private double _backed; // metres in this attempt
    private double _waitedForTraffic;
    private double _noProgress;
    private int _attempts;

    /// <summary>Drives a stranded car (<see cref="Car.Stranded"/>): reverse with the nose turning back towards the track, then forwards.</summary>
    public void Recover(Car car, Track track, IReadOnlyList<Car> cars, double dt, Race race)
    {
        if (_recoveringSince != car.StrandedAt)
        {
            _recoveringSince = car.StrandedAt;
            _attempts = 0;
            StartBacking();
        }

        _recoverTime += dt;
        if (!_backing)
        {
            Drive(car, track, cars, dt, race);
            _noProgress = car.Speed < 1 ? _noProgress + dt : 0;
            if (_noProgress > 1.2) StartBacking();
            return;
        }

        if (_stopForTow) // three wheels: it has decided to be towed
        {
            Drive(car, track, cars, dt, race);
            return;
        }

        var edge = track.HalfWidth - 2.2;
        var target = track.PointAt(car.TrackS + 15, MathUtil.Clamp(car.Lateral, -edge, edge) * 0.6);
        var error = MathUtil.WrapAngle((target - car.Position).Angle - car.Heading);
        _backed += car.ReverseSpeed * dt;
        var blocked = _recoverTime > 1.2 && car.ReverseSpeed < 0.4;
        if (blocked || _recoverTime > 6 || _backed > 4 + 3 * Math.Min(_attempts, 3) || _backed > 3 && Math.Abs(error) < 0.15)
        {
            _backing = false;
            _recoverTime = _noProgress = 0;
            Drive(car, track, cars, dt, race);
            return;
        }

        car.Reverse = true;
        car.DrsRequested = false;
        car.Steer = MathUtil.Clamp(-error * 2.5, -1, 1);
        // Not into the path of a car that is about to come past.
        var wait = _waitedForTraffic < 4 && TrafficBehind(car, cars);
        if (wait)
        {
            _waitedForTraffic += dt;
            _recoverTime -= dt;
        }

        car.Throttle = wait ? 0 : 0.8;
        car.Brake = wait ? 1 : 0;
    }

    private void StartBacking()
    {
        _backing = true;
        _attempts++;
        _recoverTime = _backed = _waitedForTraffic = 0;
    }

    /// <summary>A car on its way to the space behind this one, there within two seconds.</summary>
    private static bool TrafficBehind(Car car, IReadOnlyList<Car> cars)
    {
        var space = car.Position - car.Forward * 5;
        foreach (var other in cars)
        {
            if (other == car || other.InPitLane || other.GhostTimer > 0 || other.Speed < 4) continue;
            var to = space - other.Position;
            var along = Vec2.Dot(to, other.Forward);
            if (along > 0 && along < 4 + other.Speed * 2 && Math.Abs(Vec2.Dot(to, other.Forward.Perp)) < 3.5) return true;
        }

        return false;
    }

    public void Drive(Car car, Track track, IReadOnlyList<Car> cars, double dt, Race race)
    {
        car.Reverse = false;
        var v = Math.Max(car.Speed, 0.1);
        UpdateForm(dt);
        DecideOnLostWheel(car, race);

        // Wedged against another car: no ghosting - the race strands the cars (Race.UpdateStranded) and they reverse out (Recover).
        var overtakeGap = 22 + 14 * Aggression;
        foreach (var other in cars)
            if (other != car && car.GrudgeAgainst(other) >= Physics.GrudgeRival && track.SignedDelta(other.TrackS, car.TrackS) is > 0 and < 40)
                overtakeGap = 38;
        var vscOn = race.Neutralised;
        var followRoom = vscOn ? Physics.VscFollowRoom : 9 - 4 * Aggression;

        // --- Traffic: find car directly ahead ---
        Car? ahead = null;
        var aheadGap = double.MaxValue;
        foreach (var other in cars)
        {
            if (other == car || other.InPitLane || other.GhostTimer > 0 || car.GhostTimer > 0) continue;
            var gap = track.WrapS(other.TrackS - car.TrackS);
            if (gap > 0 && gap < 40 && gap < aheadGap)
            {
                aheadGap = gap;
                ahead = other;
            }
        }

        var lineOffsetHere = track.LineOffsetAt(car.TrackS);
        var maxLane = track.HalfWidth - 2.2;
        // Under the VSC: single file on the racing line, no fighting - except, once the danger is gone, to get back into the marked order.
        var mayPass = ahead != null && (!vscOn || race.VscMayPass(car, ahead));
        if (vscOn && !mayPass) _laneTarget = 0;
        if (ahead != null && mayPass && aheadGap < overtakeGap && Math.Abs(ahead.Lateral - (lineOffsetHere + _laneOffset)) < 3.2)
        {
            // Pick the side with more room relative to the car ahead.
            var left = ahead.Lateral - 3.8;
            var right = ahead.Lateral + 3.8;
            var leftOk = left > -maxLane;
            var rightOk = right < maxLane;
            double chosen;
            if (leftOk && rightOk) chosen = Math.Abs(left - car.Lateral) < Math.Abs(right - car.Lateral) ? left : right;
            else chosen = leftOk ? left : right;
            _laneTarget = MathUtil.Clamp(chosen - lineOffsetHere, -2 * maxLane, 2 * maxLane);
        }
        else if (ahead == null || aheadGap > 40)
        {
            _laneTarget = 0;
        }

        // Grudges: go after the car that hit us (look for a way past earlier, follow closer, brake a little later)...
        var chase = ahead != null && mayPass && aheadGap < 40 ? car.GrudgeAgainst(ahead) : 0;
        if (chase < Physics.GrudgeRival || car.Finished) chase = 0;
        followRoom -= 2.5 * chase;
        // ...and on a straight, move across in front of it when it comes from behind.
        if (!vscOn && !car.Finished && !car.PitRequested && !car.DriveThroughPlanned && !car.HasLostWheel && (ahead == null || aheadGap > overtakeGap) && race.OnStraight(car))
        {
            foreach (var other in cars)
            {
                if (other == car || other.InPitLane || other.GhostTimer > 0 || car.GrudgeAgainst(other) < Physics.GrudgeRival) continue;
                var behind = track.SignedDelta(car.TrackS, other.TrackS);
                if (behind < 9 || behind > 30 || other.Speed < car.Speed - 1) continue; // too close: no swerving into it
                _laneTarget = MathUtil.Clamp(other.Lateral, -maxLane, maxLane) - lineOffsetHere;
                break;
            }
        }

        // Blue flag on a straight: move over to the side away from the faster car (corners are driven normally).
        var yielding = car.BlueFlagFor != null && race.OnStraight(car);
        if (yielding)
        {
            // Move away from the faster car (it passes on the side it is already on).
            var side = car.BlueFlagFor!.Lateral >= car.Lateral ? -1 : 1;
            _laneTarget = side * maxLane - lineOffsetHere;
        }

        // VSC: gained a place - move aside (once the car is close behind) and let it back past.
        var giveBackTo = vscOn ? race.VscGiveBackTo(car) : null;
        if (giveBackTo != null && !yielding && track.SignedDelta(car.TrackS, giveBackTo.TrackS) < 60)
        {
            var side = giveBackTo.Lateral >= car.Lateral ? -1 : 1;
            _laneTarget = side * maxLane - lineOffsetHere;
        }

        // VSC wave-by: the queue keeps to the right while lapped cars go past it on the left.
        var passingQueue = false;
        var beingPassed = false;
        if (race.VscOrdering && giveBackTo == null)
        {
            var side = 0;
            foreach (var other in cars)
            {
                if (other == car || other.InPitLane || other.Finished) continue;
                var ds = track.SignedDelta(other.TrackS, car.TrackS);
                if (race.VscWavingPast(car, other) && ds is > -8 and < 70) side = -1;
                else if (side == 0 && race.VscWavingPast(other, car) && ds is > -90 and < 8) side = 1;
            }
            passingQueue = side < 0;
            beingPassed = side > 0;
            if (side != 0) _laneTarget = side * Math.Min(maxLane, 3.8) - lineOffsetHere;
        }

        // Stranded car ahead (double yellow), or one stopped under the VSC: move to the side of the track with room to get past it.
        var stuck = race.ObstacleAhead(car, Physics.StuckCarWarningDistance, out var stuckGap);
        if (stuck != null && !yielding)
        {
            const double clearance = 3.8;
            var lineThere = track.LineOffsetAt(stuck.TrackS);
            // Several cars may be stopped together: look for a way past all of them.
            double Room(double lateral)
            {
                var room = double.PositiveInfinity;
                foreach (var o in cars)
                    if (o != car && race.IsObstacle(o) && Math.Abs(track.SignedDelta(o.TrackS, stuck.TrackS)) < 12)
                        room = Math.Min(room, Math.Abs(lateral - o.Lateral));
                return room;
            }

            if (Room(lineThere + _laneTarget) < clearance)
            {
                // The nearest place with enough room, or else the one with the most.
                var chosen = stuck.Lateral >= 0 ? -maxLane : maxLane;
                var best = Math.Min(Room(chosen), clearance);
                void Try(double lateral)
                {
                    if (Math.Abs(lateral) > maxLane) return;
                    var room = Math.Min(Room(lateral) + 1e-6, clearance);
                    if (room < best || room == best && Math.Abs(lateral - car.Lateral) >= Math.Abs(chosen - car.Lateral)) return;
                    chosen = lateral;
                    best = room;
                }

                Try(-chosen);
                foreach (var o in cars)
                {
                    if (o == car || !race.IsObstacle(o) || Math.Abs(track.SignedDelta(o.TrackS, stuck.TrackS)) >= 12) continue;
                    Try(o.Lateral - clearance);
                    Try(o.Lateral + clearance);
                }

                _laneTarget = chosen - lineThere;
            }
        }

        // Lost a wheel and stopping for the tow: pull over to the edge, out of the way.
        if (_stopForTow) _laneTarget = (car.Lateral < 0 ? -1 : 1) * maxLane - lineOffsetHere;

        // Side awareness: keep a car's width of room from anyone alongside.
        const double usualSideGap = 3.4;
        foreach (var other in cars)
        {
            if (other == car || other.InPitLane || other.GhostTimer > 0 || car.GhostTimer > 0) continue;
            var ds = track.WrapS(other.TrackS - car.TrackS + track.Length / 2) - track.Length / 2;
            if (Math.Abs(ds) > 6.5) continue;
            var grudge = vscOn ? 0 : car.GrudgeAgainst(other);
            var sideGap = grudge >= Physics.GrudgeRival ? usualSideGap - 0.6 * grudge : usualSideGap; // gives a rival less room
            var desired = lineOffsetHere + _laneTarget;
            var diff = desired - other.Lateral;
            if (Math.Abs(diff) >= sideGap) continue;
            var away = car.Lateral >= other.Lateral ? other.Lateral + sideGap : other.Lateral - sideGap;
            if (Math.Abs(away) > maxLane) away = car.Lateral >= other.Lateral ? other.Lateral - sideGap : other.Lateral + sideGap;
            _laneTarget = MathUtil.Clamp(away, -maxLane, maxLane) - lineOffsetHere;
        }

        _laneOffset = MathUtil.MoveTowards(_laneOffset, _laneTarget, (stuck != null && stuckGap < 40 ? 6.0 : 3.0) * dt); // quicker around a stopped car

        // Moving over for the pit entry: wait (and drop back) while a car alongside is in the way,
        // instead of squeezing it into the wall.
        var pitApproach = (car.PitRequested || car.DriveThroughPlanned) && track.DistanceToPitEntry(car.TrackS) < 300;
        var pitBlocked = false;
        if (pitApproach)
        {
            foreach (var other in cars)
            {
                if (other == car || other.InPitLane || other.GhostTimer > 0 || car.GhostTimer > 0) continue;
                var ds = track.WrapS(other.TrackS - car.TrackS + track.Length / 2) - track.Length / 2;
                if (Math.Abs(ds) < 7 && (other.Lateral - car.Lateral) * track.PitSign > 0) pitBlocked = true;
            }
        }

        // --- Steering (pure pursuit) ---
        var look = 7 + v * 0.32;
        var targetS = car.TrackS + look;
        var lat = MathUtil.Clamp(track.LineOffsetAt(targetS) + _laneOffset, -maxLane, maxLane);
        if (pitApproach && !pitBlocked)
            lat = track.PitSign * maxLane; // move over toward the pit entry side

        // Pit exit: a car coming out keeps to its lane beside the line, the others leave that lane free.
        var leavingPits = StayAtPitExit(car, track, cars);
        _roomForExit = MathUtil.MoveTowards(_roomForExit, !leavingPits && PitExitBusy(car, track, cars) ? 1 : 0, dt);
        if (leavingPits) lat = track.PitExitPath(track.SignedS(targetS));
        else if (_roomForExit > 0)
        {
            var free = track.HalfWidth - Track.PitExitLineOffset - 1.5; // on the pit side
            lat -= track.PitSign * Math.Max(0, lat * track.PitSign - free) * _roomForExit;
        }
        var target = track.PointAt(targetS, lat);
        var toTarget = target - car.Position;
        var alpha = MathUtil.WrapAngle(toTarget.Angle - car.Heading);
        var ld = Math.Max(toTarget.Length, 1);
        var kappa = 2 * Math.Sin(alpha) / ld;
        var desiredYaw = kappa * v;
        var steer = desiredYaw / Physics.YawPerSteer(v);
        // Facing the wrong way (after a spin): pure pursuit fades out when the target is beside or behind the car -
        // full lock towards it, slowly, to turn around and rejoin.
        var turningAround = Math.Abs(alpha) > Math.PI / 3;
        if (turningAround) steer = Math.Sign(alpha);

        // Random mistakes (mostly on easy)
        _nextMistake -= dt;
        if (_nextMistake <= 0)
        {
            _mistakeTimer = 0.4 + _rnd.NextDouble() * 0.5;
            _mistakeSteer = (_rnd.NextDouble() - 0.5) * 0.8;
            _nextMistake = MistakeInterval * (0.5 + _rnd.NextDouble());
        }

        if (_mistakeTimer > 0)
        {
            _mistakeTimer -= dt;
            steer += _mistakeSteer;
        }

        car.Steer = MathUtil.Clamp(steer, -1, 1);

        // --- Speed planning ---
        var vsc = race.SpeedLimited(car);
        var maxLat = car.MaxLateral(false) * Math.Min(0.985, CornerSkill * _form * (1 + _noise) * (1 + 0.02 * chase)) * (vsc || beingPassed ? Physics.VscCornerFactor : passingQueue ? Physics.VscPassCornerFactor : 1);
        // Overheating tyres: take the corners a little below the limit until they have cooled down.
        if (car.TyresHot) maxLat *= 1 - 0.1 * Math.Min(1, (car.TyreTemp - Physics.TyreIdealMax) / 10);
        var decel = Physics.BrakeDecel * car.BrakeGrip * Math.Min(0.98, BrakeSkill * (1 + 0.7 * _noise) * (1 + 0.05 * chase)) * 0.85 * car.WheelBrakeFactor;
        var liftDist = v * Physics.AiLiftWindow;
        var brakeDist = v * v / (2 * decel) + 20 + liftDist;
        var startIdx = car.TrackIndex;
        var steps = (int)(brakeDist / Track.Spacing) + 2;
        var targetSpeed = Physics.TopSpeed * TopSpeedFactor * 1.2;
        var liftSpeed = targetSpeed; // the same, but braking point moved ~1 s earlier: lift and coast there
        var liftCornerSpeed = targetSpeed;
        for (var k = 0; k < steps; k++)
        {
            var r = track.LineRadiusAtIndex(startIdx + k);
            var vc = Math.Sqrt(maxLat * r);
            var d = Math.Max(0, k * Track.Spacing - 4);
            var allowed = Math.Sqrt(vc * vc + 2 * decel * d);
            if (allowed < targetSpeed) targetSpeed = allowed;
            var liftAllowed = Math.Sqrt(vc * vc + 2 * decel * Math.Max(0, d - liftDist));
            if (liftAllowed < liftSpeed)
            {
                liftSpeed = liftAllowed;
                liftCornerSpeed = vc;
            }
        }

        if (car.EngineStopped && car.Speed < 15) targetSpeed = 0; // out of fuel: come to a stop and call the tow
        if (_stopForTow) targetSpeed = 0;
        if (turningAround) targetSpeed = Math.Min(targetSpeed, 12);
        targetSpeed = Math.Min(targetSpeed, car.SpeedCap); // virtual safety car
        if (beingPassed) targetSpeed = Math.Min(targetSpeed, Physics.VscSpeed); // ease off, so that the waved-by car gets past

        // Double yellow: slow enough to get past the stranded car safely (and to stop if the way is blocked).
        if (stuck != null)
            targetSpeed = Math.Min(targetSpeed, Math.Sqrt(Physics.StuckCarPassSpeed * Physics.StuckCarPassSpeed + 2 * decel * Math.Max(0, stuckGap - 30)));

        // Don't run into the back of a slower car we cannot pass yet.
        // The car ahead is treated like a corner: we must be able to slow to its speed before reaching it.
        if (ahead != null && Math.Abs(ahead.Lateral - car.Lateral) < 2.8 && ahead.Speed < car.Speed)
        {
            var room = Math.Max(0, aheadGap - followRoom);
            var limit = Math.Sqrt(ahead.Speed * ahead.Speed + 2 * decel * room) - 0.3;
            // Behind a stopped car: keep rolling while there is space to steer around it, a standing car cannot move over.
            // Close behind it but partly beside it already: go on slowly, or it would block the track as well.
            var beside = Math.Abs(ahead.Lateral - car.Lateral);
            if (race.IsObstacle(ahead) && (aheadGap > 5.5 || beside > 1.2))
                limit = Math.Max(limit, aheadGap > 8 || beside > 2 ? Physics.ObstacleRollSpeed : 3);
            targetSpeed = Math.Min(targetSpeed, limit);
        }

        if (vscOn) targetSpeed = Math.Min(targetSpeed, VscSingleFileSpeed(car, track, cars, race, ahead, aheadGap, followRoom, decel));

        if (pitBlocked) targetSpeed = Math.Min(targetSpeed, car.Speed - 1.5);
        if (giveBackTo != null) targetSpeed = Math.Min(targetSpeed, Physics.VscGiveBackSpeed);
        // Cut a corner: give the time back, first of all when nobody is right behind.
        var givingTimeBack = !vsc && race.Limits.Owed(car) > 0 && (race.Limits.TimeLeft(car) < 9 ||
            !cars.Any(o => o != car && !o.InPitLane && track.SignedDelta(car.TrackS, o.TrackS) is > 0 and < 25 && Math.Abs(o.Lateral - car.Lateral) < 2.8));
        var wanted = targetSpeed; // without giving time back: braking for a corner stays as hard as it has to be
        if (givingTimeBack) targetSpeed = Math.Min(targetSpeed, race.Limits.GiveBackSpeed(car));

        // Blue flag on a straight: ease off so the faster car gets by quickly.
        if (yielding)
        {
            var blue = car.BlueFlagFor!;
            // Well below the faster car's speed so it closes in and gets by within a few seconds,
            // but never crawling.
            var yieldSpeed = Math.Min(Physics.TopSpeed * Physics.BlueFlagSpeedFactor, blue.Speed - Physics.BlueFlagSpeedMargin);
            targetSpeed = Math.Min(targetSpeed, Math.Max(yieldSpeed, Physics.BlueFlagMinSpeed));
            var behind = track.SignedDelta(car.TrackS, blue.TrackS);
            // Right behind and in line: only lift, so the faster car isn't braked into.
            _yieldGentle = behind < 15 && Math.Abs(blue.Lateral - car.Lateral) < 2.5;
        }

        // Level crossing: give way to a car that gets to the junction first.
        if (track.HasLevelCrossing)
        {
            var near = track.NearCrossing(car.TrackS, 260);
            if (near && !_nearJunction) _junctionCareless = _rnd.NextDouble() < JunctionMissChance; // new approach: look or not?
            _nearJunction = near;
            targetSpeed = Math.Min(targetSpeed, race.CrossingSpeedLimit(car, decel * 0.55, _junctionCareless));
        }

        // Start reaction: some drivers are quicker off the line than others.
        if (race.Time - race.GreenAt < ReactionTime) targetSpeed = 0;

        if (car.Speed > targetSpeed + 0.4)
        {
            _liftTimer = 0;
            car.Throttle = 0;
            car.Brake = MathUtil.Clamp((car.Speed - targetSpeed) / 4, 0.15, 1);
            // Letting a car through: slow down firmly, never stamp on the brakes in front of it.
            if (yielding || giveBackTo != null || givingTimeBack && car.Speed < wanted + 0.4) car.Brake = Math.Min(car.Brake, _yieldGentle ? 0.12 : Physics.BlueFlagMaxBrake);
        }
        else if (Lifting(car, track, liftSpeed, liftCornerSpeed, ahead != null && aheadGap / Math.Max(v, 20) < 1.0, dt))
        {
            // About a second before the braking point: off the throttle, the generator charges the battery.
            car.Brake = 0;
            car.Throttle = 0;
        }
        else
        {
            car.Brake = 0;
            car.Throttle = MathUtil.Clamp((targetSpeed - car.Speed) / 3, 0.25, 1);
        }

        // Out lap (practice / qualifying) and cool-down lap: no hurry, keep out of the way of the cars still pushing.
        var slowLap = car.Finished || race.IsOpenSession && !car.LapValid && !car.PitRequested;
        if (slowLap) car.Throttle = Math.Min(car.Throttle, Physics.SlowLapThrottle);

        // --- DRS ---
        car.DrsRequested = car.DrsAllowed && !yielding && !slowLap;

        // --- KERS: go all-in when attacking (down to an empty battery), otherwise (and in the VSC queue) manage the battery ---
        var attacking = !vscOn && ahead != null && aheadGap / Math.Max(v, 20) < 1.0;
        car.KersMode = slowLap ? 0
            : attacking && car.KersBattery > 0 ? 3
            : car.KersBattery > 0.6 ? 2
            : car.KersBattery > 0.25 ? 1
            : 0;

        // --- Practice / qualifying: cut the run short when the fuel runs low or the car is badly damaged ---
        if (race.IsOpenSession && !car.PitRequested && !car.InPitLane && !car.Finished)
        {
            var range = car.Fuel * race.FullTankRange / 0.9; // distance left at full throttle
            var toEntry = track.DistanceToPitEntry(car.TrackS);
            // Wrong tyres for the weather: change them, but not before there is a lap time on the board.
            var otherTyres = !double.IsNaN(car.BestLap) && race.WrongTyres(car, WeatherPatience);
            if (range < toEntry + 1.2 * track.Length || car.Damage > 0.3 || otherTyres) car.PitRequested = true;
        }

        // --- Drive-through penalty: serve it the first time round under the green flag (called off when the VSC comes out) ---
        if (car.DriveThroughs > 0)
        {
            var toEntry = track.DistanceToPitEntry(car.TrackS);
            car.DriveThroughPlanned = race.DriveThroughDue(car) && (car.DriveThroughPlanned || toEntry > 350 && toEntry < track.Length * 0.6);
        }

        // --- Pit strategy ---
        if (!race.IsOpenSession && !car.PitRequested && !car.InPitLane && !race.FlagOut)
        {
            var remaining = race.EstimateRemainingDistance(car);
            var fuelNeeded = remaining / race.FullTankRange;
            // Laps that will remain after the stop (the stop happens at the next line crossing).
            var toEntry = track.DistanceToPitEntry(car.TrackS);
            var lapsLeft = (remaining - toEntry) / track.Length;
            var needFuel = car.Fuel < fuelNeeded && car.Fuel < 1.3 * track.Length / race.FullTankRange;
            var needTyres = car.TyreWear > TyreLimit && lapsLeft >= 2;
            // Wrong tyres for the weather: the stop costs less than a few laps on them.
            var needOtherTyres = race.WrongTyres(car, WeatherPatience) && lapsLeft >= 3;
            // Heavy damage costs more per lap than the stop: get it fixed (not worth it on the last laps).
            var needRepair = car.Damage > 0.3 && lapsLeft >= 2 || car.Damage > 0.6 && lapsLeft >= 1;
            // Both dry tyres must be used: together with the fuel stop when there is one to come, otherwise somewhere mid-race, and in
            // time for a lap on them. Rain on its way makes it unnecessary.
            var needRule = race.TyreRuleNeeds(car) != null && !race.RainBeforeFinish(car) &&
                           (race.TyreRuleLastChance(car) || lapsLeft >= 1.9 && car.Fuel >= fuelNeeded && car.Progress > TyreRuleStop * (car.Progress + remaining));
            // Decide early enough to move over to the pit side before the entry.
            if ((needFuel || needTyres || needOtherTyres || needRepair || needRule) && toEntry > 350 && toEntry < track.Length * 0.6)
            {
                car.PitRequested = true;
                car.NextCompound = race.TyresFor(car, remaining);
            }
        }
    }
}
