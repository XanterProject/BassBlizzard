using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Snowfall.Core;
using Vortice.Direct3D11;
using Format = Vortice.DXGI.Format;
namespace Snowfall.Render;

/// <summary>Debug: --shot out.png storm whiteout level crack shatter capSeconds swipe windSeconds secondMonitor pushSeconds bassSeconds bassHertz. Renders over a fake desktop.
/// Snow on a wallpaper with a shape map: add wall:picture.png and, if wanted, grow:seconds window:l,t,r,b icon:x,y (its cell) wipe:x0,y0,x1,y1 (a fast sweep) after:seconds bar:1 (taskbar). flakes:0.026 is the amount of snow, 1 is usual. clear:0.5 makes the falling flakes fainter. plain:1 draws the ice without a picture of the desktop, as over a film.</summary>
static class Shot
{
    public static unsafe void Run(string[] a)
    {
        var extra = a.Skip(2).Where(s => s.Contains(':')).Select(s => (Name: s[..s.IndexOf(':')], Value: s[(s.IndexOf(':') + 1)..])).ToList(); a = a.Take(2).Concat(a.Skip(2).Where(s => !s.Contains(':'))).ToArray();
        string? wallFile = extra.Find(e => e.Name == "wall").Value; float[] Numbers(string v) => v.Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray(); float One(string name, float other) => extra.Find(e => e.Name == name).Value is { } v ? Numbers(v)[0] : other;
        const int w = 1920, h = 1080; float toolX = 0; float V(int i) => a.Length > i ? float.Parse(a[i], CultureInfo.InvariantCulture) : 0;
        using var bg = wallFile == null ? Backdrop(w, h) : Wallpaper(wallFile, w, h, extra.Where(e => e.Name == "window").Select(e => Numbers(e.Value)), extra.Where(e => e.Name == "icon").Select(e => Numbers(e.Value)), One("bar", 0) > 0); var data = bg.LockBits(new(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); var desk = new byte[w * h * 4]; Marshal.Copy(data.Scan0, desk, 0, desk.Length); bg.UnlockBits(data);
        using var dev = Gpu.Create(out var ctx); using var p = new Painter(dev, ctx, w, h, new(0, 0));
        var area = new RectangleF(0, 0, 3840, h); var sim = new SnowSim(area); var wind = new Wind(5); float shift = 0;
        for (int i = 0; i < 900; i++) { wind.Advance(1 / 60f, V(2), i == 780); sim.Advance(1 / 60f, V(2), One("flakes", 1), wind); shift += wind.At(1920) / 60; }
        var buf = new FlakeInstance[SnowSim.Max];
        var f = new Frame { Storm = V(2), Fog = V(2), Whiteout = V(3), Level = V(4), Crack = V(5), Shatter = V(6), Snow = 1, FogShift = shift / 700, FogTime = 3, Stage = V(6) > 0 ? Stage.Breaking : V(4) >= 1 ? Stage.Ice : Stage.None };
        var caps = new SnowCaps(3); var boxes = new[] { new WindowBox(3, 620, 200, 1240, 520, true), new WindowBox(1, 60, 60, 920, 960, true), new WindowBox(2, 1000, 60, 1860, 960, true), new WindowBox(9, 0, h - 40, w, h, true, V(9) + V(11) + V(12) > 0 ? h * 0.2f : 0), new WindowBox(8, V(10) > 0 ? -w : w, h - 40, V(10) > 0 ? 0 : 2 * w, h, true, V(9) + V(11) + V(12) > 0 && V(10) >= 0 ? h * 0.2f : 0) };
        for (float t = 0; t < V(7); t += 0.05f) { caps.SetWindows(boxes); caps.Advance(0.05f, V(2), 1, 60, true); }
        if (V(8) > 0) for (float x = 250; x < 480; x += V(8) / 75) caps.Brush(x, 48, x + V(8) / 75, 48, 1 / 75f);
        for (float t = 0, x = 200; t < V(11); t += 1 / 75f, x = x > 1100 ? 200 : x + 12) { caps.Brush(x, 1012, x + 12, 1012, 1 / 75f); caps.Carry(x + 12, 1012, 1 / 75f, true); toolX = x + 12; caps.Advance(1 / 75f, V(2), 1, 60, true); } // pushes snow to the right, again and again
        for (float t = 0; t < V(12); t += 0.02f) { caps.Tune(V(13), 0.02f); if (t % 0.5f < 0.02f) caps.Bump(0.8f); caps.Advance(0.02f, V(2), 1, 60, true); } // bass
        if (V(12) > 0) { caps.Bump(1); for (int i = 0; i < 4; i++) caps.Advance(0.01f, V(2), 1, 60, true); }
        if (V(9) > 0) { caps.CallWind(1); for (float t = 0; t < V(9); t += 0.01f) { caps.Advance(0.01f, V(2), 1, 60, true); sim.Advance(0.01f, V(2), One("flakes", 1), wind, null, null, caps.Breathing()); } } else if (V(12) == 0) for (int i = 0; i < 6; i++) caps.Advance(1 / 60f, V(2), 1, 60, true);
        WallView? wall = null;
        if (wallFile != null)
        {
            using var file = File.OpenRead(wallFile); var map = ShapeMap.Read(file, out var why); if (map == null) { Platform.Log.Write($"No snow on {Path.GetFileName(wallFile)}: {why}"); Environment.ExitCode = 1; return; }
            var covers = new Covers(); var snow = new WallSnow(covers, 3); var place = new Rectangle(0, 0, w, h); wall = new WallView();
            boxes = extra.Where(e => e.Name == "window").Select((e, i) => { var n = Numbers(e.Value); return new WindowBox(20 + i, (int)n[0], (int)n[1], (int)n[2], (int)n[3], true); }).Append(new WindowBox(9, 0, h - 40, w, h, true, h * 0.2f)).Take(One("bar", 0) > 0 ? 99 : extra.Count(e => e.Name == "window")).ToArray();
            covers.Update(boxes, 1); snow.SetIcons(extra.Where(e => e.Name == "icon").Select(e => { var n = Numbers(e.Value); return new Rectangle((int)n[0], (int)n[1], 76, 101); }).ToArray()); snow.SetScenes([new WallScene(map, place)]);
            caps = new SnowCaps(3); for (float t = 0; t < One("grow", 1500); t += 0.1f) { snow.Advance(0.1f, V(2), 1, 60, true); if (t < V(7)) { caps.SetWindows(boxes); caps.Advance(0.1f, V(2), 1, 60, true); } }
            foreach (var e in extra.Where(e => e.Name == "wipe")) { var n = Numbers(e.Value); for (int i = 0; i < 8; i++) { snow.Brush(n[0] + (n[2] - n[0]) * i / 8, n[1] + (n[3] - n[1]) * i / 8, n[0] + (n[2] - n[0]) * (i + 1) / 8, n[1] + (n[3] - n[1]) * (i + 1) / 8, 1 / 60f); snow.Advance(1 / 60f, V(2), 1, 60, true); } }
            for (float t = 0; t < One("after", 0); t += 1 / 60f) snow.Advance(1 / 60f, V(2), 1, 60, true); snow.Read(wall, place, 1);
        }
        var verts = new CapVertex[24000]; int nv = caps.Write(verts, new(0, 0, w, h), 1);
        (f.BlowTime, f.BlowDir, f.BlowY, f.BlowOffset, f.BlowSpan) = caps.Blowing(new(0, 0, w, h));
        if (toolX > 0) (f.ToolX, f.ToolY, f.ToolTurn, f.ToolAlpha, f.ToolLoad) = (caps.ToolX, caps.ToolY, caps.ToolTurn, caps.ToolAlpha, caps.Load / SnowCaps.Full);
        f.FlakeCount = caps.WriteCrumbs(buf, sim.Write(buf, new(0, 0, w, h), 1, false, caps.Shelves(), 0, One("clear", 1)), new(0, 0, w, h), 1); f.MouthCount = sim.Write(buf, new(0, 0, w, h), 1, true, caps.Shelves(), f.FlakeCount, One("clear", 1)) - f.FlakeCount; p.SetDesktop(One("plain", 0) > 0 ? null : desk);
        using var tex = dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.RenderTarget)); using var rtv = dev.CreateRenderTargetView(tex);
        p.WaitForIce(); p.Paint(f, buf, rtv, verts, nv, wall);
        using var st = dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)); ctx.CopyResource(st, tex);
        var m = ctx.Map(st, 0, MapMode.Read); var bits = bg.LockBits(new(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        for (int y = 0; y < h; y++)
        {
            byte* s = (byte*)m.DataPointer + y * (int)m.RowPitch, d = (byte*)bits.Scan0 + y * bits.Stride;
            for (int x = 0; x < w * 4; x += 4) for (int c = 0; c < 3; c++) d[x + c] = (byte)Math.Min(255, s[x + c] + d[x + c] * (255 - s[x + 3]) / 255);
        }
        bg.UnlockBits(bits); ctx.Unmap(st, 0); bg.Save(a[1], ImageFormat.Png);
    }

    static Bitmap Wallpaper(string file, int w, int h, IEnumerable<float[]> windows, IEnumerable<float[]> icons, bool bar)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppRgb); using var g = Graphics.FromImage(b); using (var p = new Bitmap(file)) g.DrawImage(p, 0, 0, w, h); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using var sans = new Font("Segoe UI", 9); using var middle = new StringFormat { Alignment = StringAlignment.Center };
        foreach (var i in icons)
        {
            using var paper = new SolidBrush(Color.FromArgb(255, 214, 120)); g.FillRectangle(Brushes.Goldenrod, i[0] + 16, i[1] + 8, 20, 10); g.FillRectangle(paper, i[0] + 14, i[1] + 14, 48, 34);
            g.DrawString("Новая папка", sans, Brushes.Black, new RectangleF(i[0] - 4, i[1] + 55, 86, 40), middle); g.DrawString("Новая папка", sans, Brushes.White, new RectangleF(i[0] - 5, i[1] + 54, 86, 40), middle);
        }
        foreach (var n in windows) { g.FillRectangle(Brushes.WhiteSmoke, n[0], n[1], n[2] - n[0], n[3] - n[1]); using var blue = new SolidBrush(Color.FromArgb(0, 110, 190)); g.FillRectangle(blue, n[0], n[1], n[2] - n[0], 32); g.DrawString("Окно", sans, Brushes.White, n[0] + 10, n[1] + 8); }
        if (bar) { using var dark = new SolidBrush(Color.FromArgb(24, 24, 28)); g.FillRectangle(dark, 0, h - 40, w, 40); }
        return b;
    }

    static Bitmap Backdrop(int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppRgb); using var g = Graphics.FromImage(b); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(20, 40, 80), Color.FromArgb(90, 60, 110), 60f)) g.FillRectangle(sky, 0, 0, w, h);
        g.FillRectangle(new SolidBrush(Color.FromArgb(30, 30, 34)), 60, 60, 860, 900); g.FillRectangle(Brushes.White, 1000, 60, 860, 900); g.FillRectangle(new SolidBrush(Color.FromArgb(24, 24, 28)), 0, h - 40, w, 40);
        using var mono = new Font("Consolas", 12); using var sans = new Font("Segoe UI", 12);
        for (int i = 0; i < 38; i++)
        {
            g.DrawString(new string(' ', i % 5 * 2) + $"for (int i{i} = 0; i{i} < count; i{i}++) total += items[i{i}].Price;", mono, i % 3 == 0 ? Brushes.SkyBlue : i % 3 == 1 ? Brushes.LightGray : Brushes.LightGreen, 80, 80 + i * 22);
            g.DrawString("Съешь же ещё этих мягких французских булок, да выпей чаю. Обычный текст документа.", sans, Brushes.Black, 1030, 80 + i * 22);
        }
        g.FillRectangle(Brushes.WhiteSmoke, 620, 200, 620, 320); g.FillRectangle(new SolidBrush(Color.FromArgb(0, 110, 190)), 620, 200, 620, 32); g.DrawString("Окно поверх других", sans, Brushes.White, 630, 205);
        return b;
    }
}
