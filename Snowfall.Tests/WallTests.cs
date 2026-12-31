using System.Drawing;
using System.Text.Json;
using Snowfall.Core;
using Snowfall.Platform;
using Snowfall.Render;
using Vortice.Direct3D11;

/// <summary>Snow on the shapes of a wallpaper.</summary>
static class WallTests
{
    /// <summary>A picture file with waves for a whole monitor, for the live test.</summary>
    public static byte[] Waves(int w, int h) => Png(w, h, $"{{\"width\":{w},\"height\":{h},\"shapes\":[{{\"kind\":\"wave\"}}]}}", Draw((x, y) => (y + 30 * MathF.Sin(x / 120f)) % 270 is > 135 and < 190 ? 1 : 0, w, h).Ids);

    static unsafe byte[] Picture(ID3D11Device dev, ID3D11DeviceContext ctx, Painter p, WallView v)
    {
        var f = new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, W, H, 1, 1, BindFlags.RenderTarget); using var tex = dev.CreateTexture2D(f); using var rtv = dev.CreateRenderTargetView(tex); p.Paint(new Frame { Snow = 1, BlowTime = -1 }, [], rtv, null, 0, v);
        using var st = dev.CreateTexture2D(new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, W, H, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)); ctx.CopyResource(st, tex); var m = ctx.Map(st, 0, MapMode.Read); var res = new byte[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) res[y * W + x] = ((byte*)m.DataPointer)[y * (int)m.RowPitch + x * 4 + 3]; ctx.Unmap(st, 0); return res;
    }

    /// <summary>Time per frame on two 1920x1080 screens, with and without this snow: cost picture1.png picture2.png</summary>
    public static void Cost(string one, string two)
    {
        using var dev = Gpu.Create(out var ctx); using var _ = ctx; var views = new RectangleF[] { new(0, 0, 1920, 1080), new(1920, 0, 1920, 1080) }; var painters = views.Select(v => new Painter(dev, ctx, 1920, 1080, v.Location)).ToArray();
        using var tex = dev.CreateTexture2D(new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, 1920, 1080, 1, 1, BindFlags.RenderTarget)); using var rtv = dev.CreateRenderTargetView(tex); using var st = dev.CreateTexture2D(new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, 1920, 1080, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        WallScene Load(string f, RectangleF v) { using var s = File.OpenRead(f); return new WallScene(ShapeMap.Read(s, out string? why) ?? throw new Exception(why), Rectangle.Round(v)); }
        var scenes = new[] { Load(one, views[0]), Load(two, views[1]) }; Console.WriteLine($"columns {scenes[0].Count} + {scenes[1].Count}");
        foreach (bool on in new[] { false, true, false, true })
        {
            var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings { Music = false }); int k = 0; w.Cursor = () => new PointF(100 + k * 25 % 3600, 300 + k % 500); if (on) { w.SetWallpapers(scenes); w.GrowWall(900); } var windows = new[] { Win(200, 200, 700, 600), Win(0, 1040, 3840, 1080, 2) };
            double cpu = 0, all = 0; const int N = 600; for (int i = -60; i < N; i++)
            {
                k++; long t = System.Diagnostics.Stopwatch.GetTimestamp(); double Ms() => System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; w.AdvanceTo((i + 60) / 60.0); if (w.NeedsCovers) w.Cover(windows, i / 60.0); foreach (int q in new[] { 0, 1 }) painters[q].Paint(w, views[q], rtv); double c = Ms();
                ctx.CopySubresourceRegion(st, 0, 0, 0, 0, tex, 0, new Vortice.Mathematics.Box(0, 0, 0, 1, 1, 1)); ctx.Map(st, 0, MapMode.Read); ctx.Unmap(st, 0); if (i >= 0) { cpu += c; all += Ms(); } // waits for the card
            }
            Console.WriteLine($"{(on ? "with   " : "without")} snow on the wallpaper: processor {cpu / N:0.00} ms, with the card's work {all / N:0.00} ms for both screens");
        }
    }

    const int W = 600, H = 400; static readonly Rectangle Place = new(0, 0, W, H); // first: other static fields need it
    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
    static void Near(float a, float lo, float hi, string what) => Check(a >= lo && a <= hi, $"{what}: {a} not in {lo}..{hi}");
    static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "shape-map", name);
    static ShapeMap? Read(byte[] file, out string? why) => ShapeMap.Read(new MemoryStream(file), out why);

    public static void Run(Action<string, Action> Test)
    {
        using var shared = JsonDocument.Parse(File.ReadAllText(Sample("expected.json")));
        Test("map: the shared good samples read exactly", () =>
        {
            int n = 0;
            foreach (var p in shared.RootElement.GetProperty("good").EnumerateObject())
            {
                var m = Read(File.ReadAllBytes(Sample(p.Name)), out var why); Check(m != null, $"{p.Name}: {why}"); n++;
                Check(m!.Width == p.Value.GetProperty("width").GetInt32() && m.Height == p.Value.GetProperty("height").GetInt32(), p.Name + ": size");
                Check(string.Concat(p.Value.GetProperty("rows").EnumerateArray().Select(r => r.GetString())) == string.Concat(m.Ids.Select(v => (char)('0' + v))), p.Name + ": pixels");
                Check(p.Value.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()).SequenceEqual(m.Kinds), p.Name + ": kinds");
            }
            Check(n == 3, $"{n} samples");
        });
        Test("map: every shared bad sample is refused with a reason", () =>
        { foreach (var b in shared.RootElement.GetProperty("bad").EnumerateArray()) { var m = Read(File.ReadAllBytes(Sample(b.GetString()!)), out var why); Check(m == null && !string.IsNullOrEmpty(why), $"{b}: {(m == null ? "no reason" : "accepted")}"); } });
        Test("map: damaged files never throw", () =>
        {
            var good = File.ReadAllBytes(Sample("overlap.png")); var rng = new Random(5); int refused = 0;
            for (int cut = 0; cut < good.Length; cut += 3) Read(good[..cut], out _);
            for (int i = 0; i < 3000; i++) { var b = (byte[])good.Clone(); for (int k = rng.Next(1, 5); k > 0; k--) b[rng.Next(b.Length)] = (byte)rng.Next(256); if (Read(b, out _) == null) refused++; }
            Check(refused > 1000, $"only {refused} refused");
        });
        Test("map: odd headers are refused, not trusted", () =>
        {
            foreach (string head in new[] { "[]", "3", "null", "{\"width\":64,\"height\":48}", "{\"width\":\"64\",\"height\":48,\"shapes\":[]}", "{\"width\":64.5,\"height\":48,\"shapes\":[]}", "{\"width\":64,\"height\":48,\"shapes\":{}}", "{\"width\":64,\"height\":48,\"shapes\":[" + string.Join(",", Enumerable.Repeat("{}", 256)) + "]}" })
                Check(Read(Png(64, 48, head, new byte[64 * 48]), out var why) == null && why != null, head[..Math.Min(60, head.Length)]);
            Check(Read(Png(64, 48, "{\"width\":64,\"height\":48,\"shapes\":[{\"kind\":\"gear\"}],\"new\":[1]}", new byte[64 * 48]), out _) != null, "a harmless new key was refused");
        });

        Behaviour(Test);
        Test("world: snow on the wallpaper is on by default, also with old settings, and its switch is saved", () =>
        {
            string p = Path.Combine(Path.GetTempPath(), "snowfall-wall-" + Environment.ProcessId + ".json");
            try { File.WriteAllText(p, "{\"Caps\":false,\"Strength\":2}"); var s = Settings.Load(p); Check(s.Wallpaper && !s.Caps && s.Strength == 2, "old file"); s.Wallpaper = false; s.Save(p); Check(!Settings.Load(p).Wallpaper, "not saved"); } finally { File.Delete(p); }
        });
        Test("world: grows, wipes, sheds when switched off; works without caps and drift", () =>
        {
            var set = new Settings { Caps = false, Drift = false, Music = false }; var w = new World(new RectangleF(0, 0, W, H), set); PointF at = new(0, 0); w.Cursor = () => at; double t = 0; void Run(double s) { for (double e = t + s; t < e; t += 1 / 60.0) w.AdvanceTo(t); }
            w.SetWallpapers([Shelves]); Run(1.5); w.GrowWall(900); float h = w.WallAt(300, 100); Check(h > 10, $"height {h}"); at = new(80, 92); Run(0.05); for (int i = 0; i < 10; i++) { at = new(at.X + 44, 92); Run(1 / 60.0); } Check(w.WallAt(300, 100) < h * 0.4f, "the mouse does nothing");
            var v = new WallView(); w.ReadWall(v, new RectangleF(0, 0, W, H)); Check(v.Count == Shelves.Count && v.Scene == Shelves && v.CrumbCount > 0 && v.Fresh, "nothing to draw"); set.Wallpaper = false; Run(1.5); Check(w.WallTotal == 0, "stays when switched off");
        });
        Test("world: switched off it stops asking for windows once the snow has fallen", () =>
        { var set = new Settings { Music = false }; var w = new World(new RectangleF(0, 0, W, H), set) { Cursor = () => null }; w.SetWallpapers([Shelves]); w.GrowWall(300); Check(w.NeedsCovers, "does not ask"); set.Wallpaper = false; for (int i = 0; i < 400; i++) w.AdvanceTo(i / 60.0); Check(!w.NeedsCovers, "keeps asking"); set.Wallpaper = true; for (int i = 400; i < 410; i++) w.AdvanceTo(i / 60.0); Check(w.NeedsCovers, "does not start again"); });
        Test("draw: windows and shapes in front are free of snow to the pixel", () =>
        {
            var map = Draw((x, y) => x is >= 300 and < 320 && y > 50 ? 2 : y >= 200 ? 1 : 0); var c = new Covers(); var s = new WallSnow(c, 1); s.SetScenes([new WallScene(map, Place)]); Go(s, 1500, 0.05f); c.Update([Win(101, 150, 203, 207)], 1);
            ID3D11Device dev; ID3D11DeviceContext ctx; try { dev = Gpu.Create(out ctx); } catch (InvalidOperationException) { Console.WriteLine("     no graphics card here"); return; }
            using var _ = dev; using var __ = ctx; using var p = new Painter(dev, ctx, W, H, new(0, 0)); byte[] free = Alpha(null), cut = Alpha([Win(101, 150, 203, 207)]); int seen = 0;
            byte[] Alpha(WindowBox[]? over) { var c2 = new Covers(); c2.Update(over ?? [], 1); var v = new WallView(); var one = new WallSnow(c2, 1); one.SetScenes([new WallScene(map, Place)]); Go(one, 1500, 0.05f); one.Read(v, Place, 1); return Picture(dev, ctx, p, v); }
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                int i = y * W + x; if (free[i] > 0) seen++; if (map.Ids[i] == 2 && y > 60) Check(free[i] == 0, $"snow on the pole at {x},{y}");
                if (x is >= 101 and < 203 && y is >= 150 and < 207) Check(cut[i] == 0, $"snow on the window at {x},{y}"); else Check(cut[i] == free[i], $"the cut reaches too far at {x},{y}");
            }
            Check(seen > 5000 && free[190 * W + 100] > 200 && free[190 * W + 203] > 200 && free[190 * W + 297] > 200, $"{seen} pixels of snow");
        });
        Test("draw: snow wiped behind a full-screen window is gone when it closes", () =>
        {
            ID3D11Device dev; ID3D11DeviceContext ctx; try { dev = Gpu.Create(out ctx); } catch (InvalidOperationException) { return; }
            using var _ = dev; using var __ = ctx; using var p = new Painter(dev, ctx, W, H, new(0, 0)); var c = new Covers(); var w = new WallSnow(c, 1); var v = new WallView(); w.SetScenes([Shelves]); Go(w, 1500, 0.05f);
            byte[] Draw() { w.Read(v, Place, 1); return Picture(dev, ctx, p, v); } Check(Draw()[92 * W + 300] > 200, "no snow"); c.Update([Win(0, 0, W, H)], 1); w.SetIcons([new(280, 40, 76, 101)]); Check(Draw().All(a => a == 0), "drawn over the window");
            c.Update(Desk, 2); c.Update(Desk, 3); Check(Draw()[92 * W + 300] == 0, "old snow came back");
        });
        Test("world: without a map everything runs exactly as with the switch off", () =>
        {
            FlakeInstance[] Film(bool on) { var w = new World(new RectangleF(0, 0, 1920, 1080), new Settings { Wallpaper = on, Music = false }) { Cursor = () => null }; if (on) { w.SetWallpapers([]); w.SetIcons([new(0, 0, 76, 101)]); w.Cover([Win(0, 0, 500, 500)], 1); } Check(!w.NeedsCovers, "asks for windows in every frame"); var buf = new FlakeInstance[SnowSim.Max]; w.AdvanceTo(0); w.AdvanceTo(0.016); w.Read(buf, new RectangleF(0, 0, 1920, 1080)); return buf; }
            var a = Film(true); var b = Film(false); int n = 0; for (int i = 0; i < a.Length; i++) if (a[i].Size > 0) { n++; Check(a[i].Size == b[i].Size && a[i].Rot == b[i].Rot, "different"); } Check(n > 100, "no flakes");
        });
        Test("files: a picture is read once, again when it changes, and trouble is logged once", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "snowfall-wall-" + Environment.ProcessId); Directory.CreateDirectory(dir); string file = Path.Combine(dir, "w.png"); var log = new List<string>(); var maps = new WallpaperMaps(log.Add); var place = new Rectangle(1920, 0, 64, 48);
            try
            {
                Check(maps.Look(file, place) == null && maps.Look(file, place) == null && log.Count == 1, $"missing file: {log.Count} lines");
                File.Copy(Sample("overlap.png"), file); var a = maps.Look(file, place); Check(a != null && a.Place == place && ReferenceEquals(a, maps.Look(file, place)), "not read, or read twice");
                Check(maps.Look(file, new Rectangle(0, 0, 1920, 1080)) == null && maps.Look(file, new Rectangle(0, 0, 1920, 1080)) == null && log.Count == 2, $"other size: {log.Count} lines"); Check(ReferenceEquals(a, maps.Look(file, place)), "the other monitor disturbed it");
                File.Copy(Sample("bad_crc.png"), file, true); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5)); int n = log.Count; for (int i = 0; i < 5; i++) Check(maps.Look(file, place) == null, "kept the old one"); Check(log.Count == n + 1, $"bad file: {log.Count - n} lines"); Check(!log.Any(l => l.Contains(dir)), "a full path in the log");
                File.Copy(Sample("ring.png"), file, true); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(9)); n = log.Count;
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { Check(maps.Look(file, place) == null && maps.Look(file, place) == null, "read a locked file"); Check(log.Count <= n + 1, "locked: many lines"); }
                Check(maps.Look(file, place)?.Map.Kinds[0] == "ring", "not read after the lock went away");
            }
            finally { Directory.Delete(dir, true); }
        });
        Test("ledges: exactly the upper edges of the shared samples", () =>
        {
            foreach (var p in shared.RootElement.GetProperty("good").EnumerateObject())
            {
                var got = WallScene.Trace(Read(File.ReadAllBytes(Sample(p.Name)), out _)!).SelectMany(l => l.Y.Select((y, i) => (l.X + i, y))).ToList();
                var want = p.Value.GetProperty("upper_edges").EnumerateArray().Select(e => (e[0].GetInt32(), e[1].GetInt32())).ToHashSet();
                Check(got.Count == want.Count && want.SetEquals(got), $"{p.Name}: {got.Count} of {want.Count}");
            }
        });
        Test("ledges: a wave is one ledge, a ring has one outside and one inside", () =>
        {
            var wave = WallScene.Trace(Draw((x, y) => y > 200 + 40 * MathF.Sin(x / 60f) && y < 300 ? 1 : 0)); Check(wave.Count == 1 && wave[0].Y.Count == W, $"wave: {wave.Count}");
            var ring = WallScene.Trace(Draw((x, y) => Far(x, y, 300, 200) is > 100 and < 140 ? 1 : 0)).Where(l => l.Y.Count > 60).ToList(); Check(ring.Count == 2, $"ring: {ring.Count}");
        });
        Test("ledges: shapes in front cut the ledge behind them", () =>
        { var t = WallScene.Trace(Draw((x, y) => x is >= 300 and < 320 && y > 50 ? 2 : y >= 200 ? 1 : 0)).Where(l => l.Id == 1).ToList(); Check(t.Count == 2 && t[0].X == 0 && t[0].Y.Count == 300 && t[1].X == 320, $"{t.Count} parts"); });

        Test("depth: flat ledges carry most, slopes less, steep ones nothing", () =>
        {
            float On(float slope) => Most(Draw((x, y) => x is > 100 and < 500 && y > 330 - slope * (x - 100) ? 1 : 0), 280);
            float flat = On(0), mild = On(0.7f), steep = On(0.95f), wall = On(2.2f); Near(flat, 12, 30, "flat"); Check(flat > mild && mild > steep && steep < flat * 0.6f && wall < 0.5f, $"{flat} {mild} {steep} {wall}");
        });
        Test("depth: longer ledges are deeper, short scraps stay bare", () =>
        {
            float On(int n) => Most(Draw((x, y) => x >= 300 - n / 2 && x < 300 + n / 2 && y is > 200 and < 260 ? 1 : 0), 300);
            Check(On(20) == 0, $"scrap {On(20)}"); Check(On(60) > 2 && On(300) > On(60) * 1.3f, $"{On(60)} {On(300)}");
        });
        Test("depth: a short piece between two shapes in front carries snow, a short scrap in the open does not", () =>
        {
            Check(Most(Draw((x, y) => x is >= 200 and < 290 or >= 312 and < 400 && y > 150 ? 2 : y >= 200 ? 1 : 0), 301, 200) > 4, "bare gap"); Check(Most(Draw((x, y) => x is >= 290 and < 312 && y >= 200 ? 1 : 0), 301) == 0, "scrap");
        });
        Test("depth: round at free ends, full against a wall and at the rim of the picture", () =>
        {
            var free = Draw((x, y) => x is >= 100 and < 500 && y >= 200 ? 1 : 0); Check(Most(free, 102) < Most(free, 300) * 0.45f, $"end {Most(free, 102)} of {Most(free, 300)}");
            var pole = Draw((x, y) => x is >= 300 and < 330 && y > 50 ? 2 : y >= 200 ? 1 : 0); Check(Most(pole, 297) > 8 && Most(pole, 1) > 8, $"at the pole {Most(pole, 297)}, at the rim {Most(pole, 1)}");
        });
        Test("depth: snow fits under an overhang of the same shape", () =>
        { var m = Draw((x, y) => x is > 100 and < 500 && (y is > 200 and < 230 or > 240 and < 280 || x < 130 && y is > 200 and < 280) ? 1 : 0); float inside = Most(m, 300, 241); Check(inside < 7, $"{inside} px in a gap of 11"); });
        Test("depth: no snow on slivers that peep out from behind a shape", () =>
        { var m = Draw((x, y) => y is >= 202 and < 260 ? 2 : y is >= 200 and < 250 ? 1 : 0); Check(new WallScene(m, Place).Most.Where((_, i) => new WallScene(m, Place).Id[i] == 1).DefaultIfEmpty(0).Max() < 5, "sliver"); });
        Test("depth: never below zero, whatever the shape", () =>
        { foreach (float k in new[] { 0.7f, 1.3f, 2.1f, 3.7f }) { var s = new WallScene(Draw((x, y) => y > 200 + 90 * MathF.Sin(x / 60f * k) || Far(x, y, 300, 90) < 60 * k / 2 ? 1 : 0), Place); Check(s.Most.All(m => m >= 0), $"{s.Most.Min()}"); Grown(20, s); } });
        Test("depth: the surface has no steps", () =>
        {
            var s = new WallScene(Draw((x, y) => y > 200 + 40 * MathF.Sin(x / 60f) ? 1 : 0), Place); Check(s.Count > 150, $"{s.Count} columns");
            for (int i = 1; i < s.Count; i++) if (s.Chain[i] == s.Chain[i - 1]) Check(MathF.Abs(s.Top[i] - s.Most[i] - s.Top[i - 1] + s.Most[i - 1]) < 5, $"step at {s.X[i]}");
        });
        Test("depth: a glitched picture gets no crumbs of snow on every slice", () =>
        {
            var rng = new Random(3); var shift = Enumerable.Range(0, 100).Select(_ => rng.Next(-17, 18)).ToArray();
            var s = new WallScene(Draw((x, y) => { int q = x + shift[y / 8]; return q is > 150 and < 450 && y is > 100 and < 340 ? 1 : 0; }), Place); int on = Enumerable.Range(0, s.Count).Count(i => s.Most[i] > 1 && s.Top[i] > 130); Check(on == 0, $"{on} columns");
        });
    }

    static readonly WindowBox[] Desk = [];
    static WindowBox Win(int l, int t, int r, int b, long id = 1) => new(id, l, t, r, b, false);
    /// <summary>Three shelves one above the other: at 100, 200 and 300.</summary>
    static readonly WallScene Shelves = new(Draw((x, y) => x is >= 60 and < 540 ? y is >= 100 and < 120 ? 1 : y is >= 200 and < 220 ? 2 : y is >= 300 and < 320 ? 3 : 0 : 0), Place);
    /// <summary>A cup 200 wide and 200 deep with slanted walls, as the wallpaper page writes it.</summary>
    static string Cup(int level, string walls = "[]", int id = 0) => $"{{\"id\":{id},\"level\":{level},\"area\":[[200,100],[400,100],[390,300],[210,300]],\"walls\":{walls}}}";
    static WallScene Marked(string bowl) => new(Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[],\"bowls\":[" + bowl + "]}", new byte[W * H]), out _)!, Place);
    /// <summary>A plate with a round hole, 120 across from its middle at 300, 200.</summary>
    static readonly WallScene Hole = new(Draw((x, y) => x is > 140 and < 460 && y is > 40 and < 360 && Far(x, y, 300, 200) >= 120 ? 1 : 0), Place);
    static float Surface(WallSnow w, WallScene s, float x) { float floor = 0; for (int i = 0; i < s.Count; i++) if (MathF.Abs(s.X[i] - x) < 2 && s.Top[i] > 200) floor = Math.Max(floor, s.Top[i]); return floor - w.HeightAt(x, floor); }
    static (WallSnow, Covers) Grown(float seconds, WallScene? s = null, Rectangle[]? icons = null)
    { var c = new Covers(); var w = new WallSnow(c, 1); w.SetScenes([s ?? Shelves]); w.SetIcons(icons ?? []); Go(w, seconds, 0.05f); return (w, c); }
    static void Go(WallSnow w, float seconds, float dt = 1 / 60f, bool on = true) { for (float t = 0; t < seconds; t += dt) w.Advance(dt, 0, 1, 0, on); }
    static void Sweep(WallSnow w, float y, float speed, float from = 80, float to = 520) { for (float x = from; x < to; x += speed / 60) w.Brush(x, y, Math.Min(to, x + speed / 60), y, 1 / 60f); }

    static void Behaviour(Action<string, Action> Test)
    {
        Test("covers: a window hides exactly its own rectangle", () =>
        { var c = new Covers(); c.Update([Win(100, 100, 300, 200)], 1); Check(c.All.Count == 1 && c.All[0] == new Veil(100, 100, 300, 200, 1), $"{c.All.FirstOrDefault()}"); Check(c.Hidden(100, 100) && c.Hidden(299, 199) && !c.Hidden(300, 150) && !c.Hidden(99, 150) && !c.Hidden(200, 200), "borders"); });
        Test("covers: a moving window is hidden where it was, is and will be", () =>
        {
            var c = new Covers(); double t = 1; for (int i = 0; i < 10; i++, t += 1 / 60.0) c.Update([Win(100 + i * 20, 100, 300 + i * 20, 200)], t);
            Check(c.Hidden(262, 150) && c.Hidden(479, 150) && c.Hidden(495, 150), "lags behind the window"); Check(!c.Hidden(190, 150), "trail too long");
            for (int i = 0; i < 10; i++, t += 1 / 60.0) c.Update([Win(280, 100, 480, 200)], t); Check(c.All.Count == 1 && c.All[0] == new Veil(280, 100, 480, 200, 1), $"not exact at rest: {c.All[0]}");
        });
        Test("covers: two screens asking in turn see the same moving window", () =>
        { var c = new Covers(); c.Update([Win(100, 100, 300, 200)], 1); c.Update([Win(130, 100, 330, 200)], 1.016); c.Update([Win(130, 100, 330, 200)], 1.02); Check(c.Hidden(345, 150) && c.Hidden(105, 150), "forgot the movement"); });
        Test("covers: a closed window lets the snow show only after its fade, softly", () =>
        {
            var c = new Covers(); c.Update([Win(100, 100, 300, 200)], 1); c.Update(Desk, 1.02); Check(c.All.Count == 1 && c.All[0].Alpha == 1, "at once"); c.Update(Desk, 1.25); Check(c.All.Count == 1 && c.All[0].Alpha is > 0.1f and < 0.9f, "no fade"); c.Update(Desk, 2); Check(c.All.Count == 0, "stays hidden");
        });
        Test("covers: a jump of the window leaves no snow in between", () =>
        { var c = new Covers(); c.Update([Win(0, 0, 100, 100)], 1); c.Update([Win(400, 300, 500, 400)], 1.016); Check(c.Hidden(50, 50) && c.Hidden(450, 350) && !c.Hidden(250, 200), "wrong"); });

        Test("bowl: a round hole fills to about half, level from wall to wall", () =>
        {
            var (w, _) = Grown(2400, Hole); Near(Surface(w, Hole, 300), 170, 212, "middle"); foreach (int x in new[] { 200, 240, 360, 400 }) Near(Surface(w, Hole, x) - Surface(w, Hole, 300), -3, 26, $"surface at {x}");
            Check(Hole.X.Min() < 600 && Hole.X.Any(x => x is > 178 and < 184) && Hole.X.Any(x => x is > 416 and < 422), "gaps at the walls");
        });
        Test("bowl: a heap grows from the middle with nothing seen falling, the walls stay bare", () =>
        {
            var (w, _) = Grown(240, Hole); float mid = Surface(w, Hole, 300), side = Surface(w, Hole, 330); Near(320 - mid, 12, 90, "after 4 min"); Check(side > mid + 3, $"no heap: {mid} {side}"); Near(w.HeightAt(196, 260), 0, 0.5f, "snow on the wall"); Check(w.Falling == 0, "something falls"); Check(320 - Surface(Grown(900, Hole).Item1, Hole, 300) > 90, "15 min");
        });
        Test("bowl: dug out by the mouse it levels and fills again", () =>
        {
            var (w, _) = Grown(2400, Hole); float full = Surface(w, Hole, 300); for (int i = 0; i < 4; i++) Sweep(w, full + 5, 2500, 250, 350); float dug = Surface(w, Hole, 300); Check(dug > full + 12 && dug < 316, $"{full} -> {dug}"); Go(w, 900, 0.05f); Near(Surface(w, Hole, 300), full - 3, full + 6, "again");
        });
        Test("bowl: the snow falls out with the wallpaper", () => { var (w, _) = Grown(2400, Hole); w.SetScenes([]); Go(w, 4); Check(w.Total == 0, "left"); });
        Test("bowl: no pools on open ledges, between separate pieces, between poles in front or in a picture frame", () =>
        {
            foreach (var f in new Func<int, int, int>[] {
                (x, y) => y >= 200 ? 1 : 0, (x, y) => x is > 150 and < 450 && y is > 250 and < 270 || y > 50 && (x is > 80 and < 100 || x is > 500 and < 520) ? 1 : 0,
                (x, y) => y > 50 && (x is > 150 and < 170 || x is > 430 and < 450) ? 2 : y >= 250 ? 1 : 0, (x, y) => x < 20 || x >= 580 || y < 20 || y >= 380 ? 1 : 0, (x, y) => x is > 150 and < 450 && y is > 250 and < 270 || x is > 130 and <= 150 && y is > 50 and < 270 ? 1 : 0 })
                Check(new WallScene(Draw(f), Place).Pool.All(p => p < 0), "a pool");
        });
        Test("bowl: a valley fills, an icon in a bowl stays free", () =>
        {
            var v = new WallScene(Draw((x, y) => y > 200 + 80 * MathF.Cos((x - 300) / 50f) ? 1 : 0), Place); Check(v.Pool.Any(p => p >= 0) && v.Most.Max() > 45, $"valley {v.Most.Max()}");
            var (w, _) = Grown(2400, Hole, [new(270, 180, 76, 101)]); for (int x = 272; x < 344; x += 6) Check(Surface(w, Hole, x) >= 281, $"on the icon at {x}");
        });

        Test("marked: a bowl without any shape fills to its level, as a heap", () =>
        {
            var s = Marked(Cup(200)); Check(s.Basins.Count == 1 && s.Basins[0].Cup && s.Count > 60, $"{s.Basins.Count} heaps, {s.Count} columns"); var (w, _) = Grown(3000, s); Near(Surface(w, s, 300), 185, 201, "middle"); Near(Surface(w, s, 215), 197, 210, "side");
            (w, _) = Grown(200, s); Check(Surface(w, s, 300) < 296 && w.HeightAt(204, 300) < 0.5f, "no heap in the middle"); w.SetScenes([]); Go(w, 5); Check(w.Total == 0, "does not fall out");
        });
        Test("marked: the level counts, up to the rim", () => { float full = Grown(4000, Marked(Cup(102))).Item1.Total, half = Grown(4000, Marked(Cup(200))).Item1.Total, none = Marked(Cup(400)).Count; Check(full > half * 1.7f && none == 0, $"{full} {half} {none}"); });
        Test("marked: on a flat floor the snow soon lies from wall to wall, with a low heap", () =>
        {
            var s = Marked(Cup(200)); var (w, _) = Grown(60, s); float mid = w.HeightAt(300, 298), l = w.HeightAt(218, 298), r = w.HeightAt(382, 298);
            Check(l > mid * 0.4f && r > mid * 0.4f && l > 2 && r > 2, $"bare floor at the walls: {l} {mid} {r}"); Check(mid > l + 1 && mid > r + 1, $"no heap: {l} {mid} {r}");
        });
        Test("marked: the heap leans to where the wind blows", () =>
        {
            var s = Marked(Cup(200)); var w = new WallSnow(new Covers(), 1); w.SetScenes([s]); for (float t = 0; t < 180; t += 0.05f) w.Advance(0.05f, 0, 1, 200, true);
            float l = w.HeightAt(240, 298), r = w.HeightAt(360, 298); Check(r > l + 2, $"{l} {r}");
        });
        Test("foreground: snow runs on behind a low object at full height", () =>
        {
            var ids = Draw((x, y) => Math.Pow((x - 300) / 30.0, 2) + Math.Pow((y - 300) / 15.0, 2) < 1 ? 2 : y is >= 300 and < 318 ? 1 : 0).Ids;
            WallScene Of(string kind) => new(Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[{},{\"kind\":\"" + kind + "\"}]}", ids), out _)!, Place);
            float Edge(WallScene s) => Enumerable.Range(0, s.Count).Where(i => s.Id[i] == 1 && s.X[i] is > 266 and < 270).Max(i => s.Most[i]);
            var front = Of("foreground"); Check(Edge(front) > 15, $"thin at the object: {Edge(front)}"); Check(Edge(Of("line")) < 10, "other kinds changed"); Check(Enumerable.Range(0, front.Count).Where(i => front.Id[i] == 1).Select(i => front.Chain[i]).Distinct().Count() == 1, "in pieces"); Check(Enumerable.Range(0, front.Count).Where(i => front.X[i] is > 280 and < 320 && front.Id[i] == 1).Max(i => front.Most[i]) == 0, "snow over a low object");
        });
        Test("marked: a wall divides a bowl into two heaps", () => { var s = Marked(Cup(200, "[[[300,90],[300,310]]]")); Check(s.Basins.Count == 2 && s.Basins[0].R < 301 && s.Basins[1].L > 299, $"{s.Basins.Count} heaps"); });
        Test("marked: a notch in the outline does not cut the heap off", () =>
        {
            var s = Marked("{\"id\":0,\"level\":100,\"area\":[[200,100],[400,100],[396,109],[400,112],[400,300],[200,300]]}"); Check(s.Basins.Count == 1 && s.Basins[0].L <= 201 && s.Basins[0].R >= 399, string.Join(" ", s.Basins.Select(b => $"{b.L}..{b.R}")));
        });
        Test("marked: it replaces the snow a shape would get there, and hides behind shapes in front", () =>
        {
            var ids = Draw((x, y) => x is >= 320 and < 340 ? 2 : y >= 300 ? 1 : 0).Ids; var s = new WallScene(Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[{},{}],\"bowls\":[" + Cup(200, id: 1) + "]}", ids), out _)!, Place);
            for (int i = 0; i < s.Count; i++) if (s.Pool[i] < 0 && s.X[i] is > 215 and < 310) Check(s.Most[i] < 0.5f, $"twice at {s.X[i]}"); Check(Enumerable.Range(0, s.Count).Any(i => s.Pool[i] < 0 && s.X[i] < 150 && s.Most[i] > 5), "the rest of the ledge is bare"); Check(s.Id.SequenceEqual(s.Id.Order()) && s.Pool.Any(p => p >= 0), "order");
        });
        Test("marked: a shape in front of a bowl keeps its own snow", () =>
        { var s = new WallScene(Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[{}],\"bowls\":[" + Cup(200) + "]}", Draw((x, y) => x is > 230 and < 370 && y is > 240 and < 300 ? 1 : 0).Ids), out _)!, Place); Check(Enumerable.Range(0, s.Count).Any(i => s.Pool[i] < 0 && s.Most[i] > 5), "bare"); });
        Test("marked: a broken entry is left out, the map and the other bowls stay", () =>
        {
            foreach (string bad in new[] { "3", "null", "[]", "{}", "{\"id\":9,\"level\":5,\"area\":[[0,0],[9,0],[9,9]]}", "{\"id\":0,\"level\":\"5\",\"area\":[[0,0],[9,0],[9,9]]}", "{\"id\":0,\"level\":5,\"area\":[[0,0],[9,0]]}", "{\"id\":0,\"level\":5,\"area\":[[0,0],[9,0],[9,null]]}", "{\"id\":0,\"level\":1e300,\"area\":[[0,0],[9,0],[9,9]]}", "{\"id\":0.5,\"level\":5,\"area\":[[0,0],[9,0],[9,9]]}" })
            { var m = Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[],\"bowls\":[" + bad + "," + Cup(200) + "]}", new byte[W * H]), out var why); Check(m?.Bowls.Length == 1, $"{bad}: {why} {m?.Bowls.Length}"); }
            foreach (string odd in new[] { "3", "{}", "null" }) Check(Read(Png(W, H, "{\"width\":600,\"height\":400,\"shapes\":[],\"bowls\":" + odd + "}", new byte[W * H]), out _)?.Bowls.Length == 0, odd);
            Marked("{\"id\":0,\"level\":-900,\"area\":[[-9000,-9000],[9000,-9000],[9000,9000],[-9000,9000]]}");
        });
        Test("wall: snow grows slowly and stops at its depth", () =>
        { float a = Grown(20).Item1.HeightAt(300, 100), b = Grown(120).Item1.HeightAt(300, 100), c = Grown(1500).Item1.HeightAt(300, 100); Near(a, 0.4f, 6, "20 s"); Check(b > a * 2, $"{a} -> {b}"); Near(c, 14, 31, "25 min"); });
        Test("wall: a new wallpaper sheds the old snow, then the new one grows", () =>
        {
            var (w, _) = Grown(600); Go(w, 1); Check(w.Falling == 0, "falls early"); var other = new WallScene(Draw((x, y) => y >= 250 ? 1 : 0), Place); w.SetScenes([other]); int most = 0; for (int i = 0; i < 90; i++) { w.Advance(1 / 60f, 0, 1, 0, true); most = Math.Max(most, w.Falling); }
            Check(most > 60, $"{most} crumbs"); Check(w.HeightAt(300, 100) < 0.5f, "old snow left"); Near(w.HeightAt(300, 250), 0, 0.5f, "new one at once"); Go(w, 120, 0.05f); Check(w.HeightAt(300, 250) > 3 && w.Falling == 0, "does not grow");
        });
        Test("wall: the map goes away, the snow falls and nothing is left", () => { var (w, _) = Grown(600); w.SetScenes([]); Go(w, 1.5f); Check(w.Total == 0 && w.Falling > 0, "left"); Go(w, 5); Check(!w.Any && w.Falling == 0, "still busy"); });
        Test("wall: the same picture again changes nothing", () => { var (w, _) = Grown(600); float h = w.HeightAt(300, 100); w.SetScenes([Shelves]); Go(w, 0.1f); Check(w.HeightAt(300, 100) >= h - 0.1f && w.Falling == 0, "fell"); });
        Test("wall: switched off it falls, switched on it grows again", () => { var (w, _) = Grown(600); Go(w, 1.5f, on: false); Check(w.Total == 0, "left"); Go(w, 5, on: false); Check(w.Falling == 0 && w.Total == 0, "crumbs"); Go(w, 100, 0.05f); Check(w.HeightAt(300, 100) > 2, "does not grow"); });
        Test("wall: nothing falls out from behind a window", () => { var (w, c) = Grown(600); c.Update([Win(0, 0, W, H)], 1); w.SetScenes([]); int most = 0; for (int i = 0; i < 90; i++) { w.Advance(1 / 60f, 0, 1, 0, true); most = Math.Max(most, w.Falling); } Check(most == 0, $"{most} crumbs"); });

        Test("wipe: a fast sweep clears the shelf, a creeping mouse does not", () =>
        { var (w, _) = Grown(1200); float h = w.HeightAt(300, 100); Sweep(w, 92, 60); Check(w.HeightAt(300, 100) > h * 0.95f, "creeping"); Sweep(w, 92, 3000); Check(w.HeightAt(300, 100) < h * 0.35f && w.Falling > 15, $"{h} -> {w.HeightAt(300, 100)}, {w.Falling}"); });
        Test("wipe: calm passes take layers", () => { var (w, _) = Grown(1200); float h = w.HeightAt(300, 100); Sweep(w, 92, 500); Near(w.HeightAt(300, 100) / h, 0.5f, 0.96f, "one pass"); });
        Test("wipe: only where the wallpaper is visible under the mouse", () =>
        { var (w, c) = Grown(1200); float l = w.HeightAt(150, 100), r = w.HeightAt(450, 100); c.Update([Win(0, 0, 300, 400)], 1); Sweep(w, 92, 3000); c.Update(Desk, 2); c.Update(Desk, 3); Check(w.HeightAt(150, 100) == l, "wiped through the window"); Check(w.HeightAt(450, 100) < r * 0.5f, "not wiped beside it"); });
        Test("avalanche: clumps from the mouse knock snow off the shapes below, but not all of it", () =>
        {
            var (w, _) = Grown(1200); float two = Shelf(w, 200), three = Shelf(w, 300); Sweep(w, 92, 3000); Go(w, 4); float l2 = 1 - Shelf(w, 200) / two, l3 = 1 - Shelf(w, 300) / three;
            Near(l2, 0.08f, 0.75f, "lost on the second shelf"); Near(l3, 0.02f, 0.75f, "lost on the third shelf"); Check(w.Falling == 0, "never ends");
        });
        Test("avalanche: many shapes, one sweep: it dies out within the limit of crumbs", () =>
        {
            var s = new WallScene(Draw((x, y) => y > 60 && y % 40 < 12 ? 1 + y / 40 % 4 : 0), Place); var (w, _) = Grown(1500, s); float all = w.Total; int most = 0; Sweep(w, 72, 5000); Sweep(w, 72, 5000);
            for (int i = 0; i < 400; i++) { w.Advance(1 / 60f, 0, 0, 0, true); most = Math.Max(most, w.Falling); } Check(most <= WallSnow.MaxCrumbs && w.Falling == 0, $"{most}, then {w.Falling}"); Near(w.Total / all, 0.45f, 0.97f, "snow left on the screen");
        });
        Test("avalanche: snow behind a window is not hit", () =>
        { var (w, c) = Grown(1200); float two = Shelf(w, 200); c.Update([Win(0, 150, W, 260)], 1); Sweep(w, 92, 3000); Go(w, 3); c.Update(Desk, 2); c.Update(Desk, 3); Check(Shelf(w, 200) >= two * 0.99f, $"{two} -> {Shelf(w, 200)}"); });
        Test("avalanche: shedding and bass powder knock nothing down", () =>
        { var (w, _) = Grown(1500); float all = w.Total; for (int i = 0; i < 40; i++) { w.Bump(1); Go(w, 0.1f); } Go(w, 2); Check(w.Total > all * 0.93f, $"{all} -> {w.Total}"); });
        Test("wall: flakes land, but not behind a window", () =>
        { var (w, c) = Grown(60); float h = w.HeightAt(300, 100); Check(w.Catch(300, 60, 140, 5) && w.HeightAt(300, 100) > h, "missed"); Check(!w.Catch(300, 140, 160, 5) && !w.Catch(20, 60, 140, 5), "caught by nothing"); c.Update([Win(200, 50, 400, 150)], 1); Check(!w.Catch(300, 60, 140, 5), "landed on hidden snow"); });

        Test("icons: no snow on an icon, less towards it, all of it further away", () =>
        {
            var icon = new Rectangle(280, 40, 76, 101); var (w, _) = Grown(1500, icons: [icon]); var (free, _) = Grown(1500);
            for (int x = 279; x < 357; x += 3) Check(w.HeightAt(x, 100) == 0, $"snow at {x}"); float near = w.HeightAt(368, 100) / free.HeightAt(368, 100); Near(near, 0.05f, 0.8f, "beside it"); Near(w.HeightAt(450, 100) / free.HeightAt(450, 100), 0.95f, 1.05f, "far away"); Near(w.HeightAt(300, 200) / free.HeightAt(300, 200), 0.95f, 1.05f, "shelf below");
            for (int x = 100; x < 500; x += 3) Check(MathF.Abs(w.HeightAt(x, 100) - w.HeightAt(x + 3, 100)) < 7, $"cut at {x}");
        });
        Test("icons: snow falls where an icon arrives and grows back where it left", () =>
        { var (w, _) = Grown(1200); w.SetIcons([new(280, 40, 76, 101)]); Check(w.HeightAt(310, 100) == 0, "lies on the icon"); Go(w, 0.1f); Check(w.Falling > 5, "vanished without falling"); w.SetIcons([]); Go(w, 200, 0.05f); Check(w.HeightAt(310, 100) > 4, "does not come back"); });
        Test("wall: a second monitor has its own snow", () =>
        { var c = new Covers(); var w = new WallSnow(c, 1); var right = new WallScene(Shelves.Map, new Rectangle(W, 50, W, H)); w.SetScenes([Shelves, right]); Go(w, 600, 0.05f); Check(w.HeightAt(W + 300, 150) > 5, "none on the right"); w.SetScenes([Shelves]); Go(w, 2); Check(w.HeightAt(W + 300, 150) == 0 && w.HeightAt(300, 100) > 5, "wrong one fell"); });
    }
    static float Shelf(WallSnow w, float y) { float s = 0; for (int x = 100; x < 500; x += 3) s += w.HeightAt(x, y); return s; }


    static float Far(int x, int y, float cx, float cy) => MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
    static ShapeMap Draw(Func<int, int, int> id, int w = W, int h = H) { var p = new byte[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) p[y * w + x] = (byte)id(x, y); return new ShapeMap(w, h, p, ["a", "b", "c", "d"]); }
    /// <summary>Greatest depth in the column nearest to x, on the ledge at y if given.</summary>
    static float Most(ShapeMap m, float x, float y = -1)
    { var s = new WallScene(m, Place); float best = 0; for (int i = 0; i < s.Count; i++) if (MathF.Abs(s.X[i] - x) <= 1.6f && (y < 0 || MathF.Abs(s.Top[i] - y) < 4)) best = Math.Max(best, s.Most[i]); return best; }

    static uint Crc(ReadOnlySpan<byte> d) { uint c = ~0u; foreach (byte b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; } return ~c; }
    static byte[] Big(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    static byte[] Chunk(string type, byte[] data) { byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data]; return [.. Big((uint)data.Length), .. body, .. Big(Crc(body))]; }
    /// <summary>Only the parts of a PNG that the reader looks at.</summary>
    internal static byte[] Png(int w, int h, string head, byte[] ids)
    {
        var z = new MemoryStream(); using (var s = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Fastest, true)) s.Write(ids);
        var json = System.Text.Encoding.UTF8.GetBytes(head);
        return [137, 80, 78, 71, 13, 10, 26, 10, .. Chunk("IHDR", [.. Big((uint)w), .. Big((uint)h), 8, 2, 0, 0, 0]), .. Chunk("shMP", [1, .. Big((uint)json.Length), .. json, .. z.ToArray()]), .. Chunk("IDAT", []), .. Chunk("IEND", [])];
    }
}
