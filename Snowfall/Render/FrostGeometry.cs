using System.Numerics;
namespace Snowfall.Render;

public struct Segment { public float X0, Y0, X1, Y1, Width, Height, Arrive0, Arrive1; }
public struct ShardVertex { public float X, Y, CX, CY, Hash, Dist; }

/// <summary>Builds the fractal frost and the pieces the ice breaks into.</summary>
public static class FrostGeometry
{
    public const int Seeds = 160;

    /// <summary>
    /// Diffusion-limited aggregation: crumbs wander at random and freeze to the first crystal they touch.
    /// The grid is hexagonal and a spot freezes only after several touches, which gives straight icy arms.
    /// Trees start at the edges; trunks are thicker the more branches they carry.
    /// </summary>
    public static List<Segment> Frost(int w, int h, int seed)
    {
        const float Cell = 5.5f, Row = 0.866f; const int Touches = 3; var rng = new Random(seed); float half = h * 0.5f;
        int gw = (int)(w / Cell) + 2, gh = (int)(h / (Cell * Row)) + 3; var owner = new int[gw * gh]; Array.Fill(owner, -1);
        var touched = new byte[gw * gh]; var pos = new List<Vector2>(); var parent = new List<int>(); var arrive = new List<float>();

        void Freeze(int x, int y, int from, float at)
        {
            var p = new Vector2((x - 0.5f + (y & 1) * 0.5f + rng.NextSingle() * 0.3f) * Cell, ((y - 0.5f) * Row + rng.NextSingle() * 0.3f) * Cell);
            owner[y * gw + x] = pos.Count; parent.Add(from); arrive.Add(from < 0 ? at : arrive[from] + Vector2.Distance(p, pos[from]) * 0.88f / half); pos.Add(p);
        }
        void Seed(int x, int y, float at) { if (owner[y * gw + x] < 0) Freeze(x, y, -1, at); }
        int Gap() => 7 + rng.Next(16);
        for (int x = rng.Next(8); x < gw; x += Gap()) Seed(x, 0, 0); for (int x = rng.Next(8); x < gw; x += Gap()) Seed(x, gh - 1, 0);
        for (int y = rng.Next(8); y < gh; y += Gap()) Seed(0, y, 0); for (int y = rng.Next(8); y < gh; y += Gap()) Seed(gw - 1, y, 0);

        int wanted = gw * gh * 21 / 100;
        var dist = new int[gw * gh]; int measured = -1000;
        for (int tries = 0; pos.Count < wanted && tries < wanted * 6; tries++)
        {
            if (pos.Count - measured > 250) { Measure(); measured = pos.Count; }
            int x = rng.Next(gw), y = rng.Next(gh); if (owner[y * gw + x] >= 0) continue;
            for (int step = 0; step < 20000; step++)
            {
                int far = dist[y * gw + x] - 2;
                if (far > 2) // nothing to touch nearby: one long jump replaces hundreds of tiny steps
                {
                    float a = rng.NextSingle() * MathF.Tau; x = Math.Clamp(x + (int)MathF.Round(MathF.Cos(a) * far), 0, gw - 1); y = Math.Clamp(y + (int)MathF.Round(MathF.Sin(a) * far), 0, gh - 1);
                    if (owner[y * gw + x] >= 0) break; continue;
                }
                int hit = -1, start = rng.Next(6);
                for (int k = 0; k < 6 && hit < 0; k++)
                {
                    var (nx, ny) = Step(x, y, (start + k) % 6);
                    if (nx >= 0 && ny >= 0 && nx < gw && ny < gh) hit = owner[ny * gw + nx];
                }
                if (hit >= 0) { if (++touched[y * gw + x] >= Touches) Freeze(x, y, hit, 0); break; }
                (x, y) = Step(x, y, rng.Next(6)); x = Math.Clamp(x, 0, gw - 1); y = Math.Clamp(y, 0, gh - 1);
            }
        }

        void Measure() // steps to the nearest crystal, two sweeps
        {
            for (int i = 0; i < dist.Length; i++) dist[i] = owner[i] >= 0 ? 0 : 9999;
            for (int sweep = 0; sweep < 2; sweep++)
                for (int i = 0; i < dist.Length; i++)
                {
                    int c = sweep == 0 ? i : dist.Length - 1 - i, cx = c % gw, cy = c / gw, best = dist[c];
                    for (int k = 0; k < 6; k++) { var (nx, ny) = Step(cx, cy, k); if (nx >= 0 && ny >= 0 && nx < gw && ny < gh) best = Math.Min(best, dist[ny * gw + nx] + 1); }
                    dist[c] = best;
                }
        }

        var load = new int[pos.Count]; var list = new List<Segment>(pos.Count);
        for (int i = pos.Count - 1; i >= 0; i--) { load[i]++; if (parent[i] >= 0) load[parent[i]] += load[i]; } // children always come later
        for (int pass = 0; pass < 1; pass++) // straighten the random jitter into flowing branches
            for (int i = 0; i < pos.Count; i++) if (parent[i] is var q and >= 0 && parent[q] >= 0) pos[q] = pos[q] * 0.7f + (pos[i] + pos[parent[q]]) * 0.15f;
        for (int i = 0; i < pos.Count; i++)
        {
            int q = parent[i]; if (q < 0) continue; float size = MathF.Log2(1 + load[i]);
            list.Add(new Segment { X0 = pos[q].X, Y0 = pos[q].Y, X1 = pos[i].X, Y1 = pos[i].Y, Width = 1.5f + 0.27f * size, Height = Math.Min(1, 0.50f + 0.06f * size), Arrive0 = Math.Min(arrive[q], 1), Arrive1 = Math.Min(arrive[i], 1) });
        }
        return list;
    }
    static (int, int) Step(int x, int y, int d) => d switch
    { 0 => (x + 1, y), 1 => (x - 1, y), 2 => (x + (y & 1), y + 1), 3 => (x - 1 + (y & 1), y + 1), 4 => (x + (y & 1), y - 1), _ => (x - 1 + (y & 1), y - 1) };

    /// <summary>Seed 0 is the impact point; seeds may lie off screen.</summary>
    public static Vector4[] MakeSeeds(int w, int h, int seed)
    {
        var rng = new Random(seed); var res = new Vector4[Seeds];
        var hit = new Vector2(w * (0.35f + 0.3f * rng.NextSingle()), h * (0.35f + 0.3f * rng.NextSingle()));
        res[0] = new(hit, rng.NextSingle(), 0);
        // Rings of cells around the hit: their borders read as radial and concentric cracks, like struck glass.
        const int Sectors = 17; var turn = new float[Sectors]; for (int k = 0; k < Sectors; k++) turn[k] = (k + 0.7f * rng.NextSingle()) * MathF.Tau / Sectors;
        float radius = 46; int n = 1;
        while (n < Seeds)
        {
            for (int k = 0; k < Sectors && n < Seeds; k++)
            {
                float a = turn[k] + (rng.NextSingle() - 0.5f) * 0.16f, r = radius * (0.80f + 0.42f * rng.NextSingle());
                res[n++] = new(hit + r * new Vector2(MathF.Cos(a), MathF.Sin(a)), rng.NextSingle(), 0);
            }
            radius *= 1.55f;
        }
        return res;
    }

    public sealed record Ice(List<Segment> Frost, Vector4[] Seeds, List<ShardVertex> Shards);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int, int), Task<Ice>> Cache = new();

    /// <summary>Grown once per monitor in the background; survives renderer restarts.</summary>
    public static Task<Ice> Prepare(int w, int h, int seed) => Cache.GetOrAdd((w, h, seed), _ => Task.Run(() =>
    { var seeds = MakeSeeds(w, h, seed); return new Ice(Frost(w, h, seed), seeds, Shards(w, h, seeds)); }));

    public static List<ShardVertex> Shards(int w, int h, Vector4[] seeds)
    {
        var outv = new List<ShardVertex>(); float diag = MathF.Sqrt((float)w * w + (float)h * h); var hit = new Vector2(seeds[0].X, seeds[0].Y);
        for (int i = 0; i < seeds.Length; i++)
        {
            var a = new Vector2(seeds[i].X, seeds[i].Y); var poly = new List<Vector2> { new(0, 0), new(w, 0), new(w, h), new(0, h) };
            for (int j = 0; j < seeds.Length && poly.Count > 2; j++)
            {
                if (j == i) continue; var b = new Vector2(seeds[j].X, seeds[j].Y); var mid = (a + b) / 2; var n = a - b;
                var next = new List<Vector2>();
                for (int k = 0; k < poly.Count; k++)
                {
                    var p = poly[k]; var q = poly[(k + 1) % poly.Count]; float dp = Vector2.Dot(p - mid, n), dq = Vector2.Dot(q - mid, n);
                    if (dp >= 0) next.Add(p); if (dp >= 0 != dq >= 0) next.Add(p + (q - p) * (dp / (dp - dq)));
                }
                poly = next;
            }
            ShardVertex V(Vector2 p) => new() { X = p.X, Y = p.Y, CX = a.X, CY = a.Y, Hash = seeds[i].Z, Dist = Vector2.Distance(a, hit) / diag };
            for (int k = 1; k + 1 < poly.Count; k++) { outv.Add(V(poly[0])); outv.Add(V(poly[k])); outv.Add(V(poly[k + 1])); }
        }
        return outv;
    }
}
