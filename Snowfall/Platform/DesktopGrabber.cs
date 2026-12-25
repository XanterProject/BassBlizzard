using System.Runtime.InteropServices;
namespace Snowfall.Platform;

/// <summary>Copies one monitor about 3 times a second while it is freezing. Frames never leave memory.</summary>
sealed class DesktopGrabber : IDisposable
{
    readonly Rectangle _r; readonly Thread _thread; readonly ManualResetEventSlim _on = new(false); volatile bool _quit;
    byte[] _back; byte[]? _ready, _spare; readonly object _gate = new();
    public bool Failed { get; private set; }

    public DesktopGrabber(Rectangle r) { _r = r; _back = []; _thread = new Thread(Loop) { IsBackground = true, Name = "grab", Priority = ThreadPriority.BelowNormal }; _thread.Start(); }
    public void Run(bool on) { if (on) _on.Set(); else { _on.Reset(); lock (_gate) _ready = null; } }

    /// <summary>Newest frame or null. Hand it back with <see cref="Recycle"/>.</summary>
    public byte[]? Take() { lock (_gate) { var b = _ready; _ready = null; return b; } }
    public void Recycle(byte[] b) { lock (_gate) _spare = b; }

    void Loop()
    {
        while (true)
        {
            _on.Wait(); if (_quit) return;
            var bi = new Native.BITMAPINFO { size = 40, w = _r.Width, h = -_r.Height, planes = 1, bits = 32 };
            IntPtr screen = Native.GetDC(0), mem = Native.CreateCompatibleDC(screen), dib = Native.CreateDIBSection(screen, ref bi, 0, out var bits, 0, 0), old = Native.SelectObject(mem, dib);
            try
            {
                while (_on.IsSet && !_quit)
                {
                    bool ok = dib != 0 && Native.BitBlt(mem, 0, 0, _r.Width, _r.Height, screen, _r.X, _r.Y, 0x00CC0020);
                    if (ok != !Failed) { Failed = !ok; if (!ok) Log.Write("Screen capture failed, drawing plain ice"); }
                    if (ok)
                    {
                        Native.GdiFlush(); int size = _r.Width * _r.Height * 4; if (_back.Length != size) _back = new byte[size];
                        Marshal.Copy(bits, _back, 0, size);
                        lock (_gate) if (_on.IsSet) { var next = _ready ?? _spare ?? []; if (_ready == null) _spare = null; _ready = _back; _back = next; }
                    }
                    Thread.Sleep(ok ? 350 : 1000);
                }
            }
            finally { Native.SelectObject(mem, old); if (dib != 0) Native.DeleteObject(dib); Native.DeleteDC(mem); Native.ReleaseDC(0, screen); }
        }
    }
    public void Dispose() { _quit = true; _on.Set(); _thread.Join(1500); }
}
