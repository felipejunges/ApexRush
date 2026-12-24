using System;
using System.IO;
using System.Text.Json;

namespace ApexRush.Models;

/// <summary>How much the race engineer talks. Each level includes the ones before it.</summary>
public enum RadioLevel
{
    Off,

    /// <summary>Only what the driver must know: when to box, safety car, serious damage, blue flags, the last lap.</summary>
    Necessary,

    /// <summary>Also gaps, places won and lost, rivals, tyres and the fuel plan.</summary>
    Normal,

    /// <summary>Also every lap time, the fuel used on each lap and what the cars nearby are doing.</summary>
    Everything
}

/// <summary>Team radio options (menu, B key), saved in the user's config folder (e.g. ~/.config/ApexRush/radio.json).</summary>
public static class RadioSettings
{
    private sealed class Data
    {
        public RadioLevel Level { get; set; } = RadioLevel.Normal;
        public bool Voice { get; set; } = true;
    }

    private static Data? _data;

    private static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "radio.json");

    private static Data Current => _data ??= Load();

    public static event Action? Changed;

    public static RadioLevel Level
    {
        get => Current.Level;
        set
        {
            if (Current.Level == value) return;
            Current.Level = value;
            Save();
        }
    }

    /// <summary>Messages are spoken, not only shown.</summary>
    public static bool Voice
    {
        get => Current.Voice;
        set
        {
            if (Current.Voice == value) return;
            Current.Voice = value;
            Save();
        }
    }

    public static string Name(RadioLevel level) => level switch
    {
        RadioLevel.Off => "off",
        RadioLevel.Necessary => "only necessary",
        RadioLevel.Normal => "normal",
        _ => "everything"
    };

    private static Data Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) is { } d && Enum.IsDefined(d.Level)) return d;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not read the radio settings ({FilePath}): {e.Message}");
        }

        return new Data();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save the radio settings ({FilePath}): {e.Message}");
        }

        Changed?.Invoke();
    }
}
