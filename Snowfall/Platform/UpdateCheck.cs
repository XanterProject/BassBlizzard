using System.Diagnostics;
using System.Reflection;
using Snowfall.Core;
namespace Snowfall.Platform;

/// <summary>Asks GitHub which release is the latest. Sends nothing about the user and downloads nothing else.</summary>
static class UpdateCheck
{
    const string Ask = "https://api.github.com/repos/XanterProject/BassBlizzard/releases/latest";
    public const string Page = "https://github.com/XanterProject/BassBlizzard/releases/latest";
    static readonly HttpClient Http = Make();
    static HttpClient Make() { var h = new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1 << 20 }; h.DefaultRequestHeaders.UserAgent.ParseAdd("BassBlizzard"); return h; } // GitHub refuses requests without a name

    public static Version Mine { get; } = Release.Parse(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)) ?? Release.Unknown;

    /// <summary>Null when offline, refused or anything else goes wrong.</summary>
    public static async Task<Version?> Latest()
    {
        try { return Release.FromAnswer(await Http.GetStringAsync(Ask)); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return null; }
    }
    public static void Open() { try { Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true })?.Dispose(); } catch (Exception e) { Log.Write("Release page: " + e.Message); } }
}
