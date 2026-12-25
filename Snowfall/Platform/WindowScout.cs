using Snowfall.Core;
namespace Snowfall.Platform;

/// <summary>Lists what is on the desktop from front to back, with the borders people actually see.</summary>
static class WindowScout
{
    static readonly char[] Name = new char[64];

    // The snow on the wallpaper must know the windows in every frame. Two render threads ask, so they share one answer.
    static readonly object Gate = new(); static readonly char[] Name2 = new char[64]; static double _asked = -1;

    /// <summary>Hands the world everything that covers the wallpaper at this moment.</summary>
    public static void Follow(World world, double now) { lock (Gate) { if (now - _asked < 0.005) return; _asked = now; world.Cover(List(), now); } }
    internal static List<WindowBox> Over() { lock (Gate) return List(); }

    static bool Covers(IntPtr h)
    {
        long ex = Native.GetWindowLongPtrW(h, -20); if ((ex & Native.WS_EX_TRANSPARENT) != 0) return false; // click-through overlays, ours too
        if ((ex & Native.WS_EX_LAYERED) != 0 && Native.GetLayeredWindowAttributes(h, out _, out byte alpha, out uint how) && (how & 2) != 0 && alpha == 0) return false; // there, but nobody can see it
        return new string(Name2, 0, Native.GetClassNameW(h, Name2, Name2.Length)) is not ("Progman" or "WorkerW");
    }
    static List<WindowBox> List()
    {
        var res = new List<WindowBox>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || !Covers(h) || Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if (Native.DwmGetWindowAttribute(h, 9, out Native.RECT r, 16) != 0 && !Native.GetWindowRect(h, out r) || r.R - r.L < 2 || r.B - r.T < 2) return true;
            res.Add(new WindowBox(h, r.L, r.T, r.R, r.B, false)); return res.Count < 250;
        }, 0);
        return res;
    }

    public static List<WindowBox> Look(bool windows = true, bool taskbar = true)
    {
        var res = new List<WindowBox>(); uint me = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            long ex = Native.GetWindowLongPtrW(h, -20); if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true; // click-through overlays, ours too
            if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            // The plain rectangle includes invisible resize borders; DWM knows the real one.
            if (Native.DwmGetWindowAttribute(h, 9, out Native.RECT r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
            if (r.R - r.L < 2 || r.B - r.T < 2) return true;
            string cls = new(Name, 0, Native.GetClassNameW(h, Name, Name.Length)); if (cls is "Progman" or "WorkerW") return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            bool holds = pid != me && (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) == 0 && r.R - r.L >= 160 && r.B - r.T >= 60
                && !Native.IsZoomed(h) && cls is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "#32768");
            float drift = 0;
            if (taskbar && cls is ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
            {
                var s = Screen.FromRectangle(Rectangle.FromLTRB(r.L, r.T, r.R, r.B)).Bounds; // only a bar lying along the bottom, and not while it is auto-hidden
                if (r.R - r.L > (r.B - r.T) * 3 && r.T > s.Top + s.Height / 2 && r.B <= s.Bottom + 2) drift = s.Height * 0.2f;
            }
            res.Add(new WindowBox(h, r.L, r.T, r.R, r.B, holds && windows || drift > 0, drift,
                drift == 0 && (cls is "Windows.UI.Core.CoreWindow" or "#32768" || (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0))); return res.Count < 200;
        }, 0);
        return res;
    }
}
