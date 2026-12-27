using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SubGuardManager;

public sealed class SubViewItem
{
    public string CharacterKey { get; init; } = string.Empty;
    public string CharacterDisplay { get; init; } = string.Empty;
    public int Slot { get; init; }
    public string Name { get; init; } = string.Empty;
    public int Rank { get; init; }
    public long ReturnTime { get; init; }
    public long ExternalCollectedReturnTime { get; init; }
    public long ExternalCollectedDetectedAtUnix { get; init; }

    public bool IsExternallyCollected => ExternalCollectedDetectedAtUnix > 0;

    public string ExternalBadgeTooltip
    {
        get
        {
            if (!IsExternallyCollected) return string.Empty;
            var oldRet = ExternalCollectedReturnTime > 0
                ? DateTimeOffset.FromUnixTimeSeconds(ExternalCollectedReturnTime).ToLocalTime().ToString("MM-dd HH:mm")
                : "未知";
            var detAt = DateTimeOffset.FromUnixTimeSeconds(ExternalCollectedDetectedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
            return $"上次归航 ({oldRet}) 在外部/被他人提前收取并重派（于 {detAt} 进工房同步发现，本机未捕获该趟产物）";
        }
    }

    public bool IsReady(long nowUnix) => ReturnTime > 0 && ReturnTime <= nowUnix;

    public string ReturnTimeText => ReturnTime > 0
        ? DateTimeOffset.FromUnixTimeSeconds(ReturnTime).ToLocalTime().ToString("MM-dd HH:mm:ss")
        : "待派遣";

    public string GetStatusText(long nowUnix)
    {
        if (ReturnTime <= 0) return "待派遣";
        if (ReturnTime <= nowUnix) return $"已归航 {FormatDuration(nowUnix - ReturnTime)}";
        return $"剩余 {FormatDuration(ReturnTime - nowUnix)}";
    }

    public static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds < 60) return $"{totalSeconds}秒";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}小时{ts.Minutes}分";
        return $"{ts.Minutes}分{ts.Seconds}秒";
    }
}

public static class SubDataReader
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    private static (bool Exists, DateTime WriteUtc, long Length) lastStateStamp;
    private static (bool Exists, DateTime WriteUtc, long Length) lastArStamp;
    private static List<SubViewItem> cachedSubs = [];
    private static bool hasCache;

    /// <summary>
    /// 极轻量检测 FF14 是否运行：优先走零内存分配的 FindWindow("FFXIVGAME")，
    /// 仅在需要严格确认（如即将弹窗/冷启动）时才回退枚举进程列表。
    /// </summary>
    public static bool IsGameRunning(bool strictProcessCheck = false)
    {
        if (FindWindow("FFXIVGAME", null) != IntPtr.Zero)
            return true;

        if (!strictProcessCheck)
            return false;

        var procs = Process.GetProcessesByName("ffxiv_dx11");
        var running = procs.Length > 0;
        foreach (var p in procs)
            p.Dispose();
        return running;
    }

    public static List<SubViewItem> ReadAllSubmarines(bool forceReload = false)
    {
        var stateStamp = GetFileStamp(AppPaths.StateFilePath);
        var arStamp = GetFileStamp(AppPaths.AutoRetainerConfigPath);

        if (!forceReload && hasCache && stateStamp == lastStateStamp && arStamp == lastArStamp)
            return cachedSubs;

        var map = new Dictionary<string, SubViewItem>(StringComparer.Ordinal);
        var allReadsSucceeded = true;

        // 1. 优先读取 SubGuard state.json
        if (stateStamp.Exists)
        {
            try
            {
                using var doc = JsonDocument.Parse(ReadAllTextShared(AppPaths.StateFilePath));
                if (doc.RootElement.TryGetProperty("Characters", out var chars) && chars.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in chars.EnumerateObject())
                    {
                        var charKey = prop.Name;
                        var ch = prop.Value;
                        var name = ch.TryGetProperty("Name", out var nEl) ? (nEl.GetString() ?? charKey) : charKey;
                        var world = ch.TryGetProperty("WorldName", out var wEl) ? (wEl.GetString() ?? string.Empty) : string.Empty;
                        var display = string.IsNullOrEmpty(world) ? name : $"{name}@{world}";

                        if (ch.TryGetProperty("Submarines", out var subs) && subs.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var s in subs.EnumerateArray())
                            {
                                var slot = s.TryGetProperty("Slot", out var slEl) ? slEl.GetInt32() : 0;
                                var sName = s.TryGetProperty("Name", out var snEl) ? (snEl.GetString() ?? $"潜水艇 #{slot + 1}") : $"潜水艇 #{slot + 1}";
                                var rank = s.TryGetProperty("Rank", out var rkEl) ? rkEl.GetInt32() : 0;
                                var ret = s.TryGetProperty("ReturnTime", out var rtEl) ? rtEl.GetInt64() : 0;
                                var extRet = s.TryGetProperty("ExternalCollectedReturnTime", out var erEl) ? erEl.GetInt64() : 0;
                                var extDet = s.TryGetProperty("ExternalCollectedDetectedAtUnix", out var edEl) ? edEl.GetInt64() : 0;
                                map[$"{charKey}:{slot}"] = new SubViewItem
                                {
                                    CharacterKey = charKey,
                                    CharacterDisplay = display,
                                    Slot = slot,
                                    Name = sName,
                                    Rank = rank,
                                    ReturnTime = ret,
                                    ExternalCollectedReturnTime = extRet,
                                    ExternalCollectedDetectedAtUnix = extDet
                                };
                            }
                        }
                    }
                }
            }
            catch
            {
                allReadsSucceeded = false;
            }
        }

        // 2. 兜底补充 AutoRetainer DefaultConfig.json
        if (arStamp.Exists)
        {
            try
            {
                using var doc = JsonDocument.Parse(ReadAllTextShared(AppPaths.AutoRetainerConfigPath));
                if (doc.RootElement.TryGetProperty("OfflineData", out var offline) && offline.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ch in offline.EnumerateArray())
                    {
                        if (!ch.TryGetProperty("CID", out var cidEl) || !cidEl.TryGetUInt64(out var cid) || cid == 0)
                            continue;
                        if (!ch.TryGetProperty("OfflineSubmarineData", out var subs) || subs.ValueKind != JsonValueKind.Array)
                            continue;

                        var charKey = cid.ToString();
                        var name = ch.TryGetProperty("Name", out var nEl) ? (nEl.GetString() ?? charKey) : charKey;
                        var world = ch.TryGetProperty("World", out var wEl) ? (wEl.GetString() ?? string.Empty) : string.Empty;
                        var display = string.IsNullOrEmpty(world) ? name : $"{name}@{world}";

                        var slot = 0;
                        foreach (var s in subs.EnumerateArray())
                        {
                            var key = $"{charKey}:{slot}";
                            var sName = s.TryGetProperty("Name", out var snEl) ? (snEl.GetString() ?? $"潜水艇 #{slot + 1}") : $"潜水艇 #{slot + 1}";
                            var ret = s.TryGetProperty("ReturnTime", out var rtEl) ? rtEl.GetInt64() : 0;

                            if (!map.TryGetValue(key, out var existing) || ret > existing.ReturnTime)
                            {
                                map[key] = new SubViewItem
                                {
                                    CharacterKey = charKey,
                                    CharacterDisplay = display,
                                    Slot = slot,
                                    Name = sName,
                                    Rank = existing?.Rank ?? 0,
                                    ReturnTime = ret,
                                    ExternalCollectedReturnTime = existing?.ExternalCollectedReturnTime ?? 0,
                                    ExternalCollectedDetectedAtUnix = existing?.ExternalCollectedDetectedAtUnix ?? 0
                                };
                            }
                            slot++;
                        }
                    }
                }
            }
            catch
            {
                allReadsSucceeded = false;
            }
        }

        // 任一存在的文件因瞬时写锁读取失败时，不污染缓存也不推进时间戳，确保下一轮自动重试
        if (!allReadsSucceeded)
            return hasCache ? cachedSubs : map.Values.OrderBy(x => x.CharacterDisplay, StringComparer.Ordinal).ThenBy(x => x.Slot).ToList();

        lastStateStamp = stateStamp;
        lastArStamp = arStamp;
        cachedSubs = map.Values
            .OrderBy(x => x.CharacterDisplay, StringComparer.Ordinal)
            .ThenBy(x => x.Slot)
            .ToList();
        hasCache = true;
        return cachedSubs;
    }

    internal static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static (bool Exists, DateTime WriteUtc, long Length) GetFileStamp(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return (false, DateTime.MinValue, 0);
            return (true, fi.LastWriteTimeUtc, fi.Length);
        }
        catch
        {
            return (false, DateTime.MinValue, 0);
        }
    }

    /// <summary>
    /// 仅返回「该角色当前所有已出航潜水艇均已全部返航」的艇列表，用于离线弹窗与自动冷启动触发。
    /// 若同一角色仍有任意 1 艘艇在航行中（ReturnTime > nowUnix），则暂不提示，等待该角色全部返航后一并提醒。
    /// </summary>
    public static List<SubViewItem> GetAlertReadySubmarines(IEnumerable<SubViewItem> allSubs, long nowUnix)
    {
        var result = new List<SubViewItem>();
        foreach (var group in allSubs.GroupBy(s => s.CharacterKey, StringComparer.Ordinal))
        {
            var hasSailing = false;
            var readyInGroup = new List<SubViewItem>();
            foreach (var s in group)
            {
                if (s.ReturnTime > nowUnix)
                {
                    hasSailing = true;
                    break;
                }
                if (s.IsReady(nowUnix))
                    readyInGroup.Add(s);
            }

            if (!hasSailing && readyInGroup.Count > 0)
                result.AddRange(readyInGroup);
        }

        return result;
    }

    public static string BuildReadySignature(IEnumerable<SubViewItem> readySubs)
    {
        return string.Join("|", readySubs
            .OrderBy(s => s.CharacterKey, StringComparer.Ordinal)
            .ThenBy(s => s.Slot)
            .Select(s => $"{s.CharacterKey}:{s.Slot}:{s.ReturnTime}"));
    }
}
