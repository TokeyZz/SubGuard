using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SubGuardManager;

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
    public string PriceSource { get; set; } = "NPC";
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

public sealed record SubEarningsSummary(
    string SubmarineName,
    string CharacterDisplay,
    int VoyageCount,
    int ExternalCount,
    long TotalGil,
    long AvgPerVoyageGil);

public sealed record ItemEarningsSummary(
    uint ItemId,
    string ItemName,
    bool IsHq,
    int TotalCount,
    uint UnitPrice,
    string PriceSource,
    long TotalGil);

public sealed class LootDashboardReport
{
    public int VoyageCount { get; init; }
    public int ExternalVoyageCount { get; init; }
    public long TotalGil { get; init; }
    public long NpcTotalGil { get; init; }
    public long MarketTotalGil { get; init; }
    public long AvgPerVoyageGil => VoyageCount > 0 ? TotalGil / VoyageCount : 0;
    public long AvgPerDayGil { get; init; }
    public long TodayGil { get; init; }
    public int TodayVoyages { get; init; }
    public int TodayExternalVoyages { get; init; }
    public int UnpricedMarketItems { get; init; }
    public List<SubEarningsSummary> BySubmarine { get; init; } = [];
    public List<ItemEarningsSummary> TopItems { get; init; } = [];
    public List<VoyageLootRecord> FilteredVoyages { get; init; } = [];
}

public static class LootService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static (bool Exists, DateTime WriteUtc, long Length) cachedStamp;
    private static LootHistoryStore cachedStore = new();

    public static LootHistoryStore Load(bool forceReload = false)
    {
        try
        {
            var path = AppPaths.LootHistoryPath;
            var fi = new FileInfo(path);
            var stamp = fi.Exists ? (true, fi.LastWriteTimeUtc, fi.Length) : (false, DateTime.MinValue, 0L);

            if (!forceReload && stamp == cachedStamp)
                return cachedStore;

            if (!fi.Exists)
            {
                cachedStamp = stamp;
                cachedStore = new LootHistoryStore();
                return cachedStore;
            }

            var json = SubDataReader.ReadAllTextShared(path);
            var parsed = JsonSerializer.Deserialize<LootHistoryStore>(json, JsonOptions);
            if (parsed != null)
            {
                parsed.Voyages ??= [];
                cachedStore = parsed;
            }
            else
            {
                cachedStore = new LootHistoryStore();
            }
            // 仅在真正读取并反序列化成功后才推进文件戳，避免撞锁跳过新数据
            cachedStamp = stamp;
        }
        catch
        {
            // Keep previous cache & stamp on transient read lock
        }

        return cachedStore;
    }

    public static void SaveAtomic(LootHistoryStore store)
    {
        Directory.CreateDirectory(AppPaths.SubGuardConfigDir);
        store.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var tmp = AppPaths.LootHistoryPath + $".{Environment.ProcessId}.tmp";
        var json = JsonSerializer.Serialize(store, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));

        Exception? lastEx = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                File.Move(tmp, AppPaths.LootHistoryPath, overwrite: true);
                lastEx = null;
                break;
            }
            catch (IOException ex)
            {
                lastEx = ex;
                Thread.Sleep(80);
            }
        }

        if (lastEx != null)
        {
            try { File.Delete(tmp); } catch { }
            throw lastEx;
        }

        var fi = new FileInfo(AppPaths.LootHistoryPath);
        cachedStamp = fi.Exists ? (true, fi.LastWriteTimeUtc, fi.Length) : (false, DateTime.MinValue, 0L);
        cachedStore = store;
    }

    public static void ClearHistory()
    {
        SaveAtomic(new LootHistoryStore());
    }

    public static LootDashboardReport BuildReport(int? lastDays, bool forceReload = false)
    {
        var store = Load(forceReload);
        var now = DateTimeOffset.Now;
        var todayStartUnix = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset).ToUnixTimeSeconds();

        long todayGil = 0;
        var todayVoyages = 0;
        var todayExternalVoyages = 0;
        foreach (var v in store.Voyages)
        {
            if (v.RecordedAtUnix >= todayStartUnix)
            {
                if (v.CollectedExternally)
                {
                    todayExternalVoyages++;
                }
                else
                {
                    todayGil += v.TotalGil;
                    todayVoyages++;
                }
            }
        }

        long cutoffUnix = 0;
        if (lastDays.HasValue)
        {
            cutoffUnix = lastDays.Value == 0
                ? todayStartUnix
                : now.AddDays(-lastDays.Value).ToUnixTimeSeconds();
        }

        var filtered = (cutoffUnix > 0
            ? store.Voyages.Where(v => v.RecordedAtUnix >= cutoffUnix)
            : store.Voyages)
            .OrderByDescending(v => v.RecordedAtUnix)
            .ToList();

        var localFiltered = filtered.Where(v => !v.CollectedExternally).ToList();
        var externalCount = filtered.Count - localFiltered.Count;

        long total = 0;
        long npc = 0;
        long mb = 0;
        var unpricedMb = 0;

        foreach (var v in localFiltered)
        {
            total += v.TotalGil;
            npc += v.NpcTotalGil;
            mb += v.MarketTotalGil;
            foreach (var i in v.Items)
            {
                if (i.IsMarketable && i.MarketUpdatedAtUnix == 0)
                    unpricedMb++;
            }
        }

        long avgPerDay = 0;
        if (localFiltered.Count > 0)
        {
            double days;
            if (lastDays.HasValue && lastDays.Value > 0)
            {
                days = lastDays.Value;
            }
            else if (lastDays == 0)
            {
                days = 1.0;
            }
            else
            {
                var earliest = localFiltered.Min(v => v.RecordedAtUnix);
                var spanDays = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - earliest) / 86400.0;
                days = Math.Max(1.0, spanDays);
            }
            avgPerDay = (long)Math.Round(total / days);
        }

        var bySub = filtered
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
                return new SubEarningsSummary(first.SubmarineName, charDisp, cnt, subExt, subTotal, cnt > 0 ? subTotal / cnt : 0);
            })
            .OrderByDescending(x => x.TotalGil)
            .ThenByDescending(x => x.ExternalCount)
            .ToList();

        var topItems = localFiltered
            .SelectMany(v => v.Items)
            .GroupBy(i => (i.ItemId, i.IsHq))
            .Select(g =>
            {
                var latest = g.First();
                var totalCnt = g.Sum(x => x.Count);
                var totalVal = g.Sum(x => x.TotalGil);
                return new ItemEarningsSummary(
                    latest.ItemId,
                    latest.ItemName,
                    latest.IsHq,
                    totalCnt,
                    latest.EffectiveUnitPrice,
                    latest.PriceSource,
                    totalVal);
            })
            .OrderByDescending(x => x.TotalGil)
            .Take(15)
            .ToList();

        return new LootDashboardReport
        {
            VoyageCount = localFiltered.Count,
            ExternalVoyageCount = externalCount,
            TotalGil = total,
            NpcTotalGil = npc,
            MarketTotalGil = mb,
            AvgPerDayGil = avgPerDay,
            TodayGil = todayGil,
            TodayVoyages = todayVoyages,
            TodayExternalVoyages = todayExternalVoyages,
            UnpricedMarketItems = unpricedMb,
            BySubmarine = bySub,
            TopItems = topItems,
            FilteredVoyages = filtered
        };
    }

    public static async Task<(bool Success, int UpdatedItems, string Message)> RefreshMarketPricesAsync(
        string? worldOverride,
        int recentDays = 30,
        CancellationToken ct = default)
    {
        var store = Load(forceReload: true);
        if (store.Voyages.Count == 0)
            return (true, 0, "暂无产物记录可刷新。");

        var cutoff = recentDays > 0
            ? DateTimeOffset.UtcNow.AddDays(-recentDays).ToUnixTimeSeconds()
            : 0L;

        var worldToItems = new Dictionary<string, HashSet<uint>>(StringComparer.Ordinal);
        foreach (var v in store.Voyages)
        {
            if (cutoff > 0 && v.RecordedAtUnix < cutoff)
                continue;

            var targetWorld = !string.IsNullOrWhiteSpace(worldOverride)
                ? worldOverride.Trim()
                : (!string.IsNullOrWhiteSpace(v.WorldName) ? v.WorldName.Trim() : "莫古力");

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

        if (worldToItems.Count == 0)
            return (true, 0, "当前记录均为 NPC 卖店品（如沉船首饰），无需查询板子价。");

        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SubGuardManager", UpdateService.CurrentVersion.ToString()));

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var priceByWorld = new Dictionary<string, Dictionary<uint, (uint Nq, uint Hq)>>(StringComparer.Ordinal);

        foreach (var (world, ids) in worldToItems)
        {
            var worldPrices = new Dictionary<uint, (uint Nq, uint Hq)>();
            var idList = ids.ToList();
            var encodedWorld = Uri.EscapeDataString(world);

            for (var offset = 0; offset < idList.Count; offset += 80)
            {
                var batch = idList.Skip(offset).Take(80).ToList();
                var csv = string.Join(",", batch);
                var url = batch.Count == 1
                    ? $"https://universalis.app/api/v2/{encodedWorld}/{csv}?fields=itemID,minPriceNQ,minPriceHQ,averagePriceNQ,averagePriceHQ,currentAveragePriceNQ,currentAveragePriceHQ"
                    : $"https://universalis.app/api/v2/{encodedWorld}/{csv}?fields=items.itemID,items.minPriceNQ,items.minPriceHQ,items.averagePriceNQ,items.averagePriceHQ,items.currentAveragePriceNQ,items.currentAveragePriceHQ";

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
                        if (TryParseItem(prop.Value, out var id, out var nq, out var hq))
                            worldPrices[id] = (nq, hq);
                    }
                }
                else if (TryParseItem(root, out var singleId, out var singleNq, out var singleHq))
                {
                    worldPrices[singleId] = (singleNq, singleHq);
                }
            }

            priceByWorld[world] = worldPrices;
        }

        // 写回前重新加载磁盘最新记录再合并价格，防止网络请求期间游戏内新写入的航次被覆盖丢失
        var latestStore = Load(forceReload: true);
        var updatedCount = 0;
        foreach (var v in latestStore.Voyages)
        {
            if (cutoff > 0 && v.RecordedAtUnix < cutoff)
                continue;

            var targetWorld = !string.IsNullOrWhiteSpace(worldOverride)
                ? worldOverride.Trim()
                : (!string.IsNullOrWhiteSpace(v.WorldName) ? v.WorldName.Trim() : "莫古力");

            if (!priceByWorld.TryGetValue(targetWorld, out var worldPrices))
                continue;

            var changed = false;
            foreach (var item in v.Items)
            {
                if (!item.IsMarketable) continue;
                if (worldPrices.TryGetValue(item.ItemId, out var p))
                {
                    item.MarketUnitPrice = item.IsHq && p.Hq > 0 ? p.Hq : p.Nq;
                    item.MarketUpdatedAtUnix = nowUnix;
                    item.RecalculateEffectivePrice();
                    updatedCount++;
                    changed = true;
                }
            }

            if (changed)
                v.RecalculateTotals();
        }

        SaveAtomic(latestStore);
        return (true, updatedCount, $"✓ 已更新 {updatedCount} 条可交易材料的 Universalis 板子价（{DateTime.Now:HH:mm:ss}）");
    }

    private static bool TryParseItem(JsonElement el, out uint itemId, out uint nq, out uint hq)
    {
        itemId = 0;
        nq = 0;
        hq = 0;
        if (el.ValueKind != JsonValueKind.Object) return false;
        if (!el.TryGetProperty("itemID", out var idEl) || !idEl.TryGetUInt32(out itemId) || itemId == 0) return false;

        var minNq = ReadUint(el, "minPriceNQ");
        var avgNq = ReadUint(el, "averagePriceNQ");
        var curNq = ReadUint(el, "currentAveragePriceNQ");
        var minHq = ReadUint(el, "minPriceHQ");
        var avgHq = ReadUint(el, "averagePriceHQ");
        var curHq = ReadUint(el, "currentAveragePriceHQ");

        nq = minNq > 0 ? minNq : (avgNq > 0 ? avgNq : curNq);
        hq = minHq > 0 ? minHq : (avgHq > 0 ? avgHq : curHq);
        return true;
    }

    private static uint ReadUint(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var el)) return 0;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetUInt32(out var u)) return u;
            if (el.TryGetDouble(out var d) && d > 0) return (uint)Math.Round(d);
        }
        return 0;
    }

    public static string FormatGil(long gil) => $"{gil:N0} Gil";

    public static string FormatWanHint(long gil)
    {
        if (gil >= 100_000_000) return $"约 {gil / 100_000_000.0:F2} 亿";
        if (gil >= 10_000) return $"约 {gil / 10_000.0:F1} 万";
        return $"{gil:N0} Gil";
    }
}
