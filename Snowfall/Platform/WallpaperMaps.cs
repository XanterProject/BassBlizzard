using Snowfall.Core;
namespace Snowfall.Platform;

/// <summary>Reads the shape maps of the pictures on the monitors and remembers them until a file changes. Trouble with a file is logged once.</summary>
sealed class WallpaperMaps(Action<string> log)
{
    readonly Dictionary<Rectangle, (string Path, DateTime Time, long Size, WallScene? Scene)> _known = new(); readonly Dictionary<Rectangle, string> _told = new();

    /// <summary>The snow surfaces of this picture on this monitor, or null if it has no map that fits.</summary>
    public WallScene? Look(string path, Rectangle place)
    {
        try
        {
            var info = new FileInfo(path); if (!info.Exists) { Tell(place, path, "the file is missing"); _known.Remove(place); return null; }
            if (_known.TryGetValue(place, out var k) && k.Path == path && k.Time == info.LastWriteTimeUtc && k.Size == info.Length) return k.Scene;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var map = ShapeMap.Read(file, out string? why); WallScene? scene = null;
            if (map != null && (map.Width != place.Width || map.Height != place.Height)) why = $"its map is {map.Width}x{map.Height}, the monitor {place.Width}x{place.Height}";
            else if (map != null) { scene = new WallScene(map, place); why = null; }
            _known[place] = (path, info.LastWriteTimeUtc, info.Length, scene); if (why != null) Tell(place, path, why); else _told.Remove(place); return scene;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Tell(place, path, e.GetType().Name); return null; } // perhaps still being written: try again next time
    }

    void Tell(Rectangle place, string path, string why)
    { string s = $"No snow on the wallpaper {Path.GetFileName(path)}: {why}"; if (_told.TryGetValue(place, out var old) && old == s) return; _told[place] = s; log(s); }
}
