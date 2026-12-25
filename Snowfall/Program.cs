using Snowfall.Platform;
namespace Snowfall;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--shot") { Render.Shot.Run(args); return; }
        if (args.Length > 1 && args[0] == "--compile") { Render.Painter.CompileAll(args[1]); return; }
        using var one = new Mutex(true, "Local\\Snowfall-5c1f", out bool first); if (!first) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Fatal: " + e.ExceptionObject);
        Application.ThreadException += (_, e) => Log.Write("UI: " + e.Exception);
        Log.Write("Start"); Render.Gpu.WarmUp();
        ApplicationConfiguration.Initialize();
        Application.Run(new App());
    }
}
