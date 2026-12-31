using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Text.Json;
using Snowfall.Core;

// Is what the wallpaper page makes read by BassBlizzard, and does the page foresee the same snow?
//   dotnet run --project tools/wallpaper-check                 all checks, needs Microsoft Edge
//   ... -- maps    or    ... -- pictures                       one half of them; the halves can run side by side
//   dotnet run --project tools/wallpaper-check -- picture.png  what the program sees in this file
string part = args is ["maps" or "pictures"] ? args[0] : "";
if (args.Length > 0 && part == "")
{
    int bad = 0; foreach (string f in args) { using var s = File.OpenRead(f); var m = ShapeMap.Read(s, out var why); if (m == null) { bad++; Console.WriteLine($"{f}: no map, {why}"); } else Console.WriteLine($"{f}: {m.Width}x{m.Height}, {m.Kinds.Length} shapes, snow on {new WallScene(m, new Rectangle(0, 0, m.Width, m.Height)).Chain.Distinct().Count()} ledges"); }
    return bad;
}

string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../..")), page = Path.Combine(root, "wallpaper"), own = Path.Combine(root, "wallpaper-check");
string? edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }.Select(f => Path.Combine(Environment.GetFolderPath(f), "Microsoft/Edge/Application/msedge.exe")).FirstOrDefault(File.Exists);
if (edge == null) { Console.WriteLine("Microsoft Edge not found"); return 1; }
int port = Random.Shared.Next(20000, 60000), failed = 0, cases = 0; string address = $"http://localhost:{port}/", profile = Directory.CreateTempSubdirectory("wallpaper-check-").FullName;
using var web = new HttpListener(); web.Prefixes.Add(address); web.Start(); var files = new Dictionary<string, byte[]>(); string? end = null;
using var browser = Process.Start(new ProcessStartInfo(edge, ["--headless=new", "--disable-gpu", "--no-first-run", "--user-data-dir=" + profile, address + "check.html?" + part]) { RedirectStandardError = true, RedirectStandardOutput = true })!; browser.BeginErrorReadLine(); browser.BeginOutputReadLine();
var until = Stopwatch.StartNew();
try
{
    while (end == null)
    {
        var next = web.GetContextAsync(); if (!next.Wait(TimeSpan.FromSeconds(Math.Max(1, 100 - until.Elapsed.TotalSeconds)))) { end = "the browser does not answer"; break; }
        var c = next.Result; string path = c.Request.Url!.AbsolutePath; byte[] answer = [];
        if (c.Request.HttpMethod == "POST")
        {
            var body = new MemoryStream(); c.Request.InputStream.CopyTo(body); var data = body.ToArray();
            if (path.StartsWith("/file/")) files[path[6..]] = data; else if (path == "/case") Check(JsonDocument.Parse(data).RootElement); else end = System.Text.Encoding.UTF8.GetString(data);
        }
        else if (path is "/check.html" or "/map.js" or "/detect.js" or "/snow.js" or "/bowls.js" or "/yard.js") { answer = File.ReadAllBytes(Path.Combine(path == "/check.html" ? own : page, path[1..])); c.Response.ContentType = path.EndsWith("js") ? "text/javascript" : "text/html"; }
        else c.Response.StatusCode = 404;
        c.Response.OutputStream.Write(answer); c.Response.Close();
    }
}
finally { browser.Kill(true); browser.WaitForExit(5000); try { Directory.Delete(profile, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
if (end != "") { Console.WriteLine("FAIL page: " + end); failed++; } if (cases != (part == "maps" ? 17 : part == "pictures" ? 5 : 22)) { Console.WriteLine($"FAIL only {cases} cases"); failed++; }
Console.WriteLine(failed == 0 ? $"all {cases} fine" : $"{failed} failed"); return failed == 0 ? 0 : 1;

void Check(JsonElement c)
{
    cases++; string name = c.GetProperty("name").GetString()!; var wrong = new List<string>(); int snowy = 0; float worst = 0;
    var m = ShapeMap.Read(new MemoryStream(files[name]), out var why);
    if (m == null) wrong.Add("refused: " + why);
    else
    {
        if (m.Width != c.GetProperty("w").GetInt32() || m.Height != c.GetProperty("h").GetInt32()) wrong.Add("size");
        if (!m.Kinds.SequenceEqual(c.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()))) wrong.Add("kinds");
        uint h = 2166136261; foreach (byte b in m.Ids) h = (h ^ b) * 16777619; if (h != c.GetProperty("hash").GetUInt32()) wrong.Add("pixels");
        if (m.Bowls.Length != c.GetProperty("bowls").GetInt32()) wrong.Add($"{m.Bowls.Length} bowls");
        if (!c.GetProperty("same").GetBoolean()) wrong.Add("the page cannot read its own file");
        var ledges = WallScene.Trace(m); if (c.TryGetProperty("tops", out var tops)) foreach (var t in tops.EnumerateArray()) { int a = t[0].GetInt32(), b = t[1].GetInt32(), y = t[2].GetInt32(); if (!ledges.Exists(l => l.X == a && l.X + l.Y.Count - 1 == b && l.Y.TrueForAll(v => v == y))) wrong.Add($"no edge at {a}..{b}, {y}"); }
        var s = new WallScene(m, new Rectangle(0, 0, m.Width, m.Height)); int i = 0; // column by column
        foreach (var l in c.GetProperty("ledges").EnumerateArray())
        {
            snowy++; foreach (var q in l.GetProperty("cols").EnumerateArray())
            {
                if (i >= s.Count) break; if (s.Id[i] != l.GetProperty("id").GetInt32() || Math.Abs(s.X[i] - q[0].GetSingle()) > 0.01f) { wrong.Add($"column {i} differs"); break; }
                worst = new[] { worst, Math.Abs(s.Top[i] - q[1].GetSingle()), Math.Abs(s.Bottom[i] - q[2].GetSingle()), Math.Abs(s.Most[i] - q[3].GetSingle()), Math.Abs(s.Sag[i] - q[4].GetSingle()) }.Max(); i++;
            }
        }
        if (i != s.Count) wrong.Add($"{i} columns foreseen, {s.Count} real"); if (worst > 0.25f) wrong.Add($"snow differs by {worst}");
        if (c.TryGetProperty("least", out var least) && snowy < least.GetInt32()) wrong.Add($"only {snowy} ledges"); if (c.TryGetProperty("most", out var most) && snowy > most.GetInt32()) wrong.Add($"{snowy} ledges");
        if (c.TryGetProperty("busy", out var busy) && !busy.GetBoolean()) wrong.Add("not called busy");
        if (name == "empty" ? s.Count > 0 || m.Kinds.Length > 0 : name == "bare" ? s.Count > 0 : name != "grass" && s.Count == 0) wrong.Add("snow count");
    }
    if (wrong.Count > 0) failed++; Console.WriteLine($"{(wrong.Count == 0 ? "ok  " : "FAIL")} {name}: {m?.Kinds.Length} shapes, snow on {snowy} ledges, differs by {worst:0.000} px {string.Join("; ", wrong)}");
}
