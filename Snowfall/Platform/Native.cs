using System.Runtime.InteropServices;
namespace Snowfall.Platform;

static partial class Native
{
    public const int WS_EX_TOPMOST = 8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_NOREDIRECTIONBITMAP = 0x200000;
    public const int WM_HOTKEY = 0x312, WM_APP = 0x8000, WM_QUIT = 0x12, WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLL { public int vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLL { public POINT pt; public int data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint size, time; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFO { public int size, w, h; public short planes, bits; public int comp, img, xp, yp, used, imp, c0; }
    public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    public delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32", SetLastError = true)] public static extern IntPtr SetWindowsHookExW(int id, HookProc p, IntPtr mod, uint thread);
    [DllImport("user32")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32")] public static extern int GetMessageW(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32")] public static extern bool PeekMessageW(out MSG m, IntPtr h, uint a, uint b, uint rm);
    [DllImport("user32")] public static extern bool PostThreadMessageW(uint t, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] public static extern IntPtr GetModuleHandleW(IntPtr n);
    [DllImport("user32")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern bool GetLastInputInfo(ref LASTINPUT i);
    [DllImport("user32")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, char[] b, int n);
    [DllImport("user32")] public static extern nint GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int n);
    [DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO b, uint use, out IntPtr bits, IntPtr sec, uint off);
    [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] public static extern bool GdiFlush();

    public static uint LastInputTick() { var i = new LASTINPUT { size = 8 }; GetLastInputInfo(ref i); return i.time; }
    public static double IdleSeconds() => unchecked((uint)Environment.TickCount - LastInputTick()) / 1000.0;
}
