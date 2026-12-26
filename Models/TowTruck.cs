using System;

namespace ApexRush.Models;

public enum TruckPhase
{
    /// <summary>At its post beside the track, free to be called.</summary>
    Parked,

    /// <summary>Called: waits for a gap in the traffic.</summary>
    Called,

    /// <summary>Out of the lay-by onto the track.</summary>
    LeavingPost,
    ToCar,
    Loading,

    /// <summary>Back round the lap to the pit entry, with the car on its bed (or empty, when it is no longer needed).</summary>
    ToPits,
    PitLane,
    Unloading,

    /// <summary>The car is in its box: the truck fades away.</summary>
    Leaving,

    /// <summary>Away for a while, then back at its post.</summary>
    Returning
}

/// <summary>
/// A tow truck. It waits at its post beside the track (<see cref="Track.TruckPosts"/>) until a car calls and it is the nearest free one
/// (<see cref="Race.RequestTow"/>). It drives round to the car on the pit side of the track, winches it onto its bed and takes it to its pit
/// box, never faster than <see cref="Physics.TruckSpeed"/>; a little later it is back at its post. It is solid but takes no
/// damage and does none. When it is stuck it disappears, and comes back at the same place once no car is passing.
/// </summary>
public sealed class TowTruck
{
    /// <summary>The body for collisions: three circles along the truck.</summary>
    public static readonly double[] Axles = [-2.7, 0, 2.7];
    public const double Radius = 1.2;

    /// <summary>A car this close (m) behind the post is picked up from there; one further back needs a whole lap.</summary>
    private const double BesidePost = 12;

    private const double StopBehind = 8.5; // from the middle of the truck to the middle of the car
    private const double WinchRange = 20; // close enough when something is in the way
    private const double RoomToPass = 3.9;
    private const double PlannedBraking = 0.7 * Physics.TruckBrake;

    private readonly Race _race;
    private readonly Track _track;
    private readonly Track.TruckPost _post;
    private double _boxS; // of the car it works for
    private double _lateralTarget;
    private Vec2 _knock;
    private double _stuckTime;
    private double _waited; // behind another truck or at the level crossing
    private double _hiddenFor;
    private int _recoveriesHere;
    private double _lastRecoveryS = double.NaN;
    private Vec2 _carFrom;
    private double _carHeadingFrom;

    public TowTruck(Race race, Track.TruckPost post)
    {
        _race = race;
        _track = race.Track;
        _post = post;
        Park();
    }

    private void Park()
    {
        PlaceAt(_post.S, _post.Side * (_track.HalfWidth + Track.TruckPostOffset));
        Go(TruckPhase.Parked);
    }

    public bool Available => Phase == TruckPhase.Parked;

    /// <summary>The way (m) this truck has to drive from its post to <paramref name="car"/>.</summary>
    public double WayTo(Car car)
    {
        var way = _track.WrapS(car.TrackS - _post.S);
        return way > _track.Length - BesidePost ? 0 : way;
    }

    public void Call(Car car)
    {
        Client = car;
        _boxS = _track.PitBoxS(_race.PitBoxOf(car));
        Go(TruckPhase.Called);
    }

    /// <summary>The car that called it; null once it is no longer needed there.</summary>
    public Car? Client { get; private set; }

    public TruckPhase Phase { get; private set; }

    /// <summary>Time in this phase (s).</summary>
    public double PhaseTime { get; private set; }

    /// <summary>Got stuck: away until its place on the track is free.</summary>
    public bool Hidden { get; private set; }

    /// <summary>How often it got stuck and was put back.</summary>
    public int Recoveries { get; private set; }

    public Vec2 Position { get; private set; }
    public double Heading { get; private set; }
    public double Speed { get; private set; }
    public double TrackS { get; private set; }
    public double Lateral { get; private set; }
    public int TrackIndex { get; private set; }

    public Vec2 Forward => Vec2.FromAngle(Heading);
    public Vec2 Velocity => Forward * Speed + _knock;

    public bool Carrying => Phase is TruckPhase.Loading or TruckPhase.ToPits or TruckPhase.PitLane or TruckPhase.Unloading && Client != null;

    /// <summary>In the pit lane, where nothing collides.</summary>
    public bool InPitLane => Phase is TruckPhase.PitLane or TruckPhase.Unloading or TruckPhase.Leaving;

    /// <summary>Standing in its lay-by.</summary>
    public bool AtPost => Phase is TruckPhase.Parked or TruckPhase.Called;

    /// <summary>On the track, or driving onto it.</summary>
    public bool OnTrack => !Hidden && Phase is TruckPhase.LeavingPost or TruckPhase.ToCar or TruckPhase.Loading or TruckPhase.ToPits;

    /// <summary>Cars bounce off it.</summary>
    public bool Solid => OnTrack || AtPost;

    /// <summary>Called, and until it is back in the pit lane (also while it is hidden): the VSC is out as long.</summary>
    public bool NeedsVsc => Phase is TruckPhase.Called or TruckPhase.LeavingPost or TruckPhase.ToCar or TruckPhase.Loading or TruckPhase.ToPits;

    public bool Visible => !Hidden && Phase != TruckPhase.Returning;

    public double Opacity => Phase == TruckPhase.Parked ? Math.Min(1, PhaseTime) : Phase == TruckPhase.Leaving ? Math.Max(0, 1 - PhaseTime) : 1;

    /// <summary>Metres to go: to the car, or with the car to the box.</summary>
    public double DistanceToGo => Phase switch
    {
        TruckPhase.Called or TruckPhase.LeavingPost or TruckPhase.ToCar => Client is { } c ? WayFrom(TrackS, c) : 0,
        TruckPhase.Loading or TruckPhase.ToPits => _track.DistanceToPitEntry(TrackS) + _boxS - _track.PitEntryS,
        TruckPhase.PitLane => Math.Max(0, _boxS - _track.SignedS(TrackS)),
        _ => 0
    };

    private double WayFrom(double s, Car car)
    {
        var way = _track.WrapS(car.TrackS - s);
        return way > _track.Length - BesidePost - 25 ? 0 : way; // it may have rolled past it while driving out of the lay-by
    }

    /// <summary>Where the car stands on the bed.</summary>
    private Vec2 Bed => Position - Forward * 1.3;

    /// <summary>The side of the track the truck keeps to: that of the pits.</summary>
    private double Lane => _track.PitSign * (_track.HalfWidth - 2);

    private void Go(TruckPhase phase)
    {
        Phase = phase;
        PhaseTime = 0;
        _stuckTime = _waited = 0;
    }

    private void PlaceAt(double s, double lateral)
    {
        TrackS = _track.WrapS(s);
        TrackIndex = _track.Wrap((int)Math.Round(TrackS / Track.Spacing));
        Position = _track.PointAt(s, lateral);
        Heading = _track.TangentAt(s).Angle;
        Lateral = _lateralTarget = lateral;
        Speed = 0;
        _knock = Vec2.Zero;
    }

    public void Update(double dt)
    {
        CheckClient();
        PhaseTime += dt;
        if (Hidden) Reappear(dt);
        else
            switch (Phase)
            {
                case TruckPhase.Parked:
                    break;
                case TruckPhase.Called:
                    if (PhaseTime > 8 || IsClearToLeave()) Go(TruckPhase.LeavingPost);
                    break;
                case TruckPhase.Returning:
                    if (PhaseTime > Physics.TruckReturnTime) Park();
                    break;
                case TruckPhase.Loading:
                    Stop(dt);
                    if (PhaseTime >= Physics.TruckLoadTime) Go(TruckPhase.ToPits);
                    break;
                case TruckPhase.Unloading:
                    Stop(dt);
                    if (PhaseTime < Physics.TruckUnloadTime) break;
                    _race.TowArrived(Client!, _boxS);
                    Client = null;
                    Go(TruckPhase.Leaving);
                    break;
                case TruckPhase.Leaving:
                    if (PhaseTime > 1) Go(TruckPhase.Returning);
                    break;
                default:
                    Drive(dt);
                    break;
            }

        CarryClient();
    }

    /// <summary>The driver may have been taken to the garage meanwhile (rest of qualifying skipped).</summary>
    private void CheckClient()
    {
        if (Client is not { } car) return;
        if (Carrying ? car.Pit == PitPhase.OnTruck : car.TowRequested && !car.InPitLane) return;
        Client = null;
        if (Phase == TruckPhase.Called) Go(TruckPhase.Parked);
        else if (Phase is TruckPhase.LeavingPost or TruckPhase.ToCar or TruckPhase.Loading) Go(TruckPhase.ToPits); // back home through the pits
        else if (Phase == TruckPhase.Unloading) Go(TruckPhase.Leaving);
    }

    /// <summary>No car about to come past the lay-by.</summary>
    private bool IsClearToLeave()
    {
        foreach (var c in _race.Cars)
            if (!c.InPitLane && c != Client && _track.SignedDelta(TrackS, c.TrackS) is > -10 and var gap && gap < 15 + c.Speed * 2.5 && c.Speed > 3) return false;
        return true;
    }

    private void CarryClient()
    {
        if (!Carrying || Client is not { } car) return;
        var (from, fromHeading, to, toHeading, share) = Phase switch
        {
            TruckPhase.Loading => (_carFrom, _carHeadingFrom, Bed, Heading, PhaseTime / Physics.TruckLoadTime),
            TruckPhase.Unloading => (Bed, Heading, _track.PointAt(_boxS, _track.PitBoxLateral), _track.TangentAt(_boxS).Angle, PhaseTime / Physics.TruckUnloadTime),
            _ => (Bed, Heading, Bed, Heading, 1.0)
        };
        share = Math.Clamp(share, 0, 1);
        car.Position = Vec2.Lerp(from, to, share);
        if (Phase == TruckPhase.Loading) // round the cab, on the side away from passing cars
            car.Position += Forward.Perp * ((Lateral > 0 ? 2.8 : -2.8) * Math.Sin(Math.PI * share));
        car.Heading = fromHeading + MathUtil.WrapAngle(toHeading - fromHeading) * share;
    }

    /// <summary>The way (m) it needs to stop.</summary>
    private double BrakingDistance => Speed * Speed / (2 * PlannedBraking);

    private void Stop(double dt)
    {
        Speed = Math.Max(0, Speed - Physics.TruckBrake * dt);
        Move(dt, 0);
    }

    /// <summary>The speed a truck can take the bend at sample <paramref name="index"/> of the track (m/s).</summary>
    private static double CornerSpeed(Track track, int index) =>
        Math.Sqrt(Physics.TruckLateral / Math.Max(1e-4, Math.Abs(track.Curvature[track.Wrap(index)])));

    /// <summary>Seconds a truck needs for <paramref name="distance"/> m of the lap from <paramref name="s"/>, slowing down for the corners.</summary>
    public static double DriveTime(Track track, double s, double distance)
    {
        var first = (int)Math.Round(s / Track.Spacing);
        var speeds = new double[(int)(distance / Track.Spacing) + 1];
        var v = 0.0;
        for (var i = 0; i < speeds.Length; i++)
        {
            var top = Math.Min(Physics.TruckSpeed, CornerSpeed(track, first + i));
            speeds[i] = v = Math.Min(top, Math.Sqrt(v * v + 2 * Physics.TruckAcceleration * Track.Spacing));
        }

        var time = 0.0;
        for (var i = speeds.Length - 1; i >= 0; i--)
        {
            if (i < speeds.Length - 1) speeds[i] = Math.Min(speeds[i], Math.Sqrt(speeds[i + 1] * speeds[i + 1] + 2 * PlannedBraking * Track.Spacing));
            time += Track.Spacing / speeds[i];
        }

        return time;
    }

    private void Drive(double dt)
    {
        var target = Physics.TruckSpeed;
        var waiting = false;
        void Limit(double distance, double speedThere = 0) =>
            target = Math.Min(target, Math.Sqrt(speedThere * speedThere + 2 * PlannedBraking * Math.Max(0, distance)));

        // Everything it may have to brake for
        var ahead = BrakingDistance + 40;
        for (var k = 0; k * Track.Spacing < ahead; k++)
            Limit(k * Track.Spacing - 4, CornerSpeed(_track, TrackIndex + k));

        // Other trucks: stay behind them.
        foreach (var other in _race.Trucks)
        {
            if (other == this || !other.OnTrack && other.Phase is not (TruckPhase.PitLane or TruckPhase.Unloading)) continue;
            var gap = _track.SignedDelta(other.TrackS, TrackS);
            if (gap <= 0 || gap > ahead || Math.Abs(other.Lateral - Lateral) > 5) continue;
            Limit(gap - 12, other.Speed);
            waiting |= gap < 20 && other.Speed < 2;
        }

        Func<double, double> lateralAt;
        var s = _track.SignedS(TrackS);
        if (InPitLane)
        {
            target = Math.Min(target, Physics.PitSpeedLimit);
            lateralAt = ss => _track.PitRoadLateral(ss, _track.PitDriveLateral);
            {
                Limit(_boxS - s);
                if (_boxS - s < 1)
                {
                    if (Client != null) Go(TruckPhase.Unloading);
                    else Go(TruckPhase.Leaving);
                    return;
                }
            }
        }
        else
        {
            var wanted = Lane;
            var leaving = Phase == TruckPhase.LeavingPost;
            if ((leaving || Phase == TruckPhase.ToCar) && Client is { } car)
            {
                var gap = WayFrom(TrackS, car);
                Limit(gap - StopBehind);
                if (gap < 45) wanted = Math.Clamp(car.Lateral, -(_track.HalfWidth - 1.6), _track.HalfWidth - 1.6);
                if (gap < StopBehind + 1 || gap < WinchRange && Speed < 0.5)
                {
                    _carFrom = car.Position;
                    _carHeadingFrom = car.Heading;
                    _race.LoadOnTruck(car);
                    Go(TruckPhase.Loading);
                    return;
                }
            }
            else if (_track.DistanceToPitEntry(TrackS) is var toEntry && (toEntry < 1 || toEntry > _track.Length - 30))
            {
                Go(TruckPhase.PitLane);
                return;
            }

            if (Phase == TruckPhase.ToPits) Limit(_track.DistanceToPitEntry(TrackS), Physics.PitSpeedLimit);
            wanted = AroundObstacles(wanted, Limit);
            if (_waited < 10 && CrossingBusy(out var toCrossing))
            {
                Limit(toCrossing - 4);
                waiting |= Speed < 2;
            }

            if (leaving)
            {
                // Along the slant of the lay-by to the edge of the asphalt, then to its lane.
                var bay = _post.Side * (_track.HalfWidth + Track.TruckPostOffset);
                var edge = _post.Side * (_track.HalfWidth - 2);
                lateralAt = ss =>
                {
                    var t = Math.Clamp((_track.SignedDelta(ss, _post.S) - 2) / 24, 0, 1);
                    return bay + (edge - bay) * t * t * (3 - 2 * t);
                };
                _lateralTarget = Math.Clamp(Lateral, -_track.HalfWidth + 2, _track.HalfWidth - 2);
                if (Phase == TruckPhase.LeavingPost && Math.Abs(Lateral) < _track.HalfWidth - 1.5) Go(Client != null ? TruckPhase.ToCar : TruckPhase.ToPits);
            }
            else
            {
                _lateralTarget = MathUtil.MoveTowards(_lateralTarget, wanted, 3 * dt);
                lateralAt = _ => _lateralTarget;
            }
        }

        var look = 7 + Speed * 0.5;
        var to = _track.PointAt(s + look, lateralAt(s + look)) - Position;
        var turn = 2 * Math.Sin(MathUtil.WrapAngle(to.Angle - Heading)) / Math.Max(1, to.Length);
        Speed = Speed > target ? Math.Max(target, Speed - Physics.TruckBrake * dt) : Math.Min(target, Speed + Physics.TruckAcceleration * dt);
        Move(dt, Math.Clamp(turn, -0.17, 0.17));

        // Stuck: standing without a reason, off the track or turned round.
        _waited = waiting ? _waited + dt : 0;
        var lost = !InPitLane && Phase != TruckPhase.LeavingPost && (Math.Abs(Lateral) > _track.HalfWidth + 2 || Vec2.Dot(Forward, _track.Tangents[TrackIndex]) < 0.3);
        _stuckTime = lost || Speed < 1 && (!waiting || _waited > 30) ? _stuckTime + dt : 0;
        if (_stuckTime > Physics.TruckStuckTime) Hide();
    }

    /// <summary>A lateral position that clears the stopped or crawling cars ahead (not the one to pick up); brakes for those in the way.</summary>
    private double AroundObstacles(double wanted, Action<double, double> limit)
    {
        var edge = _track.HalfWidth - 1.6;
        var ahead = BrakingDistance + 20;
        bool InTheWay(Car c, out double gap)
        {
            gap = _track.SignedDelta(c.TrackS, TrackS);
            return c != Client && !c.InPitLane && c.GhostTimer <= 0 && c.Velocity.Length < 10 && gap > -7 && gap < Math.Max(45, ahead);
        }

        double Room(double lateral)
        {
            var room = RoomToPass;
            foreach (var c in _race.Cars)
                if (InTheWay(c, out _)) room = Math.Min(room, Math.Abs(c.Lateral - lateral));
            return room;
        }

        var best = wanted;
        var bestRoom = Room(wanted);
        if (bestRoom < RoomToPass)
        {
            void Try(double lateral)
            {
                if (Math.Abs(lateral) > edge + 1e-6) return;
                var room = Room(lateral) + 1e-6;
                if (room < bestRoom || room - bestRoom < 1e-3 && Math.Abs(lateral - Lateral) >= Math.Abs(best - Lateral)) return;
                (best, bestRoom) = (lateral, room);
            }

            Try(-edge);
            Try(edge);
            foreach (var c in _race.Cars)
            {
                if (!InTheWay(c, out _)) continue;
                Try(c.Lateral - RoomToPass);
                Try(c.Lateral + RoomToPass);
            }
        }

        // Also behind cars that are only slower than the truck.
        foreach (var c in _race.Cars)
        {
            if (c == Client || c.InPitLane || c.GhostTimer > 0 || Math.Abs(c.Lateral - Lateral) >= Radius + Physics.CarRadius + 0.3) continue;
            var gap = _track.SignedDelta(c.TrackS, TrackS);
            if (gap > 0 && gap < ahead) limit(gap - 8, c.Speed);
        }

        return best;
    }

    /// <summary>Level crossing just ahead with a car coming on the other section: let it go first.</summary>
    private bool CrossingBusy(out double distance)
    {
        distance = 0;
        if (!_track.HasLevelCrossing) return false;
        var zone = _track.CrossingZoneHalf + 3;
        foreach (var (mine, other) in new[] { (_track.CrossingS1, _track.CrossingS2), (_track.CrossingS2, _track.CrossingS1) })
        {
            var toZone = _track.SignedDelta(mine, TrackS) - zone;
            if (toZone < 0 || toZone > Math.Max(14, BrakingDistance + 6)) continue;
            distance = toZone;
            foreach (var c in _race.Cars)
            {
                if (c.InPitLane || c.GhostTimer > 0) continue;
                var toGo = _track.SignedDelta(other, c.TrackS);
                if (toGo > -zone && toGo < zone + c.Speed * 4) return true;
            }
        }

        return false;
    }

    private void Move(double dt, double curvature)
    {
        Heading = MathUtil.WrapAngle(Heading + curvature * Speed * dt);
        Position += Velocity * dt;
        var knock = _knock.Length;
        _knock = knock <= Physics.TruckKnockFriction * dt ? Vec2.Zero : _knock * (1 - Physics.TruckKnockFriction * dt / knock);
        Locate();
    }

    private void Locate()
    {
        TrackIndex = _track.FindNearest(Position, TrackIndex, allowGlobal: false);
        (TrackS, Lateral) = _track.Project(Position, TrackIndex);
    }

    /// <summary>A car ran into it: heavy, so it hardly moves.</summary>
    public void Push(Vec2 shift, Vec2 velocity)
    {
        if (AtPost) return; // brakes on
        Position += shift;
        Speed = Math.Clamp(Speed + Vec2.Dot(velocity, Forward), 0, Physics.TruckSpeed); // also when shunted from behind
        _knock += Forward.Perp * Vec2.Dot(velocity, Forward.Perp);
        Locate();
    }

    private void Hide()
    {
        Hidden = true;
        Recoveries++;
        _hiddenFor = 0;
        _recoveriesHere = !double.IsNaN(_lastRecoveryS) && Math.Abs(_track.SignedDelta(TrackS, _lastRecoveryS)) < 60 ? _recoveriesHere + 1 : 0;
        _lastRecoveryS = TrackS;
        Speed = 0;
        _knock = Vec2.Zero;
    }

    /// <summary>
    /// Back on the track where it got stuck, once no car is there or about to come by. Stuck there again: a bit further on.
    /// </summary>
    private void Reappear(double dt)
    {
        _hiddenFor += dt;
        if (_hiddenFor < 2) return;
        var s = _track.WrapS(_lastRecoveryS + 15 * _recoveriesHere);
        if (Phase == TruckPhase.LeavingPost) Phase = TruckPhase.ToCar; // it comes back on the track, not in the lay-by
        if (Phase == TruckPhase.ToCar && Client is { } car && _track.SignedDelta(car.TrackS, s) is < StopBehind and > -100)
            s = _track.WrapS(car.TrackS - StopBehind); // not past the car it has to pick up
        foreach (var lateral in new[] { Lane, 0, -Lane })
        {
            if (!IsFree(s, lateral)) continue;
            PlaceAt(s, lateral);
            Hidden = false;
            _stuckTime = _waited = 0;
            return;
        }
    }

    private bool IsFree(double s, double lateral)
    {
        var spot = _track.PointAt(s, lateral);
        var margin = _hiddenFor < 20 ? 2.5 : 1.2; // seconds until the next car
        foreach (var c in _race.Cars)
        {
            if (c.InPitLane || c.GhostTimer > 1e6) continue; // pits, cool-down lap
            if ((c.Position - spot).Length < (c == Client ? 6.8 : 8)) return false;
            if (_track.SignedDelta(s, c.TrackS) is > 0 and var gap && c.Speed > 3 && gap < 10 + c.Speed * margin) return false;
        }

        foreach (var other in _race.Trucks)
            if (other != this && other.OnTrack && (other.Position - spot).Length < 13) return false;
        return true;
    }
}
