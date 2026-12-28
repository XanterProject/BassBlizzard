using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
namespace Snowfall.Platform;

/// <summary>Listens to what the chosen or the default output plays and reports loudness and bass. Nothing is stored.</summary>
sealed class AudioListener : IDisposable
{
    readonly Action<float, float, float> _push; readonly Func<string> _wanted; readonly Thread _thread; readonly ManualResetEventSlim _quit = new(false); float _lp1, _lp2; volatile Core.BassPitch? _pitch;
    /// <summary>While WatchAll is on: does any output play right now?</summary>
    public bool AnySound => _any; public bool WatchAll { set => _watch = value; } volatile bool _any, _watch;
    /// <summary>The chosen output if another program holds it exclusively; the default one is heard meanwhile.</summary>
    public string? Device => _device; volatile string? _device;
    /// <summary>True while our own sounds play: then only the sounds of other programs count.</summary>
    public Func<bool> OwnSound = () => false;
    public string? Busy => _busy; volatile string? _busy;
    public float BassHertz => _pitch?.Hertz ?? 0;
    /// <param name="wanted">Id of the output to listen to, empty for the Windows default. Asked again all the time.</param>
    public AudioListener(Action<float, float, float> push, Func<string>? wanted = null) { _push = push; _wanted = wanted ?? (() => ""); _thread = new Thread(Loop) { IsBackground = true, Name = "audio" }; _thread.Start(); }

    /// <summary>The outputs that work right now.</summary>
    public static List<(string Id, string Name)> Outputs()
    {
        var res = new List<(string, string)>();
        try { using var devices = new MMDeviceEnumerator(); foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) using (d) res.Add((d.ID, d.FriendlyName)); }
        catch (Exception e) { Log.Write("Audio outputs: " + e.Message); }
        return res;
    }

    /// <summary>The chosen output while it is there, otherwise the default one.</summary>
    internal static string? Choose(string wanted, string? standard, Func<string, bool> works) => wanted != "" && works(wanted) ? wanted : standard;
    /// <summary>Tries a device without touching the one we listen to now.</summary>
    static bool Opens(MMDeviceEnumerator devices, string id)
    {
        WasapiLoopbackCapture? c = null; try { c = new WasapiLoopbackCapture(devices.GetDevice(id)); c.StartRecording(); return true; } catch (Exception) { return false; } finally { Stop(ref c); }
    }
    static bool Sounding(MMDeviceEnumerator devices, bool own)
    {
        if (own)
        {
            uint me = (uint)Environment.ProcessId;
            try
            {
                foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    using (d) { var all = d.AudioSessionManager.Sessions; for (int i = 0; i < all.Count; i++) { using var s = all[i]; if (s.GetProcessID != me && s.AudioMeterInformation.MasterPeakValue > 0.002f) return true; } }
            }
            catch (Exception) { } // a device or a program left in the middle of the list
            return false;
        }
        try { foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) using (d) if (d.AudioMeterInformation.MasterPeakValue > 0.002f) return true; }
        catch (Exception) { } // a device left in the middle of the list
        return false;
    }
    /// <summary>Does our own sound go to the output we listen to? Windows lets the user send every program elsewhere, so look instead of guessing. Null if it does not play at all.</summary>
    static bool? OursIsOn(MMDeviceEnumerator devices, string id)
    {
        bool? res = null; uint me = (uint)Environment.ProcessId;
        try
        {
            foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (d) { var all = d.AudioSessionManager.Sessions; for (int i = 0; i < all.Count; i++) { using var s = all[i]; if (s.GetProcessID == me && s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive && s.AudioMeterInformation.MasterPeakValue > 0) { if (d.ID == id) return true; res = false; } } }
        }
        catch (Exception) { } // a device or a program left in the middle of the list
        return res;
    }
    /// <summary>False once our own sound is known to go to another output than the one we listen to.</summary>
    public bool HearsUs => _hearsUs; volatile bool _hearsUs = true;
    static bool Works(MMDeviceEnumerator devices, string id) { try { using var d = devices.GetDevice(id); return d.State == DeviceState.Active; } catch (Exception) { return false; } } // unplugged for good

    void Loop()
    {
        WasapiLoopbackCapture? cap = null; string? id = null; bool dead = false; string lastError = ""; long retry = 0;
        using var devices = new MMDeviceEnumerator();
        do
        {
            _hearsUs = !OwnSound() || id == null || (OursIsOn(devices, id) ?? _hearsUs);
            _any = _watch && Sounding(devices, OwnSound()); string wanted = _wanted();
            if (_busy != null && wanted != _busy) _busy = null;
            if (_busy != null && Environment.TickCount64 >= retry) { if (Opens(devices, _busy)) _busy = null; else retry = Environment.TickCount64 + 15000; }
            try
            {
                string? now = devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID : null;
                now = Choose(wanted, now, x => x != _busy && Works(devices, x)); if (now == id && !dead) continue;
                Stop(ref cap); id = _device = now; dead = false; if (id == null) { Log.Write("No audio output"); continue; }
                var dev = devices.GetDevice(id); cap = new WasapiLoopbackCapture(dev); var f = cap.WaveFormat; _lp1 = _lp2 = 0; _pitch = new(f.SampleRate);
                cap.DataAvailable += (_, e) => Measure(e.Buffer, e.BytesRecorded, f);
                cap.RecordingStopped += (_, _) => dead = true;
                cap.StartRecording(); Log.Write($"Listening to {dev.FriendlyName}, {f.SampleRate} Hz x{f.Channels}"); lastError = "";
            }
            catch (Exception e) { dead = true; if (id != null && id == wanted) { _busy = id; retry = Environment.TickCount64 + 15000; } if (e.Message != lastError) Log.Write("Audio: " + (lastError = e.Message)); }
        } while (!_quit.Wait(1500));
        Stop(ref cap);
    }
    static void Stop(ref WasapiLoopbackCapture? c) { try { c?.StopRecording(); c?.Dispose(); } catch (Exception e) { Log.Write("Audio stop: " + e.Message); } c = null; }

    void Measure(byte[] data, int bytes, WaveFormat f)
    {
        int ch = f.Channels, step = f.BlockAlign, block = f.SampleRate / 50; if (bytes < step) return;
        float k = 1 - MathF.Exp(-MathF.Tau * 150 / f.SampleRate); double sum = 0, low = 0; int n = 0;
        for (int o = 0; o + step <= bytes; o += step)
        {
            float s = 0;
            for (int c = 0; c < ch; c++) s += f.BitsPerSample == 32 ? MemoryMarshal.Read<float>(data.AsSpan(o + c * 4)) : f.BitsPerSample == 16 ? MemoryMarshal.Read<short>(data.AsSpan(o + c * 2)) / 32768f : 0;
            s /= ch; if (!float.IsFinite(s)) s = 0;
            _lp1 += (s - _lp1) * k; _lp2 += (_lp1 - _lp2) * k; sum += s * s; low += _lp2 * _lp2; _pitch?.Feed(_lp2);
            if (++n == block) { _push((float)Math.Sqrt(sum / n), (float)Math.Sqrt(low / n), n / (float)f.SampleRate); sum = low = 0; n = 0; }
        }
        if (n > 0) _push((float)Math.Sqrt(sum / n), (float)Math.Sqrt(low / n), n / (float)f.SampleRate);
    }
    public void Dispose() { _quit.Set(); _thread.Join(2000); }
}
