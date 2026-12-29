using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ApexRush.Models;
using Silk.NET.OpenAL;

namespace ApexRush.Audio;

/// <summary>
/// Car sounds through OpenAL: every sample is synthesised at start-up (no sound files).
/// The player's car is heard in the middle; the nearest other cars are placed in the world around the
/// camera (left/right panning, fading with distance, a bit of Doppler as they go by).
/// If no audio device is available the game simply runs silent.
/// </summary>
public sealed unsafe class CarAudio : IDisposable
{
    /// <summary>
    /// Car sounds off: the "Car sounds" box in the menu or the M key while driving. The radio voice has its own switch.
    /// Remembered between runs in the user's config folder (e.g. ~/.config/ApexRush/sound-off).
    /// </summary>
    public static bool Muted
    {
        get => _muted ??= File.Exists(MutedFlagPath);
        set
        {
            if (_muted == value) return;
            _muted = value;
            try
            {
                if (value)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(MutedFlagPath)!);
                    File.WriteAllText(MutedFlagPath, "");
                }
                else File.Delete(MutedFlagPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Could not save the sound setting ({MutedFlagPath}): {e.Message}");
            }
            MutedChanged?.Invoke();
        }
    }

    public static event Action? MutedChanged;

    private static bool? _muted;
    private static readonly string MutedFlagPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "ApexRush", "sound-off");

    private const int Rate = 44100;
    private const int OtherCarSlots = 8;
    private const double HearingRange = 260; // m: other cars further away are not played
    private const float ListenerHeight = 14; // m above the track: nearby cars are not panned hard left/right
    private const float MasterGain = 0.7f;

    private readonly AL _al;
    private readonly ALContext _alc;
    private readonly Device* _device;
    private readonly Context* _context;

    private readonly uint _engineOnBuf, _engineOffBuf, _screechBuf, _rumbleBuf, _thudBuf;
    private readonly Voice _player;
    private readonly List<Voice> _others = new();
    private readonly uint[] _thuds = new uint[4];
    private int _nextThud;
    private Race? _race;
    private readonly List<(Vec2 Pos, double Impact, bool Player)> _pendingThuds = new();

    // Team radio: the engineer's voice, on top of the quieter engines.
    private readonly uint _radio;
    private uint _radioBuf;
    private System.Threading.Tasks.Task<RadioVoice.Clip?>? _nextClip;
    private bool _radioPaused;
    private double _duck = 1;
    private const double RadioDuck = 0.32;

    private CarAudio(AL al, ALContext alc, Device* device, Context* context)
    {
        _al = al;
        _alc = alc;
        _device = device;
        _context = context;

        _engineOnBuf = Buffer(Synth.Engine(true));
        _engineOffBuf = Buffer(Synth.Engine(false));
        _screechBuf = Buffer(Synth.Screech());
        _rumbleBuf = Buffer(Synth.Rumble());
        _thudBuf = Buffer(Synth.Thud());

        _al.DistanceModel(DistanceModel.InverseDistanceClamped);
        _al.DopplerFactor(0.45f);
        _player = new Voice(this, relative: true);
        for (var i = 0; i < OtherCarSlots; i++) _others.Add(new Voice(this, relative: false));
        for (var i = 0; i < _thuds.Length; i++)
        {
            _thuds[i] = _al.GenSource();
            _al.SetSourceProperty(_thuds[i], SourceInteger.Buffer, (int)_thudBuf);
            _al.SetSourceProperty(_thuds[i], SourceFloat.ReferenceDistance, 12f);
            _al.SetSourceProperty(_thuds[i], SourceFloat.MaxDistance, 300f);
        }

        _radio = _al.GenSource();
        _al.SetSourceProperty(_radio, SourceBoolean.SourceRelative, true);
        _al.SetSourceProperty(_radio, SourceFloat.Gain, 1f);

        var orientation = stackalloc float[] { 0, 0, 1, 0, -1, 0 }; // looking down at the track, screen up = -y
        _al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
    }

    /// <summary>Opens the default audio device, or returns null (no device, no OpenAL library...).</summary>
    public static CarAudio? TryCreate()
    {
        try
        {
            var alc = ALContext.GetApi(true);
            var al = AL.GetApi(true);
            var device = alc.OpenDevice("");
            if (device == null) return null;
            var context = alc.CreateContext(device, null);
            if (context == null)
            {
                alc.CloseDevice(device);
                return null;
            }

            alc.MakeContextCurrent(context);
            return new CarAudio(al, alc, device, context);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Sound disabled: {e.Message}");
            return null;
        }
    }

    public Race? Race
    {
        get => _race;
        set
        {
            if (_race == value) return;
            if (_race != null)
            {
                _race.ContactStarted -= OnContact;
                _race.Radio.Said -= OnRadio;
            }
            StopRadio();
            _race = value;
            if (_race != null)
            {
                _race.ContactStarted += OnContact;
                _race.Radio.Said += OnRadio;
            }
            _player.Release();
            foreach (var v in _others) v.Release();
        }
    }

    private void OnContact(Car a, Car b, double impact) =>
        _pendingThuds.Add(((a.Position + b.Position) * 0.5, impact, a.IsPlayer || b.IsPlayer));

    private void OnRadio(string text)
    {
        if (!RadioSettings.Voice) return;
        _nextClip = RadioVoice.Synthesize(text); // a newer message replaces one that is not ready yet
    }

    private void StopRadio()
    {
        _nextClip = null;
        _radioPaused = false;
        _al.SourceStop(_radio);
        _al.SetSourceProperty(_radio, SourceInteger.Buffer, 0);
        if (_radioBuf != 0) _al.DeleteBuffer(_radioBuf);
        _radioBuf = 0;
    }

    /// <summary>Plays the message once the voice is ready (it cuts off an older one), and waits while the race is paused.</summary>
    private void UpdateRadio(bool paused, double dt)
    {
        if (!RadioSettings.Voice || RadioSettings.Level == RadioLevel.Off)
        {
            if (_nextClip != null || _radioBuf != 0) StopRadio();
        }
        else if (paused != _radioPaused)
        {
            _radioPaused = paused;
            if (paused) _al.SourcePause(_radio);
            else if (State() == SourceState.Paused) _al.SourcePlay(_radio);
        }

        if (!paused && _nextClip is { IsCompleted: true } ready)
        {
            StopRadio();
            if (ready.Result is { } clip)
            {
                _radioBuf = _al.GenBuffer();
                _al.BufferData(_radioBuf, BufferFormat.Mono16, clip.Samples, clip.Rate);
                _al.SetSourceProperty(_radio, SourceInteger.Buffer, (int)_radioBuf);
                _al.SourcePlay(_radio);
                _race?.Radio.Speaking(clip.Seconds);
            }
        }

        _duck = MathUtil.MoveTowards(_duck, _radioBuf != 0 && State() == SourceState.Playing ? RadioDuck : 1, dt * 4);

        SourceState State()
        {
            _al.GetSourceProperty(_radio, GetSourceInteger.SourceState, out var state);
            return (SourceState)state;
        }
    }

    /// <summary>Called once per frame after the race update.</summary>
    public void Update(Vec2 camera, double dt)
    {
        var race = _race;
        var silent = race == null || Muted || race.Paused || race.Skipping;
        _al.SetListenerProperty(ListenerFloat.Gain, race == null ? 0f : MasterGain);
        if (race == null) return;
        dt = Math.Clamp(dt, 0, 0.1);

        UpdateRadio(race.Paused, dt);
        var player = race.Player;
        _al.SetListenerProperty(ListenerVector3.Position, (float)camera.X, (float)camera.Y, -ListenerHeight);
        _al.SetListenerProperty(ListenerVector3.Velocity, (float)player.Velocity.X, (float)player.Velocity.Y, 0f);

        if (silent)
        {
            // Only the cars go quiet: the radio may still be talking.
            _player.Release();
            foreach (var v in _others) v.Release();
            _pendingThuds.Clear();
            return;
        }

        _player.Drive(player, dt, _duck);

        // The nearest other cars on track get the voices; the rest are too far away to matter.
        var wanted = race.Cars
            .Where(c => c != player && !(c.Pit == PitPhase.Garage))
            .Select(c => (Car: c, Dist: (c.Position - camera).Length))
            .Where(x => x.Dist < HearingRange)
            .OrderBy(x => x.Dist)
            .Take(OtherCarSlots)
            .Select(x => x.Car)
            .ToHashSet();
        foreach (var v in _others)
            if (v.Car != null && !wanted.Contains(v.Car))
                v.FadeOut();
        foreach (var car in wanted)
        {
            if (_others.Any(v => v.Car == car)) continue;
            var free = _others.FirstOrDefault(v => v.Car == null) ?? _others.Where(v => v.Fading).OrderBy(v => v.Level).FirstOrDefault();
            free?.Assign(car);
        }

        foreach (var v in _others) v.Drive(v.Car, dt, 0.8 * _duck);

        foreach (var (pos, impact, isPlayer) in _pendingThuds)
        {
            var src = _thuds[_nextThud++ % _thuds.Length];
            var gain = (float)Math.Clamp(0.25 + impact / 12, 0.25, 1.0);
            _al.SetSourceProperty(src, SourceBoolean.SourceRelative, isPlayer);
            if (isPlayer) _al.SetSourceProperty(src, SourceVector3.Position, 0f, 0f, 0f);
            else _al.SetSourceProperty(src, SourceVector3.Position, (float)pos.X, (float)pos.Y, 0f);
            _al.SetSourceProperty(src, SourceFloat.Gain, gain);
            _al.SetSourceProperty(src, SourceFloat.Pitch, (float)(0.8 + Random.Shared.NextDouble() * 0.4));
            _al.SourceStop(src);
            _al.SourcePlay(src);
        }

        _pendingThuds.Clear();
    }

    private uint Buffer(short[] samples)
    {
        var buf = _al.GenBuffer();
        _al.BufferData(buf, BufferFormat.Mono16, samples, Rate);
        return buf;
    }

    public void Dispose()
    {
        Race = null;
        _al.DeleteSource(_radio);
        _player.Dispose();
        foreach (var v in _others) v.Dispose();
        foreach (var s in _thuds)
        {
            _al.SourceStop(s);
            _al.DeleteSource(s);
        }

        foreach (var b in new[] { _engineOnBuf, _engineOffBuf, _screechBuf, _rumbleBuf, _thudBuf }) _al.DeleteBuffer(b);
        _alc.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
        _al.Dispose();
        _alc.Dispose();
    }

    /// <summary>The looping sounds of one car: engine on/off throttle (cross-faded), tyre squeal, off-track rumble.</summary>
    private sealed class Voice : IDisposable
    {
        private readonly CarAudio _a;
        private readonly bool _relative;
        private readonly uint _on, _off, _screech, _rumble;
        private double _throttle, _screechLevel, _rumbleLevel, _shiftDip;
        private int _lastGear;

        public Car? Car { get; private set; }
        public bool Fading { get; private set; }
        public double Level { get; private set; }

        public Voice(CarAudio a, bool relative)
        {
            _a = a;
            _relative = relative;
            _on = Source(a._engineOnBuf);
            _off = Source(a._engineOffBuf);
            _screech = Source(a._screechBuf);
            _rumble = Source(a._rumbleBuf);
        }

        private uint Source(uint buffer)
        {
            var al = _a._al;
            var s = al.GenSource();
            al.SetSourceProperty(s, SourceInteger.Buffer, (int)buffer);
            al.SetSourceProperty(s, SourceBoolean.Looping, true);
            al.SetSourceProperty(s, SourceBoolean.SourceRelative, _relative);
            al.SetSourceProperty(s, SourceFloat.Gain, 0f);
            al.SetSourceProperty(s, SourceFloat.ReferenceDistance, 15f);
            al.SetSourceProperty(s, SourceFloat.MaxDistance, (float)HearingRange);
            al.SetSourceProperty(s, SourceFloat.RolloffFactor, 1.2f);
            // Start each loop at a random point so cars don't sound identical.
            al.SetSourceProperty(s, SourceFloat.SecOffset, (float)Random.Shared.NextDouble() * 0.5f);
            return s;
        }

        private IEnumerable<uint> Sources => new[] { _on, _off, _screech, _rumble };

        public void Assign(Car car)
        {
            Car = car;
            Fading = false;
            Level = 0;
            _lastGear = car.Gear;
            foreach (var s in Sources)
            {
                _a._al.SetSourceProperty(s, SourceFloat.Gain, 0f);
                _a._al.SourcePlay(s);
            }
        }

        public void FadeOut() => Fading = true;

        public void Release()
        {
            Car = null;
            Fading = false;
            Level = 0;
            foreach (var s in Sources) _a._al.SourceStop(s);
        }

        public void Drive(Car? car, double dt, double volume)
        {
            if (car == null) return;
            if (Car != car) Assign(car);
            var al = _a._al;

            // Fade in when a car comes into earshot, out when it leaves (no clicks).
            Level = MathUtil.MoveTowards(Level, Fading ? 0 : 1, dt * 4);
            if (Fading && Level <= 0)
            {
                Release();
                return;
            }

            var inGarage = car.Pit == PitPhase.Garage;
            var running = car.Fuel > 0 && !(inGarage && car.Speed < 0.5 && !car.IsPlayer);

            // Engine: pitch follows the revs, the throttle cross-fades the harsh "on" note and the soft "off" note.
            _throttle = MathUtil.MoveTowards(_throttle, Math.Clamp(car.Throttle, 0, 1), dt * 8);
            if (car.Gear != _lastGear)
            {
                if (car.Gear > _lastGear) _shiftDip = 1; // upshift: a short cut in the sound
                _lastGear = car.Gear;
            }

            _shiftDip = Math.Max(0, _shiftDip - dt / 0.08);
            var pitch = (float)Math.Clamp(car.Rpm / Physics.IdleRpm, 0.5, 3.2);
            var revs = (car.Rpm - Physics.IdleRpm) / (Physics.MaxRpm - Physics.IdleRpm);
            var engine = running ? (0.45 + 0.35 * revs) * (1 - 0.6 * _shiftDip) : 0;
            var on = engine * (0.25 + 0.75 * _throttle);
            var off = engine * 0.55 * (1 - _throttle);

            // Tyres: squeal when sliding or locking the brakes; rumble on the grass.
            var squeal = !car.OnGrass && car.Velocity.Length > 8 && (car.Sliding || car.Brake > Physics.LockUpBrake && car.Speed > 30);
            _screechLevel = MathUtil.MoveTowards(_screechLevel, squeal ? 1 : 0, dt * (squeal ? 10 : 5));
            var rumble = car.Speed > 3 ? Math.Min(1, car.Speed / 40) * (car.OnGrass ? 1 : car.WheelsOnGrass / 4.0) : 0; // louder with every wheel
            _rumbleLevel = MathUtil.MoveTowards(_rumbleLevel, rumble, dt * 6);

            var g = Level * volume;
            al.SetSourceProperty(_on, SourceFloat.Gain, (float)(g * on));
            al.SetSourceProperty(_off, SourceFloat.Gain, (float)(g * off));
            al.SetSourceProperty(_on, SourceFloat.Pitch, pitch);
            al.SetSourceProperty(_off, SourceFloat.Pitch, pitch);
            al.SetSourceProperty(_screech, SourceFloat.Gain, (float)(g * 0.45 * _screechLevel));
            al.SetSourceProperty(_screech, SourceFloat.Pitch, (float)(0.9 + Math.Min(car.Speed, 80) / 400));
            al.SetSourceProperty(_rumble, SourceFloat.Gain, (float)(g * 0.6 * _rumbleLevel));
            al.SetSourceProperty(_rumble, SourceFloat.Pitch, (float)(0.7 + Math.Min(car.Speed, 80) / 160));

            if (_relative) return;
            foreach (var s in Sources)
            {
                al.SetSourceProperty(s, SourceVector3.Position, (float)car.Position.X, (float)car.Position.Y, 0f);
                al.SetSourceProperty(s, SourceVector3.Velocity, (float)car.Velocity.X, (float)car.Velocity.Y, 0f);
            }
        }

        public void Dispose()
        {
            foreach (var s in Sources)
            {
                _a._al.SourceStop(s);
                _a._al.DeleteSource(s);
            }
        }
    }

    /// <summary>Sound synthesis. Every loop holds a whole number of cycles so it repeats without a click.</summary>
    private static class Synth
    {
        // One crank revolution = 600 samples (73.5 Hz at idle); a V10 fires 5 times per revolution (367 Hz).
        private const int Rev = 600;

        public static short[] Engine(bool onThrottle)
        {
            var rnd = new Random(onThrottle ? 11 : 12);
            const int revs = 48;
            var n = Rev * revs;
            var x = new double[n];
            // Harmonic recipe: strong firing orders (5, 10, 15...), weaker half orders for roughness.
            var amps = new double[61];
            var phases = new double[61];
            for (var k = 1; k <= 60; k++)
            {
                var firing = k % 5 == 0;
                var a = firing ? 1.0 / Math.Pow(k / 5.0, onThrottle ? 0.75 : 1.5) : 0.12 / Math.Pow(k, onThrottle ? 0.45 : 0.9);
                amps[k] = a;
                phases[k] = rnd.NextDouble() * Math.PI * 2;
            }

            // Each revolution slightly louder or quieter than the last: the "grain" of a real engine.
            var revGain = Enumerable.Range(0, revs).Select(_ => 0.85 + rnd.NextDouble() * 0.3).ToArray();
            for (var i = 0; i < n; i++)
            {
                var t = (double)i / Rev; // revolutions
                var s = 0.0;
                for (var k = 1; k <= 60; k++)
                    if (amps[k] > 0.004)
                        s += amps[k] * Math.Sin(2 * Math.PI * k * t + phases[k]);
                var r = (int)t;
                var frac = t - r;
                var g = revGain[r] * (1 - frac) + revGain[(r + 1) % revs] * frac;
                x[i] = s * g;
            }

            // Drive it into soft clipping: the on-throttle note is raspier.
            var drive = onThrottle ? 1.8 : 0.9;
            Normalize(x);
            for (var i = 0; i < n; i++) x[i] = Math.Tanh(x[i] * drive);
            return ToPcm(x, onThrottle ? 0.8 : 0.6);
        }

        /// <summary>Tyre squeal: noise through a resonance around 1.3 kHz with a slow wobble.</summary>
        public static short[] Screech()
        {
            var rnd = new Random(21);
            var n = Rate * 2;
            var x = new double[n];
            double y1 = 0, y2 = 0;
            for (var i = 0; i < n; i++)
            {
                var wobble = Math.Sin(2 * Math.PI * 3 * i / n * 2) * 0.12; // whole cycles in the loop
                var f = 1300 * (1 + wobble);
                var r = 0.995;
                var c = 2 * r * Math.Cos(2 * Math.PI * f / Rate);
                var y = (rnd.NextDouble() * 2 - 1) * 0.05 + c * y1 - r * r * y2;
                y2 = y1;
                y1 = y;
                x[i] = y;
            }

            Normalize(x);
            return ToPcm(Crossfade(x, 2000), 0.6);
        }

        /// <summary>Grass and gravel: low, bumpy brown noise.</summary>
        public static short[] Rumble()
        {
            var rnd = new Random(31);
            var n = Rate;
            var x = new double[n];
            double b = 0, b2 = 0;
            for (var i = 0; i < n; i++)
            {
                b = b * 0.985 + (rnd.NextDouble() * 2 - 1) * 0.15;
                b2 = b2 * 0.9 + b * 0.1; // second low-pass: a dull rumble, not hiss
                var bumps = 0.6 + 0.4 * Math.Abs(Math.Sin(2 * Math.PI * 18 * i / n));
                x[i] = b2 * bumps;
            }

            Normalize(x);
            return ToPcm(Crossfade(x, 2000), 0.7);
        }

        /// <summary>Contact: a low thump with a crunchy burst of noise on top.</summary>
        public static short[] Thud()
        {
            var rnd = new Random(41);
            var n = Rate * 35 / 100;
            var x = new double[n];
            double b = 0;
            for (var i = 0; i < n; i++)
            {
                var t = (double)i / Rate;
                b = b * 0.7 + (rnd.NextDouble() * 2 - 1) * 0.3;
                x[i] = Math.Sin(2 * Math.PI * (70 - 30 * t) * t) * Math.Exp(-t * 12) + b * 1.5 * Math.Exp(-t * 30);
            }

            Normalize(x);
            return ToPcm(x, 0.9);
        }

        private static void Normalize(double[] x)
        {
            var peak = x.Max(Math.Abs);
            if (peak <= 0) return;
            for (var i = 0; i < x.Length; i++) x[i] /= peak;
        }

        /// <summary>Blends the end of a noise loop into its start and drops the end, so the seam can't be heard.</summary>
        private static double[] Crossfade(double[] x, int len)
        {
            var n = x.Length - len;
            var y = new double[n];
            Array.Copy(x, y, n);
            for (var i = 0; i < len; i++)
            {
                var w = (double)i / len;
                y[i] = x[i] * w + x[n + i] * (1 - w);
            }

            return y;
        }

        private static short[] ToPcm(double[] x, double level)
        {
            var pcm = new short[x.Length];
            for (var i = 0; i < x.Length; i++) pcm[i] = (short)Math.Clamp(x[i] * level * short.MaxValue, short.MinValue, short.MaxValue);
            return pcm;
        }
    }
}
