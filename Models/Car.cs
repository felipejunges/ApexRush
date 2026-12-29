using System;
using System.Collections.Generic;
using Avalonia.Media;

namespace ApexRush.Models;

public enum TyreCompound
{
    Soft,
    Hard,

    /// <summary>For light rain and a drying track: cold on a soaked track, too hot on a dry one.</summary>
    Intermediate,

    /// <summary>Rain tyre: works on a wet track, overheats on a dry one.</summary>
    Wet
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

    /// <summary>Serving a drive-through penalty: down the pit lane at the limiter, without stopping.</summary>
    DriveThrough,

    /// <summary>Parked in the garage during practice / qualifying, waiting to go out.</summary>
    Garage
}

/// <summary>A wheel torn off in a crash.</summary>
public enum WheelPosition
{
    None,
    FrontLeft,
    FrontRight,
    RearLeft,
    RearRight
}

public static class Physics
{
    public const double TopSpeed = 80; // m/s (~288 km/h)
    public const double EngineAccel = 13.5;
    public const double BrakeDecel = 30;

    /// <summary>The player's brake pressure at the start of a session (<see cref="Car.BrakePressure"/>): no lock-up, no marks.</summary>
    public const double NormalBrake = 0.75;

    /// <summary>Range and step of the player's brake pressure.</summary>
    public const double MinBrakePressure = 0.5, MaxBrakePressure = 1, BrakePressureStep = 0.05;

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

    // Slipstream: every fast car drags a cone of disturbed air behind it (Car.WakeAt). A car with its nose
    // in that cone gets a higher top speed.
    /// <summary>Extra top speed at full tow: nose on the gearbox, dead centre, at top speed (DRS is +10%).</summary>
    public const double SlipstreamTop = 0.04;
    /// <summary>Length of the cone behind a car at top speed (m); it is half as long at <see cref="SlipstreamMinSpeed"/>.</summary>
    public const double SlipstreamRange = 35;
    /// <summary>Half the width of the cone right behind the car (m)...</summary>
    public const double SlipstreamNearWidth = 2;
    /// <summary>...and at its far end (m).</summary>
    public const double SlipstreamFarWidth = 5;
    /// <summary>The tail and the nose of a car, from its centre (m).</summary>
    public const double CarTail = 2.2, CarNose = 2.6;
    /// <summary>No useful tow at or below this speed (m/s, ~110 km/h); it grows from here to the top speed.</summary>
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

    /// <summary>Size of the tank (liters), only for showing fuel: the simulation counts in tank fractions (<see cref="Car.Fuel"/>).</summary>
    public const double TankLiters = 100;

    public const double CarRadius = 1.1;

    /// <summary>How far (m) the car's centre may go past the asphalt edge before it counts as off track.</summary>
    public const double OffTrackTolerance = 1.8;

    /// <summary>Width of the run-off strip painted beside the asphalt to show the tolerance.</summary>
    public const double RunOffWidth = 1.6;

    /// <summary>Pit lane speed limit (m/s, ~80 km/h).</summary>
    public const double PitSpeedLimit = 22;

    /// <summary>Time the pit crew needs to get ready once the driver has requested the stop (or, if not, drives into the pit lane).</summary>
    public const double CrewReadyTime = 10;

    /// <summary>The crew goes back into the garage after a stop or a cancelled request (s).</summary>
    public const double CrewLeaveTime = 4;

    /// <summary>The crew runs to the car that has stopped, and steps back before it leaves (s).</summary>
    public const double CrewStepTime = 0.5;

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

    /// <summary>...for this long (s) is stranded: the virtual safety car comes out, and its driver has to reverse out or call the tow.</summary>
    public const double StuckTime = 2;

    /// <summary>A computer driver stopped on track this long (s) without touching anything (cars waiting for each other) is stranded too.</summary>
    public const double GridlockTime = 10;

    /// <summary>How fast a car that is about to cross the pit exit line is turned along it (rad/s).</summary>
    public const double PitExitLineTurn = 1.8;

    // Reverse gear (nobody puts a stuck car back on the track: it has to drive out by itself, or be towed)
    /// <summary>Top speed in reverse (m/s, about 30 km/h).</summary>
    public const double ReverseTopSpeed = 8;

    public const double ReverseAccel = 5;

    /// <summary>Stopping from reverse, with the brakes or by going for a forward gear (m/s²).</summary>
    public const double ReverseBrake = 12;

    /// <summary>The reverse gear only goes in below this speed (m/s).</summary>
    public const double ReverseMaxEntrySpeed = 1;

    /// <summary>Brake key still held from the stop: against a wall or another car it goes into reverse after this long (s).</summary>
    public const double ReverseHoldTime = 0.6;

    /// <summary>A stranded car that drives forwards this fast again (m/s), touching nothing, has got itself free.</summary>
    public const double FreeSpeed = 5;

    /// <summary>A computer driver that has not got free by itself after this long (s) calls the tow.</summary>
    public const double AiTowAfter = 25;

    /// <summary>Speed limit (m/s, about 130 km/h) in a yellow sector, for everyone under the virtual safety car, and of the safety car itself...</summary>
    public const double VscSpeed = 36;

    /// <summary>...reached by slowing down at this rate (m/s²), not instantly.</summary>
    public const double VscSlowRate = 9;

    /// <summary>Under the VSC the computer drivers also take corners at this share of their normal grip.</summary>
    public const double VscCornerFactor = 0.85;

    /// <summary>...and at this share when waved by and passing the queue, off the racing line.</summary>
    public const double VscPassCornerFactor = 0.95;

    /// <summary>Seconds between "VSC ending" and the green flag.</summary>
    public const double VscEndingTime = 4;

    /// <summary>VSC trigger: a car on track slower than this (m/s) counts as stopped...</summary>
    public const double VscStopSpeed = 3;

    /// <summary>A sector that has been yellow for this long (s) brings out the VSC...</summary>
    public const double VscYellowTime = 3;

    /// <summary>...or this long when the player chose "less" VSC in the menu.</summary>
    public const double VscLessYellowTime = 7;

    /// <summary>A sector stays yellow this long (s) after the danger in it has gone.</summary>
    public const double YellowClearTime = 1;

    /// <summary>No yellow flags in the first seconds of a race: the whole grid is standing.</summary>
    public const double YellowStartGrace = 5;

    /// <summary>A car stopped on track this long (s) is a hazard: the others may pass it, also under the VSC.</summary>
    public const double HazardStopTime = 0.5;

    /// <summary>The same for a car that stands behind another slow car: it is only waiting, unless it takes this long (s).</summary>
    public const double HazardWaitTime = 5;

    /// <summary>A hazard is one until it drives faster than this again (m/s), so nobody has to break off a pass when it pulls away.
    /// Below the speed at which the AI rolls past a stopped car (<see cref="ObstacleRollSpeed"/>), or the whole queue behind it would count as hazards.</summary>
    public const double HazardClearSpeed = 5;

    /// <summary>The AI does not slow down below this while there is space to steer around a stopped car (m/s): a standing car cannot move over.</summary>
    public const double ObstacleRollSpeed = 6;

    /// <summary>"VSC ending" follows this long (s) after the danger has gone.</summary>
    public const double VscGreenDelay = 5;

    /// <summary>Under the VSC the cars run single file on the racing line, this far (m) behind the car ahead.</summary>
    public const double VscFollowRoom = 15;

    /// <summary>A car that gained a place under the VSC slows to this (m/s) and moves aside to give it back.</summary>
    public const double VscGiveBackSpeed = 20;

    /// <summary>A place gained under the VSC must be given back within this long (s) once the track is clear, or the car gets a drive-through penalty.</summary>
    public const double VscGiveBackTime = 15;

    /// <summary>Added to the finishing time (s) for each drive-through penalty not served by the chequered flag: more than the drive-through costs.</summary>
    public const double UnservedPenaltyTime = 20;

    /// <summary>Added to the finishing time (s) for not using both dry compounds (<see cref="RaceSettings.BothDryTyres"/>): far more than a pit stop costs.</summary>
    public const double TyreRulePenaltyTime = 60;

    /// <summary>Share of a lap on a compound that counts as one lap: the pit boxes are not at the line, so an in-lap or out-lap can be a bit short.</summary>
    public const double TyreRuleLap = 0.85;

    /// <summary>The danger must be gone for this long (s) before places gained are given back.</summary>
    public const double VscClearTime = 1.5;

    /// <summary>The VSC waits for places to be given back at most this long (s) after the danger has gone; then the order is accepted as it is.</summary>
    public const double VscOrderMaxTime = 40;

    /// <summary>The leader has reached the safety car when it is this close (m) behind it.</summary>
    public const double ScReachGap = 45;

    /// <summary>Behind the safety car the field gets at most this long (s) to close up.</summary>
    public const double ScGatherMaxTime = 300;

    /// <summary>The safety car waits (slows down) for a leader further behind than this (m).</summary>
    public const double ScWaitGap = 90;

    /// <summary>"Safety car in this lap" needs at least this distance (m) to the pit entry.</summary>
    public const double ScInNotice = 250;

    /// <summary>The field is together when no car is further than this (m) behind the next one on the road.</summary>
    public const double ScQueueGap = 45;

    /// <summary>The safety car leaves its parking place this long (s) before it must (<see cref="SafetyCar.TimeToTrack"/>): it comes out clearly ahead of the leader...</summary>
    public const double ScLeaveMargin = 3.3;

    /// <summary>...but it does not leave any more with less than this in hand: it would come out behind the leader.</summary>
    public const double ScTooLateMargin = 1.0;

    /// <summary>While closing up, the computer drivers look this far (m) ahead for the back of the queue.</summary>
    public const double VscQueueLook = 250;

    /// <summary>The safety car waits at most this long (s) for the waved-by lapped cars to pass the leader.</summary>
    public const double VscWaveByMaxTime = 90;

    /// <summary>After the last waved-by car has passed the leader, the safety car stays out this much longer (s) before it goes in.</summary>
    public const double VscWaveByExtraTime = 30;

    /// <summary>A car is moved to its pit box this many seconds after its driver called the tow.</summary>
    public const double TowDelay = 6;

    /// <summary>Tow time: held in the box for this many times the time the car would have needed to drive there.</summary>
    public const double TowPenaltyFactor = 1.5;

    /// <summary>...and this much more for every tow the car has already had in the session.</summary>
    public const double TowPenaltyStep = 0.25;

    /// <summary>The tow can only be called with the car (almost) stopped, m/s.</summary>
    public const double TowRequestSpeed = 3;

    /// <summary>A computer driver stranded with at least this much damage calls the tow (repairs) instead of reversing out.</summary>
    public const double AiTowDamage = 0.7;

    // Rivalries: a driver who is hit holds a grudge (0..1) against the car to blame.
    /// <summary>Contacts softer than this (m/s) are forgiven...</summary>
    public const double GrudgeMinImpact = 5;

    /// <summary>...harder ones add this much per m/s above it, and at least <see cref="GrudgeMin"/>.</summary>
    public const double GrudgePerSpeed = 0.08;

    public const double GrudgeMin = 0.25;

    /// <summary>One car is to blame when it was moving towards the other this much faster (m/s) than the other way round.</summary>
    public const double GrudgeBlameMargin = 2;

    /// <summary>From this grudge on, the driver is a rival: attacks and defends harder against that car.</summary>
    public const double GrudgeRival = 0.4;

    /// <summary>Seconds a full grudge takes to cool down.</summary>
    public const double GrudgeCoolTime = 200;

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

    // Grass: it hardly slows the car (cutting a corner costs time through TrackLimits), but it has little grip and the tail steps out, more with every wheel on it.
    /// <summary>Drag on the grass, per m/s of speed.</summary>
    public const double GrassDrag = 0.03;

    /// <summary>Top speed on the grass; a faster car comes down to it slowly (<see cref="GrassOverTopRate"/>).</summary>
    public const double GrassTopSpeed = 0.85;
    public const double GrassOverTopRate = 0.1;

    /// <summary>The tail is loose on the grass from the first speed (m/s) on, fully at the second.</summary>
    public const double GrassLooseFrom = 14, GrassLooseFull = 50;

    /// <summary>How loose the tail is with 0, 1, 2, 3 and 4 wheels on the grass (<see cref="Car.WheelsOnGrass"/>)...</summary>
    public static readonly double[] GrassWheels = [0, 0.4, 0.8, 1.3, 1.8];

    /// <summary>...and how much more on a soaked track (+100%).</summary>
    public const double GrassWetLoose = 1;

    /// <summary>Time (s) on the grass until the tail is fully loose: a short trip over the edge is forgiven.</summary>
    public const double GrassLooseTime = 0.5;

    /// <summary>Yaw acceleration (rad/s²) from the bumps and from steering, at full throttle or braking...</summary>
    public const double GrassBumps = 3.2, GrassOversteer = 2.6;

    /// <summary>...and the share of it left when coasting: lifting calms the car.</summary>
    public const double GrassCoasting = 0.25;

    /// <summary>The further the tail is out, the more it wants to come round (rad/s² per rad of slip), and the share of the yaw rate lost per second.</summary>
    public const double GrassSwing = 5, GrassYawDamping = 2;

    /// <summary>With the tail out this far (rad) the car is lost: a real spin.</summary>
    public const double GrassSpinSlip = 0.4;

    // Loss of control: a hard off-centre hit at speed breaks all four tyres loose (Car.LostControl).
    /// <summary>An impact that leaves the car turning at least this fast (rad/s)...</summary>
    public const double LoseControlRate = 3;

    /// <summary>...while moving at least this fast (m/s) sends it into a real spin.</summary>
    public const double LoseControlMinSpeed = 12;

    /// <summary>In a spin the car swaps ends: yaw acceleration (rad/s²) that swings the tail round, strongest broadside.</summary>
    public const double SpinSwing = 7;

    /// <summary>Yaw acceleration (rad/s²) of full steering lock in a spin: enough to catch a small slide, not a big one.</summary>
    public const double SpinCounterSteer = 4;

    /// <summary>Share of the yaw rate that dies away per second in a spin.</summary>
    public const double SpinDamping = 0.6;

    /// <summary>Deceleration (m/s²) of a spinning car sliding nose or tail first...</summary>
    public const double SpinFriction = 12;

    /// <summary>...and the extra when it slides broadside.</summary>
    public const double SpinSideFriction = 12;

    /// <summary>The tyres bite again below this speed (m/s), or when the slide has been caught (nose this close, rad, to the direction of travel).</summary>
    public const double SpinEndSpeed = 6;

    public const double SpinCaughtAngle = 0.2;

    // Lost wheel: a big hit on a badly damaged car tears off the wheel nearest to it.
    /// <summary>A single hit costing at least this much damage...</summary>
    public const double WheelLossHit = 0.12;

    /// <summary>...that leaves the car with at least this much damage tears off a wheel.</summary>
    public const double WheelLossDamage = 0.5;

    /// <summary>On three wheels: top speed (m/s, about 100 km/h), and share of the grip and braking left.</summary>
    public const double WheelLossTopSpeed = 28;

    /// <summary>Slow average speed (m/s) of a car limping round on three wheels, corners included (measured: 17-24): for the choice between limping and the tow.</summary>
    public const double WheelLossLimpSpeed = 17;

    public const double WheelLossGrip = 0.5;
    public const double WheelLossBrake = 0.6;

    /// <summary>On three wheels: the car pulls towards the missing corner (share of steering lock), and shakes by <see cref="WheelLossShake"/> on top.</summary>
    public const double WheelLossPull = 0.16;

    public const double WheelLossShake = 0.12;

    /// <summary>Steering left with a front wheel missing; engine pull left with a rear one missing.</summary>
    public const double WheelLossSteer = 0.6;

    public const double WheelLossDrive = 0.6;

    /// <summary>Extra drag (m/s²) of the car floor scraping along the ground.</summary>
    public const double WheelLossDrag = 2;

    /// <summary>A torn-off wheel lies around for this long (s) before it is cleared away.</summary>
    public const double LooseWheelTime = 40;

    /// <summary>Drivers are warned (double yellow) of a stranded car this far ahead (m).</summary>
    public const double StuckCarWarningDistance = 250;

    /// <summary>Computer drivers go past a stranded car at most this fast (m/s, about 80 km/h).</summary>
    public const double StuckCarPassSpeed = 22;

    /// <summary>Most throttle a computer driver uses on an out lap or the cool-down lap, to stay out of everyone's way.</summary>
    public const double SlowLapThrottle = 0.75;

    /// <summary>Top speed lost at 100% damage (aero and bodywork).</summary>
    public const double DamageTopSpeedLoss = 0.15;

    /// <summary>Engine pull lost at 100% damage.</summary>
    public const double DamageAccelLoss = 0.10;

    /// <summary>Seconds in the box to repair 100% damage (done alongside tyres and fuel).</summary>
    public const double FullRepairTime = 24;

    /// <summary>Seconds to fill an empty tank.</summary>
    public const double FullRefuelTime = 12.0;

    public const double RefuelRate = 1.0 / FullRefuelTime; // tank fraction per second

    /// <summary>
    /// Safety margin on a track's typical fuel burn (<see cref="TrackDefinition.FuelBurn"/>), used for the fuel needed to
    /// finish until the driver has done a clean lap. Drivers differ by a few percent.
    /// </summary>
    public const double FuelEstimateMargin = 0.08;

    /// <summary>Safety margin on the measured average fuel use per lap when working out the fuel needed to finish.</summary>
    public const double FuelMeasuredMargin = 0.03;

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

    public static double CompoundGrip(TyreCompound c) => c switch { TyreCompound.Soft => 1.0, TyreCompound.Hard => 0.925, TyreCompound.Intermediate => 0.96, _ => 0.87 };
    public static double CompoundWear(TyreCompound c) => c switch { TyreCompound.Soft => 1.0 / 19000, TyreCompound.Hard => 1.0 / 46000, TyreCompound.Intermediate => 1.0 / 27000, _ => 1.0 / 32000 };
    public static string CompoundName(TyreCompound c) => c switch { TyreCompound.Soft => "SOFT", TyreCompound.Hard => "HARD", TyreCompound.Intermediate => "INTER", _ => "WET" };
    public static bool IsSlick(TyreCompound c) => c is TyreCompound.Soft or TyreCompound.Hard;

    /// <summary>How much grip is left for a given wear (0 = new, 1 = destroyed).</summary>
    public static double WearGripFactor(double wear) => 1 - 0.45 * Math.Pow(Math.Clamp(wear, 0, 1), 1.5);

    // Tyre temperature (°C, one value for all four tyres). It settles towards a temperature set by how hard the tyres work
    // (Car.UpdateTyreTemperature); sliding and locked brakes heat them directly.
    /// <summary>Full grip between these two: colder or hotter tyres lose grip.</summary>
    public const double TyreIdealMin = 80, TyreIdealMax = 105;
    /// <summary>All cars start the race with tyres at this temperature...</summary>
    public const double TyreStartTemp = 92;
    /// <summary>...but new tyres from the pits are cold.</summary>
    public const double TyreColdTemp = 40;
    public const double TyreAmbientTemp = 25, TyreMaxTemp = 140;
    /// <summary>What a tyre settles at above the ambient: rolling fast, plus cornering on the limit, plus full braking.</summary>
    public const double TyreRollingHeat = 30, TyreCornerHeat = 84, TyreBrakeHeat = 45;
    /// <summary>The heat above needs this speed for its full effect (m/s).</summary>
    public const double TyreHeatSpeed = 40;
    /// <summary>Time a soft tyre needs for about two thirds of a temperature change at speed (s); hard tyres are slower.
    /// Warming up takes longer than cooling down, which happens on the straights.</summary>
    public const double TyreWarmTime = 36, TyreCoolTime = 20;
    public const double HardTyreWarmFactor = 0.7;
    /// <summary>Asking for more than the grip heats the tyres: °C/s for each m/s² too much, up to a limit (m/s²).</summary>
    public const double TyreSlideHeat = 1.5, TyreMaxSlide = 4;
    /// <summary>Locked wheels under strong braking (°C/s).</summary>
    public const double TyreLockUpHeat = 8;

    // A wet track takes grip from every tyre, and changes the heat the tyres make.
    /// <summary>Grip lost on a soaked track, whatever the tyre and its temperature. The same for all tyres: what sets them
    /// apart in the wet is the temperature.</summary>
    public const double WetGripLoss = 0.22;

    /// <summary>Grip left on a track this wet (0..1).</summary>
    public static double WetGripFactor(double wetness) => 1 - WetGripLoss * wetness;

    /// <summary>Share of its heat a slick (soft, hard) still makes on a soaked track: the water keeps it cold.</summary>
    public const double SlickWetHeat = 0.05;
    /// <summary>A wet tyre is made to run cool: on a dry track it makes this much more heat, and overheats.</summary>
    public const double WetTyreDryHeat = 1.6;
    /// <summary>Intermediates are in between: heat on a dry track, and on a soaked one.</summary>
    public const double InterDryHeat = 1.5, InterWetHeat = 0.15;
    /// <summary>Water thrown up by the wheels cools a hot tyre while it rolls without cornering, so mostly on the straights:
    /// °C/s for each degree above <see cref="TyreIdealMin"/>, on a soaked track. It never cools a tyre below that.</summary>
    public const double WaterCooling = 0.12;
    /// <summary>Grip of a tyre at the ambient temperature. A slick on a soaked track gets close to this.</summary>
    public const double FrozenTyreGrip = 0.55;

    /// <summary>Heat a tyre makes on a track this wet (0..1), relative to a slick on a dry track.</summary>
    public static double WetHeatFactor(TyreCompound c, double wetness) => c switch
    {
        TyreCompound.Wet => WetTyreDryHeat + (1 - WetTyreDryHeat) * wetness,
        TyreCompound.Intermediate => InterDryHeat + (InterWetHeat - InterDryHeat) * wetness,
        _ => 1 + (SlickWetHeat - 1) * wetness
    };

    /// <summary>Grip left at a tyre temperature: 1 in the ideal window, about 0.86 fresh from the pits, much less when colder still.</summary>
    public static double TemperatureGripFactor(double temp) =>
        temp < TyreColdTemp ? FrozenTyreGrip + (0.86 - FrozenTyreGrip) * Math.Max(0, temp - TyreAmbientTemp) / (TyreColdTemp - TyreAmbientTemp)
        : temp < TyreIdealMin ? 1 - 0.14 * (TyreIdealMin - temp) / (TyreIdealMin - TyreColdTemp)
        : temp > TyreIdealMax ? Math.Max(0.8, 1 - 0.15 * (temp - TyreIdealMax) / 25)
        : 1;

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
    public Vec2 Velocity => Forward * (Speed - ReverseSpeed) + Knock;

    /// <summary>The driver has the reverse gear in: the throttle drives the car backwards. Set by the player's keys or the AI.</summary>
    public bool Reverse { get; set; }

    /// <summary>Speed backwards under its own power (m/s); <see cref="Speed"/> is 0 meanwhile, it is never negative.</summary>
    public double ReverseSpeed { get; private set; }

    /// <summary>In reverse gear, or still rolling backwards from it.</summary>
    public bool InReverse => Reverse || ReverseSpeed > 0;

    /// <summary>Speed along the heading after a contact: backwards only counts in reverse gear.</summary>
    public void SetSpeedAlong(double along)
    {
        ReverseSpeed = InReverse ? Math.Clamp(-along, 0, Physics.ReverseTopSpeed) : 0;
        Speed = Math.Max(0, along);
    }

    /// <summary>Velocity that is not along the heading (m/s): rebounds and spins. The tyres scrub it off.</summary>
    public Vec2 Knock { get; set; }

    /// <summary>Yaw rate from an impact (rad/s), on top of the steering.</summary>
    public double SpinRate { get; set; }

    public bool Spinning => LostControl || Math.Abs(SpinRate) > Physics.SpinControlRate;

    /// <summary>A real spin: all four tyres sliding, the car swaps ends and goes where its momentum takes it.</summary>
    public bool LostControl { get; private set; }

    /// <summary>The wheel torn off in a crash (None: all four on). Refitted in the pits with the repairs.</summary>
    public WheelPosition LostWheel { get; set; }

    public bool HasLostWheel => LostWheel != WheelPosition.None;

    /// <summary>Side of the missing wheel: -1 left, +1 right, 0 none.</summary>
    public int LostWheelSide => LostWheel switch
    {
        WheelPosition.FrontLeft or WheelPosition.RearLeft => -1,
        WheelPosition.FrontRight or WheelPosition.RearRight => 1,
        _ => 0
    };

    private bool LostFrontWheel => LostWheel is WheelPosition.FrontLeft or WheelPosition.FrontRight;
    private bool LostRearWheel => LostWheel is WheelPosition.RearLeft or WheelPosition.RearRight;

    /// <summary>Braking left: all of it, or less on three wheels.</summary>
    public double WheelBrakeFactor => HasLostWheel ? Physics.WheelLossBrake : 1;

    private double _shakePhase;

    /// <summary>All damage fixed, the missing wheel included.</summary>
    public void Repair()
    {
        Damage = 0;
        LostWheel = WheelPosition.None;
    }

    /// <summary>Splits a world velocity into speed along the heading (backwards only in reverse gear) and the sliding rest.</summary>
    public void SetVelocity(Vec2 v)
    {
        SetSpeedAlong(Vec2.Dot(v, Forward));
        Knock = v - Forward * (Speed - ReverseSpeed);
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
        if (Math.Abs(SpinRate) >= Physics.LoseControlRate && v.Length >= Physics.LoseControlMinSpeed) LostControl = true;
    }

    /// <summary>
    /// One step of a real spin. The momentum carries the car on while friction slows it (more when broadside); the tail
    /// swings round to the front, so it turns fast broadside, slowly end-on, and may slide on backwards. The driver can
    /// only counter-steer, which saves a small slide. It ends once the car is slow, or pointing where it is going.
    /// </summary>
    private void UpdateSpin(double dt)
    {
        var v = Velocity;
        var speed = v.Length;
        var slip = speed > 0.1 ? MathUtil.WrapAngle(Heading - v.Angle) : 0;
        if (speed < Physics.SpinEndSpeed || Math.Abs(slip) < Physics.SpinCaughtAngle && Math.Abs(SpinRate) < 0.8)
        {
            LostControl = false;
            return;
        }

        var bite = Math.Min(1, speed / 25);
        var counter = Math.Cos(slip) > 0 ? SteerAngle * Physics.SpinCounterSteer : 0; // no use when going backwards
        SpinRate += (Physics.SpinSwing * Math.Sin(slip) + counter) * bite * dt;
        SpinRate = Math.Clamp(SpinRate * (1 - Physics.SpinDamping * dt), -Physics.MaxSpinRate, Physics.MaxSpinRate);
        Heading = MathUtil.WrapAngle(Heading + SpinRate * dt);
        var friction = (Physics.SpinFriction + Physics.SpinSideFriction * Math.Abs(Math.Sin(slip))) * (OffTrack ? Physics.OffTrackSlideFactor : 1);
        SetVelocity(v * Math.Max(0, 1 - friction * dt / speed));
        Sliding = true;
        SlideAmount = speed * Math.Abs(Math.Sin(slip));
    }

    // The tail on the grass
    private double _grassLoose; // 0..1
    private double _grassPhase;
    private double _grassYaw; // rad/s

    /// <summary>
    /// On the grass the tail steps out: over the bumps, and more with every wheel on it, a wet track, steering, throttle or braking
    /// and speed. Counter-steering and lifting catch it; too much of it is a spin.
    /// </summary>
    private void UpdateGrass(double dt, double pedals)
    {
        if (WheelsOnGrass > 0 && _grassLoose == 0) _grassPhase = Position.X + Position.Y; // not the same bumps every time
        _grassLoose = WheelsOnGrass > 0 ? Math.Min(1, _grassLoose + dt / Physics.GrassLooseTime) : 0;
        if (_grassLoose == 0 || LostControl)
        {
            _grassYaw = 0;
            return;
        }

        var loose = _grassLoose * Physics.GrassWheels[WheelsOnGrass] * (1 + Physics.GrassWetLoose * TrackWetness) * Math.Clamp((Speed - Physics.GrassLooseFrom) / (Physics.GrassLooseFull - Physics.GrassLooseFrom), 0, 1);
        var upset = loose * (Physics.GrassCoasting + (1 - Physics.GrassCoasting) * pedals);
        _grassPhase += Speed * dt;
        var bumps = 0.65 * Math.Sin(_grassPhase / 11) + 0.35 * Math.Sin(_grassPhase / 4.3);
        var v = Velocity;
        var slip = Speed > 5 ? MathUtil.WrapAngle(Heading - v.Angle) : 0;
        _grassYaw += (upset * (Physics.GrassBumps * bumps + Physics.GrassOversteer * SteerAngle + Physics.GrassSwing * slip) - Physics.GrassYawDamping * _grassYaw) * dt;
        Heading = MathUtil.WrapAngle(Heading + _grassYaw * dt); // the momentum goes on where it was going
        SetVelocity(v);
        if (Math.Abs(slip) < Physics.GrassSpinSlip || Speed < Physics.LoseControlMinSpeed || loose == 0) return;
        LostControl = true;
        SpinRate = _grassYaw + Math.Sign(slip) * Physics.SpinControlRate;
    }

    /// <summary>Velocity just before the contacts of this step were resolved.</summary>
    public Vec2 LastVelocity { get; set; }

    private void StopSliding()
    {
        LostControl = false;
        Reverse = false;
        ReverseSpeed = 0;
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
    /// <summary>Fuel left, as a fraction of a full tank; shown in liters (<see cref="Physics.TankLiters"/>).</summary>
    public double Fuel { get; set; } = 1.0;
    public double TyreWear { get; set; }

    /// <summary>Share of the full tyre wear and fuel use (<see cref="RaceSettings.Consumption"/>).</summary>
    public double ConsumptionRate { get; set; } = 1;

    /// <summary>Temperature of the tyres (°C).</summary>
    public double TyreTemp { get; set; } = Physics.TyreStartTemp;

    /// <summary>Water on the track, 0..1 (set by the race each step).</summary>
    public double TrackWetness { get; set; }

    public bool TyresCold => TyreTemp < Physics.TyreIdealMin;
    public bool TyresHot => TyreTemp > Physics.TyreIdealMax;

    /// <summary>A new set, straight from the rack: no wear, but cold.</summary>
    public void FitNewTyres(TyreCompound compound)
    {
        Compound = compound;
        TyreWear = 0;
        TyreTemp = Physics.TyreColdTemp;
    }

    /// <summary>
    /// The tyres settle towards a temperature given by the speed, the cornering load (0..1 of the grip) and the brakes.
    /// Sliding (<paramref name="excess"/>, m/s² beyond the grip) and locked wheels heat them on top of that. How much of that
    /// heat they really get depends on the tyre and the water on the track, which also cools hot tyres on the straights.
    /// </summary>
    private void UpdateTyreTemperature(double dt, double load, double brake, double excess, bool locked)
    {
        var made = Physics.WetHeatFactor(Compound, TrackWetness);
        var rolling = Math.Min(1, Speed / Physics.TyreHeatSpeed);
        var settle = Physics.TyreAmbientTemp + made * rolling * (Physics.TyreRollingHeat + Physics.TyreCornerHeat * load + Physics.TyreBrakeHeat * brake);
        var rate = (0.25 + 0.75 * rolling) / (settle > TyreTemp ? Physics.TyreWarmTime : Physics.TyreCoolTime);
        var heat = (settle - TyreTemp) * rate +
                   made * (Physics.TyreSlideHeat * Math.Min(Physics.TyreMaxSlide, excess) + (locked ? Physics.TyreLockUpHeat : 0));
        if (Compound == TyreCompound.Hard) heat *= Physics.HardTyreWarmFactor;
        heat -= Physics.WaterCooling * TrackWetness * rolling * (1 - Math.Min(1, load)) * Math.Max(0, TyreTemp - Physics.TyreIdealMin);
        if (IsPlayer)
        {
            // The same sum, split by cause
            var part = Compound == TyreCompound.Hard ? Physics.HardTyreWarmFactor : 1;
            var work = made * rolling * rate * part;
            TyreWork.AddHeat(dt, work * Physics.TyreRollingHeat, work * Physics.TyreCornerHeat * load, work * Physics.TyreBrakeHeat * brake,
                made * part * Physics.TyreSlideHeat * Math.Min(Physics.TyreMaxSlide, excess), locked ? made * part * Physics.TyreLockUpHeat : 0, heat);
        }

        TyreTemp = Math.Clamp(TyreTemp + heat * dt, Physics.TyreAmbientTemp, Physics.TyreMaxTemp);
    }

    /// <summary>What heats and wears the tyres at the moment, by cause (the player's car only, for the HUD).</summary>
    public TyreWork TyreWork { get; } = new();

    /// <summary>Damage from contact with other cars (0..1): costs top speed and pull until repaired in the pits.</summary>
    public double Damage { get; set; }
    public TyreCompound Compound { get; set; } = TyreCompound.Soft;

    // Track state
    public int TrackIndex { get; set; }
    public double TrackS { get; set; }
    public double Lateral { get; set; }
    public double Progress { get; set; }
    public bool OffTrack { get; private set; }

    /// <summary>On the grass; not when off its own part of the lap but on the asphalt of another one.</summary>
    public bool OnGrass => OffTrack && !_onOtherAsphalt;

    /// <summary>Wheels past the strip beside the asphalt, on the grass (0..4). It can be some of them long before the car is <see cref="OffTrack"/>.</summary>
    public int WheelsOnGrass { get; private set; }

    /// <summary>The middle of each wheel, forwards and to the right of the middle of the car (m).</summary>
    private static readonly (WheelPosition Wheel, double Forward, double Right)[] Wheels =
    [
        (WheelPosition.FrontLeft, 1.35, -0.925), (WheelPosition.FrontRight, 1.35, 0.925),
        (WheelPosition.RearLeft, -1.5, -0.925), (WheelPosition.RearRight, -1.5, 0.925)
    ];

    private int CountWheelsOnGrass(Track track)
    {
        var grass = track.HalfWidth + Physics.RunOffWidth;
        if (InPitLane || _onOtherAsphalt || Math.Abs(Lateral) < grass - 2) return 0; // (no wheel is further out than that)
        var normal = track.Normals[TrackIndex];
        var count = 0;
        foreach (var (wheel, forward, right) in Wheels)
        {
            if (wheel == LostWheel) continue;
            var offset = Forward * forward + new Vec2(-Forward.Y, Forward.X) * right;
            var lateral = Lateral + Vec2.Dot(offset, normal);
            if (Math.Abs(lateral) > grass && !track.OnPitEntryRoad(TrackS, lateral, Position + offset) && !track.OnPitExitRoad(TrackS, lateral) && !track.OnRunOff(TrackS, lateral)) count++;
        }

        return count;
    }

    private bool _onOtherAsphalt;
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

    /// <summary>How strong this car's own wake is, 0..1: it grows with its speed. None in the pit lane.</summary>
    public double WakeStrength => InPitLane ? 0 : Math.Clamp(
        (Velocity.Length - Physics.SlipstreamMinSpeed) / (Physics.TopSpeed - Physics.SlipstreamMinSpeed), 0, 1);

    /// <summary>Length of the wake cone behind this car (m).</summary>
    public double WakeLength => Physics.SlipstreamRange * (0.5 + 0.5 * WakeStrength);

    /// <summary>The tip of the wake cone: the tail of the car.</summary>
    public Vec2 WakeOrigin => Position - Forward * Physics.CarTail;

    /// <summary>The way the wake trails: away from where the car is going.</summary>
    public Vec2 WakeDirection => -Velocity.Normalized();

    /// <summary>
    /// The tow this car gives at a point, 0..1: the faster the car, the closer the point is behind it and the
    /// nearer to the middle of the cone, the more. 0 outside the cone.
    /// </summary>
    public double WakeAt(Vec2 point)
    {
        var strength = WakeStrength;
        if (strength <= 0) return 0;
        var offset = point - WakeOrigin;
        var back = Vec2.Dot(offset, WakeDirection) / WakeLength; // 0 at the tail, 1 at the end of the cone
        if (back is < 0 or >= 1) return 0;
        var halfWidth = Physics.SlipstreamNearWidth + (Physics.SlipstreamFarWidth - Physics.SlipstreamNearWidth) * back;
        var side = Math.Abs(Vec2.Cross(offset, WakeDirection)) / halfWidth;
        return side >= 1 ? 0 : strength * (1 - back) * (1 - side);
    }

    // KERS
    public double KersBattery { get; set; } = 1.0;

    /// <summary>0 = only recharge, 3 = maximum deployment.</summary>
    public int KersMode { get; set; } = 2;

    /// <summary>How hard the player's brake key presses the pedal (0..1). The AI modulates the pedal itself.</summary>
    public double BrakePressure { get; set; } = Physics.NormalBrake;

    public bool KersDeploying { get; private set; }
    public bool KersCharging { get; private set; }

    /// <summary>
    /// Auto charge (toggled with C): the generator also recharges, and slows the car, whenever the driver is
    /// off the throttle, braking included (both charges add up). When off, KERS only charges under braking.
    /// </summary>
    public bool AutoCharge { get; set; } = true;

    /// <summary>Held to the virtual safety car's speed limit: KERS gives no power (it charges as usual). Set by the race each step.</summary>
    public bool KersBlocked { get; set; }

    /// <summary>Auto charge is harvesting right now (off the throttle, coasting or braking).</summary>
    public bool KersCoastHarvesting { get; private set; }

    // Pit
    public bool PitRequested { get; set; }
    public PitPhase Pit { get; set; } = PitPhase.None;
    public bool InPitLane => Pit != PitPhase.None;

    /// <summary>Out of the pit lane, but still beside the pit exit line, which it cannot cross (<see cref="Race.HoldBehindPitExitLine"/>).</summary>
    public bool OnPitExit { get; set; }
    public int PitBox { get; set; }

    /// <summary>Time in the box before the crew can start: what it still needed to get ready when the car stopped.</summary>
    public double CrewDelay { get; set; }

    /// <summary>How far the crew has got ready: 0 = in the garage, 1 = ready (<see cref="Physics.CrewReadyTime"/> after the request).</summary>
    public double CrewReady { get; private set; }

    /// <summary>Seconds until the crew is ready, once requested.</summary>
    public double CrewReadyIn => (1 - CrewReady) * Physics.CrewReadyTime;

    /// <summary>0 = the crew waits beside the box, 1 = everybody is at the car (only for show).</summary>
    public double CrewAtCar { get; private set; }

    /// <summary>The crew gets ready while a stop is requested and stays out until the car leaves; otherwise it goes back in.</summary>
    public void UpdateCrew(double dt)
    {
        var called = PitRequested || TowRequested || Pit is PitPhase.ToBox or PitPhase.TowPenalty or PitPhase.Service;
        var working = Pit == PitPhase.Service && PitTimer >= CrewDelay && PitDuration - PitTimer > Physics.CrewStepTime;
        CrewAtCar = MathUtil.MoveTowards(CrewAtCar, working ? 1 : 0, dt / Physics.CrewStepTime);
        if (called) CrewReady = Math.Min(1, CrewReady + dt / Physics.CrewReadyTime);
        else if (CrewAtCar <= 0) CrewReady = Math.Max(0, CrewReady - dt / Physics.CrewLeaveTime);
    }

    public TyreCompound NextCompound { get; set; } = TyreCompound.Hard;

    /// <summary>The driver chose the tyres for the next stop (T). Until then the plan follows the weather.</summary>
    public bool NextTyresChosen { get; set; }

    /// <summary>The player wants to keep the tyres at the next stop.</summary>
    public bool KeepTyres { get; set; }

    /// <summary>Fuel (tank fraction) the player wants to add at the next stop, whether it will fit or not: what does not fit is left out at the stop. Null: automatic, enough to finish.</summary>
    public double? NextFuelAdd { get; set; }
    public double PitTimer { get; set; }
    public double PitDuration { get; set; }
    /// <summary>Above 0: nothing collides with the car. Only finished cars (cool-down lap) are ghosts.</summary>
    public double GhostTimer { get; set; }

    /// <summary>Speed limit imposed from outside (virtual safety car); infinity when racing normally.</summary>
    public double SpeedCap { get; set; } = double.PositiveInfinity;

    /// <summary>Race time of the last touch with a wall.</summary>
    public double LastWallContact { get; set; } = double.NegativeInfinity;

    /// <summary>How long the car has been crawling against a wall.</summary>
    public double StuckTimer { get; set; }

    /// <summary>How long the car has been stopped (slower than <see cref="Physics.VscStopSpeed"/>) on the track: the VSC trigger.</summary>
    public double StoppedTimer { get; set; }

    /// <summary>Stopped, spinning, spun round or out of fuel on the track (<see cref="Race.UpdateVsc"/>): may be passed under the VSC, and loses its place in the marked order.</summary>
    public bool Hazard { get; set; }

    /// <summary>A hazard or on three wheels: others may pass it under the VSC, the SC and in a yellow sector.</summary>
    public bool MayBePassed => (Hazard || HasLostWheel) && !InPitLane && !Finished;

    /// <summary>Stuck against a wall or another car, or out of fuel. The driver has to reverse out or call the tow: until the car drives freely again it is a hazard for the others.</summary>
    public bool Stranded { get; set; }

    public double StrandedAt { get; set; }
    public int PitStops { get; set; }

    /// <summary>Drive-through penalties still to serve (<see cref="Race.DriveThroughDue"/>).</summary>
    public int DriveThroughs { get; set; }

    /// <summary>What the last one was for, as the engineer says it.</summary>
    public string DriveThroughReason { get; set; } = "";

    /// <summary>A corner was cut in this lap (<see cref="TrackLimits"/>): it is no best lap and no record.</summary>
    public bool LapCut { get; set; }

    /// <summary>Computer driver: takes the pit entry this time to serve the penalty.</summary>
    public bool DriveThroughPlanned { get; set; }

    /// <summary>Metres raced on soft and on hard tyres (<see cref="RaceSettings.BothDryTyres"/>).</summary>
    public double SoftDistance { get; set; }

    public double HardDistance { get; set; }

    /// <summary>Seconds added to the finishing time for penalties that were not served (included in <see cref="FinishTime"/>).</summary>
    public double TimePenalty { get; set; }

    /// <summary>The driver called the tow (stuck, too damaged or out of fuel): it takes the car to its box.</summary>
    public bool TowRequested { get; set; }

    /// <summary>Race time the tow was called.</summary>
    public double TowCalledAt { get; set; }

    /// <summary>Out of fuel: the engine has stopped and the car only coasts (mechanics still push it down the pit lane; the cool-down lap is spared).</summary>
    public bool EngineStopped => Fuel <= 0 && !InPitLane && !Finished;

    /// <summary>Race time of the last touch with another car, and that car.</summary>
    public double LastCarContact { get; set; } = double.NegativeInfinity;

    public Car? LastCarContactWith { get; set; }

    private readonly Dictionary<Car, double> _grudges = new();

    /// <summary>How angry this driver is with <paramref name="other"/>, 0..1 (see <see cref="Physics.GrudgeRival"/>).</summary>
    public double GrudgeAgainst(Car other) => _grudges.GetValueOrDefault(other);

    public void AddGrudge(Car other, double amount) => _grudges[other] = Math.Min(1, GrudgeAgainst(other) + amount);

    public void CoolDown(double dt)
    {
        if (_grudges.Count == 0) return;
        foreach (var other in new List<Car>(_grudges.Keys))
        {
            var left = _grudges[other] - dt / Physics.GrudgeCoolTime;
            if (left > 0) _grudges[other] = left;
            else _grudges.Remove(other);
        }
    }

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
    public bool PitServiceDone => PitCanLeave && PitTimer >= RepairDoneAt;

    /// <summary>This stop's plan: fit new tyres (<see cref="NextCompound"/>)?</summary>
    public bool PitChangeTyres { get; set; } = true;

    /// <summary>New tyres at this stop, or at the next one while the car is still on its way.</summary>
    public bool PitChangeTyresPlanned => Pit is PitPhase.Service or PitPhase.ToExit ? PitChangeTyres : !KeepTyres;

    /// <summary>A wheel is missing: it goes on together with the tyres, before the car may leave.</summary>
    public bool PitFitWheel { get; set; }

    /// <summary>Damage when the car stopped in the box: it is worked off steadily from there.</summary>
    public double PitDamage { get; set; }

    /// <summary>The player let go of the throttle in the box: from then on, throttle means "go".</summary>
    public bool PitThrottleArmed { get; set; }

    /// <summary>Tyres on and fuelling done: the player may leave now, even with repairs left.</summary>
    public bool PitCanLeave => Pit == PitPhase.Service && PitTimer >= TyresDoneAt && Fuel >= PitRefuelTarget - 1e-6;

    /// <summary>Repair work for this stop (s), and the time in the box when it is finished.</summary>
    public double PitRepairTime { get; set; }

    public double RepairDoneAt => CrewDelay + PitRepairTime;

    /// <summary>Time in the box when the new tyres are on.</summary>
    public double TyresDoneAt => CrewDelay + (PitChangeTyres || PitFitWheel ? Physics.TyreChangeTime : 0);

    // Fuel use per lap (for the "laps of fuel" estimate)
    /// <summary>Fuel in the tank when the current lap started.</summary>
    public double LapFuelStart { get; set; }

    /// <summary>The current lap does not count for fuel use: VSC, contact, spin, grass, pit lane, out of fuel, or the start.</summary>
    public bool LapFuelDirty { get; set; } = true;

    /// <summary>Fuel used (tank fraction) on the last clean laps, newest last, at most <see cref="FuelLog.MaxLaps"/>. Seeded from disk for the player.</summary>
    public List<double> FuelLapHistory { get; } = new();

    // Timing
    public int LapsCompleted { get; set; }
    public double LapStartTime { get; set; }
    public double LastLap { get; set; } = double.NaN;
    public double BestLap { get; set; } = double.NaN;
    public bool Finished { get; set; }
    public double FinishTime { get; set; }

    /// <summary>Out of the session for skipping a checkpoint (<see cref="Race.Disqualify"/>): classified last, without a lap time.</summary>
    public bool Disqualified { get; set; }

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

    /// <summary>Grip of the tyres themselves: compound, wear and temperature, without the water on the track.</summary>
    private double TyreGrip => Physics.CompoundGrip(Compound) * Physics.WearGripFactor(TyreWear) * Physics.TemperatureGripFactor(TyreTemp);

    public double Grip => TyreGrip * Physics.WetGripFactor(TrackWetness);

    /// <summary>How much of <see cref="Physics.BrakeDecel"/> the tyres can put on the asphalt.</summary>
    public double BrakeGrip => Math.Clamp(TyreGrip, 0.55, 1.1) * Physics.WetGripFactor(TrackWetness);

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

    /// <summary>On its way out of the pits, past the end of the speed limit.</summary>
    public bool PastPitLimit(Track track) => (Pit is PitPhase.ToExit or PitPhase.DriveThrough) && track.SignedS(TrackS) >= track.PitLimitEndS;

    public double MaxLateral(bool offTrack) => Physics.BaseGrip * Grip * (offTrack ? 0.55 : 1.0) * (HasLostWheel ? Physics.WheelLossGrip : 1);

    public void Update(double dt, Track track, bool raceStarted)
    {
        if (Pit is PitPhase.Service or PitPhase.Garage or PitPhase.TowPenalty)
        {
            Speed = 0;
            StopSliding();
            SteerAngle = 0;
            DrsOpen = false;
            KersDeploying = KersCharging = KersCoastHarvesting = false;
            UpdateTyreTemperature(dt, 0, 0, 0, false); // standing still: they cool down
            if (IsPlayer) TyreWork.AddWear(dt, 0, 0, 0, 0);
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
        if (InPitLane || EngineStopped || LostControl) Reverse = false;
        if (InPitLane) ReverseSpeed = 0;

        OffTrack = !InPitLane && Math.Abs(Lateral) > track.HalfWidth + Physics.OffTrackTolerance && !track.OnPitEntryRoad(TrackS, Lateral, Position) && !track.OnPitExitRoad(TrackS, Lateral) && !track.OnRunOff(TrackS, Lateral);
        WheelsOnGrass = CountWheelsOnGrass(track);
        var massFactor = 1 + 0.12 * Fuel;
        var maxLat = MaxLateral(OnGrass);

        if (!DrsAllowed || InPitLane || !track.InDrsZone(TrackS) || Brake > 0 || Fuel <= 0) DrsOpen = false;
        else if (DrsRequested) DrsOpen = true;

        var tow = 1 + Physics.SlipstreamTop * Slipstream;
        var top = Physics.TopSpeed * (DrsOpen ? Physics.DrsSpeedFactor : 1) * tow * (1 - Physics.DamageTopSpeedLoss * Damage);
        if (Ai != null) top *= Ai.TopSpeedFactor;
        if (OnGrass) top *= Physics.GrassTopSpeed;
        if (HasLostWheel) top = Math.Min(top, Physics.WheelLossTopSpeed);
        if (Fuel <= 0 && Finished) top = 12; // dry on the cool-down lap: limps back
        var limiter = InPitLane && !PastPitLimit(track);
        if (limiter) top = Math.Min(top, Physics.PitSpeedLimit); // pit limiter
        else top = Math.Min(top, SpeedCap); // virtual safety car

        var accel = 0.0;
        var throttle = Math.Clamp(Throttle, 0, 1) * (Spinning ? 0.15 : 1); // spinning: the driver is a passenger
        var brake = Math.Clamp(Brake, 0, 1);
        if (LostRearWheel) throttle *= Physics.WheelLossDrive;
        var backwards = 0.0;
        if (InReverse) (backwards, throttle) = (Reverse ? throttle : 0, 0); // the throttle works the other way
        if (EngineStopped) throttle = 0; // out of fuel: the engine has stopped, the car only coasts

        // KERS: deploy while the engine is pulling, recharge under braking.
        var kersShare = (double)KersMode / Physics.KersMaxMode;
        KersDeploying = !KersBlocked && kersShare > 0 && KersBattery > 0 && throttle > 0.5 && Speed < top && !InPitLane && !Finished;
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
        dbg.OffTrackTop = OnGrass ? Physics.GrassTopSpeed : 1;
        dbg.FuelEmpty = EngineStopped;
        dbg.PitLimiter = limiter;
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
            dbg.OverTop = (Speed - top) * (OnGrass && Speed <= SpeedCap && !HasLostWheel ? Physics.GrassOverTopRate : 1.2);
            accel -= dbg.OverTop;
        }

        dbg.BrakeGrip = BrakeGrip * (OnGrass ? 0.6 : 1) * WheelBrakeFactor;
        dbg.Brake = Physics.BrakeDecel * brake * dbg.BrakeGrip;
        dbg.Rolling = 0.25 + Speed * 0.004 + (HasLostWheel ? Physics.WheelLossDrag : 0); // rolling resistance
        dbg.OffTrackDrag = OnGrass ? Speed * Physics.GrassDrag : 0;
        accel -= dbg.Brake + dbg.Rolling + dbg.OffTrackDrag;

        // Steering: the requested yaw rate is limited by tyre grip.
        var steer = Math.Clamp(Steer, -1, 1);
        SteerAngle = steer;
        if (HasLostWheel && !InPitLane)
        {
            // Three wheels: the car pulls towards the missing corner and shakes, and steers badly without a front wheel.
            if (LostFrontWheel) steer *= Physics.WheelLossSteer;
            _shakePhase += Speed * dt * 0.6;
            steer += (LostWheelSide * Physics.WheelLossPull + Math.Sin(_shakePhase) * Physics.WheelLossShake) * Math.Min(1, Speed / 15);
            steer = Math.Clamp(steer, -1, 1);
        }
        var yaw = steer * Physics.YawPerSteer(Speed) * (Spinning ? 0.25 : 1);
        var lat = Math.Abs(yaw * Speed);
        Sliding = false;
        SlideAmount = 0;
        dbg.SlideScrub = 0;
        dbg.MaxLat = maxLat;
        if (LostControl) lat = 0;
        else if (lat > maxLat && Speed > 1)
        {
            var excess = lat - maxLat;
            yaw *= maxLat / lat; // understeer: car goes wider than requested
            accel -= excess * 0.55; // scrubbing speed
            dbg.SlideScrub = excess * 0.55;
            Sliding = excess > 1.5;
            SlideAmount = excess;
            TyreWear += excess * Physics.CompoundWear(Compound) * ConsumptionRate * Speed * dt * 0.35;
            lat = maxLat;
        }

        if (InReverse)
        {
            // Backwards the steering works the other way round: wheels to the right take the nose to the left.
            yaw = Speed > 0.5 ? yaw : -steer * Physics.YawPerSteer(ReverseSpeed) * Math.Min(1, ReverseSpeed);
            var braking = Speed > 0 ? 0 : Reverse ? brake : 1;
            ReverseSpeed = braking > 0 || backwards <= 0
                ? Math.Max(0, ReverseSpeed - (0.5 + Physics.ReverseBrake * braking) * dt)
                : Speed > 0 ? 0 : MathUtil.MoveTowards(ReverseSpeed, Physics.ReverseTopSpeed * (OffTrack ? 0.6 : 1), Physics.ReverseAccel * backwards * dt);
            if (Reverse) accel -= Physics.ReverseBrake; // still rolling forwards: stop first
        }

        dbg.Lat = lat;
        dbg.Net = accel;
        if (LostControl) UpdateSpin(dt);
        else
        {
            Speed = Math.Max(0, Speed + accel * dt);
            Heading = MathUtil.WrapAngle(Heading + yaw * dt);
        }
        if (!InReverse) UpdateGrass(dt, Math.Max(throttle, brake));
        if (SpinRate != 0 && !LostControl)
        {
            // The spin turns the car, not its momentum: what is no longer along the heading becomes sliding.
            var v = Velocity;
            Heading = MathUtil.WrapAngle(Heading + SpinRate * dt);
            SetVelocity(v);
            SpinRate = MathUtil.MoveTowards(SpinRate, 0, Physics.SpinDecay * dt);
        }

        var knock = Knock.Length;
        if (knock > 0 && !LostControl)
        {
            var friction = Math.Min(Physics.MaxSlideFriction, Physics.KnockFriction + Physics.SlideFrictionGrowth * Math.Max(0, knock - Physics.BounceKnock))
                           * (OffTrack ? Physics.OffTrackSlideFactor : 1);
            Knock = knock <= friction * dt ? Vec2.Zero : Knock * (1 - friction * dt / knock);
            if (knock > 3) Sliding = true; // skid marks
        }

        Position += Velocity * dt;
        var dist = (Speed + ReverseSpeed) * dt;
        UpdateGearbox(dt);

        var locked = brake > Physics.LockUpBrake && Speed > 30 && !OffTrack;
        UpdateTyreTemperature(dt, lat / maxLat, brake, SlideAmount, locked);

        // Wear & fuel (not consumed on the cool-down lap)
        if (Finished)
        {
            if (IsPlayer) TyreWork.AddWear(dt, 0, 0, 0, 0);
            return;
        }

        var lateralLoad = lat / Physics.BaseGrip;
        var lockUp = locked ? Physics.LockUpWear : 0;
        if (IsPlayer)
        {
            var perMetre = Speed > 1 ? Physics.CompoundWear(Compound) * ConsumptionRate : 0;
            TyreWork.AddWear(dt, perMetre * (0.55 + (OffTrack ? 0.8 : 0)), perMetre * 0.9 * lateralLoad, perMetre * 0.35 * SlideAmount, perMetre * lockUp);
        }

        TyreWear = Math.Min(1, TyreWear + dist * Physics.CompoundWear(Compound) * ConsumptionRate * (0.55 + 0.9 * lateralLoad + (OffTrack ? 0.8 : 0) + lockUp));
        if (Fuel > 0)
            Fuel = Math.Max(0, Fuel - dist / Physics.FullTankRange * ConsumptionRate * (0.3 + 0.6 * throttle));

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

        var target = InReverse ? Physics.RpmFor(1, ReverseSpeed * 2) : Physics.RpmFor(Gear, Speed); // (a short gear)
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
        var onPitShortcut = false;
        if (InPitLane && track.ProjectOnPitShortcut(Position, TrackS) is { } pit)
        {
            (s, lat) = pit;
            idx = track.Wrap((int)Math.Round(s / Track.Spacing));
            onPitShortcut = true;
        }
        // Off its own part of the lap: perhaps on the asphalt of another one, which can be too close by for the search above.
        _onOtherAsphalt = false;
        if (!InPitLane && Math.Abs(lat) > track.HalfWidth + Physics.OffTrackTolerance)
        {
            var other = track.FindNearest(Position, idx, everywhere: true);
            var (otherS, otherLat) = track.Project(Position, other);
            _onOtherAsphalt = Math.Abs(otherLat) < track.HalfWidth;
            if (_onOtherAsphalt && Speed > 5 && Vec2.Dot(Forward, track.Tangents[other]) > 0.5) (idx, s, lat) = (other, otherS, otherLat);
        }

        var ds = s - TrackS;
        if (ds < -track.Length / 2) ds += track.Length;
        if (ds > track.Length / 2) ds -= track.Length;
        // Across the infield and back on the asphalt of another part of the lap, driving the right way: the car is there now,
        // and TrackLimits charges it for the time that saved.
        var tookShortcut = Math.Abs(Lateral) > track.HalfWidth + Physics.OffTrackTolerance && !InPitLane && Math.Abs(lat) < track.HalfWidth && Speed > 5 && Vec2.Dot(Forward, track.Tangents[idx]) > 0.5;
        if (Math.Abs(ds) > moved + 8 && !onPitShortcut && !tookShortcut)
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

    private Vec2 _lastTrackedPosition;

    public void PlaceAt(Track track, double s, double lateral, double progress, bool inPits = false)
    {
        Position = inPits ? track.PitPointAt(s, lateral) : track.PointAt(s, lateral);
        _lastTrackedPosition = Position;
        Heading = (inPits ? track.PitTangentAt(s) : track.TangentAt(s)).Angle;
        TrackIndex = track.Wrap((int)Math.Round(track.WrapS(s) / Track.Spacing));
        TrackS = track.WrapS(s);
        Lateral = lateral;
        Progress = progress;
        OnPitExit = false;
        _onOtherAsphalt = false;
        WheelsOnGrass = 0;
        OffTrack = false; // not updated while the car stands in its box
        Speed = 0;
        StopSliding();
    }
}
