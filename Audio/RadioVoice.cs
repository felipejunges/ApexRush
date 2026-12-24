using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ApexRush.Audio;

/// <summary>
/// The race engineer's voice: offline text to speech with a speech library already on the system (Flite, otherwise
/// eSpeak NG), then made to sound like a team radio. Without either library the radio is text only.
/// </summary>
public static unsafe partial class RadioVoice
{
    public sealed record Clip(short[] Samples, int Rate)
    {
        public double Seconds => (double)Samples.Length / Rate;
    }

    private delegate Clip? Engine(string text);

    private static readonly object Lock = new(); // the speech libraries are not thread safe
    private static readonly Lazy<Engine?> Speech = new(() => TryFlite() ?? TryEspeak());

    /// <summary>A speech library was found.</summary>
    public static bool Available
    {
        get { lock (Lock) return Speech.Value != null; }
    }

    /// <summary>Speaks <paramref name="text"/> into a clip, in the background; null when there is no voice.</summary>
    public static Task<Clip?> Synthesize(string text) => Task.Run(() =>
    {
        try
        {
            lock (Lock) return Speech.Value?.Invoke(Spoken(text)) is { Samples.Length: > 0 } raw ? RadioEffect(raw) : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Radio voice failed: {e.Message}");
            return null;
        }
    });

    /// <summary>Writes out what a voice would misread: positions, units, percentages, lap times.</summary>
    public static string Spoken(string text)
    {
        text = DecimalComma().Replace(text, "$1.$2");
        text = LapTime().Replace(text, m => (m.Groups[1].Value == "0" ? "" : m.Groups[1].Value + " ") + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture));
        text = Position().Replace(text, "P $1");
        text = Seconds().Replace(text, "$1 seconds");
        return text.Replace("%", " percent").Replace("km/h", "kilometers per hour").Replace("You'd", "You would").Replace("you'd", "you would");
    }

    [GeneratedRegex(@"(\d),(\d)")] private static partial Regex DecimalComma();
    [GeneratedRegex(@"\b(\d+):(\d\d\.\d+)")] private static partial Regex LapTime();
    [GeneratedRegex(@"\bP(\d+)")] private static partial Regex Position();
    [GeneratedRegex(@"(\d) s\b")] private static partial Regex Seconds();

    // ------------------------------------------------------------------ Flite

    [StructLayout(LayoutKind.Sequential)]
    private struct FliteWave
    {
        public IntPtr Type;
        public int SampleRate, SampleCount, Channels;
        public short* Samples;
    }

    private static bool Load(out IntPtr lib, params string[] names)
    {
        foreach (var name in names)
            if (NativeLibrary.TryLoad(name, out lib)) return true;
        lib = IntPtr.Zero;
        return false;
    }

    private static Engine? TryFlite()
    {
        try
        {
            if (!Load(out var flite, "libflite.so.1", "flite") || !Load(out var voiceLib, "libflite_cmu_us_rms.so.1", "flite_cmu_us_rms")) return null;
            var init = (delegate* unmanaged<int>)NativeLibrary.GetExport(flite, "flite_init");
            var speak = (delegate* unmanaged<byte*, IntPtr, FliteWave*>)NativeLibrary.GetExport(flite, "flite_text_to_wave");
            var free = (delegate* unmanaged<FliteWave*, void>)NativeLibrary.GetExport(flite, "delete_wave");
            var register = (delegate* unmanaged<byte*, IntPtr>)NativeLibrary.GetExport(voiceLib, "register_cmu_us_rms");
            init();
            var voice = register(null);
            if (voice == IntPtr.Zero) return null;
            return text =>
            {
                var utf8 = Marshal.StringToCoTaskMemUTF8(text);
                try
                {
                    var wave = speak((byte*)utf8, voice);
                    if (wave == null) return null;
                    var clip = wave->Channels == 1 ? new Clip(new Span<short>(wave->Samples, wave->SampleCount).ToArray(), wave->SampleRate) : null;
                    free(wave);
                    return clip;
                }
                finally
                {
                    Marshal.FreeCoTaskMem(utf8);
                }
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Flite not usable: {e.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------ eSpeak NG

    private static readonly List<short> EspeakSamples = new();

    [UnmanagedCallersOnly]
    private static int EspeakCallback(short* wav, int count, IntPtr events)
    {
        if (wav != null) EspeakSamples.AddRange(new ReadOnlySpan<short>(wav, count));
        return 0;
    }

    private static Engine? TryEspeak()
    {
        try
        {
            if (!Load(out var lib, "libespeak-ng.so.1", "espeak-ng", "libespeak-ng")) return null;
            const int synchronous = 2, utf8Text = 1, endPause = 0x1000, rateParameter = 1;
            var init = (delegate* unmanaged<int, int, byte*, int, int>)NativeLibrary.GetExport(lib, "espeak_Initialize");
            var setCallback = (delegate* unmanaged<delegate* unmanaged<short*, int, IntPtr, int>, void>)NativeLibrary.GetExport(lib, "espeak_SetSynthCallback");
            var setVoice = (delegate* unmanaged<byte*, int>)NativeLibrary.GetExport(lib, "espeak_SetVoiceByName");
            var setParameter = (delegate* unmanaged<int, int, int, int>)NativeLibrary.GetExport(lib, "espeak_SetParameter");
            var synth = (delegate* unmanaged<byte*, nuint, uint, int, uint, uint, uint*, void*, int>)NativeLibrary.GetExport(lib, "espeak_Synth");
            var rate = init(synchronous, 0, null, 0);
            if (rate <= 0) return null;
            setCallback(&EspeakCallback);
            fixed (byte* name = "en-gb\0"u8) setVoice(name);
            setParameter(rateParameter, 165, 0);
            return text =>
            {
                EspeakSamples.Clear();
                var utf8 = Marshal.StringToCoTaskMemUTF8(text);
                var length = 0;
                while (((byte*)utf8)[length] != 0) length++;
                synth((byte*)utf8, (nuint)(length + 1), 0, 0, 0, utf8Text | endPause, null, null);
                Marshal.FreeCoTaskMem(utf8);
                return new Clip(EspeakSamples.ToArray(), rate);
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"eSpeak NG not usable: {e.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------ radio sound

    /// <summary>Narrow band, a little distortion and hiss, with a click of static when the channel opens and closes.</summary>
    private static Clip RadioEffect(Clip raw)
    {
        var rate = raw.Rate;
        int lead = rate / 10, tail = rate * 14 / 100;
        var x = new double[lead + raw.Samples.Length + tail];
        for (var i = 0; i < raw.Samples.Length; i++) x[lead + i] = raw.Samples[i] / 32768.0;
        for (var pass = 0; pass < 2; pass++)
        {
            Filter(x, rate, 380, highPass: true);
            Filter(x, rate, 3300, highPass: false);
        }

        var peak = 1e-6;
        foreach (var v in x) peak = Math.Max(peak, Math.Abs(v));
        var rnd = new Random(7);
        var pcm = new short[x.Length];
        for (var i = 0; i < x.Length; i++)
        {
            var open = i < lead ? 1 - (double)i / lead : i > x.Length - tail ? 1 - (double)(x.Length - i) / tail : 0;
            var edge = Math.Min(1, Math.Min(i, x.Length - 1 - i) / (rate * 0.004)); // no clicks at the very ends
            var noise = (rnd.NextDouble() * 2 - 1) * (0.012 + 0.16 * open);
            pcm[i] = (short)(Math.Clamp((Math.Tanh(x[i] / peak * 3.8) * 0.9 + noise) * edge, -1, 1) * 32000);
        }

        return new Clip(pcm, rate);
    }

    /// <summary>Second-order Butterworth filter, in place.</summary>
    private static void Filter(double[] x, int rate, double cutoff, bool highPass)
    {
        var w = 2 * Math.PI * cutoff / rate;
        var (cos, alpha) = (Math.Cos(w), Math.Sin(w) / Math.Sqrt(2));
        var a0 = 1 + alpha;
        var b1 = highPass ? -(1 + cos) / a0 : (1 - cos) / a0;
        var b0 = Math.Abs(b1) / 2;
        var (a1, a2) = (-2 * cos / a0, (1 - alpha) / a0);
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var y = b0 * x[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, x[i], y1, y);
            x[i] = y;
        }
    }
}
