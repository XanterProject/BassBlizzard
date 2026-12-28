using System.Text.Json;
namespace Snowfall.Core;

/// <summary>Version numbers of the releases on GitHub.</summary>
public static class Release
{
    public static readonly Version Unknown = new(0, 0, 0);

    /// <summary>"v1.5.0" or "1.5" to a number, null for anything else.</summary>
    public static Version? Parse(string? tag)
    {
        if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>The number in GitHub's answer about the latest release, null if there is none.</summary>
    public static Version? FromAnswer(string json)
    {
        try { using var d = JsonDocument.Parse(json); return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? Parse(t.GetString()) : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Should the program speak up by itself? Once per version, and never in a build that does not know its own number.</summary>
    public static bool Tell(Version mine, Version? latest, string told) => latest != null && mine > Unknown && latest > mine && told != latest.ToString(3);
}
