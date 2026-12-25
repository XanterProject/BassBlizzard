namespace Snowfall.Platform;
static class Log
{
    static readonly object Gate = new(); static readonly string File_ = Path.Combine(AppContext.BaseDirectory, "snowfall.log");
    public static void Write(string s)
    {
        lock (Gate)
            try { if (File.Exists(File_) && new FileInfo(File_).Length > 200_000) File.Delete(File_); File.AppendAllText(File_, $"{DateTime.Now:MM-dd HH:mm:ss.fff} {s}\n"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
