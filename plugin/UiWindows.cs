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
    /// 正在自动回工房/收艇时的紧凑状态浮条，随时可点急停。
    /// </summary>
    private void DrawRunningOverlay()
    {
        if (plugin.Stage == AutoCollectStage.Idle)
            return;

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - 360f, viewport.WorkPos.Y + 90f), ImGuiCond.FirstUseEver);

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        if (ImGui.Begin("SubGuard 自动收艇中###SubGuardRunningOverlay", flags))
        {
            ImGui.TextColored(new Vector4(0.45f, 0.90f, 0.55f, 1.0f), plugin.StageMessage);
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

        // 时间范围筛选
        string[] ranges = ["全部", "今天", "近 7 天", "近 30 天"];
        int?[] rangeDays = [null, 0, 7, 30];
        for (var i = 0; i < ranges.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var active = earningsRangeIndex == i;
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.52f, 0.34f, 1.0f));
            if (ImGui.Button(ranges[i], new Vector2(68f, 26f)))
                earningsRangeIndex = i;
            if (active)
                ImGui.PopStyleColor();
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(plugin.Loot.IsRefreshingPrices);
        if (ImGui.Button(plugin.Loot.IsRefreshingPrices ? "查价中..." : "刷新板子价", new Vector2(96f, 26f)))
        {
            _ = plugin.Loot.RefreshRecentMarketPricesAsync(recentDays: 30);
        }
        ImGui.EndDisabled();

        if (!string.IsNullOrEmpty(plugin.Loot.LastPriceStatus))
        {
            ImGui.TextDisabled(plugin.Loot.LastPriceStatus);
        }

        var stats = plugin.Loot.ComputeStats(rangeDays[earningsRangeIndex]);

        ImGui.Spacing();
        var extSummary = stats.ExternalVoyageCount > 0 ? $" · 另 {stats.ExternalVoyageCount} 趟外部已收" : string.Empty;
        ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.35f, 1.0f),
            $"等价总收益：{stats.TotalGil:N0} Gil（本机 {stats.VoyageCount} 趟{extSummary} · 均趟 {stats.AvgPerVoyageGil:N0} Gil · 日均 {stats.AvgPerDayGil:N0} Gil）");
        ImGui.TextColored(new Vector4(0.55f, 0.88f, 0.65f, 1.0f),
            $"  • NPC 卖店产值：{stats.NpcTotalGil:N0} Gil    |    Universalis 板子估值：{stats.MarketTotalGil:N0} Gil");

        if (stats.VoyageCount == 0 && stats.ExternalVoyageCount == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped("当前时间范围内暂无产物记录。下次进入部队工房收取潜水艇时（无论手动还是 AutoRetainer 自动收艇），插件会自动捕获产物并同步到桌面端 SubGuardManager。");
            return;
        }

        ImGui.Spacing();
        if (ImGui.CollapsingHeader($"各潜水艇收益表现 ({stats.BySubmarine.Count})###SubEarningsBySub", ImGuiTreeNodeFlags.DefaultOpen))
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
        if (ImGui.CollapsingHeader($"高价值产物汇总 (Top {stats.TopItems.Count})###SubEarningsTopItems", ImGuiTreeNodeFlags.DefaultOpen))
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
        var voyages = plugin.Loot.GetVoyagesSnapshot();
        if (ImGui.CollapsingHeader($"最近收艇流水（显示前 30 趟 / 共 {voyages.Count} 趟）###SubEarningsRecent"))
        {
            foreach (var v in voyages.Take(30))
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds(v.RecordedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
                if (v.CollectedExternally)
                {
                    var oldRet = v.ReturnTimeUnix > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(v.ReturnTimeUnix).ToLocalTime().ToString("MM-dd HH:mm")
                        : "未知";
                    ImGui.TextColored(new Vector4(1.0f, 0.68f, 0.25f, 1.0f), $"[{dt}] {v.SubmarineName}  [他人/外部已收]");
                    ImGui.TextDisabled($"    原归航 {oldRet}，由他人或外部设备提前收取重派，本机未捕获产物（不计入均趟收益）");
                }
                else
                {
                    var routeTag = string.IsNullOrEmpty(v.Route) ? string.Empty : $" [{v.Route}]";
                    var itemsText = string.Join("、", v.Items.Select(i => $"{i.ItemName}{(i.IsHq ? "(HQ)" : "")}×{i.Count}"));
                    ImGui.TextColored(new Vector4(0.95f, 0.84f, 0.42f, 1.0f), $"[{dt}] {v.SubmarineName}{routeTag}  +{v.TotalGil:N0} Gil");
                    ImGui.TextDisabled($"    {itemsText}");
                }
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
