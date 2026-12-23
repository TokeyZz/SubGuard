using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SubGuardManager;

public enum CheckSeverity
{
    Ok,
    Warning,
    Error
}

public sealed class ConfigCheckItem
{
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public CheckSeverity Severity { get; init; } = CheckSeverity.Ok;
    public bool CanAutoFix { get; init; }
}

public sealed class ConfigAuditReport
{
    public List<ConfigCheckItem> Items { get; init; } = [];
    public int OkCount => Items.Count(x => x.Severity == CheckSeverity.Ok);
    public int IssueCount => Items.Count(x => x.Severity != CheckSeverity.Ok);
    public int AutoFixableCount => Items.Count(x => x.Severity != CheckSeverity.Ok && x.CanAutoFix);
}

public sealed record ConfigRepairResult(bool Success, int FixedCount, List<string> Logs, string Summary);

public static class ConfigDoctor
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static ConfigAuditReport RunAudit()
    {
        var items = new List<ConfigCheckItem>();

        AuditSubGuardPlugin(items);
        AuditAutoRetainer(items);
        AuditLifestream(items);
        AuditLauncher(items);
        AuditAfkMode(items);

        return new ConfigAuditReport { Items = items };
    }

    public static ConfigRepairResult RunSafeRepair(bool includeExitLauncherWhenGameExit = true)
    {
        var logs = new List<string>();
        var fixedCount = 0;

        if (Process.GetProcessesByName("ffxiv_dx11").Length > 0)
        {
            const string msg = "检测到 FF14 (ffxiv_dx11) 正在运行，为防止配置被插件内存覆盖，已取消写入。请先关闭游戏再点修复。";
            logs.Add(msg);
            return new ConfigRepairResult(false, 0, logs, msg);
        }

        // 1. 修复 AutoRetainer\DefaultConfig.json
        if (!File.Exists(AppPaths.AutoRetainerConfigPath))
        {
            logs.Add("未找到 AutoRetainer 配置文件（DefaultConfig.json），请先在游戏内安装并启动一次 AutoRetainer。");
        }
        else
        {
            try
            {
                var raw = File.ReadAllText(AppPaths.AutoRetainerConfigPath, Encoding.UTF8);
                var root = JsonNode.Parse(raw)?.AsObject();
                if (root == null)
                {
                    logs.Add("AutoRetainer 配置文件解析失败（根节点为空）。");
                }
                else
                {
                    var changed = false;

                    // MultiModeType: 0=Retainers, 1=Submersibles, 2=Everything
                    var mmType = root["MultiModeType"]?.GetValue<int>() ?? 0;
                    if (mmType != 1 && mmType != 2)
                    {
                        root["MultiModeType"] = 2;
                        logs.Add($"AutoRetainer: MultiModeType {mmType} → 2（雇员+潜水艇全部启用）");
                        fixedCount++;
                        changed = true;
                    }

                    if (root["SubsAutoResend2"]?.GetValue<bool>() != true)
                    {
                        root["SubsAutoResend2"] = true;
                        logs.Add("AutoRetainer: SubsAutoResend2 → true（收艇后自动重派）");
                        fixedCount++;
                        changed = true;
                    }

                    if (root["MultiHETOnEnable"]?.GetValue<bool>() != true)
                    {
                        root["MultiHETOnEnable"] = true;
                        logs.Add("AutoRetainer: MultiHETOnEnable → true（启用时自动进部队房/工房）");
                        fixedCount++;
                        changed = true;
                    }

                    var gtp = root["GlobalTeleportOptions"]?.AsObject();
                    if (gtp == null)
                    {
                        gtp = new JsonObject();
                        root["GlobalTeleportOptions"] = gtp;
                    }
                    if (gtp["Enabled"]?.GetValue<bool>() != true)
                    {
                        gtp["Enabled"] = true;
                        logs.Add("AutoRetainer: GlobalTeleportOptions.Enabled → true（开启全局自动传送）");
                        fixedCount++;
                        changed = true;
                    }
                    if (gtp["Deployables"]?.GetValue<bool>() != true)
                    {
                        gtp["Deployables"] = true;
                        logs.Add("AutoRetainer: GlobalTeleportOptions.Deployables → true（开启远航自动传送回工房）");
                        fixedCount++;
                        changed = true;
                    }

                    if (root["OfflineData"] is JsonArray offlineArr)
                    {
                        foreach (var node in offlineArr)
                        {
                            if (node is not JsonObject ch) continue;
                            if (ch["OfflineSubmarineData"] is not JsonArray subArr || subArr.Count == 0)
                                continue;

                            var charLabel = $"{ch["Name"]?.GetValue<string>() ?? "?"}@{ch["World"]?.GetValue<string>() ?? "?"}";

                            if (ch["WorkshopEnabled"]?.GetValue<bool>() != true)
                            {
                                ch["WorkshopEnabled"] = true;
                                logs.Add($"AutoRetainer [{charLabel}]: WorkshopEnabled → true（启用角色潜水艇 MultiMode）");
                                fixedCount++;
                                changed = true;
                            }

                            if (ch["AutoFuelPurchase"]?.GetValue<bool>() != true)
                            {
                                ch["AutoFuelPurchase"] = true;
                                logs.Add($"AutoRetainer [{charLabel}]: AutoFuelPurchase → true（开启自动补购青磷水）");
                                fixedCount++;
                                changed = true;
                            }

                            var enabledSubs = ch["EnabledSubs"] as JsonArray;
                            if (enabledSubs == null)
                            {
                                enabledSubs = new JsonArray();
                                ch["EnabledSubs"] = enabledSubs;
                            }

                            var existingNames = new HashSet<string>(
                                enabledSubs.Select(x => x?.GetValue<string>() ?? string.Empty).Where(s => !string.IsNullOrEmpty(s)),
                                StringComparer.Ordinal);

                            var addedSubs = new List<string>();
                            foreach (var sNode in subArr)
                            {
                                var sName = sNode?["Name"]?.GetValue<string>();
                                if (!string.IsNullOrWhiteSpace(sName) && !existingNames.Contains(sName))
                                {
                                    enabledSubs.Add(sName);
                                    existingNames.Add(sName);
                                    addedSubs.Add(sName);
                                }
                            }

                            if (addedSubs.Count > 0)
                            {
                                logs.Add($"AutoRetainer [{charLabel}]: EnabledSubs 补齐勾选 [{string.Join("、", addedSubs)}]");
                                fixedCount++;
                                changed = true;
                            }
                        }
                    }

                    if (changed)
                    {
                        BackupAndSaveAtomic(AppPaths.AutoRetainerConfigPath, root);
                        logs.Add("已备份原文件并安全写回 AutoRetainer\\DefaultConfig.json。");
                    }
                }
            }
            catch (Exception ex)
            {
                logs.Add($"修复 AutoRetainer 配置失败：{ex.Message}");
            }
        }

        var skippedLauncherRunning = false;

        // 2. 修复 XIVLauncherCN\launcherConfig.json（要求 XIVLauncherCN 未运行）
        if (File.Exists(AppPaths.LauncherConfigPath))
        {
            if (Process.GetProcessesByName("XIVLauncherCN").Length > 0)
            {
                skippedLauncherRunning = true;
                logs.Add("检测到 XIVLauncherCN 正在运行，已跳过修改 launcherConfig.json（如需一并修复请先关闭启动器）。");
            }
            else
            {
                try
                {
                    var raw = File.ReadAllText(AppPaths.LauncherConfigPath, Encoding.UTF8);
                    var root = JsonNode.Parse(raw)?.AsObject();
                    if (root != null)
                    {
                        var changed = false;

                        var dalamud = EnsureObject(root, "Dalamud");
                        if (dalamud["Enabled"]?.GetValue<bool>() != true)
                        {
                            dalamud["Enabled"] = true;
                            logs.Add("XIVLauncherCN: Dalamud.Enabled → true（开启卫月注入）");
                            fixedCount++;
                            changed = true;
                        }

                        var login = EnsureObject(root, "Login");
                        if (login["AutoLoginToLastAccount"]?.GetValue<bool>() != true)
                        {
                            login["AutoLoginToLastAccount"] = true;
                            logs.Add("XIVLauncherCN: Login.AutoLoginToLastAccount → true（自动登录上次账号）");
                            fixedCount++;
                            changed = true;
                        }

                        var game = EnsureObject(root, "Game");
                        if (game["FastLogin"]?.GetValue<bool>() != true)
                        {
                            game["FastLogin"] = true;
                            logs.Add("XIVLauncherCN: Game.FastLogin → true（开启快速免密登录）");
                            fixedCount++;
                            changed = true;
                        }

                        if (includeExitLauncherWhenGameExit && game["ExitLauncherWhenGameExit"]?.GetValue<bool>() != true)
                        {
                            game["ExitLauncherWhenGameExit"] = true;
                            logs.Add("XIVLauncherCN: Game.ExitLauncherWhenGameExit → true（游戏退出时自动关闭启动器）");
                            fixedCount++;
                            changed = true;
                        }

                        if (changed)
                        {
                            BackupAndSaveAtomic(AppPaths.LauncherConfigPath, root);
                            logs.Add("已备份原文件并安全写回 XIVLauncherCN\\launcherConfig.json。");
                        }
                    }
                }
                catch (Exception ex)
                {
                    logs.Add($"修复 XIVLauncherCN 配置失败：{ex.Message}");
                }
            }
        }

        var summary = fixedCount > 0
            ? $"已完成一键修复，共修正 {fixedCount} 项配置（原配置均已自动备份）。"
            : "所有可自动修复的配置项均已正常，无需修改。";
        if (skippedLauncherRunning)
            summary += "\n\n注意：检测到 XIVLauncherCN 正在运行，已跳过修改启动器配置；如需一并修复启动器项，请先关闭 XIVLauncherCN 后再点击修复。";
        return new ConfigRepairResult(true, fixedCount, logs, summary);
    }

    private static void AuditSubGuardPlugin(List<ConfigCheckItem> items)
    {
        var devOk = File.Exists(AppPaths.SubGuardPluginDllPath) && File.Exists(AppPaths.SubGuardPluginManifestPath);
        var repoOk = false;
        try
        {
            if (Directory.Exists(AppPaths.SubGuardInstalledPluginsDir))
            {
                repoOk = Directory.EnumerateFiles(AppPaths.SubGuardInstalledPluginsDir, "SubGuard.dll", SearchOption.AllDirectories).Any();
            }
        }
        catch { }

        var ok = repoOk || devOk;
        var detail = repoOk
            ? "已通过卫月插件库安装（installedPlugins\\SubGuard）"
            : devOk
                ? "已通过本地开发目录加载（devPlugins\\SubGuard）"
                : "未检测到游戏内 SubGuard 插件，请前往【使用说明】复制自定义插件库地址在卫月内一键安装";

        items.Add(new ConfigCheckItem
        {
            Category = "SubGuard",
            Title = "游戏内 SubGuard 插件已安装",
            Detail = detail,
            Severity = ok ? CheckSeverity.Ok : CheckSeverity.Error,
            CanAutoFix = false
        });
    }

    private static void AuditAutoRetainer(List<ConfigCheckItem> items)
    {
        if (!File.Exists(AppPaths.AutoRetainerConfigPath))
        {
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "AutoRetainer 配置文件",
                Detail = "未找到 AutoRetainer\\DefaultConfig.json，请先在卫月中安装并启用 AutoRetainer",
                Severity = CheckSeverity.Error,
                CanAutoFix = false
            });
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.AutoRetainerConfigPath, Encoding.UTF8));
            var root = doc.RootElement;

            var mmType = root.TryGetProperty("MultiModeType", out var mmEl) && mmEl.TryGetInt32(out var mmV) ? mmV : 0;
            var mmOk = mmType is 1 or 2;
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "MultiMode 收艇模式",
                Detail = mmOk ? $"已开启（MultiModeType = {mmType}）" : $"当前仅雇员模式（MultiModeType = {mmType}），需改为 1 或 2",
                Severity = mmOk ? CheckSeverity.Ok : CheckSeverity.Error,
                CanAutoFix = true
            });

            var resend = root.TryGetProperty("SubsAutoResend2", out var rsEl) && rsEl.ValueKind == JsonValueKind.True;
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "潜水艇收完自动重新派遣",
                Detail = resend ? "已开启（SubsAutoResend2 = true）" : "未开启，收完艇后不会自动重新出航",
                Severity = resend ? CheckSeverity.Ok : CheckSeverity.Error,
                CanAutoFix = true
            });

            var het = root.TryGetProperty("MultiHETOnEnable", out var hetEl) && hetEl.ValueKind == JsonValueKind.True;
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "启用 MultiMode 自动进房进工房",
                Detail = het ? "已开启（MultiHETOnEnable = true）" : "未开启，冷启动登录在院子里可能不会自动进屋",
                Severity = het ? CheckSeverity.Ok : CheckSeverity.Warning,
                CanAutoFix = true
            });

            var tpEnabled = false;
            var tpDep = false;
            if (root.TryGetProperty("GlobalTeleportOptions", out var gtp) && gtp.ValueKind == JsonValueKind.Object)
            {
                tpEnabled = gtp.TryGetProperty("Enabled", out var e1) && e1.ValueKind == JsonValueKind.True;
                tpDep = gtp.TryGetProperty("Deployables", out var e2) && e2.ValueKind == JsonValueKind.True;
            }
            var tpOk = tpEnabled && tpDep;
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "全局自动传送回部队工房",
                Detail = tpOk ? "已开启（Enabled = true，Deployables = true）" : $"未完整开启（Enabled={tpEnabled}，Deployables={tpDep}）",
                Severity = tpOk ? CheckSeverity.Ok : CheckSeverity.Error,
                CanAutoFix = true
            });

            var subChars = 0;
            var wsOffChars = new List<string>();
            var fuelOffChars = new List<string>();
            var missingSubChars = new List<string>();
            var lowRepairChars = new List<string>();
            var minRepair = int.MaxValue;

            if (root.TryGetProperty("OfflineData", out var offlineArr) && offlineArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var ch in offlineArr.EnumerateArray())
                {
                    if (!ch.TryGetProperty("OfflineSubmarineData", out var subArr) || subArr.ValueKind != JsonValueKind.Array || subArr.GetArrayLength() == 0)
                        continue;

                    subChars++;
                    var label = $"{(ch.TryGetProperty("Name", out var nEl) ? nEl.GetString() : "?")}@{(ch.TryGetProperty("World", out var wEl) ? wEl.GetString() : "?")}";

                    if (!(ch.TryGetProperty("WorkshopEnabled", out var wsEl) && wsEl.ValueKind == JsonValueKind.True))
                        wsOffChars.Add(label);

                    if (!(ch.TryGetProperty("AutoFuelPurchase", out var afEl) && afEl.ValueKind == JsonValueKind.True))
                        fuelOffChars.Add(label);

                    var enabledSet = new HashSet<string>(StringComparer.Ordinal);
                    if (ch.TryGetProperty("EnabledSubs", out var esEl) && esEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var s in esEl.EnumerateArray())
                        {
                            var sn = s.GetString();
                            if (!string.IsNullOrWhiteSpace(sn)) enabledSet.Add(sn);
                        }
                    }

                    var missing = 0;
                    foreach (var s in subArr.EnumerateArray())
                    {
                        var sn = s.TryGetProperty("Name", out var snEl) ? snEl.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(sn) && !enabledSet.Contains(sn))
                            missing++;
                    }
                    if (missing > 0)
                        missingSubChars.Add($"{label}(漏{missing}艘)");

                    if (ch.TryGetProperty("RepairKits", out var rkEl) && rkEl.TryGetInt32(out var rk))
                    {
                        if (rk < minRepair) minRepair = rk;
                        if (rk < 20) lowRepairChars.Add($"{label}(剩{rk}个)");
                    }
                }
            }

            if (subChars == 0)
            {
                items.Add(new ConfigCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "角色潜水艇记录",
                    Detail = "AutoRetainer 尚未记录到任何潜水艇，请先进一次部队工房打开航行管制面板",
                    Severity = CheckSeverity.Warning,
                    CanAutoFix = false
                });
            }
            else
            {
                items.Add(new ConfigCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "角色潜水艇 MultiMode 开关",
                    Detail = wsOffChars.Count == 0
                        ? $"全部 {subChars} 个带艇角色已开启（WorkshopEnabled = true）"
                        : $"未开启：{string.Join("、", wsOffChars)}",
                    Severity = wsOffChars.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Error,
                    CanAutoFix = true
                });

                items.Add(new ConfigCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "自动补购青磷水",
                    Detail = fuelOffChars.Count == 0
                        ? $"全部 {subChars} 个带艇角色已开启（AutoFuelPurchase = true）"
                        : $"未开启：{string.Join("、", fuelOffChars)}",
                    Severity = fuelOffChars.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
                    CanAutoFix = true
                });

                items.Add(new ConfigCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "全部潜水艇勾选状态",
                    Detail = missingSubChars.Count == 0
                        ? "所有已同步潜水艇均已勾选自动收派"
                        : $"存在未勾选的潜水艇：{string.Join("、", missingSubChars)}",
                    Severity = missingSubChars.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Error,
                    CanAutoFix = true
                });

                items.Add(new ConfigCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "魔导机械修理材余量",
                    Detail = lowRepairChars.Count == 0
                        ? (minRepair < int.MaxValue ? $"余量充足（当前最低 {minRepair} 个）" : "暂无修理材数量记录")
                        : $"余量偏低，请尽快补充：{string.Join("、", lowRepairChars)}",
                    Severity = lowRepairChars.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
                    CanAutoFix = false
                });
            }
        }
        catch (Exception ex)
        {
            items.Add(new ConfigCheckItem
            {
                Category = "AutoRetainer",
                Title = "AutoRetainer 配置读取",
                Detail = $"解析失败：{ex.Message}",
                Severity = CheckSeverity.Error,
                CanAutoFix = false
            });
        }
    }

    private static void AuditLifestream(List<ConfigCheckItem> items)
    {
        if (!File.Exists(AppPaths.LifestreamConfigPath))
        {
            items.Add(new ConfigCheckItem
            {
                Category = "Lifestream",
                Title = "Lifestream 部队房与工房路径",
                Detail = "未找到 Lifestream\\DefaultConfig.json，请先安装并在游戏内 /lifestream 录入部队房与工房路径",
                Severity = CheckSeverity.Error,
                CanAutoFix = false
            });
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.LifestreamConfigPath, Encoding.UTF8));
            var okFcCount = 0;
            var incompleteFcCount = 0;

            if (doc.RootElement.TryGetProperty("HousePathDatas", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in arr.EnumerateArray())
                {
                    var isPrivate = h.TryGetProperty("IsPrivate", out var pEl) && pEl.ValueKind == JsonValueKind.True;
                    if (isPrivate) continue;

                    var entCount = h.TryGetProperty("PathToEntrance", out var eEl) && eEl.ValueKind == JsonValueKind.Array ? eEl.GetArrayLength() : 0;
                    var wsCount = h.TryGetProperty("PathToWorkshop", out var wEl) && wEl.ValueKind == JsonValueKind.Array ? wEl.GetArrayLength() : 0;
                    if (entCount > 0 && wsCount > 0) okFcCount++;
                    else incompleteFcCount++;
                }
            }

            if (okFcCount > 0)
            {
                items.Add(new ConfigCheckItem
                {
                    Category = "Lifestream",
                    Title = "部队房入口与工房路径",
                    Detail = $"已录入 {okFcCount} 套完整部队房路径（进门 + 进工房均已配置）",
                    Severity = CheckSeverity.Ok,
                    CanAutoFix = false
                });
            }
            else
            {
                items.Add(new ConfigCheckItem
                {
                    Category = "Lifestream",
                    Title = "部队房入口与工房路径",
                    Detail = incompleteFcCount > 0
                        ? "部队房已登记，但进门/进工房路径点不完整，请在游戏内 /lifestream → House Registration 补录"
                        : "尚未录入部队房路径，请在游戏内 /lifestream → House Registration → Free Company House 录入",
                    Severity = CheckSeverity.Error,
                    CanAutoFix = false
                });
            }
        }
        catch (Exception ex)
        {
            items.Add(new ConfigCheckItem
            {
                Category = "Lifestream",
                Title = "Lifestream 配置读取",
                Detail = $"解析失败：{ex.Message}",
                Severity = CheckSeverity.Error,
                CanAutoFix = false
            });
        }
    }

    private static void AuditLauncher(List<ConfigCheckItem> items)
    {
        if (!File.Exists(AppPaths.LauncherConfigPath))
        {
            items.Add(new ConfigCheckItem
            {
                Category = "XIVLauncherCN",
                Title = "启动器配置文件",
                Detail = "未找到 XIVLauncherCN\\launcherConfig.json",
                Severity = CheckSeverity.Warning,
                CanAutoFix = false
            });
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.LauncherConfigPath, Encoding.UTF8));
            var root = doc.RootElement;

            var dalamudOn = root.TryGetProperty("Dalamud", out var dEl) && dEl.TryGetProperty("Enabled", out var de) && de.ValueKind == JsonValueKind.True;
            var autoLogin = root.TryGetProperty("Login", out var lEl) && lEl.TryGetProperty("AutoLoginToLastAccount", out var al) && al.ValueKind == JsonValueKind.True;
            var fastLogin = root.TryGetProperty("Game", out var gEl) && gEl.TryGetProperty("FastLogin", out var fl) && fl.ValueKind == JsonValueKind.True;
            var exitLauncher = gEl.ValueKind == JsonValueKind.Object && gEl.TryGetProperty("ExitLauncherWhenGameExit", out var ex) && ex.ValueKind == JsonValueKind.True;

            var coreOk = dalamudOn && autoLogin && fastLogin;
            items.Add(new ConfigCheckItem
            {
                Category = "XIVLauncherCN",
                Title = "冷启动免密登录与卫月注入",
                Detail = coreOk
                    ? "已就绪（卫月注入、自动登录、快速登录均已开启）"
                    : $"缺少必要项（Dalamud={dalamudOn}，AutoLogin={autoLogin}，FastLogin={fastLogin}）",
                Severity = coreOk ? CheckSeverity.Ok : CheckSeverity.Error,
                CanAutoFix = true
            });

            items.Add(new ConfigCheckItem
            {
                Category = "XIVLauncherCN",
                Title = "游戏退出时自动关闭启动器（推荐）",
                Detail = exitLauncher
                    ? "已开启（冷启动退游戏后启动器同步关闭，不留窗口）"
                    : "未开启（冷启动退游戏后 XIVLauncherCN 窗口会留在桌面，可点一键修复自动开启）",
                Severity = exitLauncher ? CheckSeverity.Ok : CheckSeverity.Warning,
                CanAutoFix = true
            });
        }
        catch (Exception ex)
        {
            items.Add(new ConfigCheckItem
            {
                Category = "XIVLauncherCN",
                Title = "启动器配置读取",
                Detail = $"解析失败：{ex.Message}",
                Severity = CheckSeverity.Warning,
                CanAutoFix = false
            });
        }
    }

    private static void AuditAfkMode(List<ConfigCheckItem> items)
    {
        var st = AfkModeService.GetStatus();
        if (st.IsActive)
        {
            var act = st.ActivatedAtUnix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(st.ActivatedAtUnix).ToLocalTime().ToString("MM-dd HH:mm")
                : "未知";
            items.Add(new ConfigCheckItem
            {
                Category = "A 游精简",
                Title = "当前处于「一键 A 游精简模式」",
                Detail = $"开启于 {act}：仅保留 {string.Join(" / ", st.KeepPlugins)}，已安全备份并暂停 {st.DisabledBackupCount} 个其余插件。回归手动游玩时请在【舰队概览】关闭该开关一键还原。",
                Severity = CheckSeverity.Ok,
                CanAutoFix = false
            });
        }
        else
        {
            items.Add(new ConfigCheckItem
            {
                Category = "A 游精简",
                Title = "一键 A 游精简模式未开启（正常全插件态）",
                Detail = $"当前启用 {st.CurrentEnabledProfileCount} 个常规插件 / {st.CurrentEnabledDevCount} 个本地开发插件。出差或暂离时可在【舰队概览】一键开启精简加速并防止无关插件更新报错。",
                Severity = CheckSeverity.Ok,
                CanAutoFix = false
            });
        }
    }

    private static JsonObject EnsureObject(JsonObject parent, string key)
    {
        if (parent[key] is JsonObject obj)
            return obj;
        var created = new JsonObject();
        parent[key] = created;
        return created;
    }

    private static void BackupAndSaveAtomic(string path, JsonObject root)
    {
        var bak = path + ".subguard_bak";
        if (File.Exists(path))
            File.Copy(path, bak, overwrite: true);

        var tmp = path + ".subguard_tmp";
        var json = root.ToJsonString(WriteOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
