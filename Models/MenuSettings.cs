using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ApexRush.Models;

/// <summary>
/// The options chosen in the race menu, saved in the user's config folder (e.g. ~/.config/ApexRush/menu.json) when a
/// session starts and selected again the next time. The radio and sound options are saved on their own.
/// </summary>
public sealed record MenuSettings
{
    public string Track { get; init; } = "";
    public string? PlayerName { get; init; } = RaceSettings.DefaultPlayerName;
    public SessionType Session { get; init; } = SessionType.Race;
    public StartPosition StartPosition { get; init; } = StartPosition.Middle;
    public Difficulty Difficulty { get; init; } = Difficulty.Medium;
    public int Opponents { get; init; } = 7;
    public RaceMode Mode { get; init; } = RaceMode.Laps;
    public int Laps { get; init; } = 5;
    public int Minutes { get; init; } = 5;
    public int Consumption { get; init; } = RaceSettings.FullConsumption;
    public TrackConditions Conditions { get; init; } = TrackConditions.RainChance;
    public int RainChance { get; init; }
    public WeatherStage StartWeather { get; init; }
    public IReadOnlyList<WeatherChange>? WeatherChanges { get; init; } = [];
    public TyreCompound StartCompound { get; init; } = TyreCompound.Soft;

    /// <summary>Percent of the tank.</summary>
    public double StartFuel { get; init; } = 100;
    public bool BothDryTyres { get; init; }
    public bool ManualGearbox { get; init; }
    public VscSensitivity Vsc { get; init; } = VscSensitivity.Normal;
    public bool BrakingGuide { get; init; } = true;
    public GhostSource Ghost { get; init; } = GhostSource.AllTimes;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "menu.json");

    /// <summary>The saved options, or the defaults when there are none (or they cannot be read).</summary>
    public static MenuSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath)) is JsonObject file)
            {
                // Saved before the rain percentage replaced these three options.
                int? rain = file["Conditions"]?.ToString() switch { "Dry" => 0, "Wet" => 100, "Random" => 40, _ => null };
                if (rain != null) (file["Conditions"], file["RainChance"]) = (nameof(TrackConditions.RainChance), rain.Value);
                if (file.Deserialize<MenuSettings>(Json) is { } saved) return saved;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not read the menu options ({FilePath}): {e.Message}");
        }

        return new MenuSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true); // never leave a half-written file behind
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save the menu options ({FilePath}): {e.Message}");
        }
    }
}
