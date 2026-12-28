using System;
using System.Collections.Generic;
using Avalonia.Media;

namespace ApexRush.Models;

/// <summary>
/// The safety car (SC) on the road: parked at the end of the pit boxes, out through the pit exit, round the lap at
/// <see cref="Physics.VscSpeed"/> (slower in corners) and back in. It follows its path exactly, so nothing can push it off.
/// When it is needed is decided by <see cref="Race"/>. <see cref="Car"/> is not one of <see cref="Race.Cars"/>.
/// </summary>
public sealed class SafetyCar
{
    private enum Place { Parked, Leaving, OnTrack, Entering }

    private const double Acceleration = 6, Braking = 6;

    /// <summary>Share of the grip of a race car on perfect tyres that it uses in corners.</summary>
    private const double CornerGrip = 0.6;

    /// <summary>Room (m) between the middle of the safety car and that of a car it drives past.</summary>
    private const double Clearance = 3.8;

    private readonly Track _track;
    private Place _place = Place.Parked;
    private double _s; // signed around the start line while in the pits
    private double _lateral;
    private double _speed;
    private double _leftFrom = double.NegativeInfinity; // where it pulled out of its parking place

    public SafetyCar(Track track)
    {
        _track = track;
        Park();
    }

    public Car Car { get; } = new("Safety Car", Color.FromRgb(225, 228, 235), false);

    /// <summary>On the race track, not in the pit lane.</summary>
    public bool OnTrack => _place == Place.OnTrack;

    /// <summary>On its way down the pit lane, back to its parking place.</summary>
    public bool Entering => _place == Place.Entering;

    public bool Parked => _place == Place.Parked;

    private double ParkingS => _track.PitBoxesEndS - 7;

    /// <summary>How long (s) it needs from its parking place to the track: 3.2 s on most tracks, longer where the pit road is.</summary>
    public double TimeToTrack => _timeToTrack ??= MeasureTimeToTrack();

    private double? _timeToTrack;

    private double MeasureTimeToTrack()
    {
        double s = ParkingS, speed = 0, time = 0;
        const double dt = 0.02;
        for (; s < _track.PitReleaseS && time < 60; time += dt)
        {
            speed = Math.Min(speed + Acceleration * dt, PitExitSpeed(s, 1));
            s += speed * dt;
        }

        return time;
    }

    private double PitExitSpeed(double s, double wetGrip) => s < _track.PitLimitEndS ? Physics.PitSpeedLimit
        : Math.Min(Physics.VscSpeed, _track.PitExitSpeed(s, Physics.BaseGrip * CornerGrip * wetGrip, Braking * 0.8));

    private void Park()
    {
        _place = Place.Parked;
        _s = ParkingS;
        _lateral = _track.PitBoxLateral;
        _speed = 0;
        Car.PlaceAt(_track, _s, _lateral, 0);
        Car.Pit = PitPhase.Garage;
    }

    /// <summary>Out on the track (from the pit lane too, when it was just coming in).</summary>
    public void Deploy()
    {
        if (_place is Place.Leaving or Place.OnTrack) return;
        _leftFrom = _place == Place.Parked ? _s : double.NegativeInfinity;
        _place = Place.Leaving;
        Car.Pit = PitPhase.ToExit;
    }

    /// <summary>
    /// Drives on. <paramref name="aside"/>: keep to the pit side of the track, so that the others can go past.
    /// <paramref name="turnIn"/>: take the pit entry when it gets there. <paramref name="speedLimit"/>: slower than usual, to wait for the leader.
    /// </summary>
    public void Update(double dt, IReadOnlyList<Car> cars, bool aside, bool turnIn, double speedLimit, double wetGrip)
    {
        if (_place == Place.Parked) return;
        var target = Math.Min(Physics.VscSpeed, speedLimit);
        var lateral = _lateral;
        var sideways = 2.0; // m/s
        switch (_place)
        {
            case Place.Leaving:
                target = _speed <= 0 && CarLeavingPits(cars) ? 0 : PitExitSpeed(_s, wetGrip);
                var out_ = Math.Clamp((_s - _leftFrom) / 15, 0, 1);
                lateral = _track.PitBoxLateral + (_track.PitExitPath(_s) - _track.PitBoxLateral) * out_ * out_ * (3 - 2 * out_);
                sideways = double.PositiveInfinity;
                break;
            case Place.Entering:
                var toParking = Math.Max(0, ParkingS - _s);
                target = Math.Min(Physics.PitSpeedLimit, Math.Sqrt(2 * 4 * toParking) + 0.3);
                var in_ = Math.Clamp(1 - toParking / 22, 0, 1);
                var lane = _track.PitRoadLateral(_s, _track.PitDriveLateral);
                lateral = lane + (_track.PitBoxLateral - lane) * in_ * in_ * (3 - 2 * in_);
                sideways = 6;
                break;
            case Place.OnTrack:
                target = Math.Min(target, CornerSpeed(wetGrip));
                var signed = _track.SignedS(_s);
                var toEntry = _track.DistanceToPitEntry(_s);
                if (Car.OnPitExit && signed < _track.PitExitLineEndS) (lateral, target) = (_track.PitExitPath(signed), AroundTraffic(cars, _lateral, target).Speed);
                else
                {
                    Car.OnPitExit = false;
                    var edge = _track.PitSign * (_track.HalfWidth - 2.2);
                    lateral = aside || turnIn && toEntry < 150 ? edge : _track.LineOffsetAt(_s);
                    if (turnIn) target = Math.Min(target, Math.Sqrt(Physics.PitSpeedLimit * Physics.PitSpeedLimit + 2 * Braking * 0.7 * toEntry));
                    (lateral, target) = AroundTraffic(cars, lateral, target);
                }
                break;
        }

        _speed = MathUtil.MoveTowards(_speed, target, (target < _speed ? Braking : Acceleration) * dt);
        var before = _lateral;
        _lateral = MathUtil.MoveTowards(_lateral, lateral, sideways * dt);
        var moved = _speed * dt;
        var toGate = _track.DistanceToPitEntry(_s);
        _s += moved;

        if (_place == Place.Leaving && _s >= _track.PitReleaseS)
        {
            _place = Place.OnTrack;
            Car.Pit = PitPhase.None;
            Car.OnPitExit = true;
        }
        else if (_place == Place.Entering && _s >= ParkingS - 0.3)
        {
            Park();
            return;
        }
        else if (_place == Place.OnTrack)
        {
            _s = _track.WrapS(_s);
            if (turnIn && toGate <= moved)
            {
                _place = Place.Entering;
                _s = _track.SignedS(_s);
                Car.Pit = PitPhase.ToBox;
            }
        }

        var onExit = Car.OnPitExit;
        Car.PlaceAt(_track, _s, _lateral, 0, _place is Place.Leaving or Place.Entering);
        Car.OnPitExit = onExit;
        Car.Heading += Math.Atan2(_lateral - before, Math.Max(moved, 0.02));
        Car.Speed = _speed;
    }

    /// <summary>The fastest it may go here to make the corners ahead.</summary>
    private double CornerSpeed(double wetGrip)
    {
        var speed = Physics.VscSpeed;
        var index = Car.TrackIndex;
        for (var k = 0; k * Track.Spacing < Physics.VscSpeed * Physics.VscSpeed / (2 * Braking) + 10; k++)
        {
            var corner = Physics.BaseGrip * CornerGrip * wetGrip * _track.LineRadiusAtIndex(index + k);
            speed = Math.Min(speed, Math.Sqrt(corner + 2 * Braking * 0.8 * k * Track.Spacing));
        }

        return speed;
    }

    /// <summary>Drives round slower or stopped cars ahead, and brakes behind them as long as there is no room.</summary>
    private (double Lateral, double Speed) AroundTraffic(IReadOnlyList<Car> cars, double lateral, double target)
    {
        var edge = _track.HalfWidth - 2.2;
        double Room(double at)
        {
            var room = double.PositiveInfinity;
            foreach (var c in cars)
                if (InTheWay(c)) room = Math.Min(room, Math.Abs(at - c.Lateral));
            return room;
        }

        if (Room(lateral) < Clearance)
        {
            var wanted = lateral;
            var best = Room(wanted);
            void Try(double at)
            {
                at = Math.Clamp(at, -edge, edge);
                var room = Math.Min(Room(at), Clearance);
                if (room < best + 0.01 && (room < best - 0.01 || Math.Abs(at - _lateral) >= Math.Abs(lateral - _lateral))) return;
                (lateral, best) = (at, room);
            }

            Try(-edge);
            Try(edge);
            foreach (var c in cars)
            {
                if (!InTheWay(c)) continue;
                Try(c.Lateral - Clearance);
                Try(c.Lateral + Clearance);
            }
        }

        foreach (var c in cars)
        {
            if (!InTheWay(c) || Math.Abs(c.Lateral - _lateral) > 2.8) continue;
            var gap = _track.SignedDelta(c.TrackS, _s);
            if (gap < 3) continue;
            target = Math.Min(target, Math.Max(3, Math.Sqrt(c.Speed * c.Speed + 2 * Braking * 0.8 * Math.Max(0, gap - 9))));
        }

        return (lateral, target);
    }

    /// <summary>A car driving past the parking place, or about to: it goes first.</summary>
    private bool CarLeavingPits(IReadOnlyList<Car> cars)
    {
        foreach (var c in cars)
            if ((c.OnPitExit || c.Pit is PitPhase.ToExit or PitPhase.DriveThrough) && _track.SignedDelta(c.TrackS, _s) is > -60 and < 15) return true;
        return false;
    }

    private bool InTheWay(Car c)
    {
        if (c.InPitLane || c.GhostTimer > 0) return false;
        var ds = _track.SignedDelta(c.TrackS, _s);
        return ds is > -6 and < 8 || ds is >= 8 and < 90 && c.Speed < _speed - 1;
    }
}
