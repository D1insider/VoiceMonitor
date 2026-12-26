using System.IO;
using Microsoft.Win32;

namespace VoiceMonitor;

internal static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "VoiceMonitor";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string { Length: > 0 };
    }

    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        string? executable = Environment.ProcessPath;
        if (executable is null || string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            executable = Path.Combine(AppContext.BaseDirectory, "VoiceMonitor.exe");

        if (!File.Exists(executable))
            throw new FileNotFoundException("VoiceMonitor.exe was not found.", executable);

        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        run.SetValue(ValueName, $"\"{executable}\"", RegistryValueKind.String);
    }
}
