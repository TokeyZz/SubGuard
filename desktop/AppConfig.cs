using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace SubGuardManager;

public sealed class ManagerConfig
{
    public string LauncherPath { get; set; } = DetectDefaultLauncherPath();
    public string AccountArg { get; set; } = string.Empty;
    public int ColdStartTimeoutSeconds { get; set; } = 300;

    public bool EnableOfflinePopup { get; set; } = true;
    public bool EnablePopupSound { get; set; } = true;
    public bool AutoLaunchOnPopupTimeout { get; set; } = true;
    public int AutoLaunchTimeoutMinutes { get; set; } = 30;
    public int SnoozeMinutes { get; set; } = 30;

    public bool ShowTrayIcon { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool AutoCheckUpdate { get; set; } = true;
    public string SkippedUpdateVersion { get; set; } = string.Empty;
    public string UniversalisWorld { get; set; } = string.Empty;
    public string AfkExtraKeepPlugins { get; set; } = string.Empty;

    // 模块 A（桌面端房屋防拆提醒）
    public bool EnableDesktopHousingReminder { get; set; } = true;
    public int DesktopHousingWarnDays { get; set; } = 15;
    public string LastHousingReminderDate { get; set; } = string.Empty;

    private static string DetectDefaultLauncherPath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XIVLauncherCN", "XIVLauncherCN.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "XIVLauncherCN", "XIVLauncherCN.exe"),
            @"C:\XIVLauncherCN\XIVLauncherCN.exe"
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return string.Empty;
    }
}

public static class AppLinks
{
    public const string GitHubRepoUrl = "https://github.com/TokeyZz/SubGuard";
    public const string ReleasesLatestUrl = "https://github.com/TokeyZz/SubGuard/releases/latest";
    public const string ReleasesLatestApiUrl = "https://api.github.com/repos/TokeyZz/SubGuard/releases/latest";
    public const string DalamudRepoUrl = "https://raw.githubusercontent.com/TokeyZz/DalamudPlugins/main/repo.json";
}

public static class AppPaths
{
    public static readonly string XivLauncherRoamingDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "XIVLauncherCN");

    public static readonly string SubGuardConfigDir = Path.Combine(
        XivLauncherRoamingDir, "pluginConfigs", "SubGuard");

    public static readonly string ManagerConfigPath = Path.Combine(SubGuardConfigDir, "manager_config.json");
    public static readonly string StateFilePath = Path.Combine(SubGuardConfigDir, "state.json");
    public static readonly string LootHistoryPath = Path.Combine(SubGuardConfigDir, "loot_history.json");
    public static readonly string HousingStatePath = Path.Combine(SubGuardConfigDir, "housing_state.json");
    public static readonly string ColdStartFlagPath = Path.Combine(SubGuardConfigDir, "coldstart.flag");
    public static readonly string AutoRetainerConfigPath = Path.Combine(
        XivLauncherRoamingDir, "pluginConfigs", "AutoRetainer", "DefaultConfig.json");
    public static readonly string LifestreamConfigPath = Path.Combine(
        XivLauncherRoamingDir, "pluginConfigs", "Lifestream", "DefaultConfig.json");
    public static readonly string LauncherConfigPath = Path.Combine(
        XivLauncherRoamingDir, "launcherConfig.json");
    public static readonly string DalamudConfigPath = Path.Combine(
        XivLauncherRoamingDir, "dalamudConfig.json");
    public static readonly string InstalledPluginsDir = Path.Combine(
        XivLauncherRoamingDir, "installedPlugins");
    public static readonly string AfkModeBackupPath = Path.Combine(
        SubGuardConfigDir, "afk_mode_backup.json");
    public static readonly string AfkModeLastRestoredPath = Path.Combine(
        SubGuardConfigDir, "afk_mode_last_restored.json");
    public static readonly string SubGuardInstalledPluginsDir = Path.Combine(
        XivLauncherRoamingDir, "installedPlugins", "SubGuard");
    public static readonly string SubGuardPluginDllPath = Path.Combine(
        XivLauncherRoamingDir, "devPlugins", "SubGuard", "SubGuard.dll");
    public static readonly string SubGuardPluginManifestPath = Path.Combine(
        XivLauncherRoamingDir, "devPlugins", "SubGuard", "SubGuard.json");
    public static readonly string LogFilePath = Path.Combine(SubGuardConfigDir, "manager.log");
}

public static class ConfigStore
{
    private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "FF14SubGuardManager";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static ManagerConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ManagerConfigPath))
            {
                var json = File.ReadAllText(AppPaths.ManagerConfigPath, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<ManagerConfig>(json, JsonOptions);
                if (cfg != null)
                    return cfg;
            }
        }
        catch
        {
            // Fall back to defaults
        }

        return new ManagerConfig();
    }

    public static void Save(ManagerConfig cfg)
    {
        Directory.CreateDirectory(AppPaths.SubGuardConfigDir);
        var tmp = AppPaths.ManagerConfigPath + ".tmp";
        var json = JsonSerializer.Serialize(cfg, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, AppPaths.ManagerConfigPath, overwrite: true);
    }

    public static void ApplyStartupRegistry(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegPath, writable: true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                    key.SetValue(RunValueName, $"\"{exePath}\" --minimized");
            }
            else
            {
                if (key.GetValue(RunValueName) != null)
                    key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }
}
