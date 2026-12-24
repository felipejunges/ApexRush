using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ApexRush.Models;

/// <summary>Which lap the ghost drives (menu for practice / qualifying, V key while driving).</summary>
public enum GhostSource
{
    /// <summary>The player's fastest recorded lap on this track, from any session.</summary>
    AllTimes,

    /// <summary>The player's fastest lap of this session only.</summary>
    Session,

    None
}

/// <summary>The path of one lap by the player, sampled <see cref="SampleRate"/> times a second from the start of the lap.</summary>
public sealed class GhostLap
{
    public const int SampleRate = 30;

    /// <summary>Lap length when it was driven: a rebuilt track no longer matches, and the ghost is dropped.</summary>
    public double TrackLength { get; set; }

    public double Time { get; set; }
    public DateTime Date { get; set; }
    public float[] X { get; set; } = [];
    public float[] Y { get; set; } = [];
    public float[] Heading { get; set; } = [];

    /// <summary>Distance into the lap (m); negative while still behind the line on the grid.</summary>
    public float[] Distance { get; set; } = [];

    public bool IsUsable => X.Length > 1 && Y.Length == X.Length && Heading.Length == X.Length && Distance.Length == X.Length && Time > 0;

    /// <summary>Where the ghost is <paramref name="t"/> seconds into the lap.</summary>
    public (Vec2 Position, double Heading, double Distance) At(double t)
    {
        var f = Math.Clamp(t * SampleRate, 0, X.Length - 1);
        var i = Math.Min((int)f, X.Length - 2);
        var k = f - i;
        return (new Vec2(X[i] + (X[i + 1] - X[i]) * k, Y[i] + (Y[i + 1] - Y[i]) * k),
            Heading[i] + MathUtil.WrapAngle(Heading[i + 1] - Heading[i]) * k,
            Distance[i] + (Distance[i + 1] - Distance[i]) * k);
    }

    /// <summary>Seconds into the lap when the ghost first got <paramref name="distance"/> m into it.</summary>
    /// <param name="hint">Sample to search on from; keep it between calls within a lap, 0 for a new lap.</param>
    public double TimeAtDistance(double distance, ref int hint)
    {
        while (hint < Distance.Length - 1 && Distance[hint + 1] < distance) hint++;
        if (hint >= Distance.Length - 1) return Time;
        double from = Distance[hint], to = Distance[hint + 1];
        var k = to > from ? Math.Clamp((distance - from) / (to - from), 0, 1) : 0;
        return (hint + k) / SampleRate;
    }
}

/// <summary>
/// The player's fastest recorded lap per track, one file each in the user's config folder
/// (e.g. ~/.config/ApexRush/ghosts/Monaco.json).
/// </summary>
public static class GhostLaps
{
    /// <summary>Off in the headless simulation, so test runs never touch the player's ghosts.</summary>
    public static bool Enabled { get; set; } = true;

    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "ghosts");

    private static string FileFor(string track) =>
        Path.Combine(Folder, string.Concat(track.Select(c => char.IsLetterOrDigit(c) ? c : '_')) + ".json");

    /// <summary>The ghost for this track; null if there is none, or the track has changed since.</summary>
    public static GhostLap? Get(string track, double trackLength)
    {
        if (!Enabled) return null;
        var file = FileFor(track);
        try
        {
            if (!File.Exists(file)) return null;
            var ghost = JsonSerializer.Deserialize<GhostLap>(File.ReadAllText(file));
            return ghost is { IsUsable: true } && Math.Abs(ghost.TrackLength - trackLength) <= 1 ? ghost : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not read the ghost lap ({file}): {e.Message}");
            return null;
        }
    }

    public static void Save(string track, GhostLap ghost)
    {
        if (!Enabled) return;
        var file = FileFor(track);
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(ghost));
            File.Move(file + ".tmp", file, true); // never leave a half-written file behind
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save the ghost lap ({file}): {e.Message}");
        }
    }
}

/// <summary>Records the player's current lap and races it against the ghost.</summary>
public sealed class GhostRecorder
{
    private readonly string _track;
    private readonly double _trackLength;
    private readonly List<(Vec2 P, double H, double D)> _samples = new();
    private double _lapStart = double.NaN;
    private int _hint;
    private double _distance;
    private GhostLap? _allTimes;
    private GhostLap? _session;
    private GhostSource _source;

    public GhostRecorder(Track track)
    {
        _track = track.Definition.Name;
        _trackLength = track.Length;
        _allTimes = GhostLaps.Get(_track, _trackLength);
    }

    public GhostSource Source
    {
        get => _source;
        set
        {
            _source = value;
            _hint = 0; // another lap: search it from the start
            UpdateDelta();
        }
    }

    /// <summary>The lap the ghost drives; null when it is off or there is no such lap yet.</summary>
    public GhostLap? Ghost => _source switch
    {
        GhostSource.AllTimes => _allTimes,
        GhostSource.Session => _session,
        _ => null
    };

    /// <summary>A timed lap is under way: the ghost runs alongside.</summary>
    public bool Running { get; private set; }

    /// <summary>Seconds since the lap started.</summary>
    public double LapTime { get; private set; }

    /// <summary>Time lost (+) or gained (-) to the ghost at this point of the lap; NaN without a ghost.</summary>
    public double Delta { get; private set; } = double.NaN;

    /// <summary>Once per step, after the cars have moved and laps have been counted.</summary>
    public void Update(Car player, double time, bool timedLap)
    {
        Running = timedLap;
        if (!timedLap)
        {
            _samples.Clear();
            _lapStart = double.NaN;
            Delta = double.NaN;
            return;
        }

        if (_lapStart != player.LapStartTime)
        {
            _lapStart = player.LapStartTime;
            _samples.Clear();
            _hint = 0;
        }

        LapTime = time - _lapStart;
        _distance = player.Progress - player.LapsCompleted * _trackLength;
        while (_samples.Count <= LapTime * GhostLap.SampleRate) _samples.Add((player.Position, player.Heading, _distance));
        UpdateDelta();
    }

    private void UpdateDelta() =>
        Delta = Running && Ghost is { } ghost ? LapTime - ghost.TimeAtDistance(_distance, ref _hint) : double.NaN;

    /// <summary>
    /// The player completed a timed lap: the fastest of the session is kept as the session ghost, and saved if it is
    /// also the fastest recorded one. Whichever ghost is being shown.
    /// </summary>
    public void LapDone(double lapTime)
    {
        if (!GhostLaps.Enabled || _session != null && lapTime >= _session.Time) return;
        // The whole lap must have been recorded.
        if (_samples.Count < 2 || Math.Abs(_samples.Count / (double)GhostLap.SampleRate - lapTime) > 0.5) return;
        _session = new GhostLap
        {
            TrackLength = _trackLength,
            Time = lapTime,
            Date = DateTime.Now,
            X = _samples.Select(s => MathF.Round((float)s.P.X, 2)).ToArray(),
            Y = _samples.Select(s => MathF.Round((float)s.P.Y, 2)).ToArray(),
            Heading = _samples.Select(s => MathF.Round((float)s.H, 3)).ToArray(),
            Distance = _samples.Select(s => MathF.Round((float)s.D, 2)).ToArray()
        };
        if (_allTimes != null && lapTime >= _allTimes.Time) return;
        _allTimes = _session;
        GhostLaps.Save(_track, _allTimes);
    }
}
