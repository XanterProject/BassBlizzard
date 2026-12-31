using System.Drawing;
namespace Snowfall.Core;

/// <summary>An unbroken upper edge of one shape: one y per pixel column, from X on.</summary>
public sealed record Ledge(byte Id, int X, List<int> Y);

/// <summary>Where snow can lie on one wallpaper and how deep. Built once per picture off the render threads, never changes.</summary>
public sealed class WallScene
{
    public const int Step = 3; public const float Tallest = 30;
    const int Reach = 4, Shortest = 36, Overhead = 60, Gap = 8, Lip = 6, Hollow = 40; // Hollow: the least depth of one that fills up

    public readonly ShapeMap Map; public readonly Rectangle Place; // the monitor in desktop pixels; everything else here is in its own pixels
    /// <summary>Columns of all ledges, back to front: Top is the smoothed line the snow stands on, Bottom the real edge, Sag how far it may hang over it.</summary>
    public readonly float[] X, Top, Bottom, Most, Sag; public readonly byte[] Id; public readonly int[] Chain;
    /// <summary>For snow that fills a hollow: which one (-1: none) and how much of the depth is the ordinary cover that lies there first.</summary>
    public readonly int[] Pool; public readonly float[] Cover; public readonly List<Basin> Basins = new();
    public int Count => X.Length;
    readonly int[] _start, _items; // columns by place across the screen, for flakes, clumps and the mouse

    public WallScene(ShapeMap map, Rectangle place)
    {
        Map = map; Place = place; var c = new List<(float x, float top, float bottom, float most, float sag, byte id, int chain, float cover, int pool)>(); int chain = 0;
        var bowls = map.Bowls.Select(b => (Bowl: b, Mask: b.Mask(map.Width, map.Height))).OrderBy(b => b.Bowl.Id).ToList(); if (bowls.Count > 0) { _marked = new short[map.Ids.Length]; foreach (var b in bowls) for (int i = 0; i < _marked.Length; i++) if (b.Mask[i]) _marked[i] = (short)(b.Bowl.Id + 1); }
        int done = 0; void Pour(int below) { for (; done < bowls.Count && bowls[done].Bowl.Id < below; done++) foreach (var p in bowls[done].Bowl.Parts(bowls[done].Mask, map.Width, map.Height)) Heap(bowls[done].Bowl, p, chain++, c); }
        foreach (var l in Trace(map).Where(l => l.Y.Count >= (Cut(l) ? Gap : Shortest)).OrderBy(l => l.Id)) { Pour(l.Id); if (Lay(l, chain, c)) chain++; }
        Pour(256); _marked = null;
        X = c.Select(q => q.x).ToArray(); Top = c.Select(q => q.top).ToArray(); Bottom = c.Select(q => q.bottom).ToArray(); Most = c.Select(q => q.most).ToArray(); Sag = c.Select(q => q.sag).ToArray(); Id = c.Select(q => q.id).ToArray(); Chain = c.Select(q => q.chain).ToArray(); Cover = c.Select(q => q.cover).ToArray(); Pool = c.Select(q => q.pool).ToArray();
        _start = new int[map.Width / Step + 2]; _items = new int[Count];
        foreach (float x in X) _start[Slot(x) + 1]++; for (int i = 1; i < _start.Length; i++) _start[i] += _start[i - 1];
        var fill = (int[])_start.Clone(); for (int i = 0; i < Count; i++) _items[fill[Slot(X[i])]++] = i;
    }

    short[]? _marked; // the front-most bowl marked by hand at a pixel, its id + 1: shapes up to that id get no other snow there

    void Heap(Bowl b, Bowl.Part p, int chain, List<(float, float, float, float, float, byte, int, float, int)> to)
    {
        var pool = new Basin(Basins.Count, p.L, p.R, (int)b.Level, (int)p.Columns.Max(c => c.Bottom), (int)b.Level, true); Basins.Add(pool);
        foreach (var c in p.Columns) to.Add((c.X, c.Top, c.Bottom, c.Most, 2, b.Id, chain, 0, pool.Id));
    }

    /// <summary>A ledge that goes on behind a shape in front: the piece in sight may be short. Objects of the foreground gather no snow by themselves.</summary>
    bool Cut(Ledge l)
    {
        if (Map.Kinds[l.Id - 1] == "foreground") return false; int a = l.X - 1, b = l.X + l.Y.Count;
        return a >= 0 && Map.Ids[l.Y[0] * Map.Width + a] > l.Id || b < Map.Width && Map.Ids[l.Y[^1] * Map.Width + b] > l.Id;
    }

    /// <summary>The ledge goes on behind an object of the foreground at this end. Its outline is drawn by hand and may be lower than the snow.</summary>
    bool Behind(Ledge l, int i, int way) { int x = l.X + i + way; return x >= 0 && x < Map.Width && Map.Ids[l.Y[i] * Map.Width + x] is var v && v > l.Id && Map.Kinds[v - 1] == "foreground"; }

    int Slot(float x) => Math.Clamp((int)(x / Step), 0, Map.Width / Step);
    /// <summary>All columns standing at x.</summary>
    public ReadOnlySpan<int> At(float x) { if (x < 0 || x >= Map.Width) return []; int s = Slot(x); return _items.AsSpan(_start[s], _start[s + 1] - _start[s]); }

    /// <summary>Joins the upper edge pixels of neighbouring columns into ledges.</summary>
    public static List<Ledge> Trace(ShapeMap map)
    {
        int w = map.Width, h = map.Height; var ids = map.Ids; var edges = new List<int>[w]; for (int x = 0; x < w; x++) edges[x] = new();
        for (int y = 1; y < h; y++)
        {
            var row = ids.AsSpan(y * w, w); var above = ids.AsSpan((y - 1) * w, w); if (row.SequenceEqual(above)) continue;
            for (int x = 0; x < w; x++) if (above[x] < row[x]) edges[x].Add(y);
        }
        var all = new List<Ledge>(); var last = new List<Ledge>(); var next = new List<Ledge>();
        for (int x = 0; x < w; x++)
        {
            int from = 0; next.Clear();
            foreach (int y in edges[x])
            {
                while (from < last.Count && last[from].Y[^1] < y - Reach) from++; // both lists run downwards
                int best = -1; byte id = ids[y * w + x];
                for (int k = from; k < last.Count && last[k].Y[^1] <= y + Reach; k++)
                    if (last[k].Id == id && last[k].X + last[k].Y.Count == x && (best < 0 || Math.Abs(last[k].Y[^1] - y) < Math.Abs(last[best].Y[^1] - y))) best = k;
                Ledge l; if (best >= 0) { l = last[best]; from = Math.Max(from, best + 1); } else all.Add(l = new Ledge(id, x, new()));
                next.Add(l); 
            }
            for (int k = 0; k < next.Count; k++) next[k].Y.Add(edges[x][k]);
            (last, next) = (next, last);
        }
        return Weld(map, all);
    }

    /// <summary>A line that passes behind an object of the foreground is one ledge: its hidden part runs straight from piece to piece.</summary>
    static List<Ledge> Weld(ShapeMap map, List<Ledge> all)
    {
        if (!map.Kinds.Contains("foreground")) return all; int w = map.Width; bool Front(int x, int y) => map.Ids[y * w + x] is var v && v > 0 && map.Kinds[v - 1] == "foreground";
        var res = new List<Ledge>(); var open = new List<Ledge>(); // all is in order of X
        foreach (var l in all)
        {
            if (map.Kinds[l.Id - 1] == "foreground" || l.Y.Count < 4) { res.Add(l); continue; } Ledge? best = null; double least = double.MaxValue;
            foreach (var a in open)
            {
                int end = a.X + a.Y.Count, gap = l.X - end; if (a.Id != l.Id || gap < 1) continue; int y0 = a.Y[^1], y1 = l.Y[0]; double off = Math.Abs(y1 - y0); if (off > 6 + gap * 0.5 || off + gap >= least) continue;
                bool hidden = true; for (int k = 0; hidden && k < gap; k++) { int x = end + k, y = y0 + (y1 - y0) * (k + 1) / (gap + 1); hidden = Front(x, y) && map.Ids[y * w + x] > l.Id; } if (hidden) { best = a; least = off + gap; }
            }
            if (best == null) { res.Add(l); open.Add(l); continue; }
            int from = best.Y[^1], to = l.Y[0], n = l.X - best.X - best.Y.Count; for (int k = 0; k < n; k++) best.Y.Add(from + (to - from) * (k + 1) / (n + 1)); best.Y.AddRange(l.Y);
        }
        return res;
    }

    /// <summary>Works out the depth along one ledge and adds its columns. False if it stays bare.</summary>
    bool Lay(Ledge l, int chain, List<(float, float, float, float, float, byte, int, float, int)> to)
    {
        int n = l.Y.Count, w = Map.Width, h = Map.Height; var ids = Map.Ids; var body = new int[n]; var room = new float[n];
        for (int i = 0; i < n; i++)
        {
            int x = l.X + i, y = l.Y[i], k = 1; while (k < 16 && y + k < h && ids[(y + k) * w + x] == l.Id) k++; body[i] = y + k >= h || ids[y * w + x] != l.Id ? 16 : k; // hidden parts are as thick as any
            k = 1; while (k < Overhead && y - k >= 0 && ids[(y - k) * w + x] != l.Id) k++; room[i] = k == Overhead || y - k < 0 ? Tallest : (k - 1) * 0.55f;
        }
        if (_marked != null) for (int i = 0; i < n; i++) if (_marked[(l.Y[i] - 1) * w + l.X + i] > l.Id) room[i] = 0;
        int thick = body.Order().ElementAt(n / 2); bool cut = n < Shortest + (thick < 14 ? 28 : 0); if (cut && (thick < 10 || !Cut(l))) return false; // slices of a glitch are thin and short
        var line = Smooth(l.Y.Select(y => (float)y).ToArray(), 8); var deep = new float[n]; uint seed = (uint)(l.X * 31 + l.Y[0] * 17 + l.Id);
        bool behindL = Behind(l, 0, -1), behindR = Behind(l, n - 1, 1); float left = behindL ? 0 : End(l, 0, -1), right = behindR ? 0 : End(l, n - 1, 1); int size = behindL || behindR ? Math.Max(n, 160) : cut ? Math.Max(n, 100) : n;
        for (int i = 0; i < n; i++)
        {
            float slope = MathF.Abs(line[Math.Min(n - 1, i + 5)] - line[Math.Max(0, i - 5)]) / Math.Max(1, Math.Min(n - 1, i + 5) - Math.Max(0, i - 5));
            float round = Math.Min(Round(i, left), Round(n - 1 - i, right)), x = l.X + i;
            float bumps = 0.80f + 0.12f * MathF.Sin(x * 0.021f + seed) + 0.08f * MathF.Sin(x * 0.053f + seed * 2.3f);
            deep[i] = Math.Min(Math.Min(Tallest, 5 + size * 0.12f) * bumps * Math.Clamp(1.25f - slope * 0.95f, 0, 1) * round * Math.Clamp((body[i] - 1) / 6f, 0, 1), room[i]);
        }
        deep = Smooth(Smooth(deep, 5), 5); var pools = Fill(l); if (deep.Max() < 2 && pools.Count == 0) return false;
        // an object hides all snow behind it, even where its outline is lower than the snow: only a small rounded edge reaches in
        var away = new int[n]; bool Seen(int i) => ids[l.Y[i] * w + l.X + i] == l.Id; for (int i = 0, d = 99; i < n; i++) away[i] = d = Seen(i) ? 0 : d + 1; for (int i = n - 1, d = 99; i >= 0; i--) away[i] = Math.Min(away[i], d = Seen(i) ? 0 : d + 1);
        void Column(int i, float x, float part = 1)
        {
            if (away[i] > 0) part = away[i] >= Lip ? 0 : MathF.Sqrt(1 - away[i] * away[i] / (float)(Lip * Lip));
            float low = l.Y[i]; for (int k = Math.Max(0, i - 1); k <= Math.Min(n - 1, i + 1); k++) low = Math.Max(low, l.Y[k]);
            bool cup = pools.Exists(p => p.Cup); float cover = cup || deep[i] < 0.05f ? 0 : Math.Min(deep[i], room[i]), most = cover; int pool = -1; // the walls of a cup stay bare until the heap reaches them
            foreach (var p in pools) if (x > p.L && x < p.R) { float full = Math.Min(line[i] - p.Surface(x), Free(l.X + i, l.Y[i], l.Id)); if (full > most) { most = full; pool = p.Id; } }
            to.Add((x, line[i], low, most * part, Math.Min(4, body[i] * 0.5f), l.Id, chain, cover * part, pool));
        }
        // a hollow gets wider above the ends of the ledge, where its walls are too steep for one
        List<(float, float, float, float, float, byte, int, float, int)> Wall(int i, int way)
        {
            var res = new List<(float, float, float, float, float, byte, int, float, int)>(); int x = l.X + i, near = l.Y[i];
            foreach (var p in pools)
            {
                if (x <= p.L || x >= p.R || p.Surface(x) >= near) continue;
                for (x += way; x > p.L && x < p.R; x += way) { int y = Floor(x, p.Level, p.Bottom, l.Id); if (y < 0 || y > near + 2) break; res.Add((x + 0.5f, y, near, Math.Max(0, Math.Min(y - p.Surface(x), Free(x, y, l.Id))), 2, l.Id, chain, 0, p.Id)); near = y; }
                if (res.Count > 0) { var e = res[^1]; e.Item1 += way * 1.5f; res.Add(e); } break;
            }
            return res;
        }
        var before = Wall(0, -1); var after = Wall(n - 1, 1); before.Reverse(); to.AddRange(before);
        if (behindL && before.Count == 0) { Column(0, l.X - 6, 0); Column(0, l.X - 3, 0.87f); } // runs out behind the object
        else if (left == 0 && before.Count == 0) Column(0, l.X - 2); // a little behind the wall; the shape in front covers it
        Column(0, l.X); for (int x = (l.X / Step + 1) * Step + Step / 2; x < l.X + n - 1; x += Step) Column(x - l.X, x + 0.5f);
        Column(n - 1, l.X + n); if (behindR && after.Count == 0) { Column(n - 1, l.X + n + 3, 0.87f); Column(n - 1, l.X + n + 6, 0); } else if (right == 0 && after.Count == 0) Column(n - 1, l.X + n + 2); to.AddRange(after);
        return true;
    }

    /// <summary>A filled hollow: its walls at the height of the snow, that height, its deepest point and its top. A cup has walls too steep to carry snow, so it fills as a heap from the middle.</summary>
    public sealed record Basin(int Id, int L, int R, int Level, int Bottom, int Top, bool Cup)
    {
        /// <summary>The finished snow: level at the walls, a low uneven mound between them.</summary>
        public float Surface(float x) { float u = (2 * x - L - R) / (R - L), hill = Math.Max(0, 1 - u * u); return Level - hill * (Math.Min(26, (R - L) * 0.07f) + 1.6f * MathF.Sin(x * 0.045f + Id) + MathF.Sin(x * 0.11f + Id * 2)); }
    }

    /// <summary>Hollows over this ledge that its own shape closes on the left, on the right and below. Snow fills about half of their depth.</summary>
    List<Basin> Fill(Ledge l)
    {
        int w = Map.Width, n = l.Y.Count; var ids = Map.Ids; var found = new List<Basin>(); var lows = new List<int>();
        for (int i = 0; i < n; i++) { bool low = true; for (int k = Math.Max(0, i - 10); low && k <= Math.Min(n - 1, i + 10); k++) low = l.Y[k] < l.Y[i] || l.Y[k] == l.Y[i] && k >= i; if (low) lows.Add(i); }
        foreach (int i in lows.OrderByDescending(i => l.Y[i]))
        {
            int at = l.X + i, bottom = l.Y[i], a = at, b = at; if (found.Exists(p => at > p.L && at < p.R) || _marked != null && _marked[(bottom - 1) * w + at] > l.Id) continue; var rows = new List<(int L, int R)>();
            for (int y = bottom - 1; y >= 0; y--) // upwards, from wall to wall, as long as there are both
            {
                int o = y * w;
                if (ids[o + a] == l.Id) while (a < b && ids[o + a] == l.Id) a++; else while (a > 0 && ids[o + a - 1] != l.Id) a--;
                if (ids[o + b] == l.Id) while (b > a && ids[o + b] == l.Id) b--; else while (b < w - 1 && ids[o + b + 1] != l.Id) b++;
                if (a == 0 || b == w - 1 || a >= b && ids[o + a] == l.Id) break; rows.Add((a - 1, b + 1));
            }
            if (rows.Count < Hollow) continue;
            foreach (float part in new[] { 0.46f, 0.32f, 0.2f })
            {
                int up = (int)Math.Min(rows.Count * part, Map.Height * 0.4f); var (L, R) = rows[up - 1]; int level = bottom - up; if (R - L < Shortest || R - L > w * 0.6f || rows.Count < (R - L) * 0.12f) continue;
                bool tight = true; for (int x = L + 1; tight && x < R; x++) tight = Floor(x, level, bottom, l.Id) != Leak; if (!tight) continue;
                var basin = new Basin(Basins.Count, L, R, level, bottom, bottom - rows.Count, L < l.X && R >= l.X + n); Basins.Add(basin); found.Add(basin); break;
            }
        }
        return found;
    }

    const int Leak = -2;
    /// <summary>The first pixel of the shape below a place; -1 if a shape in front hides it, Leak if there is none down to the bottom.</summary>
    int Floor(int x, int y, int bottom, byte id)
    {
        bool hidden = false; for (; y <= Math.Min(bottom + 2, Map.Height - 1); y++) { byte v = Map.Ids[y * Map.Width + x]; if (v == id) return y; hidden = v > id; }
        return hidden ? -1 : Leak;
    }

    /// <summary>Free height over a pixel up to the next part of the same shape.</summary>
    float Free(int x, int y, byte id) { int k = 1; while (y - k >= 0 && Map.Ids[(y - k) * Map.Width + x] != id) k++; return y - k < 0 ? 9999 : k - 1; }

    static float Round(int away, float over) { if (away >= over) return 1; float t = 1 - away / over; return MathF.Sqrt(1 - t * t); }

    /// <summary>Over how many pixels the snow runs out at this end; 0 where it leans on something taller or leaves the picture.</summary>
    float End(Ledge l, int i, int way)
    {
        int x = l.X + i + way, y = l.Y[i], w = Map.Width; if (x < 0 || x >= w) return 0; int wall = 0, ahead = Math.Clamp(x + way, 0, w - 1);
        for (int k = 1; k <= 14 && y - k >= 0; k++) if (Map.Ids[(y - k) * w + ahead] >= l.Id) wall++;
        return wall >= 11 ? 0 : Math.Min(Map.Ids[y * w + x] > l.Id ? 18 : 40, l.Y.Count / 2f);
    }

    static float[] Smooth(float[] v, int r)
    {
        int n = v.Length; var res = new float[n]; float sum = 0; for (int k = -r; k <= r; k++) sum += v[Math.Clamp(k, 0, n - 1)];
        for (int i = 0; i < n; i++) { res[i] = sum / (2 * r + 1); sum += v[Math.Min(n - 1, i + r + 1)] - v[Math.Max(0, i - r)]; }
        return res;
    }
}
