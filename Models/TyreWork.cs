namespace ApexRush.Models;

/// <summary>
/// What heats (°C/s) and wears (share of the tyre per metre) the tyres at the moment, by cause. Smoothed, so the numbers can be
/// read while driving; a short slide still shows.
/// </summary>
public sealed class TyreWork
{
    private const double SmoothTime = 0.3;

    public double RollingHeat { get; private set; }
    public double CornerHeat { get; private set; }
    public double BrakeHeat { get; private set; }

    /// <summary>Steering for more than the grip allows.</summary>
    public double SlideHeat { get; private set; }

    public double LockHeat { get; private set; }

    /// <summary>All causes and the cooling together.</summary>
    public double Heat { get; private set; }

    /// <summary>What the air and the water take away (0 or less).</summary>
    public double Cooling => Heat - RollingHeat - CornerHeat - BrakeHeat - SlideHeat - LockHeat;

    /// <summary>Distance, and the grass when off the track.</summary>
    public double RollingWear { get; private set; }

    public double CornerWear { get; private set; }
    public double SlideWear { get; private set; }
    public double LockWear { get; private set; }
    public double Wear => RollingWear + CornerWear + SlideWear + LockWear;

    public void AddHeat(double dt, double rolling, double corner, double brake, double slide, double locked, double total)
    {
        RollingHeat = Smooth(RollingHeat, rolling, dt);
        CornerHeat = Smooth(CornerHeat, corner, dt);
        BrakeHeat = Smooth(BrakeHeat, brake, dt);
        SlideHeat = Smooth(SlideHeat, slide, dt);
        LockHeat = Smooth(LockHeat, locked, dt);
        Heat = Smooth(Heat, total, dt);
    }

    public void AddWear(double dt, double rolling, double corner, double slide, double locked)
    {
        RollingWear = Smooth(RollingWear, rolling, dt);
        CornerWear = Smooth(CornerWear, corner, dt);
        SlideWear = Smooth(SlideWear, slide, dt);
        LockWear = Smooth(LockWear, locked, dt);
    }

    private static double Smooth(double value, double now, double dt) => value + (now - value) * System.Math.Min(1, dt / SmoothTime);
}
