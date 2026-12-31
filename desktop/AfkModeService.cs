using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SubGuardManager;

public sealed record AfkModePaths(
    string DalamudConfigPath,
    string InstalledPluginsDir,
    string BackupPath,
    string LastRestoredPath)
{
    public static AfkModePaths Default => new(
        AppPaths.DalamudConfigPath,
        AppPaths.InstalledPluginsDir,
        AppPaths.AfkModeBackupPath,
        AppPaths.AfkModeLastRestoredPath);
}

public sealed class ProfilePluginBackupEntry
{
    public string ProfileId { get; set; } = string.Empty;
    public string WorkingPluginId { get; set; } = string.Empty;
    public string InternalName { get; set; } = string.Empty;
    public bool OriginalIsEnabled { get; set; }
}

public sealed class AfkModeBackupSnapshot
{
    public int Version { get; set; } = 1;
    public long ActivatedAtUnix { get; set; }
    public List<string> KeepPlugins { get; set; } = [];
    public int DisabledPluginCount { get; set; }
    public List<ProfilePluginBackupEntry> ProfilePluginStates { get; set; } = [];
    public Dictionary<string, bool> DevLocationStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> DevPluginBootStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> InstalledManifestStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AfkModeStatus
{
    public bool IsActive { get; init; }
    public long ActivatedAtUnix { get; init; }
    public List<string> KeepPlugins { get; init; } = [];
    public int DisabledBackupCount { get; init; }
    public int CurrentEnabledProfileCount { get; init; }
    public int CurrentEnabledDevCount { get; init; }
    public int TotalInstalledPluginCount { get; init; }
    public bool DalamudConfigExists { get; init; }
}

public sealed class AfkPluginCandidate
{
    public string InternalName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public bool IsCore { get; init; }
    public bool IsDevPlugin { get; init; }
    public bool IsNormallyEnabled { get; init; }
    public bool IsKept { get; init; }
}

public sealed record AfkModeOperationResult(
    bool Success,
    bool IsNowActive,
    int AffectedCount,
    string Message,
    List<string> Details);

/// <summary>
/// 「一键 A 游精简模式」引擎：
/// 开启时完整备份 Dalamud 三层插件控制状态（Profile、installedPlugins manifest、DevPluginLoadLocations/Settings），
/// 仅保留收艇核心插件与自定义白名单；关闭时按项精准还原，不覆盖 A 游期间卫月产生的新配置与插件升级。
/// </summary>
public static class AfkModeService
{
    public static readonly string[] CoreKeepPlugins =
    [
        "SubGuard",
        "AutoRetainer",
        "Lifestream",
        "vnavmesh"
    ];

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static List<string> ParseExtraKeepPlugins(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        return raw
            .Split([',', '，', ';', '；', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static HashSet<string> BuildKeepSet(IEnumerable<string>? extraKeepPlugins)
    {
        var set = new HashSet<string>(CoreKeepPlugins, StringComparer.OrdinalIgnoreCase);
        if (extraKeepPlugins != null)
        {
            foreach (var p in extraKeepPlugins)
            {
                var trimmed = p?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                    set.Add(trimmed);
            }
        }
        return set;
    }

    public static AfkModeStatus GetStatus(AfkModePaths? paths = null)
    {
        paths ??= AfkModePaths.Default;
        var backup = TryLoadBackup(paths.BackupPath);
        var dcExists = File.Exists(paths.DalamudConfigPath);

        var enabledProfile = 0;
        var enabledDev = 0;
        var installedCount = 0;

        if (dcExists)
        {
            try
            {
                var root = JsonNode.Parse(SubDataReader.ReadAllTextShared(paths.DalamudConfigPath)) as JsonObject;
                if (root != null)
                {
                    var activePlugins = GetActiveProfilePluginsArray(root);
                    if (activePlugins != null)
                    {
                        foreach (var item in activePlugins)
                        {
                            if (item is JsonObject obj && GetProfileEntryEnabled(obj))
                                enabledProfile++;
                        }
                    }

                    var devLocs = ExtractJsonArray(root["DevPluginLoadLocations"]);
                    if (devLocs != null)
                    {
                        foreach (var item in devLocs)
                        {
                            if (item is JsonObject obj && obj["IsEnabled"] is JsonValue v && v.TryGetValue<bool>(out var en) && en)
                                enabledDev++;
                        }
                    }
                }
            }
            catch { }
        }

        if (Directory.Exists(paths.InstalledPluginsDir))
        {
            try
            {
                installedCount = Directory.GetDirectories(paths.InstalledPluginsDir).Length;
            }
            catch { }
        }

        return new AfkModeStatus
        {
            IsActive = backup != null,
            ActivatedAtUnix = backup?.ActivatedAtUnix ?? 0,
            KeepPlugins = backup?.KeepPlugins ?? CoreKeepPlugins.ToList(),
            DisabledBackupCount = backup?.DisabledPluginCount ?? 0,
            CurrentEnabledProfileCount = enabledProfile,
            CurrentEnabledDevCount = enabledDev,
            TotalInstalledPluginCount = installedCount,
            DalamudConfigExists = dcExists
        };
    }

    /// <summary>
    /// 扫描本机全部已装常规插件与本地开发插件，供桌面端可视化开关列表选择“额外保留”。
    /// </summary>
    public static List<AfkPluginCandidate> ListAllPlugins(
        IEnumerable<string>? extraKeepPlugins,
        AfkModePaths? paths = null)
    {
        paths ??= AfkModePaths.Default;
        var backup = TryLoadBackup(paths.BackupPath);
        var keepSet = backup != null
            ? new HashSet<string>(backup.KeepPlugins, StringComparer.OrdinalIgnoreCase)
            : BuildKeepSet(extraKeepPlugins);
        var coreSet = new HashSet<string>(CoreKeepPlugins, StringComparer.OrdinalIgnoreCase);

        var installedMap = ScanLatestInstalledManifests(paths.InstalledPluginsDir);
        var byName = new Dictionary<string, (string DisplayName, string Version, bool IsDev, bool NormallyEnabled)>(StringComparer.OrdinalIgnoreCase);

        // 1. 从 installedPlugins 读取友好显示名、版本与默认状态
        foreach (var entry in installedMap.Values)
        {
            var normallyEnabled = backup != null && backup.InstalledManifestStates.TryGetValue(entry.FolderName, out var origDis)
                ? !origDis
                : !entry.Disabled;
            byName[entry.InternalName] = (entry.DisplayName, entry.Version, false, normallyEnabled);
        }

        // 2. 用 DefaultProfile 的原始/当前状态覆盖常规插件是否平时启用
        if (backup != null)
        {
            foreach (var p in backup.ProfilePluginStates)
            {
                if (string.IsNullOrWhiteSpace(p.InternalName)) continue;
                if (byName.TryGetValue(p.InternalName, out var cur))
                    byName[p.InternalName] = (cur.DisplayName, cur.Version, cur.IsDev, p.OriginalIsEnabled);
                else
                    byName[p.InternalName] = (p.InternalName, string.Empty, false, p.OriginalIsEnabled);
            }

            foreach (var kv in backup.DevLocationStates)
            {
                var devName = InferPluginNameFromDllPath(kv.Key);
                if (string.IsNullOrWhiteSpace(devName)) continue;
                if (byName.TryGetValue(devName, out var cur))
                    byName[devName] = (cur.DisplayName, cur.Version, cur.IsDev || !installedMap.ContainsKey(devName), cur.NormallyEnabled || kv.Value);
                else
                    byName[devName] = (devName, "本地开发", true, kv.Value);
            }
        }
        else if (File.Exists(paths.DalamudConfigPath))
        {
            try
            {
                var root = JsonNode.Parse(SubDataReader.ReadAllTextShared(paths.DalamudConfigPath)) as JsonObject;
                if (root != null)
                {
                    var activePlugins = GetActiveProfilePluginsArray(root);
                    if (activePlugins != null)
                    {
                        var seenInProfile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var item in activePlugins)
                        {
                            if (item is not JsonObject obj) continue;
                            var name = GetProfileEntryName(obj);
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            var enabled = GetProfileEntryEnabled(obj);
                            var alreadySeen = !seenInProfile.Add(name);
                            if (byName.TryGetValue(name, out var cur))
                                byName[name] = (cur.DisplayName, cur.Version, cur.IsDev, alreadySeen ? (cur.NormallyEnabled || enabled) : enabled);
                            else
                                byName[name] = (name, string.Empty, false, enabled);
                        }
                    }

                    var devLocs = ExtractJsonArray(root["DevPluginLoadLocations"]);
                    if (devLocs != null)
                    {
                        foreach (var item in devLocs)
                        {
                            if (item is not JsonObject obj) continue;
                            var path = obj["Path"]?.GetValue<string>();
                            if (string.IsNullOrWhiteSpace(path)) continue;
                            var enabled = obj["IsEnabled"] is JsonValue v && v.TryGetValue<bool>(out var en) && en;
                            var devName = InferPluginNameFromDllPath(path);
                            if (string.IsNullOrWhiteSpace(devName)) continue;
                            if (byName.TryGetValue(devName, out var cur))
                                byName[devName] = (cur.DisplayName, cur.Version, cur.IsDev || !installedMap.ContainsKey(devName), cur.NormallyEnabled || enabled);
                            else
                                byName[devName] = (devName, "本地开发", true, enabled);
                        }
                    }
                }
            }
            catch { }
        }

        // 确保 4 个核心收艇插件始终出现在列表顶部
        foreach (var core in CoreKeepPlugins)
        {
            if (!byName.ContainsKey(core))
                byName[core] = (core, string.Empty, false, false);
        }

        return byName
            .Select(kv => new AfkPluginCandidate
            {
                InternalName = kv.Key,
                DisplayName = string.IsNullOrWhiteSpace(kv.Value.DisplayName) ? kv.Key : kv.Value.DisplayName,
                Version = kv.Value.Version,
                IsCore = coreSet.Contains(kv.Key),
                IsDevPlugin = kv.Value.IsDev,
                IsNormallyEnabled = kv.Value.NormallyEnabled,
                IsKept = coreSet.Contains(kv.Key) || keepSet.Contains(kv.Key)
            })
            .OrderByDescending(x => x.IsCore)
            .ThenByDescending(x => x.IsKept)
            .ThenByDescending(x => x.IsNormallyEnabled)
            .ThenBy(x => x.InternalName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static AfkModeOperationResult EnableAfkMode(
        IEnumerable<string>? extraKeepPlugins = null,
        AfkModePaths? paths = null,
        bool skipGameRunningCheck = false)
    {
        paths ??= AfkModePaths.Default;
        var details = new List<string>();

        if (!skipGameRunningCheck && IsGameRunning())
        {
            const string msg = "检测到 FF14 (ffxiv_dx11) 正在运行，请先关闭游戏再开启「一键 A 游精简模式」（避免游戏退出时覆写卫月配置）。";
            return new AfkModeOperationResult(false, false, 0, msg, [msg]);
        }

        if (File.Exists(paths.BackupPath))
        {
            const string msg = "当前已处于「A 游精简模式」且原始备份已存在，为防覆盖备份已阻止重复开启。";
            return new AfkModeOperationResult(false, true, 0, msg, [msg]);
        }

        if (!File.Exists(paths.DalamudConfigPath))
        {
            var msg = $"未找到卫月配置文件：{paths.DalamudConfigPath}。请先正常启动一次 FF14。";
            return new AfkModeOperationResult(false, false, 0, msg, [msg]);
        }

        try
        {
            var keepSet = BuildKeepSet(extraKeepPlugins);
            var snapshot = new AfkModeBackupSnapshot
            {
                Version = 1,
                ActivatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                KeepPlugins = keepSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()
            };

            // 先扫描 installedPlugins，确定每个白名单插件是否已通过正式/自定义库安装
            var installedMap = ScanLatestInstalledManifests(paths.InstalledPluginsDir);
            var installedInternalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in installedMap.Values)
            {
                installedInternalNames.Add(entry.InternalName);
                snapshot.InstalledManifestStates[entry.FolderName] = entry.Disabled;
            }

            // 读取 dalamudConfig.json
            var rawDc = File.ReadAllText(paths.DalamudConfigPath, Encoding.UTF8);
            var dcRoot = JsonNode.Parse(rawDc) as JsonObject
                ?? throw new InvalidDataException("dalamudConfig.json 解析失败（根节点非对象）。");

            // 1. 收集 Profile 层原始状态（同时兼容新版 PluginProfiles 与旧版 DefaultProfile/SavedProfiles）
            var allProfiles = EnumerateProfileObjects(dcRoot);
            foreach (var (profileId, pluginsArr) in allProfiles)
            {
                foreach (var node in pluginsArr)
                {
                    if (node is not JsonObject obj) continue;
                    var internalName = GetProfileEntryName(obj);
                    var workingId = GetProfileEntryWorkingId(obj);
                    var isEnabled = GetProfileEntryEnabled(obj);
                    if (string.IsNullOrWhiteSpace(internalName) && string.IsNullOrWhiteSpace(workingId))
                        continue;

                    snapshot.ProfilePluginStates.Add(new ProfilePluginBackupEntry
                    {
                        ProfileId = profileId,
                        WorkingPluginId = workingId,
                        InternalName = internalName,
                        OriginalIsEnabled = isEnabled
                    });
                }
            }

            // 2. 收集本地开发插件 (DevPluginLoadLocations & DevPluginSettings) 原始状态
            var devPathsToKeep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var devLocs = ExtractJsonArray(dcRoot["DevPluginLoadLocations"]);
            if (devLocs != null)
            {
                foreach (var node in devLocs)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var isEnabled = obj["IsEnabled"] is JsonValue v && v.TryGetValue<bool>(out var en) && en;
                    snapshot.DevLocationStates[path] = isEnabled;

                    // 仅当白名单插件没有在 installedPlugins 中安装、且原本是通过 dev 加载时，保留该 dev 项
                    var devName = InferPluginNameFromDllPath(path);
                    if (isEnabled && keepSet.Contains(devName) && !installedInternalNames.Contains(devName))
                        devPathsToKeep.Add(path);
                }
            }

            if (dcRoot["DevPluginSettings"] is JsonObject devSettings)
            {
                foreach (var kv in devSettings)
                {
                    if (kv.Key == "$type" || kv.Value is not JsonObject obj) continue;
                    if (obj["StartOnBoot"] is JsonValue bv && bv.TryGetValue<bool>(out var startOnBoot))
                        snapshot.DevPluginBootStates[kv.Key] = startOnBoot;
                }
            }

            // 统计即将被暂停的插件数量（按去重名称估算给用户看）
            var newlyDisabledNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in snapshot.ProfilePluginStates)
            {
                if (p.OriginalIsEnabled && !keepSet.Contains(p.InternalName))
                    newlyDisabledNames.Add(p.InternalName);
            }
            foreach (var kv in snapshot.DevLocationStates)
            {
                if (kv.Value && !devPathsToKeep.Contains(kv.Key))
                    newlyDisabledNames.Add(InferPluginNameFromDllPath(kv.Key));
            }
            if (newlyDisabledNames.Count == 0)
            {
                foreach (var entry in installedMap.Values)
                {
                    if (!entry.Disabled && !keepSet.Contains(entry.InternalName))
                        newlyDisabledNames.Add(entry.InternalName);
                }
            }
            snapshot.DisabledPluginCount = newlyDisabledNames.Count;

            // 先安全落盘两份备份（结构化快照 + dalamudConfig 整文件应急备份），再动手修改目标配置
            var backupDir = Path.GetDirectoryName(paths.BackupPath);
            if (!string.IsNullOrEmpty(backupDir))
                Directory.CreateDirectory(backupDir);

            var rawBakPath = paths.DalamudConfigPath + ".afk.bak";
            if (!File.Exists(rawBakPath))
                File.Copy(paths.DalamudConfigPath, rawBakPath, overwrite: false);

            WriteJsonAtomic(paths.BackupPath, JsonSerializer.Serialize(snapshot, WriteOptions));
            details.Add($"已保存原始插件快照（含 {snapshot.ProfilePluginStates.Count} 条 Profile 记录、{snapshot.DevLocationStates.Count} 条开发插件项、{snapshot.InstalledManifestStates.Count} 个插件清单）。");

            // 应用第 1 层：修改 Profile
            var profileDisabled = 0;
            foreach (var (_, pluginsArr) in allProfiles)
            {
                foreach (var node in pluginsArr)
                {
                    if (node is not JsonObject obj) continue;
                    var internalName = GetProfileEntryName(obj);
                    var shouldKeep = keepSet.Contains(internalName);
                    var wasEnabled = GetProfileEntryEnabled(obj);
                    if (!shouldKeep && wasEnabled)
                    {
                        SetProfileEntryEnabled(obj, false);
                        profileDisabled++;
                    }
                    else if (shouldKeep && !wasEnabled)
                    {
                        SetProfileEntryEnabled(obj, true);
                    }
                }
            }

            // 应用第 2 层：修改本地开发插件 (DevPluginLoadLocations & DevPluginSettings)
            var devDisabled = 0;
            var devLocsApply = ExtractJsonArray(dcRoot["DevPluginLoadLocations"]);
            if (devLocsApply != null)
            {
                foreach (var node in devLocsApply)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var shouldKeep = devPathsToKeep.Contains(path);
                    if (!shouldKeep && obj["IsEnabled"] is JsonValue v && v.TryGetValue<bool>(out var en) && en)
                    {
                        obj["IsEnabled"] = false;
                        devDisabled++;
                    }
                }
            }

            if (dcRoot["DevPluginSettings"] is JsonObject devSettingsApply)
            {
                foreach (var kv in devSettingsApply)
                {
                    if (kv.Key == "$type" || kv.Value is not JsonObject obj) continue;
                    var shouldKeep = devPathsToKeep.Contains(kv.Key);
                    if (!shouldKeep && obj["StartOnBoot"] is JsonValue bv && bv.TryGetValue<bool>(out var startOnBoot) && startOnBoot)
                    {
                        obj["StartOnBoot"] = false;
                    }
                }
            }

            WriteJsonAtomic(paths.DalamudConfigPath, dcRoot.ToJsonString(WriteOptions));
            details.Add($"dalamudConfig.json：已暂停 {profileDisabled} 个 Profile 插件与 {devDisabled} 个本地开发插件。");

            // 应用第 3 层：修改 installedPlugins 最新版 manifest 的 Disabled 字段（兼容未启用 Profile 的环境）
            var manifestDisabled = 0;
            foreach (var entry in installedMap.Values)
            {
                var shouldKeep = keepSet.Contains(entry.InternalName);
                var targetDisabled = !shouldKeep;
                if (entry.Disabled != targetDisabled)
                {
                    if (TrySetManifestDisabled(entry.ManifestPath, targetDisabled) && targetDisabled)
                        manifestDisabled++;
                }
            }
            details.Add($"installedPlugins：已将 {manifestDisabled} 个非核心插件清单设为暂停，保留 {string.Join(" / ", snapshot.KeepPlugins)}。");

            var summary = $"已开启「一键 A 游精简模式」：仅保留 {snapshot.KeepPlugins.Count} 个收艇核心插件，已安全备份并暂停 {snapshot.DisabledPluginCount} 个其余插件。";
            return new AfkModeOperationResult(true, true, snapshot.DisabledPluginCount, summary, details);
        }
        catch (Exception ex)
        {
            var msg = $"开启 A 游精简模式失败：{ex.Message}";
            details.Add(msg);
            return new AfkModeOperationResult(false, File.Exists(paths.BackupPath), 0, msg, details);
        }
    }

    public static AfkModeOperationResult DisableAfkModeAndRestore(
        AfkModePaths? paths = null,
        bool skipGameRunningCheck = false)
    {
        paths ??= AfkModePaths.Default;
        var details = new List<string>();

        if (!skipGameRunningCheck && IsGameRunning())
        {
            const string msg = "检测到 FF14 (ffxiv_dx11) 正在运行，请先关闭游戏再还原插件配置（避免游戏退出时覆写卫月配置）。";
            return new AfkModeOperationResult(false, true, 0, msg, [msg]);
        }

        var snapshot = TryLoadBackup(paths.BackupPath);
        if (snapshot == null)
        {
            const string msg = "未找到 A 游模式备份文件，无需还原。";
            return new AfkModeOperationResult(false, false, 0, msg, [msg]);
        }

        if (!File.Exists(paths.DalamudConfigPath))
        {
            var msg = $"未找到卫月配置文件：{paths.DalamudConfigPath}。";
            return new AfkModeOperationResult(false, true, 0, msg, [msg]);
        }

        try
        {
            var rawDc = File.ReadAllText(paths.DalamudConfigPath, Encoding.UTF8);
            var dcRoot = JsonNode.Parse(rawDc) as JsonObject
                ?? throw new InvalidDataException("dalamudConfig.json 解析失败（根节点非对象）。");

            // 1. 按项精确还原 Profile 层（保留 A 游期间 Dalamud 新增的其他字段与新装插件；兼容新旧卫月跨版本格式切换）
            var profileLookupById = new Dictionary<(string ProfileId, string WorkingId), bool>();
            var profileLookupByWorkingOnly = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var profileLookupByName = new Dictionary<(string ProfileId, string InternalName), bool>();
            var profileLookupByNameOnly = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in snapshot.ProfilePluginStates)
            {
                if (!string.IsNullOrWhiteSpace(p.WorkingPluginId))
                {
                    profileLookupById[(p.ProfileId, p.WorkingPluginId)] = p.OriginalIsEnabled;
                    profileLookupByWorkingOnly[p.WorkingPluginId] = p.OriginalIsEnabled;
                }
                if (!string.IsNullOrWhiteSpace(p.InternalName))
                {
                    profileLookupByName[(p.ProfileId, p.InternalName.ToLowerInvariant())] = p.OriginalIsEnabled;
                    profileLookupByNameOnly[p.InternalName] = p.OriginalIsEnabled;
                }
            }

            var profileRestored = 0;
            foreach (var (profileId, pluginsArr) in EnumerateProfileObjects(dcRoot))
            {
                foreach (var node in pluginsArr)
                {
                    if (node is not JsonObject obj) continue;
                    var workingId = GetProfileEntryWorkingId(obj);
                    var internalName = GetProfileEntryName(obj);

                    var origEnabled = false;
                    var found = !string.IsNullOrWhiteSpace(workingId) && profileLookupById.TryGetValue((profileId, workingId), out origEnabled);
                    if (!found && !string.IsNullOrWhiteSpace(workingId))
                        found = profileLookupByWorkingOnly.TryGetValue(workingId, out origEnabled);
                    if (!found && !string.IsNullOrWhiteSpace(internalName))
                        found = profileLookupByName.TryGetValue((profileId, internalName.ToLowerInvariant()), out origEnabled);
                    if (!found && !string.IsNullOrWhiteSpace(internalName))
                        found = profileLookupByNameOnly.TryGetValue(internalName, out origEnabled);

                    if (found)
                    {
                        var cur = GetProfileEntryEnabled(obj);
                        if (cur != origEnabled)
                        {
                            SetProfileEntryEnabled(obj, origEnabled);
                            if (origEnabled) profileRestored++;
                        }
                    }
                }
            }

            // 2. 精确还原本地开发插件 (DevPluginLoadLocations & DevPluginSettings)
            var devRestored = 0;
            var devLocs = ExtractJsonArray(dcRoot["DevPluginLoadLocations"]);
            if (devLocs != null)
            {
                foreach (var node in devLocs)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (snapshot.DevLocationStates.TryGetValue(path, out var origEnabled))
                    {
                        var cur = obj["IsEnabled"] is JsonValue v && v.TryGetValue<bool>(out var en) && en;
                        if (cur != origEnabled)
                        {
                            obj["IsEnabled"] = origEnabled;
                            if (origEnabled) devRestored++;
                        }
                    }
                }
            }

            if (dcRoot["DevPluginSettings"] is JsonObject devSettings)
            {
                foreach (var kv in devSettings)
                {
                    if (kv.Key == "$type" || kv.Value is not JsonObject obj) continue;
                    if (snapshot.DevPluginBootStates.TryGetValue(kv.Key, out var origBoot))
                    {
                        var curBoot = obj["StartOnBoot"] is JsonValue bv && bv.TryGetValue<bool>(out var cur) && cur;
                        if (curBoot != origBoot)
                            obj["StartOnBoot"] = origBoot;
                    }
                }
            }

            WriteJsonAtomic(paths.DalamudConfigPath, dcRoot.ToJsonString(WriteOptions));
            details.Add($"dalamudConfig.json：已精确恢复 {profileRestored} 个 Profile 插件与 {devRestored} 个本地开发插件。");

            // 3. 精确还原 installedPlugins（自动匹配 A 游期间可能已更新的新版本目录）
            var latestInstalled = ScanLatestInstalledManifests(paths.InstalledPluginsDir);
            var manifestRestored = 0;
            foreach (var (folderName, origDisabled) in snapshot.InstalledManifestStates)
            {
                if (latestInstalled.TryGetValue(folderName, out var latestEntry))
                {
                    if (latestEntry.Disabled != origDisabled)
                    {
                        if (TrySetManifestDisabled(latestEntry.ManifestPath, origDisabled) && !origDisabled)
                            manifestRestored++;
                    }
                }
            }
            details.Add($"installedPlugins：已恢复 {manifestRestored} 个插件清单开关（原本禁用的插件保持禁用）。");

            // 归档备份文件，标志正式退出 A 游精简模式
            var archiveDir = Path.GetDirectoryName(paths.LastRestoredPath);
            if (!string.IsNullOrEmpty(archiveDir))
                Directory.CreateDirectory(archiveDir);
            File.Move(paths.BackupPath, paths.LastRestoredPath, overwrite: true);

            var rawBakPath = paths.DalamudConfigPath + ".afk.bak";
            if (File.Exists(rawBakPath))
            {
                try { File.Delete(rawBakPath); } catch { }
            }

            var totalRestored = Math.Max(profileRestored + devRestored, manifestRestored);
            var summary = $"已关闭「一键 A 游精简模式」并精准还原 {totalRestored} 个原有插件，下次启动 FF14 将恢复完整插件环境。";
            return new AfkModeOperationResult(true, false, totalRestored, summary, details);
        }
        catch (Exception ex)
        {
            var msg = $"还原插件配置失败（原始备份仍安全保留）：{ex.Message}";
            details.Add(msg);
            return new AfkModeOperationResult(false, true, 0, msg, details);
        }
    }

    private static bool IsGameRunning()
    {
        var procs = Process.GetProcessesByName("ffxiv_dx11");
        var running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return running;
    }

    private static AfkModeBackupSnapshot? TryLoadBackup(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
                return null;
            var json = SubDataReader.ReadAllTextShared(backupPath);
            return JsonSerializer.Deserialize<AfkModeBackupSnapshot>(json);
        }
        catch
        {
            return null;
        }
    }

    private static JsonArray? ExtractJsonArray(JsonNode? node)
    {
        if (node is JsonArray arr)
            return arr;
        if (node is JsonObject obj && obj["$values"] is JsonArray wrapped)
            return wrapped;
        return null;
    }

    private static string GetProfileEntryName(JsonObject obj)
        => obj["InternalName"]?.GetValue<string>() ?? obj["n"]?.GetValue<string>() ?? string.Empty;

    private static string GetProfileEntryWorkingId(JsonObject obj)
        => obj["WorkingPluginId"]?.GetValue<string>() ?? obj["id"]?.GetValue<string>() ?? string.Empty;

    private static bool GetProfileEntryEnabled(JsonObject obj)
    {
        if (obj["IsEnabled"] is JsonValue v1 && v1.TryGetValue<bool>(out var b1)) return b1;
        if (obj["e"] is JsonValue v2 && v2.TryGetValue<bool>(out var b2)) return b2;
        return false;
    }

    private static void SetProfileEntryEnabled(JsonObject obj, bool enabled)
    {
        if (obj.ContainsKey("IsEnabled"))
            obj["IsEnabled"] = enabled;
        else
            obj["e"] = enabled;
    }

    private static JsonArray? GetActiveProfilePluginsArray(JsonObject dcRoot)
    {
        // 新版卫月格式：PluginProfiles + ActiveProfileGUID
        var profilesArr = ExtractJsonArray(dcRoot["PluginProfiles"]);
        if (profilesArr != null && profilesArr.Count > 0)
        {
            var activeGuid = dcRoot["ActiveProfileGUID"]?.GetValue<string>();
            JsonObject? chosen = null;
            if (!string.IsNullOrWhiteSpace(activeGuid))
            {
                foreach (var item in profilesArr)
                {
                    if (item is JsonObject prof && string.Equals(prof["id"]?.GetValue<string>(), activeGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = prof;
                        break;
                    }
                }
            }

            chosen ??= profilesArr.OfType<JsonObject>().FirstOrDefault();
            if (chosen != null)
                return ExtractJsonArray(chosen["p"]) ?? ExtractJsonArray(chosen["Plugins"]);
        }

        // 旧版卫月格式：DefaultProfile.Plugins.$values
        if (dcRoot["DefaultProfile"] is JsonObject defProf)
            return ExtractJsonArray(defProf["Plugins"]) ?? ExtractJsonArray(defProf["p"]);

        return null;
    }

    private static List<(string ProfileId, JsonArray Plugins)> EnumerateProfileObjects(JsonObject dcRoot)
    {
        var list = new List<(string, JsonArray)>();

        // 1. 新版卫月格式：PluginProfiles（字段：id / n / p）
        var pluginProfiles = ExtractJsonArray(dcRoot["PluginProfiles"]);
        if (pluginProfiles != null)
        {
            var idx = 0;
            foreach (var item in pluginProfiles)
            {
                if (item is JsonObject prof)
                {
                    var arr = ExtractJsonArray(prof["p"]) ?? ExtractJsonArray(prof["Plugins"]);
                    if (arr != null)
                    {
                        var id = prof["id"]?.GetValue<string>() ?? $"PROFILE_{idx}";
                        list.Add((id, arr));
                    }
                }
                idx++;
            }
        }

        // 2. 旧版卫月格式：DefaultProfile + SavedProfiles
        if (dcRoot["DefaultProfile"] is JsonObject defProf)
        {
            var defArr = ExtractJsonArray(defProf["Plugins"]) ?? ExtractJsonArray(defProf["p"]);
            if (defArr != null)
            {
                var id = defProf["id"]?.GetValue<string>() ?? "DEFAULT";
                list.Add((id, defArr));
            }
        }

        var savedArr = ExtractJsonArray(dcRoot["SavedProfiles"]);
        if (savedArr != null)
        {
            var idx = 0;
            foreach (var item in savedArr)
            {
                if (item is JsonObject prof)
                {
                    var arr = ExtractJsonArray(prof["Plugins"]) ?? ExtractJsonArray(prof["p"]);
                    if (arr != null)
                    {
                        var id = prof["id"]?.GetValue<string>() ?? $"SAVED_{idx}";
                        list.Add((id, arr));
                    }
                }
                idx++;
            }
        }

        return list;
    }

    private sealed record InstalledManifestInfo(string FolderName, string InternalName, string DisplayName, string Version, string ManifestPath, bool Disabled);

    private static Dictionary<string, InstalledManifestInfo> ScanLatestInstalledManifests(string installedPluginsDir)
    {
        var result = new Dictionary<string, InstalledManifestInfo>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(installedPluginsDir))
            return result;

        foreach (var pluginDir in Directory.GetDirectories(installedPluginsDir))
        {
            var folderName = Path.GetFileName(pluginDir);
            var verDirs = Directory.GetDirectories(pluginDir);
            if (verDirs.Length == 0)
                continue;

            // 优先按语义版本号降序选最新版本目录，解析失败时回退最后修改时间降序
            var latestVerDir = verDirs
                .OrderByDescending(d => TryParseVersionDir(Path.GetFileName(d)))
                .ThenByDescending(d => Directory.GetLastWriteTimeUtc(d))
                .First();

            var preferredManifest = Path.Combine(latestVerDir, folderName + ".json");
            var manifestPath = File.Exists(preferredManifest)
                ? preferredManifest
                : Directory.GetFiles(latestVerDir, "*.json")
                    .FirstOrDefault(f => !f.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrEmpty(manifestPath) || !File.Exists(manifestPath))
                continue;

            try
            {
                var node = JsonNode.Parse(SubDataReader.ReadAllTextShared(manifestPath)) as JsonObject;
                if (node == null) continue;
                var internalName = node["InternalName"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(internalName))
                    internalName = folderName;
                var displayName = node["Name"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(displayName))
                    displayName = internalName;
                var ver = node["AssemblyVersion"]?.GetValue<string>() ?? Path.GetFileName(latestVerDir);
                var disabled = node["Disabled"]?.GetValue<bool>() == true;
                result[folderName] = new InstalledManifestInfo(folderName, internalName, displayName, ver, manifestPath, disabled);
            }
            catch { }
        }

        return result;
    }

    private static Version TryParseVersionDir(string name)
    {
        var clean = name.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        return Version.TryParse(clean, out var v) ? v : new Version(0, 0, 0, 0);
    }

    private static bool TrySetManifestDisabled(string manifestPath, bool disabled)
    {
        try
        {
            var raw = File.ReadAllText(manifestPath, Encoding.UTF8);
            var obj = JsonNode.Parse(raw) as JsonObject;
            if (obj == null) return false;
            obj["Disabled"] = disabled;
            WriteJsonAtomic(manifestPath, obj.ToJsonString(WriteOptions));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string InferPluginNameFromDllPath(string dllPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(dllPath);
            var baseName = Path.GetFileNameWithoutExtension(dllPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var manifestPath = Path.Combine(dir, baseName + ".json");
                if (File.Exists(manifestPath))
                {
                    var node = JsonNode.Parse(SubDataReader.ReadAllTextShared(manifestPath)) as JsonObject;
                    var internalName = node?["InternalName"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(internalName))
                        return internalName;
                }
            }
            return baseName;
        }
        catch
        {
            return Path.GetFileNameWithoutExtension(dllPath);
        }
    }

    private static void WriteJsonAtomic(string path, string json)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
