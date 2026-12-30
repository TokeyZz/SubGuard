using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SubGuard;

public enum HousingAutoVisitStage
{
    Idle,
    TeleportingToHouse,
    WalkingToEntrance,
    InteractingEntrance,
    VerifyingIndoor,
    TransitioningNext
}

/// <summary>
/// 模块 B：个人房自动顺路保房 & 一键全房产进屋校准（独立可选模块）。
/// 与模块 A（HousingMonitor）完全解耦：关闭开关或整文件移除均不影响房屋监控与双端提醒。
/// 完整流程：/li home（个人房）或 /li fc（部队房）→ 若 Lifestream 停在门外则由 vnavmesh 走到最近房屋入口 → 交互并自动确认进屋弹窗 → 校验 IsInside() 完成 45 天真实打卡。
/// </summary>
public sealed class HousingAutoVisit
{
    private readonly Plugin plugin;
    private readonly ICallGateSubscriber<Vector3, bool, bool>? vnavMoveTo;
    private readonly ICallGateSubscriber<bool>? vnavIsRunning;
    private readonly ICallGateSubscriber<object>? vnavStop;
    private readonly ICallGateSubscriber<bool>? vnavIsReady;

    public HousingAutoVisitStage Stage { get; private set; } = HousingAutoVisitStage.Idle;
    public string StageMessage { get; private set; } = "空闲";
    public bool IsBusy => Stage != HousingAutoVisitStage.Idle;

    private readonly Queue<string> targetQueue = new();
    private readonly List<string> succeededTargets = [];
    private readonly List<string> failedTargets = [];
    private string currentTargetType = string.Empty; // "Personal" | "FreeCompany"
    private int totalPlannedCount;
    private bool isCalibrationRun;

    private DateTime stageStartedUtc = DateTime.MinValue;
    private DateTime lastActionUtc = DateTime.MinValue;
    private DateTime lastAutoAttemptUtc = DateTime.MinValue;
    private bool moveCommandIssued;
    private bool teleportRetryIssued;
    private Action<bool, string>? onCompletedCallback;

    public HousingAutoVisit(Plugin plugin)
    {
        this.plugin = plugin;

        try { vnavMoveTo = plugin.PluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo"); }
        catch { vnavMoveTo = null; }

        try { vnavIsRunning = plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning"); }
        catch { vnavIsRunning = null; }

        try { vnavStop = plugin.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop"); }
        catch { vnavStop = null; }

        try { vnavIsReady = plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady"); }
        catch { vnavIsReady = null; }
    }

    /// <summary>
    /// 判断收艇完成后是否需要顺路前往个人房保房。
    /// 仅当：模块 B 已启用、当前角色有个人房、且（存在官方拆房预警 或 距上次进屋已满设定天数）时触发。
    /// </summary>
    public bool ShouldPiggybackAfterCollect(bool wasColdStart)
    {
        if (!plugin.Config.EnableHousingMonitor || !plugin.Config.EnablePersonalHouseAutoVisit)
            return false;

        if (wasColdStart && !plugin.Config.PersonalHouseAutoVisitOnColdStart)
            return false;

        if (!wasColdStart && !plugin.Config.PersonalHouseAutoVisitOnManualCollect)
            return false;

        if (IsBusy)
            return false;

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded || !plugin.Housing.IsOnHomeWorld())
            return false;

        if (!plugin.IsPluginLoaded("Lifestream"))
            return false;

        if (!plugin.Housing.HasCurrentCharacterPersonalEstate())
            return false;

        // 防止短时间内因意外反复重试陷入死循环（6 小时冷却）
        if ((DateTime.UtcNow - lastAutoAttemptUtc).TotalHours < 6.0)
            return false;

        var personal = plugin.Housing.GetCurrentCharacterEstate("Personal");
        if (personal == null || personal.DemolitionPaused)
            return false;

        if (personal.HasActiveOfficialNotice())
            return true;

        if (personal.LastVisitedInsideUnix <= 0)
            return false; // 尚未完成首次进屋校准前不擅自自动传送，避免误触发

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var daysSince = (nowUnix - personal.LastVisitedInsideUnix) / 86400.0;
        var triggerDays = Math.Clamp(plugin.Config.PersonalHouseAutoVisitAfterDays, 1, 44);
        return daysSince >= triggerDays;
    }

    /// <summary>
    /// 前往个人房保房（用于收艇后顺路保房，或 /sg house 单测）。
    /// </summary>
    public bool StartAutoVisit(bool isManualTest, Action<bool, string>? onCompleted = null)
    {
        if (!CheckPreconditions(out var err))
        {
            plugin.ChatGui.PrintError($"[SubGuard] {err}");
            onCompleted?.Invoke(false, err);
            return false;
        }

        plugin.Housing.ForceScanNow();
        if (!plugin.Housing.HasCurrentCharacterPersonalEstate())
        {
            const string msg = "当前角色名下未检测到个人房屋。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        if (!isManualTest)
            lastAutoAttemptUtc = DateTime.UtcNow;

        return StartVisitQueue(["Personal"], isCalibration: false, onCompleted);
    }

    /// <summary>
    /// 一键校准全部房屋（/sg calibrate）：
    /// 自动识别当前角色名下所有有 45 天拆房期限的房产（个人房 + 部队房），依次真正走进室内完成打卡并重置 45 天精确倒计时。
    /// 若角色当前已在其中一栋室内，会优先原地校准它，只传送前往其余房屋。
    /// </summary>
    public bool StartCalibrateAllHouses(Action<bool, string>? onCompleted = null)
    {
        if (!CheckPreconditions(out var err))
        {
            plugin.ChatGui.PrintError($"[SubGuard] {err}");
            onCompleted?.Invoke(false, err);
            return false;
        }

        plugin.Housing.ForceScanNow();

        var targets = new List<string>();
        if (plugin.Housing.HasCurrentCharacterEstate("Personal"))
            targets.Add("Personal");
        if (plugin.Housing.HasCurrentCharacterEstate("FreeCompany"))
            targets.Add("FreeCompany");

        if (targets.Count == 0)
        {
            const string msg = "当前角色名下未检测到有拆房期限的个人房屋或部队房屋（公寓与部队个人房间永久不过期，无需校准）。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        // 若人已经在某一栋房屋室内，优先校准当前所在房屋，避免多余传送
        targets = targets
            .OrderByDescending(t => plugin.Housing.IsInsideOwnEstate(t))
            .ToList();

        plugin.ChatGui.Print($"[SubGuard] 开始一键进屋校准：共检测到 {targets.Count} 处有拆房期限的房产（{string.Join(" → ", targets.Select(FormatTypeName))}）。");
        return StartVisitQueue(targets, isCalibration: true, onCompleted);
    }

    private bool CheckPreconditions(out string error)
    {
        error = string.Empty;
        if (IsBusy)
        {
            error = "当前正在执行房屋自动访问/校准，请稍候或先点击急停。";
            return false;
        }

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
        {
            error = "当前未登录角色，无法前往房屋。";
            return false;
        }

        if (plugin.IsCombatOrDuty())
        {
            error = "当前处于战斗/副本/过场动画中，已取消自动前往房屋。";
            return false;
        }

        if (!plugin.IsPluginLoaded("Lifestream"))
        {
            error = "未检测到 Lifestream 插件，无法自动传送前往房屋。";
            return false;
        }

        return true;
    }

    private bool StartVisitQueue(List<string> targets, bool isCalibration, Action<bool, string>? onCompleted)
    {
        targetQueue.Clear();
        succeededTargets.Clear();
        failedTargets.Clear();
        foreach (var t in targets)
            targetQueue.Enqueue(t);

        totalPlannedCount = targets.Count;
        isCalibrationRun = isCalibration;
        onCompletedCallback = onCompleted;
        BeginNextTarget();
        return true;
    }

    private void BeginNextTarget()
    {
        if (targetQueue.Count == 0)
        {
            FinishWholeRun();
            return;
        }

        currentTargetType = targetQueue.Dequeue();
        moveCommandIssued = false;
        teleportRetryIssued = false;
        lastActionUtc = DateTime.MinValue;

        var typeLabel = FormatTypeName(currentTargetType);
        var progressPrefix = totalPlannedCount > 1
            ? $"[{succeededTargets.Count + failedTargets.Count + 1}/{totalPlannedCount}] "
            : string.Empty;

        if (plugin.Housing.IsInsideOwnEstate(currentTargetType))
        {
            Stage = HousingAutoVisitStage.VerifyingIndoor;
            StageMessage = $"{progressPrefix}已在{typeLabel}室内，正在确认 45 天校准打卡...";
            stageStartedUtc = DateTime.UtcNow;
            return;
        }

        var liCmd = currentTargetType == "FreeCompany" ? "/li fc" : "/li home";
        Stage = HousingAutoVisitStage.TeleportingToHouse;
        StageMessage = $"{progressPrefix}正在通过 Lifestream 前往{typeLabel} ({liCmd})...";
        stageStartedUtc = DateTime.UtcNow;
        plugin.ChatGui.Print($"[SubGuard] {progressPrefix}正在调用 {liCmd} 前往{typeLabel}...");
        plugin.CommandManager.ProcessCommand(liCmd);
    }

    public void EmergencyStop(string reason = "已停止房屋自动保房/校准")
    {
        if (Stage == HousingAutoVisitStage.Idle)
            return;

        Stage = HousingAutoVisitStage.Idle;
        StageMessage = reason;
        targetQueue.Clear();
        currentTargetType = string.Empty;
        moveCommandIssued = false;
        teleportRetryIssued = false;
        StopMovement();

        var cb = onCompletedCallback;
        onCompletedCallback = null;
        cb?.Invoke(false, reason);
    }

    public void Tick(DateTime nowUtc)
    {
        if (Stage == HousingAutoVisitStage.Idle)
            return;

        var elapsed = (nowUtc - stageStartedUtc).TotalSeconds;
        var typeLabel = FormatTypeName(currentTargetType);
        var progressPrefix = totalPlannedCount > 1
            ? $"[{succeededTargets.Count + failedTargets.Count + 1}/{totalPlannedCount}] "
            : string.Empty;

        switch (Stage)
        {
            case HousingAutoVisitStage.TeleportingToHouse:
                if (plugin.Housing.IsInsideOwnEstate(currentTargetType) && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = $"{progressPrefix}已进入{typeLabel}室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                // 等 Lifestream 执行完毕（至少给 3 秒让 /li 指令真正启动）
                if (elapsed >= 3.0 && !plugin.IsLifestreamBusy() && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    if (plugin.Housing.IsInOwnEstateDistrictOutside(currentTargetType))
                    {
                        Stage = HousingAutoVisitStage.WalkingToEntrance;
                        StageMessage = $"{progressPrefix}已抵达{typeLabel}庭院，正在寻路前往房屋入口...";
                        stageStartedUtc = nowUtc;
                        moveCommandIssued = false;
                        lastActionUtc = DateTime.MinValue;
                        break;
                    }

                    // 若 Lifestream 正在被卫月热更新卸载/重载，等待其恢复后再继续，不误判失败
                    if (!plugin.IsLifestreamReady())
                    {
                        StageMessage = $"{progressPrefix}检测到 Lifestream 正在重载，等待就绪后继续前往{typeLabel}...";
                        break;
                    }

                    if (elapsed >= 10.0 && !teleportRetryIssued)
                    {
                        teleportRetryIssued = true;
                        stageStartedUtc = nowUtc;
                        var retryCmd = currentTargetType == "FreeCompany" ? "/li fc" : "/li home";
                        StageMessage = $"{progressPrefix}检测到传送中断，正在重新调用 {retryCmd} 前往{typeLabel}...";
                        plugin.Log.Warning("[SubGuard.HousingAutoVisit] {Type} 传送疑似因 Lifestream 重载中断，自动重发 {Cmd}。", currentTargetType, retryCmd);
                        plugin.CommandManager.ProcessCommand(retryCmd);
                        break;
                    }

                    if (elapsed >= 18.0)
                    {
                        CompleteCurrentTarget(false, $"{typeLabel}传送未抵达目标住宅区");
                    }
                }
                else if (elapsed > 120.0)
                {
                    CompleteCurrentTarget(false, $"前往{typeLabel}传送超时（120秒）");
                }
                break;

            case HousingAutoVisitStage.WalkingToEntrance:
                if (plugin.Housing.IsInsideOwnEstate(currentTargetType))
                {
                    StopVnav();
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = $"{progressPrefix}已进入{typeLabel}室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                if (elapsed > 45.0)
                {
                    StopVnav();
                    CompleteCurrentTarget(false, $"寻路前往{typeLabel}入口超时（45秒）");
                    break;
                }

                if (plugin.Condition[ConditionFlag.BetweenAreas])
                    break;

                var entrance = FindNearestHouseEntrance(out var dist);
                if (entrance == null)
                {
                    if (elapsed >= 8.0)
                        CompleteCurrentTarget(false, $"{typeLabel}庭院附近未找到可交互的房屋入口");
                    break;
                }

                if (dist <= 3.3f)
                {
                    StopVnav();
                    Stage = HousingAutoVisitStage.InteractingEntrance;
                    StageMessage = $"{progressPrefix}已到达{typeLabel}门口，正在交互并进入室内...";
                    stageStartedUtc = nowUtc;
                    lastActionUtc = DateTime.MinValue;
                    break;
                }

                if (!moveCommandIssued && (nowUtc - lastActionUtc).TotalSeconds >= 1.0)
                {
                    if (!IsVnavReady())
                    {
                        StageMessage = $"{progressPrefix}等待 vnavmesh 导航网格就绪...";
                        break;
                    }

                    lastActionUtc = nowUtc;
                    moveCommandIssued = TryStartMoveTo(entrance.Position);
                    if (moveCommandIssued)
                        StageMessage = $"{progressPrefix}正在走向{typeLabel}入口（距离 {dist:F1}m）...";
                }
                else if (moveCommandIssued && !IsVnavRunning() && (nowUtc - lastActionUtc).TotalSeconds >= 2.0)
                {
                    moveCommandIssued = false;
                }
                break;

            case HousingAutoVisitStage.InteractingEntrance:
                if (plugin.Housing.IsInsideOwnEstate(currentTargetType) && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = $"{progressPrefix}已进入{typeLabel}室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                if (elapsed > 25.0)
                {
                    CompleteCurrentTarget(false, $"交互{typeLabel}入口超时（25秒）");
                    break;
                }

                if (plugin.Condition[ConditionFlag.BetweenAreas])
                    break;

                if ((nowUtc - lastActionUtc).TotalMilliseconds < 1100)
                    break;

                lastActionUtc = nowUtc;

                if (TryConfirmEnterHouseDialog())
                    break;

                var door = FindNearestHouseEntrance(out var doorDist);
                if (door != null && doorDist <= 5.0f)
                    InteractWithObject(door);
                break;

            case HousingAutoVisitStage.VerifyingIndoor:
                if (!plugin.Housing.IsInsideOwnEstate(currentTargetType))
                {
                    if (elapsed > 6.0)
                        CompleteCurrentTarget(false, $"未能确认进入{typeLabel}室内");
                    break;
                }

                // 在室内停留 2.5 秒，确保服务器已确认进屋并完成本地打卡落盘
                if (elapsed >= 2.5)
                {
                    plugin.Housing.ForceScanNow();
                    plugin.Housing.RecordAutoVisitOutcome(
                        true,
                        $"已进入{typeLabel}室内并重置 45 天倒计时",
                        markVisitedEstateType: currentTargetType);
                    CompleteCurrentTarget(true, $"{typeLabel}已重置 45 天");
                }
                break;

            case HousingAutoVisitStage.TransitioningNext:
                // 停稳 Lifestream / 切图缓冲 1.5 秒再前往下一栋房屋
                if (elapsed >= 1.5 && !plugin.IsLifestreamBusy() && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    BeginNextTarget();
                }
                else if (elapsed > 15.0)
                {
                    BeginNextTarget();
                }
                break;
        }
    }

    private void CompleteCurrentTarget(bool success, string detail)
    {
        StopMovement();

        if (success)
        {
            succeededTargets.Add(FormatTypeName(currentTargetType));
            plugin.ChatGui.Print($"[SubGuard] [完成] {detail}。");
        }
        else
        {
            failedTargets.Add($"{FormatTypeName(currentTargetType)}（{detail}）");
            plugin.ChatGui.PrintError($"[SubGuard] [失败] {detail}。");
        }

        if (targetQueue.Count > 0)
        {
            Stage = HousingAutoVisitStage.TransitioningNext;
            StageMessage = $"已完成 {FormatTypeName(currentTargetType)}，准备前往下一处房产...";
            stageStartedUtc = DateTime.UtcNow;
        }
        else
        {
            FinishWholeRun();
        }
    }

    private void FinishWholeRun()
    {
        Stage = HousingAutoVisitStage.Idle;
        currentTargetType = string.Empty;
        moveCommandIssued = false;
        StopMovement();

        var allOk = failedTargets.Count == 0 && succeededTargets.Count > 0;
        var modeName = isCalibrationRun ? "一键进屋校准" : "自动保房";
        string summary;
        if (allOk)
        {
            summary = $"{modeName}全部完成：已进入 {string.Join("、", succeededTargets)} 室内并重置 45 天保房倒计时！";
        }
        else if (succeededTargets.Count > 0)
        {
            summary = $"{modeName}部分完成：成功 {string.Join("、", succeededTargets)}；未完成 {string.Join("；", failedTargets)}";
        }
        else
        {
            summary = $"{modeName}未完成：{string.Join("；", failedTargets)}";
        }

        StageMessage = summary;
        plugin.Housing.RecordAutoVisitOutcome(allOk, summary, markVisitedEstateType: null);

        if (allOk)
        {
            plugin.ChatGui.Print($"[SubGuard] {summary}");
            plugin.Log.Information("[SubGuard.HousingAutoVisit] {Msg}", summary);
        }
        else
        {
            plugin.ChatGui.PrintError($"[SubGuard] {summary}");
            plugin.Log.Warning("[SubGuard.HousingAutoVisit] {Msg}", summary);
        }

        var cb = onCompletedCallback;
        onCompletedCallback = null;
        cb?.Invoke(allOk, summary);
    }

    private static string FormatTypeName(string estateType) => estateType switch
    {
        "FreeCompany" => "部队房屋",
        "Personal" => "个人房屋",
        _ => estateType
    };

    private IGameObject? FindNearestHouseEntrance(out float distance)
    {
        distance = float.MaxValue;
        var player = plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return null;

        var playerPos = player.Position;
        IGameObject? best = null;
        var bestDist = float.MaxValue;

        foreach (var obj in plugin.ObjectTable)
        {
            if (obj == null || !obj.IsTargetable)
                continue;
            if (obj.ObjectKind != ObjectKind.EventObj)
                continue;

            var name = obj.Name.TextValue ?? string.Empty;
            var isEntrance = obj.BaseId is 2002737 or 2002738 or 2004427
                || name.Equals("入口", StringComparison.Ordinal)
                || name.Contains("房屋入口", StringComparison.Ordinal)
                || name.Equals("Entrance", StringComparison.OrdinalIgnoreCase);

            if (!isEntrance)
                continue;

            var d = Vector3.Distance(playerPos, obj.Position);
            if (d <= 40.0f && d < bestDist)
            {
                bestDist = d;
                best = obj;
            }
        }

        distance = bestDist;
        return best;
    }

    private unsafe void InteractWithObject(IGameObject obj)
    {
        try
        {
            var ts = TargetSystem.Instance();
            if (ts == null) return;
            var native = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address;
            if (native != null)
                ts->InteractWithObject(native, false);
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.HousingAutoVisit] 交互入口对象失败");
        }
    }

    private unsafe bool TryConfirmEnterHouseDialog()
    {
        try
        {
            var yesno = plugin.GameGui.GetAddonByName<AddonSelectYesno>("SelectYesno");
            if (yesno != null && yesno->AtkUnitBase.IsVisible && yesno->PromptText != null)
            {
                var prompt = yesno->PromptText->NodeText.ToString();
                if (!string.IsNullOrEmpty(prompt) && (
                    prompt.Contains("进入", StringComparison.Ordinal)
                    || prompt.Contains("房屋", StringComparison.Ordinal)
                    || prompt.Contains("Enter", StringComparison.OrdinalIgnoreCase)
                    || prompt.Contains("estate", StringComparison.OrdinalIgnoreCase)))
                {
                    if (yesno->YesButton == null || yesno->YesButton->IsEnabled)
                    {
                        yesno->AtkUnitBase.FireCallbackInt(0);
                        return true;
                    }
                }
            }

            var sel = plugin.GameGui.GetAddonByName<AddonSelectString>("SelectString");
            if (sel != null && sel->AtkUnitBase.IsVisible && sel->PopupMenu.PopupMenu.List != null)
            {
                var cnt = sel->PopupMenu.PopupMenu.EntryCount;
                for (var i = 0; i < cnt; i++)
                {
                    var entry = sel->PopupMenu.PopupMenu.EntryNames[i].Value;
                    if (entry == null) continue;
                    var text = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)entry) ?? string.Empty;
                    if (text.Contains("进入房屋", StringComparison.Ordinal)
                        || text.Contains("进入个人房屋", StringComparison.Ordinal)
                        || text.Contains("进入部队房屋", StringComparison.Ordinal)
                        || text.Contains("Enter the estate hall", StringComparison.OrdinalIgnoreCase))
                    {
                        sel->AtkUnitBase.FireCallbackInt(i);
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            plugin.Log.Debug(ex, "[SubGuard.HousingAutoVisit] 确认进屋弹窗失败");
        }

        return false;
    }

    private bool IsVnavReady()
    {
        if (!plugin.IsPluginLoaded("vnavmesh"))
            return false;
        if (vnavIsReady == null)
            return true;
        try { return vnavIsReady.InvokeFunc(); }
        catch { return false; }
    }

    private bool IsVnavRunning()
    {
        if (vnavIsRunning == null)
            return false;
        try { return vnavIsRunning.InvokeFunc(); }
        catch { return false; }
    }

    private bool TryStartMoveTo(Vector3 target)
    {
        if (vnavMoveTo != null)
        {
            try
            {
                if (vnavMoveTo.InvokeFunc(target, false))
                    return true;
            }
            catch { }
        }

        if (plugin.IsPluginLoaded("vnavmesh"))
        {
            plugin.CommandManager.ProcessCommand(
                FormattableString.Invariant($"/vnav moveto {target.X:F2} {target.Y:F2} {target.Z:F2}"));
            return true;
        }

        return false;
    }

    private void StopVnav()
    {
        try { vnavStop?.InvokeAction(); } catch { }
    }

    private void StopMovement()
    {
        StopVnav();
        if (plugin.IsPluginLoaded("Lifestream") && plugin.IsLifestreamBusy())
            plugin.CommandManager.ProcessCommand("/li stop");
    }
}
