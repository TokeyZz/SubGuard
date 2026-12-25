using System.Text;
using System.Text.Json;

namespace SubGuard;

public enum HealthLevel
{
    Ok,
    Warning,
    Error
}

public sealed class HealthCheckItem
{
    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required HealthLevel Level { get; init; }
}

public sealed class HealthCheckReport
{
    public DateTime CheckedAtLocal { get; init; } = DateTime.Now;
    public List<HealthCheckItem> Items { get; init; } = [];
    public int OkCount => Items.Count(x => x.Level == HealthLevel.Ok);
    public int IssueCount => Items.Count(x => x.Level != HealthLevel.Ok);
}

public static class ConfigHealthChecker
{
    public static HealthCheckReport Inspect(Plugin plugin)
    {
        return InspectOffThread(
            plugin.ConfigDir,
            plugin.AutoRetainerConfigPath,
            plugin.PlayerState.IsLoaded ? plugin.PlayerState.ContentId : 0UL,
            plugin.IsPluginLoaded("Lifestream"),
            plugin.IsPluginLoaded("vnavmesh"),
            plugin.IsPluginLoaded("AutoRetainer"));
    }

    public static HealthCheckReport InspectOffThread(
        string configDir,
        string autoRetainerConfigPath,
        ulong currentCid,
        bool hasLs,
        bool hasNav,
        bool hasAr)
    {
        var items = new List<HealthCheckItem>();
        var pluginConfigsRoot = Directory.GetParent(configDir)?.FullName ?? configDir;
        var roamingRoot = Directory.GetParent(pluginConfigsRoot)?.FullName ?? pluginConfigsRoot;

        // 1. 必备插件加载状态
        items.Add(new HealthCheckItem
        {
            Category = "插件依赖",
            Title = "Lifestream / vnavmesh / AutoRetainer",
            Detail = (hasLs && hasNav && hasAr)
                ? "三项核心依赖均已加载"
                : $"缺失未加载：{(hasLs ? "" : "Lifestream ")}{(hasNav ? "" : "vnavmesh ")}{(hasAr ? "" : "AutoRetainer")}".Trim(),
            Level = (hasLs && hasNav && hasAr) ? HealthLevel.Ok : HealthLevel.Error
        });

        // 2. AutoRetainer 配置检测
        InspectAutoRetainer(autoRetainerConfigPath, currentCid, items);

        // 3. Lifestream 部队房与工房路径检测
        var lsPath = Path.Combine(pluginConfigsRoot, "Lifestream", "DefaultConfig.json");
        InspectLifestream(lsPath, items);

        // 4. XIVLauncherCN 启动器冷启动配置检测
        var launcherCfgPath = Path.Combine(roamingRoot, "launcherConfig.json");
        InspectLauncher(launcherCfgPath, items);

        return new HealthCheckReport
        {
            CheckedAtLocal = DateTime.Now,
            Items = items
        };
    }

    private static void InspectAutoRetainer(string arPath, ulong currentCid, List<HealthCheckItem> items)
    {
        if (!File.Exists(arPath))
        {
            items.Add(new HealthCheckItem
            {
                Category = "AutoRetainer",
                Title = "配置文件存在性",
                Detail = "未找到 AutoRetainer\\DefaultConfig.json",
                Level = HealthLevel.Error
            });
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(ReadAllTextShared(arPath));
            var root = doc.RootElement;

            var mmType = root.TryGetProperty("MultiModeType", out var mmEl) && mmEl.TryGetInt32(out var mmV) ? mmV : 0;
            items.Add(new HealthCheckItem
            {
                Category = "AutoRetainer",
                Title = "MultiMode 收艇模式",
                Detail = mmType is 1 or 2 ? $"正常（MultiModeType = {mmType}）" : $"当前仅雇员模式 ({mmType})，需在关闭游戏后用桌面端一键修复",
                Level = mmType is 1 or 2 ? HealthLevel.Ok : HealthLevel.Error
            });

            var resend = root.TryGetProperty("SubsAutoResend2", out var rsEl) && rsEl.ValueKind == JsonValueKind.True;
            var het = root.TryGetProperty("MultiHETOnEnable", out var hetEl) && hetEl.ValueKind == JsonValueKind.True;
            items.Add(new HealthCheckItem
            {
                Category = "AutoRetainer",
                Title = "自动重派 & 自动进屋进工房",
                Detail = (resend && het) ? "正常（自动重派与 MultiHET 均已开启）" : $"异常（SubsAutoResend2={resend}，MultiHETOnEnable={het}）",
                Level = (resend && het) ? HealthLevel.Ok : HealthLevel.Error
            });

            var tpOk = false;
            if (root.TryGetProperty("GlobalTeleportOptions", out var gtp) && gtp.ValueKind == JsonValueKind.Object)
            {
                var e1 = gtp.TryGetProperty("Enabled", out var el1) && el1.ValueKind == JsonValueKind.True;
                var e2 = gtp.TryGetProperty("Deployables", out var el2) && el2.ValueKind == JsonValueKind.True;
                tpOk = e1 && e2;
            }
            items.Add(new HealthCheckItem
            {
                Category = "AutoRetainer",
                Title = "全局自动传送回工房",
                Detail = tpOk ? "正常（GlobalTeleport Enabled & Deployables 均已开启）" : "未完整开启，建议关游戏后用桌面端一键修复",
                Level = tpOk ? HealthLevel.Ok : HealthLevel.Error
            });

            var subChars = 0;
            var wsOff = new List<string>();
            var fuelOff = new List<string>();
            var missingSubs = new List<string>();
            var lowRepair = new List<string>();
            var minRepair = int.MaxValue;

            if (root.TryGetProperty("OfflineData", out var offlineArr) && offlineArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var ch in offlineArr.EnumerateArray())
                {
                    if (!ch.TryGetProperty("OfflineSubmarineData", out var subArr) || subArr.ValueKind != JsonValueKind.Array || subArr.GetArrayLength() == 0)
                        continue;

                    subChars++;
                    var cid = ch.TryGetProperty("CID", out var cEl) && cEl.TryGetUInt64(out var cv) ? cv : 0UL;
                    var tag = cid == currentCid && cid != 0
                        ? $"{(ch.TryGetProperty("Name", out var n1) ? n1.GetString() : "当前角色")}(当前)"
                        : $"{(ch.TryGetProperty("Name", out var n2) ? n2.GetString() : "?")}@{(ch.TryGetProperty("World", out var w2) ? w2.GetString() : "?")}";

                    if (!(ch.TryGetProperty("WorkshopEnabled", out var wsEl) && wsEl.ValueKind == JsonValueKind.True))
                        wsOff.Add(tag);

                    if (!(ch.TryGetProperty("AutoFuelPurchase", out var afEl) && afEl.ValueKind == JsonValueKind.True))
                        fuelOff.Add(tag);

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
                    if (missing > 0) missingSubs.Add($"{tag}(漏{missing}艘)");

                    if (ch.TryGetProperty("RepairKits", out var rkEl) && rkEl.TryGetInt32(out var rk))
                    {
                        if (rk < minRepair) minRepair = rk;
                        if (rk < 20) lowRepair.Add($"{tag}(剩{rk}个)");
                    }
                }
            }

            if (subChars == 0)
            {
                items.Add(new HealthCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "角色潜水艇配置",
                    Detail = "尚未同步到带艇角色，请打开一次航行管制面板",
                    Level = HealthLevel.Warning
                });
            }
            else
            {
                items.Add(new HealthCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "角色工坊开关 & 全部艇勾选",
                    Detail = (wsOff.Count == 0 && missingSubs.Count == 0)
                        ? $"正常（{subChars} 个带艇角色已开启工坊且全部艇已勾选）"
                        : $"{(wsOff.Count > 0 ? "未开Workshop:" + string.Join(",", wsOff) + " " : "")}{(missingSubs.Count > 0 ? "未全勾:" + string.Join(",", missingSubs) : "")}".Trim(),
                    Level = (wsOff.Count == 0 && missingSubs.Count == 0) ? HealthLevel.Ok : HealthLevel.Error
                });

                items.Add(new HealthCheckItem
                {
                    Category = "AutoRetainer",
                    Title = "自动买青磷水 & 修理材余量",
                    Detail = (fuelOff.Count == 0 && lowRepair.Count == 0)
                        ? $"正常（自动买油已开，修理材余量 {(minRepair < int.MaxValue ? minRepair.ToString() : "未知")} 个）"
                        : $"{(fuelOff.Count > 0 ? "未开买油:" + string.Join(",", fuelOff) + " " : "")}{(lowRepair.Count > 0 ? "修理材偏低:" + string.Join(",", lowRepair) : "")}".Trim(),
                    Level = (fuelOff.Count == 0 && lowRepair.Count == 0) ? HealthLevel.Ok : HealthLevel.Warning
                });
            }
        }
        catch (Exception ex)
        {
            items.Add(new HealthCheckItem
            {
                Category = "AutoRetainer",
                Title = "配置解析",
                Detail = $"读取异常：{ex.Message}",
                Level = HealthLevel.Error
            });
        }
    }

    private static void InspectLifestream(string lsPath, List<HealthCheckItem> items)
    {
        if (!File.Exists(lsPath))
        {
            items.Add(new HealthCheckItem
            {
                Category = "Lifestream",
                Title = "部队房与工房路径",
                Detail = "未找到 Lifestream 配置文件，请先在 /lifestream 中录入部队房与工房路径",
                Level = HealthLevel.Error
            });
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(ReadAllTextShared(lsPath));
            var okFc = 0;
            if (doc.RootElement.TryGetProperty("HousePathDatas", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in arr.EnumerateArray())
                {
                    if (h.TryGetProperty("IsPrivate", out var pEl) && pEl.ValueKind == JsonValueKind.True)
                        continue;
                    var ent = h.TryGetProperty("PathToEntrance", out var eEl) && eEl.ValueKind == JsonValueKind.Array ? eEl.GetArrayLength() : 0;
                    var ws = h.TryGetProperty("PathToWorkshop", out var wEl) && wEl.ValueKind == JsonValueKind.Array ? wEl.GetArrayLength() : 0;
                    if (ent > 0 && ws > 0) okFc++;
                }
            }

            items.Add(new HealthCheckItem
            {
                Category = "Lifestream",
                Title = "部队房入口与工房路径",
                Detail = okFc > 0
                    ? $"正常（已录入 {okFc} 套完整进门+进工房路径）"
                    : "未录入完整部队房路径，请在 /lifestream → House Registration → Free Company House 录入",
                Level = okFc > 0 ? HealthLevel.Ok : HealthLevel.Error
            });
        }
        catch (Exception ex)
        {
            items.Add(new HealthCheckItem
            {
                Category = "Lifestream",
                Title = "配置解析",
                Detail = $"读取异常：{ex.Message}",
                Level = HealthLevel.Error
            });
        }
    }

    private static void InspectLauncher(string launcherPath, List<HealthCheckItem> items)
    {
        if (!File.Exists(launcherPath))
            return;

        try
        {
            using var doc = JsonDocument.Parse(ReadAllTextShared(launcherPath));
            var root = doc.RootElement;
            var dalamudOn = root.TryGetProperty("Dalamud", out var dEl) && dEl.TryGetProperty("Enabled", out var de) && de.ValueKind == JsonValueKind.True;
            var autoLogin = root.TryGetProperty("Login", out var lEl) && lEl.TryGetProperty("AutoLoginToLastAccount", out var al) && al.ValueKind == JsonValueKind.True;
            var fastLogin = root.TryGetProperty("Game", out var gEl) && gEl.TryGetProperty("FastLogin", out var fl) && fl.ValueKind == JsonValueKind.True;
            var exitLauncher = gEl.ValueKind == JsonValueKind.Object && gEl.TryGetProperty("ExitLauncherWhenGameExit", out var ex) && ex.ValueKind == JsonValueKind.True;

            var coreOk = dalamudOn && autoLogin && fastLogin;
            items.Add(new HealthCheckItem
            {
                Category = "XIVLauncherCN",
                Title = "冷启动免密登录与退出设置",
                Detail = coreOk
                    ? (exitLauncher ? "正常（自动登录、快速登录、退游戏关闭启动器均已开启）" : "核心已开启（推荐用桌面端一键修复开启「游戏退出时关闭启动器」）")
                    : $"缺少冷启动项（Dalamud={dalamudOn}，AutoLogin={autoLogin}，FastLogin={fastLogin}）",
                Level = !coreOk ? HealthLevel.Error : (exitLauncher ? HealthLevel.Ok : HealthLevel.Warning)
            });
        }
        catch { }
    }

    private static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }
}
