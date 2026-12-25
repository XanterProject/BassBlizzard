using System.Runtime.InteropServices;
using Snowfall.Core;
namespace Snowfall.Platform;

/// <summary>Asks Explorer which picture is on each monitor and where the desktop icons are. Only reads: nothing here ever sets a wallpaper.</summary>
sealed class WallpaperScout : IDisposable
{
    const int Pause = 2000;
    readonly Func<World> _world; readonly Func<bool> _wanted; readonly AutoResetEvent _wake = new(false); readonly Thread _thread; volatile bool _quit; readonly WallpaperMaps _maps = new(Log.Write); string? _trouble, _iconTrouble;

    public WallpaperScout(Func<World> world, Func<bool> wanted)
    { _world = world; _wanted = wanted; _thread = new Thread(Loop) { IsBackground = true, Name = "wallpaper", Priority = ThreadPriority.BelowNormal }; _thread.SetApartmentState(ApartmentState.STA); _thread.Start(); }

    /// <summary>Looks at once instead of at the next turn.</summary>
    public void Wake() => _wake.Set();
    public void Dispose() { _quit = true; _wake.Set(); _thread.Join(3000); }

    void Loop()
    {
        while (!_quit)
        {
            if (_wanted())
            {
                var world = _world(); List<WallScene>? scenes = null;
                try
                {
                    scenes = new(); foreach (var (file, place) in Pretend ?? Pictures()) if (_maps.Look(file, place) is { } s) scenes.Add(s);
                    if (_trouble != null) { Log.Write("Wallpapers can be read again"); _trouble = null; }
                }
                catch (Exception e) { scenes = null; if (_trouble != e.Message) Log.Write("Cannot look at the wallpapers: " + (_trouble = e.Message)); } // Explorer restarts, for one; the snow stays as it is
                if (scenes != null)
                {
                    if (scenes.Count > 0) world.SetIcons(IconsOrNone());
                    world.SetWallpapers(scenes);
                }
            }
            _wake.WaitOne(Pause);
        }
    }

    Rectangle[] IconsOrNone()
    {
        try { var r = Icons(); _iconTrouble = null; return r; }
        catch (Exception e) { if (_iconTrouble != e.Message) Log.Write("Cannot find the desktop icons, snow ignores them: " + (_iconTrouble = e.Message)); return []; }
    }

    /// <summary>For the live test only: these pictures instead of the real ones.</summary>
    internal static volatile List<(string File, Rectangle Place)>? Pretend;

    /// <summary>Picture file and place of every monitor that is connected now.</summary>
    internal static List<(string File, Rectangle Place)> Pictures()
    {
        var res = new List<(string, Rectangle)>(); var d = (IDesktopWallpaper)new DesktopWallpaper();
        try
        {
            d.GetMonitorDevicePathCount(out uint n).ThrowIfFailed(); bool spread = d.GetPosition(out int how) >= 0 && how == 5; // one picture across all monitors is not shown one to one
            for (uint i = 0; i < n; i++)
            {
                if (d.GetMonitorDevicePathAt(i, out string? id) < 0 || id == null || d.GetMonitorRECT(id, out var r) < 0) continue; // monitors that are switched off are listed too
                if (d.GetWallpaper(id, out string? file) >= 0 && !string.IsNullOrEmpty(file)) res.Add((file, Rectangle.FromLTRB(r.L, r.T, r.R, r.B)));
            }
            if (spread && res.Count > 1) res.Clear(); return res;
        }
        finally { Marshal.FinalReleaseComObject(d); }
    }

    /// <summary>Cells of the desktop icons with their labels, in desktop pixels. None if the icons are switched off.</summary>
    internal static Rectangle[] Icons()
    {
        var used = new List<object>(); T Keep<T>(T o) where T : class { used.Add(o); return o; }
        try
        {
            var shell = Keep((IShellWindows)new ShellWindows()); object here = 0, root = Type.Missing; shell.FindWindowSW(ref here, ref root, 8, out _, 1, out var found).ThrowIfFailed(); if (found == null) return [];
            Guid top = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), browserId = typeof(IShellBrowser).GUID; ((IServiceProvider)Keep(found)).QueryService(ref top, ref browserId, out var b).ThrowIfFailed();
            ((IShellBrowser)Keep(b)).QueryActiveShellView(out var view).ThrowIfFailed(); Keep(view); ((IShellView)view).GetWindow(out var frame).ThrowIfFailed();
            var list = Native.FindWindowExW(frame, 0, "SysListView32", null); if (list == 0 || !Native.IsWindowVisible(list)) return [];
            var origin = new Native.POINT(); Native.ClientToScreen(list, ref origin); var folder = (IFolderView)view;
            folder.ItemCount(2, out int n).ThrowIfFailed(); folder.GetSpacing(out var cell).ThrowIfFailed(); var res = new List<Rectangle>(n); int size = IconSize();
            for (int i = 0; i < n; i++)
            {
                if (folder.Item(i, out var pidl) < 0) continue;
                try
                {
                    if (folder.GetItemPosition(pidl, out var p) >= 0)
                        res.Add(new Rectangle(origin.X + p.X + size / 2 - cell.X / 2, origin.Y + p.Y - 2, cell.X, cell.Y)); // the position is the picture's, the label is centred under it
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
            return res.ToArray();
        }
        finally { for (int i = used.Count - 1; i >= 0; i--) if (Marshal.IsComObject(used[i])) Marshal.ReleaseComObject(used[i]); }
    }

    static int IconSize()
    { try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Bags\1\Desktop", "IconSize", null) is int n and >= 16 and <= 256 ? n : 48; } catch (Exception e) when (e is IOException or System.Security.SecurityException) { return 48; } }

    // ---- the parts of the shell interfaces needed here; members before the used ones only hold their place in the table ----
    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaper { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void NotUsedHere0();
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string? file);
        [PreserveSig] int GetMonitorDevicePathAt(uint i, [MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetMonitorDevicePathCount(out uint n);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT r);
        void NotUsedHere1(); void NotUsedHere2(); void NotUsedHere3();
        [PreserveSig] int GetPosition(out int position);
    }
    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")] class ShellWindows { }
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        void NotUsedHere0(); void NotUsedHere1(); void NotUsedHere2(); void NotUsedHere3(); void NotUsedHere4(); void NotUsedHere5(); void NotUsedHere6(); void NotUsedHere7();
        [PreserveSig] int FindWindowSW(ref object place, ref object root, int kind, out int window, int options, [MarshalAs(UnmanagedType.IDispatch)] out object? found);
    }
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object found); }
    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellView { [PreserveSig] int GetWindow(out IntPtr h); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void NotUsedHere0(); void NotUsedHere1(); void NotUsedHere2(); void NotUsedHere3(); void NotUsedHere4(); void NotUsedHere5(); void NotUsedHere6(); void NotUsedHere7(); void NotUsedHere8(); void NotUsedHere9(); void NotUsedHere10(); void NotUsedHere11();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }
    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void NotUsedHere0(); void NotUsedHere1(); void NotUsedHere2();
        [PreserveSig] int Item(int i, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint which, out int n);
        void NotUsedHere3(); void NotUsedHere4(); void NotUsedHere5();
        [PreserveSig] int GetItemPosition(IntPtr pidl, out Native.POINT p);
        [PreserveSig] int GetSpacing(out Native.POINT p);
    }
}
static class HResults { public static void ThrowIfFailed(this int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); } }
