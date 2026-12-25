using System.Drawing;
namespace Snowfall.Core;

/// <summary>An unbroken upper edge of one shape: one y per pixel column, from X on.</summary>
public sealed record Ledge(byte Id, int X, List<int> Y);

/// <summary>Where snow can lie on one wallpaper and how deep. Built once per picture off the render threads, never changes.</summary>
public sealed class WallScene
{
    public const int Step = 3; public const float Tallest = 30;
    const int Reach = 4, Shortest = 36, Overhead = 60;

    public readonly ShapeMap Map; public readonly Rectangle Place; // the monitor in desktop pixels; everything else here is in its own pixels
    /// <summary>Columns of all ledges, back to front: Top is the smoothed line the snow stands on, Bottom the real edge, Sag how far it may hang over it.</summary>
    public readonly float[] X, Top, Bottom, Most, Sag; public readonly byte[] Id; public readonly int[] Chain;
    public int Count => X.Length;
    readonly int[] _start, _items; // columns by place across the screen, for flakes, clumps and the mouse

    public WallScene(ShapeMap map, Rectangle place)
    {
        Map = map; Place = place; var c = new List<(float x, float top, float bottom, float most, float sag, byte id, int chain)>(); int chain = 0;
        foreach (var l in Trace(map).Where(l => l.Y.Count >= Shortest).OrderBy(l => l.Id)) if (Lay(l, chain, c)) chain++;
        X = c.Select(q => q.x).ToArray(); Top = c.Select(q => q.top).ToArray(); Bottom = c.Select(q => q.bottom).ToArray(); Most = c.Select(q => q.most).ToArray(); Sag = c.Select(q => q.sag).ToArray(); Id = c.Select(q => q.id).ToArray(); Chain = c.Select(q => q.chain).ToArray();
        _start = new int[map.Width / Step + 2]; _items = new int[Count];
        foreach (float x in X) _start[Slot(x) + 1]++; for (int i = 1; i < _start.Length; i++) _start[i] += _start[i - 1];
        var fill = (int[])_start.Clone(); for (int i = 0; i < Count; i++) _items[fill[Slot(X[i])]++] = i;
    }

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
        return all;
    }

    /// <summary>Works out the depth along one ledge and adds its columns. False if it stays bare.</summary>
    bool Lay(Ledge l, int chain, List<(float, float, float, float, float, byte, int)> to)
    {
        int n = l.Y.Count, w = Map.Width, h = Map.Height; var ids = Map.Ids; var body = new int[n]; var room = new float[n];
        for (int i = 0; i < n; i++)
        {
            int x = l.X + i, y = l.Y[i], k = 1; while (k < 16 && y + k < h && ids[(y + k) * w + x] == l.Id) k++; body[i] = y + k >= h ? 16 : k;
            k = 1; while (k < Overhead && y - k >= 0 && ids[(y - k) * w + x] != l.Id) k++; room[i] = k == Overhead || y - k < 0 ? Tallest : (k - 1) * 0.55f;
        }
        int thick = body.Order().ElementAt(n / 2); if (n < Shortest + (thick < 14 ? 28 : 0)) return false; // slices of a glitch are thin and short
        var line = Smooth(l.Y.Select(y => (float)y).ToArray(), 8); var deep = new float[n]; uint seed = (uint)(l.X * 31 + l.Y[0] * 17 + l.Id);
        float left = End(l, 0, -1), right = End(l, n - 1, 1);
        for (int i = 0; i < n; i++)
        {
            float slope = MathF.Abs(line[Math.Min(n - 1, i + 5)] - line[Math.Max(0, i - 5)]) / Math.Max(1, Math.Min(n - 1, i + 5) - Math.Max(0, i - 5));
            float round = Math.Min(Round(i, left), Round(n - 1 - i, right)), x = l.X + i;
            float bumps = 0.80f + 0.12f * MathF.Sin(x * 0.021f + seed) + 0.08f * MathF.Sin(x * 0.053f + seed * 2.3f);
            deep[i] = Math.Min(Math.Min(Tallest, 5 + n * 0.12f) * bumps * Math.Clamp(1.25f - slope * 0.95f, 0, 1) * round * Math.Clamp((body[i] - 1) / 6f, 0, 1), room[i]);
        }
        deep = Smooth(Smooth(deep, 5), 5); if (deep.Max() < 2) return false; int first = to.Count;
        void Column(int i, float x)
        {
            float low = l.Y[i]; for (int k = Math.Max(0, i - 1); k <= Math.Min(n - 1, i + 1); k++) low = Math.Max(low, l.Y[k]);
            to.Add((x, line[i], low, deep[i] < 0.05f ? 0 : Math.Min(deep[i], room[i]), Math.Min(4, body[i] * 0.5f), l.Id, chain));
        }
        if (left == 0) Column(0, l.X - 2); // a little behind the wall; the shape in front covers it
        Column(0, l.X); for (int x = (l.X / Step + 1) * Step + Step / 2; x < l.X + n - 1; x += Step) Column(x - l.X, x + 0.5f);
        Column(n - 1, l.X + n); if (right == 0) Column(n - 1, l.X + n + 2);
        return true;
    }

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
