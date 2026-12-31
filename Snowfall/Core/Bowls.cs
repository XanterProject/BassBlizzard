using System.Text.Json;
namespace Snowfall.Core;

/// <summary>A place marked by hand that fills with snow up to a level: a closed outline and walls inside it, in pixels of the picture. Shapes with an id above Id stand in front of it.</summary>
public sealed record Bowl(byte Id, (double X, double Y)[] Area, double Level, (double X, double Y)[][] Walls)
{
    /// <summary>One column of the snow of a bowl: the floor it stands on, how far down it is drawn and how high it gets.</summary>
    public readonly record struct Column(float X, float Top, float Bottom, float Most);
    /// <summary>One heap: walls divide a bowl into several.</summary>
    public sealed record Part(int L, int R, List<Column> Columns);

    const int Most = 64, Narrow = 8, Step = 3, Lap = 2; const double Far = 100_000, Wall = 1.5;

    /// <summary>Reads the optional list of bowls. A broken entry is left out, the others stay.</summary>
    internal static Bowl[] Read(JsonElement header, int shapes)
    {
        var res = new List<Bowl>(); if (!header.TryGetProperty("bowls", out var list) || list.ValueKind != JsonValueKind.Array) return [];
        foreach (var b in list.EnumerateArray())
        {
            if (res.Count == Most) break; if (b.ValueKind != JsonValueKind.Object) continue;
            if (!b.TryGetProperty("id", out var i) || i.ValueKind != JsonValueKind.Number || !i.TryGetInt32(out int id) || id < 0 || id > shapes) continue;
            if (!b.TryGetProperty("level", out var v) || Number(v) is not { } level || !b.TryGetProperty("area", out var a) || Line(a) is not { Length: >= 3 } area) continue;
            var walls = new List<(double, double)[]>(); if (b.TryGetProperty("walls", out var all) && all.ValueKind == JsonValueKind.Array) foreach (var one in all.EnumerateArray()) if (Line(one) is { Length: >= 2 } wall) walls.Add(wall);
            res.Add(new Bowl((byte)id, area, level, walls.ToArray()));
        }
        return res.ToArray();
    }
    static double? Number(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out double v) && Math.Abs(v) <= Far ? v : null;
    static (double, double)[]? Line(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array) return null; var res = new List<(double, double)>();
        foreach (var p in e.EnumerateArray()) { if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2 || Number(p[0]) is not { } x || Number(p[1]) is not { } y) return null; res.Add((x, y)); }
        return res.ToArray();
    }

    /// <summary>The pixels that may hold snow: inside the outline, not on a wall.</summary>
    public bool[] Mask(int w, int h)
    {
        var mask = new bool[w * h]; double top = Area.Min(p => p.Y), low = Area.Max(p => p.Y); var hits = new List<(double X, int Way)>();
        for (int y = (int)Math.Max(0, Math.Ceiling(top - 0.5)), last = (int)Math.Min(h - 1, Math.Floor(low - 0.5)); y <= last; y++)
        {
            double at = y + 0.5; hits.Clear();
            for (int i = 0; i < Area.Length; i++) { var a = Area[i]; var b = Area[(i + 1) % Area.Length]; if (a.Y <= at != b.Y <= at) hits.Add((a.X + (b.X - a.X) * (at - a.Y) / (b.Y - a.Y), b.Y > a.Y ? 1 : -1)); }
            hits.Sort((a, b) => a.X.CompareTo(b.X)); int turns = 0;
            for (int i = 0; i + 1 < hits.Count; i++) { turns += hits[i].Way; if (turns == 0) continue; int x0 = (int)Math.Max(0, Math.Ceiling(hits[i].X - 0.5)), x1 = (int)Math.Min(w, Math.Ceiling(hits[i + 1].X - 0.5)); for (int x = x0; x < x1; x++) mask[y * w + x] = true; }
        }
        foreach (var wall in Walls) for (int i = 0; i + 1 < wall.Length; i++)
        {
            var (ax, ay) = wall[i]; var (bx, by) = wall[i + 1]; double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
            for (int y = (int)Math.Max(0, Math.Floor(Math.Min(ay, by) - 2)), yy = (int)Math.Min(h - 1, Math.Ceiling(Math.Max(ay, by) + 2)); y <= yy; y++)
                for (int x = (int)Math.Max(0, Math.Floor(Math.Min(ax, bx) - 2)), xx = (int)Math.Min(w - 1, Math.Ceiling(Math.Max(ax, bx) + 2)); x <= xx; x++)
                {
                    double t = len > 0 ? Math.Clamp(((x + 0.5 - ax) * dx + (y + 0.5 - ay) * dy) / len, 0, 1) : 0, ex = ax + dx * t - x - 0.5, ey = ay + dy * t - y - 0.5; if (ex * ex + ey * ey <= Wall * Wall) mask[y * w + x] = false;
                }
        }
        return mask;
    }

    sealed class Heap { public int X; public List<(int T, int B)> Runs = new(); }

    /// <summary>The heaps of snow in a mask made by Mask(). tools/wallpaper/bowls.js follows this line by line.</summary>
    public List<Part> Parts(bool[] mask, int w, int h)
    {
        var all = new List<Heap>(); var last = new List<Heap>();
        for (int x = 0; x < w; x++)
        {
            var next = new List<Heap>(); var runs = new List<(int T, int B)>(); var pairs = new List<(Heap L, int K, double Share)>();
            for (int y = 0; y < h; y++) { if (!mask[y * w + x]) continue; int t = y; while (y < h && mask[y * w + x]) y++; if (y > Level) runs.Add((t, y)); }
            // each heap goes on with the piece it shares the longest border with: a notch in the outline must not cut it off
            for (int k = 0; k < runs.Count; k++) foreach (var l in last) { var (a, b) = l.Runs[^1]; double share = Math.Min(b, runs[k].B) - Math.Max(Math.Max(a, runs[k].T), Level); if (share > 0) pairs.Add((l, k, share)); }
            var heaps = new Heap?[runs.Count]; foreach (var (l, k, _) in pairs.OrderByDescending(p => p.Share)) if (heaps[k] == null && !heaps.Contains(l)) heaps[k] = l;
            for (int k = 0; k < runs.Count; k++) { var heap = heaps[k]; if (heap == null) all.Add(heap = new Heap { X = x }); heap.Runs.Add(runs[k]); next.Add(heap); }
            last = next;
        }
        var res = new List<Part>();
        foreach (var p in all)
        {
            int n = p.Runs.Count, L = p.X, R = p.X + n; if (n < Narrow) continue; var cols = new List<Column>(); double tall = Math.Min(26, n * 0.07), best = 0; int seed = (L * 7 + (int)Level) % 100;
            void Add(int i, float x, int lap = Lap)
            {
                var (t, b) = p.Runs[i]; int low = b; for (int k = Math.Max(0, i - lap); k <= Math.Min(n - 1, i + lap); k++) { t = Math.Min(t, p.Runs[k].T); low = Math.Max(low, p.Runs[k].B); } // laps a little over steep walls, so that no gap shows
                double at = L + i + 0.5, u = (2 * at - L - R) / n, hill = 1 - u * u;
                double surface = Math.Max(t, Level + tall * 0.5 - hill * (tall + (n > 60 ? 1.6 * Math.Sin(at * 0.045 + seed) + Math.Sin(at * 0.11 + seed * 2) : 0))), most = Math.Max(0, b - surface); best = Math.Max(best, most); cols.Add(new Column(x, b, low, (float)most));
            }
            Add(0, L - 1.5f, 0);
            for (int i = 0; i < n; i++) if ((L + i) % Step == 1 || i == 0 || i == n - 1 || Math.Abs(p.Runs[i].B - p.Runs[i - 1].B) > 2 || Math.Abs(p.Runs[i].B - p.Runs[i + 1].B) > 2) Add(i, L + i + 0.5f);
            Add(n - 1, R + 1.5f, 0); if (best >= 4) res.Add(new Part(L, R, cols));
        }
        return res;
    }
}
