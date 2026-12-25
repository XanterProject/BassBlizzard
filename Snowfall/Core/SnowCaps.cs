using System.Drawing;
using System.Runtime.InteropServices;
namespace Snowfall.Core;

/// <param name="Holds">False for menus, tooltips and the like: they cover snow but never carry it.</param>
/// <param name="Drift">For a taskbar: how high its snowdrift may grow. 0 for ordinary windows.</param>
/// <param name="Popup">Start menu, flyouts, context menus: a drift must not lie on them.</param>
public readonly record struct WindowBox(long Id, int L, int T, int R, int B, bool Holds, float Drift = 0, bool Popup = false);

[StructLayout(LayoutKind.Sequential)]
public struct CapVertex { public float X, Y, Depth, Height, Slope, Alpha; }

/// <summary>Snow that piles up on the top edges of windows and falls off when they move.</summary>
public sealed class SnowCaps
{
    const int Cell = 6; const float Tallest = 32, Headroom = 10; const int MaxCrumbs = 1800;
    // The cartoon wind, in seconds: the cloud peeks in, inhales, blows, leaves.
    public const float Inhale = 1.0f, Blow = 2.2f, Leave = 4.6f, Gone = 5.8f;

    sealed class Cap
    {
        public WindowBox Box; public int First; public float[] H = [], Seen = []; public bool[] Open = [];
        public float Wind = -1, Dir = 1, From, Span, Jolt; public bool Bar => Box.Drift > 0; public float Most => Bar ? Box.Drift : Tallest;
        public int Column(float x) => (int)MathF.Floor(x / Cell) - First;
    }
    struct Crumb { public float X, Y, VX, VY, Size, Rot, Life, Snow; } // Snow: what it adds where it lands, in column pixels

    readonly List<Cap> _caps = new(); readonly List<Crumb> _crumbs = new(); readonly Random _rng;
    public SnowCaps(int seed = 0) => _rng = seed == 0 ? new Random() : new Random(seed);

    public int Falling => _crumbs.Count;
    float R() => _rng.NextSingle();
    static float Bumps(int column) => 0.5f + 0.25f * MathF.Sin(column * 0.13f) + 0.15f * MathF.Sin(column * 0.31f + 2) + 0.10f * MathF.Sin(column * 0.057f + 4);

    /// <summary>Windows from front to back.</summary>
    public void SetWindows(IReadOnlyList<WindowBox> front)
    {
        for (int i = _caps.Count - 1; i >= 0; i--)
        {
            var c = _caps[i]; int at = -1; for (int k = 0; k < front.Count && at < 0; k++) if (front[k].Id == c.Box.Id) at = k;
            if (at >= 0 && front[at].Holds && front[at].T >= Headroom)
            {
                var b = front[at]; bool slid = b.L != c.Box.L && b.R != c.Box.R;
                if (Math.Abs(b.T - c.Box.T) > 1 || slid) { Shed(c, 0, c.H.Length); c.Box = b; Fit(c); Array.Clear(c.H); }
                else if (b != c.Box) { c.Box = b; Fit(c); }
            }
            else { Shed(c, 0, c.H.Length); _caps.RemoveAt(i); }
        }
        for (int k = 0; k < front.Count; k++)
        {
            var b = front[k]; if (!b.Holds || b.T < Headroom || b.R - b.L < 80) continue;
            var c = _caps.Find(x => x.Box.Id == b.Id); if (c == null) { c = new Cap { Box = b }; Fit(c); _caps.Add(c); }
            for (int j = 0; j < c.Open.Length; j++)
            {
                float x = (c.First + j + 0.5f) * Cell; bool open = true;
                for (int f = 0; f < k && open; f++) open = b.Drift > 0 && !front[f].Popup && front[f].B < b.T + 4 || !(x >= front[f].L && x < front[f].R && b.T > front[f].T && b.T - 2 < front[f].B);
                c.Open[j] = open; if (!open) c.Seen[j] = 0; // hide at once: the snow must not lie on the window in front
            }
        }
    }

    /// <summary>Columns sit on a desktop-wide grid, so resizing keeps the snow in place.</summary>
    static void Fit(Cap c)
    {
        int first = c.Box.L / Cell - (c.Box.L % Cell < 0 ? 1 : 0), n = Math.Max(1, (c.Box.R - 1) / Cell - first + 1);
        var h = new float[n]; var seen = new float[n]; var open = new bool[n];
        for (int j = 0; j < n; j++) { int o = j + first - c.First; if (o >= 0 && o < c.H.Length) { h[j] = c.H[o]; seen[j] = c.Seen[o]; open[j] = c.Open[o]; } }
        c.First = first; c.H = h; c.Seen = seen; c.Open = open;
    }

    void Shed(Cap c, int from, int to)
    {
        for (int j = from; j < to; j++)
        {
            if (c.Seen[j] < 0.3f) { c.H[j] = 0; continue; }
            for (float left = c.H[j]; left > 0.6f && _crumbs.Count < MaxCrumbs; left -= 7)
                if (R() < left / 7) _crumbs.Add(new Crumb { X = (c.First + j + R()) * Cell, Y = c.Box.T - R() * c.H[j], VX = (R() - 0.5f) * 70, VY = -R() * 60, Size = 2 + 4.8f * R(), Rot = R() * 6, Life = 2.5f + R(), Snow = c.Bar ? 0 : 7 });
            c.H[j] = 0;
        }
    }

    float Limit(Cap c, int j, float storm)
    {
        if (c.Bar) return c.Box.Drift * (0.82f + 0.18f * Bumps(c.First + j));
        float x = (c.First + j + 0.5f) * Cell, edge = Math.Min(x - c.Box.L, c.Box.R - x) / 46f;
        if (edge <= 0) return 0; float round = edge >= 1 ? 1 : MathF.Sqrt(1 - (1 - edge) * (1 - edge));
        return Math.Min(Tallest, c.Box.T - 4) * (0.68f + 0.32f * Bumps(c.First + j)) * round * (1 - 0.3f * storm);
    }

    public void Advance(float dt, float storm, float strength, float wind, bool on, bool calm = true)
    {
        dt = Math.Clamp(dt, 0, 0.1f); _clock = (_clock + dt) % 1000;
        for (int i = _crumbs.Count - 1; i >= 0; i--)
        {
            var p = _crumbs[i]; p.VY += 760 * dt; p.VX += (wind * 0.5f - p.VX) * dt * 0.9f; p.X += p.VX * dt; p.Y += p.VY * dt; p.Rot += dt * 2; p.Life -= dt;
            if (p.Snow > 0 && Land(p)) p.Life = 0;
            if (p.Life <= 0) _crumbs.RemoveAt(i); else _crumbs[i] = p;
        }
        if (!on) { foreach (var c in _caps) Shed(c, 0, c.H.Length); return; }
        float rate = (0.10f + 0.22f * storm) * strength * dt;
        foreach (var c in _caps)
        {
            var h = c.H; c.Jolt = Math.Max(0, c.Jolt - dt * 2.5f);
            if (c.Bar && Gale(c, dt, calm)) continue;
            for (int j = 0; j < h.Length; j++)
            {
                c.Seen[j] = Math.Clamp(c.Seen[j] + (c.Open[j] ? dt * 2.5f : 0), 0, 1);
                float top = Limit(c, j, storm);
                if (c.Open[j] && h[j] < top) h[j] += rate * (c.Bar ? 1.6f : 1) * (0.6f + 0.8f * Bumps(c.First + j)) * Math.Min(1, (top - h[j]) / 6 + 0.05f);
                else if (h[j] > top && !c.Bar) h[j] = Math.Max(top, h[j] - 6 * dt);
            }
            float spread = Math.Min(0.24f, dt * 1.5f), prev = h[0]; // loose snow slumps into smooth hills
            for (int j = 1; j + 1 < h.Length; j++) { float now = h[j]; h[j] += (prev + h[j + 1] - 2 * now) * spread; prev = now; }
            // Strong wind tears powder off the tops.
            float gale = Math.Clamp((MathF.Abs(wind) - 260) / 900, 0, 1);
            if (gale > 0 && !c.Bar && _crumbs.Count < MaxCrumbs / 2 && R() < gale * dt * h.Length * 0.12f)
            {
                int j = _rng.Next(h.Length);
                if (h[j] > 4 && c.Seen[j] > 0.9f) { h[j] -= 0.4f; _crumbs.Add(new Crumb { X = (c.First + j + R()) * Cell, Y = c.Box.T - h[j], VX = wind * 0.4f, VY = -90 - 120 * R(), Size = 1.4f + 1.8f * R(), Life = 0.9f }); }
            }
        }
    }

    float _clock, _handX, _handWay; Cap? _held; bool _down;

    bool Land(in Crumb p)
    {
        foreach (var c in _caps)
        {
            if (!c.Bar || c.Wind >= 0 || p.X < c.Box.L || p.X >= c.Box.R || p.Y > c.Box.B) continue;
            int j = Math.Clamp(c.Column(p.X), 0, c.H.Length - 1); if (p.Y < c.Box.T - c.H[j]) continue;
            for (int k = Math.Max(0, j - 2); k <= Math.Min(c.H.Length - 1, j + 2); k++) if (c.H[k] < c.Most) c.H[k] += p.Snow / 5;
            return true;
        }
        return false;
    }

    /// <summary>Press on a taskbar and wiggle: every turn of the hand throws a good part of the drift off.</summary>
    public void Hand(float x, float y, bool down)
    {
        if (down && !_down) { _held = _caps.Find(c => c.Bar && c.Wind < 0 && x >= c.Box.L && x < c.Box.R && y >= c.Box.T && y < c.Box.B); _handWay = 0; }
        float dx = x - _handX; _down = down; _handX = x; if (!down) _held = null;
        if (_held == null || dx == 0) return;
        if (_handWay != 0 && MathF.Sign(dx) != MathF.Sign(_handWay)) { if (MathF.Abs(_handWay) > 35) Shake(_held); _handWay = 0; }
        _handWay += dx;
    }
    public bool Holding => _held != null;

    void Shake(Cap c)
    {
        c.Jolt = 1; float sum = 0;
        for (int j = 0; j < c.H.Length; j++)
        {
            float cut = c.H[j] * (0.18f + 0.18f * R()) + 1; cut = Math.Min(cut, c.H[j]); c.H[j] -= cut; sum += c.H[j];
            if (c.Seen[j] > 0.5f && _crumbs.Count < MaxCrumbs && R() < cut * 0.06f)
                _crumbs.Add(new Crumb { X = (c.First + j + R()) * Cell, Y = c.Box.T - c.H[j], VX = (R() - 0.5f) * 420, VY = -120 - 330 * R(), Size = 2.5f + 4.3f * R(), Rot = R() * 6, Life = 1.2f + R() });
        }
        if (sum / c.H.Length < 4) Array.Clear(c.H);
    }

    /// <summary>Runs the cartoon wind of one taskbar. True while it is going on.</summary>
    bool Gale(Cap c, float dt, bool calm)
    {
        if (c.Wind < 0)
        {
            if (!calm) return false; float sum = 0; int open = 0; for (int j = 0; j < c.H.Length; j++) { sum += c.H[j]; if (c.Open[j]) open++; }
            if (open < c.H.Length * 0.9f || sum / c.H.Length < c.Box.Drift * 0.85f) return false;
            if (_caps.Exists(o => o.Wind >= 0)) return false; Summon(c, R() < 0.5f ? 1 : -1);
        }
        c.Wind += dt; float t = c.Wind, width = c.Span, from = c.From;
        if (t > Gone) { c.Wind = -1; Array.Clear(c.H); return true; }
        if (t > Inhale && t < Blow) // a little snow gets sucked in
        { for (int k = 0; k < 2; k++) if (R() < dt * 40) { float x = from + c.Dir * (170 + 420 * R()); int j = c.Column(x); if (j >= 0 && j < c.H.Length) _crumbs.Add(new Crumb { X = x, Y = c.Box.T - c.H[j], VX = -c.Dir * 420, VY = -190 * R() - 60, Size = 2 + 2 * R(), Life = 0.6f }); } }
        if (t >= Blow && t < Leave)
        {
            float front = (t - Blow) / 2.0f * (width + 200);
            for (int j = 0; j < c.H.Length; j++)
            {
                float x = (c.First + j + 0.5f) * Cell, past = front - (x - from) * c.Dir; if (past < -110) continue;
                if (past < 0) { c.H[j] = Math.Min(c.H[j] + dt * 260, Math.Max(c.H[j], c.Most * 1.18f)); c.Seen[j] = Math.Max(c.Seen[j], 0.6f); continue; } // a wave rolls ahead of the blast
                float cut = Math.Min(c.H[j], dt * (300 + c.H[j] * 7)); c.H[j] -= cut;
                if (_crumbs.Count < MaxCrumbs && R() < cut * (c.Span > 2500 ? 0.09f : 0.16f))
                    _crumbs.Add(new Crumb { X = x, Y = c.Box.T - c.H[j] - 30 * R(), VX = c.Dir * (900 + 1300 * R()), VY = -120 - 480 * R(), Size = 2.5f + 4.4f * R(), Rot = R() * 6, Life = 1 + R() });
            }
        }
        else if (t >= Leave) Array.Clear(c.H);
        return true;
    }

    static bool Clear(Cap c) { int open = 0; foreach (bool o in c.Open) if (o) open++; return open >= c.Open.Length * 0.9f; }

    /// <summary>One cloud for all bars standing side by side: it comes in from the outer edge and blows through every screen.</summary>
    void Summon(Cap first, float dir)
    {
        var team = new List<Cap> { first }; float l = first.Box.L, r = first.Box.R;
        for (bool more = true; more;)
        {
            more = false;
            foreach (var c in _caps)
                if (c.Bar && c.Wind < 0 && !team.Contains(c) && Clear(c) && Math.Abs(c.Box.T - first.Box.T) < 200 && (Math.Abs(c.Box.L - r) < 4 || Math.Abs(c.Box.R - l) < 4))
                { team.Add(c); l = Math.Min(l, c.Box.L); r = Math.Max(r, c.Box.R); more = true; }
        }
        foreach (var c in team) { c.Wind = 0; c.Dir = dir; c.From = dir > 0 ? l : r; c.Span = r - l; if (_held == c) _held = null; }
    }

    /// <summary>
    /// The cartoon wind on this monitor: seconds since it began (negative if none), direction, taskbar top,
    /// distance from the cloud's edge to this monitor, total width it blows across.
    /// </summary>
    public (float Time, float Dir, float Y, float Offset, float Span) Blowing(RectangleF view)
    {
        foreach (var c in _caps)
            if (c.Wind >= 0 && c.Box.L < view.Right && c.Box.R > view.Left && c.Box.T < view.Bottom && c.Box.T > view.Top)
                return (c.Wind, c.Dir, c.Box.T - view.Y, c.Dir > 0 ? view.Left - c.From : c.From - view.Right, c.Span);
        return (-1, 1, 0, 0, 1920);
    }
    public void CallWind(float dir) { if (_caps.Exists(c => c.Wind >= 0)) return; if (_caps.Find(c => c.Bar && Clear(c)) is { } bar) Summon(bar, dir); }

    /// <summary>
    /// On a taskbar the mouse works like a hand: it moves snow ahead instead of destroying it, never digs below itself,
    /// and what goes over the end lands on the neighbouring monitor's bar if there is one.
    /// </summary>
    void Shovel(Cap c, int j, float weight, float y, int push, float force)
    {
        if (push == 0) return; float floor = Math.Max(0, c.Box.T - y - 16), loose = c.H[j] - floor; if (loose <= 0) return;
        float cut = Math.Min(loose, weight * (8 + loose * 1.6f)); c.H[j] -= cut;
        float tossed = cut * 0.04f * force;
        if (tossed > 0 && R() < tossed / 4.5f && _crumbs.Count < MaxCrumbs)
            _crumbs.Add(new Crumb { X = (c.First + j + R()) * Cell, Y = c.Box.T - c.H[j] - cut - 4, VX = push * (60 + 160 * R()), VY = -60 - 110 * R(), Size = 1.8f + 4 * R(), Rot = R() * 6, Life = 3, Snow = 4.5f });
        cut -= tossed; float most = c.Most * 1.6f;
        for (int to = j + push * 4; cut > 0; to += push)
        {
            if (to < 0 || to >= c.H.Length)
            {
                float x = push > 0 ? c.Box.R + 3 : c.Box.L - 3; var next = _caps.Find(o => o.Bar && o.Wind < 0 && x >= o.Box.L && x < o.Box.R && Math.Abs(o.Box.T - c.Box.T) < 200);
                if (next == null) return; c = next; to = push > 0 ? 0 : c.H.Length - 1;
            }
            float room = Math.Max(0, most - c.H[to]), put = Math.Min(room, cut); c.H[to] += put; cut -= put;
        }
    }

    /// <summary>
    /// The mouse as a soft brush. Each pass takes a thin layer; the faster the move, the bigger the bite.
    /// Part of the snow is pushed ahead, the rest flies off along the move.
    /// </summary>
    public void Brush(float x0, float y0, float x1, float y1, float dt)
    {
        const float Radius = 20, Step = 4; float dx = x1 - x0, dy = y1 - y0, way = MathF.Sqrt(dx * dx + dy * dy);
        if (dt <= 0 || way < 0.5f || way > 700) return; // longer means a program moved the cursor
        float speed = way / dt, touch = Math.Clamp((speed - 90) / 250, 0, 1), force = Math.Clamp((speed - 350) / 2000, 0, 1);
        if (touch <= 0) return; int push = MathF.Abs(dx) < way * 0.3f ? 0 : MathF.Sign(dx);
        int steps = Math.Max(1, (int)MathF.Ceiling(way / Step)); float each = way / steps / (Radius * 1.333f); // the weights of one full pass add up to 1
        foreach (var c in _caps)
            for (int s = 0; s < steps; s++)
            {
                float t = (s + 0.5f) / steps, x = x0 + dx * t, y = y0 + dy * t; if (c.Wind >= 0 || y < c.Box.T - c.Most * 1.6f - 32 || y > c.Box.T + 12) continue;
                for (int j = Math.Max(0, c.Column(x - Radius)); j <= Math.Min(c.H.Length - 1, c.Column(x + Radius)); j++)
                {
                    if (c.Seen[j] < 0.5f || c.H[j] < 0.2f || y < c.Box.T - c.H[j] - 12) continue;
                    float cx = (c.First + j + 0.5f) * Cell, near = 1 - (cx - x) * (cx - x) / (Radius * Radius); if (near <= 0) continue;
                    if (c.Bar) { Shovel(c, j, near * each * touch, y, push, force); continue; }
                    float cut = Math.Min(c.H[j], near * each * touch * (2.2f + 6 * force + Math.Min(c.H[j], 60) * (0.10f + 1.7f * force)));
                    c.H[j] -= cut; int to = j + push * 4;
                    if (push != 0 && to >= 0 && to < c.H.Length && c.Open[to]) c.H[to] = Math.Min(c.H[to] + cut * 0.15f, c.Most + 6);
                    if (_crumbs.Count < MaxCrumbs && R() < cut * 0.22f)
                        _crumbs.Add(new Crumb { X = cx + (R() - 0.5f) * Cell, Y = c.Box.T - c.H[j], VX = Math.Clamp(dx / dt * 0.12f, -260, 260) * (0.5f + R()), VY = -40 - 90 * R() * (0.3f + force), Size = 1.8f + 4.2f * R(), Rot = R() * 6, Life = 2.5f + R(), Snow = 4.5f });
                }
            }
    }

    /// <summary>True if a flake going from y0 to y1 lands on a cap; the spot grows a little.</summary>
    public bool Catch(float x, float y0, float y1, float size)
    {
        foreach (var c in _caps)
        {
            if (x < c.Box.L || x >= c.Box.R) continue; int j = c.Column(x); if (j < 0 || j >= c.H.Length || c.Seen[j] < 0.5f) continue;
            if (c.Wind >= 0) continue; float surface = c.Box.T - c.H[j]; if (y0 > surface || y1 < surface) continue;
            if (c.H[j] < Limit(c, j, 0)) c.H[j] += 0.05f * size; return true;
        }
        return false;
    }

    /// <summary>Visible snow height on a window, for tests.</summary>
    public float HeightAt(long id, float x)
    { var c = _caps.Find(q => q.Box.Id == id); if (c == null || x < c.Box.L || x >= c.Box.R) return 0; int j = c.Column(x); return c.Open[j] ? c.H[j] * c.Seen[j] : 0; }

    /// <summary>Two triangles per column pair, in the monitor's own pixels.</summary>
    public int Write(Span<CapVertex> to, RectangleF view, float opacity)
    {
        const float Rim = 2; int n = 0;
        foreach (var c in _caps)
        {
            var b = c.Box; if (b.R < view.Left || b.L > view.Right || b.T < view.Top || b.T - c.Most * 1.6f - 30 > view.Bottom) continue;
            float shake = c.Jolt * 9 * MathF.Sin(_clock * 55), hop = c.Jolt * 5 * MathF.Abs(MathF.Sin(_clock * 38));
            for (int j = 0; j + 1 < c.H.Length; j++)
            {
                if (n + 6 > to.Length) return n; if (c.Seen[j] <= 0 || c.Seen[j + 1] <= 0 || c.H[j] + c.H[j + 1] < 0.3f) continue;
                CapVertex V(int k, bool top)
                {
                    float h = c.H[k], x = k == 0 ? b.L : k == c.H.Length - 1 ? b.R : Math.Clamp((c.First + k + 0.5f) * Cell, b.L, b.R), sag = Math.Min(h * 0.28f, c.Bar ? 3 : 6) * Bumps((c.First + k) * 3 + 11);
                    float slope = c.H[Math.Min(k + 1, c.H.Length - 1)] - c.H[Math.Max(k - 1, 0)];
                    return new CapVertex { X = x - view.X + shake, Y = b.T - view.Y - hop + (top ? -h - Rim : sag + Rim), Depth = top ? -Rim : h + sag + Rim, Height = h + sag, Slope = slope / (2 * Cell), Alpha = opacity * c.Seen[k] * Math.Min(1, h / 1.5f) };
                }
                var a = V(j, true); var d = V(j, false); var e = V(j + 1, true); var f = V(j + 1, false);
                to[n++] = a; to[n++] = e; to[n++] = d; to[n++] = d; to[n++] = e; to[n++] = f;
            }
        }
        return n;
    }

    public int WriteCrumbs(Span<FlakeInstance> to, int n, RectangleF view, float opacity)
    {
        foreach (var p in _crumbs)
        {
            float x = p.X - view.X, y = p.Y - view.Y; if (n >= to.Length) break; if (x < -30 || y < -30 || x > view.Width + 30 || y > view.Height + 30) continue;
            to[n++] = new FlakeInstance { X = x, Y = y, Size = p.Size, Rot = p.Rot, VX = p.VX, VY = p.VY, Alpha = opacity * Math.Min(1, p.Life * 2) };
        }
        return n;
    }
}
