using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
namespace Snowfall.Platform;

/// <summary>Listens to what the default output plays and reports loudness and bass. Nothing is stored.</summary>
sealed class AudioListener : IDisposable
{
    readonly Action<float, float, float> _push; readonly Thread _thread; readonly ManualResetEventSlim _quit = new(false); float _lp1, _lp2; volatile Core.BassPitch? _pitch;
    public float BassHertz => _pitch?.Hertz ?? 0;
    public AudioListener(Action<float, float, float> push) { _push = push; _thread = new Thread(Loop) { IsBackground = true, Name = "audio" }; _thread.Start(); }

    void Loop()
    {
        WasapiLoopbackCapture? cap = null; string? id = null; bool dead = false; string lastError = "";
        using var devices = new MMDeviceEnumerator();
        do
        {
            try
            {
                string? now = devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID : null;
                if (now == id && !dead) continue;
                Stop(ref cap); id = now; dead = false; if (id == null) { Log.Write("No audio output"); continue; }
                var dev = devices.GetDevice(id); cap = new WasapiLoopbackCapture(dev); var f = cap.WaveFormat; _lp1 = _lp2 = 0; _pitch = new(f.SampleRate);
                cap.DataAvailable += (_, e) => Measure(e.Buffer, e.BytesRecorded, f);
                cap.RecordingStopped += (_, _) => dead = true;
                cap.StartRecording(); Log.Write($"Listening to {dev.FriendlyName}, {f.SampleRate} Hz x{f.Channels}"); lastError = "";
            }
            catch (Exception e) { dead = true; if (e.Message != lastError) Log.Write("Audio: " + (lastError = e.Message)); }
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
