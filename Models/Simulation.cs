using System;
using System.Linq;

namespace ApexRush.Models;

/// <summary>Headless AI-only races, used to tune the physics (run with --sim).</summary>
public static class Simulation
{
    public static void Run()
    {
        foreach (var def in TrackLibrary.All)
        {
            Console.WriteLine($"== {def.Name}  {def.Build().Length:0} m, corners {def.Build().CornerCount}");
            foreach (var diff in Enum.GetValues<Difficulty>())
            {
                var race = new Race(new RaceSettings { Track = def, Difficulty = diff, Opponents = 7, Laps = 6 });
                race.Player.Ai = new AiDriver(diff, 42);
                var offTrackFrames = 0;
                var frames = 0;
                var overtakes = 0;
                var drsOpens = 0;
                var drsWasOpen = race.Cars.ToDictionary(c => c, _ => false);
                double kersDeploy = 0, kersBatt = 0;
                var samples = 0;
                var order = race.Standings.ToList();
                while (!race.Cars.All(c => c.Finished) && race.Time < 1500)
                {
                    race.Update(Race.FixedStep);
                    frames++;
                    offTrackFrames += race.Cars.Count(c => c.OffTrack);
                    foreach (var c in race.Cars)
                    {
                        if (c.DrsOpen && !drsWasOpen[c]) drsOpens++;
                        drsWasOpen[c] = c.DrsOpen;
                        if (race.State == RaceState.Running && !c.Finished) { samples++; kersBatt += c.KersBattery; if (c.KersDeploying) kersDeploy++; }
                    }
                    if (race.State == RaceState.Running && frames % 30 == 0)
                    {
                        var now = race.Standings.ToList();
                        for (var i = 0; i < now.Count; i++)
                            if (order.IndexOf(now[i]) > i) overtakes += order.IndexOf(now[i]) - i;
                        order = now;
                    }
                }

                var best = race.Cars.Where(c => !double.IsNaN(c.BestLap)).Min(c => c.BestLap);
                var winner = race.Standings[0];
                Console.WriteLine(
                    $"  {diff,-6} best {MathUtil.FormatTime(best)}  winner {MathUtil.FormatTime(winner.FinishTime)}  " +
                    $"offtrack {100.0 * offTrackFrames / Math.Max(1, frames * race.Cars.Count):0.0}%  " +
                    $"drs {drsOpens,3}  kers use {kersDeploy / Math.Max(1, samples) * 100:0}% batt {kersBatt / Math.Max(1, samples) * 100:0}%  passes {overtakes,3}  spread {race.Standings[^1].FinishTime - winner.FinishTime:0.0}s  " +
                    $"pits {race.Cars.Sum(c => c.PitStops)}  vsc {race.VscCount} red {race.RedFlagCount} tow {race.TowCount}  wear {race.Cars.Average(c => c.TyreWear):0.00} fuel {race.Cars.Min(c => c.Fuel):0.00}");
            }
        }
    }
}
