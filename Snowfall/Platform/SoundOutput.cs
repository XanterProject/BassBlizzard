using System.Reflection;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Snowfall.Core;
namespace Snowfall.Platform;

/// <summary>Plays the mixer on the Windows default output, and only while there is something to hear: an open stream keeps the PC awake.</summary>
sealed class SoundOutput : IDisposable
{
    sealed class Source(SoundOutput o) : IWaveProvider
    {
        float[] _buf = []; public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundMixer.Rate, 2);
        public int Read(byte[] buffer, int offset, int count)
        {
            int n = count / 8 * 2; if (_buf.Length < n) _buf = new float[n]; var part = _buf.AsSpan(0, n); o.Mixer.Render(part); o.Own.Played(part, Now); Buffer.BlockCopy(_buf, 0, buffer, offset, n * 4); return n * 4;
        }
    }
    public readonly SoundMixer Mixer = new(Load); public readonly OwnVoice Own = new(); readonly Thread _thread; readonly AutoResetEvent _wake = new(false); volatile bool _quit; volatile string? _device;
    /// <summary>Where it plays now, or null.</summary>
    public string? Device => _device;
    public static double Now => Environment.TickCount64 / 1000.0;
    readonly string? _fixed;
    /// <param name="device">Only for tests: play here instead of the Windows default.</param>
    public SoundOutput(string? device = null) { _fixed = device; _thread = new Thread(Loop) { IsBackground = true, Name = "sound" }; _thread.Start(); }
    public void Wake() { if (_device == null) _wake.Set(); }

    internal static SoundMixer.Clip Load(string name) { using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("sound." + name) ?? throw new FileNotFoundException(name); return SoundMixer.Parse(s); }

    void Loop()
    {
        WasapiOut? play = null; bool dead = false; long quietSince = 0; string last = ""; using var devices = new MMDeviceEnumerator();
        while (!_quit)
        {
            try
            {
                long now = Environment.TickCount64; if (!Mixer.Silent) quietSince = now;
                string? id = now - quietSince < 5000 && quietSince > 0 ? _fixed ?? (devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID : null) : null;
                if (id != _device || dead)
                {
                    Close(ref play); _device = null; dead = false;
                    if (id != null) { play = new WasapiOut(devices.GetDevice(id), AudioClientShareMode.Shared, true, 60); play.PlaybackStopped += (_, e) => { dead = true; if (e.Exception != null) Log.Write("Sound stopped: " + e.Exception.Message); }; play.Init(new Source(this)); play.Play(); _device = id; Log.Write("Sound on"); last = ""; }
                }
            }
            catch (Exception e) { Close(ref play); _device = null; if (e.Message != last) Log.Write("Sound: " + (last = e.Message)); _wake.WaitOne(5000); continue; }
            _wake.WaitOne(_device == null ? 400 : 1000);
        }
        Close(ref play);
    }
    static void Close(ref WasapiOut? p) { try { p?.Dispose(); } catch (Exception e) { Log.Write("Sound close: " + e.Message); } p = null; }
    public void Dispose() { _quit = true; _wake.Set(); _thread.Join(2000); }
}
