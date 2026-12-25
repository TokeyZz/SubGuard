using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace SubGuard;

public sealed class UiWindows
{
    private const string DesktopReleasesUrl = "https://github.com/TokeyZz/SubGuard/releases/latest";
    private const string GitHubRepoUrl = "https://github.com/TokeyZz/SubGuard";

    private readonly Plugin plugin;
    public bool MainWindowVisible;
    private int earningsRangeIndex; // 0=全部, 1=今天, 2=近7天, 3=近30天
    private bool confirmClearLoot;

    public UiWindows(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        DrawAlertPopup();
        DrawHousingAlertPopup();
        DrawRunningOverlay();
        if (MainWindowVisible)
            DrawMainWindow();
    }

    /// <summary>
    /// 游玩时归航常驻弹窗：无自动关闭定时器、无右上角关闭按钮，不点按钮绝对不消失。
    /// </summary>
    private void DrawAlertPopup()
    {
        if (!plugin.ShouldShowAlertPopup(out var readySubs))
            return;

        var viewport = ImGui.GetMainViewport();
        var initPos = new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - 460f, viewport.WorkPos.Y + 90f);
        ImGui.SetNextWindowPos(initPos, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(410f, 0f), new Vector2(540f, 520f));

        // 醒目暖金色边框，但不抢焦点 (NoFocusOnAppearing)，不折叠，无右上角关闭按钮
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(1.0f, 0.72f, 0.15f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(0.45f, 0.28f, 0.04f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(0.60f, 0.36f, 0.05f, 0.98f));

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        if (ImGui.Begin("潜水艇归航提醒###SubGuardAlertPopup", flags))
        {
            var title = plugin.IsTestAlertActive
                ? $"[测试预览] 有 {readySubs.Count} 艘潜水艇已归航！"
                : $"有 {readySubs.Count} 艘潜水艇已归航！";

            ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f), title);
            ImGui.Separator();

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var sub in readySubs.Take(8))
            {
                var overdueSec = Math.Max(0, now - sub.ReturnTime);
                var overdueText = FormatDuration(overdueSec);
                var charTag = string.IsNullOrEmpty(sub.WorldName)
                    ? sub.CharacterName
                    : $"{sub.CharacterName}@{sub.WorldName}";
                ImGui.BulletText($"{sub.SubmarineName} ({charTag}) - 已归航 {overdueText}");
            }

            if (readySubs.Count > 8)
                ImGui.TextDisabled($"……另有 {readySubs.Count - 8} 艘已归航");

            var remainSec = plugin.GetAutoCollectRemainingSeconds();
            if (remainSec.HasValue)
            {
                ImGui.Spacing();
                var autoText = plugin.IsTestAlertActive
                    ? $"[测试] 正式归航时 {plugin.Config.AlertAutoCollectMinutes} 分钟未点将自动回工房收艇"
                    : $"未操作将在 {FormatDuration(remainSec.Value)} 后自动回工房收艇";
                ImGui.TextColored(new Vector4(1.0f, 0.72f, 0.35f, 1.0f), autoText);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 按钮 1：一键回去收艇（绿色醒目）
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.56f, 0.28f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.36f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.12f, 0.45f, 0.22f, 1.0f));
            if (ImGui.Button("一键回去收艇", new Vector2(120f, 30f)))
            {
                plugin.StartAutoCollect(isColdStart: false);
            }
            ImGui.PopStyleColor(3);

            ImGui.SameLine();
            if (ImGui.Button($"延后{plugin.Config.SnoozeMinutes}分钟提醒", new Vector2(138f, 30f)))
            {
                plugin.SnoozeAlert();
            }

            ImGui.SameLine();
            if (ImGui.Button("取消本次自动收艇", new Vector2(138f, 30f)))
            {
                plugin.DismissCurrentAlert();
            }
        }
        ImGui.End();
        ImGui.PopStyleColor(3);
    }

    /// <summary>
    /// 模块 A：房屋到期/官方拆房预警游戏内弹窗（与潜水艇弹窗独立，不抢焦点）。
    /// </summary>
    private void DrawHousingAlertPopup()
    {
        if (!plugin.Housing.ShouldShowInGameReminder(out var warnings))
            return;

        var viewport = ImGui.GetMainViewport();
        var initPos = new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - 460f, viewport.WorkPos.Y + 260f);
        ImGui.SetNextWindowPos(initPos, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(410f, 0f), new Vector2(540f, 440f));

        var hasCritical = warnings.Any(w => w.Level == HousingAlertLevel.Critical);
        ImGui.PushStyleColor(ImGuiCol.Border, hasCritical
            ? new Vector4(0.95f, 0.34f, 0.36f, 0.96f)
            : new Vector4(0.96f, 0.68f, 0.22f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, hasCritical
            ? new Vector4(0.45f, 0.12f, 0.14f, 0.95f)
            : new Vector4(0.42f, 0.26f, 0.06f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, hasCritical
            ? new Vector4(0.58f, 0.16f, 0.18f, 0.98f)
            : new Vector4(0.55f, 0.34f, 0.08f, 0.98f));

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        if (ImGui.Begin("房屋防拆提醒###SubGuardHousingAlertPopup", flags))
        {
            var title = plugin.Housing.IsTestAlertActive
                ? $"[测试预览] 有 {warnings.Count} 处房屋需要进屋保房！"
                : $"有 {warnings.Count} 处房屋接近自动拆除期限！";
            ImGui.TextColored(hasCritical
                ? new Vector4(1.0f, 0.55f, 0.55f, 1.0f)
                : new Vector4(1.0f, 0.84f, 0.40f, 1.0f), title);
            ImGui.Separator();

            foreach (var w in warnings.Take(6))
            {
                var remText = w.DaysRemaining.HasValue ? $"剩余约 {w.DaysRemaining.Value:F1} 天" : "待确认";
                var tag = w.Estate.HasActiveOfficialNotice() ? "[官方拆房预警]" : "[本地进屋计时]";
                ImGui.BulletText($"{w.Estate.EstateTypeDisplay} · {w.Estate.AddressDisplay} ({w.CharacterDisplay}) — {remText} {tag}");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var canAutoVisitNow = plugin.Config.EnablePersonalHouseAutoVisit
                && warnings.Any(w => w.IsCurrentCharacter && w.Estate.EstateType == "Personal");
            if (canAutoVisitNow)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.56f, 0.28f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.36f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.12f, 0.45f, 0.22f, 1.0f));
                if (ImGui.Button("一键前往个人房保房", new Vector2(150f, 28f)))
                {
                    plugin.Housing.IsTestAlertActive = false;
                    plugin.HousingAutoVisit.StartAutoVisit(isManualTest: true);
                }
                ImGui.PopStyleColor(3);
                ImGui.SameLine();
            }

            if (ImGui.Button("打开任务情报 (Ctrl+U)", new Vector2(150f, 28f)))
                plugin.Housing.OpenTimersWindow();

            ImGui.SameLine();
            if (ImGui.Button("今天不再提醒", new Vector2(105f, 28f)))
                plugin.Housing.DismissReminderForToday();
        }
        ImGui.End();
        ImGui.PopStyleColor(3);
    }

    /// <summary>
    /// 正在自动回工房/收艇或自动保房时的紧凑状态浮条，随时可点急停。
    /// </summary>
    private void DrawRunningOverlay()
    {
        var subBusy = plugin.Stage != AutoCollectStage.Idle;
        var houseBusy = plugin.HousingAutoVisit.IsBusy;
        if (!subBusy && !houseBusy)
            return;

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - 360f, viewport.WorkPos.Y + 90f), ImGuiCond.FirstUseEver);

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        var winTitle = houseBusy && !subBusy
            ? "SubGuard 个人房自动保房中###SubGuardRunningOverlay"
            : "SubGuard 自动收艇中###SubGuardRunningOverlay";
        var statusMsg = houseBusy ? plugin.HousingAutoVisit.StageMessage : plugin.StageMessage;

        if (ImGui.Begin(winTitle, flags))
        {
            ImGui.TextColored(new Vector4(0.45f, 0.90f, 0.55f, 1.0f), statusMsg);
            ImGui.Spacing();

            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.72f, 0.18f, 0.18f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.24f, 0.24f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.58f, 0.14f, 0.14f, 1.0f));
            if (ImGui.Button("急停并交还控制权", new Vector2(160f, 28f)))
            {
                plugin.EmergencyStop("用户点击急停");
            }
            ImGui.PopStyleColor(3);
        }
        ImGui.End();
    }

    private void DrawMainWindow()
    {
        ImGui.SetNextWindowSize(new Vector2(540f, 480f), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("SubGuard 潜水艇自动管家 (/subguard)###SubGuardMain", ref MainWindowVisible))
        {
            ImGui.End();
            return;
        }

        if (ImGui.BeginTabBar("SubGuardMainTabs"))
        {
            if (ImGui.BeginTabItem("主控台"))
            {
                DrawControlTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("收益统计"))
            {
                DrawEarningsTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("房屋保房"))
            {
                DrawHousingTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("使用说明"))
            {
                DrawGuideTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    private void DrawControlTab()
    {
        // 顶部一键控制栏
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.56f, 0.28f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.36f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.12f, 0.45f, 0.22f, 1.0f));
        if (ImGui.Button("一键回去收艇", new Vector2(130f, 30f)))
            plugin.StartAutoCollect(isColdStart: false);
        ImGui.PopStyleColor(3);

        ImGui.SameLine();
        if (ImGui.Button("急停", new Vector2(70f, 30f)))
            plugin.EmergencyStop("用户点击急停");

        ImGui.SameLine();
        if (ImGui.Button("测试归航弹窗", new Vector2(115f, 30f)))
            plugin.IsTestAlertActive = true;

        ImGui.SameLine();
        if (ImGui.Button("同步 AR 数据", new Vector2(105f, 30f)))
        {
            plugin.SyncFromAutoRetainerConfig();
            plugin.GetHealthReport(forceRefresh: true);
        }

        ImGui.Spacing();
        ImGui.Text($"当前状态：{plugin.StageMessage}");

        // 依赖插件状态
        DrawPluginBadge("Lifestream", plugin.IsPluginLoaded("Lifestream"), required: true);
        ImGui.SameLine();
        DrawPluginBadge("vnavmesh", plugin.IsPluginLoaded("vnavmesh"), required: true);
        ImGui.SameLine();
        DrawPluginBadge("AutoRetainer", plugin.IsPluginLoaded("AutoRetainer"), required: false);
        ImGui.SameLine();
        DrawPluginBadge("DailyRoutines", plugin.IsPluginLoaded("DailyRoutines"), required: false);

        ImGui.Separator();

        // 依赖插件配置实时体检（只读，异常项引导到桌面端 SubGuardManager 离线一键修复）
        DrawConfigHealthSection();

        ImGui.Separator();

        // 潜水艇实时状态列表
        ImGui.TextColored(new Vector4(0.65f, 0.85f, 1.0f, 1.0f), "已记录的潜水艇状态（进一次部队工房即可自动同步）：");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (plugin.StateStore.Characters.Count == 0)
        {
            ImGui.TextWrapped("暂无潜水艇记录。请先进入一次部队工房（或安装并打开 AutoRetainer），插件会自动把 4 艘艇的精确归航时间写入本地 state.json，供游戏内和桌面右下角通知共用。");
        }
        else
        {
            foreach (var (_, ch) in plugin.StateStore.Characters)
            {
                var header = string.IsNullOrEmpty(ch.WorldName) ? ch.Name : $"{ch.Name} @ {ch.WorldName}";
                ImGui.TextColored(new Vector4(0.95f, 0.85f, 0.45f, 1.0f), header);
                foreach (var sub in ch.Submarines.OrderBy(s => s.Slot))
                {
                    if (sub.ReturnTime == 0)
                    {
                        ImGui.BulletText($"{sub.Name}（Lv.{sub.Rank}）：待派遣");
                    }
                    else if (sub.ReturnTime <= now)
                    {
                        var over = FormatDuration(now - sub.ReturnTime);
                        ImGui.TextColored(new Vector4(0.35f, 1.0f, 0.45f, 1.0f), $"  • {sub.Name}（Lv.{sub.Rank}）：已归航 {over}");
                    }
                    else
                    {
                        var left = FormatDuration(sub.ReturnTime - now);
                        var localRet = DateTimeOffset.FromUnixTimeSeconds(sub.ReturnTime).ToLocalTime().ToString("MM-dd HH:mm");
                        ImGui.BulletText($"{sub.Name}（Lv.{sub.Rank}）：剩余 {left}（预计 {localRet}）");
                    }

                    if (sub.ExternalCollectedDetectedAtUnix > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(new Vector4(1.0f, 0.68f, 0.25f, 1.0f), "[他人/外部已收]");
                        if (ImGui.IsItemHovered())
                        {
                            var oldRet = sub.ExternalCollectedReturnTime > 0
                                ? DateTimeOffset.FromUnixTimeSeconds(sub.ExternalCollectedReturnTime).ToLocalTime().ToString("MM-dd HH:mm")
                                : "未知";
                            var detAt = DateTimeOffset.FromUnixTimeSeconds(sub.ExternalCollectedDetectedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
                            ImGui.SetTooltip($"上次归航 ({oldRet}) 在外部/被他人提前收取并重派（于 {detAt} 进工房同步发现，本机未捕获该趟产物）。");
                        }
                    }
                }
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(new Vector4(0.65f, 0.85f, 1.0f, 1.0f), "提醒与自动化设置：");

        var changed = false;

        var enablePopup = plugin.Config.EnableInGamePopup;
        if (ImGui.Checkbox("有艇归航时在游戏内显示常驻弹窗（不点按钮不消失）", ref enablePopup))
        {
            plugin.Config.EnableInGamePopup = enablePopup;
            changed = true;
        }

        var hideInDuty = plugin.Config.HidePopupInCombatOrDuty;
        if (ImGui.Checkbox("战斗 / 副本 / 过场动画中暂隐弹窗（脱战出本后自动恢复）", ref hideInDuty))
        {
            plugin.Config.HidePopupInCombatOrDuty = hideInDuty;
            changed = true;
        }

        var snooze = plugin.Config.SnoozeMinutes;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.InputInt("「延后提醒」间隔（分钟）", ref snooze))
        {
            plugin.Config.SnoozeMinutes = Math.Clamp(snooze, 1, 720);
            changed = true;
        }

        var autoOnTimeout = plugin.Config.AutoCollectOnAlertTimeout;
        if (ImGui.Checkbox("弹窗超时未操作自动回去收艇（战斗/副本中自动等待出本）", ref autoOnTimeout))
        {
            plugin.Config.AutoCollectOnAlertTimeout = autoOnTimeout;
            changed = true;
        }

        var autoTimeoutMin = plugin.Config.AlertAutoCollectMinutes;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.InputInt("超时自动收艇时间（分钟）", ref autoTimeoutMin))
        {
            plugin.Config.AlertAutoCollectMinutes = Math.Clamp(autoTimeoutMin, 1, 720);
            changed = true;
        }

        var useAr = plugin.Config.UseAutoRetainer;
        if (ImGui.Checkbox("回工房后自动联动 AutoRetainer (/ays m e，收完自动 /ays m d)", ref useAr))
        {
            plugin.Config.UseAutoRetainer = useAr;
            changed = true;
        }

        var autoFuelConfirm = plugin.Config.AutoConfirmFuelPurchase;
        if (ImGui.Checkbox("自动确认工房补购青磷水的「是/否」弹窗（修补国服买油卡住）", ref autoFuelConfirm))
        {
            plugin.Config.AutoConfirmFuelPurchase = autoFuelConfirm;
            changed = true;
        }

        var extraCmd = plugin.Config.ExtraArriveCommand;
        ImGui.SetNextItemWidth(260f);
        if (ImGui.InputText("到达工房附加命令（可选）", ref extraCmd, 256))
        {
            plugin.Config.ExtraArriveCommand = extraCmd;
            changed = true;
        }

        var coldRun = plugin.Config.ColdStartAutoRun;
        if (ImGui.Checkbox("识别冷启动标记 (coldstart.flag) 并自动收艇", ref coldRun))
        {
            plugin.Config.ColdStartAutoRun = coldRun;
            changed = true;
        }

        var coldShutdown = plugin.Config.ColdStartShutdownAfterCollect;
        if (ImGui.Checkbox("冷启动收艇全部完成后自动退出游戏（平时手玩不会触发）", ref coldShutdown))
        {
            plugin.Config.ColdStartShutdownAfterCollect = coldShutdown;
            changed = true;
        }

        if (changed)
            plugin.SaveConfig();

        ImGui.Spacing();
        ImGui.TextDisabled($"同步状态文件：{plugin.StateFilePath}");
    }

    private void DrawEarningsTab()
    {
        var cfgChanged = false;
        var enableLoot = plugin.Config.EnableLootTracking;
        if (ImGui.Checkbox("自动记录收艇产物并折算等价金币", ref enableLoot))
        {
            plugin.Config.EnableLootTracking = enableLoot;
            cfgChanged = true;
        }

        ImGui.SameLine();
        var enableUni = plugin.Config.EnableUniversalisPricing;
        if (ImGui.Checkbox("非卖店材料查 Universalis 板子价", ref enableUni))
        {
            plugin.Config.EnableUniversalisPricing = enableUni;
            cfgChanged = true;
        }

        var worldOverride = plugin.Config.UniversalisWorldOverride;
        ImGui.SetNextItemWidth(170f);
        if (ImGui.InputText("Universalis 服务器/大区（留空=角色本服）", ref worldOverride, 64))
        {
            plugin.Config.UniversalisWorldOverride = worldOverride;
            cfgChanged = true;
        }

        if (cfgChanged)
            plugin.SaveConfig();

        ImGui.Separator();

        // 统一全景视图：取消按日期细分，仅提供曲线视野缩放
        string[] chartScopes = ["全部", "近 20 次", "近 10 次"];
        int?[] chartScopeCounts = [null, 20, 10];
        ImGui.TextDisabled("曲线视野：");
        for (var i = 0; i < chartScopes.Length; i++)
        {
            ImGui.SameLine();
            var active = earningsRangeIndex == i;
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.52f, 0.34f, 1.0f));
            if (ImGui.Button(chartScopes[i], new Vector2(68f, 24f)))
                earningsRangeIndex = i;
            if (active)
                ImGui.PopStyleColor();
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(plugin.Loot.IsRefreshingPrices);
        if (ImGui.Button(plugin.Loot.IsRefreshingPrices ? "查价中..." : "刷新板子价", new Vector2(92f, 24f)))
        {
            _ = plugin.Loot.RefreshRecentMarketPricesAsync(recentDays: 30);
        }
        ImGui.EndDisabled();

        if (!string.IsNullOrEmpty(plugin.Loot.LastPriceStatus))
        {
            ImGui.TextDisabled(plugin.Loot.LastPriceStatus);
        }

        var stats = plugin.Loot.ComputeStats(lastSessions: null);

        ImGui.Spacing();
        var extSummary = stats.ExternalSessionCount > 0 ? $" · 另 {stats.ExternalSessionCount} 次外部已收" : string.Empty;
        ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f),
            $"累计总收益：{stats.TotalGil:N0} Gil（共 {stats.SessionCount} 次收艇 / {stats.VoyageCount} 艘次{extSummary} · 每次均 {stats.AvgPerSessionGil:N0} Gil）");

        if (stats.LatestSession != null)
        {
            var latest = stats.LatestSession;
            var latestInfo = $"  • 最近一次 (#{latest.SessionIndex})：{latest.TotalGil:N0} Gil";
            if (latest.DeltaFromPrevPct.HasValue)
                latestInfo += $"  |  较上次 {(latest.DeltaFromPrevPct.Value >= 0 ? "+" : "")}{latest.DeltaFromPrevPct.Value:F1}%";
            if (latest.DeltaFromRecentAvgPct.HasValue)
                latestInfo += $"  |  较近5次均值 {(latest.DeltaFromRecentAvgPct.Value >= 0 ? "+" : "")}{latest.DeltaFromRecentAvgPct.Value:F1}%";
            var latestColor = !latest.DeltaFromRecentAvgPct.HasValue
                ? new Vector4(0.65f, 0.85f, 1.0f, 1.0f)
                : (latest.DeltaFromRecentAvgPct.Value >= 0
                    ? new Vector4(0.40f, 0.92f, 0.58f, 1.0f)
                    : new Vector4(0.98f, 0.54f, 0.44f, 1.0f));
            ImGui.TextColored(latestColor, latestInfo);
        }

        var bestText = stats.BestSession != null ? $"最高 {stats.BestSession.TotalGil:N0} (#{stats.BestSession.SessionIndex})" : "最高 0";
        var worstText = stats.WorstSession != null ? $"最低 {stats.WorstSession.TotalGil:N0} (#{stats.WorstSession.SessionIndex})" : "最低 0";
        ImGui.TextColored(new Vector4(0.62f, 0.78f, 0.95f, 1.0f),
            $"  • NPC 卖店：{stats.NpcTotalGil:N0}  |  板子估值：{stats.MarketTotalGil:N0}  |  {bestText} / {worstText}");

        if (stats.Sessions.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped("暂无产物记录。下次进入部队工房收取潜水艇时（无论手动还是 AutoRetainer 自动收艇），插件会自动捕获产物并生成按次数走势曲线与变化对比表。");
            return;
        }

        // 核心模块 1：原生 ImGui 每次收艇收益走势坐标曲线图
        ImGui.Spacing();
        var scopeIdx = Math.Clamp(earningsRangeIndex, 0, chartScopeCounts.Length - 1);
        DrawImGuiEarningsChart(stats, chartScopeCounts[scopeIdx]);

        // 核心模块 2：每次收艇收益与变化对比表格（倒序：最新在最上）
        ImGui.Spacing();
        if (ImGui.CollapsingHeader($"每次收艇收益与变化对比表（共 {stats.Sessions.Count} 次）###SubEarningsSessions", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("SessionCompareTable", 6, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("次序", ImGuiTableColumnFlags.WidthFixed, 40f);
                ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, 92f);
                ImGui.TableSetupColumn("艘数", ImGuiTableColumnFlags.WidthFixed, 56f);
                ImGui.TableSetupColumn("本次收益", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("较上次", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("较近5次均值", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableHeadersRow();

                foreach (var s in stats.Sessions.AsEnumerable().Reverse().Take(50))
                {
                    ImGui.TableNextRow();
                    var dt = DateTimeOffset.FromUnixTimeSeconds(s.StartedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");

                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"#{s.SessionIndex}");

                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(dt);

                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(s.IsPureExternal ? $"{s.ExternalSubCount}外" : (s.ExternalSubCount > 0 ? $"{s.LocalSubCount}+{s.ExternalSubCount}外" : $"{s.LocalSubCount}艘"));

                    ImGui.TableNextColumn();
                    if (s.IsPureExternal)
                        ImGui.TextColored(new Vector4(1.0f, 0.68f, 0.25f, 1.0f), "[他人/外部已收]");
                    else
                        ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f), $"{s.TotalGil:N0} Gil");

                    if (ImGui.IsItemHovered())
                    {
                        var lines = s.Voyages.Select(v => v.CollectedExternally
                            ? $"• {v.SubmarineName}：[他人/外部已收]"
                            : $"• {v.SubmarineName} [{v.Route}]：{v.TotalGil:N0} Gil");
                        ImGui.SetTooltip($"第 #{s.SessionIndex} 次 ({dt})\n{string.Join("\n", lines)}");
                    }

                    ImGui.TableNextColumn();
                    DrawImGuiDeltaCell(s.IsPureExternal ? null : s.DeltaFromPrevGil, s.IsPureExternal ? null : s.DeltaFromPrevPct, s.IsPureExternal ? "不计对比" : "首次");

                    ImGui.TableNextColumn();
                    DrawImGuiDeltaCell(s.IsPureExternal ? null : s.DeltaFromRecentAvgGil, s.IsPureExternal ? null : s.DeltaFromRecentAvgPct, s.IsPureExternal ? "不计均线" : "首次基准");
                }
                ImGui.EndTable();
            }
        }

        // 底部精简汇总：各艇累计表现 & 高价值产物 Top 榜（默认折叠保持一页清爽，随时可展开）
        ImGui.Spacing();
        if (ImGui.CollapsingHeader($"各潜水艇累计表现 ({stats.BySubmarine.Count})###SubEarningsBySub"))
        {
            if (ImGui.BeginTable("SubEarningsTable", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("潜水艇", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("趟数", ImGuiTableColumnFlags.WidthFixed, 92f);
                ImGui.TableSetupColumn("累计收益", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn("均趟收益", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableHeadersRow();

                foreach (var row in stats.BySubmarine)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{row.SubmarineName} ({row.CharacterDisplay})");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(row.ExternalCount > 0 ? $"{row.VoyageCount} (+{row.ExternalCount}外部)" : $"{row.VoyageCount}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f), $"{row.TotalGil:N0} Gil");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{row.AvgPerVoyageGil:N0} Gil");
                }
                ImGui.EndTable();
            }
        }

        ImGui.Spacing();
        if (ImGui.CollapsingHeader($"高价值产物汇总 (Top {stats.TopItems.Count})###SubEarningsTopItems"))
        {
            if (ImGui.BeginTable("TopItemsTable", 5, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("物品", ImGuiTableColumnFlags.WidthStretch, 1.7f);
                ImGui.TableSetupColumn("数量", ImGuiTableColumnFlags.WidthFixed, 52f);
                ImGui.TableSetupColumn("定价", ImGuiTableColumnFlags.WidthFixed, 46f);
                ImGui.TableSetupColumn("单价", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("合计价值", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableHeadersRow();

                foreach (var item in stats.TopItems)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(item.IsHq ? $"{item.ItemName} (HQ)" : item.ItemName);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"×{item.TotalCount:N0}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(
                        item.PriceSource == "MB" ? new Vector4(0.45f, 0.78f, 1.0f, 1.0f) : new Vector4(0.50f, 0.90f, 0.58f, 1.0f),
                        item.PriceSource == "MB" ? "板子" : "NPC");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{item.LatestUnitPrice:N0}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f), $"{item.TotalGil:N0} Gil");
                }
                ImGui.EndTable();
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        if (!confirmClearLoot)
        {
            if (ImGui.SmallButton("清空历史收益记录"))
                confirmClearLoot = true;
        }
        else
        {
            ImGui.TextColored(new Vector4(1.0f, 0.4f, 0.4f, 1.0f), "确认永久清空全部产物与收益记录？");
            ImGui.SameLine();
            if (ImGui.SmallButton("确认清空"))
            {
                plugin.Loot.ClearAllHistory();
                confirmClearLoot = false;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("取消"))
                confirmClearLoot = false;
        }
        ImGui.TextDisabled($"收益记录文件：{plugin.Loot.FilePath}");
    }

    private static void DrawImGuiDeltaCell(long? deltaGil, double? deltaPct, string emptyText)
    {
        if (!deltaGil.HasValue)
        {
            ImGui.TextDisabled(emptyText);
            return;
        }

        var d = deltaGil.Value;
        var sign = d > 0 ? "+" : (d < 0 ? "-" : "");
        var arrow = d > 0 ? "↑" : (d < 0 ? "↓" : "");
        var pctStr = deltaPct.HasValue ? $" ({(deltaPct.Value >= 0 ? "+" : "")}{deltaPct.Value:F1}%)" : string.Empty;
        var text = $"{arrow}{sign}{FormatShortGil(Math.Abs(d))}{pctStr}";
        var color = d > 0
            ? new Vector4(0.38f, 0.90f, 0.56f, 1.0f)
            : (d < 0 ? new Vector4(0.96f, 0.52f, 0.44f, 1.0f) : new Vector4(0.65f, 0.72f, 0.82f, 1.0f));
        ImGui.TextColored(color, text);
    }

    private static void DrawImGuiEarningsChart(LootSummaryStats stats, int? maxPoints)
    {
        var points = maxPoints.HasValue && stats.Sessions.Count > maxPoints.Value
            ? stats.Sessions.Skip(stats.Sessions.Count - maxPoints.Value).ToList()
            : stats.Sessions;
        if (points.Count == 0)
            return;

        var availW = Math.Max(320f, ImGui.GetContentRegionAvail().X);
        const float chartH = 185f;
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##SubGuardEarningsChart", new Vector2(availW, chartH));
        var hovered = ImGui.IsItemHovered();
        var mouse = ImGui.GetIO().MousePos;

        var dl = ImGui.GetWindowDrawList();
        var bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.07f, 0.09f, 0.13f, 0.96f));
        var borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.18f, 0.23f, 0.34f, 1.0f));
        var gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.16f, 0.21f, 0.30f, 0.85f));
        var axisTextCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.55f, 0.62f, 0.74f, 1.0f));
        var avgLineCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.65f, 1.0f, 0.80f));
        var lineCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.77f, 0.42f, 1.0f));
        var aboveCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.29f, 0.84f, 0.55f, 1.0f));
        var belowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.94f, 0.54f, 0.36f, 1.0f));
        var extCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.68f, 0.32f, 1.0f));

        dl.AddRectFilled(origin, origin + new Vector2(availW, chartH), bgCol, 8f);
        dl.AddRect(origin, origin + new Vector2(availW, chartH), borderCol, 8f);

        const float padL = 54f;
        const float padR = 16f;
        const float padT = 18f;
        const float padB = 28f;
        var plotW = Math.Max(40f, availW - padL - padR);
        var plotH = Math.Max(40f, chartH - padT - padB);

        var eff = points.Where(p => !p.IsPureExternal).ToList();
        var rawMax = eff.Count > 0 ? eff.Max(p => p.TotalGil) : 100_000L;
        if (rawMax <= 0) rawMax = 100_000L;
        var yMax = ComputeNiceMax(rawMax);
        var avgGil = eff.Count > 0 ? (long)Math.Round(eff.Average(p => (double)p.TotalGil)) : 0L;

        float MapY(long v) => origin.Y + padT + plotH * (1f - Math.Clamp((float)v / yMax, 0f, 1f));
        float MapX(int i) => points.Count == 1
            ? origin.X + padL + plotW * 0.5f
            : origin.X + padL + plotW * i / (points.Count - 1);

        // 水平网格线 & Y 轴刻度
        for (var i = 0; i <= 4; i++)
        {
            var val = yMax * i / 4;
            var y = MapY(val);
            dl.AddLine(new Vector2(origin.X + padL, y), new Vector2(origin.X + padL + plotW, y), gridCol, 1f);
            dl.AddText(new Vector2(origin.X + 6f, y - 7f), axisTextCol, FormatShortGil(val));
        }

        // 平均基准线
        if (avgGil > 0)
        {
            var ay = MapY(avgGil);
            for (var x = origin.X + padL; x < origin.X + padL + plotW; x += 10f)
            {
                var x2 = Math.Min(x + 5f, origin.X + padL + plotW);
                dl.AddLine(new Vector2(x, ay), new Vector2(x2, ay), avgLineCol, 1.3f);
            }
            dl.AddText(new Vector2(origin.X + padL + plotW - 76f, Math.Max(origin.Y + 3f, ay - 15f)), avgLineCol, $"均 {FormatShortGil(avgGil)}");
        }

        // 折线（仅连接有效收艇点）
        Vector2? prevPt = null;
        for (var i = 0; i < points.Count; i++)
        {
            var s = points[i];
            if (s.IsPureExternal) continue;
            var pt = new Vector2(MapX(i), MapY(s.TotalGil));
            if (prevPt.HasValue)
                dl.AddLine(prevPt.Value, pt, lineCol, 2.2f);
            prevPt = pt;
        }

        // 节点圆点 + X 轴标签 + 悬停探测
        var labelStep = Math.Max(1, (int)Math.Ceiling(points.Count / Math.Max(2f, plotW / 58f)));
        CollectSessionSummary? hoveredSession = null;
        var bestDist = 16f;

        for (var i = 0; i < points.Count; i++)
        {
            var s = points[i];
            var x = MapX(i);
            var y = s.IsPureExternal ? origin.Y + padT + plotH - 5f : MapY(s.TotalGil);
            var col = s.IsPureExternal ? extCol : (s.TotalGil >= avgGil ? aboveCol : belowCol);

            if (s.IsPureExternal)
                dl.AddCircle(new Vector2(x, y), 4.5f, col, 12, 1.8f);
            else
                dl.AddCircleFilled(new Vector2(x, y), 4.2f, col, 12);

            if (i % labelStep == 0 || i == points.Count - 1)
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds(s.StartedAtUnix).ToLocalTime().ToString("MM-dd");
                dl.AddText(new Vector2(Math.Clamp(x - 20f, origin.X + padL - 8f, origin.X + availW - 48f), origin.Y + padT + plotH + 6f), axisTextCol, $"#{s.SessionIndex} {dt}");
            }

            if (hovered)
            {
                var dist = Vector2.Distance(mouse, new Vector2(x, y));
                if (dist < bestDist)
                {
                    bestDist = dist;
                    hoveredSession = s;
                }
            }
        }

        if (hoveredSession != null)
        {
            var s = hoveredSession;
            var dt = DateTimeOffset.FromUnixTimeSeconds(s.StartedAtUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            ImGui.BeginTooltip();
            ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f), $"第 #{s.SessionIndex} 次收艇 · {dt}");
            if (s.IsPureExternal)
            {
                ImGui.TextColored(new Vector4(1.0f, 0.68f, 0.25f, 1.0f), "他人/外部已收（本机未捕获产物）");
            }
            else
            {
                ImGui.TextUnformatted($"本次收益：{s.TotalGil:N0} Gil（{s.LocalSubCount} 艘）");
                if (s.DeltaFromPrevPct.HasValue && s.DeltaFromPrevGil.HasValue)
                    ImGui.TextUnformatted($"较上次：{(s.DeltaFromPrevGil.Value >= 0 ? "+" : "")}{s.DeltaFromPrevGil.Value:N0} Gil ({(s.DeltaFromPrevPct.Value >= 0 ? "+" : "")}{s.DeltaFromPrevPct.Value:F1}%)");
                if (s.DeltaFromRecentAvgPct.HasValue && s.DeltaFromRecentAvgGil.HasValue)
                    ImGui.TextUnformatted($"较近 5 次均值：{(s.DeltaFromRecentAvgGil.Value >= 0 ? "+" : "")}{s.DeltaFromRecentAvgGil.Value:N0} Gil ({(s.DeltaFromRecentAvgPct.Value >= 0 ? "+" : "")}{s.DeltaFromRecentAvgPct.Value:F1}%)");
                foreach (var v in s.Voyages)
                    ImGui.TextDisabled(v.CollectedExternally ? $"  • {v.SubmarineName}：[外部已收]" : $"  • {v.SubmarineName} [{v.Route}]：{v.TotalGil:N0} Gil");
            }
            ImGui.EndTooltip();
        }
    }

    private static string FormatShortGil(long gil)
    {
        if (gil >= 100_000_000) return $"{gil / 100_000_000.0:F1}亿";
        if (gil >= 10_000)
        {
            var wan = gil / 10_000.0;
            return wan >= 100 ? $"{wan:F0}万" : $"{wan:F1}万";
        }
        if (gil >= 1000) return $"{gil / 1000.0:F1}k";
        return gil.ToString();
    }

    private static long ComputeNiceMax(long rawMax)
    {
        var padded = (long)Math.Ceiling(rawMax * 1.15);
        long[] steps = [10_000, 20_000, 50_000, 100_000, 200_000, 250_000, 500_000, 1_000_000, 2_000_000, 5_000_000];
        foreach (var step in steps)
        {
            if (padded <= step * 4)
                return ((padded + step - 1) / step) * step;
        }
        return ((padded + 999_999) / 1_000_000) * 1_000_000;
    }

    private void DrawHousingTab()
    {
        var cfgChanged = false;
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ===== 模块 A：房屋过期监控与双端提醒（完全独立，不依赖模块 B） =====
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.36f, 1.0f), "模块 A · 房屋保房监控与提醒（独立模块）");
        ImGui.Separator();

        var enableMon = plugin.Config.EnableHousingMonitor;
        if (ImGui.Checkbox("启用房屋保房状态监控与双端同步", ref enableMon))
        {
            plugin.Config.EnableHousingMonitor = enableMon;
            cfgChanged = true;
        }

        ImGui.SameLine();
        var enableRem = plugin.Config.EnableHousingInGameReminder;
        if (ImGui.Checkbox("到期前游戏内弹窗提醒", ref enableRem))
        {
            plugin.Config.EnableHousingInGameReminder = enableRem;
            cfgChanged = true;
        }

        var warnDays = plugin.Config.HousingWarnDays;
        ImGui.SetNextItemWidth(100f);
        if (ImGui.InputInt("提前提醒阈值（剩余 ≤ 天数，默认 20 天 = 满 25 天未进屋）", ref warnDays))
        {
            plugin.Config.HousingWarnDays = Math.Clamp(warnDays, 1, 44);
            cfgChanged = true;
        }

        if (ImGui.Button("刷新名下房产", new Vector2(110f, 26f)))
            plugin.Housing.ForceScanNow();
        ImGui.SameLine();
        ImGui.BeginDisabled(plugin.HousingAutoVisit.IsBusy);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.56f, 0.28f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.36f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.12f, 0.45f, 0.22f, 1.0f));
        if (ImGui.Button("一键进屋校准全部房屋", new Vector2(168f, 26f)))
            plugin.HousingAutoVisit.StartCalibrateAllHouses();
        ImGui.PopStyleColor(3);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("自动依次传送并走进名下所有有 45 天期限的房屋（个人房 + 部队房）室内，真实重置并校准精确到期时间（/sg calibrate）。");
        ImGui.SameLine();
        if (ImGui.Button("打开任务情报 (Ctrl+U)", new Vector2(150f, 26f)))
            plugin.Housing.OpenTimersWindow();
        ImGui.SameLine();
        if (ImGui.Button("测试弹窗", new Vector2(78f, 26f)))
            plugin.Housing.IsTestAlertActive = true;

        ImGui.Spacing();
        ImGui.TextDisabled("说明：FF14 满 30 天未进屋后官方才会在任务情报显示倒计时；此前由本机自动记录每次走进室内并倒数 45 天。");
        ImGui.Spacing();

        if (plugin.Housing.Store.Characters.Count == 0 || plugin.Housing.Store.Characters.Values.All(c => c.Estates.Count == 0))
        {
            ImGui.TextWrapped("暂未扫描到名下房屋。登录拥有个人房/部队房的角色后约 5 秒会自动识别，或点击上方「刷新名下房产」。");
        }
        else
        {
            foreach (var (charKey, ch) in plugin.Housing.Store.Characters)
            {
                if (ch.Estates.Count == 0) continue;
                var header = string.IsNullOrEmpty(ch.WorldName) ? ch.Name : $"{ch.Name} @ {ch.WorldName}";
                ImGui.TextColored(new Vector4(0.95f, 0.85f, 0.45f, 1.0f), header);

                foreach (var est in ch.Estates.Where(e => !e.EstateType.Equals("Shared", StringComparison.OrdinalIgnoreCase)))
                {
                    ImGui.PushID($"{charKey}_{est.EstateKey}");
                    var level = est.GetAlertLevel(nowUnix, plugin.Config.HousingWarnDays);
                    var rem = est.GetEstimatedDaysRemaining(nowUnix);

                    var statusCol = level switch
                    {
                        HousingAlertLevel.Critical => new Vector4(1.0f, 0.42f, 0.44f, 1.0f),
                        HousingAlertLevel.Warning => new Vector4(1.0f, 0.78f, 0.30f, 1.0f),
                        HousingAlertLevel.Normal => new Vector4(0.38f, 0.92f, 0.54f, 1.0f),
                        HousingAlertLevel.Paused => new Vector4(0.66f, 0.72f, 0.84f, 1.0f),
                        _ => new Vector4(0.55f, 0.78f, 1.0f, 1.0f)
                    };

                    string statusText;
                    if (est.DemolitionPaused)
                        statusText = "已标记官方暂停拆房";
                    else if (est.HasActiveOfficialNotice())
                        statusText = $"[官方拆房准备] 剩余约 {rem ?? 0:F1} 天";
                    else if (rem.HasValue)
                    {
                        var lastStr = DateTimeOffset.FromUnixTimeSeconds(est.LastVisitedInsideUnix).ToLocalTime().ToString("MM-dd HH:mm");
                        statusText = $"剩余约 {rem.Value:F1} 天（上次进屋 {lastStr}）";
                    }
                    else
                        statusText = "待首次进屋校准（进一次室内开始 45 天倒计时）";

                    ImGui.BulletText($"[{est.EstateTypeDisplay}] {est.AddressDisplay}");
                    ImGui.SameLine();
                    ImGui.TextColored(statusCol, $"— {statusText}");
                    if (est.HasActiveOfficialNotice() && !string.IsNullOrEmpty(est.OfficialNoticeText) && ImGui.IsItemHovered())
                        ImGui.SetTooltip($"捕获到的官方提示：{est.OfficialNoticeText}");

                    ImGui.Indent(16f);
                    if (ImGui.SmallButton("校准为今日已进屋"))
                        plugin.Housing.ManualCheckIn(charKey, est.EstateKey);
                    ImGui.SameLine();
                    if (ImGui.SmallButton(est.DemolitionPaused ? "恢复计时" : "标记官方暂停"))
                        plugin.Housing.TogglePauseDemolition(charKey, est.EstateKey);
                    ImGui.Unindent(16f);
                    ImGui.PopID();
                }
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // ===== 模块 B：个人房自动顺路保房（完全独立可选，关闭不影响模块 A） =====
        ImGui.TextColored(new Vector4(0.55f, 0.85f, 1.0f, 1.0f), "模块 B · 个人房自动顺路保房（独立实验模块 · 可随时单独关闭）");
        ImGui.TextDisabled("说明：关闭下方开关仅禁用自动传送进门，不影响上方房屋监控与双端过期提醒。部队房因日常自动收艇无需额外保房。");
        ImGui.Separator();

        var enableAutoVisit = plugin.Config.EnablePersonalHouseAutoVisit;
        if (ImGui.Checkbox("启用个人房自动顺路保房", ref enableAutoVisit))
        {
            plugin.Config.EnablePersonalHouseAutoVisit = enableAutoVisit;
            cfgChanged = true;
        }

        ImGui.BeginDisabled(!plugin.Config.EnablePersonalHouseAutoVisit);

        var afterDays = plugin.Config.PersonalHouseAutoVisitAfterDays;
        ImGui.SetNextItemWidth(100f);
        if (ImGui.InputInt("距上次进个人房满多少天触发自动保房（默认 25 天，早于官方 30 天短信）", ref afterDays))
        {
            plugin.Config.PersonalHouseAutoVisitAfterDays = Math.Clamp(afterDays, 1, 44);
            cfgChanged = true;
        }

        var onCold = plugin.Config.PersonalHouseAutoVisitOnColdStart;
        if (ImGui.Checkbox("冷启动收完艇后，自动顺路进个人房室内再退出游戏（推荐）", ref onCold))
        {
            plugin.Config.PersonalHouseAutoVisitOnColdStart = onCold;
            cfgChanged = true;
        }

        var onManual = plugin.Config.PersonalHouseAutoVisitOnManualCollect;
        if (ImGui.Checkbox("平时手玩收完艇后也自动顺路前往个人房（默认关闭，防打断游玩）", ref onManual))
        {
            plugin.Config.PersonalHouseAutoVisitOnManualCollect = onManual;
            cfgChanged = true;
        }

        ImGui.Spacing();
        ImGui.BeginDisabled(plugin.HousingAutoVisit.IsBusy);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.52f, 0.32f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.64f, 0.40f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.12f, 0.42f, 0.25f, 1.0f));
        if (ImGui.Button("一键进屋校准全部房屋 (/sg calibrate)", new Vector2(248f, 28f)))
            plugin.HousingAutoVisit.StartCalibrateAllHouses();
        ImGui.PopStyleColor(3);
        ImGui.SameLine();
        if (ImGui.Button("仅测个人房 (/sg house)", new Vector2(155f, 28f)))
            plugin.HousingAutoVisit.StartAutoVisit(isManualTest: true);
        ImGui.EndDisabled();

        if (plugin.HousingAutoVisit.IsBusy)
        {
            ImGui.SameLine();
            if (ImGui.Button("急停保房", new Vector2(86f, 28f)))
                plugin.HousingAutoVisit.EmergencyStop("用户手动急停保房");
        }

        ImGui.EndDisabled();

        ImGui.Spacing();
        if (plugin.HousingAutoVisit.IsBusy)
        {
            ImGui.TextColored(new Vector4(0.45f, 0.90f, 0.55f, 1.0f), $"当前保房进度：{plugin.HousingAutoVisit.StageMessage}");
        }
        else if (plugin.Housing.Store.LastAutoVisitAtUnix > 0)
        {
            var lastAvStr = DateTimeOffset.FromUnixTimeSeconds(plugin.Housing.Store.LastAutoVisitAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
            var avCol = plugin.Housing.Store.LastAutoVisitSuccess
                ? new Vector4(0.45f, 0.90f, 0.55f, 1.0f)
                : new Vector4(1.0f, 0.55f, 0.45f, 1.0f);
            ImGui.TextColored(avCol, $"最近自动保房 ({lastAvStr})：{plugin.Housing.Store.LastAutoVisitMessage}");
        }

        if (cfgChanged)
            plugin.SaveConfig();

        ImGui.Spacing();
        ImGui.TextDisabled($"房屋状态文件：{plugin.Housing.StateFilePath}");
    }

    private void DrawGuideTab()
    {
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.36f, 1.0f), "一、双端如何配合（游戏内插件 + 桌面端 SubGuardManager.exe）");
        ImGui.Separator();
        ImGui.TextWrapped("SubGuard 由「游戏内卫月插件」与「Windows 桌面管家 SubGuardManager.exe」协同组成，通过本地 state.json 和 coldstart.flag 自动接力，实现无论是否开着游戏都能全自动收艇：");
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.45f, 0.90f, 0.55f, 1.0f), "• 游戏内 SubGuard 插件（你在游戏里时负责）：");
        BulletWrapped("进工房自动读取内存同步 4 艘艇精确归航时间到 state.json。");
        BulletWrapped("有艇归航弹出常驻提醒窗（不点不消失；战斗/副本/过场动画中自动暂隐）。");
        BulletWrapped("点击「一键回去收艇」或超时未操作时，自动调用 /li ws 回工房并联动 AutoRetainer 收艇、补青磷水、修理、重派，收完自动 /ays m d 交还控制权。");
        BulletWrapped("识别到冷启动标记 (coldstart.flag) 时，自动在标题界面登录角色并收艇，收完自动安全退出游戏。");
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.45f, 0.78f, 1.0f, 1.0f), "• 桌面端 SubGuardManager.exe（你没开游戏时负责）：");
        BulletWrapped("开机极低占用静默后台运行（待机约 2MB 内存、0% CPU），可自由开关右下角托盘图标。");
        BulletWrapped("监测到归航时在屏幕右下角弹出不抢焦点的独立浮窗 + 柔和风铃音（无视系统通知静音）。");
        BulletWrapped("点击弹窗立即收艇或弹窗超时未点击时，写入 coldstart.flag，自动拉起 XIVLauncherCN 并点击「启动游戏」（兼容启动器自更新，遇到更新游戏自动安全跳过）。");
        BulletWrapped("游戏关闭后，可在桌面端【配置体检与修复】页一键初始化/修复 AutoRetainer 与启动器配置。");

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.36f, 1.0f), "二、下载配套桌面端 SubGuardManager.exe（冷启动 + 离线弹窗 + 一键修复）");
        ImGui.Separator();
        ImGui.TextWrapped("若需在未开 FF14 时接收右下角不抢焦点弹窗、归航超时自动冷启动收艇或一键初始化/修复插件配置，请下载配套桌面端安装包 SubGuardManager-Setup.exe：");
        ImGui.TextColored(new Vector4(0.45f, 0.78f, 1.0f, 1.0f), DesktopReleasesUrl);
        if (ImGui.Button("打开下载页面 (GitHub Releases)"))
            OpenExternalUrl(DesktopReleasesUrl);
        ImGui.SameLine();
        if (ImGui.Button("复制下载地址"))
        {
            ImGui.SetClipboardText(DesktopReleasesUrl);
            plugin.ChatGui.Print($"[SubGuard] 已复制桌面端下载地址：{DesktopReleasesUrl}");
        }
        ImGui.SameLine();
        if (ImGui.Button("项目主页"))
            OpenExternalUrl(GitHubRepoUrl);

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.36f, 1.0f), "三、常用斜杠命令速查");
        ImGui.Separator();
        BulletWrapped("/sg 或 /subguard — 打开 / 关闭本面板（含实时配置体检）");
        BulletWrapped("/sg collect — 立即一键回部队工房收艇，收完交还控制权");
        BulletWrapped("/sg stop — 急停并关闭 AutoRetainer / Lifestream 自动化");
        BulletWrapped("/sg test — 预览游戏内常驻归航提醒弹窗");

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.36f, 1.0f), "四、首次使用与维护要点");
        ImGui.Separator();
        BulletWrapped("必备依赖：Lifestream、vnavmesh、AutoRetainer（主控台顶部和配置体检会实时检测）。");
        BulletWrapped("部队房路径：在 /lifestream -> House Registration -> Free Company House 录入进门与进工房路径（仅需一次）。");
        BulletWrapped("配置异常修复：请先退出 FF14，再打开桌面「FF14 潜水艇管家」->【配置体检与修复】点「一键初始化 / 修复」。");
        BulletWrapped("青磷水与修理材：插件仅在工房自动化期间自动确认青磷水「是/否」弹窗，不干扰手玩；背包常备魔导机械修理材即可自动修艇。");
        ImGui.Spacing();
        ImGui.TextDisabled($"共享配置目录：{plugin.ConfigDir}");
    }

    private static void BulletWrapped(string text)
    {
        ImGui.Bullet();
        ImGui.TextWrapped(text);
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private void DrawConfigHealthSection()
    {
        var report = plugin.GetHealthReport();
        var headerColor = report.IssueCount == 0
            ? new Vector4(0.35f, 0.92f, 0.45f, 1.0f)
            : new Vector4(1.0f, 0.72f, 0.25f, 1.0f);
        var headerText = report.IssueCount == 0
            ? $"[正常] 配置体检：全部 {report.OkCount} 项核心配置健康###SubGuardHealthHeader"
            : $"[注意] 配置体检：发现 {report.IssueCount} 项待检查/修复（点击展开）###SubGuardHealthHeader";

        var flags = report.IssueCount > 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
        ImGui.PushStyleColor(ImGuiCol.Text, headerColor);
        var open = ImGui.CollapsingHeader(headerText, flags);
        ImGui.PopStyleColor();

        if (!open)
            return;

        if (ImGui.SmallButton("重新体检"))
            report = plugin.GetHealthReport(forceRefresh: true);
        ImGui.SameLine();
        ImGui.TextDisabled($"上次检测：{report.CheckedAtLocal:HH:mm:ss}（如需自动修复，请退游戏后在桌面 SubGuardManager 点一键修复）");

        foreach (var item in report.Items)
        {
            var (tag, col) = item.Level switch
            {
                HealthLevel.Ok => ("[正常]", new Vector4(0.35f, 0.92f, 0.45f, 1.0f)),
                HealthLevel.Warning => ("[提醒]", new Vector4(1.0f, 0.78f, 0.28f, 1.0f)),
                _ => ("[异常]", new Vector4(1.0f, 0.38f, 0.42f, 1.0f))
            };
            ImGui.TextColored(col, $"{tag} [{item.Category}] {item.Title}");
            ImGui.SameLine();
            ImGui.TextDisabled($"- {item.Detail}");
        }
    }

    private static void DrawPluginBadge(string name, bool loaded, bool required)
    {
        var color = loaded
            ? new Vector4(0.35f, 0.92f, 0.45f, 1.0f)
            : (required ? new Vector4(1.0f, 0.35f, 0.35f, 1.0f) : new Vector4(0.85f, 0.75f, 0.35f, 1.0f));
        var label = loaded ? $"[已加载] {name}" : (required ? $"[缺失] {name}" : $"[未装] {name}");
        ImGui.TextColored(color, label);
    }

    private static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds < 60) return $"{totalSeconds}秒";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}小时{ts.Minutes}分";
        return $"{ts.Minutes}分{ts.Seconds}秒";
    }
}
