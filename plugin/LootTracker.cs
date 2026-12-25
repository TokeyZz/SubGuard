using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace SubGuard;

public sealed class LootItemRecord
{
    public uint ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public int Count { get; set; }
    public bool IsHq { get; set; }
    public uint NpcUnitPrice { get; set; }
    public bool IsMarketable { get; set; }
    public uint MarketUnitPrice { get; set; }
    public uint EffectiveUnitPrice { get; set; }
    public string PriceSource { get; set; } = "NPC"; // "NPC" or "MB"
    public long MarketUpdatedAtUnix { get; set; }

    [JsonIgnore]
    public long TotalGil => (long)Count * EffectiveUnitPrice;

    public void RecalculateEffectivePrice()
    {
        if (IsMarketable && MarketUnitPrice > NpcUnitPrice)
        {
            EffectiveUnitPrice = MarketUnitPrice;
            PriceSource = "MB";
        }
        else
        {
            EffectiveUnitPrice = NpcUnitPrice;
            PriceSource = "NPC";
        }
    }
}

public sealed class VoyageLootRecord
{
    public string VoyageKey { get; set; } = string.Empty;
    public long RecordedAtUnix { get; set; }
    public uint ReturnTimeUnix { get; set; }
    public string CharacterKey { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public int Slot { get; set; }
    public string SubmarineName { get; set; } = string.Empty;
    public string Route { get; set; } = string.Empty;
    public List<LootItemRecord> Items { get; set; } = [];
    public long NpcTotalGil { get; set; }
    public long MarketTotalGil { get; set; }
    public long TotalGil { get; set; }
    /// <summary>true 表示该航次由他人/其他设备/未开插件时收取，本机未能捕获产物</summary>
    public bool CollectedExternally { get; set; }
    public string Note { get; set; } = string.Empty;

    public void RecalculateTotals()
    {
        long npc = 0;
        long mb = 0;
        foreach (var item in Items)
        {
            item.RecalculateEffectivePrice();
            var val = item.TotalGil;
            if (item.PriceSource == "MB")
                mb += val;
            else
                npc += val;
        }
        NpcTotalGil = npc;
        MarketTotalGil = mb;
        TotalGil = npc + mb;
    }
}

public sealed class LootHistoryStore
{
    public long UpdatedAtUnix { get; set; }
    public List<VoyageLootRecord> Voyages { get; set; } = [];
}

public sealed record UniversalisItemPrice(uint ItemId, uint PriceNq, uint PriceHq, long UpdatedAtUnix);

public sealed class CollectSessionSummary
{
    public int SessionIndex { get; init; }
    public long StartedAtUnix { get; init; }
    public long EndedAtUnix { get; init; }
    public int LocalSubCount { get; init; }
    public int ExternalSubCount { get; init; }
    public bool IsPureExternal => LocalSubCount == 0 && ExternalSubCount > 0;
    public long TotalGil { get; init; }
    public long NpcTotalGil { get; init; }
    public long MarketTotalGil { get; init; }
    public long? DeltaFromPrevGil { get; set; }
    public double? DeltaFromPrevPct { get; set; }
    public long? RecentAvgBaselineGil { get; set; }
    public long? DeltaFromRecentAvgGil { get; set; }
    public double? DeltaFromRecentAvgPct { get; set; }
    public List<VoyageLootRecord> Voyages { get; init; } = [];
}

public sealed class LootSummaryStats
{
    public int SessionCount { get; init; }
    public int ExternalSessionCount { get; init; }
    public int VoyageCount { get; init; }
    public int ExternalVoyageCount { get; init; }
    public long TotalGil { get; init; }
    public long NpcTotalGil { get; init; }
    public long MarketTotalGil { get; init; }
    public long AvgPerSessionGil => SessionCount > 0 ? TotalGil / SessionCount : 0;
    public long AvgPerVoyageGil => VoyageCount > 0 ? TotalGil / VoyageCount : 0;
    public CollectSessionSummary? LatestSession { get; init; }
    public CollectSessionSummary? BestSession { get; init; }
    public CollectSessionSummary? WorstSession { get; init; }
    public List<CollectSessionSummary> Sessions { get; init; } = [];
    public List<SubmarineEarningsRow> BySubmarine { get; init; } = [];
    public List<ItemEarningsRow> TopItems { get; init; } = [];
}

public sealed record SubmarineEarningsRow(string SubmarineName, string CharacterDisplay, int VoyageCount, int ExternalCount, long TotalGil, long AvgPerVoyageGil);

public sealed record ItemEarningsRow(uint ItemId, string ItemName, bool IsHq, int TotalCount, uint LatestUnitPrice, string PriceSource, long TotalGil);

public sealed class LootTracker
{
    private const int MaxStoredVoyages = 2000;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Plugin plugin;
    private readonly string filePath;
    private readonly object storeLock = new();
    private readonly HashSet<string> knownVoyageKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> lastSlotFingerprint = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (uint Nq, uint Hq, long FetchedAtUnix)> priceCache = new(StringComparer.Ordinal);

    private LootHistoryStore store;
    private int isRefreshingPrices;
    private long dataVersion = 1;
    private long cachedStatsVersion = -1;
    private int? cachedStatsScope;
    private LootSummaryStats? cachedStats;
    public string LastPriceStatus { get; private set; } = string.Empty;
    public bool IsRefreshingPrices => Volatile.Read(ref isRefreshingPrices) == 1;

    public string FilePath => filePath;

    public LootTracker(Plugin plugin, string filePath)
    {
        this.plugin = plugin;
        this.filePath = filePath;
        store = LoadFromDisk(filePath);
        foreach (var v in store.Voyages)
        {
            if (!string.IsNullOrWhiteSpace(v.VoyageKey))
                knownVoyageKeys.Add(v.VoyageKey);
        }
    }

    public List<VoyageLootRecord> GetVoyagesSnapshot()
    {
        lock (storeLock)
        {
            return store.Voyages.OrderByDescending(v => v.RecordedAtUnix).ToList();
        }
    }

    public LootSummaryStats ComputeStats(int? lastSessions = null)
    {
        var ver = Volatile.Read(ref dataVersion);
        if (cachedStats != null && cachedStatsVersion == ver && cachedStatsScope == lastSessions)
            return cachedStats;

        List<VoyageLootRecord> allOrdered;
        lock (storeLock)
        {
            ver = dataVersion;
            if (cachedStats != null && cachedStatsVersion == ver && cachedStatsScope == lastSessions)
                return cachedStats;
            allOrdered = store.Voyages.OrderBy(v => v.RecordedAtUnix).ToList();
        }

        // 将相邻 30 分钟内且不重复槽位的收艇记录聚类为同一次收艇轮次（通常 4 艘为 1 次）
        var allSessions = BuildSessions(allOrdered);

        // 先基于完整历史计算每一轮「较上次」与「较此前最近 5 次均值」的涨跌对比，确保筛选最近 N 次时对比基准依然准确
        var prevEffective = new List<CollectSessionSummary>();
        foreach (var s in allSessions)
        {
            if (s.IsPureExternal)
                continue;

            if (prevEffective.Count > 0)
            {
                var prev = prevEffective[^1];
                s.DeltaFromPrevGil = s.TotalGil - prev.TotalGil;
                if (prev.TotalGil > 0)
                    s.DeltaFromPrevPct = (double)(s.TotalGil - prev.TotalGil) / prev.TotalGil * 100.0;

                var recentWindow = prevEffective.Skip(Math.Max(0, prevEffective.Count - 5)).ToList();
                var baseAvg = (long)Math.Round(recentWindow.Average(x => (double)x.TotalGil));
                s.RecentAvgBaselineGil = baseAvg;
                s.DeltaFromRecentAvgGil = s.TotalGil - baseAvg;
                if (baseAvg > 0)
                    s.DeltaFromRecentAvgPct = (double)(s.TotalGil - baseAvg) / baseAvg * 100.0;
            }

            prevEffective.Add(s);
        }

        var scopedSessions = lastSessions.HasValue && lastSessions.Value > 0 && allSessions.Count > lastSessions.Value
            ? allSessions.Skip(allSessions.Count - lastSessions.Value).ToList()
            : allSessions;

        var scopedVoyages = scopedSessions.SelectMany(s => s.Voyages).ToList();
        var localVoyages = scopedVoyages.Where(v => !v.CollectedExternally).ToList();
        var externalVoyageCount = scopedVoyages.Count - localVoyages.Count;
        var effectiveSessions = scopedSessions.Where(s => !s.IsPureExternal).ToList();

        long total = 0;
        long npc = 0;
        long mb = 0;
        foreach (var v in localVoyages)
        {
            total += v.TotalGil;
            npc += v.NpcTotalGil;
            mb += v.MarketTotalGil;
        }

        var latest = effectiveSessions.LastOrDefault();
        var best = effectiveSessions.OrderByDescending(s => s.TotalGil).FirstOrDefault();
        var worst = effectiveSessions.OrderBy(s => s.TotalGil).FirstOrDefault();

        var bySub = scopedVoyages
            .GroupBy(v => $"{v.CharacterKey}:{v.SubmarineName}", StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First();
                var charDisp = string.IsNullOrEmpty(first.WorldName)
                    ? first.CharacterName
                    : $"{first.CharacterName}@{first.WorldName}";
                var subLocal = g.Where(x => !x.CollectedExternally).ToList();
                var subExt = g.Count() - subLocal.Count;
                var subTotal = subLocal.Sum(x => x.TotalGil);
                var cnt = subLocal.Count;
                return new SubmarineEarningsRow(first.SubmarineName, charDisp, cnt, subExt, subTotal, cnt > 0 ? subTotal / cnt : 0);
            })
            .OrderByDescending(x => x.TotalGil)
            .ThenByDescending(x => x.ExternalCount)
            .ToList();

        var topItems = localVoyages
            .SelectMany(v => v.Items)
            .GroupBy(i => (i.ItemId, i.IsHq))
            .Select(g =>
            {
                var latestItem = g.Last();
                var totalCnt = g.Sum(x => x.Count);
                var totalVal = g.Sum(x => x.TotalGil);
                return new ItemEarningsRow(
                    latestItem.ItemId,
                    latestItem.ItemName,
                    latestItem.IsHq,
                    totalCnt,
                    latestItem.EffectiveUnitPrice,
                    latestItem.PriceSource,
                    totalVal);
            })
            .OrderByDescending(x => x.TotalGil)
            .Take(20)
            .ToList();

        var computed = new LootSummaryStats
        {
            SessionCount = effectiveSessions.Count,
            ExternalSessionCount = scopedSessions.Count - effectiveSessions.Count,
            VoyageCount = localVoyages.Count,
            ExternalVoyageCount = externalVoyageCount,
            TotalGil = total,
            NpcTotalGil = npc,
            MarketTotalGil = mb,
            LatestSession = latest,
            BestSession = best,
            WorstSession = worst,
            Sessions = scopedSessions,
            BySubmarine = bySub,
            TopItems = topItems
        };

        cachedStats = computed;
        cachedStatsScope = lastSessions;
        cachedStatsVersion = ver;
        return computed;
    }

    private static List<CollectSessionSummary> BuildSessions(List<VoyageLootRecord> orderedAsc)
    {
        var groups = new List<List<VoyageLootRecord>>();
        List<VoyageLootRecord>? cur = null;
        HashSet<string>? curSlots = null;
        long curEnd = 0;

        foreach (var v in orderedAsc)
        {
            var slotKey = $"{v.CharacterKey}:{v.Slot}";
            if (cur == null || (v.RecordedAtUnix - curEnd) > 1800 || curSlots!.Contains(slotKey))
            {
                cur = [v];
                curSlots = new HashSet<string>(StringComparer.Ordinal) { slotKey };
                curEnd = v.RecordedAtUnix;
                groups.Add(cur);
            }
            else
            {
                cur.Add(v);
                curSlots.Add(slotKey);
                if (v.RecordedAtUnix > curEnd)
                    curEnd = v.RecordedAtUnix;
            }
        }

        var result = new List<CollectSessionSummary>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var local = g.Where(x => !x.CollectedExternally).ToList();
            result.Add(new CollectSessionSummary
            {
                SessionIndex = i + 1,
                StartedAtUnix = g.Min(x => x.RecordedAtUnix),
                EndedAtUnix = g.Max(x => x.RecordedAtUnix),
                LocalSubCount = local.Count,
                ExternalSubCount = g.Count - local.Count,
                TotalGil = local.Sum(x => x.TotalGil),
                NpcTotalGil = local.Sum(x => x.NpcTotalGil),
                MarketTotalGil = local.Sum(x => x.MarketTotalGil),
                Voyages = g.OrderBy(x => x.Slot).ToList()
            });
        }
        return result;
    }

    public bool HasVoyageKey(string voyageKey)
    {
        lock (storeLock)
        {
            return knownVoyageKeys.Contains(voyageKey);
        }
    }

    public bool RecordExternalCollection(
        string charKey,
        string charName,
        string worldName,
        int slot,
        string subName,
        uint oldReturnTimeUnix,
        long detectedAtUnix)
    {
        var voyageKey = $"{charKey}:{slot}:{oldReturnTimeUnix}";
        lock (storeLock)
        {
            if (knownVoyageKeys.Contains(voyageKey))
                return false;

            knownVoyageKeys.Add(voyageKey);
            store.Voyages.Add(new VoyageLootRecord
            {
                VoyageKey = voyageKey,
                RecordedAtUnix = detectedAtUnix,
                ReturnTimeUnix = oldReturnTimeUnix,
                CharacterKey = charKey,
                CharacterName = charName,
                WorldName = worldName,
                Slot = slot,
                SubmarineName = subName,
                Route = string.Empty,
                Items = [],
                NpcTotalGil = 0,
                MarketTotalGil = 0,
                TotalGil = 0,
                CollectedExternally = true,
                Note = "他人/外部已收"
            });

            if (store.Voyages.Count > MaxStoredVoyages)
                store.Voyages.RemoveRange(0, store.Voyages.Count - MaxStoredVoyages);

            SaveToDiskLocked();
            Interlocked.Increment(ref dataVersion);
            return true;
        }
    }

    public void ClearAllHistory()
    {
        lock (storeLock)
        {
            store.Voyages.Clear();
            knownVoyageKeys.Clear();
            lastSlotFingerprint.Clear();
            SaveToDiskLocked();
            Interlocked.Increment(ref dataVersion);
        }
    }

    /// <summary>
    /// 在部队工房内高频读取内存中的 GatheredData，自动捕获每次收艇产物（无论是手动还是 AutoRetainer 自动收艇）。
    /// </summary>
    public unsafe void ScanWorkshopLoot()
    {
        if (!plugin.Config.EnableLootTracking)
            return;

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
            return;

        try
        {
            var hm = HousingManager.Instance();
            if (hm == null || hm->WorkshopTerritory == null)
                return;

            var subs = hm->WorkshopTerritory->Submersible.Data;
            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var charKey = plugin.PlayerState.ContentId.ToString();
            var charName = plugin.PlayerState.CharacterName;
            var worldName = plugin.PlayerState.HomeWorld.Value.Name.ToString();

            var itemSheet = plugin.DataManager.GetExcelSheet<Item>();
            var sectorSheet = plugin.DataManager.GetExcelSheet<SubmarineExploration>();

            for (var slot = 0; slot < subs.Length; slot++)
            {
                var sub = subs[slot];
                if (sub.RegisterTime == 0 || sub.ReturnTime == 0)
                    continue;

                // 仅捕获已归航的航次（防止已重新派遣后的未来 ReturnTime 误关联旧内存残留）
                if (sub.ReturnTime > nowUnix + 120)
                    continue;

                var voyageKey = $"{charKey}:{slot}:{sub.ReturnTime}";
                if (knownVoyageKeys.Contains(voyageKey))
                    continue;

                var gathered = sub.GatheredData;
                var rawItems = new List<(uint ItemId, int Count, bool IsHq)>();
                var routePoints = new List<string>();
                var fpBuilder = new StringBuilder();

                for (var gIdx = 0; gIdx < gathered.Length; gIdx++)
                {
                    var g = gathered[gIdx];
                    if (g.Point == 0 && g.ItemIdPrimary == 0 && g.ItemIdAdditional == 0)
                        continue;

                    if (g.Point > 0)
                    {
                        var loc = sectorSheet?.GetRowOrDefault(g.Point)?.Location.ToString().Trim();
                        routePoints.Add(string.IsNullOrWhiteSpace(loc) ? $"#{g.Point}" : loc);
                    }

                    if (g.ItemIdPrimary > 0 && g.ItemCountPrimary > 0)
                    {
                        rawItems.Add((g.ItemIdPrimary, g.ItemCountPrimary, g.ItemHQPrimary));
                        fpBuilder.Append($"{g.Point}:{g.ItemIdPrimary}x{g.ItemCountPrimary}{(g.ItemHQPrimary ? "H" : "N")};");
                    }

                    if (g.ItemIdAdditional > 0 && g.ItemCountAdditional > 0)
                    {
                        rawItems.Add((g.ItemIdAdditional, g.ItemCountAdditional, g.ItemHQAdditional));
                        fpBuilder.Append($"{g.Point}:{g.ItemIdAdditional}x{g.ItemCountAdditional}{(g.ItemHQAdditional ? "H" : "N")};");
                    }
                }

                if (rawItems.Count == 0)
                    continue;

                var slotKey = $"{charKey}:{slot}";
                var fp = fpBuilder.ToString();
                if (lastSlotFingerprint.TryGetValue(slotKey, out var prevFp) && prevFp == fp)
                {
                    // 极少数情况 ReturnTime 轻微波动，防止重复记账
                    knownVoyageKeys.Add(voyageKey);
                    continue;
                }

                var subName = sub.NameString?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(subName))
                    subName = $"潜水艇 #{slot + 1}";

                // 同趟内按 (ItemId, IsHq) 合并数量，界面展示更清爽
                var mergedItems = new List<LootItemRecord>();
                foreach (var grp in rawItems.GroupBy(x => (x.ItemId, x.IsHq)))
                {
                    var itemId = grp.Key.ItemId;
                    var isHq = grp.Key.IsHq;
                    var count = grp.Sum(x => x.Count);

                    var itemRow = itemSheet?.GetRowOrDefault(itemId);
                    var itemName = itemRow?.Name.ToString().Trim();
                    if (string.IsNullOrEmpty(itemName))
                        itemName = $"物品 #{itemId}";

                    var npcPrice = itemRow?.PriceLow ?? 0u;
                    var isMarketable = itemRow.HasValue && !itemRow.Value.IsUntradable && itemRow.Value.ItemSearchCategory.RowId > 0;

                    var rec = new LootItemRecord
                    {
                        ItemId = itemId,
                        ItemName = itemName,
                        Count = count,
                        IsHq = isHq,
                        NpcUnitPrice = npcPrice,
                        IsMarketable = isMarketable
                    };

                    // 优先命中本地短时 Universalis 缓存
                    if (isMarketable && TryGetCachedMarketPrice(worldName, itemId, isHq, out var cachedPrice, out var cachedAt))
                    {
                        rec.MarketUnitPrice = cachedPrice;
                        rec.MarketUpdatedAtUnix = cachedAt;
                    }

                    rec.RecalculateEffectivePrice();
                    mergedItems.Add(rec);
                }

                var voyage = new VoyageLootRecord
                {
                    VoyageKey = voyageKey,
                    RecordedAtUnix = nowUnix,
                    ReturnTimeUnix = sub.ReturnTime,
                    CharacterKey = charKey,
                    CharacterName = charName,
                    WorldName = worldName,
                    Slot = slot,
                    SubmarineName = subName,
                    Route = string.Join("-", routePoints),
                    Items = mergedItems
                };
                voyage.RecalculateTotals();

                lock (storeLock)
                {
                    if (knownVoyageKeys.Contains(voyageKey))
                        continue;

                    knownVoyageKeys.Add(voyageKey);
                    lastSlotFingerprint[slotKey] = fp;
                    store.Voyages.Add(voyage);
                    if (store.Voyages.Count > MaxStoredVoyages)
                        store.Voyages.RemoveRange(0, store.Voyages.Count - MaxStoredVoyages);
                    SaveToDiskLocked();
                    Interlocked.Increment(ref dataVersion);
                }

                var summaryItems = string.Join("、", mergedItems.Take(3).Select(i => $"{i.ItemName}{(i.IsHq ? "(HQ)" : "")}×{i.Count}"));
                if (mergedItems.Count > 3)
                    summaryItems += $" 等{mergedItems.Count}种";

                var needMarketLookup = plugin.Config.EnableUniversalisPricing &&
                                       mergedItems.Any(i => i.IsMarketable && i.MarketUpdatedAtUnix == 0);

                var routeTag = string.IsNullOrEmpty(voyage.Route) ? string.Empty : $"（{voyage.Route}）";
                var suffix = needMarketLookup ? "（正在查 Universalis 板子价…）" : string.Empty;
                plugin.ChatGui.Print($"[SubGuard] 收益记录：{subName}{routeTag} → {summaryItems}，折合 {voyage.TotalGil:N0} Gil{suffix}");
                plugin.Log.Information("[SubGuard] 已记录潜水艇产物：{Sub} ({Route}) 总价值 {Total} Gil (NPC={Npc}, MB={Mb})",
                    subName, voyage.Route, voyage.TotalGil, voyage.NpcTotalGil, voyage.MarketTotalGil);

                if (needMarketLookup)
                {
                    _ = EnrichVoyageWithUniversalisAsync(voyage.VoyageKey);
                }
            }
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard] 扫描工房潜水艇产物时出错");
        }
    }

    public async Task RefreshRecentMarketPricesAsync(int recentDays = 30)
    {
        if (Interlocked.CompareExchange(ref isRefreshingPrices, 1, 0) != 0)
            return;

        LastPriceStatus = "正在从 Universalis 查询板子价格...";
        try
        {
            var cutoff = recentDays > 0
                ? DateTimeOffset.UtcNow.AddDays(-recentDays).ToUnixTimeSeconds()
                : 0L;

            Dictionary<string, HashSet<uint>> worldToItems = new(StringComparer.Ordinal);
            lock (storeLock)
            {
                foreach (var v in store.Voyages)
                {
                    if (cutoff > 0 && v.RecordedAtUnix < cutoff)
                        continue;

                    var targetWorld = ResolveTargetWorld(v.WorldName);
                    if (string.IsNullOrWhiteSpace(targetWorld))
                        continue;

                    foreach (var item in v.Items)
                    {
                        if (!item.IsMarketable)
                            continue;
                        if (!worldToItems.TryGetValue(targetWorld, out var set))
                        {
                            set = [];
                            worldToItems[targetWorld] = set;
                        }
                        set.Add(item.ItemId);
                    }
                }
            }

            if (worldToItems.Count == 0)
            {
                LastPriceStatus = "所选范围内均为 NPC 卖店品，无需查询板子价。";
                return;
            }

            var updatedItems = 0;
            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var priceByWorld = new Dictionary<string, Dictionary<uint, UniversalisItemPrice>>(StringComparer.Ordinal);

            foreach (var (world, ids) in worldToItems)
            {
                var prices = await QueryUniversalisAsync(world, ids).ConfigureAwait(false);
                priceByWorld[world] = prices;
                foreach (var (id, p) in prices)
                {
                    priceCache[$"{world}:{id}"] = (p.PriceNq, p.PriceHq, nowUnix);
                }
            }

            lock (storeLock)
            {
                foreach (var v in store.Voyages)
                {
                    if (cutoff > 0 && v.RecordedAtUnix < cutoff)
                        continue;

                    var targetWorld = ResolveTargetWorld(v.WorldName);
                    if (!priceByWorld.TryGetValue(targetWorld, out var prices))
                        continue;

                    var changed = false;
                    foreach (var item in v.Items)
                    {
                        if (!item.IsMarketable)
                            continue;
                        if (prices.TryGetValue(item.ItemId, out var p))
                        {
                            var unit = item.IsHq && p.PriceHq > 0 ? p.PriceHq : p.PriceNq;
                            item.MarketUnitPrice = unit;
                            item.MarketUpdatedAtUnix = nowUnix;
                            item.RecalculateEffectivePrice();
                            updatedItems++;
                            changed = true;
                        }
                    }

                    if (changed)
                        v.RecalculateTotals();
                }

                SaveToDiskLocked();
            }

            LastPriceStatus = $"已刷新 {updatedItems} 条可交易材料的 Universalis 板子价（{DateTime.Now:HH:mm:ss}）。";
            plugin.Log.Information("[SubGuard] {Msg}", LastPriceStatus);
        }
        catch (Exception ex)
        {
            LastPriceStatus = $"刷新板子价失败：{ex.Message}";
            plugin.Log.Warning(ex, "[SubGuard] 刷新 Universalis 板子价失败");
        }
        finally
        {
            Volatile.Write(ref isRefreshingPrices, 0);
        }
    }

    private async Task EnrichVoyageWithUniversalisAsync(string voyageKey)
    {
        try
        {
            string targetWorld;
            HashSet<uint> itemIds;

            lock (storeLock)
            {
                var v = store.Voyages.FirstOrDefault(x => x.VoyageKey == voyageKey);
                if (v == null) return;
                targetWorld = ResolveTargetWorld(v.WorldName);
                itemIds = v.Items.Where(i => i.IsMarketable).Select(i => i.ItemId).ToHashSet();
            }

            if (string.IsNullOrWhiteSpace(targetWorld) || itemIds.Count == 0)
                return;

            var prices = await QueryUniversalisAsync(targetWorld, itemIds).ConfigureAwait(false);
            if (prices.Count == 0)
                return;

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var (id, p) in prices)
                priceCache[$"{targetWorld}:{id}"] = (p.PriceNq, p.PriceHq, nowUnix);

            long newTotal = 0;
            string subName = string.Empty;
            lock (storeLock)
            {
                var v = store.Voyages.FirstOrDefault(x => x.VoyageKey == voyageKey);
                if (v == null) return;

                foreach (var item in v.Items)
                {
                    if (!item.IsMarketable) continue;
                    if (prices.TryGetValue(item.ItemId, out var p))
                    {
                        item.MarketUnitPrice = item.IsHq && p.PriceHq > 0 ? p.PriceHq : p.PriceNq;
                        item.MarketUpdatedAtUnix = nowUnix;
                    }
                }
                v.RecalculateTotals();
                newTotal = v.TotalGil;
                subName = v.SubmarineName;
                SaveToDiskLocked();
            }

            plugin.Log.Information("[SubGuard] 已补全 {Sub} 的 Universalis 板子估值，最新总计：{Total} Gil", subName, newTotal);
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard] 自动查询 Universalis 价格失败（已保留 NPC 保底估值）");
        }
    }

    private string ResolveTargetWorld(string characterWorld)
    {
        if (!string.IsNullOrWhiteSpace(plugin.Config.UniversalisWorldOverride))
            return plugin.Config.UniversalisWorldOverride.Trim();
        if (!string.IsNullOrWhiteSpace(characterWorld))
            return characterWorld.Trim();
        return "莫古力";
    }

    private bool TryGetCachedMarketPrice(string characterWorld, uint itemId, bool isHq, out uint unitPrice, out long updatedAt)
    {
        unitPrice = 0;
        updatedAt = 0;
        var world = ResolveTargetWorld(characterWorld);
        if (!priceCache.TryGetValue($"{world}:{itemId}", out var entry))
            return false;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (now - entry.FetchedAtUnix > 1800) // 30 分钟缓存
            return false;

        unitPrice = isHq && entry.Hq > 0 ? entry.Hq : entry.Nq;
        updatedAt = entry.FetchedAtUnix;
        return true;
    }

    public static async Task<Dictionary<uint, UniversalisItemPrice>> QueryUniversalisAsync(
        string worldOrDc,
        IEnumerable<uint> itemIds,
        CancellationToken ct = default)
    {
        var result = new Dictionary<uint, UniversalisItemPrice>();
        var allIds = itemIds.Where(id => id > 0).Distinct().ToList();
        if (allIds.Count == 0 || string.IsNullOrWhiteSpace(worldOrDc))
            return result;

        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SubGuard", "1.1"));

        var encodedWorld = Uri.EscapeDataString(worldOrDc.Trim());
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        for (var offset = 0; offset < allIds.Count; offset += 80)
        {
            var batch = allIds.Skip(offset).Take(80).ToList();
            var idCsv = string.Join(",", batch);
            var url = batch.Count == 1
                ? $"https://universalis.app/api/v2/{encodedWorld}/{idCsv}?fields=itemID,minPriceNQ,minPriceHQ,averagePriceNQ,averagePriceHQ,currentAveragePriceNQ,currentAveragePriceHQ,lastUploadTime"
                : $"https://universalis.app/api/v2/{encodedWorld}/{idCsv}?fields=items.itemID,items.minPriceNQ,items.minPriceHQ,items.averagePriceNQ,items.averagePriceHQ,items.currentAveragePriceNQ,items.currentAveragePriceHQ,items.lastUploadTime";

            using var resp = await client.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                continue;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            if (root.TryGetProperty("items", out var itemsObj) && itemsObj.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in itemsObj.EnumerateObject())
                {
                    if (TryParseUniversalisItem(prop.Value, nowUnix, out var parsed))
                        result[parsed.ItemId] = parsed;
                }
            }
            else if (TryParseUniversalisItem(root, nowUnix, out var single))
            {
                result[single.ItemId] = single;
            }
        }

        return result;
    }

    private static bool TryParseUniversalisItem(JsonElement el, long nowUnix, out UniversalisItemPrice price)
    {
        price = new UniversalisItemPrice(0, 0, 0, nowUnix);
        if (el.ValueKind != JsonValueKind.Object)
            return false;
        if (!el.TryGetProperty("itemID", out var idEl) || !idEl.TryGetUInt32(out var itemId) || itemId == 0)
            return false;

        var minNq = ReadUint(el, "minPriceNQ");
        var avgNq = ReadUint(el, "averagePriceNQ");
        var curAvgNq = ReadUint(el, "currentAveragePriceNQ");

        var minHq = ReadUint(el, "minPriceHQ");
        var avgHq = ReadUint(el, "averagePriceHQ");
        var curAvgHq = ReadUint(el, "currentAveragePriceHQ");

        var bestNq = minNq > 0 ? minNq : (avgNq > 0 ? avgNq : curAvgNq);
        var bestHq = minHq > 0 ? minHq : (avgHq > 0 ? avgHq : curAvgHq);

        price = new UniversalisItemPrice(itemId, bestNq, bestHq, nowUnix);
        return true;
    }

    private static uint ReadUint(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var el))
            return 0;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetUInt32(out var u)) return u;
            if (el.TryGetDouble(out var d) && d > 0) return (uint)Math.Round(d);
        }
        return 0;
    }

    private static LootHistoryStore LoadFromDisk(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                var json = sr.ReadToEnd();
                var data = JsonSerializer.Deserialize<LootHistoryStore>(json, JsonOptions);
                if (data != null)
                {
                    data.Voyages ??= [];
                    return data;
                }
            }
        }
        catch
        {
        }
        return new LootHistoryStore();
    }

    private void SaveToDiskLocked()
    {
        Interlocked.Increment(ref dataVersion);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        store.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var tmp = filePath + $".{Environment.ProcessId}.tmp";
        var json = JsonSerializer.Serialize(store, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                File.Move(tmp, filePath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(60);
            }
        }
    }
}
