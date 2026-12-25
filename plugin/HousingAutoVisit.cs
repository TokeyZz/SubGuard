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
    TeleportingToPersonalHouse,
    WalkingToEntrance,
    InteractingEntrance,
    VerifyingIndoor
}

/// <summary>
/// 模块 B：个人房自动顺路保房（独立可选模块）。
/// 与模块 A（HousingMonitor）完全解耦：关闭开关或整文件移除均不影响房屋监控与双端提醒。
/// 完整流程：/li home 传送 → 若 Lifestream 停在门外则由 vnavmesh 走到最近房屋入口 → 交互并自动确认进屋弹窗 → 校验 IsInside() 完成打卡。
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

    private DateTime stageStartedUtc = DateTime.MinValue;
    private DateTime lastActionUtc = DateTime.MinValue;
    private DateTime lastAutoAttemptUtc = DateTime.MinValue;
    private bool moveCommandIssued;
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

        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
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

    public bool StartAutoVisit(bool isManualTest, Action<bool, string>? onCompleted = null)
    {
        if (!plugin.ClientState.IsLoggedIn || !plugin.PlayerState.IsLoaded)
        {
            const string msg = "当前未登录角色，无法前往个人房保房。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        if (plugin.IsCombatOrDuty())
        {
            const string msg = "当前处于战斗/副本/过场动画中，已取消自动前往个人房。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        if (!plugin.IsPluginLoaded("Lifestream"))
        {
            const string msg = "未检测到 Lifestream 插件，无法自动传送前往个人房。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        if (!plugin.Housing.HasCurrentCharacterPersonalEstate())
        {
            const string msg = "当前角色名下未检测到个人房屋（仅个人房支持自动保房）。";
            plugin.ChatGui.PrintError($"[SubGuard] {msg}");
            onCompleted?.Invoke(false, msg);
            return false;
        }

        if (!isManualTest)
            lastAutoAttemptUtc = DateTime.UtcNow;

        onCompletedCallback = onCompleted;
        moveCommandIssued = false;
        lastActionUtc = DateTime.MinValue;

        // 如果已经在个人房室内，直接校验打卡完成
        if (plugin.Housing.IsInsideOwnPersonalHouse())
        {
            Stage = HousingAutoVisitStage.VerifyingIndoor;
            StageMessage = "已在个人房室内，正在确认保房打卡...";
            stageStartedUtc = DateTime.UtcNow;
            return true;
        }

        Stage = HousingAutoVisitStage.TeleportingToPersonalHouse;
        StageMessage = "正在通过 Lifestream 前往个人房屋 (/li home)...";
        stageStartedUtc = DateTime.UtcNow;
        plugin.ChatGui.Print("[SubGuard] 开始个人房自动保房：正在调用 /li home 前往个人房屋...");
        plugin.CommandManager.ProcessCommand("/li home");
        return true;
    }

    public void EmergencyStop(string reason = "已停止个人房自动保房")
    {
        if (Stage == HousingAutoVisitStage.Idle)
            return;

        Stage = HousingAutoVisitStage.Idle;
        StageMessage = reason;
        moveCommandIssued = false;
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

        switch (Stage)
        {
            case HousingAutoVisitStage.TeleportingToPersonalHouse:
                if (plugin.Housing.IsInsideOwnPersonalHouse() && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = "已成功进入个人房室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                // 等 Lifestream 执行完毕（至少给 3 秒让 /li home 真正启动）
                if (elapsed >= 3.0 && !plugin.IsLifestreamBusy() && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    if (plugin.Housing.IsInOwnPersonalDistrictOutside())
                    {
                        Stage = HousingAutoVisitStage.WalkingToEntrance;
                        StageMessage = "已抵达个人房庭院，正在寻路前往房屋入口...";
                        stageStartedUtc = nowUtc;
                        moveCommandIssued = false;
                        lastActionUtc = DateTime.MinValue;
                        break;
                    }

                    // 传送完毕超过 12 秒仍未在个人房所在住宅区或室内
                    if (elapsed >= 15.0)
                    {
                        Finish(false, "Lifestream (/li home) 未能抵达个人房所在住宅区，已安全中止保房。");
                    }
                }
                else if (elapsed > 120.0)
                {
                    Finish(false, "前往个人房传送超时（120秒），已安全中止。");
                }
                break;

            case HousingAutoVisitStage.WalkingToEntrance:
                if (plugin.Housing.IsInsideOwnPersonalHouse())
                {
                    StopVnav();
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = "已进入个人房室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                if (elapsed > 45.0)
                {
                    StopVnav();
                    Finish(false, "寻路前往个人房入口超时（45秒），已安全中止。");
                    break;
                }

                if (plugin.Condition[ConditionFlag.BetweenAreas])
                    break;

                var entrance = FindNearestHouseEntrance(out var dist);
                if (entrance == null)
                {
                    if (elapsed >= 8.0)
                        Finish(false, "庭院附近未找到可交互的房屋入口，请确认已设置个人房庭院传送点或 Lifestream 路径。");
                    break;
                }

                if (dist <= 3.3f)
                {
                    StopVnav();
                    Stage = HousingAutoVisitStage.InteractingEntrance;
                    StageMessage = "已到达个人房门口，正在交互并进入室内...";
                    stageStartedUtc = nowUtc;
                    lastActionUtc = DateTime.MinValue;
                    break;
                }

                if (!moveCommandIssued && (nowUtc - lastActionUtc).TotalSeconds >= 1.0)
                {
                    if (!IsVnavReady())
                    {
                        StageMessage = "等待 vnavmesh 导航网格就绪...";
                        break;
                    }

                    lastActionUtc = nowUtc;
                    moveCommandIssued = TryStartMoveTo(entrance.Position);
                    if (moveCommandIssued)
                        StageMessage = $"正在走向个人房入口（距离 {dist:F1}m）...";
                }
                else if (moveCommandIssued && !IsVnavRunning() && (nowUtc - lastActionUtc).TotalSeconds >= 2.0)
                {
                    // vnav 已停下但距离仍偏远，重试一次寻路
                    moveCommandIssued = false;
                }
                break;

            case HousingAutoVisitStage.InteractingEntrance:
                if (plugin.Housing.IsInsideOwnPersonalHouse() && !plugin.Condition[ConditionFlag.BetweenAreas])
                {
                    Stage = HousingAutoVisitStage.VerifyingIndoor;
                    StageMessage = "已进入个人房室内，正在确认重置 45 天倒计时...";
                    stageStartedUtc = nowUtc;
                    break;
                }

                if (elapsed > 25.0)
                {
                    Finish(false, "交互个人房入口超时（25秒），已安全中止。");
                    break;
                }

                if (plugin.Condition[ConditionFlag.BetweenAreas])
                    break;

                if ((nowUtc - lastActionUtc).TotalMilliseconds < 1100)
                    break;

                lastActionUtc = nowUtc;

                // 优先处理进屋确认框 SelectYesno / SelectString
                if (TryConfirmEnterHouseDialog())
                    break;

                var door = FindNearestHouseEntrance(out var doorDist);
                if (door != null && doorDist <= 5.0f)
                {
                    InteractWithObject(door);
                }
                break;

            case HousingAutoVisitStage.VerifyingIndoor:
                if (!plugin.Housing.IsInsideOwnPersonalHouse())
                {
                    if (elapsed > 6.0)
                        Finish(false, "未能确认进入个人房室内状态。");
                    break;
                }

                // 在室内停留 2.5 秒，确保服务器已确认进屋并完成本地打卡落盘
                if (elapsed >= 2.5)
                {
                    plugin.Housing.ForceScanNow();
                    Finish(true, "已成功进入个人房室内并重置 45 天保房倒计时！");
                }
                break;
        }
    }

    private void Finish(bool success, string message)
    {
        Stage = HousingAutoVisitStage.Idle;
        StageMessage = message;
        moveCommandIssued = false;
        StopMovement();

        plugin.Housing.RecordAutoVisitOutcome(success, message, markPersonalVisited: success);
        if (success)
        {
            plugin.ChatGui.Print($"[SubGuard] {message}");
            plugin.Log.Information("[SubGuard.HousingAutoVisit] {Msg}", message);
        }
        else
        {
            plugin.ChatGui.PrintError($"[SubGuard] {message}");
            plugin.Log.Warning("[SubGuard.HousingAutoVisit] {Msg}", message);
        }

        var cb = onCompletedCallback;
        onCompletedCallback = null;
        cb?.Invoke(success, message);
    }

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

            // 极少数情况弹出选项列表 SelectString（例如带私人房间/工坊等入口）
            var sel = plugin.GameGui.GetAddonByName<AddonSelectString>("SelectString");
            if (sel != null && sel->AtkUnitBase.IsVisible && sel->PopupMenu.PopupMenu.List != null)
            {
                var list = sel->PopupMenu.PopupMenu.List;
                var cnt = sel->PopupMenu.PopupMenu.EntryCount;
                for (var i = 0; i < cnt; i++)
                {
                    var entry = sel->PopupMenu.PopupMenu.EntryNames[i].Value;
                    if (entry == null) continue;
                    var text = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)entry) ?? string.Empty;
                    if (text.Contains("进入房屋", StringComparison.Ordinal)
                        || text.Contains("进入个人房屋", StringComparison.Ordinal)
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
        catch { return true; }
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
