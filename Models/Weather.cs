using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexRush.Models;

/// <summary>Track conditions chosen in the menu.</summary>
public enum TrackConditions
{
    /// <summary>
    /// The start and the list of changes are drawn by lot, so that it rains <see cref="RaceSettings.RainChance"/> percent of the
    /// time on average: 0 is sunny all the time, 100 rain all the time. Only the forecast tells what is coming.
    /// </summary>
    RainChance,

    /// <summary>The start and the list of changes are set in the menu.</summary>
    Custom,

    /// <summary>Starts sunny; the driver makes the weather better or worse with 9 and 0.</summary>
    GodMode
}

/// <summary>The weather, from best to worst.</summary>
public enum WeatherStage
{
    Sunny,
    Cloudy,
    LightRain,
    Rain,
    Thunderstorm
}

/// <summary>From this minute of the session on, this weather.</summary>
public sealed record WeatherChange(double Minute, WeatherStage Stage);

/// <summary>
/// The weather, and how wet it makes the asphalt. Every session has a starting weather and a list of
/// changes (<see cref="Plan"/>). The weather changes at once; the track follows progressively, towards the wetness that belongs to the stage. The wet takes grip from every tyre
/// (<see cref="Physics.WetGripFactor"/>) and changes how warm it gets (<see cref="Car.TyreTemp"/>).
/// </summary>
public sealed class Weather
{
    /// <summary>
    /// What a stage does to the track: the wetness it settles at, the time to get a dry track soaked (0 to 1) and the time
    /// to get a soaked one dry (1 to 0), in seconds. The sun dries the track faster than clouds do; under rain it only
    /// drains slowly to the level of that rain.
    /// </summary>
    private static (double Wetness, double SoakTime, double DryTime) Effect(WeatherStage stage) => stage switch
    {
        WeatherStage.Sunny => (0, 240, 480),
        WeatherStage.Cloudy => (0, 240, 720),
        WeatherStage.LightRain => (0.6, 600, 960),
        WeatherStage.Rain => (0.9, 240, 960),
        _ => (1, 120, 960)
    };

    private readonly TrackConditions _conditions;
    private int _next; // the first change in the plan still to come
    private double _time;

    /// <param name="sessionTime">Expected length of the session (s): random changes are spread over it.</param>
    public Weather(RaceSettings settings, double sessionTime, Random rnd)
    {
        _conditions = settings.Conditions;
        Stage = _conditions switch
        {
            TrackConditions.RainChance => RandomStart(settings.RainChance / 100.0, rnd),
            TrackConditions.Custom => settings.StartWeather,
            _ => WeatherStage.Sunny
        };
        Plan = _conditions switch
        {
            TrackConditions.RainChance => RandomPlan(Stage, settings.RainChance / 100.0, sessionTime, rnd),
            TrackConditions.Custom => settings.WeatherChanges.OrderBy(c => c.Minute).ToList(),
            _ => []
        };
        Wetness = TargetWetness; // the track has had time to settle before the start
    }

    /// <summary>The changes of this session, in order of time.</summary>
    public IReadOnlyList<WeatherChange> Plan { get; }

    public WeatherStage Stage { get; private set; }

    public bool Raining => Stage >= WeatherStage.LightRain;

    /// <summary>Water on the asphalt: 0 dry, 1 soaked.</summary>
    public double Wetness { get; private set; }

    /// <summary>The wetness the track settles at if the weather stays like this.</summary>
    public double TargetWetness => Effect(Stage).Wetness;

    /// <summary>Time until the track has settled at <see cref="TargetWetness"/> (s).</summary>
    public double TimeToSettle => Math.Abs(TargetWetness - Wetness) * FullChangeTime;

    /// <summary>The driver may change the weather (9 / 0).</summary>
    public bool CanChange => _conditions == TrackConditions.GodMode;

    public static string StageName(WeatherStage stage) => stage switch
    {
        WeatherStage.Sunny => "SUNNY",
        WeatherStage.Cloudy => "CLOUDY",
        WeatherStage.LightRain => "LIGHT RAIN",
        WeatherStage.Rain => "RAIN",
        _ => "THUNDERSTORM"
    };

    /// <summary>God mode: one stage better (-1) or worse (+1).</summary>
    public void Change(int step)
    {
        if (CanChange) Stage = Step(step);
    }

    /// <summary>The forecast shows this many changes.</summary>
    public const int ForecastCount = 3;

    /// <summary>Minutes between the entries that fill up the forecast when fewer changes are left; also how early the radio announces a change.</summary>
    public const int ForecastStep = 5;

    /// <summary>In God mode the driver makes the weather: there is nothing to forecast.</summary>
    public bool HasForecast => !CanChange;

    /// <summary>The weather so many seconds from now, by the plan of the session (it always comes true).</summary>
    public WeatherStage Forecast(double seconds)
    {
        var stage = Stage;
        for (var i = _next; i < Plan.Count && Plan[i].Minute * 60 <= _time + seconds; i++) stage = Plan[i].Stage;
        return stage;
    }

    /// <summary>
    /// The next <see cref="ForecastCount"/> changes: the weather and the seconds until it comes. When fewer are left, the
    /// last weather is repeated, each time <see cref="ForecastStep"/> minutes later (IsChange false).
    /// </summary>
    public List<(WeatherStage Stage, double In, bool IsChange)> NextStages()
    {
        var list = new List<(WeatherStage Stage, double In, bool IsChange)>(ForecastCount);
        var (stage, at) = (Stage, 0.0);
        for (var i = _next; i < Plan.Count && list.Count < ForecastCount; i++)
        {
            if (i + 1 < Plan.Count && Plan[i + 1].Minute <= Plan[i].Minute) continue; // replaced in the same minute
            if (Plan[i].Stage == stage) continue; // the menu allows a "change" to the same weather
            (stage, at) = (Plan[i].Stage, Math.Max(0, Plan[i].Minute * 60 - _time));
            list.Add((stage, at, true));
        }

        while (list.Count < ForecastCount) list.Add((stage, at += ForecastStep * 60, false));
        return list;
    }

    /// <summary>Seconds until the next change in the plan (infinite: none).</summary>
    public double NextChangeIn => _next < Plan.Count ? Math.Max(0, Plan[_next].Minute * 60 - _time) : double.PositiveInfinity;

    /// <summary>The wetness after so many seconds, with the changes of the weather until then.</summary>
    public double WetnessIn(double seconds)
    {
        var (wetness, stage, now) = (Wetness, Stage, _time);
        for (var i = _next; i < Plan.Count && Plan[i].Minute * 60 <= _time + seconds; i++)
        {
            var at = Math.Max(now, Plan[i].Minute * 60);
            wetness = Settle(wetness, stage, at - now);
            (stage, now) = (Plan[i].Stage, at);
        }

        return Settle(wetness, stage, _time + seconds - now);
    }

    /// <summary>The wetness after this weather has worked on the track for so many seconds.</summary>
    private static double Settle(double wetness, WeatherStage stage, double seconds)
    {
        var (target, soak, dry) = Effect(stage);
        return MathUtil.MoveTowards(wetness, target, seconds / (target > wetness ? soak : dry));
    }

    public void Update(double time, double dt)
    {
        _time = time;
        while (_next < Plan.Count && time >= Plan[_next].Minute * 60) Stage = Plan[_next++].Stage;
        Wetness = Settle(Wetness, Stage, dt);
    }

    private double FullChangeTime => TargetWetness > Wetness ? Effect(Stage).SoakTime : Effect(Stage).DryTime;

    private WeatherStage Step(int step) => Step(Stage, step);

    private static WeatherStage Step(WeatherStage stage, int step) =>
        (WeatherStage)Math.Clamp((int)stage + step, (int)WeatherStage.Sunny, (int)WeatherStage.Thunderstorm);

    /// <summary>How much of the time each stage gets when it rains this share of the time (they add up to 1).</summary>
    private static double[] Shares(double rain) => [(1 - rain) * 0.58, (1 - rain) * 0.42, rain * 0.42, rain * 0.40, rain * 0.18];

    private static WeatherStage RandomStart(double rain, Random rnd)
    {
        if (rain <= 0) return WeatherStage.Sunny;
        var r = rnd.NextDouble();
        var shares = Shares(rain);
        var stage = WeatherStage.Sunny;
        while (stage < WeatherStage.Thunderstorm && r >= shares[(int)stage]) r -= shares[(int)stage++];
        return stage;
    }

    /// <summary>
    /// One stage better or worse each time: a single stage often makes little difference. A step to a stage that should get
    /// less of the time is only taken that much of the times, which keeps the <see cref="Shares"/> right during the whole session.
    /// The list goes on well past the expected end, as practice and slow races last longer.
    /// </summary>
    private static List<WeatherChange> RandomPlan(WeatherStage stage, double rain, double sessionTime, Random rnd)
    {
        var plan = new List<WeatherChange>();
        if (rain <= 0) return plan;
        var shares = Shares(rain);
        var time = 0.0;
        while (true)
        {
            time += Math.Max(60, sessionTime * (0.04 + 0.16 * rnd.NextDouble()));
            if (time > Math.Max(3 * sessionTime, 3 * 3600)) return plan;
            var next = Step(stage, rnd.Next(2) == 0 ? -1 : 1);
            if (next == stage || rnd.NextDouble() * shares[(int)stage] >= shares[(int)next]) continue;
            stage = next;
            plan.Add(new WeatherChange(time / 60, stage));
        }
    }
}
