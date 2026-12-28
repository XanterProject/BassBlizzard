using System.Text.Json;
namespace Snowfall.Core;

public sealed class Settings
{
    public bool Enabled { get; set; } = true;
    public bool Snow { get; set; } = true;
    public bool Music { get; set; } = true;
    public bool Whiteout { get; set; } = true;
    public bool Caps { get; set; } = true;
    public bool Drift { get; set; } = true;
    public bool Wallpaper { get; set; } = true;
    public bool Shovel { get; set; } = true;
    public bool Shake { get; set; } = true;
    public bool Freeze { get; set; } = true;
    public bool SkipFullscreen { get; set; } = true;
    public bool SoundWind { get; set; }
    public bool SoundEffects { get; set; }
    public int SoundVolume { get; set; } = 1;
    /// <summary>Ask GitHub about new versions once a day; the last one the user was told about.</summary>
    public bool Updates { get; set; } = true;
    public string ToldVersion { get; set; } = "";
    /// <summary>Bounds between which music moves the amount of snow: 0 weak, 1 medium, 2 strong, SnowAmount.Auto for all of it.</summary>
    public int Strength { get; set; } = 1;
    /// <summary>How well the falling flakes are seen, all but the smallest: 0 normal, 1 half transparent, 2 hardly visible.</summary>
    public int FlakeFade { get; set; }
    public int FreezeSpeed { get; set; } = 1;
    /// <summary>Output the storm listens to; empty for the Windows default. The name is only for the menu while the device is away.</summary>
    public string AudioDevice { get; set; } = "";
    public string AudioName { get; set; } = "";

    /// <summary>Auto lives on music, so without it the weakest snow takes its place.</summary>
    public void Fit() => Strength = Math.Clamp(Strength, Music ? SnowAmount.Auto : 0, 2);
    public float FlakeOpacity => FlakeFade switch { 1 => 0.55f, 2 => 0.25f, _ => 1f };
    public float Loudness => SoundVolume switch { 0 => 0.5f, 2 => 1.8f, _ => 1f };
    public float FreezeScale => FreezeSpeed switch { 0 => 0.5f, 2 => 3f, _ => 1f };


    public static Settings Load(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings();
            s.Fit();
            s.FlakeFade = Math.Clamp(s.FlakeFade, 0, 2);
            s.SoundVolume = Math.Clamp(s.SoundVolume, 0, 2);
            s.FreezeSpeed = Math.Clamp(s.FreezeSpeed, 0, 2); s.AudioDevice ??= ""; s.AudioName ??= ""; s.ToldVersion ??= "";
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Settings(); }
    }

    public bool Save(string path)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
