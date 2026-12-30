using System.IO;
using System.Text.Json;

namespace VoiceMonitor;

internal sealed class Preferences
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VoiceMonitor", "settings.json");

    public string InputId { get; set; } = "";
    public string OutputId { get; set; } = "";
    public int Volume { get; set; } = 50;
    public bool AutoMonitor { get; set; }
    public bool SpeechOnly { get; set; }
    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "auto";
    public bool CloseToTray { get; set; }
    public bool RememberWindowSize { get; set; } = true;
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    public static Preferences Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath)) ?? new();
                preferences.InputId ??= "";
                preferences.OutputId ??= "";
                if (preferences.Language is not ("ru" or "en"))
                    preferences.Language = "auto";
                if (preferences.Theme is not ("dark" or "light" or "ocean" or "forest" or "plum"))
                    preferences.Theme = "dark";
                preferences.Volume = Math.Clamp(preferences.Volume, 0, 100);
                return preferences;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string temporaryPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
