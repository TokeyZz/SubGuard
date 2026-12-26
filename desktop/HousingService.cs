using System.IO;
using System.Text.Json;

namespace SubGuardManager;

public enum HousingAlertLevel
{
    Unconfirmed,
    Normal,
    Warning,
    Critical,
    Paused
}

public sealed class HousingEstateItem
{
    public const double DemolitionCycleDays = 45.0;

    public string CharacterKey { get; init; } = string.Empty;
    public string CharacterDisplay { get; init; } = string.Empty;
    public string EstateKey { get; init; } = string.Empty;
    public string EstateType { get; init; } = "Personal";
    public ushort TerritoryId { get; init; }
    public string DistrictName { get; init; } = string.Empty;
    public int Ward { get; init; }
    public int Plot { get; init; }
    public long LastVisitedInsideUnix { get; init; }
    public string LastVisitedSource { get; init; } = string.Empty;
    public long OfficialDemolitionNoticeUnix { get; init; }
    public int? OfficialRemainingDays { get; init; }
    public string OfficialNoticeText { get; init; } = string.Empty;
    public bool DemolitionPaused { get; init; }

    public string EstateTypeDisplay => EstateType switch
    {
        "Personal" => "个人房屋",
        "FreeCompany" => "部队房屋",
        "Shared" => "共享房屋",
        _ => EstateType
    };

    public string AddressDisplay
    {
        get
        {
            if (TerritoryId == ushort.MaxValue || Ward > 60 || Plot > 60)
                return "待回本服刷新地址";
            var dist = string.IsNullOrWhiteSpace(DistrictName) ? "住宅区" : DistrictName;
            return Ward > 0 && Plot > 0 ? $"{dist} {Ward}区{Plot}号" : dist;
        }
    }

    public bool HasActiveOfficialNotice =>
        OfficialDemolitionNoticeUnix > 0
        && OfficialRemainingDays.HasValue
        && OfficialDemolitionNoticeUnix >= LastVisitedInsideUnix;

    public double? GetEstimatedDaysRemaining(long nowUnix)
    {
        if (HasActiveOfficialNotice)
        {
            var elapsed = Math.Max(0.0, (nowUnix - OfficialDemolitionNoticeUnix) / 86400.0);
            return Math.Max(0.0, OfficialRemainingDays!.Value - elapsed);
        }

        if (LastVisitedInsideUnix > 0)
        {
            var elapsed = Math.Max(0.0, (nowUnix - LastVisitedInsideUnix) / 86400.0);
            return Math.Max(0.0, DemolitionCycleDays - elapsed);
        }

        return null;
    }

    public HousingAlertLevel GetAlertLevel(long nowUnix, int warnDays)
    {
        if (DemolitionPaused)
            return HousingAlertLevel.Paused;

        var rem = GetEstimatedDaysRemaining(nowUnix);
        if (!rem.HasValue)
            return HousingAlertLevel.Unconfirmed;

        if (rem.Value <= 7.0 || (HasActiveOfficialNotice && rem.Value <= 10.0))
            return HousingAlertLevel.Critical;

        if (rem.Value <= Math.Clamp(warnDays, 1, 44) || HasActiveOfficialNotice)
            return HousingAlertLevel.Warning;

        return HousingAlertLevel.Normal;
    }
}

public sealed class HousingSnapshot
{
    public long UpdatedAtUnix { get; init; }
    public List<HousingEstateItem> Estates { get; init; } = [];
    public long LastAutoVisitAtUnix { get; init; }
    public bool LastAutoVisitSuccess { get; init; }
    public string LastAutoVisitMessage { get; init; } = string.Empty;

    public List<HousingEstateItem> GetWarningEstates(long nowUnix, int warnDays)
    {
        return Estates
            .Where(e => e.EstateType != "Shared")
            .Where(e => e.GetAlertLevel(nowUnix, warnDays) is HousingAlertLevel.Warning or HousingAlertLevel.Critical)
            .OrderBy(e => e.GetEstimatedDaysRemaining(nowUnix) ?? 999.0)
            .ToList();
    }
}

/// <summary>
/// 模块 A（桌面端）：零侵入只读 housing_state.json，采用文件时间戳缓存，待机零额外内存占用。
/// </summary>
public static class HousingDataReader
{
    private static (bool Exists, DateTime WriteUtc, long Length) lastStamp;
    private static HousingSnapshot cached = new();
    private static bool hasCache;

    public static HousingSnapshot Read(bool forceReload = false)
    {
        var stamp = GetFileStamp(AppPaths.HousingStatePath);
        if (!forceReload && hasCache && stamp == lastStamp)
            return cached;

        if (!stamp.Exists)
        {
            lastStamp = stamp;
            cached = new HousingSnapshot();
            hasCache = true;
            return cached;
        }

        try
        {
            var raw = SubDataReader.ReadAllTextShared(AppPaths.HousingStatePath);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            var updatedAt = root.TryGetProperty("UpdatedAtUnix", out var upEl) && upEl.TryGetInt64(out var upVal) ? upVal : 0L;
            var lastAutoAt = root.TryGetProperty("LastAutoVisitAtUnix", out var avAtEl) && avAtEl.TryGetInt64(out var avAt) ? avAt : 0L;
            var lastAutoOk = root.TryGetProperty("LastAutoVisitSuccess", out var avOkEl) && avOkEl.ValueKind == JsonValueKind.True;
            var lastAutoMsg = root.TryGetProperty("LastAutoVisitMessage", out var avMsgEl) ? (avMsgEl.GetString() ?? string.Empty) : string.Empty;

            var estates = new List<HousingEstateItem>();
            if (root.TryGetProperty("Characters", out var chars) && chars.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in chars.EnumerateObject())
                {
                    var charKey = prop.Name;
                    var ch = prop.Value;
                    var name = ch.TryGetProperty("Name", out var nEl) ? (nEl.GetString() ?? charKey) : charKey;
                    var world = ch.TryGetProperty("WorldName", out var wEl) ? (wEl.GetString() ?? string.Empty) : string.Empty;
                    var display = string.IsNullOrEmpty(world) ? name : $"{name}@{world}";

                    if (!ch.TryGetProperty("Estates", out var estArr) || estArr.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var e in estArr.EnumerateArray())
                    {
                        var estateType = e.TryGetProperty("EstateType", out var tEl) ? (tEl.GetString() ?? "Personal") : "Personal";
                        if (estateType.Equals("Shared", StringComparison.OrdinalIgnoreCase))
                            continue;

                        int? offDays = null;
                        if (e.TryGetProperty("OfficialRemainingDays", out var odEl) && odEl.ValueKind == JsonValueKind.Number && odEl.TryGetInt32(out var odVal))
                            offDays = odVal;

                        estates.Add(new HousingEstateItem
                        {
                            CharacterKey = charKey,
                            CharacterDisplay = display,
                            EstateKey = e.TryGetProperty("EstateKey", out var kEl) ? (kEl.GetString() ?? string.Empty) : string.Empty,
                            EstateType = estateType,
                            TerritoryId = e.TryGetProperty("TerritoryId", out var tidEl) && tidEl.TryGetUInt16(out var tid) ? tid : (ushort)0,
                            DistrictName = e.TryGetProperty("DistrictName", out var dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty,
                            Ward = e.TryGetProperty("Ward", out var wdEl) && wdEl.TryGetInt32(out var wd) ? wd : 0,
                            Plot = e.TryGetProperty("Plot", out var plEl) && plEl.TryGetInt32(out var pl) ? pl : 0,
                            LastVisitedInsideUnix = e.TryGetProperty("LastVisitedInsideUnix", out var lvEl) && lvEl.TryGetInt64(out var lv) ? lv : 0L,
                            LastVisitedSource = e.TryGetProperty("LastVisitedSource", out var lsEl) ? (lsEl.GetString() ?? string.Empty) : string.Empty,
                            OfficialDemolitionNoticeUnix = e.TryGetProperty("OfficialDemolitionNoticeUnix", out var onEl) && onEl.TryGetInt64(out var on) ? on : 0L,
                            OfficialRemainingDays = offDays,
                            OfficialNoticeText = e.TryGetProperty("OfficialNoticeText", out var otEl) ? (otEl.GetString() ?? string.Empty) : string.Empty,
                            DemolitionPaused = e.TryGetProperty("DemolitionPaused", out var dpEl) && dpEl.ValueKind == JsonValueKind.True
                        });
                    }
                }
            }

            // 个人房优先、其次部队房、最后共享房
            var sorted = estates
                .OrderBy(e => e.EstateType switch { "Personal" => 0, "FreeCompany" => 1, _ => 2 })
                .ThenBy(e => e.CharacterDisplay, StringComparer.Ordinal)
                .ToList();

            lastStamp = stamp;
            cached = new HousingSnapshot
            {
                UpdatedAtUnix = updatedAt,
                Estates = sorted,
                LastAutoVisitAtUnix = lastAutoAt,
                LastAutoVisitSuccess = lastAutoOk,
                LastAutoVisitMessage = lastAutoMsg
            };
            hasCache = true;
            return cached;
        }
        catch
        {
            return hasCache ? cached : new HousingSnapshot();
        }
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
}
