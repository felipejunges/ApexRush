using System;

namespace ApexRush.Models;

public enum CornerWarning
{
    None,

    /// <summary>A corner ahead needs braking soon (within about a second).</summary>
    Approaching,

    /// <summary>Too fast: the car can no longer slow down in time without braking now.</summary>
    Brake
}

public readonly record struct CornerAdvice(CornerWarning Level, double CornerS, double BrakeS, double TargetSpeed, double Distance);

/// <summary>
/// Looks ahead along the track and tells whether the car can still slow down to the speed of the
/// upcoming corner, using the car's real grip (so worn tyres make the warning appear earlier).
/// </summary>
public static class CornerAdvisor
{
    /// <summary>Fraction of the grip limit assumed safe (a little margin for imperfect lines).</summary>
    public const double GripMargin = 0.93;

    /// <summary>How many seconds before the braking point the "approaching" warning shows.</summary>
    public const double WarningSeconds = 1.6;

    /// <summary>Reaction time allowance: "brake" shows this long before the last possible braking moment.</summary>
    public const double ReactionSeconds = 0.3;

    /// <summary>How far past the braking-critical point to search for the slowest point (apex) of the same corner.</summary>
    private const double ApexSearch = 70;

    public static CornerAdvice Compute(Car car, Track track)
    {
        var v = car.Speed;
        if (v < 8 || car.InPitLane) return default;

        var maxLat = car.MaxLateral(car.OffTrack) * GripMargin;
        // Timed for a normal stop (Down/S); strong braking (X) leaves some margin for braking later.
        var decel = Physics.BrakeDecel * Physics.NormalBrake * Math.Clamp(car.Grip, 0.55, 1.1) * (car.OffTrack ? 0.6 : 1) * 0.95;
        var lookAhead = v * v / (2 * decel) + v * WarningSeconds + 20;
        var steps = (int)(lookAhead / Track.Spacing);

        var bestMargin = double.MaxValue;
        var bestK = -1;
        var bestNeeded = 0.0;
        for (var k = 1; k <= steps; k++)
        {
            var r = track.DrivingRadiusAtIndex(car.TrackIndex + k);
            var vc = Math.Sqrt(maxLat * r);
            if (vc >= v) continue;
            var dist = k * Track.Spacing;
            var needed = (v * v - vc * vc) / (2 * decel);
            var margin = dist - needed;
            if (margin < bestMargin)
            {
                bestMargin = margin;
                bestK = k;
                bestNeeded = needed;
            }
        }

        if (bestK < 0) return default;
        var level = bestMargin < v * ReactionSeconds ? CornerWarning.Brake
            : bestMargin < v * WarningSeconds ? CornerWarning.Approaching
            : CornerWarning.None;
        if (level == CornerWarning.None) return default;

        // Report the apex (slowest point) of the corner, not just where braking becomes critical.
        var apexK = bestK;
        var apexV = double.MaxValue;
        for (var k = bestK; k <= bestK + (int)(ApexSearch / Track.Spacing); k++)
        {
            var vc = Math.Sqrt(maxLat * track.DrivingRadiusAtIndex(car.TrackIndex + k));
            if (vc < apexV)
            {
                apexV = vc;
                apexK = k;
            }
        }

        // Already at (or barely above) corner speed: a lift is enough, no need to nag mid-corner.
        var excess = v - apexV;
        if (excess < 1.5) return default;
        if (level == CornerWarning.Brake && excess < 4) level = CornerWarning.Approaching;

        var brakeS = car.TrackS + bestK * Track.Spacing - bestNeeded;
        return new CornerAdvice(level, car.TrackS + apexK * Track.Spacing, brakeS, apexV, apexK * Track.Spacing);
    }
}
