using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace ApexRush.Models;

/// <summary>
/// Corner cutting. From the moment a car leaves the track until shortly after it is back, its time is compared with the time it
/// would have needed on the track at its own pace. Time gained must be given back: the driver has to slow down until it is lost
/// again (nothing slows the car by itself). Not given back in time: a drive-through penalty. In practice and qualifying the lap is deleted instead.
/// The player is disqualified, in every session, for leaving out a real piece of the lap with a checkpoint in it (<see cref="SkippedCheckpoint"/>).
/// </summary>
public sealed class TrackLimits(Race race)
{
    /// <summary>Gains below this (s) are forgiven: running a little wide.</summary>
    public const double MinGain = 0.2;

    /// <summary>To give back on top of the gain (s): cutting must never pay.</summary>
    public const double Extra = 0.5;

    /// <summary>More than this (s) cannot be given back by slowing down: drive-throughs at once, enough of them to cost more than the gain (<see cref="Track.DriveThroughCost"/>).</summary>
    public const double MaxOwed = 5;

    /// <summary>Time to give it back (s). It stands still under the VSC, the SC and in a yellow sector.</summary>
    public const double TimeAllowed = 15;

    /// <summary>Taking the flag with time still to give back: that time and this much more (s) are added.</summary>
    public const double FlagPenalty = 5;

    /// <summary>The comparison goes on this long (s) after the car is back: the speed it carries is part of the gain.</summary>
    private const double SettleTime = 1.5;

    /// <summary>Time only counts as given back below this share of the car's normal pace: clearly slowing down.</summary>
    public const double SlowPace = 0.8;

    /// <summary>
    /// Metres of the lap left out in one go from which they are charged in full, however long the way across the grass took.
    /// With a checkpoint among them the player is disqualified.
    /// </summary>
    public const double MissedTrack = 100;

    /// <summary>The same while the speed is limited (VSC, SC, yellow sector): there the time gained says nothing, only the distance counts.</summary>
    public const double MissedTrackLimited = 30;

    private const double PaceTime = 20; // s: the normal pace is an average over about this long

    private sealed class State
    {
        public double Pace = 0.9; // share of the track's reference pace this car normally reaches
        public bool Measuring;
        public double Gain, Back;
        public double Missed, MissedTime; // track left out (m), and the time it would have taken
        public double From, To; // progress where the car left the track, and where it was last off it
        public bool Limited; // the speed was limited during (part of) the cut
        public double Owed, Left;
        public bool Slowing;
    }

    private readonly Dictionary<Car, State> _states = race.Cars.ToDictionary(c => c, _ => new State());

    /// <summary>Cuts that brought a gain in this session, and drive-throughs given for them.</summary>
    public int CutCount { get; private set; }

    public int DriveThroughCount { get; private set; }

    /// <summary>Time (s) the car still has to give back; 0 = nothing.</summary>
    public double Owed(Car car) => _states.TryGetValue(car, out var s) ? s.Owed : 0;

    /// <summary>Time (s) left to do it.</summary>
    public double TimeLeft(Car car) => _states.TryGetValue(car, out var s) ? s.Left : 0;

    /// <summary>The car is slow enough: time is being given back right now.</summary>
    public bool GivingBack(Car car) => _states.TryGetValue(car, out var s) && s.Owed > 0 && s.Slowing;

    /// <summary>Speed at which the car gives time back quickly here.</summary>
    public double GiveBackSpeed(Car car) => Math.Max(12, 0.6 * _states[car].Pace / race.Track.ReferenceTime(car.TrackS, 1, car.Grip));

    /// <summary>In a cut that has brought a gain so far (for a lap that ends in the middle of one).</summary>
    public bool Cutting(Car car) => _states.TryGetValue(car, out var s) && s.Measuring && Gained(s) >= MinGain;

    /// <summary>
    /// The player is in a cut that left out a checkpoint (the start of a sector) and at least <see cref="MissedTrack"/> of the lap: sliding
    /// past one on the grass is no offence. Going back to where the car left the track undoes it, before it has been on the track elsewhere for <see cref="SettleTime"/>.
    /// </summary>
    public bool SkippedCheckpoint(Car car) => car is { IsPlayer: true, Ai: null, Finished: false } && _states[car] is { Measuring: true } s &&
                                              s.Missed >= MissedTrack && race.Track.CheckpointBetween(s.From, s.To);

    /// <summary>The time gained in a cut; at least the time for the track it left out, when that is a real piece of the lap.</summary>
    private static double Gained(State s) =>
        s.Missed >= (s.Limited ? MissedTrackLimited : MissedTrack) ? Math.Max(s.Gain, s.MissedTime) : s.Gain;

    /// <param name="ds">Distance along the lap made in this step.</param>
    public void Update(Car car, double ds, double dt)
    {
        var s = _states[car];
        s.Slowing = false;
        if (car.InPitLane || car.Finished)
        {
            // Straight into the pits after leaving out a piece of the lap: that still counts.
            if (SkippedCheckpoint(car)) race.Disqualify(car);
            else if (s.Measuring && !car.Finished && s.Missed >= MissedTrack) Judge(car, s);
            s.Measuring = false;
            return;
        }

        // Limited: no time to gain, but track left out counts all the same. (A car cutting across the infield is a hazard
        // itself: it turns its own sector yellow, and used to get away with it.)
        var limited = car.Stranded || race.Neutralised || race.SpeedLimited(car);

        var reference = race.Track.ReferenceTime(car.TrackS, ds, car.Grip);
        var expected = reference / s.Pace;
        if (!limited && s.Owed > 0 && (s.Left -= dt) <= 0)
        {
            s.Owed = 0;
            DriveThrough(car, 1, "time not given back");
        }

        // The pit roads and asphalt run-offs are no grass, but a way round the corner all the same.
        var off = car.OffTrack || !car.OnPitExit && Math.Abs(car.Lateral) > race.Track.HalfWidth + Physics.OffTrackTolerance;
        if (!s.Measuring && off) (s.Measuring, s.Limited, s.Gain, s.Missed, s.MissedTime, s.From) = (true, false, 0, 0, 0, car.Progress - ds);
        if (s.Measuring)
        {
            s.Limited |= limited;
            s.Gain = limited ? 0 : s.Gain + expected - dt;
            var moved = car.Velocity.Length * dt;
            var missed = ds - Math.Clamp(ds, -moved, moved); // further along the lap than the car has driven
            s.Missed += missed;
            s.MissedTime += race.Track.ReferenceTime(car.TrackS, missed, car.Grip) / s.Pace;
            if (off || missed > 1) s.To = car.Progress;
            s.Back = off ? 0 : s.Back + dt;
            if (s.Back < SettleTime) return;
            if (SkippedCheckpoint(car)) race.Disqualify(car);
            else Judge(car, s);
            s.Measuring = false;
        }
        else if (limited) return;
        else if (s.Owed > 0)
        {
            s.Slowing = expected < SlowPace * dt;
            if (!s.Slowing) return;
            s.Owed -= dt - expected;
            if (s.Owed > 0) return;
            s.Owed = 0;
            if (car.IsPlayer) race.Message("Time given back - go!", Color.FromRgb(120, 255, 120), 2);
        }
        else if (race.Time - race.GreenAt > 10 && reference > 0.4 * dt)
            s.Pace = Math.Clamp(s.Pace + (reference / dt - s.Pace) * dt / PaceTime, 0.7, 1.05);
    }

    private void Judge(Car car, State s)
    {
        var gain = Gained(s);
        if (gain < MinGain) return;
        CutCount++;
        car.LapCut = true;
        if (race.IsOpenSession)
        {
            if (car is { IsPlayer: true, LapValid: true }) race.Message($"CORNER CUT ({gain:0.0}s gained) - lap deleted", Color.FromRgb(255, 80, 80), 4);
            car.LapValid = false;
            return;
        }

        var owed = s.Owed + gain + Extra;
        if (owed > MaxOwed)
        {
            s.Owed = 0;
            DriveThrough(car, (int)Math.Ceiling(owed / race.Track.DriveThroughCost), $"{owed:0}s gained by cutting the track");
            return;
        }

        (s.Owed, s.Left) = (owed, TimeAllowed);
        if (car.IsPlayer) race.Message($"CORNER CUT - {gain:0.0}s gained: slow down and give it back", Color.FromRgb(255, 160, 60), 4);
    }

    private void DriveThrough(Car car, int count, string why)
    {
        DriveThroughCount += count;
        race.GiveDriveThrough(car, count, why, "for cutting a corner");
    }

    /// <summary>The car takes the flag: seconds to add for time not given back. What it gained in a cut across the line counts too.</summary>
    public double AtFlag(Car car)
    {
        var s = _states[car];
        var owed = s.Owed + (Cutting(car) ? Gained(s) + Extra : 0);
        (s.Owed, s.Measuring) = (0, false);
        return owed > 0 ? owed + FlagPenalty : 0;
    }
}
