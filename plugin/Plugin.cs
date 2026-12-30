using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SubGuard;

public enum AutoCollectStage
{
    Idle,
    TravelingToWorkshop,
    WaitingForAutoRetainerStart,
    RunningAutoRetainer,
    WaitingManualCollect,
    ColdStartWaitingLogin
}

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandMain = "/subguard";
    private const string CommandShort = "/sg";

    internal readonly IDalamudPluginInterface PluginInterface;
    internal readonly ICommandManager CommandManager;
    internal readonly IFramework Framework;
    internal readonly IClientState ClientState;
    internal readonly IPlayerState PlayerState;
    internal readonly ICondition Condition;
    internal readonly IGameGui GameGui;
    internal readonly IChatGui ChatGui;
    internal readonly IDataManager DataManager;
    internal readonly IObjectTable ObjectTable;
    internal readonly IPluginLog Log;

    internal readonly SubGuardConfig Config;
    internal readonly string ConfigDir;
    internal readonly string StateFilePath;
    internal readonly string LootHistoryFilePath;
    internal readonly string HousingStateFilePath;
    internal readonly string ColdStartFlagPath;
    internal readonly string AutoRetainerConfigPath;

    internal SubStateStore StateStore;
    internal readonly LootTracker Loot;
    internal readonly HousingMonitor Housing;
    internal readonly HousingAutoVisit HousingAutoVisit;
    internal readonly UiWindows Ui;
    internal HealthCheckReport? LastHealthReport { get; private set; }
    private DateTime lastHealthCheckUtc = DateTime.MinValue;
    private int isHealthChecking;

    // 帧热路径缓存：避免每帧重复 LINQ 扫插件列表、重建归航集合与重复读盘
    private readonly Dictionary<string, (bool Loaded, long CheckedTickMs)> pluginLoadedCache = new(StringComparer.OrdinalIgnoreCase);
    private List<ReadySubInfo> cachedReadySubs = [];
    private long cachedReadySubsSecond = -1;
    private long stateRevision = 1;
    private long cachedReadySubsRevision = -1;
    private List<ReadySubInfo> cachedAlertReadySubs = [];
    private long cachedAlertReadySubsSecond = -1;
    private long cachedAlertReadySubsRevision = -1;
    private (bool Exists, DateTime WriteUtc, long Length) lastArConfigStamp;

    private readonly ICallGateSubscriber<bool>? lifestreamIsBusy;
    private readonly ICallGateSubscriber<string, string, int>? lifestreamChangeCharacter;
    private readonly ICallGateSubscriber<bool>? autoRetainerIsBusy;
    private readonly ICallGateSubscriber<bool>? autoRetainerGetMultiMode;
    private readonly ICallGateSubscriber<object>? autoRetainerEnableMultiMode;
    private readonly ICallGateSubscriber<bool>? autoRetainerCanAutoLogin;
    private readonly ICallGateSubscriber<string, bool>? autoRetainerRelog;
    private readonly ICallGateSubscriber<bool>? vnavNavIsReady;

    // Alert state ("不点不取消" + 超时自动收艇)
    internal bool IsTestAlertActive { get; set; }
    private long snoozeUntilUnix;
    private string dismissedSignature = string.Empty;
    private string lastSeenReadySignature = string.Empty;
    private long alertCountdownStartUnix;
    private string alertCountdownSignature = string.Empty;

    // Auto-collect state machine
    internal AutoCollectStage Stage { get; private set; } = AutoCollectStage.Idle;
    internal string StageMessage { get; private set; } = "空闲";
    private bool currentRunIsColdStart;
    private DateTime stageStartedUtc = DateTime.MinValue;
    private DateTime arStartedUtc = DateTime.MinValue;
    private DateTime? idleSinceUtc;
    private DateTime? coldStartArIdleSinceUtc;
    private DateTime? coldStartTitleIdleSinceUtc;
    private DateTime? pendingTitleScreenExitUtc;
    private DateTime lastMultiModeRecoverUtc = DateTime.MinValue;
    private int multiModeRecoverAttempts;
    private DateTime lastTitleLoginRecoverUtc = DateTime.MinValue;
    private int titleLoginRecoverAttempts;
    private DateTime lastWorkshopFallbackUtc = DateTime.MinValue;
    private int coldStartWorkshopFallbackCount;
    private DateTime? travelIdleSinceUtc;
    private DateTime lastTravelRetryUtc = DateTime.MinValue;
    private int travelWorkshopRetryCount;
    private HashSet<string> expectedSubKeys = new(StringComparer.Ordinal);

    // Polling timers
    private DateTime lastWorkshopScanUtc = DateTime.MinValue;
    private DateTime lastLootScanUtc = DateTime.MinValue;
    private DateTime lastArSyncUtc = DateTime.MinValue;
    private DateTime lastColdStartCheckUtc = DateTime.MinValue;
    private DateTime lastFuelConfirmUtc = DateTime.MinValue;
    private bool coldStartHandledThisSession;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        ICondition condition,
        IGameGui gameGui,
        IChatGui chatGui,
        IDataManager dataManager,
        IObjectTable objectTable,
        IPluginLog log)
    {
        PluginInterface = pluginInterface;
        CommandManager = commandManager;
        Framework = framework;
        ClientState = clientState;
        PlayerState = playerState;
        Condition = condition;
        GameGui = gameGui;
        ChatGui = chatGui;
        DataManager = dataManager;
        ObjectTable = objectTable;
        Log = log;

        Config = PluginInterface.GetPluginConfig() as SubGuardConfig ?? new SubGuardConfig();

        ConfigDir = PluginInterface.GetPluginConfigDirectory();
        Directory.CreateDirectory(ConfigDir);
        StateFilePath = Path.Combine(ConfigDir, "state.json");
        LootHistoryFilePath = Path.Combine(ConfigDir, "loot_history.json");
        HousingStateFilePath = Path.Combine(ConfigDir, "housing_state.json");
        ColdStartFlagPath = Path.Combine(ConfigDir, "coldstart.flag");

        var pluginConfigsRoot = Directory.GetParent(ConfigDir)?.FullName ?? ConfigDir;
        AutoRetainerConfigPath = Path.Combine(pluginConfigsRoot, "AutoRetainer", "DefaultConfig.json");

        StateStore = SubStatePersistence.Load(StateFilePath);
        Loot = new LootTracker(this, LootHistoryFilePath);
        Housing = new HousingMonitor(this, HousingStateFilePath);
        HousingAutoVisit = new HousingAutoVisit(this);

        try { lifestreamIsBusy = PluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy"); }
        catch { lifestreamIsBusy = null; }

        try { lifestreamChangeCharacter = PluginInterface.GetIpcSubscriber<string, string, int>("Lifestream.ChangeCharacter"); }
        catch { lifestreamChangeCharacter = null; }

        try { autoRetainerIsBusy = PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.PluginState.IsBusy"); }
        catch { autoRetainerIsBusy = null; }

        try { autoRetainerGetMultiMode = PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.PluginState.GetMultiModeStatus"); }
        catch { autoRetainerGetMultiMode = null; }

        try { autoRetainerEnableMultiMode = PluginInterface.GetIpcSubscriber<object>("AutoRetainer.PluginState.EnableMultiMode"); }
        catch { autoRetainerEnableMultiMode = null; }

        try { autoRetainerCanAutoLogin = PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.PluginState.CanAutoLogin"); }
        catch { autoRetainerCanAutoLogin = null; }

        try { autoRetainerRelog = PluginInterface.GetIpcSubscriber<string, bool>("AutoRetainer.PluginState.Relog"); }
        catch { autoRetainerRelog = null; }

        try { vnavNavIsReady = PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady"); }
        catch { vnavNavIsReady = null; }

        Ui = new UiWindows(this);

        CommandManager.AddHandler(CommandMain, new CommandInfo(OnCommand)
        {
            HelpMessage = "打开 SubGuard 主面板。子命令：collect（一键收艇）、calibrate（一键校准全部房屋）、house（个人房保房）、stop（急停）、test（测试归航弹窗）"
        });
        CommandManager.AddHandler(CommandShort, new CommandInfo(OnCommand)
        {
            HelpMessage = "同 /subguard"
        });

        PluginInterface.UiBuilder.Draw += Ui.Draw;
        PluginInterface.UiBuilder.OpenMainUi += OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += OnOpenMainUi;
        Framework.Update += OnFrameworkUpdate;

        SyncFromAutoRetainerConfig();
        Log.Information("[SubGuard] 已加载。状态文件：{Path}", StateFilePath);
    }

    public void Dispose()
    {
        Framework.Update -= OnFrameworkUpdate;
        Housing.Dispose();
        PluginInterface.UiBuilder.Draw -= Ui.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= OnOpenMainUi;
        CommandManager.RemoveHandler(CommandMain);
        CommandManager.RemoveHandler(CommandShort);
    }

    internal HealthCheckReport GetHealthReport(bool forceRefresh = false)
    {
        var nowUtc = DateTime.UtcNow;
        if (LastHealthReport == null)
        {
            // 首次同步生成轻量报告后立即转后台刷新，避免主界面首次渲染空指针
            LastHealthReport = ConfigHealthChecker.Inspect(this);
            lastHealthCheckUtc = nowUtc;
            return LastHealthReport;
        }

        if ((forceRefresh || (nowUtc - lastHealthCheckUtc).TotalSeconds >= 15.0)
            && Interlocked.CompareExchange(ref isHealthChecking, 1, 0) == 0)
        {
            lastHealthCheckUtc = nowUtc;
            var hasLs = IsPluginLoaded("Lifestream");
            var hasNav = IsPluginLoaded("vnavmesh");
            var hasAr = IsPluginLoaded("AutoRetainer");
            var currentCid = PlayerState.IsLoaded ? PlayerState.ContentId : 0UL;
            var configDir = ConfigDir;
            var arPath = AutoRetainerConfigPath;

            _ = Task.Run(() =>
            {
                try
                {
                    LastHealthReport = ConfigHealthChecker.InspectOffThread(configDir, arPath, currentCid, hasLs, hasNav, hasAr);
                }
                catch { }
                finally
                {
                    Volatile.Write(ref isHealthChecking, 0);
                }
            });
        }

        return LastHealthReport;
    }

    internal void SaveConfig()
    {
        PluginInterface.SavePluginConfig(Config);
    }

    private void OnOpenMainUi()
    {
        Ui.MainWindowVisible = true;
    }

    private void OnCommand(string command, string args)
    {
        var arg = args.Trim().ToLowerInvariant();
        switch (arg)
        {
            case "collect":
            case "go":
                StartAutoCollect(isColdStart: false);
                break;
            case "stop":
            case "cancel":
                EmergencyStop("手动执行急停");
                break;
            case "test":
                IsTestAlertActive = true;
                break;
            case "house":
            case "visit":
                HousingAutoVisit.StartAutoVisit(isManualTest: true);
                break;
            case "calibrate":
            case "cal":
                HousingAutoVisit.StartCalibrateAllHouses();
                break;
            default:
                Ui.MainWindowVisible = !Ui.MainWindowVisible;
                break;
        }
    }

    internal bool IsPluginLoaded(string internalName)
    {
        var nowMs = Environment.TickCount64;
        if (pluginLoadedCache.TryGetValue(internalName, out var entry) && nowMs - entry.CheckedTickMs < 3000)
            return entry.Loaded;

        var loaded = false;
        try
        {
            foreach (var p in PluginInterface.InstalledPlugins)
            {
                if (p.InternalName.Equals(internalName, StringComparison.OrdinalIgnoreCase))
                {
                    loaded = p.IsLoaded;
                    break;
                }
            }
        }
        catch
        {
            loaded = false;
        }

        pluginLoadedCache[internalName] = (loaded, nowMs);
        return loaded;
    }

    internal bool IsLifestreamBusy()
    {
        if (lifestreamIsBusy == null) return false;
        try { return lifestreamIsBusy.InvokeFunc(); }
        catch { return false; }
    }

    internal bool IsAutoRetainerBusy()
    {
        if (autoRetainerIsBusy == null) return false;
        try { return autoRetainerIsBusy.InvokeFunc(); }
        catch { return false; }
    }

    internal bool IsLifestreamReady()
    {
        if (!IsPluginLoaded("Lifestream"))
            return false;

        if (!CommandManager.Commands.ContainsKey("/li"))
            return false;

        if (lifestreamIsBusy == null)
            return true;

        try
        {
            _ = lifestreamIsBusy.InvokeFunc();
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal bool IsVnavmeshReady()
    {
        // 若未安装 vnavmesh 则不阻塞；若已安装则必须确认其 IPC 可调用且导航网格就绪（避开热更新卸载或重建窗口）
        if (!IsPluginLoaded("vnavmesh"))
            return true;

        if (vnavNavIsReady == null)
            return true;

        try
        {
            return vnavNavIsReady.InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    internal bool IsAutoRetainerReadyForColdStart()
    {
        if (!IsPluginLoaded("AutoRetainer") || !IsLifestreamReady())
            return false;

        if (!CommandManager.Commands.ContainsKey("/ays"))
            return false;

        if (autoRetainerGetMultiMode == null)
            return false;

        try
        {
            // 真正调通一次 IPC，确保 AutoRetainer 与 Lifestream 均已完成初始化（避免热更新卸载/重装窗口竞态）
            _ = autoRetainerGetMultiMode.InvokeFunc();
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal bool GetAutoRetainerMultiModeEnabled()
    {
        if (autoRetainerGetMultiMode == null) return false;
        try { return autoRetainerGetMultiMode.InvokeFunc(); }
        catch { return false; }
    }

    internal unsafe bool IsInWorkshop()
    {
        try
        {
            var hm = HousingManager.Instance();
            return hm != null && hm->WorkshopTerritory != null;
        }
        catch
        {
            return false;
        }
    }

    internal bool IsCombatOrDuty()
    {
        return Condition[ConditionFlag.InCombat]
            || Condition[ConditionFlag.BoundByDuty]
            || Condition[ConditionFlag.BoundByDuty56]
            || Condition[ConditionFlag.BoundByDuty95]
            || Condition[ConditionFlag.WatchingCutscene]
            || Condition[ConditionFlag.WatchingCutscene78];
    }

    internal List<ReadySubInfo> GetReadySubmarines(bool forceRecompute = false)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rev = Volatile.Read(ref stateRevision);
        if (!forceRecompute && cachedReadySubsSecond == now && cachedReadySubsRevision == rev)
            return cachedReadySubs;

        var currentCid = PlayerState.IsLoaded ? PlayerState.ContentId.ToString() : string.Empty;
        var list = new List<ReadySubInfo>(4);

        foreach (var (charKey, ch) in StateStore.Characters)
        {
            foreach (var sub in ch.Submarines)
            {
                if (sub.ReturnTime > 0 && sub.ReturnTime <= now)
                {
                    list.Add(new ReadySubInfo
                    {
                        CharacterKey = charKey,
                        CharacterName = string.IsNullOrWhiteSpace(ch.Name) ? charKey : ch.Name,
                        WorldName = ch.WorldName,
                        Slot = sub.Slot,
                        SubmarineName = string.IsNullOrWhiteSpace(sub.Name) ? $"潜水艇 #{sub.Slot + 1}" : sub.Name,
                        ReturnTime = sub.ReturnTime,
                        IsCurrentCharacter = !string.IsNullOrEmpty(currentCid) && charKey == currentCid
                    });
                }
            }
        }

        if (list.Count > 1)
        {
            list.Sort((a, b) =>
            {
                var c = b.IsCurrentCharacter.CompareTo(a.IsCurrentCharacter);
                return c != 0 ? c : a.ReturnTime.CompareTo(b.ReturnTime);
            });
        }

        cachedReadySubs = list;
        cachedReadySubsSecond = now;
        cachedReadySubsRevision = rev;
        return list;
    }

    /// <summary>
    /// 仅返回「该角色当前所有已出航潜水艇均已全部返航」的艇列表，用于弹窗提醒与超时自动收艇倒计时。
    /// 若同一角色仍有任意 1 艘艇在航行中（ReturnTime > now），则暂不提示，等待该角色全部返航后一并提醒。
    /// </summary>
    internal List<ReadySubInfo> GetAlertReadySubmarines(bool forceRecompute = false)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rev = Volatile.Read(ref stateRevision);
        if (!forceRecompute && cachedAlertReadySubsSecond == now && cachedAlertReadySubsRevision == rev)
            return cachedAlertReadySubs;

        var currentCid = PlayerState.IsLoaded ? PlayerState.ContentId.ToString() : string.Empty;
        var list = new List<ReadySubInfo>(4);

        foreach (var (charKey, ch) in StateStore.Characters)
        {
            var hasSailing = false;
            var charReadyCount = 0;
            foreach (var sub in ch.Submarines)
            {
                if (sub.ReturnTime > now)
                {
                    hasSailing = true;
                    break;
                }
                if (sub.ReturnTime > 0)
                    charReadyCount++;
            }

            if (hasSailing || charReadyCount == 0)
                continue;

            foreach (var sub in ch.Submarines)
            {
                if (sub.ReturnTime > 0 && sub.ReturnTime <= now)
                {
                    list.Add(new ReadySubInfo
                    {
                        CharacterKey = charKey,
                        CharacterName = string.IsNullOrWhiteSpace(ch.Name) ? charKey : ch.Name,
                        WorldName = ch.WorldName,
                        Slot = sub.Slot,
                        SubmarineName = string.IsNullOrWhiteSpace(sub.Name) ? $"潜水艇 #{sub.Slot + 1}" : sub.Name,
                        ReturnTime = sub.ReturnTime,
                        IsCurrentCharacter = !string.IsNullOrEmpty(currentCid) && charKey == currentCid
                    });
                }
            }
        }

        if (list.Count > 1)
        {
            list.Sort((a, b) =>
            {
                var c = b.IsCurrentCharacter.CompareTo(a.IsCurrentCharacter);
                return c != 0 ? c : a.ReturnTime.CompareTo(b.ReturnTime);
            });
        }

        cachedAlertReadySubs = list;
        cachedAlertReadySubsSecond = now;
        cachedAlertReadySubsRevision = rev;
        return list;
    }

    internal bool ShouldShowAlertPopup(out List<ReadySubInfo> readySubs)
    {
        readySubs = GetAlertReadySubmarines();

        if (IsTestAlertActive)
        {
            if (readySubs.Count == 0)
            {
                readySubs = [new ReadySubInfo
                {
                    CharacterKey = "test",
                    CharacterName = PlayerState.IsLoaded ? PlayerState.CharacterName : "当前角色",
                    WorldName = PlayerState.IsLoaded ? PlayerState.HomeWorld.Value.Name.ToString() : "",
                    Slot = 0,
                    SubmarineName = "测试1号艇（示例）",
                    ReturnTime = (uint)Math.Max(1, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 180),
                    IsCurrentCharacter = true
                }];
            }
            return true;
        }

        if (!Config.EnableInGamePopup)
            return false;

        if (!ClientState.IsLoggedIn || !PlayerState.IsLoaded)
            return false;

        if (Stage != AutoCollectStage.Idle)
            return false;

        if (Config.HidePopupInCombatOrDuty && IsCombatOrDuty())
            return false;

        if (readySubs.Count == 0)
            return false;

        var sig = BuildSignature(readySubs);
        if (sig != lastSeenReadySignature)
        {
            // 有新的潜水艇归航，重置旧的忽略/稍后状态，确保重新弹出提醒
            lastSeenReadySignature = sig;
            if (sig != dismissedSignature)
                snoozeUntilUnix = 0;
        }

        if (sig == dismissedSignature)
            return false;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (snoozeUntilUnix > now)
            return false;

        return true;
    }

    internal void SnoozeAlert()
    {
        if (IsTestAlertActive)
        {
            IsTestAlertActive = false;
            return;
        }

        var mins = Math.Clamp(Config.SnoozeMinutes, 1, 720);
        snoozeUntilUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + mins * 60L;
        alertCountdownStartUnix = 0;
        alertCountdownSignature = string.Empty;
        ChatGui.Print($"[SubGuard] 已推迟提醒 {mins} 分钟，到期若仍未收艇将再次弹窗并重新计时。");
    }

    internal void DismissCurrentAlert()
    {
        if (IsTestAlertActive)
        {
            IsTestAlertActive = false;
            return;
        }

        var readySubs = GetAlertReadySubmarines();
        dismissedSignature = BuildSignature(readySubs);
        snoozeUntilUnix = 0;
        alertCountdownStartUnix = 0;
        alertCountdownSignature = string.Empty;
        ChatGui.Print("[SubGuard] 已忽略本轮归航提醒并取消本轮自动收艇（有新潜水艇归航时会再次提醒）。");
    }

    internal long? GetAutoCollectRemainingSeconds()
    {
        if (!Config.AutoCollectOnAlertTimeout)
            return null;

        var totalSec = Math.Clamp(Config.AlertAutoCollectMinutes, 1, 720) * 60L;
        if (IsTestAlertActive)
            return totalSec;

        if (alertCountdownStartUnix <= 0)
            return totalSec;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Math.Max(0L, (alertCountdownStartUnix + totalSec) - now);
    }

    private void ResetAutoCollectRecoveryState()
    {
        idleSinceUtc = null;
        coldStartArIdleSinceUtc = null;
        coldStartTitleIdleSinceUtc = null;
        lastMultiModeRecoverUtc = DateTime.MinValue;
        multiModeRecoverAttempts = 0;
        lastTitleLoginRecoverUtc = DateTime.MinValue;
        titleLoginRecoverAttempts = 0;
        lastWorkshopFallbackUtc = DateTime.MinValue;
        coldStartWorkshopFallbackCount = 0;
        travelIdleSinceUtc = null;
        lastTravelRetryUtc = DateTime.MinValue;
        travelWorkshopRetryCount = 0;
    }

    private bool TryTriggerTitleScreenAutoLogin(string reason)
    {
        var readyTarget = GetReadySubmarines().FirstOrDefault();
        if (readyTarget == null || string.IsNullOrWhiteSpace(readyTarget.CharacterName) || string.IsNullOrWhiteSpace(readyTarget.WorldName))
            return false;

        var charWithWorld = $"{readyTarget.CharacterName}@{readyTarget.WorldName}";
        var relogged = false;
        if (autoRetainerRelog != null)
        {
            try { relogged = autoRetainerRelog.InvokeFunc(charWithWorld); }
            catch { relogged = false; }
        }

        if (!relogged && lifestreamChangeCharacter != null)
        {
            try
            {
                var rc = lifestreamChangeCharacter.InvokeFunc(readyTarget.CharacterName, readyTarget.WorldName);
                relogged = rc == 0;
                Log.Information("[SubGuard] 已通过 Lifestream.ChangeCharacter({Chara}) 触发标题界面自动登录（{Reason}），返回码={Rc}", charWithWorld, reason, rc);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[SubGuard] 调用 Lifestream.ChangeCharacter 失败（{Reason}）", reason);
            }
        }
        else if (relogged)
        {
            Log.Information("[SubGuard] 已通过 AutoRetainer.Relog({Chara}) 触发标题界面自动登录（{Reason}）。", charWithWorld, reason);
        }

        return relogged;
    }

    internal void StartAutoCollect(bool isColdStart)
    {
        IsTestAlertActive = false;

        if (!isColdStart && (!ClientState.IsLoggedIn || !PlayerState.IsLoaded))
        {
            ChatGui.PrintError("[SubGuard] 当前尚未进入游戏角色，无法传送回工房。");
            return;
        }

        if (!isColdStart && IsCombatOrDuty())
        {
            ChatGui.PrintError("[SubGuard] 当前处于战斗/副本/过场动画中，已取消自动传送，请脱战或出本后再点击。");
            return;
        }

        if (!IsPluginLoaded("Lifestream"))
        {
            ChatGui.PrintError("[SubGuard] 未检测到 Lifestream 插件，无法自动回部队工房。请先在卫月中启用 Lifestream。");
            return;
        }

        currentRunIsColdStart = isColdStart;
        ResetAutoCollectRecoveryState();
        expectedSubKeys = GetReadySubmarines()
            .Select(s => $"{s.CharacterKey}:{s.Slot}:{s.ReturnTime}")
            .ToHashSet(StringComparer.Ordinal);

        if (IsInWorkshop())
        {
            Log.Information("[SubGuard] 已在部队工房内，直接进入收艇阶段。");
            EnterWorkshopCollectPhase();
            return;
        }

        Stage = AutoCollectStage.TravelingToWorkshop;
        StageMessage = "正在通过 Lifestream 回本服并前往部队工房 (/li ws)...";
        stageStartedUtc = DateTime.UtcNow;
        ChatGui.Print("[SubGuard] 开始一键回工房收艇：正在调用 /li ws ...");
        CommandManager.ProcessCommand("/li ws");
    }

    internal void EmergencyStop(string reason = "已停止")
    {
        Stage = AutoCollectStage.Idle;
        StageMessage = reason;
        currentRunIsColdStart = false;
        pendingTitleScreenExitUtc = null;
        ResetAutoCollectRecoveryState();
        expectedSubKeys.Clear();
        ClearColdStartFlag();

        if (IsPluginLoaded("AutoRetainer"))
            CommandManager.ProcessCommand("/ays m d");
        if (IsPluginLoaded("Lifestream"))
            CommandManager.ProcessCommand("/li stop");
        HousingAutoVisit.EmergencyStop("已随急停中止保房");

        ChatGui.Print($"[SubGuard] {reason}，已交还操作控制权。");
    }

    private void EnterWorkshopCollectPhase()
    {
        var hasAr = IsPluginLoaded("AutoRetainer");

        if (!string.IsNullOrWhiteSpace(Config.ExtraArriveCommand))
        {
            CommandManager.ProcessCommand(Config.ExtraArriveCommand.Trim());
        }

        if (Config.UseAutoRetainer && hasAr)
        {
            Stage = AutoCollectStage.WaitingForAutoRetainerStart;
            StageMessage = "已到达部队工房，正在启动 AutoRetainer 自动收艇/修理...";
            stageStartedUtc = DateTime.UtcNow;
            arStartedUtc = DateTime.UtcNow;
            CommandManager.ProcessCommand("/ays m e");
            ChatGui.Print("[SubGuard] 已抵达部队工房，已触发 AutoRetainer 自动收艇与修理，收完后将自动交还控制权。");
        }
        else
        {
            Stage = AutoCollectStage.Idle;
            StageMessage = "已抵达部队工房";
            if (!hasAr)
            {
                ChatGui.Print("[SubGuard] 已抵达部队工房！当前未安装 AutoRetainer，请手动点击航行管制面板收取，或安装 AutoRetainer 实现全自动收艇与修理。");
            }
            else
            {
                ChatGui.Print("[SubGuard] 已抵达部队工房！");
            }
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var nowUtc = DateTime.UtcNow;

        // 1. 每秒扫描一次工房内存中的潜水艇时间，并推进弹窗超时自动收艇计时
        if ((nowUtc - lastWorkshopScanUtc).TotalSeconds >= 1.0)
        {
            lastWorkshopScanUtc = nowUtc;
            ScanWorkshopMemory();
            TickAlertAutoCollectTimeout();
        }

        // 1.5 在部队工房内高频捕获收艇产物（时间短路在前，避免非工房每帧解引用原生指针）
        if (Config.EnableLootTracking && (nowUtc - lastLootScanUtc).TotalMilliseconds >= 120 && IsInWorkshop())
        {
            lastLootScanUtc = nowUtc;
            Loot.ScanWorkshopLoot();
        }

        // 2. 平时每 60 秒（自动收艇期间每 5 秒）同步一次 AutoRetainer 离线配置
        var arSyncInterval = Stage == AutoCollectStage.RunningAutoRetainer ? 5.0 : 60.0;
        if ((nowUtc - lastArSyncUtc).TotalSeconds >= arSyncInterval)
        {
            lastArSyncUtc = nowUtc;
            SyncFromAutoRetainerConfig();
        }

        // 3. 检测冷启动标记文件 (coldstart.flag)
        if (!coldStartHandledThisSession && Config.ColdStartAutoRun && (nowUtc - lastColdStartCheckUtc).TotalSeconds >= 2.0)
        {
            lastColdStartCheckUtc = nowUtc;
            CheckColdStartFlag();
        }

        // 4. 推进一键收艇状态机
        TickAutoCollect(nowUtc);

        // 4.5 模块 A：房屋监控与打卡；模块 B：个人房自动保房状态机（各自独立）
        Housing.Tick(nowUtc);
        HousingAutoVisit.Tick(nowUtc);

        // 5. 自动确认工房购买青磷水的 SelectYesno 弹窗（仅在工房内且自动化运行期间生效）
        if (Config.AutoConfirmFuelPurchase && (nowUtc - lastFuelConfirmUtc).TotalMilliseconds >= 800)
        {
            TryAutoConfirmFuelPurchase(nowUtc);
        }

        // 6. 冷启动在标题界面无可收艇或面板兜底的安全自动退出倒计时
        if (pendingTitleScreenExitUtc.HasValue && nowUtc >= pendingTitleScreenExitUtc.Value)
        {
            pendingTitleScreenExitUtc = null;
            ClearColdStartFlag();
            Log.Information("[SubGuard] 冷启动收尾退出时间到，正在安全退出游戏。");
            Environment.Exit(0);
        }
    }

    private unsafe void TryAutoConfirmFuelPurchase(DateTime nowUtc)
    {
        if (!ClientState.IsLoggedIn || !PlayerState.IsLoaded)
            return;

        if (!IsInWorkshop())
            return;

        // 仅当 SubGuard 或 AutoRetainer 正在执行自动化时介入，不影响平时手动操作
        if (Stage == AutoCollectStage.Idle && !IsAutoRetainerBusy() && !GetAutoRetainerMultiModeEnabled())
            return;

        try
        {
            var shop = GameGui.GetAddonByName<AtkUnitBase>("FreeCompanyCreditShop");
            if (shop == null || !shop->IsVisible)
                return;

            var yesno = GameGui.GetAddonByName<AddonSelectYesno>("SelectYesno");
            if (yesno == null || !yesno->AtkUnitBase.IsVisible || yesno->PromptText == null)
                return;

            var prompt = yesno->PromptText->NodeText.ToString();
            if (string.IsNullOrEmpty(prompt))
                return;

            if (!prompt.Contains("青磷水", StringComparison.Ordinal) && !prompt.Contains("Ceruleum", StringComparison.OrdinalIgnoreCase))
                return;

            if (yesno->YesButton != null && !yesno->YesButton->IsEnabled)
                return;

            lastFuelConfirmUtc = nowUtc;
            yesno->AtkUnitBase.FireCallbackInt(0);
            Log.Information("[SubGuard] 已自动确认购买青磷水弹窗：{Prompt}", prompt.Replace("\n", " "));
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "[SubGuard] 自动确认青磷水弹窗时发生异常");
        }
    }

    private void TickAlertAutoCollectTimeout()
    {
        if (!Config.EnableInGamePopup || !ClientState.IsLoggedIn || !PlayerState.IsLoaded || Stage != AutoCollectStage.Idle)
            return;

        var readySubs = GetAlertReadySubmarines();
        if (readySubs.Count == 0)
        {
            alertCountdownStartUnix = 0;
            alertCountdownSignature = string.Empty;
            return;
        }

        var sig = BuildSignature(readySubs);
        if (sig != lastSeenReadySignature)
        {
            var wasAlreadyCounting = alertCountdownStartUnix > 0
                && !string.IsNullOrEmpty(lastSeenReadySignature)
                && lastSeenReadySignature != dismissedSignature
                && snoozeUntilUnix <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            lastSeenReadySignature = sig;
            if (sig != dismissedSignature)
            {
                snoozeUntilUnix = 0;
                if (wasAlreadyCounting)
                {
                    // 弹窗已在倒计时中，只是第 2/3/4 艘陆续归航，保留原开始时间不重置倒计时
                    alertCountdownSignature = sig;
                }
                else
                {
                    alertCountdownStartUnix = 0;
                    alertCountdownSignature = string.Empty;
                }
            }
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (sig == dismissedSignature || snoozeUntilUnix > now)
        {
            alertCountdownStartUnix = 0;
            alertCountdownSignature = string.Empty;
            return;
        }

        // 等玩家不在副本/战斗/过场时（即真正看到弹窗后）再开始 30 分钟倒计时
        var blocked = (Config.HidePopupInCombatOrDuty && IsCombatOrDuty()) || Condition[ConditionFlag.BetweenAreas];
        if (alertCountdownStartUnix == 0 || alertCountdownSignature != sig)
        {
            if (blocked)
                return;

            alertCountdownStartUnix = now;
            alertCountdownSignature = sig;
            return;
        }

        if (!Config.AutoCollectOnAlertTimeout)
            return;

        var timeoutSec = Math.Clamp(Config.AlertAutoCollectMinutes, 1, 720) * 60L;
        if (now - alertCountdownStartUnix >= timeoutSec)
        {
            // 若到期瞬间正好进本/进战斗，等安全脱战出本后立即执行
            if (IsCombatOrDuty() || Condition[ConditionFlag.BetweenAreas])
                return;

            alertCountdownStartUnix = 0;
            alertCountdownSignature = string.Empty;
            ChatGui.Print($"[SubGuard] 归航提醒已满 {Config.AlertAutoCollectMinutes} 分钟未操作，正在自动回工房收艇…");
            StartAutoCollect(isColdStart: false);
        }
    }

    private bool TryReadActiveColdStartSession(out int ownerPid, out long startedUnix)
    {
        ownerPid = 0;
        startedUnix = 0;
        try
        {
            var text = File.ReadAllText(ColdStartFlagPath).Trim();
            if (!text.StartsWith("ACTIVE:", StringComparison.Ordinal))
                return false;

            var parts = text.Split(':');
            if (parts.Length >= 3 && int.TryParse(parts[1], out ownerPid) && long.TryParse(parts[2], out startedUnix))
                return true;
        }
        catch { }

        return false;
    }

    private void MarkColdStartFlagActive(long startedUnix)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ColdStartFlagPath)!);
            File.WriteAllText(ColdStartFlagPath, $"ACTIVE:{Environment.ProcessId}:{startedUnix}");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[SubGuard] 写入冷启动会话 PID 标记失败");
        }
    }

    private void ClearColdStartFlag()
    {
        try
        {
            if (File.Exists(ColdStartFlagPath))
                File.Delete(ColdStartFlagPath);
        }
        catch { }
    }

    private void CheckColdStartFlag()
    {
        if (!File.Exists(ColdStartFlagPath))
            return;

        try
        {
            var hasAr = IsPluginLoaded("AutoRetainer");

            // 0. 检查是否已绑定到某个游戏进程（用于插件在冷启动中途被卫月热更新重载后无缝恢复状态）
            if (TryReadActiveColdStartSession(out var ownerPid, out var startedUnix))
            {
                var currentPid = Environment.ProcessId;
                var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (ownerPid != currentPid || nowUnix - startedUnix > 20 * 60)
                {
                    // 其他旧游戏进程闪退残留或超过 20 分钟的过期会话，直接清理，不影响正常手动游玩
                    ClearColdStartFlag();
                    coldStartHandledThisSession = true;
                    return;
                }

                if (Config.UseAutoRetainer && hasAr)
                {
                    if (!IsAutoRetainerReadyForColdStart())
                        return;

                    coldStartHandledThisSession = true;
                    currentRunIsColdStart = true;
                    ResetAutoCollectRecoveryState();
                    Stage = AutoCollectStage.RunningAutoRetainer;
                    StageMessage = "冷启动模式（插件热更新后已自动接管）：等待收艇完成并自动退出...";
                    var startedUtc = DateTimeOffset.FromUnixTimeSeconds(startedUnix).UtcDateTime;
                    stageStartedUtc = startedUtc;
                    arStartedUtc = startedUtc;

                    if (GetReadySubmarines().Count > 0 && !GetAutoRetainerMultiModeEnabled())
                    {
                        CommandManager.ProcessCommand("/ays m e");
                        try { autoRetainerEnableMultiMode?.InvokeAction(); } catch { }
                    }

                    Log.Information("[SubGuard] 检测到当前游戏进程 (PID={Pid}) 正处于冷启动会话，插件热更新重载后已无缝接管自动收尾退出流程。", currentPid);
                    return;
                }

                if (ClientState.IsLoggedIn && PlayerState.IsLoaded && !Condition[ConditionFlag.BetweenAreas])
                {
                    coldStartHandledThisSession = true;
                    StartAutoCollect(isColdStart: true);
                }
                return;
            }

            var writeUtc = File.GetLastWriteTimeUtc(ColdStartFlagPath);
            if ((DateTime.UtcNow - writeUtc).TotalMinutes > 15)
            {
                // 过期标记直接清理，避免影响后续正常手动游玩
                ClearColdStartFlag();
                coldStartHandledThisSession = true;
                return;
            }

            // 情况 A：装了 AutoRetainer，等其命令与 IPC 彻底就绪后再从标题画面启动 MultiMode
            if (Config.UseAutoRetainer && hasAr)
            {
                if (!IsAutoRetainerReadyForColdStart())
                {
                    // AutoRetainer 还在初始化（通常 1~3 秒），下一轮再检查，不提前删掉标记
                    return;
                }

                // 如果在标题界面，确保 CanAutoLogin 就绪（Lifestream 注入完成后为 true）
                if (!ClientState.IsLoggedIn && autoRetainerCanAutoLogin != null)
                {
                    try
                    {
                        if (!autoRetainerCanAutoLogin.InvokeFunc())
                            return;
                    }
                    catch
                    {
                        return;
                    }
                }

                // 不立即删除，而是绑定到当前游戏进程 PID，防止冷启动途中插件被卫月自动热更新后丢失冷启动状态
                var nowUtc = DateTime.UtcNow;
                MarkColdStartFlagActive(new DateTimeOffset(nowUtc).ToUnixTimeSeconds());
                coldStartHandledThisSession = true;
                currentRunIsColdStart = true;
                ResetAutoCollectRecoveryState();
                Stage = AutoCollectStage.RunningAutoRetainer;
                StageMessage = "冷启动模式：已触发 AutoRetainer 自动选角与收艇...";
                stageStartedUtc = nowUtc;
                arStartedUtc = nowUtc;

                CommandManager.ProcessCommand("/ays m e");
                if (!GetAutoRetainerMultiModeEnabled())
                {
                    try { autoRetainerEnableMultiMode?.InvokeAction(); } catch { }
                }

                // 如果在标题界面且有待收潜水艇，直接触发 Relog/ChangeCharacter 点击「开始游戏」并选角进服
                // （避免 AutoRetainer 未开 MultiWaitOnLoginScreen 时停在标题界面不主动登录）
                if (!ClientState.IsLoggedIn)
                    TryTriggerTitleScreenAutoLogin("冷启动首次触发");

                Log.Information("[SubGuard] 检测到冷启动标记且 AutoRetainer IPC 已就绪，已启用 MultiMode (Status={Status})，会话已绑定 PID={Pid}。", GetAutoRetainerMultiModeEnabled(), Environment.ProcessId);
                return;
            }

            // 情况 B：未装 AutoRetainer，等角色登录完成后至少自动传回工房
            if (ClientState.IsLoggedIn && PlayerState.IsLoaded && !Condition[ConditionFlag.BetweenAreas])
            {
                MarkColdStartFlagActive(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                coldStartHandledThisSession = true;
                StartAutoCollect(isColdStart: true);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[SubGuard] 处理 coldstart.flag 时出错");
        }
    }

    private void TickAutoCollect(DateTime nowUtc)
    {
        if (Stage == AutoCollectStage.Idle)
            return;

        var elapsed = (nowUtc - stageStartedUtc).TotalSeconds;

        switch (Stage)
        {
            case AutoCollectStage.TravelingToWorkshop:
                if (IsInWorkshop() && !IsLifestreamBusy() && !Condition[ConditionFlag.BetweenAreas])
                {
                    travelIdleSinceUtc = null;
                    // 稍作稳定，确保工房数据加载完毕
                    if (elapsed >= 2.0)
                        EnterWorkshopCollectPhase();
                }
                else if (elapsed > 150.0)
                {
                    EmergencyStop("前往部队工房超时（150秒），已自动停止");
                }
                else if (elapsed >= 8.0 && !IsLifestreamBusy() && !Condition[ConditionFlag.BetweenAreas])
                {
                    // 防止手动回工房途中 Lifestream / vnavmesh 热更新打断传送：就绪后最多自动重发 2 次 /li ws
                    if (!IsLifestreamReady() || !IsVnavmeshReady())
                    {
                        travelIdleSinceUtc = null;
                        StageMessage = "检测到 Lifestream / vnavmesh 正在重载或构建网格，等待就绪后继续回工房...";
                        break;
                    }

                    travelIdleSinceUtc ??= nowUtc;
                    if ((nowUtc - travelIdleSinceUtc.Value).TotalSeconds >= 6.0
                        && travelWorkshopRetryCount < 2
                        && (nowUtc - lastTravelRetryUtc).TotalSeconds >= 12.0)
                    {
                        travelWorkshopRetryCount++;
                        lastTravelRetryUtc = nowUtc;
                        travelIdleSinceUtc = null;
                        StageMessage = $"检测到回工房中断，正在重新调用 /li ws（第 {travelWorkshopRetryCount}/2 次）...";
                        Log.Warning("[SubGuard] TravelingToWorkshop 期间 Lifestream 意外空闲，重新补发 /li ws（第 {Attempt}/2 次）。", travelWorkshopRetryCount);
                        CommandManager.ProcessCommand("/li ws");
                    }
                }
                else
                {
                    travelIdleSinceUtc = null;
                }
                break;

            case AutoCollectStage.WaitingForAutoRetainerStart:
                if (IsAutoRetainerBusy())
                {
                    Stage = AutoCollectStage.RunningAutoRetainer;
                    StageMessage = "AutoRetainer 正在自动收取、修理并重新派遣潜水艇...";
                    stageStartedUtc = nowUtc;
                }
                else if ((nowUtc - arStartedUtc).TotalSeconds >= 12.0)
                {
                    // 如果 12 秒后 AR 仍未忙碌，可能已快速完成或无可收艇，转入 Running 检查收尾
                    Stage = AutoCollectStage.RunningAutoRetainer;
                    stageStartedUtc = nowUtc;
                }
                break;

            case AutoCollectStage.RunningAutoRetainer:
                var arElapsed = (nowUtc - arStartedUtc).TotalSeconds;
                // 至少给 AutoRetainer 10 秒起步与操作时间（冷启动选角给 30 秒起步）
                var minGrace = currentRunIsColdStart ? 30.0 : 10.0;
                if (arElapsed < minGrace)
                    break;

                if (arElapsed > 900.0)
                {
                    var wasColdStartTimeout = currentRunIsColdStart;
                    EmergencyStop("自动收艇超时（15分钟），已自动停止");
                    if (wasColdStartTimeout && Config.ColdStartShutdownAfterCollect)
                    {
                        if (ClientState.IsLoggedIn && PlayerState.IsLoaded)
                        {
                            ChatGui.Print("[SubGuard] 冷启动收艇已超过 15 分钟上限，将在 15 秒后自动关闭游戏防止长时间挂机。");
                            CommandManager.ProcessCommand("/ays shutdown 0 0 15");
                            pendingTitleScreenExitUtc = DateTime.UtcNow.AddSeconds(75);
                        }
                        else
                        {
                            Log.Warning("[SubGuard] 冷启动停留在标题/排队界面已超时 15 分钟，将在 10 秒后安全退出游戏防止通宵挂机。");
                            pendingTitleScreenExitUtc = DateTime.UtcNow.AddSeconds(10);
                        }
                    }
                    break;
                }

                // 检测是否全部收取完成且 AR 空闲
                var stillReady = GetReadySubmarines();
                var targetStillReady = currentRunIsColdStart
                    ? stillReady.Count > 0
                    : stillReady.Any(s => s.IsCurrentCharacter);

                // 防护 1：冷启动期间若 AutoRetainer / Lifestream 正在被卫月热更新卸载/重载，绝不计入空闲退出超时
                if (currentRunIsColdStart && Config.UseAutoRetainer && targetStillReady && !IsAutoRetainerReadyForColdStart())
                {
                    coldStartArIdleSinceUtc = null;
                    coldStartTitleIdleSinceUtc = null;
                    idleSinceUtc = null;
                    StageMessage = "冷启动模式：检测到 AutoRetainer / Lifestream 正在热更新重载，等待就绪后自动恢复收艇...";
                    break;
                }

                var arAndLsIdle = !IsAutoRetainerBusy() && !IsLifestreamBusy();

                // 防护 2A：AutoRetainer 热更新重载后默认 MultiMode=false，检测到后自动重新拉起并重置空闲计时
                if (currentRunIsColdStart
                    && Config.UseAutoRetainer
                    && targetStillReady
                    && arAndLsIdle
                    && !Condition[ConditionFlag.BetweenAreas]
                    && !GetAutoRetainerMultiModeEnabled()
                    && multiModeRecoverAttempts < 5
                    && (nowUtc - lastMultiModeRecoverUtc).TotalSeconds >= 4.0)
                {
                    lastMultiModeRecoverUtc = nowUtc;
                    multiModeRecoverAttempts++;
                    coldStartArIdleSinceUtc = null;
                    idleSinceUtc = null;

                    CommandManager.ProcessCommand("/ays m e");
                    if (!GetAutoRetainerMultiModeEnabled())
                    {
                        try { autoRetainerEnableMultiMode?.InvokeAction(); } catch { }
                    }

                    StageMessage = $"冷启动模式：检测到 AutoRetainer 重载，已重新拉起 MultiMode（第 {multiModeRecoverAttempts} 次）...";
                    Log.Warning("[SubGuard] 冷启动期间检测到 AutoRetainer MultiMode 已关闭（可能因卫月热更新重载），已自动重新启用（第 {Attempt}/5 次，Status={Status}）。",
                        multiModeRecoverAttempts, GetAutoRetainerMultiModeEnabled());
                    break;
                }

                // 防护 2B：若标题/选角界面自动登录中途因 Lifestream / AutoRetainer 热更新被清空任务，自动重发登录（最多 3 次）
                if (currentRunIsColdStart && targetStillReady && !ClientState.IsLoggedIn && arAndLsIdle)
                {
                    var canAutoLoginNow = true;
                    if (autoRetainerCanAutoLogin != null)
                    {
                        try { canAutoLoginNow = autoRetainerCanAutoLogin.InvokeFunc(); }
                        catch { canAutoLoginNow = false; }
                    }

                    if (canAutoLoginNow)
                    {
                        coldStartTitleIdleSinceUtc ??= nowUtc;
                        if ((nowUtc - coldStartTitleIdleSinceUtc.Value).TotalSeconds >= 20.0
                            && titleLoginRecoverAttempts < 3
                            && (nowUtc - lastTitleLoginRecoverUtc).TotalSeconds >= 25.0)
                        {
                            titleLoginRecoverAttempts++;
                            lastTitleLoginRecoverUtc = nowUtc;
                            coldStartTitleIdleSinceUtc = null;
                            StageMessage = $"冷启动模式：检测到标题界面登录中断，正在重新触发选角进服（第 {titleLoginRecoverAttempts}/3 次）...";
                            TryTriggerTitleScreenAutoLogin($"标题界面中断重试 {titleLoginRecoverAttempts}/3");
                            break;
                        }
                    }
                    else
                    {
                        coldStartTitleIdleSinceUtc = null;
                    }
                }
                else
                {
                    coldStartTitleIdleSinceUtc = null;
                }

                var shouldFinishNormally = !targetStillReady && arAndLsIdle;
                var shouldFinishColdStartIdleFallback = false;

                if (currentRunIsColdStart && ClientState.IsLoggedIn && PlayerState.IsLoaded && arAndLsIdle && !Condition[ConditionFlag.BetweenAreas])
                {
                    // 若角色不在工坊且 vnavmesh 正在热更新/重建导航网格，暂不计入空闲退出超时
                    if (targetStillReady && !IsInWorkshop() && !IsVnavmeshReady())
                    {
                        coldStartArIdleSinceUtc = null;
                        StageMessage = "冷启动模式：等待 vnavmesh 导航网格就绪...";
                        break;
                    }

                    coldStartArIdleSinceUtc ??= nowUtc;
                    var idleSecs = (nowUtc - coldStartArIdleSinceUtc.Value).TotalSeconds;

                    // 防护 3：若热更新打断了进屋流程（角色在线但连续 15 秒仍不在工坊），在 Lifestream & vnavmesh 就绪后主动补发 /li ws（最多 2 次）
                    if (targetStillReady
                        && coldStartWorkshopFallbackCount < 2
                        && idleSecs >= 15.0
                        && (nowUtc - lastWorkshopFallbackUtc).TotalSeconds >= 25.0
                        && !IsInWorkshop()
                        && IsLifestreamReady()
                        && IsVnavmeshReady()
                        && !IsCombatOrDuty())
                    {
                        coldStartWorkshopFallbackCount++;
                        lastWorkshopFallbackUtc = nowUtc;
                        coldStartArIdleSinceUtc = null;
                        idleSinceUtc = null;
                        StageMessage = $"冷启动模式：正在补发 /li ws 前往部队工坊（第 {coldStartWorkshopFallbackCount}/2 次）...";
                        ChatGui.Print($"[SubGuard] 检测到进屋收艇中断，正在自动补发 /li ws 前往部队工坊（第 {coldStartWorkshopFallbackCount}/2 次）...");
                        Log.Warning("[SubGuard] 冷启动期间角色在线但连续 15 秒未进入部队工坊，已主动补发 /li ws（第 {Attempt}/2 次）。", coldStartWorkshopFallbackCount);
                        CommandManager.ProcessCommand("/li ws");
                        break;
                    }

                    if (idleSecs >= 45.0)
                        shouldFinishColdStartIdleFallback = true;
                }
                else
                {
                    coldStartArIdleSinceUtc = null;
                }

                if (shouldFinishNormally || shouldFinishColdStartIdleFallback)
                {
                    if (shouldFinishNormally)
                    {
                        idleSinceUtc ??= nowUtc;
                        if ((nowUtc - idleSinceUtc.Value).TotalSeconds < 3.0)
                            break;
                    }

                    var wasColdStart = currentRunIsColdStart;
                    Stage = AutoCollectStage.Idle;
                    currentRunIsColdStart = false;
                    ResetAutoCollectRecoveryState();
                    expectedSubKeys.Clear();
                    if (wasColdStart)
                        ClearColdStartFlag();

                    if (wasColdStart && Config.ColdStartShutdownAfterCollect)
                    {
                        var delay = Math.Clamp(Config.ColdStartShutdownDelaySeconds, 5, 300);
                        CommandManager.ProcessCommand("/ays m d");
                        if (ClientState.IsLoggedIn && PlayerState.IsLoaded)
                        {
                            if (shouldFinishColdStartIdleFallback && !shouldFinishNormally)
                                Log.Warning("[SubGuard] 冷启动期间 AutoRetainer 已连续空闲 45 秒（可能背包满/缺油或无需收取），执行安全收尾退出。");

                            // 模块 B 顺路保房挂钩：若个人房需保房，先顺路进门再自动退出；无论保房成败均保证安全退出游戏
                            if (HousingAutoVisit.ShouldPiggybackAfterCollect(wasColdStart: true))
                            {
                                StageMessage = "收艇完成，顺路前往个人房保房后再退出游戏...";
                                ChatGui.Print("[SubGuard] 冷启动收艇已完成，检测到个人房需要保房，正在顺路进门后再自动关闭游戏...");
                                HousingAutoVisit.StartAutoVisit(isManualTest: false, onCompleted: (_, _) =>
                                {
                                    ScheduleColdStartExit(delay, "冷启动收艇与保房流程已结束");
                                });
                                break;
                            }

                            ScheduleColdStartExit(delay, "冷启动收艇全部完成");
                        }
                        else
                        {
                            StageMessage = $"冷启动检查完毕（暂无待收艇），{delay} 秒后自动退出游戏";
                            pendingTitleScreenExitUtc = DateTime.UtcNow.AddSeconds(delay);
                            Log.Information("[SubGuard] 标题界面检查无待收潜水艇，将在 {Delay} 秒后退出游戏。", delay);
                        }
                    }
                    else
                    {
                        CommandManager.ProcessCommand("/ays m d");
                        if (HousingAutoVisit.ShouldPiggybackAfterCollect(wasColdStart: false))
                        {
                            StageMessage = "收艇完成，正在顺路前往个人房保房...";
                            ChatGui.Print("[SubGuard] 潜水艇已全部收取完毕，检测到个人房需要保房，正在顺路前往个人房...");
                            HousingAutoVisit.StartAutoVisit(isManualTest: false);
                        }
                        else
                        {
                            StageMessage = "收艇完成，已交还控制权";
                            ChatGui.Print("[SubGuard] 潜水艇已全部收取并重新派遣，已关闭自动化并交还控制权！");
                        }
                    }
                }
                else
                {
                    idleSinceUtc = null;
                }
                break;
        }
    }

    private void ScheduleColdStartExit(int delay, string headline)
    {
        StageMessage = $"{headline}，{delay} 秒后退出游戏";
        ChatGui.Print($"[SubGuard] {headline}，将在 {delay} 秒后自动关闭游戏。");
        CommandManager.ProcessCommand($"/ays shutdown 0 0 {delay}");
        // 兜底：若 60 秒后仍因弹窗/面板未退干净而未关闭，则强制退出
        pendingTitleScreenExitUtc = DateTime.UtcNow.AddSeconds(delay + 60);
    }

    private unsafe void ScanWorkshopMemory()
    {
        if (!ClientState.IsLoggedIn || !PlayerState.IsLoaded)
            return;

        try
        {
            var hm = HousingManager.Instance();
            if (hm == null || hm->WorkshopTerritory == null)
                return;

            var subs = hm->WorkshopTerritory->Submersible.Data;
            var records = new List<SubmarineRecord>(4);

            for (var i = 0; i < subs.Length; i++)
            {
                var sub = subs[i];
                if (sub.RegisterTime == 0)
                    continue;

                var name = sub.NameString?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(name))
                    name = $"潜水艇 #{i + 1}";

                records.Add(new SubmarineRecord
                {
                    Slot = i,
                    Name = name,
                    Rank = sub.RankId,
                    RegisterTime = sub.RegisterTime,
                    ReturnTime = sub.ReturnTime
                });
            }

            if (records.Count == 0)
                return;

            var charKey = PlayerState.ContentId.ToString();
            var charName = PlayerState.CharacterName;
            var worldName = PlayerState.HomeWorld.Value.Name.ToString();
            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // 在对比归航时间跳变前，先同步扫描一次产物，避免本机刚收完的同一帧竞态误判
            if (Config.EnableLootTracking)
                Loot.ScanWorkshopLoot();

            var hasExisting = StateStore.Characters.TryGetValue(charKey, out var existing);
            if (hasExisting && existing != null)
            {
                var arBusyNow = IsAutoRetainerBusy();
                foreach (var rec in records)
                {
                    var prev = existing.Submarines.FirstOrDefault(s => s.Slot == rec.Slot);
                    if (prev == null)
                        continue;

                    if (rec.ReturnTime == prev.ReturnTime)
                    {
                        // 同一航次：原样保留之前是否被标记为“他人/外部已收”
                        rec.ExternalCollectedReturnTime = prev.ExternalCollectedReturnTime;
                        rec.ExternalCollectedDetectedAtUnix = prev.ExternalCollectedDetectedAtUnix;
                    }
                    else if (prev.ReturnTime > 0
                        && prev.ReturnTime <= nowUnix
                        && rec.ReturnTime > nowUnix + 120
                        && (prev.RegisterTime == 0 || prev.RegisterTime == rec.RegisterTime))
                    {
                        var oldKey = $"{charKey}:{rec.Slot}:{prev.ReturnTime}";
                        if (Loot.HasVoyageKey(oldKey))
                        {
                            // 本机正常捕获到该航次产物并已重派，清除旧的外部收取标记
                            rec.ExternalCollectedReturnTime = 0;
                            rec.ExternalCollectedDetectedAtUnix = 0;
                        }
                        else if (Config.EnableLootTracking && !arBusyNow)
                        {
                            // 归航时间已从“已归航”直接跳变为“未来新航次”，且本机从未捕获该航次产物 → 判定为他人/外部提前收取
                            rec.ExternalCollectedReturnTime = prev.ReturnTime;
                            rec.ExternalCollectedDetectedAtUnix = nowUnix;
                            if (Loot.RecordExternalCollection(charKey, charName, worldName, rec.Slot, rec.Name, prev.ReturnTime, nowUnix))
                            {
                                var oldRetStr = DateTimeOffset.FromUnixTimeSeconds(prev.ReturnTime).ToLocalTime().ToString("MM-dd HH:mm");
                                ChatGui.Print($"[SubGuard] 检测到 {rec.Name} 已被他人/外部提前收取并重派（原归航 {oldRetStr}，本机无产物记录），已打上「他人/外部已收」标记。");
                                Log.Information("[SubGuard] 检测到 {Sub} (Slot={Slot}) 被他人/外部收取并重派：oldRet={OldRet} -> newRet={NewRet}",
                                    rec.Name, rec.Slot, prev.ReturnTime, rec.ReturnTime);
                            }
                        }
                    }
                }
            }

            var changed = !hasExisting
                || existing == null
                || existing.Name != charName
                || existing.WorldName != worldName
                || existing.Submarines.Count != records.Count
                || !existing.Submarines.Zip(records).All(p =>
                    p.First.Slot == p.Second.Slot
                    && p.First.Name == p.Second.Name
                    && p.First.Rank == p.Second.Rank
                    && p.First.ReturnTime == p.Second.ReturnTime
                    && p.First.ExternalCollectedReturnTime == p.Second.ExternalCollectedReturnTime
                    && p.First.ExternalCollectedDetectedAtUnix == p.Second.ExternalCollectedDetectedAtUnix);

            if (changed)
            {
                StateStore.Characters[charKey] = new CharacterSubState
                {
                    ContentId = PlayerState.ContentId,
                    Name = charName,
                    WorldName = worldName,
                    UpdatedAtUnix = nowUnix,
                    Submarines = records
                };
                SubStatePersistence.SaveAtomic(StateFilePath, StateStore);
                Interlocked.Increment(ref stateRevision);
                Log.Information("[SubGuard] 已更新 {Name} 的 {Count} 艘潜水艇归航时间到 state.json。", charName, records.Count);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "[SubGuard] 扫描工房潜水艇数据失败");
        }
    }

    internal void SyncFromAutoRetainerConfig(bool forceReload = false)
    {
        try
        {
            var fi = new FileInfo(AutoRetainerConfigPath);
            var stamp = fi.Exists ? (true, fi.LastWriteTimeUtc, fi.Length) : (false, DateTime.MinValue, 0L);
            if (!stamp.Item1)
                return;
            if (!forceReload && stamp == lastArConfigStamp)
                return;

            using var fs = new FileStream(AutoRetainerConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, System.Text.Encoding.UTF8);
            var json = sr.ReadToEnd();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("OfflineData", out var offlineArr) || offlineArr.ValueKind != JsonValueKind.Array)
                return;

            var updated = false;
            foreach (var chEl in offlineArr.EnumerateArray())
            {
                if (!chEl.TryGetProperty("CID", out var cidEl) || !cidEl.TryGetUInt64(out var cid) || cid == 0)
                    continue;

                if (!chEl.TryGetProperty("OfflineSubmarineData", out var subArr) || subArr.ValueKind != JsonValueKind.Array)
                    continue;

                var subs = new List<SubmarineRecord>();
                var slot = 0;
                foreach (var subEl in subArr.EnumerateArray())
                {
                    var name = subEl.TryGetProperty("Name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                    uint ret = 0;
                    if (subEl.TryGetProperty("ReturnTime", out var rEl) && rEl.TryGetInt64(out var rVal) && rVal > 0)
                        ret = (uint)rVal;

                    if (!string.IsNullOrWhiteSpace(name) || ret > 0)
                    {
                        subs.Add(new SubmarineRecord
                        {
                            Slot = slot,
                            Name = string.IsNullOrWhiteSpace(name) ? $"潜水艇 #{slot + 1}" : name,
                            Rank = 0,
                            RegisterTime = ret > 0 ? 1u : 0u,
                            ReturnTime = ret
                        });
                    }
                    slot++;
                }

                if (subs.Count == 0)
                    continue;

                var charKey = cid.ToString();
                var nameStr = chEl.TryGetProperty("Name", out var cnEl) ? (cnEl.GetString() ?? charKey) : charKey;
                var worldStr = chEl.TryGetProperty("World", out var wEl) ? (wEl.GetString() ?? string.Empty) : string.Empty;

                // 按每艘艇逐槽位对比合并：只要任意槽位在 AutoRetainer 里有更新的归航时间（或本地缺失）就更新，同时保留等级与注册时间
                if (!StateStore.Characters.TryGetValue(charKey, out var existing))
                {
                    StateStore.Characters[charKey] = new CharacterSubState
                    {
                        ContentId = cid,
                        Name = nameStr,
                        WorldName = worldStr,
                        UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                        Submarines = subs
                    };
                    updated = true;
                }
                else
                {
                    var slotChanged = false;
                    var merged = new List<SubmarineRecord>(Math.Max(existing.Submarines.Count, subs.Count));
                    foreach (var sub in subs)
                    {
                        var prev = existing.Submarines.FirstOrDefault(x => x.Slot == sub.Slot);
                        if (prev == null)
                        {
                            merged.Add(sub);
                            slotChanged = true;
                        }
                        else if (sub.ReturnTime > prev.ReturnTime)
                        {
                            sub.Rank = prev.Rank;
                            if (prev.RegisterTime > 0)
                                sub.RegisterTime = prev.RegisterTime;
                            merged.Add(sub);
                            slotChanged = true;
                        }
                        else
                        {
                            merged.Add(prev);
                        }
                    }

                    if (slotChanged)
                    {
                        existing.Name = nameStr;
                        existing.WorldName = worldStr;
                        existing.UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        existing.Submarines = merged;
                        updated = true;
                    }
                }
            }

            lastArConfigStamp = stamp;
            if (updated)
            {
                SubStatePersistence.SaveAtomic(StateFilePath, StateStore);
                Interlocked.Increment(ref stateRevision);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "[SubGuard] 同步 AutoRetainer 配置失败");
        }
    }

    private static string BuildSignature(List<ReadySubInfo> readySubs)
    {
        return string.Join("|", readySubs.Select(s => $"{s.CharacterKey}:{s.Slot}:{s.ReturnTime}"));
    }
}
