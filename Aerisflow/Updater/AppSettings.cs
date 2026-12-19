using System.IO;
using System.Text.Json;

namespace Aerisflow.Updating;

public sealed class AppSettings
{
    public string Channel { get; set; } = "stable";
    public bool AutoStart { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public double Intensity { get; set; } = 0.6;
    public double Opacity { get; set; } = 1.0;
    public bool Melt { get; set; }
    public double Wind { get; set; }
    public double WindSwing { get; set; } = 0.35;
    public double BassReaction { get; set; } = 0.6;
    public double BassSensitivity { get; set; } = 1.0;
    public bool Mist { get; set; } = true;
    public double Speed { get; set; } = 1.0;
    public int TargetFps { get; set; } = 60;
    public double MeltAfterSeconds { get; set; }
    public bool FullscreenOn { get; set; } = true;
    public bool Frost { get; set; } = true;
    public bool Storm { get; set; }
    public int ModeIndex { get; set; }
    public double DriftHeightLimit { get; set; } = 40;
    public string WarmCursorHotkey { get; set; } = "Ctrl+Shift+M";

    public double Wetness { get; set; } = 0;
    public double SnowHue { get; set; } = 205;
    public double SnowSat { get; set; } = 0.12;
    public bool SeparateRainColor { get; set; }
    public double RainHue { get; set; } = 205;
    public double RainSat { get; set; } = 0.3;
    public double MistHue { get; set; } = 205;
    public double MistSat { get; set; } = 0.1;

    public static string PathFile => UpdateConfig.SettingsPath;
    private static string LegacyPathFile => UpdateConfig.LegacySettingsPath;

    public static AppSettings Load()
    {
        string path = PathFile;
        bool migrate = false;
        if (!File.Exists(path) && File.Exists(LegacyPathFile)
            && !string.Equals(path, LegacyPathFile, StringComparison.OrdinalIgnoreCase))
        {
            path = LegacyPathFile;
            migrate = true;
        }

        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
                if (migrate) settings.Save();
                return settings;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(UpdateConfig.DataDir);
            string tmp = PathFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, PathFile, true);
        }
        catch { }
    }
}