using System.Drawing;
using System.Windows.Forms;
using Snowfall.Core;
using Snowfall.Platform;

// Prints how the storm follows whatever is playing now: dotnet run --project Snowfall.Tests -- listen [seconds]
if (args.Length > 0 && args[0] == "listen")
{
    var world = new World(new RectangleF(0, 0, 3840, 1080), new Settings()); var clock = System.Diagnostics.Stopwatch.StartNew(); float loud = 0, low = 0;
    using var ear = new AudioListener((r, b, d) => { loud = r; low = b; world.PushAudio(r, b, d); });
    double end = args.Length > 1 ? double.Parse(args[1]) : 25; float lastShift = 0; int line = 0;
    while (clock.Elapsed.TotalSeconds < end)
    {
        world.AdvanceTo(clock.Elapsed.TotalSeconds); Thread.Sleep(8); if (clock.Elapsed.TotalSeconds < ++line * 0.25) { line--; continue; }
        var f = world.Read([], new RectangleF(0, 0, 1920, 1080));
        Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.00} rms {loud:0.000} bass {low:0.000} storm {f.Storm:0.00} fog {f.Fog:0.00} white {f.Whiteout:0.00} fogspeed {(f.FogShift - lastShift) * 4:0.00} note {ear.BassHertz:0} Hz"); lastShift = f.FogShift;
    }
    return 0;
}

// Which windows would carry snow right now, front to back (no titles): dotnet run --project Snowfall.Tests -- windows
if (args.Length > 0 && args[0] == "windows")
{
    Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); var t = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 100; i++) WindowScout.Look(); double ms = t.Elapsed.TotalMilliseconds / 100;
    var c = new SnowCaps(1); var seen = WindowScout.Look(); for (int i = 0; i < 1200; i++) { c.SetWindows(seen); c.Advance(0.05f, 0, 1, 0, true); }
    foreach (var b in seen) { int vis = 0, all = 0; for (int x = b.L + 60; x < b.R - 60; x += 20) { all++; if (c.HeightAt(b.Id, x) > 1) vis++; } Console.WriteLine($"{b.L},{b.T} {b.R - b.L}x{b.B - b.T} holds {b.Holds} snow on {(all == 0 ? 0 : 100 * vis / all)}%"); }
    Console.WriteLine($"{ms:0.00} ms per look"); return 0;
}

if (args.Length > 2 && args[0] == "cost") { WallTests.Cost(args[1], args[2]); return 0; } // two wallpapers with shape maps

// What snow on the wallpaper would see right now, read-only: dotnet run --project Snowfall.Tests -- wallpapers
if (args.Length > 0 && args[0] == "wallpapers")
{
    Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); var th = new Thread(() =>
    {
        double Ms(int n, Action a) { a(); var t = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < n; i++) a(); return t.Elapsed.TotalMilliseconds / n; }
        foreach (var s in Screen.AllScreens) Console.WriteLine($"screen {s.Bounds}");
        foreach (var (file, place) in WallpaperScout.Pictures())
        {
            Console.WriteLine($"picture on {place}"); try { using var f = File.OpenRead(file); var t = System.Diagnostics.Stopwatch.StartNew(); var m = ShapeMap.Read(f, out var why); double read = t.Elapsed.TotalMilliseconds; if (m == null) { Console.WriteLine($"  no snow: {why}"); continue; } var s = new WallScene(m, place); Console.WriteLine($"  {m.Kinds.Length} shapes, {s.Count} columns, read {read:0} ms, built {t.Elapsed.TotalMilliseconds - read:0} ms"); } catch (IOException e) { Console.WriteLine("  " + e.GetType().Name); }
        }
        var icons = WallpaperScout.Icons(); Console.WriteLine($"{icons.Length} icons: {string.Join(" ", icons.Take(6))} .. {string.Join(" ", icons.TakeLast(2))}");
        Console.WriteLine($"pictures {Ms(20, () => WallpaperScout.Pictures()):0.0} ms, icons {Ms(20, () => WallpaperScout.Icons()):0.0} ms, all windows {Ms(100, () => WindowScout.Over()):0.00} ms");
        foreach (var b in WindowScout.Over()) Console.WriteLine($"  over it: {b.L},{b.T} {b.R - b.L}x{b.B - b.T}");
    }); th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join(); return 0;
}

// What GitHub answers about the latest release: dotnet run --project Snowfall.Tests -- updates
if (args.Length > 0 && args[0] == "updates") { Console.WriteLine($"mine {UpdateCheck.Mine}, latest {UpdateCheck.Latest().Result?.ToString() ?? "unknown"}"); return 0; }

// Plays a very quiet storm for a few seconds and shows whether the program hears itself: dotnet run --project Snowfall.Tests -- echo
if (args.Length > 0 && args[0] == "echo")
{
    // echo <n>: use output n for both, best one where nothing plays; echo <n> <k>: play on n, listen to k
    var outs = AudioListener.Outputs(); for (int i = 0; i < outs.Count; i++) Console.WriteLine($"{i}: {outs[i].Name}"); if (args.Length < 2) return 0; string at = outs[int.Parse(args[1])].Id, hear = args.Length > 2 ? outs[int.Parse(args[2])].Id : at;
    using var voice = new SoundOutput(at); var both = new List<(float Raw, float Left)>(); var clean = new StormMeter(); var deaf = new StormMeter(); var gate = new object();
    using var ear = new AudioListener((r, b, d) => { var (l, lb) = voice.Own.Remove(r, b, SoundOutput.Now); lock (gate) { both.Add((r, l)); clean.Push(l, lb, d); clean.Advance(d); deaf.Push(r, b, d); deaf.Advance(d); } }, () => hear) { OwnSound = () => voice.Own.Heard(SoundOutput.Now) };
    ear.WatchAll = true; Thread.Sleep(1500); bool before = ear.AnySound; lock (gate) both.Clear(); var scene = new SoundScene { WindLeft = 900, WindRight = 900, Snow = 1, Presence = 1, Winds = true, Effects = true, Volume = 0.12f, BlowTime = -1, Snowy = new Heard { Dug = 60 } };
    for (int i = 0; i < 230; i++) { voice.Mixer.Set(scene, 0.03f); voice.Wake(); Thread.Sleep(30); }
    lock (gate) Console.WriteLine($"same device {voice.Device == ear.Device}, blocks {both.Count}, raw peak {both.Max(x => x.Raw):0.0000} mean {both.Average(x => x.Raw):0.0000}, after removal peak {both.Max(x => x.Left):0.0000} mean {both.Average(x => x.Left):0.00000}; storm with removal {clean.Storm:0.000} playing {clean.Playing}, without {deaf.Storm:0.000} playing {deaf.Playing}; hears us {ear.HearsUs}; others sounding before {before}, now {ear.AnySound}");
    return 0;
}

int failed = 0, passed = 0; bool skip = args.Contains("live"); string? only = args.FirstOrDefault(a => a.StartsWith("only:"))?[5..]; // only:drift runs the tests with this word in the name
int[]? part = args.FirstOrDefault(a => a.StartsWith("part:"))?[5..].Split('/').Select(int.Parse).ToArray(); int turn = 0; // part:2/4 runs every fourth test, so four copies can share the work
void Test(string name, Action body)
{
    if (skip || only != null && !name.Contains(only) || part != null && turn++ % part[1] != part[0] - 1) return;
    try { body(); passed++; Console.WriteLine($"ok   {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.Message}"); }
}
void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
void Near(float a, float lo, float hi, string what) => Check(a >= lo && a <= hi, $"{what}: {a} not in {lo}..{hi}");

const float Dt = 1 / 60f;
// Synthetic track: bass kicks twice a second on top of a steady bed.
void Play(StormMeter m, float seconds, float gain, Action<float>? each = null)
{
    for (float t = 0; t < seconds; t += Dt)
    {
        float kick = MathF.Exp(-(t % 0.5f) * 8);
        m.Push(gain * (0.55f + 0.25f * kick), gain * (0.3f + 0.35f * kick), Dt);
        m.Advance(Dt);
        each?.Invoke(t);
    }
}
void Quiet(StormMeter m, float seconds, Action<float>? each = null)
{ for (float t = 0; t < seconds; t += Dt) { m.Push(0, 0, Dt); m.Advance(Dt); each?.Invoke(t); } }

Test("silence is calm", () => { var m = new StormMeter(); Quiet(m, 5); Near(m.Storm, 0, 0.001f, "storm"); });
Test("no audio data at all decays to calm", () =>
{ var m = new StormMeter(); Play(m, 5, 0.4f); for (int i = 0; i < 600; i++) m.Advance(Dt); Near(m.Storm, 0, 0.02f, "storm"); });
Test("loud bass builds a storm within 3 s", () => { var m = new StormMeter(); Play(m, 3, 0.4f); Near(m.Storm, 0.7f, 1, "storm"); });
Test("storm fades in 3-4 s", () =>
{ var m = new StormMeter(); Play(m, 6, 0.4f); float at = -1; Quiet(m, 8, t => { if (at < 0 && m.Storm < 0.05f) at = t; }); Near(at, 2.5f, 4.5f, "fade time"); });
Test("quiet volume still gives a storm, only a softer one", () =>
{ var a = new StormMeter(); var b = new StormMeter(); Play(a, 10, 0.4f); Play(b, 10, 0.06f); Near(b.Storm / a.Storm, 0.55f, 0.95f, "quiet / loud"); });
Test("soft music is snowfall, not a storm", () => // levels measured on the owner's real track
{ var m = new StormMeter(); for (float t = 0; t < 20; t += Dt) { float s = 1 + 0.25f * MathF.Sin(t * 3); m.Push(0.036f * s, 0.011f * s, Dt); m.Advance(Dt); } Near(m.Storm, 0.12f, 0.42f, "storm"); });
Test("storm does not twitch with the beat", () =>
{ var m = new StormMeter(); Play(m, 8, 0.4f); float min = 1, max = 0; Play(m, 6, 0.4f, _ => { min = Math.Min(min, m.Storm); max = Math.Max(max, m.Storm); }); Check(max - min < 0.06f, $"swing {max - min}"); });
Test("fog drifts slowly and thickens smoothly even in a hurricane", () =>
{
    var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings()); var v = new RectangleF(0, 0, 1920, 1080); var last = w.Read([], v); float speed = 0, jump = 0;
    for (int i = 1; i < 60 * 40; i++)
    {
        bool loud = i / 180 % 2 == 0; w.PushAudio(loud ? 0.5f : 0.02f, loud ? 0.35f : 0.002f, Dt); w.AdvanceTo(i * Dt); var f = w.Read([], v);
        float d = MathF.Abs(f.FogShift - last.FogShift); if (d < 100) speed = Math.Max(speed, d / Dt); jump = Math.Max(jump, MathF.Abs(f.Fog - last.Fog) / Dt); last = f;
    }
    Near(speed, 0.02f, 0.16f, "cells per second"); Near(jump, 0.01f, 0.25f, "thickness change per second");
});
Test("thin quiet passage is weaker than full mix", () =>
{ var m = new StormMeter(); Play(m, 8, 0.4f); float loud = m.Storm; for (int i = 0; i < 300; i++) { m.Push(0.08f, 0.01f, Dt); m.Advance(Dt); } Check(m.Storm < loud * 0.45f, $"{m.Storm} vs {loud}"); });
Test("drop whites out for ~2 s, at most every 8 s", () =>
{
    var m = new StormMeter(); Play(m, 10, 0.25f);
    var peaks = new List<float>(); float white = 0, max = 0, clock = 0;
    for (int k = 0; k < 6; k++)
    {
        Play(m, 2, 0.6f, _ => { clock += Dt; if (m.PeakStarted) peaks.Add(clock); if (m.Whiteout > 0.02f) white += Dt; max = Math.Max(max, m.Whiteout); });
        Play(m, 2, 0.2f, _ => { clock += Dt; if (m.PeakStarted) peaks.Add(clock); if (m.Whiteout > 0.02f) white += Dt; });
    }
    Check(peaks.Count >= 2, $"peaks {peaks.Count}");
    for (int i = 1; i < peaks.Count; i++) Check(peaks[i] - peaks[i - 1] >= 7.9f, "too often");
    Near(white / peaks.Count, 1.5f, 2.6f, "whiteout length"); Near(max, 0.7f, 0.85f, "whiteout max");
});
Test("steady music has no peaks", () =>
{ var m = new StormMeter(); Play(m, 6, 0.4f); int n = 0; Play(m, 40, 0.4f, _ => { if (m.PeakStarted) n++; }); Check(n == 0, $"{n} peaks"); });

Test("wind blows both ways and turns only through calm", () =>
{
    var w = new Wind(1); bool left = false, right = false; float prev = 0, max = 0, worst = 0;
    for (int i = 0; i < 60 * 600; i++)
    {
        w.Advance(Dt, 0.5f, false); float v = w.At(960); max = Math.Max(max, MathF.Abs(v));
        left |= v < -40; right |= v > 40;
        if (i > 0 && MathF.Sign(v) != MathF.Sign(prev)) worst = Math.Max(worst, Math.Max(MathF.Abs(v), MathF.Abs(prev)));
        prev = v;
    }
    Check(left && right, "one-sided"); Check(worst < max * 0.05f, $"jump {worst} of {max}");
});
Test("storm wind is much stronger", () =>
{
    float Avg(float s) { var w = new Wind(2); float sum = 0; for (int i = 0; i < 36000; i++) { w.Advance(Dt, s, false); sum += MathF.Abs(w.At(500)); } return sum / 36000; }
    Check(Avg(1) > 4 * Avg(0), $"{Avg(1)} vs {Avg(0)}");
});
Test("gust rolls from one monitor to the other", () =>
{
    var w = new Wind(3); w.Advance(Dt, 0.5f, true);
    float a = -1, b = -1; bool ltr = w.GustDirection > 0; float first = ltr ? 500 : 3300, second = ltr ? 3300 : 500;
    for (float t = 0; t < 8; t += Dt) { w.Advance(Dt, 0.5f, false); if (a < 0 && w.GustAt(first) > 0.5f) a = t; if (b < 0 && w.GustAt(second) > 0.5f) b = t; }
    Check(a >= 0 && b > a + 0.2f, $"{a} then {b}");
});

Test("snow thickens with the storm and stays finite", () =>
{
    var area = new RectangleF(0, 0, 3840, 1080); var s = new SnowSim(area); var w = new Wind(4);
    for (int i = 0; i < 1200; i++) { w.Advance(Dt, 0, false); s.Advance(Dt, 0, 1, w); }
    int calm = s.Visible; for (int i = 0; i < 1200; i++) { w.Advance(Dt, 1, i % 500 == 0); s.Advance(Dt, 1, 1, w); }
    Check(s.Visible > calm * 3, $"{calm} -> {s.Visible}");
    foreach (var f in s.Flakes) Check(float.IsFinite(f.X) && float.IsFinite(f.Y), "NaN");
    int l = s.Flakes.Count(f => f.Alpha > 0 && f.X < 1920), r = s.Flakes.Count(f => f.Alpha > 0 && f.X >= 1920);
    Near(l / (float)r, 0.75f, 1.33f, "left/right balance");
});

// Drives the machine like Windows would: idle grows unless "active".
void Run(FreezeMachine f, float seconds, bool active = false, bool enabled = true, bool hold = false, float scale = 1, float effort = 0)
{
    for (float t = 0; t < seconds; t += Dt)
    { idle = active ? 0 : idle + Dt; if (effort > 0) f.AddEffort(effort * Dt); f.Advance(Dt, idle, enabled, hold, scale); }
}
Test("stages arrive at 1, 2 and 4 minutes", () =>
{
    var f = new FreezeMachine(); idle = 0; Run(f, 59); Check(f.Stage == Stage.None, "early frost"); Run(f, 2); Check(f.Stage == Stage.Frost, "no frost");
    Run(f, 58); Check(f.Stage == Stage.Frost, "early rime"); Run(f, 2); Check(f.Stage == Stage.Rime, "no rime"); Check(!f.BlocksInput, "blocks too early");
    Run(f, 118); Check(f.Stage == Stage.Rime, "early ice"); Run(f, 2); Check(f.Stage == Stage.Ice && f.BlocksInput, "no ice"); Run(f, 4); Near(f.Level, 0.99f, 1, "level");
});
Test("freeze speed scales", () =>
{
    var f = new FreezeMachine(); idle = 0; Run(f, 31, scale: 0.5f); Check(f.Stage == Stage.Frost, "fast"); 
    f = new FreezeMachine(); idle = 0; Run(f, 175, scale: 3); Check(f.Stage == Stage.None, "slow early"); Run(f, 8, scale: 3); Check(f.Stage == Stage.Frost, "slow");
});
Test("film: only the edge frosts, and it starts gently after the film", () =>
{
    var f = new FreezeMachine(); idle = 0; Run(f, 900, hold: true); Check(f.Stage == Stage.Frost && !f.BlocksInput && f.Level > 0.1f && f.Level <= FreezeMachine.Edge + 0.001f, $"{f.Stage} {f.Level}");
    Run(f, 1); Check(f.Stage == Stage.Frost, "froze at once"); Run(f, 55); Check(f.Stage == Stage.Frost, "too early"); Run(f, 8); Check(f.Stage == Stage.Rime, "never goes on");
    Run(f, 2, hold: true); Check(f.Stage == Stage.Frost && f.Level < 0.13f, "rime stays over the film"); f.FreezeNow(); Run(f, 4, hold: true); Check(f.Stage == Stage.Ice, "by hand");
    f = new FreezeMachine(); idle = 0; Run(f, 250); Check(f.BlocksInput, "no ice"); Run(f, 4, hold: true); Check(!f.BlocksInput && f.Level < 0.13f, "ice stays over the film");
});
Test("any movement clears frost", () => { var f = new FreezeMachine(); idle = 0; Run(f, 90); Run(f, 0.05f, true); Check(f.Stage == Stage.None, "still frost"); Run(f, 1.5f, true); Near(f.Level, 0, 0.001f, "level"); });
Test("rime needs about 2 s", () => { var f = new FreezeMachine(); idle = 0; Run(f, 150); Run(f, 1.2f, true); Check(f.Stage == Stage.Rime, "too easy"); Run(f, 1.3f, true); Check(f.Stage == Stage.None, "too hard"); });
Test("ice needs 3-5 s of real shaking", () =>
{
    var f = new FreezeMachine(); idle = 0; Run(f, 245); float t = 0; while (f.Stage == Stage.Ice && t < 20) { Run(f, Dt, true, effort: 0.3f); t += Dt; }
    Near(t, 3, 5, "seconds"); Check(f.Stage == Stage.Breaking && !f.BlocksInput, "input still blocked"); Run(f, 3, true); Check(f.Stage == Stage.None && f.Level == 0, "ice left");
    f = new FreezeMachine(); idle = 0; Run(f, 245); t = 0; while (f.Stage == Stage.Ice && t < 20) { Run(f, Dt, true, effort: 50); t += Dt; } Near(t, 2.9f, 5, "frantic seconds");
});
Test("cracks heal in ~3 s", () => { var f = new FreezeMachine(); idle = 0; Run(f, 245); Run(f, 2.5f, true, effort: 0.33f); Check(f.Crack > 0.6f, "no cracks"); Run(f, 3.4f); Near(f.Crack, 0, 0.01f, "crack"); });
Test("disabled never freezes, but Freeze now does in 3 s", () =>
{ var f = new FreezeMachine(); idle = 0; Run(f, 600, enabled: false); Check(f.Stage == Stage.None, "froze"); f.FreezeNow(); Run(f, 3.2f, enabled: false); Check(f.Stage == Stage.Ice && f.Level > 0.98f, "no ice"); f.Thaw(); Check(!f.BlocksInput && f.Level == 0, "thaw"); });
Test("waking after hours does not freeze at once", () => { var f = new FreezeMachine(); idle = 0; Run(f, 10); f.Advance(10800, 10810, true, false, 1); Check(f.Stage == Stage.None, "froze"); });

Test("world survives a huge time step", () =>
{
    var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings()); w.AdvanceTo(1); w.AdvanceTo(20000); w.AdvanceTo(20000.01);
    var buf = new FlakeInstance[SnowSim.Max]; var fr = w.Read(buf, new RectangleF(1920, 0, 1920, 1080));
    Check(fr.FlakeCount > 0 && fr.Stage == Stage.None, "bad frame"); for (int i = 0; i < fr.FlakeCount; i++) Check(float.IsFinite(buf[i].X), "NaN");
});

RectangleF m1 = new(0, 0, 1920, 1080), m2 = new(1920, 0, 1920, 1080);
World Frozen(bool film1, bool film2)
{
    var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings()); double i = 1; w.Idle = () => i; w.SetFilms([m1, m2], [film1, film2]);
    for (double t = 0; t < 250; t += 0.05) { i += 0.05; w.AdvanceTo(t); } return w;
}
Test("film on one monitor: only the other freezes, input stays free", () =>
{
    var buf = new FlakeInstance[SnowSim.Max]; var w = Frozen(false, true);
    Check(w.Read(buf, m1).Level > 0.95f, "free monitor not frozen"); var film = w.Read(buf, m2); Check(film.Film && film.Level is > 0.1f and <= FreezeMachine.Edge && film.Stage == Stage.Frost && film.Crack == 0, "film covered");
    Check(!w.BlocksInput && w.WatchesInput, "input"); 
    for (double t = 250; t < 256; t += 0.02) { w.AddEffort(0.01f); w.AdvanceTo(t); } Check(w.Stage != Stage.Ice, "cannot be broken");
});
Test("film ends: ice grows in smoothly and blocks again", () =>
{
    var buf = new FlakeInstance[SnowSim.Max]; var w = Frozen(false, true); w.SetFilms([m1, m2], [false, false]); w.AdvanceTo(250.05);
    Check(w.Read(buf, m2).Level < 0.2f, "jump"); Check(w.BlocksInput, "not blocking");
});
Test("films on both monitors: only the edges", () => { var w = Frozen(true, true); Check(w.Stage == Stage.Frost && !w.WatchesInput && w.Read([], m1).Level <= FreezeMachine.Edge, "froze"); });
Test("animation keeps moving after days of uptime", () =>
{
    var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings()); var buf = new FlakeInstance[SnowSim.Max]; w.Skip(5 * 86400); w.AdvanceTo(1);
    float a = w.Read(buf, m1).FogTime; for (int k = 1; k <= 134; k++) w.AdvanceTo(1 + k / 134.0); float b = w.Read(buf, m1).FogTime; Near(b - a, 0.045f, 0.055f, "fog step");
});

WindowBox Box(int l, int t, int r, int b, long id = 1, bool holds = true) => new(id, l, t, r, b, holds);
SnowCaps Snowed(float seconds, params WindowBox[] boxes)
{ var c = new SnowCaps(1); for (float t = 0; t < seconds; t += 0.05f) { c.SetWindows(boxes); c.Advance(0.05f, 0, 1, 40, true); } return c; }
Test("caps: grow over minutes, stop at a sane height", () =>
{
    float a = Snowed(30, Box(100, 300, 900, 800)).HeightAt(1, 500), b = Snowed(120, Box(100, 300, 900, 800)).HeightAt(1, 500), c = Snowed(1800, Box(100, 300, 900, 800)).HeightAt(1, 500);
    Near(a, 1, 10, "30 s"); Check(b > a * 2, $"{a} -> {b}"); Near(c, 20, 36, "30 min");
});
Test("caps: rounded at the corners", () => { var c = Snowed(1800, Box(100, 300, 900, 800)); Check(c.HeightAt(1, 104) < c.HeightAt(1, 500) * 0.5f, "square edge"); });
Test("caps: none on maximised windows or menus", () =>
{ Check(Snowed(300, Box(0, 0, 1920, 1040)).HeightAt(1, 500) == 0, "maximised"); Check(Snowed(300, Box(100, 300, 900, 800, holds: false)).HeightAt(1, 500) == 0, "menu"); });
Test("caps: hidden where another window lies on top", () =>
{ var c = Snowed(120, Box(400, 100, 700, 900, 2), Box(100, 300, 900, 800, 1)); Check(c.HeightAt(1, 550) == 0, "drawn over the front window"); Check(c.HeightAt(1, 200) > 2, "missing beside it"); });
Test("caps: moving a window shakes the snow off", () =>
{ var c = Snowed(200, Box(100, 300, 900, 800)); Check(c.Falling == 0, "falls early"); c.SetWindows([Box(140, 320, 940, 820)]); Check(c.HeightAt(1, 500) == 0 && c.Falling > 30, $"{c.HeightAt(1, 500)} / {c.Falling}"); for (int i = 0; i < 100; i++) c.Advance(0.05f, 0, 1, 0, true); Check(c.Falling == 0, "crumbs never land"); });
Test("caps: closing or minimising drops the snow", () => { var c = Snowed(200, Box(100, 300, 900, 800)); c.SetWindows([]); Check(c.Falling > 30 && c.HeightAt(1, 500) == 0, "stays in the air"); });
Test("caps: resizing keeps the rest of the snow", () => { var c = Snowed(200, Box(100, 300, 900, 800)); float h = c.HeightAt(1, 300); c.SetWindows([Box(100, 300, 700, 800)]); Near(c.HeightAt(1, 300), h - 0.1f, h + 0.1f, "height"); Check(c.HeightAt(1, 800) == 0, "beyond the edge"); });
// One straight pass of the mouse along the cap at the given speed.
void Sweep(SnowCaps c, float speed, int passes = 1, float y = 290) { for (int p = 0; p < passes; p++) for (float x = 300; x < 700; x += speed * Dt) c.Brush(x, y, Math.Min(700, x + speed * Dt), y, Dt); }
Test("brush: resting or creeping mouse leaves the snow alone", () =>
{ var c = Snowed(600, Box(100, 300, 900, 800)); float h = c.HeightAt(1, 500); for (int i = 0; i < 600; i++) c.Brush(500, 290, 500, 290, Dt); Sweep(c, 60); Check(c.HeightAt(1, 500) > h - 0.5f, $"{h} -> {c.HeightAt(1, 500)}"); });
Test("brush: calm passes wear it down layer by layer", () =>
{ var c = Snowed(600, Box(100, 300, 900, 800)); float h = c.HeightAt(1, 500); Sweep(c, 500); float one = c.HeightAt(1, 500); Near(one / h, 0.6f, 0.95f, "after one pass"); Sweep(c, 500, 9); Check(c.HeightAt(1, 500) < h * 0.35f, $"after ten: {c.HeightAt(1, 500)} of {h}"); });
Test("brush: one hard swipe clears most of it and throws crumbs", () =>
{ var c = Snowed(600, Box(100, 300, 900, 800)); float h = c.HeightAt(1, 500); Sweep(c, 3000); Check(c.HeightAt(1, 500) < h * 0.35f, $"{c.HeightAt(1, 500)} of {h}"); Check(c.Falling > 20, "no crumbs"); Near(c.HeightAt(1, 200), h * 0.6f, h * 1.5f, "untouched part"); });
Test("brush: only near the snow, and a cursor jump does nothing", () =>
{ var c = Snowed(600, Box(100, 300, 900, 800)); float h = c.HeightAt(1, 500); Sweep(c, 3000, 3, 500); Sweep(c, 3000, 3, 150); c.Brush(-900, 290, 1800, 290, Dt); Check(c.HeightAt(1, 500) == h, "touched"); });
Test("caps: switching off clears them", () => { var c = Snowed(200, Box(100, 300, 900, 800)); c.Advance(0.05f, 0, 1, 0, false); Check(c.HeightAt(1, 500) == 0, "left"); });

WindowBox Bar(int top = 1040) => new(9, 0, top, 1920, 1080, true, 216);
float Mean(SnowCaps c) { float s = 0; for (int x = 5; x < 1920; x += 10) s += c.HeightAt(9, x); return s / 192; }
void Go(SnowCaps c, float seconds, Action<float>? each = null, bool calm = true) { for (float t = 0; t < seconds; t += 0.02f) { c.Advance(0.02f, 0, 1, 0, true, calm); each?.Invoke(t); } }
Test("drift: grows on the taskbar over many minutes, to about 20 % of the screen", () =>
{ var c = Snowed(120, Bar()); Near(Mean(c), 8, 40, "2 min"); c = new SnowCaps(1); c.SetWindows([Bar()]); float max = 0; for (int i = 0; i < 40000; i++) { c.Advance(0.05f, 0, 1, 0, true, false); max = Math.Max(max, c.HeightAt(9, 900)); } Near(max, 170, 217, "tallest"); });
Test("drift: snow shaken off a window lands on the taskbar under it", () =>
{ var c = Snowed(300, Box(400, 500, 1000, 800), Bar()); float under = c.HeightAt(9, 700), beside = c.HeightAt(9, 1600); c.SetWindows([Bar()]); Go(c, 3); Check(c.HeightAt(9, 700) - under > 8, $"{under} -> {c.HeightAt(9, 700)}"); Check(c.HeightAt(9, 1600) - beside < 3, "landed elsewhere"); });
void Dig(SnowCaps c, float from, float to, float speed, float y, float rest = 0, Action? each = null)
{
    float s = MathF.Sign(to - from) * speed * Dt, x = from; c.Carry(from, y, Dt, true); void Step(float next) { c.Brush(x, y, next, y, Dt); c.Carry(next, y, Dt, true); c.Advance(Dt, 0, 1, 0, true); x = next; each?.Invoke(); }
    while ((to - x) * s > 0) Step(x + s); for (float t = 0; t < rest; t += Dt) Step(x);
}
float Steepest(SnowCaps c) { float m = 0; for (int x = 9; x < 1905; x += 6) m = Math.Max(m, MathF.Abs(c.HeightAt(9, x + 6) - c.HeightAt(9, x))); return m; }
float Top(SnowCaps c, int a, int b) { float t = 0; for (int x = a; x < b; x += 6) t = Math.Max(t, c.HeightAt(9, x)); return t; }
float Sum(SnowCaps c, int a, int b) { float s = 0; for (int x = a; x < b; x += 6) s += c.HeightAt(9, x); return s; }
SnowCaps Heaped() { var c = Snowed(500, Bar()); for (int p = 0; p < 8; p++) { Dig(c, 500, 900, 900, 1012, 1.3f); Dig(c, 1420, 1020, 900, 1012, 1.3f); } Go(c, 2); return c; }
Test("drift: snow goes onto the shovel, no wall of it grows ahead", () =>
{
    var c = Snowed(500, Bar()); float all = Sum(c, 3, 1917), was = Top(c, 100, 1800), ahead = 0; Dig(c, 300, 800, 700, 1012, 0, () => ahead = Math.Max(ahead, Top(c, 100, 1800)));
    Check(c.Load > SnowCaps.Full * 0.7f, $"load {c.Load}"); Check(ahead < was + 6, $"wall {was} -> {ahead}"); Check(c.HeightAt(9, 350) < c.HeightAt(9, 1200) * 0.8f, "no track"); Near((Sum(c, 3, 1917) + c.Load) / all, 0.97f, 1.05f, "snow kept");
});
Test("drift: a stop pours the load out into a heap right there", () =>
{ var c = Snowed(500, Bar()); float was = c.HeightAt(9, 930), all = Sum(c, 3, 1917); Dig(c, 300, 900, 700, 1012, 1.5f); Go(c, 1.5f); Check(c.Load == 0, $"left {c.Load}"); Check(Top(c, 860, 1040) > was + 25, $"{was} -> {Top(c, 860, 1040)}"); Near(Sum(c, 3, 1917) / all, 0.96f, 1.05f, "snow kept"); });
Test("drift: turning back throws the load on ahead", () =>
{ var c = Snowed(500, Bar()); float was = Sum(c, 1000, 1500); Dig(c, 300, 900, 1200, 1012); float load = c.Load; Dig(c, 900, 878, 1200, 1012); Check(c.Load < load * 0.3f, $"kept {c.Load} of {load}"); Go(c, 2); Check(Sum(c, 1000, 1500) > was + load * 0.4f, "did not fly on"); });
Test("drift: with the shovel off the mouse leaves the drift alone, the taskbar can still be shaken", () =>
{
    var c = Snowed(400, Bar()); float all = Mean(c); for (float x = 300; x < 900; x += 12) { c.Brush(x, 1012, x + 12, 1012, Dt, false); c.Carry(x + 12, 1012, Dt, false); } Check(Mean(c) == all && c.Load == 0 && c.ToolAlpha == 0, "touched");
    c.Hand(500, 1060, true); for (int i = 0; i < 110; i++) c.Hand(500 + 60 * MathF.Sin(i * 0.5f), 1060, true); Check(Mean(c) < all * 0.1f, "cannot be shaken");
});
Test("drift: a small jerk back does not spill", () => { var c = Snowed(500, Bar()); Dig(c, 300, 800, 700, 1012); float load = c.Load; Dig(c, 800, 790, 700, 1012); Check(c.Load >= load, $"{load} -> {c.Load}"); });
Test("drift: the load can be lifted and carried over the desktop", () =>
{ var c = Snowed(500, Bar()); Dig(c, 300, 800, 700, 1012); float load = c.Load; for (int i = 0; i < 40; i++) { c.Carry(800 + i * 10, 1012 - i * 15, Dt, true); c.Advance(Dt, 0, 1, 0, true); } Check(c.Load == load && c.ToolAlpha == 1, "lost on the way"); float was = Top(c, 1150, 1400); for (int i = 0; i < 80; i++) { c.Carry(1190, 427, Dt, true); c.Advance(Dt, 0, 1, 0, true); } Go(c, 2.5f); Check(Top(c, 1150, 1400) > was + 15, "did not fall on the taskbar"); });
Test("drift: switched off, the shovel lets go and hides", () => { var c = Snowed(500, Bar()); Dig(c, 300, 800, 700, 1012); for (int i = 0; i < 30; i++) c.Carry(800, 1012, Dt, false); Check(c.Load == 0 && c.ToolAlpha == 0, "still there"); });
Test("drift: snow stays a smooth slope at any speed, no spikes", () =>
{ foreach (float v in new[] { 300f, 900, 2500, 6000 }) { var c = Snowed(500, Bar()); float worst = 0; for (int k = 0; k < 2; k++) Dig(c, 300, 1500, v, 1015, 1, () => worst = Math.Max(worst, Steepest(c))); Check(worst < 16, $"{v} px/s: step of {worst} px between neighbours"); } });
Test("drift: loads gather into a heap, and one pass takes only a part of it", () =>
{ var c = Heaped(); float top = Top(c, 800, 1120); Check(top > 110, $"heap only {top}"); float before = Sum(c, 780, 1140); Dig(c, 700, 1300, 900, 1012); Near(Sum(c, 780, 1140) / before, 0.55f, 0.97f, "share of the heap that stayed"); });
Test("drift: a heap at the seam of two monitors slides over to the other one", () =>
{
    var c = Snowed(300, Bar(), new WindowBox(8, 1920, 1040, 3840, 1080, true, 216)); float was = c.HeightAt(8, 1935); for (int p = 0; p < 8; p++) Dig(c, 1500 - p * 60, 1860, 900, 1012, 1.3f); Go(c, 2);
    float l = c.HeightAt(9, 1917), q = c.HeightAt(8, 1923); Check(q > was + 15, $"nothing came over: {was} -> {q}"); Check(MathF.Abs(l - q) < 7, $"cliff {l} | {q}");
});
int Kicks(float seconds, Func<float, (float, float)> sound) { var m = new StormMeter(); int n = 0; for (float t = 0; t < seconds; t += 0.02f) { var (rms, bass) = sound(t); m.Push(rms, bass, 0.02f); m.Advance(0.02f); if (m.TakeKick() > 0) n++; } return n; }
Test("bass: every hit of a 120 bpm kick shakes once", () => { int n = Kicks(10, t => t % 0.5f < 0.08f ? (0.3f, 0.25f) : (0.12f, 0.02f)); Check(n is >= 17 and <= 20, $"{n} kicks"); });
Test("bass: an even hum, treble beats and silence do not shake", () =>
{ int hum = Kicks(10, _ => (0.3f, 0.25f)), hats = Kicks(10, t => t % 0.25f < 0.05f ? (0.3f, 0.02f) : (0.05f, 0.01f)), none = Kicks(10, _ => (0, 0)); Check(hum <= 1 && hats == 0 && none == 0, $"{hum} {hats} {none}"); });
Test("bass: finds the note", () => { foreach (float f in new[] { 45f, 80, 130 }) { var b = new BassPitch(48000); for (int i = 0; i < 48000; i++) b.Feed(0.2f * MathF.Sin(i * MathF.Tau * f / 48000)); Near(b.Hertz, f * 0.97f, f * 1.03f, "hertz"); } });
Test("drift: bass gathers snow into even mounds, wider for a lower note", () =>
{
    int Mounds(float hertz, out float relief)
    {
        var c = Snowed(400, Bar()); for (int i = 0; i < 24; i++) { for (int k = 0; k < 25; k++) c.Tune(hertz, 0.02f); c.Bump(0.8f); Go(c, 0.5f); }
        int n = 0; float hi = 0, lo = 999; for (int x = 303; x < 1620; x += 6) { float h = c.HeightAt(9, x); hi = Math.Max(hi, h); lo = Math.Min(lo, h); if (h > c.HeightAt(9, x - 18) && h > c.HeightAt(9, x + 18) && h >= c.HeightAt(9, x - 6) && h > c.HeightAt(9, x + 6)) n++; }
        relief = hi - lo; return n;
    }
    int low = Mounds(40, out float a), high = Mounds(110, out float b); Check(a is > 8 and < 60 && b > 5, $"relief {a} / {b}"); Check(high > low * 1.6f && low >= 4, $"{low} mounds at 40 Hz, {high} at 110 Hz");
});
Test("drift: bass leaves no pits and the snow lies still between hits", () =>
{
    var c = Snowed(500, Bar()); var v = new CapVertex[24000]; float pit = 0, still = 0; var last = new float[320];
    for (int i = 0; i < 600; i++)
    {
        c.Tune(60, Dt); if (i % 45 == 0) c.Bump(0.8f); c.Advance(Dt, 0, 1, 0, true); int n = c.Write(v, new RectangleF(0, 0, 1920, 1080), 1); if (i < 90) { for (int j = 0; j < 319; j++) last[j] = v[j * 6].Y; continue; }
        for (int x = 303; x < 1600; x += 6) pit = Math.Max(pit, (c.HeightAt(9, x - 6) + c.HeightAt(9, x + 6)) / 2 - c.HeightAt(9, x));
        for (int j = 0; j < 319; j++) { if (i % 45 > 25) still = Math.Max(still, MathF.Abs(v[j * 6].Y - last[j])); last[j] = v[j * 6].Y; }
    }
    Check(pit < 0.9f && still < 0.35f, $"pit {pit} px, movement per frame at rest {still} px");
});
Test("drift: no pit at the seam of two monitors, whatever the bass plays", () =>
{
    var bad = new List<string>();
    foreach (float hertz in new[] { 0f, 37, 50, 69, 99, 144 })
    {
        var c = Snowed(400, Bar(), new WindowBox(8, 1920, 1040, 3840, 1080, true, 216)); for (int i = 0; i < 160; i++) { for (int k = 0; k < 25; k++) c.Tune(hertz, 0.02f); if (hertz > 0) c.Bump(0.8f); Go(c, 0.5f); }
        float low = 999, seam = 999; for (int x = 303; x < 1700; x += 6) low = Math.Min(low, c.HeightAt(9, x)); for (int x = 1863; x < 1977; x += 6) seam = Math.Min(seam, c.HeightAt(x < 1920 ? 9 : 8, x));
        if (seam < low - 6) bad.Add($"{hertz} Hz: seam {seam:0}, lowest elsewhere {low:0}");
    }
    Check(bad.Count == 0, string.Join("; ", bad));
});
Test("drift: bass makes powder jump, flattens a heap and loses almost no snow", () =>
{
    var c = Heaped();
    float top = Top(c, 700, 1220), all = Mean(c); c.Bump(1); Check(c.Falling > 5, "no powder"); for (int i = 0; i < 40; i++) { c.Bump(1); Go(c, 0.4f); } Go(c, 2); Check(Top(c, 700, 1220) < top - 5, $"heap {top} -> {Top(c, 700, 1220)}"); Near(Mean(c) / all, 0.93f, 1.1f, "snow kept");
});
Test("drift: the shovel shows only over snow on the taskbar", () =>
{ var c = Snowed(400, Bar()); float h = c.HeightAt(9, 900); Check(c.Diggable(900, 1040 - h / 2, false) == 1040, "not over snow"); Check(c.Diggable(900, 500, false) == null && c.Diggable(900, 1070, false) == null, "shown elsewhere"); c = new SnowCaps(1); c.SetWindows([Bar()]); Check(c.Diggable(900, 1035, false) == null, "shown without snow"); });
Test("drift: skimming the top does not dig to the bottom", () =>
{ var c = Snowed(700, Bar()); float h = c.HeightAt(9, 900); Check(h > 100, "low"); for (int p = 0; p < 10; p++) Dig(c, 600, 1200, 900, 1040 - 80); Check(c.HeightAt(9, 900) > 38, $"dug to {c.HeightAt(9, 900)}"); });
Test("drift: one cloud blows both monitors clean", () =>
{
    var two = new[] { Bar(), new WindowBox(8, 1920, 1040, 3840, 1080, true, 216) }; var c = Snowed(300, two); c.CallWind(1); c.Advance(0.02f, 0, 1, 0, true);
    var a = c.Blowing(new RectangleF(0, 0, 1920, 1080)); var b = c.Blowing(new RectangleF(1920, 0, 1920, 1080));
    Check(a.Time >= 0 && b.Time == a.Time && a.Dir == b.Dir, "not one wind"); Check(a.Offset == 0 && b.Offset == 1920 && a.Span == 3840, $"{a.Offset} {b.Offset} {a.Span}");
    Go(c, 6.5f); Check(c.HeightAt(9, 900) < 3 && c.HeightAt(8, 2800) < 3, "snow left");
});
Test("drift: the wind takes both monitors even with a menu open over one taskbar", () =>
{
    foreach (float at in new[] { 1500f, 3400 })
    {
        var two = new[] { Bar(), new WindowBox(8, 1920, 1040, 3840, 1080, true, 216) }; var c = Snowed(300, two); c.SetWindows([Box((int)at, 700, (int)at + 420, 1045, 5, false) with { Popup = true }, .. two]);
        c.CallWind(1); c.Advance(0.02f, 0, 1, 0, true); var a = c.Blowing(new RectangleF(0, 0, 1920, 1080)); var b = c.Blowing(new RectangleF(1920, 0, 1920, 1080));
        Check(a.Time >= 0 && b.Time >= 0 && a.Span == 3840, $"menu at {at}: {a.Time} {b.Time}"); Go(c, 6.5f); Check(c.HeightAt(9, 900) < 3 && c.HeightAt(8, 2800) < 3, "snow left");
    }
});
Test("drift: grabbing the taskbar and shaking clears it, plain dragging does not", () =>
{
    var c = Snowed(400, Bar()); float all = Mean(c); void Hand(float x, float y, bool down) => c.Hand(x, y, down);
    Hand(500, 1060, true); for (int i = 0; i < 40; i++) Hand(500 + i * 10, 1060, true); Hand(900, 1060, false); Check(Mean(c) > all * 0.95f, "one drag");
    Hand(500, 700, true); for (int i = 0; i < 200; i++) Hand(500 + 60 * MathF.Sin(i * 0.5f), 700, true); Hand(500, 700, false); Check(Mean(c) > all * 0.95f, "shook something else");
    Hand(500, 1060, true); for (int i = 0; i < 110; i++) Hand(500 + 60 * MathF.Sin(i * 0.5f), 1060, true); Check(Mean(c) < all * 0.1f, $"{all} -> {Mean(c)}");
});
Test("drift: a full one calls the cartoon wind, which clears everything once", () =>
{
    var c = new SnowCaps(1); c.SetWindows([Bar()]); var v = new RectangleF(0, 0, 1920, 1080); float t = 0; while (c.Blowing(v).Time < 0 && t < 4000) { c.Advance(0.05f, 0, 1, 0, true); t += 0.05f; }
    Near(t, 300, 2400, "seconds until the wind"); Near(Mean(c), 160, 217, "height at that moment"); Go(c, 1.5f); Check(Mean(c) > 140, "blew before inhaling"); Go(c, 5.5f); Check(Mean(c) < 3, $"left {Mean(c)}"); Check(c.Blowing(v).Time < 0, "cloud stays");
});
Test("drift: no wind while the screen is frozen", () => { var c = new SnowCaps(1); c.SetWindows([Bar()]); for (int i = 0; i < 40000; i++) { c.Advance(0.05f, 0, 1, 0, true, false); Check(c.Blowing(new RectangleF(0, 0, 1920, 1080)).Time < 0, "blows"); } });
Test("windows: a helper stretched over the whole monitor covers nothing", () =>
{
    var screen = new Rectangle(0, 0, 2560, 1440); const long Nvidia = 0x8080080; // layered, tool window, never active
    Check(WindowScout.Ghost(Nvidia, screen, screen), "exact size"); Check(WindowScout.Ghost(Nvidia, new Rectangle(0, 0, 2559, 1440), screen), "a pixel short"); Check(WindowScout.Ghost(0x88, screen, screen), "the same overlay while it is open");
    Check(!WindowScout.Ghost(Nvidia, new Rectangle(0, 700, 600, 700), screen), "a flyout is real"); Check(!WindowScout.Ghost(0x100, screen, screen), "a fullscreen game is real"); Check(!WindowScout.Ghost(0x80000, screen, screen), "a layered fullscreen window is real");
});
Test("the exe is not named like a game NVIDIA knows", () => Check(typeof(World).Assembly.GetName().Name == "BassBlizzard", "snowfall.exe is GhostWire: Tokyo in the NVIDIA driver, and its overlay closes at once"));
Test("drift: Start menu in front hides that part", () => { var c = Snowed(300, Box(0, 400, 600, 1040, 5, false) with { Popup = true }, Bar()); Check(c.HeightAt(9, 300) == 0 && c.HeightAt(9, 1000) > 5, "covers the menu"); });

Test("drift: lies over maximised windows, but not over a fullscreen film", () =>
{ var c = Snowed(200, Box(0, 0, 1920, 1040, 5, false), Bar()); Check(c.HeightAt(9, 900) > 5, "no drift"); c = Snowed(200, Box(0, 0, 1920, 1080, 5, false), Bar()); Check(c.HeightAt(9, 900) == 0, "covers the film"); });

WallTests.Run(Test);

string dir = Path.Combine(Path.GetTempPath(), "snowfall-test-" + Environment.ProcessId); Directory.CreateDirectory(dir);
Test("settings round trip", () =>
{ var p = Path.Combine(dir, "a.json"); new Settings { Music = false, Strength = 2, FreezeSpeed = 0 }.Save(p); var s = Settings.Load(p); Check(!s.Music && s.Strength == 2 && s.FreezeSpeed == 0 && s.Snow, "lost"); });
Test("audio: the chosen output wins, the default one steps in while it is away", () =>
{
    Check(AudioListener.Choose("", "std", _ => true) == "std", "nothing chosen"); Check(AudioListener.Choose("cable", "std", x => x == "cable") == "cable", "chosen");
    Check(AudioListener.Choose("cable", "std", _ => false) == "std", "unplugged"); Check(AudioListener.Choose("cable", null, _ => false) == null, "nothing at all");
});
Test("audio: the choice is kept, also in files from older versions", () =>
{
    var p = Path.Combine(dir, "d.json"); new Settings { AudioDevice = "{0.0}.{x}", AudioName = "CABLE" }.Save(p); var s = Settings.Load(p); Check(s.AudioDevice == "{0.0}.{x}" && s.AudioName == "CABLE", "lost");
    File.WriteAllText(p, "{\"Strength\":0}"); Check(Settings.Load(p).AudioDevice == "", "old file"); File.WriteAllText(p, "{\"AudioDevice\":null}"); Check(Settings.Load(p).AudioDevice == "", "null");
});
Test("broken or silly settings fall back", () =>
{
    var p = Path.Combine(dir, "b.json"); File.WriteAllText(p, "{oops"); Check(Settings.Load(p).Strength == 1, "corrupt"); File.WriteAllText(p, "null"); Check(Settings.Load(p).Strength == 1, "null");
    File.WriteAllText(p, "{\"Strength\":99,\"FreezeSpeed\":-4}"); var s = Settings.Load(p); Check(s.Strength is >= 0 and <= 2 && s.FreezeSpeed is >= 0 and <= 2, "range");
    Check(Settings.Load(Path.Combine(dir, "none.json")).Enabled, "missing");
});
Test("unwritable settings do not throw", () => Check(!new Settings().Save(Path.Combine(dir, "no", "such", "x.json")), "claimed success"));
Directory.Delete(dir, true);

const int Win = 0x5B, L = 0x4C, Ctrl = 0xA2, Alt = 0xA4, A = 0x41;
Test("ice swallows typing and clicks", () =>
{ var g = new GuardRules(); g.Engage([]); Check(g.OnKey(A, true).Swallow && g.OnKey(A, false).Swallow && g.OnButton(1, true).Swallow && g.OnButton(1, false).Swallow, "leaked"); });
Test("Win+L passes", () => { var g = new GuardRules(); g.Engage([]); Check(!g.OnKey(Win, true).Swallow && !g.OnKey(L, true).Swallow && !g.OnKey(L, false).Swallow && !g.OnKey(Win, false).Swallow, "blocked"); });
Test("Win or Alt alone is masked, so no menu opens", () => { var g = new GuardRules(); g.Engage([]); g.OnKey(Win, true); Check(g.OnKey(Win, false).Mask, "start menu"); g.OnKey(Alt, true); Check(g.OnKey(Alt, false).Mask, "alt menu"); });
Test("own hotkeys pass, others with Ctrl+Alt do not", () =>
{ var g = new GuardRules(); g.Engage([]); g.OnKey(Ctrl, true); g.OnKey(Alt, true); foreach (int k in new[] { 0x53, 0x46, 0x58, 0x26, 0x28 }) Check(!g.OnKey(k, true).Swallow, $"{k:x}"); Check(g.OnKey(A, true).Swallow, "Ctrl+Alt+A leaked"); });
Test("release of a key or button held before the ice passes once", () =>
{ var g = new GuardRules(); g.Engage([A, 1]); Check(g.OnKey(A, true).Swallow, "repeat leaked"); Check(!g.OnKey(A, false).Swallow, "stuck key"); Check(g.OnKey(A, false).Swallow, "twice"); Check(!g.OnButton(1, false).Swallow, "stuck button"); });
Test("press let through (film running), release in ice: nothing sticks", () =>
{ var g = new GuardRules(); g.Engage([]); g.OnKey(A, true, blocking: false); g.OnButton(1, true, blocking: false); Check(!g.OnKey(A, false).Swallow, "stuck key"); Check(!g.OnButton(1, false).Swallow, "stuck button"); });
Test("holding a key is not effort", () => { var g = new GuardRules(); g.Engage([]); Check(g.OnKey(A, true).Effort > 0, "press"); Check(g.OnKey(A, true).Effort == 0, "repeat"); g.OnKey(A, false); Check(g.OnKey(A, true).Effort > 0, "again"); });

// Opens the real overlay for a moment, so only on request: dotnet run --project Snowfall.Tests -- live
if (args.Contains("live"))
{
    skip = false;
    var ui = new Thread(() =>
    {
        var app = new Snowfall.App(); var file = Path.Combine(AppContext.BaseDirectory, "settings.json");
        ToolStripMenuItem Item(string t) => app.TrayMenu.Items.OfType<ToolStripMenuItem>().SelectMany(i => i.DropDownItems.OfType<ToolStripMenuItem>().Prepend(i)).Single(i => i.Text == t);
        void Flag(string t, Func<Settings, bool> get) => Test("tray: " + t, () =>
        { bool was = get(app.Current); Item(t).PerformClick(); Check(get(app.Current) != was && Item(t).Checked != was && get(Settings.Load(file)) != was, "no change"); Item(t).PerformClick(); Check(get(app.Current) == was, "not back"); });
        Flag("Всё включено", s => s.Enabled); Flag("Падающий снег", s => s.Snow); Flag("Буря под музыку", s => s.Music); Flag("Белая мгла на громких местах", s => s.Whiteout); Flag("Снег на окнах", s => s.Caps); Flag("Сугроб на панели задач", s => s.Drift); Flag("Снег на обоях", s => s.Wallpaper); Flag("Лопатка", s => s.Shovel); Flag("Снег подпрыгивает от баса", s => s.Shake); Flag("Экран замерзает без движения", s => s.Freeze); Flag("При видео на весь экран только иней по краям", s => s.SkipFullscreen);
        void Choice(string t, Func<Settings, int> get) => Test("tray: " + t, () =>
        { foreach (int k in new[] { 0, 2, 1 }) { ((ToolStripMenuItem)Item(t).DropDownItems[k]).PerformClick(); Check(get(app.Current) == k && ((ToolStripMenuItem)Item(t).DropDownItems[k]).Checked, "choice " + k); } });
        Choice("Сколько снега", s => s.Strength + 1); Test("tray: without music Auto gives way to the weakest snow", () => { var auto = (ToolStripMenuItem)Item("Сколько снега").DropDownItems[0]; auto.PerformClick(); Check(app.Current.Strength == SnowAmount.Auto && Settings.Load(file).Strength == SnowAmount.Auto, "not chosen"); Item("Буря под музыку").PerformClick(); Check(app.Current.Strength == 0 && !auto.Enabled && !auto.Checked, "still there"); Item("Буря под музыку").PerformClick(); Check(auto.Enabled && app.Current.Strength == 0, "not back"); ((ToolStripMenuItem)Item("Сколько снега").DropDownItems[2]).PerformClick(); }); Choice("Когда замерзает экран", s => s.FreezeSpeed);
        Test("tray: the sound to listen to", () =>
        {
            var top = Item("Аудиоустройство"); app.FillSound(top); ToolStripMenuItem[] All() => top.DropDownItems.OfType<ToolStripMenuItem>().ToArray(); if (All().Length < 2) return; // no sound card here
            var (id, name) = AudioListener.Outputs()[^1]; All()[^1].PerformClick(); Check(app.Current.AudioDevice == id && Settings.Load(file).AudioName == name && All().Count(i => i.Checked) == 1, "not chosen");
            app.FillSound(top); Check(All()[^1].Checked && !All()[0].Checked, "forgotten"); app.Current.AudioDevice = "gone"; app.FillSound(top); Check(All()[^1].Checked && All()[^1].Text!.EndsWith("(отключено)"), "a missing device is not shown");
            All()[0].PerformClick(); Check(app.Current.AudioDevice == "" && Settings.Load(file).AudioDevice == "" && All().Count(i => i.Checked) == 1, "not back to the default");
        });
        Test("tray: freeze now, then switching freeze off melts at once", () => { Item("Заморозить сейчас").PerformClick(); Check(app.World.Stage == Stage.Ice, "no ice"); Item("Экран замерзает без движения").PerformClick(); Check(app.World.Stage == Stage.None, "ice left"); Item("Экран замерзает без движения").PerformClick(); });
        Test("live: snow grows on wallpapers with a map, windows are followed, and it falls when the map goes away", () =>
        {
            string file = Path.Combine(Path.GetTempPath(), "snowfall-live-" + Environment.ProcessId + ".png"); var s = Screen.PrimaryScreen!.Bounds; File.WriteAllBytes(file, WallTests.Waves(s.Width, s.Height));
            void Pump(double sec, Func<bool>? until = null) { var w = System.Diagnostics.Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < sec && until?.Invoke() != true) { Application.DoEvents(); Thread.Sleep(5); } }
            try
            {
                Check(!app.World.NeedsCovers, "busy without a map"); WallpaperScout.Pretend = Screen.AllScreens.Where(q => q.Bounds.Size == s.Size).Select(q => (file, q.Bounds)).ToList(); Pump(6, () => app.World.NeedsCovers); Check(app.World.NeedsCovers, "map not found"); app.World.GrowWall(600); Pump(0.3); float all = app.World.WallTotal; Check(all > 1000, $"{all}");
                var me = System.Diagnostics.Process.GetCurrentProcess(); double cpu = me.TotalProcessorTime.TotalSeconds; Pump(3); me.Refresh(); Console.WriteLine($"     cpu {(me.TotalProcessorTime.TotalSeconds - cpu) / 3 / Environment.ProcessorCount * 100:0.0}% of the PC with snow on the wallpaper");
                WallpaperScout.Pretend = []; Pump(7, () => !app.World.NeedsCovers); Check(app.World.WallTotal == 0 && !app.World.NeedsCovers, "does not fall");
            }
            finally { WallpaperScout.Pretend = null; File.Delete(file); }
        });
        Test("live: snow lies on a real window, survives, and falls when the window moves", () =>
        {
            using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell", "-NoProfile -WindowStyle Hidden -Command \"Add-Type -AssemblyName System.Windows.Forms; $f=New-Object Windows.Forms.Form; $f.Text='Snow test'; $f.StartPosition='Manual'; $f.Bounds='2100,300,800,300'; $f.TopMost=$true; $t=New-Object Windows.Forms.Timer; $t.Interval=15000; $t.add_Tick({ $f.Left+=60; $t.Interval=2500; if($f.Left -gt 2200){$f.Close()} }); $t.Start(); [void]$f.ShowDialog()\"") { CreateNoWindow = true })!;
            void Pump(double s) { var w = System.Diagnostics.Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s) { Application.DoEvents(); Thread.Sleep(5); } }
            WindowBox? Find() => WindowScout.Look().Cast<WindowBox?>().FirstOrDefault(b => b!.Value.Holds && b.Value.L is > 2090 and < 2130 && b.Value.R - b.Value.L is > 700 and < 810);
            WindowBox? box = null; for (int i = 0; i < 120 && box == null; i++) { Pump(0.2); box = Find(); }
            Check(box != null, "window not found"); long id = box!.Value.Id; Pump(0.3); app.World.GrowCaps(200); Pump(0.5);
            var me = System.Diagnostics.Process.GetCurrentProcess(); double cpu = me.TotalProcessorTime.TotalSeconds; Pump(4); me.Refresh();
            Console.WriteLine($"     cpu {(me.TotalProcessorTime.TotalSeconds - cpu) / 4 / Environment.ProcessorCount * 100:0.0}% of the PC");
            foreach (var bar in WindowScout.Look().Where(b => b.Drift > 0)) Console.WriteLine($"     taskbar {bar.L},{bar.T}: drift {app.World.CapAt(bar.Id, bar.L + 960):0} px of {bar.Drift:0}");
            Check(WindowScout.Look().Any(b => b.Drift > 0 && app.World.CapAt(b.Id, b.L + 960) > 15), "no drift on the taskbar");
            var front = WindowScout.Look().TakeWhile(b => b.Id != id).Where(b => 2500 >= b.L && 2500 < b.R && 300 > b.T && 298 < b.B).ToList(); Check(app.World.CapAt(id, 2500) > 8, $"height {app.World.CapAt(id, 2500)}" + (front.Count > 0 ? ", another window lies over the test window: " + string.Join(" ", front.Select(b => $"{b.L},{b.T} {b.R - b.L}x{b.B - b.T}")) : ""));
            if (Environment.GetEnvironmentVariable("SNOW_PIC") is { } pic) { using var b = new Bitmap(860, 180); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(2070, 240, 0, 0, b.Size); b.Save(pic); }
            float most = 99; for (int i = 0; i < 160 && most > 1; i++) { Pump(0.1); most = Math.Min(most, app.World.CapAt(id, 2500)); } Check(most <= 1, $"still {most}"); other.WaitForExit(6000);
        });
        Test("live: called wind clears the taskbars", () =>
        {
            var t = System.Diagnostics.Stopwatch.StartNew(); Item("Позвать ветер").PerformClick(); while (t.Elapsed.TotalSeconds < 6.3) { Application.DoEvents(); Thread.Sleep(5); }
            foreach (var b in WindowScout.Look().Where(b => b.Drift > 0)) Check(app.World.CapAt(b.Id, b.L + 960) < 3, $"left {app.World.CapAt(b.Id, b.L + 960)}");
        });
        Test("tray: exit", () => { bool done = false; app.ThreadExit += (_, _) => done = true; Item("Выход").PerformClick(); Check(done, "still running"); });
    });
    ui.SetApartmentState(ApartmentState.STA); ui.Start(); ui.Join();
}

Test("flakes: Sven breathes them in and blows them out again", () =>
{
    foreach (int dir in new[] { 1, -1 })
    {
        var s = new SnowSim(new RectangleF(0, 0, 3840, 1080)); var w = new Wind(4); for (int i = 0; i < 600; i++) { w.Advance(0.02f, 0, false); s.Advance(0.02f, 0, 1, w); }
        int before = s.Visible, eaten = 0, back = 0; float x = dir > 0 ? 182 : 3840 - 182, far = 0;
        for (float t = 0; t < 7; t += 1 / 75f)
        {
            w.Advance(1 / 75f, 0, false); s.Advance(1 / 75f, 0, 1, w, null, null, t < SnowCaps.Gone ? new Breath(t, x, 764, dir, 3840) : Breath.None);
            if (t < SnowCaps.Blow) eaten = s.Flakes.Count(f => f.Eaten); else if (t > SnowCaps.Blow + 0.1f) Check(!s.Flakes.Any(f => f.Eaten), "kept in"); if (t is > 3 and < 4) far = Math.Max(far, s.Flakes.Where(f => f.Alpha > 0 && Math.Abs(f.Y - 764) < 200).Average(f => f.VX) * dir);
            if (t is > 3.5f and < 4.5f) back = Math.Max(back, s.Flakes.Count(f => f.Alpha > 0 && (f.X - x) * dir < -100 && f.VX * dir > 500));
            foreach (ref var f in s.Flakes.AsSpan()) if (!float.IsFinite(f.X + f.Y + f.VX + f.VY)) throw new Exception("lost flake");
        }
        Console.WriteLine($"  direction {dir}: {before} flakes, eaten {eaten}, blown at {far:0} px/s, after {s.Visible}"); Check(eaten > before * 0.08f, "hardly any eaten"); Check(far > 300, "not blown"); Check(back < 3, $"{back} came flying from behind him"); Near(s.Visible, before * 0.95f, before * 1.05f, "flakes after");
    }
});
Test("flakes: a cloud that vanishes gives its flakes back to the sky", () =>
{
    var s = new SnowSim(new RectangleF(0, 0, 1920, 1080)); var w = new Wind(4); for (int i = 0; i < 100; i++) s.Advance(0.02f, 0, 1, w); for (float t = 1; t < 2; t += 0.02f) s.Advance(0.02f, 0, 1, w, null, null, new Breath(t, 182, 764, 1, 1920)); Check(s.Flakes.Any(f => f.Eaten), "none eaten");
    for (int i = 0; i < 100; i++) s.Advance(0.02f, 0, 1, w); Check(!s.Flakes.Any(f => f.Eaten || f.Pull > 0), "stuck");
});
Test("flakes: the taskbar stays clean only while its drift is on and it is seen", () =>
{
    foreach (var (drift, film, clean) in new[] { (true, false, true), (false, false, false), (true, true, false) })
    {
        var w = new World(new RectangleF(0, 0, 1920, 1080), new Settings { Drift = drift, Strength = 2 }); var buf = new FlakeInstance[SnowSim.Max]; var bar = new WindowBox(9, 0, 1040, 1920, 1080, true, 200); int over = 0, above = 0;
        for (int i = 0; i < 150; i++)
        {
            w.SetWindows(film ? [new WindowBox(1, 0, 0, 1920, 1080, true), bar] : [bar]); w.AdvanceTo(1 + i * 0.03); if (i < 60) continue; var f = w.Read(buf, new RectangleF(0, 0, 1920, 1080));
            for (int j = 0; j < f.FlakeCount; j++) { if (buf[j].Y - buf[j].Size >= 1080 || buf[j].X < -buf[j].Size || buf[j].X > 1920 + buf[j].Size) continue; if (buf[j].Y + buf[j].Size > 1041) over++; else if (buf[j].Y > 900) above++; }
        }
        Check(above > 100, "no snow above the bar"); Check(clean ? over == 0 : over > 100, $"drift {drift} film {film}: {over} over the bar");
    }
});
Test("flakes: fainter flakes, everything else as before", () =>
{
    (float Flakes, float Small, float Caps) Look(int fade) { var w = new World(new RectangleF(0, 0, 1920, 1080), new Settings { FlakeFade = fade }); var buf = new FlakeInstance[SnowSim.Max]; w.SetWindows([new WindowBox(1, 100, 400, 900, 900, true)]); w.AdvanceTo(1); w.GrowCaps(60); for (int i = 0; i < 60; i++) w.AdvanceTo(1 + i * 0.05); var f = w.Read(buf, new RectangleF(0, 0, 1920, 1080)); var v = new CapVertex[24000]; int n = w.ReadCaps(v, new RectangleF(0, 0, 1920, 1080)); return (buf.Take(f.FlakeCount).Where(x => x.Size > 3.45f).Max(x => x.Alpha), buf.Take(f.FlakeCount).Where(x => x.Size < 3.35f).Max(x => x.Alpha), v.Take(n).Max(x => x.Alpha)); }
    var a = Look(0); var b = Look(1); var c = Look(2); Check(a.Flakes > b.Flakes * 1.5f && b.Flakes > c.Flakes * 1.5f && c.Flakes > 0.1f, $"{a} {b} {c}"); Check(a.Caps == b.Caps && b.Caps == c.Caps, "caps faded too"); Check(a.Small > 0.5f && a.Small == b.Small && b.Small == c.Small, $"small ones faded: {a} {b} {c}");
});
Test("amount: music warms the snow slowly, silence cools it fast, a pause between songs does not", () =>
{
    var a = new SnowAmount(); void Run(float seconds, float storm, int strength = SnowAmount.Auto) { for (float t = 0; t < seconds; t += 0.1f) { float was = a.Factor; a.Advance(0.1f, strength, true, storm > 0, storm); if (t > 0) Check(Math.Abs(a.Factor - was) < 0.05f, "a jump"); } }
    Run(1, 0); Near(a.Factor, 0.025f, 0.027f, "cold"); Run(60, 0.5f); Near(a.Factor, 0.03f, 0.2f, "after 1 minute"); Run(150, 0.5f); Near(a.Factor, 0.35f, 0.6f, "after 3.5"); Run(240, 0.5f); Near(a.Factor, 0.85f, 1.2f, "after 7.5"); Run(330, 0.5f); Near(a.Factor, 1.75f, 1.8f, "after 13");
    Run(9, 0); Near(a.Factor, 1.75f, 1.8f, "pause"); Run(15, 0); Near(a.Factor, 0.9f, 1.5f, "cooling"); Run(55, 0); Near(a.Factor, 0.025f, 0.027f, "cold again");
    Run(1500, 0.15f); Near(a.Factor, 0.6f, 1.2f, "quiet music");
});
Test("amount: every strength floats between its own bounds and flows into another", () =>
{
    foreach (var (strength, low, high) in new[] { (0, 0.026f, 0.45f), (1, 0.45f, 1f), (2, 1f, 1.8f) })
    {
        var a = new SnowAmount(); a.Advance(0.1f, strength, true, false, 0); Near(a.Factor, low - 0.001f, low + 0.001f, "low " + strength); for (int i = 0; i < 9000; i++) a.Advance(0.1f, strength, true, true, 0.6f); Near(a.Factor, high - 0.01f, high + 0.01f, "high " + strength);
        for (int i = 0; i < 10; i++) { float was = a.Factor; a.Advance(0.1f, (strength + 1) % 3, false, true, 0.6f); Check(MathF.Abs(a.Factor - was) < 0.06f, "a jump"); }
        var deaf = new SnowAmount(); deaf.Advance(0.1f, strength, false, false, 0); Near(deaf.Factor, high - 0.001f, high + 0.001f, "without music " + strength);
    }
});
Test("amount: single flakes are small, calm and far apart", () =>
{
    var s = new SnowSim(new RectangleF(0, 0, 3840, 1080)); var w = new Wind(4); float fast = 0; int few = 99, many = 0, holes = 0, looks = 0;
    for (int i = 0; i < 9000; i++)
    {
        w.Advance(0.033f, 0, false); s.Advance(0.033f, 0, SnowAmount.Least, w); if (i < 100 || i % 30 != 0) continue; var on = s.Flakes.Where(f => f.Alpha > 0).ToArray(); looks++;
        few = Math.Min(few, on.Length); many = Math.Max(many, on.Length); fast = Math.Max(fast, on.Max(f => MathF.Abs(f.VX) + f.VY)); Check(on.All(f => f.Size < 3.5f), "a big one"); for (int q = 0; q < 4; q++) if (on.Count(f => f.X >= q * 960 && f.X < q * 960 + 960) < 2) holes++;
    }
    Console.WriteLine($"  {few}..{many} flakes on two monitors, fastest {fast:0} px/s, nearly empty halves of a monitor {100f * holes / looks / 4:0.0}%"); Near(few, 26, 34, "few"); Near(many, 26, 34, "many"); Check(fast < 110, "too fast to follow"); Check(holes < looks * 4 * 0.05f, "holes");
});
Test("settings: Auto needs music", () =>
{
    var p = Path.Combine(Path.GetTempPath(), $"snowfall-auto-{Environment.ProcessId}.json"); try { File.WriteAllText(p, "{\"Strength\":-1}"); Check(Settings.Load(p).Strength == SnowAmount.Auto, "lost"); File.WriteAllText(p, "{\"Strength\":-1,\"Music\":false}"); Check(Settings.Load(p).Strength == 0, "kept without music"); } finally { File.Delete(p); }
});
Test("updates: numbers from GitHub", () =>
{
    Check(Release.Parse("v1.10.0") > Release.Parse("v1.9.3"), "compared as text"); Check(Release.Parse("1.5") == new Version(1, 5, 0), "short"); foreach (var bad in new[] { null, "", "v", "beta", "v1.x" }) Check(Release.Parse(bad) == null, "bad " + bad);
    Check(Release.FromAnswer("{\"tag_name\":\"v1.5.0\"}") == new Version(1, 5, 0), "answer"); foreach (var bad in new[] { "", "[]", "{}", "{\"tag_name\":5}", "<html>" }) Check(Release.FromAnswer(bad) == null, "bad answer " + bad);
});
Test("updates: told once per version, a build without a number keeps quiet", () =>
{
    Version old = new(1, 4, 1), next = new(1, 5, 0); Check(Release.Tell(old, next, ""), "new"); Check(!Release.Tell(old, next, "1.5.0"), "twice"); Check(Release.Tell(old, new(1, 5, 1), "1.5.0"), "the one after");
    Check(!Release.Tell(next, next, "") && !Release.Tell(next, old, ""), "not newer"); Check(!Release.Tell(old, null, ""), "offline"); Check(!Release.Tell(Release.Unknown, next, ""), "no number");
});
SoundScene Scene(Action<SoundScene[]>? change = null) { var a = new[] { new SoundScene { Snow = 1, Presence = 1, Winds = true, Effects = true, Volume = 1, BlowTime = -1 } }; change?.Invoke(a); return a[0]; }
(float L, float R, float Top) Sound(SoundMixer m, float seconds, SoundScene s, bool once = false)
{
    double l = 0, r = 0; float top = 0; int n = 0; var buf = new float[SoundMixer.Rate / 50 * 2];
    for (float t = 0; t < seconds; t += 0.02f) { m.Set(s, 0.02f); if (once) s.Snowy = default; m.Render(buf); for (int i = 0; i < buf.Length; i += 2) { l += buf[i] * buf[i]; r += buf[i + 1] * buf[i + 1]; top = Math.Max(top, Math.Max(Math.Abs(buf[i]), Math.Abs(buf[i + 1]))); n++; } }
    return ((float)Math.Sqrt(l / n), (float)Math.Sqrt(r / n), top);
}
Test("sound: off by default and fully silent when off", () =>
{
    var d = new Settings(); Check(!d.SoundWind && !d.SoundEffects, "on by default"); var m = new SoundMixer(SoundOutput.Load, 1);
    var s = Scene(a => { a[0].Winds = a[0].Effects = false; a[0].Snowy = new Heard { Dug = 100, Fell = 5000, Thrown = 1 }; a[0].BlowTime = 0; a[0].Stage = Stage.Ice; }); Check(Sound(m, 1, s).Top == 0 && m.Silent, "sounds");
});
Test("sound: a storm is louder than calm, music and films quieten it", () =>
{
    float Loud(Action<SoundScene[]> c) { var m = new SoundMixer(SoundOutput.Load, 1); var s = Scene(c); Sound(m, 3, s); return Sound(m, 4, s).L; }
    float calm = Loud(a => a[0].WindLeft = a[0].WindRight = 45), storm = Loud(a => a[0].WindLeft = a[0].WindRight = 1100), music = Loud(a => { a[0].WindLeft = a[0].WindRight = 1100; a[0].Music = true; }), film = Loud(a => { a[0].WindLeft = a[0].WindRight = 1100; a[0].Presence = 0; });
    Console.WriteLine($"  wind rms calm {calm:0.0000} storm {storm:0.0000} under music {music:0.0000}"); Check(calm is > 0.001f and < 0.006f && storm is > 0.015f and < 0.04f && music < storm * 0.6f && film < 1e-4f, $"{calm} {storm} {music} {film}");
});
Test("sound: the wind follows what the flakes do", () =>
{
    foreach (bool loud in new[] { false, true })
    {
        var w = new World(new RectangleF(0, 0, 3840, 1080), new Settings { SoundWind = true }); var m = new SoundMixer(SoundOutput.Load, 1); var buf = new float[SoundMixer.Rate / 25 * 2]; var all = new List<float>();
        for (int i = 0; i < 1500; i++)
        {
            for (int j = 0; j < 2; j++) w.PushAudio(loud ? 0.4f * (1 + 0.4f * MathF.Sin(i)) : 0, loud ? 0.25f * (1 + 0.4f * MathF.Sin(i)) : 0, 0.02f); w.AdvanceTo(1 + i * 0.04); m.Set(w.Listen(), 0.04f); m.Render(buf);
            if (i > 250) { double q = 0; foreach (float x in buf) q += x * x; all.Add((float)Math.Sqrt(q / buf.Length)); }
        }
        all.Sort(); float mid = all[all.Count / 2], top = all[all.Count * 98 / 100]; Console.WriteLine($"  {(loud ? "storm" : "calm ")} median {mid:0.0000} gusts {top:0.0000} storm {w.Storm:0.00}"); Check(loud ? mid > 0.004f && top < 0.05f : top < 0.012f, "loudness");
    }
});
Test("sound: every event is heard, never clips and ends", () =>
{
    foreach (var (name, c) in new (string, Action<SoundScene[]>)[] { ("dig", a => a[0].Snowy.Dug = 80), ("throw", a => a[0].Snowy.Thrown = 1), ("fall", a => a[0].Snowy.Fell = 4000), ("frost", a => a[0].Stage = Stage.Frost), ("ice", a => a[0].Stage = Stage.Ice), ("break", a => a[0].Stage = Stage.Breaking), ("sven", a => a[0].BlowTime = 0) })
    {
        var m = new SoundMixer(SoundOutput.Load, 3); var (l, r, top) = Sound(m, 1.5f, Scene(a => { a[0].Winds = false; c(a); }), once: true); Console.WriteLine($"  {name,-6} peak {top:0.00}"); Check(top is > 0.015f and < 1, $"{name} peak {top}");
        Sound(m, 7, Scene(a => { a[0].Winds = false; a[0].Stage = Stage.None; })); Check(m.Voices == 0 && m.Silent, name + " never ends");
    }
});
Test("sound: digging on the left is heard on the left, Sven turns with his wind", () =>
{
    var m = new SoundMixer(SoundOutput.Load, 2); var a = Sound(m, 2, Scene(x => { x[0].Winds = false; x[0].Snowy = new Heard { Dug = 60, DugAt = -1 }; })); Check(a.L > a.R * 2, $"{a}");
    foreach (int dir in new[] { 1, -1 }) { var s = Sound(new SoundMixer(SoundOutput.Load, 2), 0.7f, Scene(x => { x[0].Winds = false; x[0].BlowTime = 0; x[0].BlowDir = dir; })); Check(dir > 0 ? s.L > s.R * 2 : s.R > s.L * 2, $"dir {dir} {s}"); }
});
Test("sound: own voice is taken away, music on top of it stays", () =>
{
    var m = new SoundMixer(SoundOutput.Load, 5); var own = new OwnVoice(); var alone = new StormMeter(); var song = new StormMeter(); var pure = new StormMeter(); var buf = new float[SoundMixer.Rate / 50 * 2]; var late = new Queue<(float, float)>(); var measure = new OwnVoice(); float k = 1 - MathF.Exp(-MathF.Tau * 150 / SoundMixer.Rate), p1 = 0, p2 = 0;
    for (int i = 0; i < 1000; i++)
    {
        m.Set(Scene(a => { a[0].WindLeft = a[0].WindRight = 1100; a[0].Volume = 1.8f; a[0].Snowy.Dug = 50; }), 0.02f); m.Render(buf); own.Played(buf, i * 0.02); double q = 0, b = 0; for (int j = 0; j < buf.Length; j += 2) { float s = (buf[j] + buf[j + 1]) / 2; p1 += (s - p1) * k; p2 += (p1 - p2) * k; q += s * s; b += p2 * p2; }
        late.Enqueue(((float)Math.Sqrt(q / (buf.Length / 2)), (float)Math.Sqrt(b / (buf.Length / 2)))); if (late.Count < 8) continue; var (loud, bass) = late.Dequeue(); // 160 ms later
        var (l, lb) = own.Remove(loud, bass, i * 0.02); alone.Push(l, lb, 0.02f); alone.Advance(0.02f);
        float beat = 0.2f * (1 + 0.4f * MathF.Sin(i * 0.25f)), low = beat * 0.6f; pure.Push(beat, low, 0.02f); pure.Advance(0.02f); var (g, gb) = own.Remove(MathF.Sqrt(beat * beat + loud * loud), MathF.Sqrt(low * low + bass * bass), i * 0.02); song.Push(g, gb, 0.02f); song.Advance(0.02f);
    }
    Console.WriteLine($"  storm alone {alone.Storm:0.000}, song {pure.Storm:0.00}, song under own wind {song.Storm:0.00}"); Check(alone.Storm < 0.02f && !alone.Playing, "hears itself"); Check(pure.Storm > 0.3f && Math.Abs(song.Storm - pure.Storm) < 0.25f, "song lost");
});
Test("sound: moving a window and throwing from the shovel reach the ear", () =>
{
    var c = new SnowCaps(1); WindowBox B(int l) => new(1, l, 400, l + 900, 900, true); c.SetWindows([B(100)]); for (int i = 0; i < 1200; i++) c.Advance(0.05f, 0, 1, 0, true); c.TakeHeard();
    c.SetWindows([B(300)]); var h = c.TakeHeard(); Check(h.Fell > 500, $"fell {h.Fell}"); Check(c.TakeHeard().Fell == 0, "heard twice");
});

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

partial class Program { static double idle; }
