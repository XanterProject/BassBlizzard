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
        public float Wind = -1, Dir = 1, From, Span, Jolt, Thump, Hop, HopAge = 1; public bool Bar => Box.Drift > 0; public float Most => Bar ? Box.Drift : Tallest;
        public int Column(float x) => (int)MathF.Floor(x / Cell) - First;
    }
    struct Crumb { public float X, Y, VX, VY, Size, Rot, Life, Snow; } // Snow: what it adds where it lands, in column pixels

    readonly List<Cap> _caps = new(); readonly List<Crumb> _crumbs = new(); readonly Random _rng;
    public SnowCaps(int seed = 0) => _rng = seed == 0 ? new Random() : new Random(seed);

    /// <summary>For the sounds: what happened to the snow since the last call. Places are desktop pixels.</summary>
    public Heard TakeHeard() { var h = _heard; _heard = default; return h; }
    Heard _heard;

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
            if (c.H[j] > 0.6f) { _heard.Fell += c.H[j]; _heard.FellAt = (c.Box.L + c.Box.R) / 2f; }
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
        Settle(Math.Clamp((int)MathF.Round(dt * 400), 1, 12));
        float rate = (0.10f + 0.22f * storm) * strength * dt;
        foreach (var c in _caps)
        {
            var h = c.H; c.Jolt = Math.Max(0, c.Jolt - dt * 2.5f); c.Thump = Math.Max(0, c.Thump - dt * 4); c.HopAge += dt;
            if (c.Bar && Gale(c, dt, calm)) continue;
            for (int j = 0; j < h.Length; j++)
            {
                c.Seen[j] = Math.Clamp(c.Seen[j] + (c.Open[j] ? dt * 2.5f : 0), 0, 1);
                float top = Limit(c, j, storm);
                if (c.Open[j] && h[j] < top) h[j] += rate * (c.Bar ? 1.6f : 1) * (0.6f + 0.8f * Bumps(c.First + j)) * Math.Min(1, (top - h[j]) / 6 + 0.05f);
                else if (h[j] > top && !c.Bar) h[j] = Math.Max(top, h[j] - 6 * dt);
            }
            if (c.Thump > 0.05f) Gather(c, dt);
            float spread = Math.Min(0.24f, dt * 1.5f), prev = h[0]; // loose snow slumps into smooth hills
            if (c.Bar) // what leaves one column enters the next, also across the seam of two monitors: nothing gets lost at the ends
            {
                float flow = 0; for (int j = 0; j + 1 < h.Length; j++) { float next = (h[j] - h[j + 1]) * spread; h[j] += flow - next; flow = next; }
                h[^1] += flow; if (Beside(c, 1) is { } o) { float over = Math.Clamp((h[^1] + o.Box.T - c.Box.T - o.H[0]) * spread, -o.H[0], h[^1]); h[^1] -= over; o.H[0] += over; }
            }
            else for (int j = 1; j + 1 < h.Length; j++) { float now = h[j]; h[j] += (prev + h[j + 1] - 2 * now) * spread; prev = now; }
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

    bool Land(in Crumb p) => Receive(p.X, p.Y, p.Snow);
    /// <summary>True if a clump at this place has reached the snow on a taskbar; the drift there grows by it.</summary>
    internal bool Receive(float x, float y, float snow)
    {
        foreach (var c in _caps)
        {
            if (!c.Bar || c.Wind >= 0 || x < c.Box.L || x >= c.Box.R || y > c.Box.B) continue;
            int j = Math.Clamp(c.Column(x), 0, c.H.Length - 1); if (y < c.Box.T - c.H[j]) continue;
            float w = 0; for (int k = -4; k <= 4; k++) w += 5 - Math.Abs(k);
            for (int k = -4; k <= 4; k++) { int at = Math.Clamp(j + k, 0, c.H.Length - 1); if (c.H[at] < c.Most * Heaped) c.H[at] += snow * (5 - Math.Abs(k)) / w; }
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

    // Like sand on a singing plate (Chladni figures): the snow stands in a wave, and creeps to the places that keep still.
    // The spacing jumps between a few sizes, as it does on a real plate.
    static readonly float[] Spacings = [66, 96, 138, 192, 258]; int _mode = 2; float _modeFor;
    /// <summary>Distance between mounds in pixels.</summary>
    public float Spacing => Spacings[_mode];
    public void Tune(float hertz, float dt)
    {
        if (hertz <= 0) return; float want = 9500 / hertz; int best = 0;
        for (int i = 1; i < Spacings.Length; i++) if (MathF.Abs(MathF.Log(Spacings[i] / want)) < MathF.Abs(MathF.Log(Spacings[best] / want))) best = i;
        _modeFor = best == _mode ? 0 : _modeFor + dt; if (_modeFor > 1.5f) { _mode = best; _modeFor = 0; }
    }
    const float HopTime = 0.26f;
    float Phase(int column) => (column + 0.5f) * Cell / Spacing * MathF.PI;

    void Gather(Cap c, float dt)
    {
        float give = Math.Min(1.5f, (c.Bar ? 70 : 30) * c.Thump * dt); var h = c.H;
        for (int j = 0; j + 1 < h.Length; j++) Creep(ref h[j], ref h[j + 1], c.First + j);
        if (c.Bar && Beside(c, 1) is { } o) Creep(ref h[^1], ref o.H[0], c.First + h.Length - 1);

        void Creep(ref float a, ref float b, int column)
        {
            float q = give * MathF.Sin(2 * Phase(column) + MathF.PI * Cell / Spacing); // still places are where cos(phase) = 0
            if (q > 0) { q = Math.Min(a * 0.2f, q * Math.Min(1, a / 12)); a -= q; b += q; }
            else { q = Math.Min(b * 0.2f, -q * Math.Min(1, b / 12)); b -= q; a += q; }
        }
    }

    /// <summary>A bass hit: a standing wave shakes the snow, powder jumps off the tops, steep slopes slump.</summary>
    public void Bump(float strength)
    {
        strength = Math.Clamp(strength, 0, 1);
        foreach (var c in _caps)
        {
            if (c.Wind >= 0) continue; c.Thump = Math.Max(c.Thump, strength); if (c.HopAge > HopTime * 0.8f) { c.Hop = strength; c.HopAge = 0; }
            for (int n = (int)(c.H.Length * strength * (c.Bar ? 0.05f : 0.03f) + R()); n > 0 && _crumbs.Count < MaxCrumbs / 2; n--)
            {
                int j = _rng.Next(c.H.Length); if (c.H[j] < 5 || c.Seen[j] < 0.9f) continue;
                int l = Math.Max(0, j - 4), r = Math.Min(c.H.Length - 1, j + 4); for (int k = l; k <= r; k++) c.H[k] -= Math.Min(c.H[k], 0.8f / (r - l + 1)); // a thin layer, not a pit
                _crumbs.Add(new Crumb { X = (c.First + j + R()) * Cell, Y = c.Box.T - c.H[j] - 4, VX = (R() - 0.5f) * 90, VY = -(90 + 170 * R()) * (0.4f + 0.6f * strength), Size = 1.5f + 2.4f * R(), Rot = R() * 6, Life = 2, Snow = 0.8f });
            }
        }
    }

    void Shake(Cap c)
    {
        c.Jolt = 1; float sum = 0;
        for (int j = 0; j < c.H.Length; j++)
        {
            float cut = c.H[j] * (0.18f + 0.18f * Bumps(c.First + j + (int)(_clock * 40))) + 1; cut = Math.Min(cut, c.H[j]); c.H[j] -= cut; sum += c.H[j];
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
                if (past < 0) { c.H[j] = Math.Min(c.H[j] + dt * 260, Math.Max(c.H[j], c.Most * 1.18f)); if (c.Open[j]) c.Seen[j] = Math.Max(c.Seen[j], 0.6f); continue; } // a wave rolls ahead of the blast
                float cut = Math.Min(c.H[j], dt * (300 + c.H[j] * 7)); c.H[j] -= cut;
                if (c.Open[j] && _crumbs.Count < MaxCrumbs && R() < cut * (c.Span > 2500 ? 0.09f : 0.16f))
                    _crumbs.Add(new Crumb { X = x, Y = c.Box.T - c.H[j] - 30 * R(), VX = c.Dir * (900 + 1300 * R()), VY = -120 - 480 * R(), Size = 2.5f + 4.4f * R(), Rot = R() * 6, Life = 1 + R() });
            }
        }
        else if (t >= Leave) Array.Clear(c.H);
        return true;
    }

    static bool Clear(Cap c) { int open = 0; foreach (bool o in c.Open) if (o) open++; return open >= c.Open.Length * 0.5f; } // a menu or the Start panel may cover a part, a fullscreen film covers all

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
    /// <summary>The same wind for the falling flakes: the mouth of the cloud in desktop pixels.</summary>
    public Breath Breathing()
    {
        foreach (var c in _caps)
        {
            if (c.Wind < 0) continue; float x = c.From + c.Dir * (c.Wind < Blow ? 182 : 270); if (x < c.Box.L || x >= c.Box.R) continue;
            return new Breath(c.Wind, x, c.Box.T - 276, c.Dir, c.Span);
        }
        return Breath.None;
    }

    /// <summary>The parts of taskbars that can be seen.</summary>
    public List<Shelf> Shelves()
    {
        var res = new List<Shelf>();
        foreach (var c in _caps)
        {
            if (!c.Bar) continue; int from = -1;
            for (int j = 0; j <= c.Open.Length; j++)
            {
                bool open = j < c.Open.Length && c.Open[j]; if (open && from < 0) from = j; if (open || from < 0) continue;
                res.Add(new Shelf(Math.Max(c.Box.L, (c.First + from) * Cell), Math.Min(c.Box.R, (c.First + j) * Cell), c.Box.T, c.Box.B)); from = -1;
            }
        }
        return res;
    }
    public void CallWind(float dir) { if (_caps.Exists(c => c.Wind >= 0)) return; if (_caps.Find(c => c.Bar && Clear(c)) is { } bar) Summon(bar, dir); }

    /// <summary>Top of the taskbar whose snow the mouse can dig here, or null. Inside is true once the shovel is out, so it does not flicker at the border.</summary>
    public float? Diggable(float x, float y, bool inside)
    {
        float extra = inside ? 26 : 4;
        foreach (var c in _caps)
        {
            if (!c.Bar || c.Wind >= 0 || x < c.Box.L || x >= c.Box.R || y > c.Box.T + 12) continue;
            float high = 0; for (int j = Math.Max(0, c.Column(x - Palm)); j <= Math.Min(c.H.Length - 1, c.Column(x + Palm)); j++) if (c.Seen[j] > 0.5f) high = Math.Max(high, c.H[j]);
            if (high > (inside ? 4 : 10) && y > c.Box.T - high - extra) return c.Box.T;
        }
        return null;
    }

    /// <summary>The bar standing right beside this one, if any.</summary>
    Cap? Beside(Cap c, int side) => _caps.Find(o => o.Bar && o != c && o.Wind < 0 && Math.Abs(side > 0 ? o.Box.L - c.Box.R : o.Box.R - c.Box.L) < 4 && Math.Abs(o.Box.T - c.Box.T) < 200);

    /// <summary>
    /// The shovel takes the snow it touches onto itself; what lies above sinks down. The fuller it is, the less it takes.
    /// </summary>
    void Scoop(Cap c, float x, float y, float share)
    {
        float fill = Load / Full; share *= Bite * (1 - fill * fill * fill);
        for (int j = Math.Max(0, c.Column(x - Palm)); j <= Math.Min(c.H.Length - 1, c.Column(x + Palm)) && Load < Full; j++)
        {
            float off = ((c.First + j + 0.5f) * Cell - x) / Palm, near = 1 - off * off; if (near <= 0 || c.Seen[j] < 0.5f) continue;
            float half = Palm * MathF.Sqrt(near), low = c.Box.T - y - half, high = c.Box.T - y + half; if (low < 14) low = 0;
            float cut = Math.Min((Math.Min(c.H[j], high) - low) * Math.Min(1, near * share), Full - Load); if (cut <= 0) continue;
            c.H[j] -= cut; Load += cut; _heard.Dug += cut; _heard.DugAt = x;
        }
    }

    // The shovel at the mouse. Load is the snow lying on it, in column pixels.
    public const float Full = 1000; public float Load { get; private set; }
    public float ToolX { get; private set; } public float ToolY { get; private set; }
    public float ToolTurn { get; private set; } = 1; public float ToolAlpha { get; private set; }
    float _way = 1, _back, _speed, _still;

    /// <summary>
    /// Moves the shovel, once per frame after Brush. It appears over the snow of a taskbar and carries its load anywhere.
    /// A turn of the mouse throws the load on, a stop lets it slide off.
    /// </summary>
    public void Carry(float x, float y, float dt, bool on)
    {
        float dx = x - ToolX, way = MathF.Sqrt(dx * dx + (y - _mouseY) * (y - _mouseY)); _mouseY = y; if (ToolAlpha <= 0 || way > 700) dx = way = 0;
        ToolX = x; float? top = on && _held == null ? Diggable(x, y, ToolAlpha > 0) : null;
        ToolAlpha = Math.Clamp(ToolAlpha + (top != null || Load > 1 ? dt / 0.12f : -dt / 0.2f), 0, 1);
        var under = _caps.Find(c => c.Bar && x >= c.Box.L && x < c.Box.R && Math.Abs(c.Box.T - y) < 400); ToolY = under != null ? Math.Min(y, under.Box.T - 24) : y;
        if (dx * _way >= 0) { _back = 0; _speed += (MathF.Abs(dx) / Math.Max(dt, 0.001f) - _speed) * (1 - MathF.Exp(-dt / 0.06f)); }
        else if ((_back += MathF.Abs(dx)) > 18) { Drop(Load, _speed); _way = -_way; _back = _speed = 0; }
        _still = way / Math.Max(dt, 0.001f) < 60 ? _still + dt : 0;
        if (!on || _held != null) Drop(Load, 0); else if (_still > 0.45f) Drop(Full * 1.8f * dt, 0);
        ToolTurn += (_way - ToolTurn) * (1 - MathF.Exp(-dt / 0.05f));
    }
    float _mouseY;

    /// <summary>Snow leaves the shovel as clumps that fall and lie down where they land.</summary>
    void Drop(float amount, float speed)
    {
        amount = Math.Min(amount, Load); if (amount <= 0) return; if (Load - amount < 2) amount = Load; Load -= amount; _heard.DugAt = ToolX; if (speed > 0) _heard.Thrown += amount / Full; else _heard.Poured += amount;
        int n = Math.Clamp((int)(amount / 6), 1, 130); float along = Math.Clamp(speed * 0.6f, 0, 800);
        for (int i = 0; i < n; i++)
        {
            float x = ToolX + _way * (6 + 50 * R()), y = ToolY - 6 - 40 * R() * Math.Min(1, (Load + amount) / Full);
            var bar = _caps.Find(c => c.Bar && x >= c.Box.L && x < c.Box.R); // start above the snow, or the clumps get stuck in it
            if (bar != null && y > bar.Box.T - 400) y = Math.Min(y, bar.Box.T - bar.H[Math.Clamp(bar.Column(x), 0, bar.H.Length - 1)] - 5 - 20 * R());
            _crumbs.Add(new Crumb { X = x, Y = y, VX = _way * (20 + along * (0.6f + 0.7f * R())), VY = -(along * 0.55f + 30) * (0.4f + 0.6f * R()), Size = 2.6f + 4 * R(), Rot = R() * 6, Life = 3.5f, Snow = amount / n });
        }
    }

    /// <summary>Loose snow cannot stand steeper than about 35 degrees: the rest slides down, also onto the next monitor.</summary>
    void Settle(int passes)
    {
        for (int p = 0; p < passes; p++)
        {
            _flip = !_flip;
            foreach (var c in _caps)
            {
                if (!c.Bar || c.Wind >= 0) continue; var h = c.H; float loose = 1 - 0.25f * c.Thump; // a shaken slope is less steep
                for (int i = 0; i + 1 < h.Length; i++) { int j = _flip ? i : h.Length - 2 - i; Slide(ref h[j], ref h[j + 1], 0, loose * Rough[(c.First + j) & 4095]); }
                if (Beside(c, 1) is { } o) Slide(ref h[^1], ref o.H[0], o.Box.T - c.Box.T, 4);
            }
        }
    }
    static void Slide(ref float a, ref float b, float drop, float most)
    {
        float d = a + drop - b; // drop: how much lower the second bar lies
        if (d > most) { float m = Math.Min(a, (d - most) * 0.45f); a -= m; b += m; } else if (d < -most) { float m = Math.Min(b, (-d - most) * 0.45f); b -= m; a += m; }
    }
    bool _flip; const float Palm = 38, Heaped = 3; // Heaped: far above what slopes allow, only a safety limit
    const float Bite = 0.7f;
    static readonly float[] Rough = Enumerable.Range(0, 4096).Select(i => 3.6f + 1.2f * Bumps(i * 2)).ToArray();

    /// <summary>
    /// The mouse as a soft brush. Each pass takes a thin layer; the faster the move, the bigger the bite.
    /// Part of the snow is pushed ahead, the rest flies off along the move.
    /// </summary>
    public void Brush(float x0, float y0, float x1, float y1, float dt, bool shovel = true)
    {
        const float Radius = 20, Step = 4; float dx = x1 - x0, dy = y1 - y0, way = MathF.Sqrt(dx * dx + dy * dy);
        if (dt <= 0 || way < 0.5f || way > 700) return; // longer means a program moved the cursor
        float speed = way / dt, touch = Math.Clamp((speed - 90) / 250, 0, 1), force = Math.Clamp((speed - 350) / 2000, 0, 1);
        if (touch <= 0) return; int push = MathF.Abs(dx) < way * 0.3f ? 0 : MathF.Sign(dx);
        int steps = Math.Max(1, (int)MathF.Ceiling(way / Step)); float each = way / steps / (Radius * 1.333f); // the weights of one full pass add up to 1
        foreach (var c in _caps)
            for (int s = 0; s < steps; s++)
            {
                float t = (s + 0.5f) / steps, x = x0 + dx * t, y = y0 + dy * t; if (c.Wind >= 0 || y < c.Box.T - c.Most * Heaped - 32 || y > c.Box.T + 12) continue;
                if (c.Bar) { if (shovel && x >= c.Box.L - Palm && x < c.Box.R + Palm) { Scoop(c, x, y, each * Radius / Palm * touch); Settle(2); } continue; }
                for (int j = Math.Max(0, c.Column(x - Radius)); j <= Math.Min(c.H.Length - 1, c.Column(x + Radius)); j++)
                {
                    if (c.Seen[j] < 0.5f || c.H[j] < 0.2f || y < c.Box.T - c.H[j] - 12) continue;
                    float cx = (c.First + j + 0.5f) * Cell, near = 1 - (cx - x) * (cx - x) / (Radius * Radius); if (near <= 0) continue;
                    float cut = Math.Min(c.H[j], near * each * touch * (2.2f + 6 * force + Math.Min(c.H[j], 60) * (0.10f + 1.7f * force)));
                    c.H[j] -= cut; _heard.Dug += cut; _heard.DugAt = cx; int to = j + push * (2 + _rng.Next(6)); // spread out, or the snow lines up in spikes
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
            var b = c.Box; if (b.R < view.Left || b.L > view.Right || b.T < view.Top || b.T - c.Most * Heaped - 30 > view.Bottom) continue;
            float shake = c.Jolt * 9 * MathF.Sin(_clock * 55), hop = c.Jolt * 5 * MathF.Abs(MathF.Sin(_clock * 38));
            for (int j = 0; j + 1 < c.H.Length; j++)
            {
                if (n + 6 > to.Length) return n; if (c.Seen[j] <= 0 || c.Seen[j + 1] <= 0 || c.H[j] + c.H[j + 1] < 0.3f) continue;
                CapVertex V(int k, bool top)
                {
                    float h = c.H[k], x = k == 0 ? b.L : k == c.H.Length - 1 ? b.R : Math.Clamp((c.First + k + 0.5f) * Cell, b.L, b.R), sag = Math.Min(h * 0.28f, c.Bar ? 3 : 6) * Bumps((c.First + k) * 3 + 11);
                    float still = MathF.Sin(Phase(c.First + k)), wave = c.HopAge >= HopTime ? 0 : c.Hop * Math.Min(8, h * 0.35f) * MathF.Sin(MathF.PI * c.HopAge / HopTime) * (0.55f + 0.45f * still * still); // one soft hop, the mounds highest
                    int span = c.Bar ? 5 : 1; float slope = (c.H[Math.Min(k + span, c.H.Length - 1)] - c.H[Math.Max(k - span, 0)]) / span; // wide: soft light on big heaps
                    return new CapVertex { X = x - view.X + shake, Y = b.T - view.Y - hop + (top ? -h - Rim - wave : sag + Rim), Depth = top ? -Rim : h + sag + Rim, Height = h + sag + (top ? wave : 0), Slope = slope / (2 * Cell), Alpha = opacity * c.Seen[k] * Math.Min(1, h / 1.5f) };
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
