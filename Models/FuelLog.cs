using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ApexRush.Models;

/// <summary>The player's fuel use on one track: the last clean laps (tank fraction per lap), newest last.</summary>
public sealed class FuelLogEntry
{
    /// <summary>Lap length when the laps were measured: a rebuilt track no longer matches, and its data is dropped.</summary>
    public double TrackLength { get; set; }

    public List<double> Laps { get; set; } = new();
}

/// <summary>
/// The player's fuel consumption per track, saved in the user's config folder (e.g. ~/.config/ApexRush/fuel-usage.json)
/// after every clean lap. Only the last <see cref="MaxLaps"/> clean laps are kept; their average drives the
/// "~laps of fuel" on the dash and the fuel needed to finish.
/// </summary>
public static class FuelLog
{
    public const int MaxLaps = 10;

    /// <summary>Off in the headless simulation, so test runs never touch the player's data.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Raised with the track name when a lap is added.</summary>
    public static event Action<string>? Changed;

    private static Dictionary<string, FuelLogEntry>? _entries;

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "fuel-usage.json");

    private static Dictionary<string, FuelLogEntry> Entries => _entries ??= Load();

    /// <summary>
    /// The saved clean laps for this track (empty if none, or if the track has changed since), at the session's consumption
    /// rate. On disk they are always at the full rate (4x), so laps from any setting can be used together.
    /// </summary>
    public static IReadOnlyList<double> Get(string track, double trackLength, double consumptionRate)
    {
        if (!Enabled || !Entries.TryGetValue(track, out var e) || Math.Abs(e.TrackLength - trackLength) > 1) return [];
        return e.Laps.TakeLast(MaxLaps).Select(used => used * consumptionRate).ToList();
    }

    /// <summary>Adds a clean lap's consumption, driven at the given consumption rate, and saves.</summary>
    public static void Add(string track, double trackLength, double used, double consumptionRate)
    {
        if (!Enabled || used <= 0) return;
        if (!Entries.TryGetValue(track, out var e) || Math.Abs(e.TrackLength - trackLength) > 1)
            Entries[track] = e = new FuelLogEntry { TrackLength = trackLength };
        e.Laps.Add(used / consumptionRate);
        if (e.Laps.Count > MaxLaps) e.Laps.RemoveRange(0, e.Laps.Count - MaxLaps);
        Save();
        Changed?.Invoke(track);
    }

    private static Dictionary<string, FuelLogEntry> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, FuelLogEntry>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not read fuel usage ({FilePath}): {e.Message}");
        }

        return new();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Entries, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true); // never leave a half-written file behind
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save fuel usage ({FilePath}): {e.Message}");
        }
    }
}
