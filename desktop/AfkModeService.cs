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
                var root = JsonNode.Parse(SubDataReader.ReadAllTextShared(paths.DalamudConfigPath))?.AsObject();
                if (root != null)
                {
                    if (root["DefaultProfile"]?["Plugins"]?["$values"] is JsonArray defPlugins)
                    {
                        foreach (var item in defPlugins)
                        {
                            if (item?["IsEnabled"]?.GetValue<bool>() == true)
                                enabledProfile++;
                        }
                    }

                    if (root["DevPluginLoadLocations"]?["$values"] is JsonArray devLocs)
                    {
                        foreach (var item in devLocs)
                        {
                            if (item?["IsEnabled"]?.GetValue<bool>() == true)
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
            var dcRoot = JsonNode.Parse(rawDc)?.AsObject()
                ?? throw new InvalidDataException("dalamudConfig.json 解析失败（根节点为空）。");

            // 1. 收集 Profile 层原始状态
            var allProfiles = EnumerateProfileObjects(dcRoot);
            foreach (var (profileId, pluginsArr) in allProfiles)
            {
                foreach (var node in pluginsArr)
                {
                    if (node is not JsonObject obj) continue;
                    var internalName = obj["InternalName"]?.GetValue<string>() ?? string.Empty;
                    var workingId = obj["WorkingPluginId"]?.GetValue<string>() ?? string.Empty;
                    var isEnabled = obj["IsEnabled"]?.GetValue<bool>() == true;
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
            if (dcRoot["DevPluginLoadLocations"]?["$values"] is JsonArray devLocs)
            {
                foreach (var node in devLocs)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var isEnabled = obj["IsEnabled"]?.GetValue<bool>() == true;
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
                    if (obj["StartOnBoot"] != null)
                        snapshot.DevPluginBootStates[kv.Key] = obj["StartOnBoot"]!.GetValue<bool>();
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
                    var internalName = obj["InternalName"]?.GetValue<string>() ?? string.Empty;
                    var shouldKeep = keepSet.Contains(internalName);
                    var wasEnabled = obj["IsEnabled"]?.GetValue<bool>() == true;
                    if (!shouldKeep && wasEnabled)
                    {
                        obj["IsEnabled"] = false;
                        profileDisabled++;
                    }
                    else if (shouldKeep && !wasEnabled)
                    {
                        obj["IsEnabled"] = true;
                    }
                }
            }

            // 应用第 2 层：修改本地开发插件 (DevPluginLoadLocations & DevPluginSettings)
            var devDisabled = 0;
            if (dcRoot["DevPluginLoadLocations"]?["$values"] is JsonArray devLocsApply)
            {
                foreach (var node in devLocsApply)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var shouldKeep = devPathsToKeep.Contains(path);
                    if (!shouldKeep && obj["IsEnabled"]?.GetValue<bool>() == true)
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
                    if (!shouldKeep && obj["StartOnBoot"]?.GetValue<bool>() == true)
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
            var dcRoot = JsonNode.Parse(rawDc)?.AsObject()
                ?? throw new InvalidDataException("dalamudConfig.json 解析失败（根节点为空）。");

            // 1. 按项精确还原 Profile 层（保留 A 游期间 Dalamud 新增的其他字段与新装插件）
            var profileLookupById = new Dictionary<(string ProfileId, string WorkingId), bool>();
            var profileLookupByName = new Dictionary<(string ProfileId, string InternalName), bool>();
            foreach (var p in snapshot.ProfilePluginStates)
            {
                if (!string.IsNullOrWhiteSpace(p.WorkingPluginId))
                    profileLookupById[(p.ProfileId, p.WorkingPluginId)] = p.OriginalIsEnabled;
                if (!string.IsNullOrWhiteSpace(p.InternalName))
                    profileLookupByName[(p.ProfileId, p.InternalName.ToLowerInvariant())] = p.OriginalIsEnabled;
            }

            var profileRestored = 0;
            foreach (var (profileId, pluginsArr) in EnumerateProfileObjects(dcRoot))
            {
                foreach (var node in pluginsArr)
                {
                    if (node is not JsonObject obj) continue;
                    var workingId = obj["WorkingPluginId"]?.GetValue<string>() ?? string.Empty;
                    var internalName = obj["InternalName"]?.GetValue<string>() ?? string.Empty;

                    var origEnabled = false;
                    var found = !string.IsNullOrWhiteSpace(workingId) && profileLookupById.TryGetValue((profileId, workingId), out origEnabled);
                    if (!found && !string.IsNullOrWhiteSpace(internalName))
                        found = profileLookupByName.TryGetValue((profileId, internalName.ToLowerInvariant()), out origEnabled);

                    if (found)
                    {
                        var cur = obj["IsEnabled"]?.GetValue<bool>() == true;
                        if (cur != origEnabled)
                        {
                            obj["IsEnabled"] = origEnabled;
                            if (origEnabled) profileRestored++;
                        }
                    }
                }
            }

            // 2. 精确还原本地开发插件 (DevPluginLoadLocations & DevPluginSettings)
            var devRestored = 0;
            if (dcRoot["DevPluginLoadLocations"]?["$values"] is JsonArray devLocs)
            {
                foreach (var node in devLocs)
                {
                    if (node is not JsonObject obj) continue;
                    var path = obj["Path"]?.GetValue<string>() ?? string.Empty;
                    if (snapshot.DevLocationStates.TryGetValue(path, out var origEnabled))
                    {
                        var cur = obj["IsEnabled"]?.GetValue<bool>() == true;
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
                        if (obj["StartOnBoot"]?.GetValue<bool>() != origBoot)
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

    private static List<(string ProfileId, JsonArray Plugins)> EnumerateProfileObjects(JsonObject dcRoot)
    {
        var list = new List<(string, JsonArray)>();

        if (dcRoot["DefaultProfile"] is JsonObject defProf &&
            defProf["Plugins"]?["$values"] is JsonArray defArr)
        {
            var id = defProf["id"]?.GetValue<string>() ?? "DEFAULT";
            list.Add((id, defArr));
        }

        if (dcRoot["SavedProfiles"]?["$values"] is JsonArray savedArr)
        {
            var idx = 0;
            foreach (var item in savedArr)
            {
                if (item is JsonObject prof && prof["Plugins"]?["$values"] is JsonArray arr)
                {
                    var id = prof["id"]?.GetValue<string>() ?? $"SAVED_{idx}";
                    list.Add((id, arr));
                }
                idx++;
            }
        }

        return list;
    }

    private sealed record InstalledManifestInfo(string FolderName, string InternalName, string ManifestPath, bool Disabled);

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
                var node = JsonNode.Parse(SubDataReader.ReadAllTextShared(manifestPath))?.AsObject();
                if (node == null) continue;
                var internalName = node["InternalName"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(internalName))
                    internalName = folderName;
                var disabled = node["Disabled"]?.GetValue<bool>() == true;
                result[folderName] = new InstalledManifestInfo(folderName, internalName, manifestPath, disabled);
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
            var obj = JsonNode.Parse(raw)?.AsObject();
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
                    var node = JsonNode.Parse(SubDataReader.ReadAllTextShared(manifestPath))?.AsObject();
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
