namespace Snowfall.Platform;

static class FullscreenDetector
{
    /// <summary>For each monitor: is some normal window covering it exactly, taskbar included?</summary>
    public static bool[] Covered(Rectangle[] screens)
    {
        var res = new bool[screens.Length]; uint me = (uint)Environment.ProcessId; var name = new char[64];
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || !Native.GetWindowRect(h, out var r)) return true;
            int at = Array.IndexOf(screens, Rectangle.FromLTRB(r.L, r.T, r.R, r.B)); if (at < 0 || res[at]) return true;
            if (((long)Native.GetWindowLongPtrW(h, -20) & (Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW)) != 0) return true;
            Native.GetWindowThreadProcessId(h, out uint pid); if (pid == me) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            string cls = new(name, 0, Native.GetClassNameW(h, name, name.Length));
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow") return true;
            res[at] = true; return true;
        }, 0);
        return res;
    }
}
