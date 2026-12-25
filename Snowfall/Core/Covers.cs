namespace Snowfall.Core;

/// <summary>A rectangle in which wallpaper snow must not be seen. Alpha 1 hides it completely.</summary>
public readonly record struct Veil(float L, float T, float R, float B, float Alpha);

/// <summary>
/// What lies over the wallpaper. The overlay is above all windows, so their rectangles are cut out of the snow.
/// A moving window also hides where it just was and where it will be next, or snow would flicker on its edge.
/// </summary>
public sealed class Covers
{
    const double Trail = 0.05, Hold = 0.12, Fade = 0.25; const int Jump = 160;
    sealed class Track { public WindowBox Box; public readonly List<(double At, WindowBox Box)> Past = new(); public bool Seen; }
    readonly Dictionary<long, Track> _windows = new(); readonly List<(double At, WindowBox Box)> _gone = new();

    public List<Veil> All { get; } = new();

    public void Update(IReadOnlyList<WindowBox> windows, double now)
    {
        foreach (var t in _windows.Values) t.Seen = false;
        for (int i = 0; i < windows.Count; i++)
        {
            var b = windows[i]; if (!_windows.TryGetValue(b.Id, out var t)) _windows[b.Id] = t = new Track { Box = b };
            t.Seen = true; t.Past.RemoveAll(p => now - p.At > Trail);
            int far = Math.Max(Math.Max(Math.Abs(b.L - t.Box.L), Math.Abs(b.R - t.Box.R)), Math.Max(Math.Abs(b.T - t.Box.T), Math.Abs(b.B - t.Box.B)));
            if (far > Jump) { _gone.Add((now, t.Box)); t.Past.Clear(); } else if (far > 0) t.Past.Add((now, t.Box));
            t.Box = b;
        }
        foreach (var (id, t) in _windows) if (!t.Seen) { _gone.Add((now, t.Box)); _windows.Remove(id); }
        _gone.RemoveAll(g => now - g.At > Hold + Fade); if (_gone.Count > 60) _gone.RemoveRange(0, _gone.Count - 60);

        All.Clear();
        foreach (var t in _windows.Values)
        {
            var b = t.Box; float l = b.L, u = b.T, r = b.R, d = b.B;
            if (t.Past.Count > 0)
            {
                var o = t.Past[^1].Box; l = Math.Min(l, 2 * b.L - o.L); u = Math.Min(u, 2 * b.T - o.T); r = Math.Max(r, 2 * b.R - o.R); d = Math.Max(d, 2 * b.B - o.B); // one step ahead
                foreach (var (_, p) in t.Past) { l = Math.Min(l, p.L); u = Math.Min(u, p.T); r = Math.Max(r, p.R); d = Math.Max(d, p.B); }
            }
            All.Add(new Veil(l, u, r, d, 1));
        }
        foreach (var (at, b) in _gone) All.Add(new Veil(b.L, b.T, b.R, b.B, (float)Math.Clamp(1 - (now - at - Hold) / Fade, 0, 1)));
    }

    public bool Hidden(float x, float y) { foreach (var v in All) if (v.Alpha > 0.5f && x >= v.L && x < v.R && y >= v.T && y < v.B) return true; return false; }
}
