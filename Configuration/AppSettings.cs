using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace PeripheralBatteryMonitor.Configuration;

internal sealed record AppSettings(bool ShowPanel, string? MonitorDeviceName = null, OverlayPosition Position = OverlayPosition.Taskbar)
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PeripheralBatteryMonitor", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            using var file = File.OpenRead(SettingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(file) ?? new AppSettings(true);
            return Enum.IsDefined(settings.Position) ? settings : settings with { Position = OverlayPosition.Taskbar };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine(ex);
            return new AppSettings(true);
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string temporaryPath = SettingsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
        File.Move(temporaryPath, SettingsPath, overwrite: true);
    }
}
