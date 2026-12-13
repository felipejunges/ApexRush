using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ApexRush.Models;

/// <summary>The player's fastest lap on a track, as stored on disk.</summary>
public sealed record LapRecord(double Time, DateTime Date, string Session, string Compound, string Gearbox);

/// <summary>
/// The player's fastest lap per track, saved in the user's config folder (e.g. ~/.config/ApexRush/lap-records.json)
/// right when it is set, so it survives quitting mid-race.
/// </summary>
public static class LapRecords
{
    /// <summary>Off in the headless simulation, so test runs never touch the player's records.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Raised with the track name when a record changes.</summary>
    public static event Action<string>? Changed;

    private static Dictionary<string, LapRecord>? _records;

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "lap-records.json");

    private static Dictionary<string, LapRecord> Records => _records ??= Load();

    public static LapRecord? Get(string track) => Records.GetValueOrDefault(track);

    /// <summary>Short text for the menu: "Record 1:02.345" or "No record yet".</summary>
    public static string Text(string track) => Get(track) is { } r ? $"Record {MathUtil.FormatTime(r.Time)}" : "No record yet";

    /// <summary>Stores the lap if it beats the record. Returns the previous record time (NaN if none) when it does, null otherwise.</summary>
    public static double? Submit(string track, double time, SessionType session, TyreCompound compound, bool manual)
    {
        if (!Enabled || double.IsNaN(time) || time <= 0) return null;
        time = Math.Round(time, 3); // lap timing is to the millisecond: an equal lap is not a new record
        var old = Get(track);
        if (old != null && time >= Math.Round(old.Time, 3)) return null;
        Records[track] = new LapRecord(time, DateTime.Now, session.ToString(), compound.ToString(), manual ? "Manual" : "Auto");
        Save();
        Changed?.Invoke(track);
        return old?.Time ?? double.NaN;
    }

    private static Dictionary<string, LapRecord> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, LapRecord>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not read lap records ({FilePath}): {e.Message}");
        }

        return new();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Records, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true); // never leave a half-written file behind
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save lap records ({FilePath}): {e.Message}");
        }
    }
}
