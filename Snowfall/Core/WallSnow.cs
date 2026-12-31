using System.Drawing;
using System.Runtime.InteropServices;
namespace Snowfall.Core;

/// <summary>One column of snow as the graphics card gets it, in the monitor's own pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WallColumn { public float X, Top, Bottom, Height, Shape, Chain, Slope, Sag; }

/// <summary>Everything the renderer of one monitor needs for this snow. It keeps the buffers between frames.</summary>
public sealed class WallView
{
    public WallScene? Scene; public WallColumn[] Columns = []; public int Count, Version = -1; public bool Fresh; public float Hop;
    public readonly FlakeInstance[] Crumbs = new FlakeInstance[WallSnow.MaxCrumbs]; public int CrumbCount;
    public readonly Veil[] Veils = new Veil[300]; public int VeilCount;
}

/// <summary>Snow on the shapes of the wallpapers: grows, falls when the picture changes, is wiped by the mouse and slides down in little avalanches.</summary>
public sealed class WallSnow
{
    public const int MaxCrumbs = 1400; const float Tick = 0.1f, Slide = 0.55f, HopTime = 0.26f, Weak = 0.08f;

    sealed class Wall
    {
        public WallScene Scene; public float[] H, Limit, Gap, Lead, Deep, Crest; public bool Leaves; public float Left, Lean; public WallScene? Next; public int Version; public float Wait;
        public Wall(WallScene s) { Scene = s; H = new float[s.Count]; Limit = (float[])s.Most.Clone(); Gap = new float[s.Basins.Count]; Lead = new float[Gap.Length]; Deep = new float[Gap.Length]; Crest = new float[Gap.Length]; Array.Fill(Crest, float.MaxValue); for (int j = 0; j < s.Count; j++) if (s.Pool[j] is >= 0 and var p && s.Most[j] > 0.5f) Crest[p] = Math.Min(Crest[p], s.Top[j] - s.Most[j]); }
    }
    struct Crumb { public float X, Y, VX, VY, Size, Rot, Life, Power, Snow; public int From; } // Power: how hard it still knocks; From: the ledge it fell off

    readonly Covers _covers; readonly Random _rng; readonly List<Wall> _walls = new(); readonly List<Crumb> _crumbs = new(); IReadOnlyList<Rectangle> _icons = []; float _hop, _hopAge = 1; int _versions;
    public WallSnow(Covers covers, int seed = 0) { _covers = covers; _rng = seed == 0 ? new Random() : new Random(seed); }
    float R() => _rng.NextSingle();

    /// <summary>False when there is no snow to draw and no picture to grow it on.</summary>
    public bool Any => _walls.Count > 0 || _crumbs.Count > 0;
    /// <summary>True while snow is there or may grow, so the windows over it matter.</summary>
    public bool Busy => _crumbs.Count > 0 || _walls.Count > 0 && (_on || _walls.Exists(w => w.Leaves)); bool _on = true;
    public int Falling => _crumbs.Count;
    public float Total { get { float s = 0; foreach (var w in _walls) foreach (float h in w.H) s += h; return s; } }

    /// <summary>The pictures that can carry snow now, one per monitor. Snow on any other picture falls.</summary>
    public void SetScenes(IReadOnlyList<WallScene> scenes)
    {
        foreach (var w in _walls)
        {
            WallScene? now = null; foreach (var s in scenes) if (s.Place == w.Scene.Place) now = s;
            if (w.Leaves) w.Next = now; else if (now != w.Scene) { w.Leaves = true; w.Left = 0; w.Next = now; }
        }
        foreach (var s in scenes) if (!_walls.Exists(w => w.Scene.Place == s.Place)) Add(s);
    }
    float _floor = float.MinValue; // below all screens nothing needs to fall any more
    void Add(WallScene s) { _floor = Math.Max(_floor, s.Place.Bottom + 30); var w = new Wall(s) { Version = ++_versions }; Fit(w, false); _walls.Add(w); }

    /// <summary>Desktop icons with their labels, in desktop pixels.</summary>
    public void SetIcons(IReadOnlyList<Rectangle> icons) { if (icons.SequenceEqual(_icons)) return; _icons = icons; foreach (var w in _walls) Fit(w, true); }

    /// <summary>Snow keeps off the icons and gets lower towards them.</summary>
    void Fit(Wall w, bool fall)
    {
        const float Margin = 3, Taper = 46; var s = w.Scene; Array.Copy(s.Most, w.Limit, s.Count);
        foreach (var icon in _icons)
        {
            if (!icon.IntersectsWith(Rectangle.Inflate(s.Place, 60, 60))) continue; float l = icon.Left - s.Place.X, r = icon.Right - s.Place.X, t = icon.Top - s.Place.Y, b = icon.Bottom - s.Place.Y;
            for (int j = 0; j < s.Count; j++)
            {
                float dx = Math.Max(Math.Max(l - s.X[j], s.X[j] - r), 0); if (dx > Margin + Taper) continue; float dy = Math.Max(Math.Max(t - s.Bottom[j] - s.Sag[j] - 2, s.Top[j] - s.Most[j] - 4 - b), 0) * 3; if (dy > Margin + Taper) continue;
                float d = Math.Clamp((MathF.Sqrt(dx * dx + dy * dy) - Margin) / Taper, 0, 1); float most = s.Most[j] * d * d * (3 - 2 * d);
                if (s.Pool[j] >= 0) most = Math.Max(most, s.Top[j] - b - 6); // deep snow may lie under an icon
                w.Limit[j] = Math.Min(w.Limit[j], most);
            }
        }
        if (!fall) return;
        for (int j = 0; j < s.Count; j++) if (w.H[j] > w.Limit[j]) { Shed(w, j, w.H[j] - w.Limit[j], 0.5f); w.H[j] = w.Limit[j]; }
        w.Version = ++_versions;
    }

    /// <summary>Loose snow leaves a column and falls. Behind a window nobody sees it, so nothing falls there.</summary>
    void Shed(Wall w, int j, float amount, float share)
    {
        if (amount < 0.3f || _crumbs.Count >= MaxCrumbs || R() > amount / 7 * share) return; var s = w.Scene; float x = s.Place.X + s.X[j], y = s.Place.Y + s.Top[j] - R() * amount; if (_covers.Hidden(x, y)) return;
        _crumbs.Add(new Crumb { X = x + (R() - 0.5f) * WallScene.Step, Y = y, VX = (R() - 0.5f) * 60, VY = -R() * 40, Size = 2 + 4.6f * R(), Rot = R() * 6, Life = 2.8f + R(), Snow = 3, From = -1 });
    }

    public void Advance(float dt, float storm, float strength, float wind, bool on, SnowCaps? ground = null)
    {
        _on = on; dt = Math.Clamp(dt, 0, 0.1f); _hopAge += dt; Fall(dt, wind, ground);
        for (int i = _walls.Count - 1; i >= 0; i--)
        {
            var w = _walls[i];
            if (w.Leaves) { if (Leave(w, dt)) { _walls.RemoveAt(i); if (w.Next != null) Add(w.Next); } continue; }
            if (!on) { if (Array.Exists(w.H, h => h > 0)) { w.Leaves = true; w.Left = 0; w.Next = w.Scene; } continue; }
            if ((w.Wait += dt) >= Tick) { Grow(w, w.Wait, storm, strength, wind); w.Wait = 0; }
        }
    }

    void Grow(Wall w, float dt, float storm, float strength, float wind)
    {
        var s = w.Scene; var h = w.H; float rate = (0.10f + 0.22f * storm) * strength * dt, high = 1 - 0.3f * storm, spread = Math.Min(0.24f, dt * 1.2f), was = 0;
        w.Lean += (Math.Clamp(wind / 80, -1, 1) - w.Lean) * Math.Min(1, dt / 90); // gusts and music do not count, only where the wind blows for minutes
        Array.Clear(w.Gap); Array.Clear(w.Deep); for (int j = 0; j < h.Length; j++) if (s.Pool[j] is >= 0 and var p) { w.Gap[p] = Math.Max(w.Gap[p], w.Limit[j] - h[j]); w.Deep[p] = Math.Max(w.Deep[p], h[j]); }
        Array.Clear(w.Lead); for (int j = 0; j < h.Length; j++) if (s.Pool[j] is >= 0 and var p) w.Lead[p] = Math.Max(w.Lead[p], w.Limit[j] - h[j] - Heap(w, j));
        for (int j = 0; j < h.Length; j++)
        {
            int pool = s.Pool[j]; float top = w.Limit[j] * (pool < 0 ? high : 1), now = h[j];
            if (pool >= 0 && now >= Math.Min(top, s.Cover[j]))
            {
                // the places furthest below the wanted surface fill first; a big hollow takes about 12 minutes in calm weather
                float gap = top - now, share = (gap - Heap(w, j)) / Math.Max(1, w.Lead[pool]), lead = MathF.Pow(Math.Clamp(share, 0, 1), 12);
                h[j] = Math.Clamp(now + rate * Math.Max(1, s.Most[j] / 72) * lead * Math.Min(1, gap / 5 + 0.05f), 0, Math.Max(0, top));
            }
            else             if (now < top) h[j] = Math.Min(top, now + rate * (0.15f + 0.85f * s.Most[j] / 26) * Math.Min(1, (top - now) / 5 + 0.05f)); else h[j] = Math.Max(top, now - 6 * dt);
            // wiped edges slump into soft ones, but no snow creeps to where none may lie
            if (j > 0 && j + 1 < h.Length && s.Chain[j - 1] == s.Chain[j] && s.Chain[j + 1] == s.Chain[j])
            {
                if (pool >= 0 && s.Basins[pool].Cup && now < 0.5f) { was = now; continue; } // nothing creeps up the walls of a cup
                if (pool >= 0 && (now > s.Cover[j] + 1 || s.Basins[pool].Cup))
                {
                    // deep snow slumps towards the surface it should have; bare walls beside it do not pull it up
                    float Short(int k, float at) => w.Limit[k] - at - (s.Pool[k] < 0 ? 0 : Heap(w, k)); float mine = Short(j, now), l = was < 0.5f || s.Pool[j - 1] != pool ? mine : Short(j - 1, was), r = h[j + 1] < 0.5f || s.Pool[j + 1] != pool ? mine : Short(j + 1, h[j + 1]);
                    h[j] = Math.Clamp(h[j] + Math.Clamp(2 * mine - l - r, -8, 8) * spread, 0, Math.Max(h[j], top)); was = now; continue;
                }
                float bend = (was + h[j + 1] - 2 * now) - (w.Limit[j - 1] + w.Limit[j + 1] - 2 * w.Limit[j]) * Math.Min(1, now / Math.Max(1, w.Limit[j])); // the shape it should have does not count
                h[j] = Math.Clamp(h[j] + bend * spread, 0, Math.Max(h[j], top));
            }
            was = now;
        }
        w.Version = ++_versions; float gale = Math.Clamp((MathF.Abs(wind) - 260) / 900, 0, 1); // strong wind tears powder off
        for (float n = gale * dt * h.Length * 0.02f + R(); n >= 1 && _crumbs.Count < MaxCrumbs / 2; n--)
        {
            int j = _rng.Next(h.Length); float x = s.Place.X + s.X[j], y = s.Place.Y + s.Top[j] - h[j]; if (h[j] < 4 || _covers.Hidden(x, y)) continue;
            Take(w, j, 0.8f); _crumbs.Add(new Crumb { X = x, Y = y, VX = wind * 0.4f, VY = -60 - 100 * R(), Size = 1.3f + 1.7f * R(), Life = 0.9f, From = -1 });
        }
    }

    /// <summary>How much lower than in the middle the snow of a cup should still lie here: a thin even layer at first, then a low heap leaning with the wind, flat again as the cup fills.</summary>
    static float Heap(Wall w, int j)
    {
        var b = w.Scene.Basins[w.Scene.Pool[j]]; if (!b.Cup) return 0; float u = (2 * w.Scene.X[j] - b.L - b.R) / (b.R - b.L) - 0.4f * w.Lean, gap = w.Gap[b.Id], deep = w.Deep[b.Id];
        float mound = Math.Max(0, w.Scene.Top[j] - w.Scene.Most[j] - w.Crest[b.Id]) * gap / Math.Max(1, gap + deep); // the finished snow is a mound itself, that must not show from the start
        return Math.Min(Math.Min(gap, deep * 0.6f), (b.R - b.L) * 0.5f) * 0.6f * (MathF.Sqrt(u * u + 0.02f) - 0.14f) - mound;
    }

    /// <summary>Takes snow off around a column, most in the middle. Returns how much came off.</summary>
    float Take(Wall w, int at, float amount)
    {
        const int Side = 6; float sum = 0, all = 0; for (int k = -Side; k <= Side; k++) all += 1 - k * k / 49f;
        for (int j = Math.Max(0, at - Side); j <= Math.Min(w.H.Length - 1, at + Side); j++)
        { if (w.Scene.Chain[j] != w.Scene.Chain[at]) continue; int k = j - at; float cut = Math.Min(w.H[j], amount * (1 - k * k / 49f) / all); w.H[j] -= cut; sum += cut; }
        w.Version = ++_versions; return sum;
    }

    /// <summary>The snow slides off in patches within about a second. True when none is left.</summary>
    bool Leave(Wall w, float dt)
    {
        w.Left += dt; bool done = true; var s = w.Scene;
        for (int j = 0; j < w.H.Length; j++)
        {
            float h = w.H[j]; if (h <= 0) continue; float x = s.X[j] / 47 + s.Chain[j] * 7.3f, wait = Slide * (0.5f + 0.3f * MathF.Sin(x) + 0.2f * MathF.Sin(x * 2.7f + 1));
            if (w.Left < wait) { done = false; continue; }
            float off = Math.Min(h, dt * 130 + h * 0.1f); Shed(w, j, off, w.H.Length > 3000 ? 0.7f : 1.6f); w.H[j] = h - off < 0.3f ? 0 : h - off; if (w.H[j] > 0) done = false;
        }
        w.Version = ++_versions; return done;
    }

    void Fall(float dt, float wind, SnowCaps? ground)
    {
        for (int i = _crumbs.Count - 1; i >= 0; i--)
        {
            var p = _crumbs[i]; float was = p.Y; p.VY += 760 * dt; p.VX += (wind * 0.4f - p.VX) * dt * 0.8f; p.X += p.VX * dt; p.Y += p.VY * dt; p.Rot += dt * 2; p.Life -= dt;
            if (p.Power > Weak && p.VY > 0) Knock(ref p, was);
            if (p.Snow > 0 && ground != null && ground.Receive(p.X, p.Y, p.Snow)) p.Life = 0;
            if (p.Life <= 0 || p.Y > _floor) _crumbs.RemoveAt(i); else _crumbs[i] = p;
        }
    }

    /// <summary>A clump set off by the mouse hits the snow of another ledge. It hands on less than it loses, so every avalanche dies out.</summary>
    void Knock(ref Crumb p, float was)
    {
        foreach (var w in _walls)
        {
            var s = w.Scene; if (!s.Place.Contains((int)p.X, (int)p.Y)) continue; float x = p.X - s.Place.X;
            foreach (int j in s.At(x))
            {
                float h = w.H[j], y = s.Place.Y + s.Top[j] - h; if (h < 2 || s.Chain[j] == p.From || y < was || y > p.Y || _covers.Hidden(p.X, y)) continue;
                float bite = Take(w, j, p.Power * (0.5f + p.Size / 8) * (4 + Math.Min(p.VY, 900) / 80)), hand = p.Power * 0.3f; int n = Math.Min(MaxCrumbs - _crumbs.Count, R() < 0.55f ? 1 : 2);
                for (int k = 0; k < n; k++)
                    _crumbs.Add(new Crumb { X = p.X + (R() - 0.5f) * 14, Y = y, VX = p.VX * 0.3f + (R() - 0.5f) * 110, VY = -30 - 70 * R(), Size = Math.Clamp(1.6f + bite * 0.16f * (0.6f + 0.8f * R()), 1.6f, 6), Rot = R() * 6, Life = 3 + R(), Power = hand / n, Snow = 3, From = s.Chain[j] });
                p.Power *= 0.5f; p.VY *= 0.55f; p.Size *= 0.88f; p.From = s.Chain[j]; return;
            }
        }
    }

    /// <summary>The mouse as a soft brush, as on window caps, but only where the wallpaper is visible under it.</summary>
    public void Brush(float x0, float y0, float x1, float y1, float dt)
    {
        const float Radius = 20, Pace = 4; float dx = x1 - x0, dy = y1 - y0, way = MathF.Sqrt(dx * dx + dy * dy); if (_walls.Count == 0 || dt <= 0 || way < 0.5f || way > 700) return;
        float speed = way / dt, touch = Math.Clamp((speed - 90) / 250, 0, 1), force = Math.Clamp((speed - 350) / 2000, 0, 1); if (touch <= 0) return;
        int steps = Math.Max(1, (int)MathF.Ceiling(way / Pace)); float each = way / steps / (Radius * 1.333f);
        for (int q = 0; q < steps; q++)
        {
            float t = (q + 0.5f) / steps, x = x0 + dx * t, y = y0 + dy * t; if (_covers.Hidden(x, y)) continue;
            foreach (var w in _walls)
            {
                var s = w.Scene; if (w.Leaves || !s.Place.Contains((int)MathF.Floor(x), (int)MathF.Floor(y))) continue; float mx = x - s.Place.X, my = y - s.Place.Y;
                for (float at = mx - Radius; at <= mx + Radius; at += WallScene.Step)
                    foreach (int j in s.At(at))
                    {
                        float h = w.H[j]; if (h < 0.2f || my < s.Top[j] - h - 12 || my > s.Bottom[j] + 12) continue; float near = 1 - (s.X[j] - mx) * (s.X[j] - mx) / (Radius * Radius); if (near <= 0) continue;
                        float cut = Math.Min(h, near * each * touch * (2.2f + 6 * force + Math.Min(h, 34) * (0.10f + 1.7f * force))); w.H[j] = h - cut; w.Version = ++_versions;
                        if (_crumbs.Count >= MaxCrumbs || R() > cut * 0.12f || _covers.Hidden(s.Place.X + s.X[j], s.Place.Y + s.Top[j] - h)) continue; float size = 1.8f + 4.2f * R();
                        _crumbs.Add(new Crumb { X = s.Place.X + s.X[j], Y = s.Place.Y + s.Top[j] - w.H[j], VX = Math.Clamp(dx / dt * 0.12f, -260, 260) * (0.5f + R()), VY = -40 - 90 * R() * (0.3f + force), Size = size, Rot = R() * 6, Life = 2.8f + R(), Power = 0.35f + size * 0.08f + 0.2f * force, Snow = 3, From = s.Chain[j] });
                    }
            }
        }
    }

    /// <summary>A bass hit: the snow hops and a little powder jumps off.</summary>
    public void Bump(float strength)
    {
        if (_hopAge > HopTime * 0.8f) { _hop = Math.Clamp(strength, 0, 1); _hopAge = 0; }
        foreach (var w in _walls)
            for (int n = (int)(w.H.Length * strength * 0.006f + R()); n > 0 && _crumbs.Count < MaxCrumbs / 2; n--)
            {
                var s = w.Scene; if (w.H.Length == 0) break; int j = _rng.Next(w.H.Length); float x = s.Place.X + s.X[j], y = s.Place.Y + s.Top[j] - w.H[j] - 3; if (w.H[j] < 5 || _covers.Hidden(x, y)) continue;
                Take(w, j, 0.8f); _crumbs.Add(new Crumb { X = x, Y = y, VX = (R() - 0.5f) * 80, VY = -(80 + 150 * R()) * (0.4f + 0.6f * strength), Size = 1.4f + 2 * R(), Rot = R() * 6, Life = 0.9f, From = -1 });
            }
    }

    /// <summary>True if a flake going from y0 to y1 lands on this snow or on a bare ledge; the spot grows a little.</summary>
    public bool Catch(float x, float y0, float y1, float size)
    {
        foreach (var w in _walls)
        {
            var s = w.Scene; if (w.Leaves || x < s.Place.Left || x >= s.Place.Right || y1 < s.Place.Top || y0 > s.Place.Bottom) continue;
            foreach (int j in s.At(x - s.Place.X))
            {
                float y = s.Place.Y + s.Top[j] - w.H[j]; if (y0 > y || y1 < y || w.Limit[j] < 1 || _covers.Hidden(x, y)) continue;
                if (w.H[j] < w.Limit[j] && (s.Pool[j] < 0 || !s.Basins[s.Pool[j]].Cup)) w.H[j] = Math.Min(w.Limit[j], w.H[j] + 0.05f * size); return true; // drawn at the next tick
            }
        }
        return false;
    }

    /// <summary>Snow height at a place on the desktop, on the ledge nearest to y.</summary>
    public float HeightAt(float x, float y)
    {
        float best = 0, near = 1e9f; foreach (var w in _walls) foreach (int j in w.Scene.At(x - w.Scene.Place.X)) { float d = MathF.Abs(w.Scene.Place.Y + w.Scene.Top[j] - y); if (d < near) { near = d; best = w.H[j]; } }
        return best;
    }

    /// <summary>Copies what this monitor has to draw. Columns only if they changed since the last call.</summary>
    public void Read(WallView to, RectangleF view, float opacity)
    {
        var w = _walls.Find(q => q.Scene.Place == view); to.Fresh = false; to.CrumbCount = to.VeilCount = 0; to.Hop = _hopAge >= HopTime ? 0 : _hop * MathF.Sin(MathF.PI * _hopAge / HopTime);
        if (w == null || opacity <= 0) { to.Scene = null; to.Count = 0; to.Version = -1; }
        else if (w.Version != to.Version)
        {
            var s = w.Scene; if (to.Columns.Length < s.Count) to.Columns = new WallColumn[s.Count]; to.Scene = s; to.Count = s.Count; to.Version = w.Version; to.Fresh = true;
            float Line(int j) => s.Top[j] - w.H[j];
            for (int j = 0; j < s.Count; j++)
            {
                int l = j, r = j; for (int k = 0; k < 2; k++) { if (l > 0 && s.Chain[l - 1] == s.Chain[j]) l--; if (r + 1 < s.Count && s.Chain[r + 1] == s.Chain[j]) r++; }
                to.Columns[j] = new WallColumn { X = s.X[j], Top = s.Top[j], Bottom = s.Pool[j] >= 0 && s.Basins[s.Pool[j]].Cup ? Math.Min(s.Bottom[j], s.Top[j] + w.H[j]) : s.Bottom[j], Height = w.H[j], Shape = s.Id[j], Chain = s.Chain[j], Slope = l == r ? 0 : (Line(l) - Line(r)) / Math.Max(1, s.X[r] - s.X[l]), Sag = s.Sag[j] };
            }
        }
        if (opacity <= 0) return;
        foreach (var p in _crumbs)
        {
            float x = p.X - view.X, y = p.Y - view.Y; if (x < -20 || y < -20 || x > view.Width + 20 || y > view.Height + 20) continue;
            to.Crumbs[to.CrumbCount++] = new FlakeInstance { X = x, Y = y, Size = p.Size, Rot = p.Rot, VX = p.VX, VY = p.VY, Alpha = opacity * Math.Min(1, p.Life * 2) };
        }
        if (to.Scene == null && to.CrumbCount == 0) return;
        foreach (var v in _covers.All) if (to.VeilCount < to.Veils.Length && v.R > view.Left && v.L < view.Right && v.B > view.Top && v.T < view.Bottom) to.Veils[to.VeilCount++] = new Veil(v.L - view.X, v.T - view.Y, v.R - view.X, v.B - view.Y, v.Alpha);
    }
}
