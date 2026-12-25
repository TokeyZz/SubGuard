using System.Text.Json;
using System.Text.Json.Serialization;
using Dalamud.Configuration;

namespace SubGuard;

[Serializable]
public sealed class SubGuardConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>有潜水艇归航时，在游戏内显示常驻弹窗（不点按钮不自动关闭）</summary>
    public bool EnableInGamePopup { get; set; } = true;

    /// <summary>战斗或副本期间暂时隐藏弹窗，脱战出本后立即恢复显示</summary>
    public bool HidePopupInCombatOrDuty { get; set; } = true;

    /// <summary>点击“延后提醒”后的延迟分钟数</summary>
    public int SnoozeMinutes { get; set; } = 30;

    /// <summary>归航弹窗出现后若长时间未点击任何按钮，自动触发回工房收艇</summary>
    public bool AutoCollectOnAlertTimeout { get; set; } = true;

    /// <summary>弹窗无人操作多少分钟后自动回去收艇（默认 30 分钟）</summary>
    public int AlertAutoCollectMinutes { get; set; } = 30;

    /// <summary>检测到 AutoRetainer 时，回工房后自动启动 /ays m e，收完自动 /ays m d</summary>
    public bool UseAutoRetainer { get; set; } = true;

    /// <summary>在工房自动补购青磷水遇到「是/否」确认框时自动点「是」（修补国服买油确认框卡住）</summary>
    public bool AutoConfirmFuelPurchase { get; set; } = true;

    /// <summary>到达部队工房后额外执行的命令（可选，例如 SND 宏 /snd run xxx）</summary>
    public string ExtraArriveCommand { get; set; } = string.Empty;

    /// <summary>检测到冷启动标记文件 (coldstart.flag) 时自动执行收艇</summary>
    public bool ColdStartAutoRun { get; set; } = true;

    /// <summary>冷启动收艇完成后自动关闭游戏（仅在检测到 coldstart.flag 时生效，不影响平时游玩）</summary>
    public bool ColdStartShutdownAfterCollect { get; set; } = true;

    /// <summary>冷启动收艇完成后等待多少秒再退出游戏</summary>
    public int ColdStartShutdownDelaySeconds { get; set; } = 15;

    /// <summary>自动记录每次收艇产物并折算等价金币（写入 loot_history.json）</summary>
    public bool EnableLootTracking { get; set; } = true;

    /// <summary>对非 NPC 卖店材料自动查询 Universalis 板子价</summary>
    public bool EnableUniversalisPricing { get; set; } = true;

    /// <summary>Universalis 查价服务器/大区覆盖（留空则自动使用角色所在服务器，如 龙巢神殿；也可填 莫古力 等大区名）</summary>
    public string UniversalisWorldOverride { get; set; } = string.Empty;

    // ===== 模块 A：房屋过期监控与提醒（独立模块，不依赖自动保房） =====

    /// <summary>启用房屋保房状态监控（自动识别名下房屋、进屋打卡 45 天倒计时、捕获官方 30 天拆房预警）</summary>
    public bool EnableHousingMonitor { get; set; } = true;

    /// <summary>房屋剩余天数低于阈值或出现官方拆房预警时，在游戏内弹出提醒窗</summary>
    public bool EnableHousingInGameReminder { get; set; } = true;

    /// <summary>距离 45 天拆房还剩多少天时开始提醒（默认 20 天，对应满 25 天未进屋，早于官方 30 天短信）</summary>
    public int HousingWarnDays { get; set; } = 20;

    // ===== 模块 B：个人房自动顺路保房（独立可选模块，随时可单独关闭） =====

    /// <summary>启用个人房自动顺路保房（实验性模块，可随时独立关闭而不影响房屋监控与提醒）</summary>
    public bool EnablePersonalHouseAutoVisit { get; set; } = true;

    /// <summary>距离上次进入个人房满多少天时触发自动顺路保房（默认 25 天，即剩余 ≤ 20 天，早于 30 天官方短信）</summary>
    public int PersonalHouseAutoVisitAfterDays { get; set; } = 25;

    /// <summary>冷启动收艇全部完成后，若个人房需要保房则顺路进门后再退出游戏</summary>
    public bool PersonalHouseAutoVisitOnColdStart { get; set; } = true;

    /// <summary>平时手动/弹窗自动收完艇后也顺路进个人房保房（默认关闭，避免打断手玩）</summary>
    public bool PersonalHouseAutoVisitOnManualCollect { get; set; } = false;
}

public sealed class SubmarineRecord
{
    public int Slot { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Rank { get; set; }
    public uint RegisterTime { get; set; }
    public uint ReturnTime { get; set; }
    /// <summary>最近一次被判定为“他人/外部收取”时对应的原归航时间戳（0 表示最近一次为本机正常收取）</summary>
    public uint ExternalCollectedReturnTime { get; set; }
    /// <summary>检测到该艇被他人/外部收取的时间戳（Unix 秒）</summary>
    public long ExternalCollectedDetectedAtUnix { get; set; }
}

public sealed class CharacterSubState
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public long UpdatedAtUnix { get; set; }
    public List<SubmarineRecord> Submarines { get; set; } = [];
}

public sealed class SubStateStore
{
    public long UpdatedAtUnix { get; set; }
    public Dictionary<string, CharacterSubState> Characters { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ReadySubInfo
{
    public required string CharacterKey { get; init; }
    public required string CharacterName { get; init; }
    public required string WorldName { get; init; }
    public required int Slot { get; init; }
    public required string SubmarineName { get; init; }
    public required uint ReturnTime { get; init; }
    public required bool IsCurrentCharacter { get; init; }
}

public static class SubStatePersistence
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static SubStateStore Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var data = JsonSerializer.Deserialize<SubStateStore>(json, JsonOptions);
                if (data != null)
                {
                    data.Characters ??= new Dictionary<string, CharacterSubState>(StringComparer.Ordinal);
                    return data;
                }
            }
        }
        catch
        {
            // Ignore corrupted file and recreate on next save
        }

        return new SubStateStore();
    }

    public static void SaveAtomic(string path, SubStateStore store)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        store.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(store, JsonOptions);
        File.WriteAllText(tmp, json, new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
