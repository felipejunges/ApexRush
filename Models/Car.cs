using System;
using System.Collections.Generic;
using Avalonia.Media;

namespace ApexRush.Models;

public enum TyreCompound
{
    Soft,
    Hard
}

public enum Difficulty
{
    Easy,
    Medium,
    Hard
}

public enum PitPhase
{
    /// <summary>Racing on track.</summary>
    None,

    /// <summary>In the pit lane, driving (limiter on) to the pit box.</summary>
    ToBox,

    /// <summary>Stopped in the box: crew getting ready / changing tyres / refuelling.</summary>
    Service,

    /// <summary>Leaving the box towards the pit exit.</summary>
    ToExit,

    /// <summary>Towed to the box after getting stuck with another car: held there for the tow penalty.</summary>
    TowPenalty,

    /// <summary>Parked in the garage during practice / qualifying, waiting to go out.</summary>
    Garage
}

public static class Physics
{
    public const double TopSpeed = 80; // m/s (~288 km/h)
    public const double EngineAccel = 13.5;
    public const double BrakeDecel = 30;

    /// <summary>Brake pedal of a normal stop (Down/S): no lock-up, no marks.</summary>
    public const double NormalBrake = 0.75;

    /// <summary>Above this pedal the tyres lock: shorter stop, but skid marks and flat-spotting wear.</summary>
    public const double LockUpBrake = 0.8;

    /// <summary>Extra tyre wear per metre while locked up (multiplied by the compound's wear rate).</summary>
    public const double LockUpWear = 0.7;
    public const double SteerLateral = 27; // lateral acceleration requested at full steering lock
    public const double BaseGrip = 24; // m/s² lateral grip of a fresh soft tyre
    public const double WheelBase = 2.8;
    public const double MaxWheelAngle = 0.55;
    /// <summary>DRS open: less drag, +10% top speed and pull.</summary>
    public const double DrsSpeedFactor = 1.10;

    // Slipstream: following closely behind another car raises the top speed a little.
    /// <summary>Extra top speed at full tow (DRS is +10%).</summary>
    public const double SlipstreamTop = 0.03;
    /// <summary>Tow fades out with distance behind the car ahead (m).</summary>
    public const double SlipstreamRange = 30;
    /// <summary>Tow fades out as you move sideways out of the wake (m).</summary>
    public const double SlipstreamWidth = 3.5;
    /// <summary>No useful tow below this speed (m/s, ~110 km/h).</summary>
    public const double SlipstreamMinSpeed = 30;

    // Blue flags
    /// <summary>A car that must be let through gets the blue flag when it is this close behind (m).</summary>
    public const double BlueFlagRange = 120;
    /// <summary>Yielding happens only on straights: no line radius below this (m)...</summary>
    public const double BlueFlagStraightRadius = 300;
    /// <summary>...from here to this far ahead (m).</summary>
    public const double BlueFlagStraightLookahead = 80;
    /// <summary>A car letting another through on a straight drops to this share of top speed at most...</summary>
    public const double BlueFlagSpeedFactor = 0.7;
    /// <summary>...and to this many m/s below the faster car (about 40 km/h)...</summary>
    public const double BlueFlagSpeedMargin = 11;
    /// <summary>...but not below this (m/s, about 110 km/h).</summary>
    public const double BlueFlagMinSpeed = 30;
    /// <summary>Strongest braking used to let a car through (lighter when it is right behind and in line).</summary>
    public const double BlueFlagMaxBrake = 0.35;

    public const double DrsAccelFactor = 1.10;

    // KERS: energy recovered under braking and deployed as extra engine power.
    public const int KersMaxMode = 3;

    /// <summary>Extra engine pull at the highest KERS mode (scaled by mode / 3).</summary>
    public const double KersPowerBoost = 0.2;

    /// <summary>Seconds a full battery lasts at mode 3 (mode 1 lasts three times longer).</summary>
    public const double KersFullDeployTime = 8;

    /// <summary>Battery fraction recovered per second of full braking at speed.</summary>
    public const double KersChargeRate = 0.25;

    /// <summary>Auto charge, off the throttle: battery fraction recovered per second (at speed), on top of the brake charge.</summary>
    public const double KersCoastChargeRate = 0.12;

    /// <summary>Extra deceleration (m/s²) from the generator while auto charging off the throttle.</summary>
    public const double KersCoastDecel = 5;
    /// <summary>Longest lift-and-coast a computer driver does before a braking point (s); each driver picks their own up to this.</summary>
    public const double AiLiftWindow = 1.5;

    /// <summary>Distance (m) a full tank lasts at average consumption.</summary>
    public const double FullTankRange = 20000;

    public const double CarRadius = 1.1;

    /// <summary>How far (m) the car's centre may go past the asphalt edge before it counts as off track.</summary>
    public const double OffTrackTolerance = 1.8;

    /// <summary>Width of the run-off strip painted beside the asphalt to show the tolerance.</summary>
    public const double RunOffWidth = 1.6;

    /// <summary>Pit lane speed limit (m/s, ~80 km/h).</summary>
    public const double PitSpeedLimit = 22;

    /// <summary>Extra time when the crew was not told in advance that the car is coming in.</summary>
    public const double UnplannedCrewDelay = 5;

    public const double TyreChangeTime = 3.0;

    // Damage from contact between cars (0 = perfect, 1 = wrecked).
    /// <summary>Impacts below this closing speed (m/s) are just rubbing: no damage.</summary>
    public const double DamageThreshold = 4.0;

    /// <summary>Damage grows with the square of the impact speed above the threshold: taps cost little, crashes a lot
    /// (10 m/s ≈ 1%, 20 m/s ≈ 9%, 40 m/s T-bone ≈ 45%).</summary>
    public const double DamageFactor = 0.00035;

    /// <summary>A single hit never wrecks a car outright (several can).</summary>
    public const double MaxDamagePerHit = 0.6;

    public static double ImpactDamage(double impactSpeed)
    {
        var over = Math.Max(0, impactSpeed - DamageThreshold);
        return Math.Min(MaxDamagePerHit, DamageFactor * over * over);
    }

    // Barriers (street circuits)
    /// <summary>Wall hits hurt more than car-to-car contact (nothing gives way): damage = this × <see cref="ImpactDamage"/> of the speed into the wall.</summary>
    public const double WallDamageFactor = 1.5;

    /// <summary>Speed kept when the car scrapes along a wall (the part parallel to it).</summary>
    public const double WallScrape = 0.93;

    /// <summary>A car slower than this (m/s) right after touching a wall...</summary>
    public const double StuckSpeed = 3;

    /// <summary>...for this long (s) is stranded: the virtual safety car comes out and the marshals recover it.</summary>
    public const double StuckTime = 2;

    /// <summary>Seconds the marshals need to put a stranded car back on the track.</summary>
    public const double MarshalRecoveryTime = 6;

    /// <summary>Virtual safety car: speed limit for everyone on track (m/s, about 130 km/h)...</summary>
    public const double VscSpeed = 36;

    /// <summary>...reached by slowing down at this rate (m/s²), not instantly.</summary>
    public const double VscSlowRate = 9;

    /// <summary>Under the VSC the computer drivers also take corners at this share of their normal grip.</summary>
    public const double VscCornerFactor = 0.85;

    /// <summary>Seconds between "VSC ending" and the green flag.</summary>
    public const double VscEndingTime = 4;

    /// <summary>The tow truck reaches a car this many seconds after the driver called it (the VSC is out meanwhile).</summary>
    public const double TowDelay = 6;

    /// <summary>Tow time: held in the box for this many times the time the car would have needed to drive there.</summary>
    public const double TowPenaltyFactor = 3;

    /// <summary>The tow truck can only be called with the car (almost) stopped, m/s.</summary>
    public const double TowRequestSpeed = 3;

    /// <summary>A car stopped with no fuel whose driver does not call the tow truck gets it from the marshals after this many seconds.</summary>
    public const double TowAutoCallTime = 12;

    /// <summary>A computer driver stranded with at least this much damage calls the tow truck (repairs) instead of waiting for the marshals.</summary>
    public const double AiTowDamage = 0.7;

    // Rebounds and spins (car-to-car and wall impacts)
    /// <summary>Share of the closing speed given back as rebound: car against car, car against wall.</summary>
    public const double CarRestitution = 0.5;

    /// <summary>
    /// Car against car: any contact closing faster than <see cref="BounceMinClosing"/> m/s bounces the cars apart at
    /// least this fast (m/s, both cars together), so even a side swipe visibly knocks them away from each other.
    /// </summary>
    public const double CarMinBounce = 7;

    public const double BounceMinClosing = 0.4;

    /// <summary>Car against car: only impacts at least this hard (m/s) spin the cars; lighter ones just bounce.</summary>
    public const double SpinMinImpact = 4;

    public const double WallRestitution = 0.3;

    /// <summary>Wall impacts slower than this (m/s into the wall) only scrape along it: no rebound, no spin.</summary>
    public const double ReboundMinImpact = 3;

    /// <summary>Spin from an off-centre impact: yaw rate (rad/s) = gain × (lever × velocity change) / <see cref="CarInertia"/>.</summary>
    public const double SpinGain = 0.55;

    /// <summary>Radius of gyration squared of the car (m²): about (length² + width²) / 12.</summary>
    public const double CarInertia = 2.1;

    public const double MaxSpinRate = 7;

    /// <summary>The spin dies away at this rate (rad/s²) as the tyres bite again.</summary>
    public const double SpinDecay = 4.5;

    /// <summary>Above this yaw rate (rad/s) the car is spinning: the driver has almost no throttle or steering.</summary>
    public const double SpinControlRate = 1.5;

    /// <summary>
    /// Sideways (or backwards) sliding speed scrubbed off by the tyres (m/s²). A bounce (up to <see cref="BounceKnock"/>
    /// m/s) fades gently so it is visible; a big slide after a high-speed spin is scrubbed off much harder (growing by
    /// <see cref="SlideFrictionGrowth"/> per m/s, up to <see cref="MaxSlideFriction"/>), and harder still on the grass.
    /// </summary>
    public const double KnockFriction = 5;

    public const double BounceKnock = 6;
    public const double SlideFrictionGrowth = 1.5;
    public const double MaxSlideFriction = 30;
    public const double OffTrackSlideFactor = 1.5;

    /// <summary>Drivers are warned (double yellow) of a stranded car this far ahead (m).</summary>
    public const double StuckCarWarningDistance = 250;

    /// <summary>Computer drivers go past a stranded car at most this fast (m/s, about 80 km/h).</summary>
    public const double StuckCarPassSpeed = 22;

    /// <summary>
    /// Pile-up: at least this many cars (the stranded one included) crawling slower than <see cref="PileUpSpeed"/>
    /// within <see cref="PileUpRadius"/> m of a stranded car, for <see cref="PileUpTime"/> s, brings out the red flag.
    /// </summary>
    public const int PileUpCars = 3;

    public const double PileUpSpeed = 4;
    public const double PileUpRadius = 25;
    public const double PileUpTime = 1.0;

    /// <summary>Red flag: every car slows to a stop at this rate (m/s²)...</summary>
    public const double RedFlagSlowRate = 12;

    /// <summary>...and after this many seconds the field is put back on the grid for a standing restart.</summary>
    public const double RedFlagStopTime = 5;

    /// <summary>Most throttle a computer driver uses on an out lap or the cool-down lap, to stay out of everyone's way.</summary>
    public const double SlowLapThrottle = 0.75;

    /// <summary>Top speed lost at 100% damage (aero and bodywork).</summary>
    public const double DamageTopSpeedLoss = 0.15;

    /// <summary>Engine pull lost at 100% damage.</summary>
    public const double DamageAccelLoss = 0.10;

    /// <summary>Seconds in the box to repair 100% damage (done alongside tyres and fuel).</summary>
    public const double FullRepairTime = 12;

    /// <summary>Seconds to fill an empty tank.</summary>
    public const double FullRefuelTime = 12.0;

    public const double RefuelRate = 1.0 / FullRefuelTime; // tank fraction per second

    /// <summary>
    /// Average fuel burn relative to the nominal rate, used for "enough fuel to finish" estimates
    /// (measured 0.69-0.82 depending on track and driver, plus a small margin).
    /// </summary>
    public const double FuelBurnEstimate = 0.85;

    // Gearbox / engine
    public const int GearCount = 6;
    public const double IdleRpm = 4000;
    public const double MaxRpm = 12000;

    /// <summary>Above this the rev counter shows red (close to the limiter).</summary>
    public const double RedlineRpm = 11000;

    /// <summary>The automatic gearbox changes up at this rpm.</summary>
    public const double ShiftUpRpm = 11600;

    /// <summary>Speed (m/s) reached at <see cref="MaxRpm"/> in each gear; 6th covers top speed with DRS.</summary>
    public static readonly double[] GearTopSpeed =
        [0.30 * 88.8, 0.45 * 88.8, 0.59 * 88.8, 0.73 * 88.8, 0.87 * 88.8, 88.8];

    public static double RpmFor(int gear, double speed) =>
        Math.Min(MaxRpm, IdleRpm + (MaxRpm - IdleRpm) * Math.Max(0, speed) / GearTopSpeed[gear - 1]);

    /// <summary>Upper rpm used to pick the best gear for a corner (strong pull on exit without hitting the limiter).</summary>
    public const double IdealCornerRpm = 10500;

    /// <summary>Best gear for taking a corner at <paramref name="speed"/>: the lowest one that is not too close to the limiter.</summary>
    public static int IdealGear(double speed)
    {
        for (var g = 1; g < GearCount; g++)
            if (IdleRpm + (MaxRpm - IdleRpm) * speed / GearTopSpeed[g - 1] <= IdealCornerRpm) return g;
        return GearCount;
    }

    public static double CompoundGrip(TyreCompound c) => c == TyreCompound.Soft ? 1.0 : 0.925;
    public static double CompoundWear(TyreCompound c) => c == TyreCompound.Soft ? 1.0 / 19000 : 1.0 / 46000;

    /// <summary>How much grip is left for a given wear (0 = new, 1 = destroyed).</summary>
    public static double WearGripFactor(double wear) => 1 - 0.45 * Math.Pow(Math.Clamp(wear, 0, 1), 1.5);

    /// <summary>Yaw rate produced by steering input <paramref name="steer"/> at <paramref name="speed"/>, before grip limits.</summary>
    public static double YawPerSteer(double speed)
    {
        var v = Math.Max(Math.Abs(speed), 0.1);
        return Math.Min(SteerLateral / v, v * MaxWheelAngle / WheelBase);
    }
}

public readonly record struct SkidMark(Vec2 A, Vec2 B);

public sealed class Car
{
    public Car(string name, Color color, bool isPlayer)
    {
        Name = name;
        Color = color;
        IsPlayer = isPlayer;
    }

    public string Name { get; }
    public Color Color { get; }
    public bool IsPlayer { get; }
    public int Number { get; set; }
    public AiDriver? Ai { get; set; }

    // Kinematics
    public Vec2 Position { get; set; }
    public double Heading { get; set; }
    public double Speed { get; set; }
    public double SteerAngle { get; private set; }
    public Vec2 Forward => Vec2.FromAngle(Heading);
    public Vec2 Velocity => Forward * Speed + Knock;

    /// <summary>Velocity that is not along the heading (m/s): rebounds and spins. The tyres scrub it off.</summary>
    public Vec2 Knock { get; set; }

    /// <summary>Yaw rate from an impact (rad/s), on top of the steering.</summary>
    public double SpinRate { get; set; }

    public bool Spinning => Math.Abs(SpinRate) > Physics.SpinControlRate;

    /// <summary>Splits a world velocity into speed along the heading (never backwards) and the sliding rest.</summary>
    public void SetVelocity(Vec2 v)
    {
        Speed = Math.Max(0, Vec2.Dot(v, Forward));
        Knock = v - Forward * Speed;
    }

    /// <summary>
    /// An impact: velocity change <paramref name="dv"/> applied at <paramref name="lever"/> from the centre of the car.
    /// The car rebounds, and an off-centre hit sets it spinning.
    /// </summary>
    public void ApplyImpact(Vec2 dv, Vec2 lever)
    {
        var v = Velocity + dv;
        SpinRate = Math.Clamp(SpinRate + Physics.SpinGain * Vec2.Cross(lever, dv) / Physics.CarInertia, -Physics.MaxSpinRate, Physics.MaxSpinRate);
        SetVelocity(v);
    }

    private void StopSliding()
    {
        Knock = Vec2.Zero;
        SpinRate = 0;
    }

    // Controls (set by player or AI each step)
    public double Throttle { get; set; }
    public double Brake { get; set; }
    public double Steer { get; set; }
    public bool DrsRequested { get; set; }

    // Gearbox
    public bool ManualGearbox { get; set; }

    /// <summary>The gearbox shifts by itself: automatic cars, and also manual ones on the pit-lane autopilot or the cool-down lap.</summary>
    public bool AutoShifting => !ManualGearbox || InPitLane || Finished;

    public int Gear { get; private set; } = 1;
    public double Rpm { get; private set; } = Physics.IdleRpm;

    // Consumables
    public double Fuel { get; set; } = 1.0;
    public double TyreWear { get; set; }

    /// <summary>Damage from contact with other cars (0..1): costs top speed and pull until repaired in the pits.</summary>
    public double Damage { get; set; }
    public TyreCompound Compound { get; set; } = TyreCompound.Soft;

    // Track state
    public int TrackIndex { get; set; }
    public double TrackS { get; set; }
    public double Lateral { get; set; }
    public double Progress { get; set; }
    public bool OffTrack { get; private set; }
    public bool Sliding { get; private set; }
    public double SlideAmount { get; private set; }

    // DRS: allowed at the detection line, opened by the driver in the zone, closed by braking or the zone's end.
    public bool DrsAllowed { get; set; }
    public bool DrsOpen { get; private set; }

    /// <summary>
    /// Blue flag: a faster car that this one must not hold up (it is lapping us, or we are on an out / in /
    /// cool-down lap and it is on a flying lap) is close behind. Set by the race each step.
    /// </summary>
    public bool BlueFlag => BlueFlagFor != null;

    /// <summary>The car we have to let through (null: no blue flag).</summary>
    public Car? BlueFlagFor { get; set; }

    /// <summary>Slipstream strength 0..1 from the car ahead (set by the race each step).</summary>
    public double Slipstream { get; set; }

    // KERS
    public double KersBattery { get; set; } = 1.0;

    /// <summary>0 = only recharge, 3 = maximum deployment.</summary>
    public int KersMode { get; set; } = 2;

    public bool KersDeploying { get; private set; }
    public bool KersCharging { get; private set; }

    /// <summary>
    /// Auto charge (toggled with C): the generator also recharges, and slows the car, whenever the driver is
    /// off the throttle, braking included (both charges add up). When off, KERS only charges under braking.
    /// </summary>
    public bool AutoCharge { get; set; } = true;

    /// <summary>Auto charge is harvesting right now (off the throttle, coasting or braking).</summary>
    public bool KersCoastHarvesting { get; private set; }

    // Pit
    public bool PitRequested { get; set; }
    public PitPhase Pit { get; set; } = PitPhase.None;
    public bool InPitLane => Pit != PitPhase.None;
    public int PitBox { get; set; }
    public double CrewDelay { get; set; }
    public TyreCompound NextCompound { get; set; } = TyreCompound.Hard;
    public double PitTimer { get; set; }
    public double PitDuration { get; set; }
    public double GhostTimer { get; set; }

    /// <summary>Speed limit imposed from outside (virtual safety car); infinity when racing normally.</summary>
    public double SpeedCap { get; set; } = double.PositiveInfinity;

    /// <summary>Race time of the last touch with a wall.</summary>
    public double LastWallContact { get; set; } = double.NegativeInfinity;

    /// <summary>How long the car has been crawling against a wall.</summary>
    public double StuckTimer { get; set; }

    /// <summary>Stuck in a wall: the car waits for the marshals (and the VSC is out).</summary>
    public bool Stranded { get; set; }

    public double StrandedAt { get; set; }
    public int PitStops { get; set; }

    /// <summary>The driver called the tow truck (stuck, too damaged or out of fuel): it takes the car to its box.</summary>
    public bool TowRequested { get; set; }

    /// <summary>Race time the tow truck was called.</summary>
    public double TowCalledAt { get; set; }

    /// <summary>Out of fuel: the engine has stopped and the car only coasts (mechanics still push it down the pit lane; the cool-down lap is spared).</summary>
    public bool EngineStopped => Fuel <= 0 && !InPitLane && !Finished;

    /// <summary>Race time of the last touch with another car, and that car.</summary>
    public double LastCarContact { get; set; } = double.NegativeInfinity;

    public Car? LastCarContactWith { get; set; }

    /// <summary>Tow time to sit out in the box before the crew can work on the car (s).</summary>
    public double TowPenaltyTime { get; set; }

    /// <summary>Times this car was towed.</summary>
    public int Tows { get; set; }

    /// <summary>The tow moved the car along the lap up to this race distance: laps that include it are not timed.</summary>
    public double UntimedUntil { get; set; } = double.NegativeInfinity;

    /// <summary>Race distance where the car got stuck before its tow: it is classified there until the penalty has been served.</summary>
    public double TowedFrom { get; set; }

    /// <summary>Laps completed when the car last left the pit lane (0: still on its first stint).</summary>
    public int StintStartLap { get; set; }

    /// <summary>Laps completed since the last pit stop (since the start if it has not stopped yet).</summary>
    public int LapsSincePit => Math.Max(0, (Finished ? FinishLaps : LapsCompleted) - StintStartLap);
    public double PitRefuelTarget { get; set; }

    /// <summary>The driver told the crew to stop fuelling and release the car.</summary>
    public bool PitReleaseRequested { get; set; }

    public bool FuelEnoughAnnounced { get; set; }

    /// <summary>In the box with the tyres on and the tank filled as far as asked: just waiting to be released.</summary>
    public bool PitServiceDone => Pit == PitPhase.Service && PitTimer >= TyresDoneAt && PitTimer >= RepairDoneAt && Fuel >= PitRefuelTarget - 1e-6;

    /// <summary>This stop's plan: fit new tyres (<see cref="NextCompound"/>) and fix the damage?</summary>
    public bool PitChangeTyres { get; set; } = true;

    public bool PitDoRepair { get; set; } = true;

    /// <summary>Repair work planned for this stop (s), and the time in the box when it is finished.</summary>
    public double PitRepairTime { get; set; }

    public double RepairDoneAt => CrewDelay + PitRepairTime;

    /// <summary>Time in the box when the new tyres are on.</summary>
    public double TyresDoneAt => CrewDelay + (PitChangeTyres ? Physics.TyreChangeTime : 0);

    // Timing
    public int LapsCompleted { get; set; }
    public double LapStartTime { get; set; }
    public double LastLap { get; set; } = double.NaN;
    public double BestLap { get; set; } = double.NaN;
    public bool Finished { get; set; }
    public double FinishTime { get; set; }
    public int FinishOrder { get; set; }

    /// <summary>Laps completed when the car took the chequered flag (LapsCompleted keeps counting on the cool-down lap).</summary>
    public int FinishLaps { get; set; }

    /// <summary>Race time at which the car reached each <see cref="CheckpointSpacing"/> metres of race distance.</summary>
    public readonly List<double> CheckpointTimes = new();

    public const double CheckpointSpacing = 10;

    public void RecordCheckpoints(double time)
    {
        while (CheckpointTimes.Count * CheckpointSpacing <= Progress) CheckpointTimes.Add(time);
    }

    /// <summary>Race time at which the car was at race distance <paramref name="progress"/> (interpolated), or NaN if not reached.</summary>
    public double TimeAtProgress(double progress)
    {
        if (progress < 0 || CheckpointTimes.Count == 0) return double.NaN;
        var f = progress / CheckpointSpacing;
        var i = (int)f;
        if (i + 1 >= CheckpointTimes.Count) return i < CheckpointTimes.Count ? CheckpointTimes[i] : double.NaN;
        return CheckpointTimes[i] + (CheckpointTimes[i + 1] - CheckpointTimes[i]) * (f - i);
    }

    /// <summary>Who drives this car; kept from qualifying to the race.</summary>
    public DriverEntry? Entry { get; set; }

    // Practice / qualifying
    /// <summary>The lap in progress started on track at the line and has not been through the pits (counts for timing).</summary>
    public bool LapValid { get; set; }

    /// <summary>Race time when an AI car leaves the garage.</summary>
    public double GarageUntil { get; set; }

    /// <summary>Line crossings in the current run, and how many the AI planned for it.</summary>
    public int RunCrossings { get; set; }

    public int RunPlannedLaps { get; set; }

    public readonly List<SkidMark> SkidMarks = new();
    private Vec2? _lastSkid;

    public double Grip => Physics.CompoundGrip(Compound) * Physics.WearGripFactor(TyreWear);

    /// <summary>What shaped the car's speed in the last physics step (for the debug overlay).</summary>
    public sealed class SpeedBreakdown
    {
        // Top speed and what scales it
        public double BaseTop, Top, DrsTop = 1, TowTop = 1, DamageTop = 1, AiTop = 1, OffTrackTop = 1;
        public bool FuelEmpty, PitLimiter;

        // Engine pull and its multipliers
        public double Engine, Throttle, Gear = 1, Kers = 1, Drs = 1, DamageAccel = 1, Mass = 1, TopFade = 1;

        // Forces taking speed away (m/s², positive numbers)
        public double OverTop, KersHarvest, Brake, BrakeGrip = 1, Rolling, OffTrackDrag, SlideScrub;

        // Cornering
        public double MaxLat, Lat;

        public double Net;
    }

    public SpeedBreakdown Dbg { get; } = new();

    public double MaxLateral(bool offTrack) => Physics.BaseGrip * Grip * (offTrack ? 0.55 : 1.0);

    public void Update(double dt, Track track, bool raceStarted)
    {
        if (Pit is PitPhase.Service or PitPhase.Garage or PitPhase.TowPenalty)
        {
            Speed = 0;
            StopSliding();
            SteerAngle = 0;
            DrsOpen = false;
            KersDeploying = KersCharging = KersCoastHarvesting = false;
            UpdateGearbox(dt);
            return;
        }

        if (!raceStarted)
        {
            Speed = 0;
            StopSliding();
            UpdateGearbox(dt);
            return;
        }

        if (GhostTimer > 0) GhostTimer -= dt;

        OffTrack = !InPitLane && Math.Abs(Lateral) > track.HalfWidth + Physics.OffTrackTolerance;
        var massFactor = 1 + 0.12 * Fuel;
        var maxLat = MaxLateral(OffTrack);

        if (!DrsAllowed || InPitLane || !track.InDrsZone(TrackS) || Brake > 0 || Fuel <= 0) DrsOpen = false;
        else if (DrsRequested) DrsOpen = true;

        var tow = 1 + Physics.SlipstreamTop * Slipstream;
        var top = Physics.TopSpeed * (DrsOpen ? Physics.DrsSpeedFactor : 1) * tow * (1 - Physics.DamageTopSpeedLoss * Damage);
        if (Ai != null) top *= Ai.TopSpeedFactor;
        if (OffTrack) top *= 0.42;
        if (Fuel <= 0 && Finished) top = 12; // dry on the cool-down lap: limps back
        if (InPitLane) top = Math.Min(top, Physics.PitSpeedLimit); // pit limiter
        else top = Math.Min(top, SpeedCap); // virtual safety car

        var accel = 0.0;
        var throttle = Math.Clamp(Throttle, 0, 1) * (Spinning ? 0.15 : 1); // spinning: the driver is a passenger
        var brake = Math.Clamp(Brake, 0, 1);
        if (EngineStopped) throttle = 0; // out of fuel: the engine has stopped, the car only coasts

        // KERS: deploy while the engine is pulling, recharge under braking.
        var kersShare = (double)KersMode / Physics.KersMaxMode;
        KersDeploying = kersShare > 0 && KersBattery > 0 && throttle > 0.5 && Speed < top && !InPitLane && !Finished;
        KersCharging = brake > 0 && Speed > 5 && KersBattery < 1;
        // Auto charge: off the throttle, the generator recharges the battery (and slows the car when coasting).
        // Under braking it keeps harvesting on top of the brake charge; its extra drag only applies when coasting
        // (under braking the brakes already slow the car, so braking distances stay the same).
        KersCoastHarvesting = AutoCharge && throttle == 0 && Speed > 5 && KersBattery < 1 && !InPitLane;
        if (KersCoastHarvesting)
        {
            KersBattery = Math.Min(1, KersBattery + Physics.KersCoastChargeRate * Math.Min(1, Speed / 30) * dt);
            if (brake == 0) accel -= Physics.KersCoastDecel;
            KersCharging = true;
        }
        if (KersDeploying) KersBattery = Math.Max(0, KersBattery - kersShare / Physics.KersFullDeployTime * dt);
        if (KersCharging) KersBattery = Math.Min(1, KersBattery + Physics.KersChargeRate * brake * Math.Min(1, Speed / 30) * dt);
        var kers = KersDeploying ? 1 + Physics.KersPowerBoost * kersShare : 1;

        var dbg = Dbg;
        dbg.BaseTop = Physics.TopSpeed;
        dbg.Top = top;
        dbg.DrsTop = DrsOpen ? Physics.DrsSpeedFactor : 1;
        dbg.TowTop = tow;
        dbg.DamageTop = 1 - Physics.DamageTopSpeedLoss * Damage;
        dbg.AiTop = Ai?.TopSpeedFactor ?? 1;
        dbg.OffTrackTop = OffTrack ? 0.42 : 1;
        dbg.FuelEmpty = EngineStopped;
        dbg.PitLimiter = InPitLane;
        dbg.KersHarvest = KersCoastHarvesting && brake == 0 ? Physics.KersCoastDecel : 0;
        dbg.Throttle = throttle;
        dbg.Kers = kers;
        dbg.Drs = DrsOpen ? Physics.DrsAccelFactor : 1;
        dbg.DamageAccel = 1 - Physics.DamageAccelLoss * Damage;
        dbg.Mass = 1 / massFactor;
        dbg.TopFade = Math.Max(0, 1 - Speed / top);
        dbg.Gear = EngineFactor();
        dbg.Engine = 0;
        dbg.OverTop = 0;
        if (Speed < top)
        {
            dbg.Engine = Physics.EngineAccel * dbg.Drs * kers * dbg.DamageAccel * throttle * dbg.TopFade * dbg.Mass * dbg.Gear;
            accel += dbg.Engine;
        }
        else
        {
            dbg.OverTop = (Speed - top) * 1.2;
            accel -= dbg.OverTop;
        }

        dbg.BrakeGrip = Math.Clamp(Grip, 0.55, 1.1) * (OffTrack ? 0.6 : 1);
        dbg.Brake = Physics.BrakeDecel * brake * dbg.BrakeGrip;
        dbg.Rolling = 0.25 + Speed * 0.004; // rolling resistance
        dbg.OffTrackDrag = OffTrack ? Speed * 0.35 : 0;
        accel -= dbg.Brake + dbg.Rolling + dbg.OffTrackDrag;

        // Steering: the requested yaw rate is limited by tyre grip.
        var steer = Math.Clamp(Steer, -1, 1);
        SteerAngle = steer;
        var yaw = steer * Physics.YawPerSteer(Speed) * (Spinning ? 0.25 : 1);
        var lat = Math.Abs(yaw * Speed);
        Sliding = false;
        SlideAmount = 0;
        dbg.SlideScrub = 0;
        dbg.MaxLat = maxLat;
        if (lat > maxLat && Speed > 1)
        {
            var excess = lat - maxLat;
            yaw *= maxLat / lat; // understeer: car goes wider than requested
            accel -= excess * 0.55; // scrubbing speed
            dbg.SlideScrub = excess * 0.55;
            Sliding = excess > 1.5;
            SlideAmount = excess;
            TyreWear += excess * Physics.CompoundWear(Compound) * Speed * dt * 0.35;
            lat = maxLat;
        }

        dbg.Lat = lat;
        dbg.Net = accel;
        Speed = Math.Max(0, Speed + accel * dt);
        Heading = MathUtil.WrapAngle(Heading + yaw * dt);
        if (SpinRate != 0)
        {
            // The spin turns the car, not its momentum: what is no longer along the heading becomes sliding.
            var v = Velocity;
            Heading = MathUtil.WrapAngle(Heading + SpinRate * dt);
            SetVelocity(v);
            SpinRate = MathUtil.MoveTowards(SpinRate, 0, Physics.SpinDecay * dt);
        }

        var knock = Knock.Length;
        if (knock > 0)
        {
            var friction = Math.Min(Physics.MaxSlideFriction, Physics.KnockFriction + Physics.SlideFrictionGrowth * Math.Max(0, knock - Physics.BounceKnock))
                           * (OffTrack ? Physics.OffTrackSlideFactor : 1);
            Knock = knock <= friction * dt ? Vec2.Zero : Knock * (1 - friction * dt / knock);
            if (knock > 3) Sliding = true; // skid marks
        }

        var dist = Speed * dt;
        Position += Forward * dist + Knock * dt;
        UpdateGearbox(dt);

        // Wear & fuel (not consumed on the cool-down lap)
        if (Finished) return;
        var lateralLoad = lat / Physics.BaseGrip;
        var lockUp = brake > Physics.LockUpBrake && Speed > 30 && !OffTrack ? Physics.LockUpWear : 0;
        TyreWear = Math.Min(1, TyreWear + dist * Physics.CompoundWear(Compound) * (0.55 + 0.9 * lateralLoad + (OffTrack ? 0.8 : 0) + lockUp));
        if (Fuel > 0)
            Fuel = Math.Max(0, Fuel - dist / Physics.FullTankRange * (0.3 + 0.6 * throttle));

        // Skid marks
        if ((Sliding || brake > Physics.LockUpBrake && Speed > 30) && !OffTrack)
        {
            var rear = Position - Forward * 1.6;
            if (_lastSkid is { } last && (rear - last).LengthSquared < 25)
            {
                if ((rear - last).LengthSquared > 1)
                {
                    SkidMarks.Add(new SkidMark(last, rear));
                    if (SkidMarks.Count > 400) SkidMarks.RemoveRange(0, 50);
                    _lastSkid = rear;
                }
            }
            else
            {
                _lastSkid = rear;
            }
        }
        else
        {
            _lastSkid = null;
        }
    }

    /// <summary>
    /// How much of the engine's pull the current gear delivers. Automatic always uses the right gear (1.0).
    /// Manual: the limiter cuts the throttle at the gear's top speed, and a gear that is too high (low rpm) pulls weakly.
    /// </summary>
    private double EngineFactor()
    {
        if (AutoShifting) return 1;
        if (Speed >= Physics.GearTopSpeed[Gear - 1] * 0.995) return 0; // rev limiter
        if (Gear == 1) return 1; // clutch slip pulls away from standstill
        var rpm = Physics.RpmFor(Gear, Speed);
        return Math.Clamp((rpm - 3000) / 5000, 0.25, 1);
    }

    public bool ShiftUp()
    {
        if (AutoShifting || Gear >= Physics.GearCount) return false;
        Gear++;
        return true;
    }

    /// <summary>Changes down unless that would over-rev the engine.</summary>
    public bool ShiftDown()
    {
        if (AutoShifting || Gear <= 1) return false;
        if (Speed > Physics.GearTopSpeed[Gear - 2] * 0.995) return false;
        Gear--;
        return true;
    }

    /// <summary>6-speed gearbox: picks the gear from the speed and computes the engine rpm.</summary>
    private void UpdateGearbox(double dt)
    {
        if (!AutoShifting)
        {
            // Manual: the driver chooses the gear.
        }
        else if (Speed < 0.5)
        {
            Gear = 1;
        }
        else
        {
            while (Gear < Physics.GearCount && Physics.RpmFor(Gear, Speed) >= Physics.ShiftUpRpm) Gear++;
            // Change down once the lower gear would be back around 9000 rpm.
            while (Gear > 1 && Speed < Physics.GearTopSpeed[Gear - 2] * 0.62) Gear--;
        }

        var target = Physics.RpmFor(Gear, Speed);
        if (Speed < 1) target = Math.Max(target, Physics.IdleRpm + Math.Clamp(Throttle, 0, 1) * 5000); // revving on the spot
        // Quick needle response, but an instant drop on upshifts.
        Rpm = target < Rpm - 1500 ? target : Rpm + (target - Rpm) * (1 - Math.Exp(-dt * 18));
    }

    /// <summary>Updates the track position and progress (lap distance) of the car.</summary>
    /// <returns>true if the start/finish line was crossed forward.</returns>
    public bool UpdateTrackPosition(Track track)
    {
        var moved = (Position - _lastTrackedPosition).Length;
        _lastTrackedPosition = Position;
        var idx = track.FindNearest(Position, TrackIndex);
        var (s, lat) = track.Project(Position, idx);
        var ds = s - TrackS;
        if (ds < -track.Length / 2) ds += track.Length;
        if (ds > track.Length / 2) ds -= track.Length;
        if (Math.Abs(ds) > moved + 8)
        {
            // Far off the track the closest point can be on another part of the circuit: the car did not get there
            // (no shortcuts across the infield after a crash) - keep following its own part of the lap.
            idx = track.FindNearest(Position, TrackIndex, allowGlobal: false);
            (s, lat) = track.Project(Position, idx);
            ds = s - TrackS;
            if (ds < -track.Length / 2) ds += track.Length;
            if (ds > track.Length / 2) ds -= track.Length;
            // On the asphalt at the local match, the car really is there (a cut chicane or a wide line): accept it.
            // Otherwise the tracked position stayed behind for good, and at the next corner the lateral offset was
            // measured from the wrong point: the car was "off track" (slowed) on the asphalt.
            if (Math.Abs(ds) > moved + 8 && Math.Abs(lat) > track.HalfWidth + Physics.OffTrackTolerance)
            {
                // Still more than it moved: advance along the lap only as far as the car actually went.
                ds = Math.Clamp(ds, -moved, moved);
                s = track.WrapS(TrackS + ds);
                idx = track.Wrap((int)Math.Round(s / Track.Spacing));
                (_, lat) = track.Project(Position, idx);
            }
        }

        TrackIndex = idx;
        Lateral = lat;
        TrackS = s;
        Progress += ds;
        // Grid starts behind the line (negative progress), so the first crossing after the start is not a lap.
        return (int)Math.Floor(Progress / track.Length) > LapsCompleted;
    }

    /// <summary>Red-flag restart: back on the grid at race distance <paramref name="progress"/>, standing still, racing state cleared.</summary>
    public void PlaceOnGridForRestart(Track track, double s, double lateral, double progress, double time)
    {
        if (Pit == PitPhase.ToExit) StintStartLap = LapsCompleted; // serviced, on the way out: the new stint starts
        PlaceAt(track, s, lateral, progress);
        // Race distance went back: the checkpoints of the part about to be driven again are re-recorded.
        var keep = progress < 0 ? 0 : (int)Math.Floor(progress / CheckpointSpacing) + 1;
        if (CheckpointTimes.Count > keep) CheckpointTimes.RemoveRange(keep, CheckpointTimes.Count - keep);
        LapStartTime = time; // the restart lap is timed from the lights, like the opening lap
        Pit = PitPhase.None;
        PitTimer = 0;
        PitReleaseRequested = false;
        Stranded = false;
        TowRequested = false;
        TowPenaltyTime = 0;
        LastCarContact = double.NegativeInfinity;
        StuckTimer = 0;
        GhostTimer = 0;
        LastWallContact = double.NegativeInfinity;
        SpeedCap = double.PositiveInfinity;
        BlueFlagFor = null;
        Slipstream = 0;
        DrsAllowed = false;
        DrsOpen = false;
        DrsRequested = false;
        Throttle = Brake = Steer = 0;
        _lastSkid = null;
        Ai?.Restart();
    }

    private Vec2 _lastTrackedPosition;

    public void PlaceAt(Track track, double s, double lateral, double progress)
    {
        Position = track.PointAt(s, lateral);
        _lastTrackedPosition = Position;
        Heading = track.TangentAt(s).Angle;
        TrackIndex = track.Wrap((int)Math.Round(track.WrapS(s) / Track.Spacing));
        TrackS = track.WrapS(s);
        Lateral = lateral;
        Progress = progress;
        Speed = 0;
        StopSliding();
    }
}
