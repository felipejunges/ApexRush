using System;

namespace ApexRush.Models;

/// <summary>Track conditions chosen in the menu.</summary>
public enum TrackConditions
{
    Dry,
    Wet,

    /// <summary>Starts dry or wet, and changes at moments nobody knows.</summary>
    Random,

    /// <summary>The menu sets how it starts and how often it changes.</summary>
    Custom,

    /// <summary>Starts dry; the driver starts and stops the rain with N.</summary>
    GodMode
}

/// <summary>
/// Rain, and how wet it makes the asphalt. The rain starts and stops at once; the track follows progressively. The wet
/// takes grip from every tyre (<see cref="Physics.WetGripFactor"/>) and changes how warm it gets (<see cref="Car.TyreTemp"/>).
/// </summary>
public sealed class Weather
{
    /// <summary>Time the rain needs to soak a dry track, and a soaked track to dry (s).</summary>
    public const double SoakTime = 60, DryTime = 480;

    private readonly TrackConditions _conditions;
    private readonly Random _rnd;
    private readonly double _every; // custom: seconds between changes (0 = never)
    private readonly double _sessionTime;
    private double _nextChange = double.PositiveInfinity;

    /// <param name="sessionTime">Expected length of the session (s): random changes are spread over it.</param>
    public Weather(RaceSettings settings, double sessionTime, Random rnd)
    {
        _conditions = settings.Conditions;
        _rnd = rnd;
        _sessionTime = sessionTime;
        _every = settings.WeatherChangeMinutes * 60;
        Raining = _conditions switch
        {
            TrackConditions.Wet => true,
            TrackConditions.Random => rnd.NextDouble() < 0.4,
            TrackConditions.Custom => settings.StartsWet,
            _ => false
        };
        Wetness = Raining ? 1 : 0;
        PlanChange(0);
    }

    public bool Raining { get; private set; }

    /// <summary>Water on the asphalt: 0 dry, 1 soaked.</summary>
    public double Wetness { get; private set; }

    /// <summary>The driver may change the weather (N).</summary>
    public bool CanToggle => _conditions == TrackConditions.GodMode;

    public void Toggle()
    {
        if (CanToggle) Raining = !Raining;
    }

    public void Update(double time, double dt)
    {
        if (time >= _nextChange)
        {
            Raining = !Raining;
            PlanChange(time);
        }

        Wetness = MathUtil.MoveTowards(Wetness, Raining ? 1 : 0, dt / (Raining ? SoakTime : DryTime));
    }

    private void PlanChange(double time)
    {
        _nextChange = _conditions switch
        {
            // About three sessions in four see at least one change.
            TrackConditions.Random => time + Math.Max(60, _sessionTime * (0.2 + 1.05 * _rnd.NextDouble())),
            TrackConditions.Custom when _every > 0 => time + _every,
            _ => double.PositiveInfinity
        };
    }
}
