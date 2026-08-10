using System.Text.Json;
using System.IO;
using System.Threading;
using System;

namespace RazerBatteryTaskbarCS;

public class AppConfig
{
    // Item #16: Using static readonly shared instances instead of creating new instances on every call.
    private static readonly JsonSerializerOptions _readOptions  = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions { WriteIndented = true };

    public bool NotificationsEnabled { get; set; } = true;
    public int WarningPercentage { get; set; } = 15;
    public bool FullBatteryNotification { get; set; } = true;
    public int LedBrightness { get; set; } = 255;
    public string LedEffect { get; set; } = "Spectrum";
    public string LedColor { get; set; } = "#00FF00";
    
    // Power Saving Settings
    public bool LightingOffWhenDisplayOff { get; set; } = false;
    public int LightingIdleTimeoutSeconds { get; set; } = 0;
    public int DeviceSleepIdleTimeoutSeconds { get; set; } = 300;

    // Performance Settings
    public int Dpi { get; set; } = 800;

    private static string GetConfigPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var appDir = Path.Combine(appData, "razerbatterytaskbar");
        if (!Directory.Exists(appDir)) Directory.CreateDirectory(appDir);
        return Path.Combine(appDir, "config.json");
    }

    public static AppConfig Load()
    {
        var path = GetConfigPath();
        if (!File.Exists(path)) return new AppConfig();
        
        // Phase 4: 3-retry mechanism against Antivirus/OneDrive file locks
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var json = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize<AppConfig>(json, _readOptions);
                if (config != null)
                {
                    if (config.DeviceSleepIdleTimeoutSeconds > 0 && config.DeviceSleepIdleTimeoutSeconds < 60) config.DeviceSleepIdleTimeoutSeconds = 60;
                    if (config.LightingIdleTimeoutSeconds  > 0 && config.LightingIdleTimeoutSeconds  < 60) config.LightingIdleTimeoutSeconds  = 60;
                    // Fix #13: Clamp LedBrightness to prevent out-of-bounds byte cast overflow
                    if (config.LedBrightness < 0)   config.LedBrightness = 0;
                    if (config.LedBrightness > 255) config.LedBrightness = 255;
                }
                return config ?? new AppConfig();
            }
            catch (IOException)
            {
                if (i < 2) Thread.Sleep(50);
            }
            catch
            {
                break; // JSON parse error etc.
            }
        }
        return new AppConfig();
    }

    public void Save()
    {
        // Phase 4: 3-retry mechanism against Antivirus/OneDrive file locks
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var json = JsonSerializer.Serialize(this, _writeOptions);
                File.WriteAllText(GetConfigPath(), json);
                break;
            }
            catch (IOException)
            {
                if (i < 2) Thread.Sleep(50);
            }
            catch
            {
                break;
            }
        }
    }
}
