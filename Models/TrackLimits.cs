using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace ApexRush.Models;

/// <summary>
/// Corner cutting. From the moment a car leaves the track until shortly after it is back, its time is compared with the time it
/// would have needed on the track at its own pace. Time gained must be given back: the driver has to slow down until it is lost
/// again (nothing slows the car by itself). Not given back in time: a drive-through penalty. In practice and qualifying the lap is deleted instead.
/// </summary>
public sealed class TrackLimits(Race race)
{
    /// <summary>Gains below this (s) are forgiven: running a little wide.</summary>
    public const double MinGain = 0.2;

    /// <summary>To give back on top of the gain (s): cutting must never pay.</summary>
    public const double Extra = 0.5;

    /// <summary>More than this (s) cannot be given back by slowing down: a drive-through at once, one for every <see cref="GainPerDriveThrough"/> s.</summary>
    public const double MaxOwed = 5;

    public const double GainPerDriveThrough = 20;

    /// <summary>Time to give it back (s). It stands still under the VSC, the SC and in a yellow sector.</summary>
    public const double TimeAllowed = 15;

    /// <summary>Taking the flag with time still to give back: that time and this much more (s) are added.</summary>
    public const double FlagPenalty = 5;

    /// <summary>The comparison goes on this long (s) after the car is back: the speed it carries is part of the gain.</summary>
    private const double SettleTime = 1.5;

    /// <summary>Time only counts as given back below this share of the car's normal pace: clearly slowing down.</summary>
    public const double SlowPace = 0.8;

    private const double PaceTime = 20; // s: the normal pace is an average over about this long

    private sealed class State
    {
        public double Pace = 0.9; // share of the track's reference pace this car normally reaches
        public bool Measuring;
        public double Gain, Back;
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
    public bool Cutting(Car car) => _states.TryGetValue(car, out var s) && s.Measuring && s.Gain >= MinGain;

    /// <param name="ds">Distance along the lap made in this step.</param>
    public void Update(Car car, double ds, double dt)
    {
        var s = _states[car];
        s.Slowing = false;
        if (car.InPitLane || car.Stranded || car.Finished || race.Neutralised || race.SpeedLimited(car))
        {
            s.Measuring = false; // no gain to speak of, and other rules look after the order
            return;
        }

        var reference = race.Track.ReferenceTime(car.TrackS, ds, car.Grip);
        var expected = reference / s.Pace;
        if (s.Owed > 0 && (s.Left -= dt) <= 0)
        {
            s.Owed = 0;
            DriveThrough(car, 1, "time not given back");
        }

        // The pit roads and asphalt run-offs are no grass, but a way round the corner all the same.
        var off = car.OffTrack || !car.OnPitExit && Math.Abs(car.Lateral) > race.Track.HalfWidth + Physics.OffTrackTolerance;
        if (!s.Measuring && off) (s.Measuring, s.Gain) = (true, 0);
        if (s.Measuring)
        {
            s.Gain += expected - dt;
            s.Back = off ? 0 : s.Back + dt;
            if (s.Back < SettleTime) return;
            s.Measuring = false;
            Judge(car, s);
        }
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
        if (s.Gain < MinGain) return;
        CutCount++;
        car.LapCut = true;
        if (race.IsOpenSession)
        {
            if (car is { IsPlayer: true, LapValid: true }) race.Message($"CORNER CUT ({s.Gain:0.0}s gained) - lap deleted", Color.FromRgb(255, 80, 80), 4);
            car.LapValid = false;
            return;
        }

        var owed = s.Owed + s.Gain + Extra;
        if (owed > MaxOwed)
        {
            s.Owed = 0;
            DriveThrough(car, (int)Math.Ceiling(owed / GainPerDriveThrough), $"{owed:0}s gained by cutting the track");
            return;
        }

        (s.Owed, s.Left) = (owed, TimeAllowed);
        if (car.IsPlayer) race.Message($"CORNER CUT - {s.Gain:0.0}s gained: slow down and give it back", Color.FromRgb(255, 160, 60), 4);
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
        var owed = s.Owed + (Cutting(car) ? s.Gain + Extra : 0);
        (s.Owed, s.Measuring) = (0, false);
        return owed > 0 ? owed + FlagPenalty : 0;
    }
}
