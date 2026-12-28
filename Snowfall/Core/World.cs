using System.Drawing;
namespace Snowfall.Core;

public struct Frame
{
    public float Storm, Fog, Whiteout, Snow, FogShift, FogTime, Level, Crack, Shatter, BlowTime, BlowDir, BlowY, BlowOffset, BlowSpan, ToolX, ToolY, ToolTurn, ToolAlpha, ToolLoad;
    public Stage Stage; public int FlakeCount, MouthCount; public bool Film;
    public readonly bool Empty => Snow <= 0 && Level <= 0;
}

/// <summary>All moving state. Render threads and the UI thread share it under one lock.</summary>
public sealed class World
{
    readonly object _lock = new();
    readonly StormMeter _meter = new();
    readonly SnowAmount _amount = new();
    readonly Wind _wind = new();
    readonly SnowSim _snow;
    readonly SnowCaps _caps = new();
    readonly Covers _covers = new(); readonly WallSnow _wall;
    readonly FreezeMachine _freeze = new();
    readonly RectangleF _area;
    double _last = -1;
    double _time, _shift;
    float _snowFade, _storm, _fog, _drift;
    RectangleF[] _screens = []; bool[] _film = []; float[] _open = [];
    Settings _s;

    public World(RectangleF area, Settings s) { _area = area; _s = s; _snow = new SnowSim(area); _wall = new WallSnow(_covers); }

    /// <summary>Seconds since the last user input; replaced by the app with the system value.</summary>
    public Func<double> Idle = () => 0;
    /// <summary>Mouse position in desktop pixels, or null if unknown.</summary>
    public Func<PointF?> Cursor = () => null;
    /// <summary>Note of the bass that plays now, 0 if unknown.</summary>
    public Func<float> BassHertz = () => 0;
    public Func<bool> MouseDown = () => false;
    PointF? _cursor;

    /// <summary>Which monitors currently show a fullscreen film; those get only a thin frame of frost.</summary>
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
    /// <summary>Snow between a few flakes and 1.8, and how warm it is in minutes of music.</summary>
    public (float Factor, float Minutes) Amount { get { lock (_lock) return (_amount.Factor, _amount.Minutes); } }
    internal void Warm(float minutes) { lock (_lock) _amount.Set(minutes); }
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
            _amount.Advance(dt, _s.Strength, music, _meter.Playing, _storm);
            bool snow = _s.Enabled && _s.Snow;
            _snowFade = Math.Clamp(_snowFade + (snow ? dt : -dt) / 1.0f, 0, 1);
            bool peak = music && _s.Whiteout && _meter.PeakStarted;
            _wind.Advance(dt, _storm, peak);
            // Fog has its own lazy drift: at wind speed its patches would flash past every point several times a second.
            _fog += (_storm - _fog) * (1 - MathF.Exp(-dt / 4));
            float drift = 0.14f * MathF.Tanh(_wind.At(_area.X + _area.Width / 2) / 500);
            _drift += (drift - _drift) * (1 - MathF.Exp(-dt / 3)); _shift += _drift * dt;
            _caps.Tune(BassHertz(), dt); float kick = _meter.TakeKick(); if (kick > 0 && music && _s.Shake && snow && _freeze.Level <= 0) { _caps.Bump(kick); if (_wall.Any) _wall.Bump(kick); }
            var mouse = Cursor(); if (mouse is { } at) _caps.Hand(at.X, at.Y, MouseDown());
            if (mouse is { } m && _cursor is { } was && _snowFade > 0 && !_caps.Holding) _caps.Brush(was.X, was.Y, m.X, m.Y, dt, _s.Shovel);
            if (_wall.Any && mouse is { } n && _cursor is { } old && _snowFade > 0 && !_caps.Holding) _wall.Brush(old.X, old.Y, n.X, n.Y, dt); _cursor = mouse;
            if (mouse is { } hand) _caps.Carry(hand.X, hand.Y, dt, snow && _s.Drift && _s.Shovel && _freeze.Level <= 0);
            _caps.Advance(dt, _storm, _amount.Factor, _wind.At(_area.X + _area.Width / 2), snow && (_s.Caps || _s.Drift), _freeze.Level <= 0);
            if (_wall.Any) _wall.Advance(dt, _storm, _amount.Factor, _wind.At(_area.X + _area.Width / 2), snow && _s.Wallpaper, _caps);
            if (_snowFade > 0) _snow.Advance(dt, _storm, _amount.Factor, _wind, _s.Caps || _s.Drift ? _caps : null, _wall.Any && _s.Wallpaper ? _wall : null, snow && _s.Drift ? _caps.Breathing() : Breath.None);
            for (int i = 0; i < _open.Length; i++) _open[i] = Math.Clamp(_open[i] + (_film[i] ? -dt / 0.7f : dt / 2.8f), 0, 1);
            if (_s.Enabled) _freeze.Advance(dt, Idle(), _s.Freeze, _film.Length > 0 && !_film.Contains(false), _s.FreezeScale);
            else if (_freeze.Stage != Stage.None || _freeze.Level > 0) _freeze.Thaw();
        }
    }

    /// <summary>Windows from front to back, for the snow on top of them.</summary>
    public void SetWindows(IReadOnlyList<WindowBox> front) { lock (_lock) _caps.SetWindows(front); }
    /// <summary>The wallpapers whose shapes are known, one per monitor.</summary>
    public void SetWallpapers(IReadOnlyList<WallScene> scenes) { lock (_lock) _wall.SetScenes(scenes); }
    public void SetIcons(IReadOnlyList<Rectangle> icons) { lock (_lock) _wall.SetIcons(icons); }
    /// <summary>True while there is snow on a wallpaper, so the windows over it must be known in every frame.</summary>
    public bool NeedsCovers { get { lock (_lock) return _wall.Busy; } }
    public void Cover(IReadOnlyList<WindowBox> windows, double now) { lock (_lock) _covers.Update(windows, now); }
    public void ReadWall(WallView to, RectangleF view) { lock (_lock) _wall.Read(to, view, _snowFade); }
    internal float WallAt(float x, float y) { lock (_lock) return _wall.HeightAt(x, y); }
    internal float WallTotal { get { lock (_lock) return _wall.Total; } }
    internal void GrowWall(float seconds) { lock (_lock) for (float t = 0; t < seconds; t += 0.1f) _wall.Advance(0.1f, 0, 1, 0, true); }
    /// <summary>What there is to hear now. Clears the counters, so only one listener may ask.</summary>
    public SoundScene Listen()
    {
        lock (_lock)
        {
            var h = _caps.TakeHeard(); float middle = _area.X + _area.Width / 2; float Place(float x) => Math.Clamp((x - middle) / (_area.Width / 2), -1, 1); h.FellAt = Place(h.FellAt); h.DugAt = Place(h.DugAt);
            float time = -1, dir = 1; foreach (var v in _screens) { var b = _caps.Blowing(v); if (b.Time >= 0) (time, dir) = (b.Time, b.Dir); }
            return new SoundScene
            {
                WindLeft = _wind.At(_area.X + _area.Width * 0.2f), WindRight = _wind.At(_area.X + _area.Width * 0.8f),
                Snow = _s.Enabled ? 1 : 0, Presence = _film.Contains(true) || Idle() > 420 ? 0 : 1, Music = _meter.Playing, Winds = _s.SoundWind && _s.Snow, Effects = _s.SoundEffects, Volume = _s.Loudness,
                Snowy = h, Stage = _freeze.Stage, Crack = _freeze.Crack, BlowTime = time, BlowDir = dir
            };
        }
    }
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
                Level = _freeze.Level, Crack = _freeze.Crack, Shatter = _freeze.Shatter
            };
            if (at >= 0 && _open[at] < 1)
            {
                float edge = Math.Min(f.Level, FreezeMachine.Edge) * (1 - f.Shatter); // a film keeps a thin frame of frost, no cracks and no shards
                f.Level = edge + (f.Level - edge) * _open[at]; f.Film = _film[at]; if (f.Film) { f.Crack = f.Shatter = 0; if (f.Stage > Stage.Frost) f.Stage = Stage.Frost; }
            }
            (f.BlowTime, f.BlowDir, f.BlowY, f.BlowOffset, f.BlowSpan) = _snowFade > 0 ? _caps.Blowing(view) : (-1, 1, 0, 0, 1920);
            (f.ToolX, f.ToolY, f.ToolTurn, f.ToolAlpha, f.ToolLoad) = (_caps.ToolX - view.X, _caps.ToolY - view.Y, _caps.ToolTurn, _caps.ToolAlpha * _snowFade, _caps.Load / SnowCaps.Full);
            if (_snowFade > 0)
            {
                var shelves = _s.Drift ? _caps.Shelves() : null; float clear = _s.FlakeOpacity;
                f.FlakeCount = _caps.WriteCrumbs(flakes, _snow.Write(flakes, view, _snowFade, false, shelves, 0, clear), view, _snowFade); f.MouthCount = _snow.Write(flakes, view, _snowFade, true, shelves, f.FlakeCount, clear) - f.FlakeCount;
            }
            return f;
        }
    }
}
