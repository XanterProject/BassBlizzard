using System.Drawing;
namespace Snowfall.Core;

public struct Frame
{
    public float Storm, Fog, Whiteout, Snow, FogShift, FogTime, Level, Crack, Shatter, BlowTime, BlowDir, BlowY, BlowOffset, BlowSpan, ToolX, ToolY, ToolTurn, ToolAlpha;
    public Stage Stage; public int FlakeCount;
    public readonly bool Empty => Snow <= 0 && Level <= 0;
}

/// <summary>All moving state. Render threads and the UI thread share it under one lock.</summary>
public sealed class World
{
    readonly object _lock = new();
    readonly StormMeter _meter = new();
    readonly Wind _wind = new();
    readonly SnowSim _snow;
    readonly SnowCaps _caps = new();
    readonly FreezeMachine _freeze = new();
    readonly RectangleF _area;
    double _last = -1;
    double _time, _shift;
    float _snowFade, _storm, _fog, _drift;
    RectangleF[] _screens = []; bool[] _film = []; float[] _open = [];
    Settings _s;

    public World(RectangleF area, Settings s) { _area = area; _s = s; _snow = new SnowSim(area); }

    /// <summary>Seconds since the last user input; replaced by the app with the system value.</summary>
    public Func<double> Idle = () => 0;
    /// <summary>Mouse position in desktop pixels, or null if unknown.</summary>
    public Func<PointF?> Cursor = () => null;
    /// <summary>Note of the bass that plays now, 0 if unknown.</summary>
    public Func<float> BassHertz = () => 0;
    public Func<bool> MouseDown = () => false;
    PointF? _cursor; float _toolX, _toolY, _toolTurn = 1, _toolWay = 1, _toolAlpha;

    /// <summary>Which monitors currently show a fullscreen film; those never freeze.</summary>
    public void SetFilms(RectangleF[] screens, bool[] film)
    {
        lock (_lock)
        {
            if (!_screens.SequenceEqual(screens)) { _screens = screens; _open = film.Select(x => x ? 0f : 1f).ToArray(); }
            _film = film;
        }
    }
    internal void Skip(double seconds) { lock (_lock) _time += seconds; }

    public bool BlocksInput { get { lock (_lock) return _freeze.BlocksInput && !_film.Contains(true); } }
    public bool WatchesInput { get { lock (_lock) return _freeze.BlocksInput; } }
    public bool Playing { get { lock (_lock) return _meter.Playing; } }
    public float Storm { get { lock (_lock) return _storm; } }
    public Stage Stage { get { lock (_lock) return _freeze.Stage; } }
    public void PushAudio(float rms, float bass, float dt) { lock (_lock) _meter.Push(rms, bass, dt); }
    public void AddEffort(float e) { lock (_lock) _freeze.AddEffort(e); }
    public void FreezeNow() { lock (_lock) _freeze.FreezeNow(); }
    public void Thaw() { lock (_lock) _freeze.Thaw(); }

    public void AdvanceTo(double now)
    {
        lock (_lock)
        {
            if (_last < 0) _last = now;
            float dt = (float)Math.Clamp(now - _last, 0, 0.1);
            if (dt <= 0) return;
            _last = now; _time += dt;
            _meter.Advance(dt);
            bool music = _s.Music;
            _storm = music ? _meter.Storm : Math.Max(0, _storm - dt / 3);
            bool snow = _s.Enabled && _s.Snow;
            _snowFade = Math.Clamp(_snowFade + (snow ? dt : -dt) / 1.0f, 0, 1);
            bool peak = music && _s.Whiteout && _meter.PeakStarted;
            _wind.Advance(dt, _storm, peak);
            // Fog has its own lazy drift: at wind speed its patches would flash past every point several times a second.
            _fog += (_storm - _fog) * (1 - MathF.Exp(-dt / 4));
            float drift = 0.14f * MathF.Tanh(_wind.At(_area.X + _area.Width / 2) / 500);
            _drift += (drift - _drift) * (1 - MathF.Exp(-dt / 3)); _shift += _drift * dt;
            _caps.Tune(BassHertz(), dt); float kick = _meter.TakeKick(); if (kick > 0 && music && _s.Shake && snow && _freeze.Level <= 0) _caps.Bump(kick);
            var mouse = Cursor(); if (mouse is { } at) _caps.Hand(at.X, at.Y, MouseDown());
            if (mouse is { } m && _cursor is { } was && _snowFade > 0 && !_caps.Holding) _caps.Brush(was.X, was.Y, m.X, m.Y, dt); _cursor = mouse;
            MoveTool(mouse, dt, snow && _s.Drift && _freeze.Level <= 0);
            _caps.Advance(dt, _storm, _s.StrengthFactor, _wind.At(_area.X + _area.Width / 2), snow && (_s.Caps || _s.Drift), _freeze.Level <= 0);
            if (_snowFade > 0) _snow.Advance(dt, _storm, _s.StrengthFactor, _wind, _s.Caps || _s.Drift ? _caps : null);
            for (int i = 0; i < _open.Length; i++) _open[i] = Math.Clamp(_open[i] + (_film[i] ? -dt / 0.7f : dt / 2.8f), 0, 1);
            if (_s.Enabled) _freeze.Advance(dt, Idle(), _s.Freeze, _film.Length > 0 && !_film.Contains(false), _s.FreezeScale);
            else if (_freeze.Stage != Stage.None || _freeze.Level > 0) _freeze.Thaw();
        }
    }

    /// <summary>A shovel appears at the mouse while it is over the snow of a taskbar, and turns to where the mouse goes.</summary>
    void MoveTool(PointF? mouse, float dt, bool on)
    {
        float? top = on && mouse is { } p && !_caps.Holding ? _caps.Diggable(p.X, p.Y, _toolAlpha > 0) : null;
        _toolAlpha = Math.Clamp(_toolAlpha + (top != null ? dt / 0.12f : -dt / 0.2f), 0, 1); if (mouse is not { } m) return;
        float moved = m.X - _toolX; if (MathF.Abs(moved) > 1.5f) _toolWay = MathF.Sign(moved);
        _toolX = m.X; if (top is { } t) _toolY = Math.Min(m.Y, t - 32); else _toolY = Math.Min(_toolY, m.Y);
        _toolTurn += (_toolWay - _toolTurn) * (1 - MathF.Exp(-dt / 0.05f));
    }

    /// <summary>Windows from front to back, for the snow on top of them.</summary>
    public void SetWindows(IReadOnlyList<WindowBox> front) { lock (_lock) _caps.SetWindows(front); }
    public void CallWind() { lock (_lock) if (_freeze.Level <= 0) _caps.CallWind(_wind.At(0) >= 0 ? 1 : -1); }
    internal void GrowCaps(float seconds) { lock (_lock) for (float t = 0; t < seconds; t += 0.05f) _caps.Advance(0.05f, 0, 1, 0, true); }
    internal float CapAt(long id, float x) { lock (_lock) return _caps.HeightAt(id, x); }
    public int ReadCaps(Span<CapVertex> to, RectangleF view) { lock (_lock) return _snowFade > 0 ? _caps.Write(to, view, _snowFade) : 0; }

    public Frame Read(Span<FlakeInstance> flakes, RectangleF view)
    {
        lock (_lock)
        {
            int at = Array.IndexOf(_screens, view);
            var f = new Frame
            {
                Storm = _storm, Fog = _fog, Snow = _snowFade,
                // Fog noise repeats every 256 cells, so wrapping here is seamless and keeps float precision.
                FogShift = (float)(_shift % 256), FogTime = (float)(_time * 0.05 % 256), Stage = _freeze.Stage,
                Whiteout = _s.Music && _s.Whiteout ? _meter.Whiteout * _snowFade : 0,
                Level = _freeze.Level * (at < 0 ? 1 : _open[at]), Crack = _freeze.Crack, Shatter = _freeze.Shatter
            };
            (f.BlowTime, f.BlowDir, f.BlowY, f.BlowOffset, f.BlowSpan) = _snowFade > 0 ? _caps.Blowing(view) : (-1, 1, 0, 0, 1920);
            (f.ToolX, f.ToolY, f.ToolTurn, f.ToolAlpha) = (_toolX - view.X, _toolY - view.Y, _toolTurn, _toolAlpha * _snowFade);
            if (_snowFade > 0) f.FlakeCount = _caps.WriteCrumbs(flakes, _snow.Write(flakes, view, _snowFade), view, _snowFade);
            return f;
        }
    }
}
