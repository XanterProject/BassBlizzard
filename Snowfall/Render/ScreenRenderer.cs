using System.Diagnostics;
using Snowfall.Core;
using Snowfall.Platform;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
namespace Snowfall.Render;

/// <summary>One monitor: overlay window, its own GPU device and its own vsynced thread.</summary>
sealed class ScreenRenderer : IDisposable
{
    readonly World _world; readonly RectangleF _view; readonly Rectangle _bounds; readonly IntPtr _hwnd; readonly Thread _thread;
    readonly DesktopGrabber _grab; volatile bool _quit, _paused; long _lastFrame = Environment.TickCount64; int _frames;
    public OverlayWindow Window { get; }
    public RectangleF View => _view;
    public long LastFrame => Interlocked.Read(ref _lastFrame);
    public int Frames => Volatile.Read(ref _frames);
    public double PaintMs, PresentMs; // recent worst, for SNOWFALL_STATS
    public bool Paused { set => _paused = value; }

    public ScreenRenderer(Rectangle bounds, World world)
    {
        _world = world; _view = _bounds = bounds; Window = new OverlayWindow(bounds); Window.Show(); Window.KeepOnTop(); _hwnd = Window.Handle; _grab = new DesktopGrabber(bounds);
        _thread = new Thread(Guarded) { IsBackground = true, Name = "render " + bounds.X, Priority = ThreadPriority.AboveNormal }; _thread.Start();
    }

    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    void Guarded()
    {
        while (!_quit)
            try { Run(); }
            catch (Exception e) { Log.Write($"Renderer {_bounds.X}: {e.Message}"); if (!_quit) Thread.Sleep(1000); } // driver reset, sleep, GPU switch
    }

    /// <summary>UI thread: capture only while this screen has ice on it.</summary>
    public void UpdateCapture(in Frame f)
    {
        bool want = f.Level > 0 && !f.Film, ok = Window.Exclude(want);
        _grab.Run(want && ok && f.Crack <= 0); // a capture costs a hitch, so none during a film or while the ice is cracking
    }

    void Run()
    {
        using var dev = Gpu.Create(out var ctx); using var _ = ctx; using var dxgi = dev.QueryInterface<IDXGIDevice1>(); dxgi.MaximumFrameLatency = 1;
        using var adapter = dxgi.GetAdapter(); using var factory = adapter.GetParent<IDXGIFactory2>();
        using var chain = factory.CreateSwapChainForComposition(dev, new SwapChainDescription1
        {
            Width = (uint)_bounds.Width, Height = (uint)_bounds.Height, Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0), BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2, Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Premultiplied
        });
        DComp.DCompositionCreateDevice(dxgi, out IDCompositionDevice? dc).CheckError(); using var comp = dc!;
        comp.CreateTargetForHwnd(_hwnd, true, out var tgt).CheckError(); using var target = tgt; using var visual = comp.CreateVisual();
        visual.SetContent(chain).CheckError(); target.SetRoot(visual).CheckError(); comp.Commit().CheckError();
        using var back = chain.GetBuffer<ID3D11Texture2D>(0); using var rtv = dev.CreateRenderTargetView(back);
        using var painter = new Painter(dev, ctx, _bounds.Width, _bounds.Height, _bounds.Location);
        Log.Write($"Monitor {_bounds} on {adapter.Description.Description}");

        bool blank = false, desk = false;
        while (!_quit)
        {
            Interlocked.Exchange(ref _lastFrame, Environment.TickCount64);
            if (!_paused) _world.AdvanceTo(Now);
            var state = _world.Read([], _view);
            if (_paused || state.Empty)
            {
                if (!blank) { ctx.ClearRenderTargetView(rtv, new Color4(0, 0, 0, 0)); chain.Present(1, PresentFlags.None).CheckError(); blank = true; }
                if (desk) { painter.SetDesktop(null); desk = false; }
                Thread.Sleep(30); continue;
            }
            blank = false;
            if (state.Film && desk) { painter.SetDesktop(null); desk = false; } // an old picture under the frost would stand still
            if (_grab.Take() is { } shot && !state.Film) { painter.SetDesktop(shot); _grab.Recycle(shot); desk = true; }
            if (_world.NeedsCovers) WindowScout.Follow(_world, Now); // right before drawing: the cut must fit moving windows
            long t0 = Stopwatch.GetTimestamp(); painter.Paint(_world, _view, rtv); long t1 = Stopwatch.GetTimestamp();
            var hr = chain.Present(1, PresentFlags.None); hr.CheckError(); PaintMs = Math.Max(PaintMs * 0.98, (t1 - t0) * 1000.0 / Stopwatch.Frequency); PresentMs = Math.Max(PresentMs * 0.98, (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency);
            Interlocked.Increment(ref _frames);
            if (hr.Code != 0) Thread.Sleep(30); // occluded: monitor is off
        }
    }

    public void Dispose() { _quit = true; _thread.Join(3000); _grab.Dispose(); Window.Dispose(); }
}
