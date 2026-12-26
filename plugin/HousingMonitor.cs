using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace SubGuard;

public enum HousingAlertLevel
{
    Unconfirmed,
    Normal,
    Warning,
    Critical,
    Paused
}

public sealed class EstateRecord
{
    public const double DemolitionCycleDays = 45.0;

    public string EstateKey { get; set; } = string.Empty;
    /// <summary>"Personal" | "FreeCompany" | "Shared"</summary>
    public string EstateType { get; set; } = "Personal";
    public ulong HouseIdRaw { get; set; }
    public ushort TerritoryId { get; set; }
    public string DistrictName { get; set; } = string.Empty;
    /// <summary>1-based 区号</summary>
    public int Ward { get; set; }
    /// <summary>1-based 房号</summary>
    public int Plot { get; set; }

    /// <summary>最近一次本机确认走进室内的时间（Unix 秒；0 表示尚未校准）</summary>
    public long LastVisitedInsideUnix { get; set; }
    /// <summary>"IndoorEnter" | "WorkshopEnter" | "AutoVisit" | "ManualCheckIn"</summary>
    public string LastVisitedSource { get; set; } = string.Empty;

    /// <summary>最近一次从游戏内任务情报/系统公告捕获到官方拆房通知的时间（Unix 秒）</summary>
    public long OfficialDemolitionNoticeUnix { get; set; }
    /// <summary>官方通知中显示的剩余天数（仅进入 30 天拆除准备期后存在）</summary>
    public int? OfficialRemainingDays { get; set; }
    /// <summary>捕获到的官方提示原文摘要</summary>
    public string OfficialNoticeText { get; set; } = string.Empty;

    /// <summary>用户手动标记官方当前暂停拆房（如官方维护暂停期）</summary>
    public bool DemolitionPaused { get; set; }

    [JsonIgnore]
    public string EstateTypeDisplay => EstateType switch
    {
        "Personal" => "个人房屋",
        "FreeCompany" => "部队房屋",
        "Shared" => "共享房屋",
        _ => EstateType
    };

    [JsonIgnore]
    public string AddressDisplay
    {
        get
        {
            if (!HousingMonitor.IsValidEstateAddress(HouseIdRaw, TerritoryId, Ward, Plot))
                return "待回本服刷新地址";
            var dist = string.IsNullOrWhiteSpace(DistrictName) ? $"住宅区#{TerritoryId}" : DistrictName;
            if (Ward > 0 && Plot > 0)
                return $"{dist} {Ward}区{Plot}号";
            return dist;
        }
    }

    public bool HasActiveOfficialNotice()
    {
        return OfficialDemolitionNoticeUnix > 0
            && OfficialRemainingDays.HasValue
            && OfficialDemolitionNoticeUnix >= LastVisitedInsideUnix;
    }

    public double? GetEstimatedDaysRemaining(long nowUnix)
    {
        if (HasActiveOfficialNotice())
        {
            var elapsedDays = Math.Max(0.0, (nowUnix - OfficialDemolitionNoticeUnix) / 86400.0);
            return Math.Max(0.0, OfficialRemainingDays!.Value - elapsedDays);
        }

        if (LastVisitedInsideUnix > 0)
        {
            var elapsedDays = Math.Max(0.0, (nowUnix - LastVisitedInsideUnix) / 86400.0);
            return Math.Max(0.0, DemolitionCycleDays - elapsedDays);
        }

        return null;
    }

    public double? GetDaysSinceLastVisit(long nowUnix)
    {
        if (LastVisitedInsideUnix <= 0)
            return null;
        return Math.Max(0.0, (nowUnix - LastVisitedInsideUnix) / 86400.0);
    }

    public HousingAlertLevel GetAlertLevel(long nowUnix, int warnDays)
    {
        if (DemolitionPaused)
            return HousingAlertLevel.Paused;

        var rem = GetEstimatedDaysRemaining(nowUnix);
        if (!rem.HasValue)
            return HousingAlertLevel.Unconfirmed;

        if (rem.Value <= 7.0 || (HasActiveOfficialNotice() && rem.Value <= 10.0))
            return HousingAlertLevel.Critical;

        if (rem.Value <= Math.Clamp(warnDays, 1, 44) || HasActiveOfficialNotice())
            return HousingAlertLevel.Warning;

        return HousingAlertLevel.Normal;
    }
}

public sealed class CharacterHousingState
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public long UpdatedAtUnix { get; set; }
    public List<EstateRecord> Estates { get; set; } = [];
}

public sealed class HousingStateStore
{
    public int Version { get; set; } = 1;
    public long UpdatedAtUnix { get; set; }
    public Dictionary<string, CharacterHousingState> Characters { get; set; } = new(StringComparer.Ordinal);

    // 模块 B（自动保房）可选写入的最近执行摘要，供桌面端只读展示；模块 A 本身不依赖它
    public long LastAutoVisitAtUnix { get; set; }
    public bool LastAutoVisitSuccess { get; set; }
    public string LastAutoVisitMessage { get; set; } = string.Empty;
}

public sealed class HousingWarningItem
{
    public required string CharacterKey { get; init; }
    public required string CharacterDisplay { get; init; }
    public required bool IsCurrentCharacter { get; init; }
    public required EstateRecord Estate { get; init; }
    public required double? DaysRemaining { get; init; }
    public required HousingAlertLevel Level { get; init; }
}

public static class HousingStatePersistence
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static HousingStateStore Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                var data = JsonSerializer.Deserialize<HousingStateStore>(sr.ReadToEnd(), JsonOptions);
                if (data != null)
                {
                    data.Characters ??= new Dictionary<string, CharacterHousingState>(StringComparer.Ordinal);
                    return data;
                }
            }
        }
        catch { }

        return new HousingStateStore();
    }

    public static void SaveAtomic(string path, HousingStateStore store)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        store.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(store, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// 模块 A：房屋过期监控与提醒（独立模块，零依赖模块 B）。
/// 职责：
/// 1. 自动发现当前角色名下的个人房 / 部队房 / 共享房地址；
/// 2. 检测角色真正走进室内（HousingManager.IsInside / IsInWorkshop）并刷新 45 天本地保房计时；
/// 3. 捕获游戏内官方 30 天拆房预警（系统聊天消息 + 任务情报 ContentsInfo 窗口）；
/// 4. 原子同步到 housing_state.json 供游戏内 /sg 与桌面端 SubGuardManager 共用。
/// </summary>
public sealed class HousingMonitor : IDisposable
{
    private static readonly Regex RegexDaysCn = new(@"(?:剩余|还有|还剩|将在|约)\s*(\d{1,2})\s*(?:天|日)", RegexOptions.Compiled);
    private static readonly Regex RegexDaysEn = new(@"(\d{1,2})\s*days?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RegexHoursCn = new(@"(?:剩余|还有|还剩|将在|约)\s*(\d{1,2})\s*(?:小时|时)", RegexOptions.Compiled);
    private static readonly Regex RegexHoursEn = new(@"(\d{1,2})\s*hours?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Plugin plugin;
    public readonly string StateFilePath;
    public HousingStateStore Store { get; private set; }

    public bool IsTestAlertActive { get; set; }
    private string dismissedTodayDate = string.Empty;

    private DateTime lastOwnedScanUtc = DateTime.MinValue;
    private DateTime lastIndoorScanUtc = DateTime.MinValue;
    private DateTime lastContentsInfoScanUtc = DateTime.MinValue;
    private string lastInsideEstateKey = string.Empty;
    private DateTime lastInsideWriteUtc = DateTime.MinValue;

    // 帧热路径缓存：避免 UiWindows.Draw 每帧重复分配预警列表与查 Excel 表
    private readonly Dictionary<ushort, string> districtNameCache = [];
    private List<HousingWarningItem> cachedWarnings = [];
    private long cachedWarningsMinute = -1;
    private long storeRevision = 1;
    private long cachedWarningsRevision = -1;
    private int cachedWarningsWarnDays = -1;
    private long cachedTodayMinute = -1;
    private string cachedTodayDateStr = string.Empty;

    public HousingMonitor(Plugin plugin, string stateFilePath)
    {
        this.plugin = plugin;
        StateFilePath = stateFilePath;
        Store = HousingStatePersistence.Load(stateFilePath);
        plugin.ChatGui.ChatMessage += OnChatMessage;
    }

    public void Dispose()
    {
        plugin.ChatGui.ChatMessage -= OnChatMessage;
    }

    public void Tick(DateTime nowUtc)
    {
        if (!plugin.Config.EnableHousingMonitor)
            return;

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
        {
            lastInsideEstateKey = string.Empty;
            return;
        }

        if ((nowUtc - lastOwnedScanUtc).TotalSeconds >= 5.0)
        {
            lastOwnedScanUtc = nowUtc;
            ScanOwnedEstates();
        }

        if ((nowUtc - lastIndoorScanUtc).TotalSeconds >= 1.0)
        {
            lastIndoorScanUtc = nowUtc;
            ScanIndoorVisit(nowUtc);
        }

        if ((nowUtc - lastContentsInfoScanUtc).TotalSeconds >= 2.0)
        {
            lastContentsInfoScanUtc = nowUtc;
            ScanContentsInfoAddon();
        }
    }

    public unsafe void OpenTimersWindow()
    {
        try
        {
            var agent = AgentContentsTimer.Instance();
            if (agent != null)
                agent->Show();
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.Housing] 打开任务情报窗口失败");
        }
    }

    public static bool IsValidEstateAddress(ulong rawId, ushort territoryId, int ward, int plot)
    {
        return rawId != 0
            && rawId != ulong.MaxValue
            && territoryId != 0
            && territoryId != ushort.MaxValue
            && ward is >= 1 and <= 60
            && plot is >= 1 and <= 60;
    }

    private static bool IsValidHouseId(HouseId hid)
    {
        if (hid.Id == 0 || hid.Id == ulong.MaxValue || hid.IsApartment)
            return false;
        return IsValidEstateAddress(hid.Id, hid.TerritoryTypeId, hid.WardIndex + 1, hid.PlotIndex + 1);
    }

    public bool IsOnHomeWorld()
    {
        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return false;

        var homeId = plugin.PlayerState.HomeWorld.RowId;
        var curId = plugin.PlayerState.CurrentWorld.RowId;
        return homeId != 0 && curId != 0 && homeId == curId;
    }

    public unsafe bool HasCurrentCharacterPersonalEstate() => HasCurrentCharacterEstate("Personal");

    public unsafe bool HasCurrentCharacterEstate(string estateType)
    {
        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return false;

        if (IsOnHomeWorld())
        {
            try
            {
                var type = estateType.Equals("FreeCompany", StringComparison.OrdinalIgnoreCase)
                    ? EstateType.FreeCompanyEstate
                    : EstateType.PersonalEstate;
                if (IsValidHouseId(HousingManager.GetOwnedHouseId(type)))
                    return true;
            }
            catch { }
        }

        return GetCurrentCharacterEstate(estateType) != null;
    }

    public EstateRecord? GetCurrentCharacterEstate(string estateType)
    {
        if (!plugin.PlayerState.IsLoaded)
            return null;
        var key = plugin.PlayerState.ContentId.ToString();
        if (!Store.Characters.TryGetValue(key, out var ch))
            return null;
        return ch.Estates.FirstOrDefault(e => e.EstateType.Equals(estateType, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsInsideOwnPersonalHouse() => IsInsideOwnEstate("Personal");

    public unsafe bool IsInsideOwnEstate(string estateType)
    {
        if (!IsOnHomeWorld())
            return false;

        try
        {
            var hm = HousingManager.Instance();
            if (hm == null)
                return false;

            var isFc = estateType.Equals("FreeCompany", StringComparison.OrdinalIgnoreCase);
            var ownedId = HousingManager.GetOwnedHouseId(
                isFc ? EstateType.FreeCompanyEstate : EstateType.PersonalEstate);

            if (isFc && hm->IsInWorkshop())
            {
                if (!IsValidHouseId(ownedId))
                    return GetCurrentCharacterEstate("FreeCompany") != null;

                var wsCurId = hm->GetCurrentIndoorHouseId();
                if (!IsValidHouseId(wsCurId))
                    wsCurId = hm->GetCurrentHouseId();

                // 若工坊内能读到有效 HouseId 则校验确为本部队房屋；读不到则回退认定为本服部队工坊
                return !IsValidHouseId(wsCurId) || MatchesHouse(wsCurId, ownedId, hm);
            }

            if (!hm->IsInside() || hm->IsInWorkshop())
                return false;

            if (!IsValidHouseId(ownedId))
                return false;

            var curId = hm->GetCurrentIndoorHouseId();
            if (!IsValidHouseId(curId))
                curId = hm->GetCurrentHouseId();

            return MatchesHouse(curId, ownedId, hm);
        }
        catch
        {
            return false;
        }
    }

    public bool IsInOwnPersonalDistrictOutside() => IsInOwnEstateDistrictOutside("Personal");

    public unsafe bool IsInOwnEstateDistrictOutside(string estateType)
    {
        if (!IsOnHomeWorld())
            return false;

        try
        {
            var hm = HousingManager.Instance();
            if (hm == null || !hm->IsOutside())
                return false;

            var isFc = estateType.Equals("FreeCompany", StringComparison.OrdinalIgnoreCase);
            var ownedId = HousingManager.GetOwnedHouseId(
                isFc ? EstateType.FreeCompanyEstate : EstateType.PersonalEstate);
            if (!IsValidHouseId(ownedId))
                return false;

            return plugin.ClientState.TerritoryType == ownedId.TerritoryTypeId;
        }
        catch
        {
            return false;
        }
    }

    public void ManualCheckIn(string charKey, string estateKey, string source = "ManualCheckIn")
    {
        if (!Store.Characters.TryGetValue(charKey, out var ch))
            return;
        var est = ch.Estates.FirstOrDefault(e => e.EstateKey == estateKey);
        if (est == null)
            return;

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        est.LastVisitedInsideUnix = nowUnix;
        est.LastVisitedSource = source;
        est.OfficialDemolitionNoticeUnix = 0;
        est.OfficialRemainingDays = null;
        est.OfficialNoticeText = string.Empty;
        ch.UpdatedAtUnix = nowUnix;
        SaveStoreAndInvalidate();
        plugin.ChatGui.Print($"[SubGuard] 已手动校准 {est.EstateTypeDisplay}（{est.AddressDisplay}）为今日刚进屋，45 天保房计时已重置。");
    }

    public void TogglePauseDemolition(string charKey, string estateKey)
    {
        if (!Store.Characters.TryGetValue(charKey, out var ch))
            return;
        var est = ch.Estates.FirstOrDefault(e => e.EstateKey == estateKey);
        if (est == null)
            return;

        est.DemolitionPaused = !est.DemolitionPaused;
        ch.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SaveStoreAndInvalidate();
    }

    public void RecordAutoVisitOutcome(bool success, string message, string? markVisitedEstateType = null)
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Store.LastAutoVisitAtUnix = nowUnix;
        Store.LastAutoVisitSuccess = success;
        Store.LastAutoVisitMessage = message;

        if (!string.IsNullOrEmpty(markVisitedEstateType) && plugin.PlayerState.IsLoaded)
        {
            var charKey = plugin.PlayerState.ContentId.ToString();
            if (Store.Characters.TryGetValue(charKey, out var ch))
            {
                var target = ch.Estates.FirstOrDefault(e => e.EstateType.Equals(markVisitedEstateType, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    target.LastVisitedInsideUnix = nowUnix;
                    target.LastVisitedSource = "AutoVisit";
                    target.OfficialDemolitionNoticeUnix = 0;
                    target.OfficialRemainingDays = null;
                    target.OfficialNoticeText = string.Empty;
                    ch.UpdatedAtUnix = nowUnix;
                }
            }
        }

        SaveStoreAndInvalidate();
    }

    public List<HousingWarningItem> GetWarningEstates(bool forceRecompute = false)
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nowMinute = nowUnix / 60;
        var warnDays = Math.Clamp(plugin.Config.HousingWarnDays, 1, 44);
        var rev = Volatile.Read(ref storeRevision);

        if (!forceRecompute
            && cachedWarningsMinute == nowMinute
            && cachedWarningsRevision == rev
            && cachedWarningsWarnDays == warnDays)
        {
            return cachedWarnings;
        }

        var currentCid = plugin.PlayerState.IsLoaded ? plugin.PlayerState.ContentId.ToString() : string.Empty;
        var list = new List<HousingWarningItem>();

        foreach (var (charKey, ch) in Store.Characters)
        {
            var display = string.IsNullOrEmpty(ch.WorldName) ? ch.Name : $"{ch.Name}@{ch.WorldName}";
            foreach (var est in ch.Estates)
            {
                if (est.EstateType == "Shared")
                    continue;

                var level = est.GetAlertLevel(nowUnix, warnDays);
                if (level is HousingAlertLevel.Warning or HousingAlertLevel.Critical)
                {
                    list.Add(new HousingWarningItem
                    {
                        CharacterKey = charKey,
                        CharacterDisplay = display,
                        IsCurrentCharacter = !string.IsNullOrEmpty(currentCid) && charKey == currentCid,
                        Estate = est,
                        DaysRemaining = est.GetEstimatedDaysRemaining(nowUnix),
                        Level = level
                    });
                }
            }
        }

        if (list.Count > 1)
        {
            list.Sort((a, b) =>
            {
                var c = (b.Level == HousingAlertLevel.Critical).CompareTo(a.Level == HousingAlertLevel.Critical);
                return c != 0 ? c : (a.DaysRemaining ?? 999.0).CompareTo(b.DaysRemaining ?? 999.0);
            });
        }

        cachedWarnings = list;
        cachedWarningsMinute = nowMinute;
        cachedWarningsRevision = rev;
        cachedWarningsWarnDays = warnDays;
        return list;
    }

    private string GetTodayDateStringCached()
    {
        var minute = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
        if (cachedTodayMinute != minute)
        {
            cachedTodayMinute = minute;
            cachedTodayDateStr = DateTime.Now.ToString("yyyy-MM-dd");
        }
        return cachedTodayDateStr;
    }

    public bool ShouldShowInGameReminder(out List<HousingWarningItem> warnings)
    {
        warnings = GetWarningEstates();

        if (IsTestAlertActive)
        {
            if (warnings.Count == 0)
            {
                warnings.Add(new HousingWarningItem
                {
                    CharacterKey = "test",
                    CharacterDisplay = plugin.PlayerState.IsLoaded ? plugin.PlayerState.CharacterName : "当前角色",
                    IsCurrentCharacter = true,
                    Estate = new EstateRecord
                    {
                        EstateKey = "Personal",
                        EstateType = "Personal",
                        DistrictName = "海雾村",
                        Ward = 1,
                        Plot = 1,
                        LastVisitedInsideUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)(34 * 86400)
                    },
                    DaysRemaining = 11.0,
                    Level = HousingAlertLevel.Warning
                });
            }
            return true;
        }

        if (!plugin.Config.EnableHousingMonitor || !plugin.Config.EnableHousingInGameReminder)
            return false;

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return false;

        if (plugin.Stage != AutoCollectStage.Idle || plugin.HousingAutoVisit.IsBusy)
            return false;

        if (plugin.Config.HidePopupInCombatOrDuty && plugin.IsCombatOrDuty())
            return false;

        if (warnings.Count == 0)
            return false;

        if (dismissedTodayDate == GetTodayDateStringCached())
            return false;

        return true;
    }

    public void DismissReminderForToday()
    {
        IsTestAlertActive = false;
        dismissedTodayDate = DateTime.Now.ToString("yyyy-MM-dd");
        plugin.ChatGui.Print("[SubGuard] 今日房屋到期提醒已静音（明天或进入临界 7 天后会再次提醒）。");
    }

    public unsafe void ForceScanNow()
    {
        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return;
        ScanOwnedEstates();
        ScanIndoorVisit(DateTime.UtcNow);
        ScanContentsInfoAddon();
    }

    private unsafe void ScanOwnedEstates()
    {
        try
        {
            // 跨服/跨大区旅行期间 GetOwnedHouseId 会返回无效哨兵值 0xFFFFFFFFFFFFFFFF，直接跳过以免污染母服房产数据
            if (!IsOnHomeWorld())
                return;

            var hm = HousingManager.Instance();
            if (hm == null)
                return;

            var charKey = plugin.PlayerState.ContentId.ToString();
            var charName = plugin.PlayerState.CharacterName;
            var worldName = plugin.PlayerState.HomeWorld.Value.Name.ToString();
            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var discovered = new List<(string Key, string Type, ulong RawId, ushort TerritoryId, int Ward, int Plot)>();

            void TryAdd(string key, string type, HouseId hid)
            {
                if (!IsValidHouseId(hid))
                    return;
                if (discovered.Any(d => d.Key == key))
                    return;
                discovered.Add((key, type, hid.Id, hid.TerritoryTypeId, hid.WardIndex + 1, hid.PlotIndex + 1));
            }

            TryAdd("Personal", "Personal", HousingManager.GetOwnedHouseId(EstateType.PersonalEstate));
            TryAdd("FreeCompany", "FreeCompany", HousingManager.GetOwnedHouseId(EstateType.FreeCompanyEstate));

            // 兜底：若 GetOwnedHouseId 尚未同步完整，尝试从 Telepo 传送列表中补全缺失的个人/部队房
            if (discovered.Count < 2)
            {
                try
                {
                    var tp = Telepo.Instance();
                    if (tp != null)
                    {
                        foreach (var info in tp->TeleportList)
                        {
                            if (!IsValidHouseId(info.HouseId))
                                continue;
                            if (info.EstateType == EstateType.PersonalEstate)
                                TryAdd("Personal", "Personal", info.HouseId);
                            else if (info.EstateType == EstateType.FreeCompanyEstate)
                                TryAdd("FreeCompany", "FreeCompany", info.HouseId);
                        }
                    }
                }
                catch { }
            }

            var hasExisting = Store.Characters.TryGetValue(charKey, out var ch);
            if (!hasExisting || ch == null)
            {
                if (discovered.Count == 0)
                    return;
                ch = new CharacterHousingState
                {
                    ContentId = plugin.PlayerState.ContentId,
                    Name = charName,
                    WorldName = worldName,
                    UpdatedAtUnix = nowUnix,
                    Estates = []
                };
                Store.Characters[charKey] = ch;
            }

            var changed = ch.Name != charName || ch.WorldName != worldName;
            ch.Name = charName;
            ch.WorldName = worldName;

            // 清理早期版本遗留的共享房屋记录（室友无法重置拆房计时，不展示不校准）
            if (ch.Estates.RemoveAll(e => e.EstateType.Equals("Shared", StringComparison.OrdinalIgnoreCase)) > 0)
                changed = true;

            foreach (var item in discovered)
            {
                var distName = ResolveDistrictName(item.TerritoryId);
                var existing = ch.Estates.FirstOrDefault(e => e.EstateKey == item.Key);
                if (existing == null)
                {
                    ch.Estates.Add(new EstateRecord
                    {
                        EstateKey = item.Key,
                        EstateType = item.Type,
                        HouseIdRaw = item.RawId,
                        TerritoryId = item.TerritoryId,
                        DistrictName = distName,
                        Ward = item.Ward,
                        Plot = item.Plot
                    });
                    changed = true;
                }
                else
                {
                    // 仅当旧记录本身是合法房产地址且确实变更为新地址时，才视为搬家并重置旧倒计时；
                    // 若旧记录是历史版本写入的无效哨兵地址（如 65535 / 64区128号），只修复地址不清空既有打卡记录。
                    var existingWasValid = IsValidEstateAddress(
                        existing.HouseIdRaw, existing.TerritoryId, existing.Ward, existing.Plot);
                    var movedHouse = existingWasValid
                        && (existing.TerritoryId != item.TerritoryId || existing.Ward != item.Ward || existing.Plot != item.Plot);
                    if (movedHouse)
                    {
                        existing.LastVisitedInsideUnix = 0;
                        existing.LastVisitedSource = string.Empty;
                        existing.OfficialDemolitionNoticeUnix = 0;
                        existing.OfficialRemainingDays = null;
                        existing.OfficialNoticeText = string.Empty;
                        changed = true;
                    }

                    if (existing.HouseIdRaw != item.RawId || existing.TerritoryId != item.TerritoryId
                        || existing.DistrictName != distName || existing.Ward != item.Ward || existing.Plot != item.Plot)
                    {
                        existing.HouseIdRaw = item.RawId;
                        existing.TerritoryId = item.TerritoryId;
                        existing.DistrictName = distName;
                        existing.Ward = item.Ward;
                        existing.Plot = item.Plot;
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                ch.UpdatedAtUnix = nowUnix;
                SaveStoreAndInvalidate();
                plugin.Log.Information("[SubGuard.Housing] 已同步 {Chara} 的 {Count} 处房产信息。", charName, ch.Estates.Count);
            }
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.Housing] 扫描名下房产失败");
        }
    }

    private unsafe void ScanIndoorVisit(DateTime nowUtc)
    {
        try
        {
            // 跨服期间不可能进入自己母服的个人房/部队房，防止误将外服他人房屋/工坊记为本服打卡
            if (!IsOnHomeWorld())
            {
                lastInsideEstateKey = string.Empty;
                return;
            }

            var hm = HousingManager.Instance();
            if (hm == null)
                return;

            var isInWorkshop = hm->IsInWorkshop();
            var isInside = hm->IsInside();
            if (!isInside && !isInWorkshop)
            {
                lastInsideEstateKey = string.Empty;
                return;
            }

            var charKey = plugin.PlayerState.ContentId.ToString();
            if (!Store.Characters.TryGetValue(charKey, out var ch) || ch.Estates.Count == 0)
            {
                ScanOwnedEstates();
                if (!Store.Characters.TryGetValue(charKey, out ch) || ch.Estates.Count == 0)
                    return;
            }

            EstateRecord? matched = null;
            var source = "IndoorEnter";

            var personalId = HousingManager.GetOwnedHouseId(EstateType.PersonalEstate);
            var fcId = HousingManager.GetOwnedHouseId(EstateType.FreeCompanyEstate);

            if (isInWorkshop)
            {
                // 进入部队工坊必然先经过部队房室内大厅；若能读到有效 HouseId 则额外核对确属本部队房屋
                var wsCurId = hm->GetCurrentIndoorHouseId();
                if (!IsValidHouseId(wsCurId))
                    wsCurId = hm->GetCurrentHouseId();

                var belongsToOwnFc = !IsValidHouseId(fcId) || !IsValidHouseId(wsCurId) || MatchesHouse(wsCurId, fcId, hm);
                if (belongsToOwnFc)
                {
                    matched = ch.Estates.FirstOrDefault(e => e.EstateType == "FreeCompany");
                    source = "WorkshopEnter";
                }
            }
            else
            {
                var curId = hm->GetCurrentIndoorHouseId();
                if (!IsValidHouseId(curId))
                    curId = hm->GetCurrentHouseId();

                if (IsValidHouseId(personalId) && MatchesHouse(curId, personalId, hm))
                    matched = ch.Estates.FirstOrDefault(e => e.EstateKey == "Personal");
                else if (IsValidHouseId(fcId) && MatchesHouse(curId, fcId, hm))
                    matched = ch.Estates.FirstOrDefault(e => e.EstateKey == "FreeCompany");
            }

            if (matched == null)
                return;

            var isNewEntry = !string.Equals(lastInsideEstateKey, matched.EstateKey, StringComparison.Ordinal);
            if (!isNewEntry && (nowUtc - lastInsideWriteUtc).TotalMinutes < 10.0)
                return;

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var hadOfficialWarning = matched.HasActiveOfficialNotice();
            matched.LastVisitedInsideUnix = nowUnix;
            matched.LastVisitedSource = plugin.HousingAutoVisit.IsBusy && matched.EstateType == "Personal"
                ? "AutoVisit"
                : source;
            matched.OfficialDemolitionNoticeUnix = 0;
            matched.OfficialRemainingDays = null;
            matched.OfficialNoticeText = string.Empty;
            ch.UpdatedAtUnix = nowUnix;

            SaveStoreAndInvalidate();
            lastInsideEstateKey = matched.EstateKey;
            lastInsideWriteUtc = nowUtc;

            if (isNewEntry && (matched.EstateType == "Personal" || hadOfficialWarning))
            {
                plugin.ChatGui.Print($"[SubGuard] 已记录进入{matched.EstateTypeDisplay}（{matched.AddressDisplay}），45 天保房计时已重置。");
            }

            plugin.Log.Information("[SubGuard.Housing] 室内打卡：{Type} ({Addr}), source={Src}",
                matched.EstateType, matched.AddressDisplay, matched.LastVisitedSource);
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.Housing] 扫描室内打卡失败");
        }
    }

    private unsafe static bool MatchesHouse(HouseId current, HouseId owned, HousingManager* hm)
    {
        if (!IsValidHouseId(owned))
            return false;

        if (IsValidHouseId(current))
        {
            if (current.Id == owned.Id)
                return true;
            if (current.TerritoryTypeId == owned.TerritoryTypeId
                && current.WardIndex == owned.WardIndex
                && current.PlotIndex == owned.PlotIndex)
                return true;
        }

        // 兜底：通过原始住宅区 TerritoryId + Ward + Plot 匹配
        var origTerr = HousingManager.GetOriginalHouseTerritoryTypeId();
        var ward = hm->GetCurrentWard();
        var plot = hm->GetCurrentPlot();
        return origTerr != 0
            && origTerr != ushort.MaxValue
            && origTerr == owned.TerritoryTypeId
            && ward >= 0 && ward == owned.WardIndex
            && plot >= 0 && plot == owned.PlotIndex;
    }

    private void OnChatMessage(IHandleableChatMessage chatMessage)
    {
        if (!plugin.Config.EnableHousingMonitor || !plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return;

        // 仅监听系统公告/系统消息，防止玩家聊天闲聊误触发
        if (chatMessage.LogKind is not (XivChatType.SystemMessage or XivChatType.Notice or XivChatType.Urgent or XivChatType.SystemError or XivChatType.Echo))
            return;

        var text = chatMessage.OriginalMessage.ToString();
        if (string.IsNullOrWhiteSpace(text))
            return;

        TryParseAndRecordOfficialNotice(text, "Chat");
    }

    private unsafe void ScanContentsInfoAddon()
    {
        try
        {
            var addon = plugin.GameGui.GetAddonByName<AtkUnitBase>("ContentsInfo");
            if (addon == null || !addon->IsVisible)
                return;

            var texts = new List<string>();
            CollectVisibleTexts(addon, texts);

            var detail = plugin.GameGui.GetAddonByName<AtkUnitBase>("ContentsInfoDetail");
            if (detail != null && detail->IsVisible)
                CollectVisibleTexts(detail, texts);

            if (texts.Count == 0)
                return;

            var combined = string.Join(" | ", texts);
            if (!ContainsDemolitionKeyword(combined))
                return;

            // 先逐段尝试，再合并文本尝试（处理“个人房屋”与“剩余 X 天”分属两个文本节点的情况）
            var matched = false;
            foreach (var t in texts)
            {
                if (TryParseAndRecordOfficialNotice(t, "ContentsInfo"))
                    matched = true;
            }

            if (!matched)
                TryParseAndRecordOfficialNotice(combined, "ContentsInfo");
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.Housing] 读取 ContentsInfo 窗口失败");
        }
    }

    private unsafe static void CollectVisibleTexts(AtkUnitBase* addon, List<string> output)
    {
        var list = addon->UldManager.NodeList;
        var count = addon->UldManager.NodeListCount;
        if (list == null || count <= 0)
            return;

        for (var i = 0; i < count; i++)
            CollectNodeTexts(list[i], output, depth: 0);
    }

    private unsafe static void CollectNodeTexts(AtkResNode* node, List<string> output, int depth)
    {
        if (node == null || !node->IsVisible() || depth > 4)
            return;

        if (node->Type == NodeType.Text)
        {
            var textNode = (AtkTextNode*)node;
            var s = textNode->NodeText.ToString().Trim();
            if (!string.IsNullOrEmpty(s))
                output.Add(s);
            return;
        }

        if ((int)node->Type >= 1000)
        {
            var compNode = (AtkComponentNode*)node;
            if (compNode->Component != null)
            {
                var subList = compNode->Component->UldManager.NodeList;
                var subCount = compNode->Component->UldManager.NodeListCount;
                if (subList != null && subCount > 0)
                {
                    for (var i = 0; i < subCount; i++)
                        CollectNodeTexts(subList[i], output, depth + 1);
                }
            }
        }
    }

    private static bool ContainsDemolitionKeyword(string text)
    {
        return text.Contains("自动拆除", StringComparison.Ordinal)
            || text.Contains("拆除准备", StringComparison.Ordinal)
            || text.Contains("即将被拆除", StringComparison.Ordinal)
            || text.Contains("Auto-Demolition", StringComparison.OrdinalIgnoreCase)
            || text.Contains("demolition", StringComparison.OrdinalIgnoreCase);
    }

    public bool TryParseAndRecordOfficialNotice(string text, string source)
    {
        if (!ContainsDemolitionKeyword(text))
            return false;

        int? parsedDays = null;
        var m = RegexDaysCn.Match(text);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var dCn))
            parsedDays = Math.Clamp(dCn, 0, 45);
        else if ((m = RegexDaysEn.Match(text)).Success && int.TryParse(m.Groups[1].Value, out var dEn))
            parsedDays = Math.Clamp(dEn, 0, 45);
        else if (RegexHoursCn.IsMatch(text) || RegexHoursEn.IsMatch(text))
            parsedDays = 0;

        // 即使官方消息只说“进入自动拆除准备”没带具体天数，也按最多 15 天兜底预警
        parsedDays ??= 15;

        var isFc = text.Contains("部队", StringComparison.Ordinal)
            || text.Contains("Free Company", StringComparison.OrdinalIgnoreCase);
        var isPersonal = text.Contains("个人", StringComparison.Ordinal)
            || text.Contains("Private", StringComparison.OrdinalIgnoreCase);

        if (!plugin.PlayerState.IsLoaded)
            return false;

        var charKey = plugin.PlayerState.ContentId.ToString();
        if (!Store.Characters.TryGetValue(charKey, out var ch) || ch.Estates.Count == 0)
            return false;

        EstateRecord? target = null;
        if (isPersonal && !isFc)
            target = ch.Estates.FirstOrDefault(e => e.EstateType == "Personal");
        else if (isFc && !isPersonal)
            target = ch.Estates.FirstOrDefault(e => e.EstateType == "FreeCompany");
        else
            target = ch.Estates.FirstOrDefault(e => e.EstateType == "Personal")
                  ?? ch.Estates.FirstOrDefault(e => e.EstateType == "FreeCompany");

        if (target == null)
            return false;

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var compactText = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (compactText.Length > 120)
            compactText = compactText[..120] + "…";

        // 避免 ContentsInfo 开着时每 2 秒反复落盘
        if (target.OfficialRemainingDays == parsedDays
            && target.OfficialDemolitionNoticeUnix > 0
            && (nowUnix - target.OfficialDemolitionNoticeUnix) < 3600)
            return true;

        target.OfficialDemolitionNoticeUnix = nowUnix;
        target.OfficialRemainingDays = parsedDays;
        target.OfficialNoticeText = compactText;
        ch.UpdatedAtUnix = nowUnix;
        SaveStoreAndInvalidate();

        plugin.Log.Warning("[SubGuard.Housing] 从 {Src} 捕获到官方拆房预警：{Type} ({Addr}) 剩余约 {Days} 天 — {Text}",
            source, target.EstateType, target.AddressDisplay, parsedDays, compactText);
        return true;
    }

    private void SaveStoreAndInvalidate()
    {
        HousingStatePersistence.SaveAtomic(StateFilePath, Store);
        Interlocked.Increment(ref storeRevision);
    }

    private string ResolveDistrictName(ushort territoryId)
    {
        if (districtNameCache.TryGetValue(territoryId, out var cached))
            return cached;

        string resolved = string.Empty;
        try
        {
            var row = plugin.DataManager.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territoryId);
            var name = row?.PlaceName.ValueNullable?.Name.ToString();
            if (!string.IsNullOrWhiteSpace(name))
                resolved = name;
        }
        catch { }

        if (string.IsNullOrEmpty(resolved))
        {
            resolved = territoryId switch
            {
                339 => "海雾村",
                340 => "薰衣草苗圃",
                341 => "高脚孤丘",
                641 => "白银乡",
                979 => "穹顶皓天",
                _ => territoryId > 0 ? $"住宅区#{territoryId}" : "未知住宅区"
            };
        }

        districtNameCache[territoryId] = resolved;
        return resolved;
    }
}
