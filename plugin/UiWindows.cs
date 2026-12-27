using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;

namespace SubGuard;

public sealed class UiWindows
{
    private const string DesktopReleasesUrl = "https://github.com/TokeyZz/SubGuard/releases/latest";
    private const string GitHubRepoUrl = "https://github.com/TokeyZz/SubGuard";

    private enum NavPage
    {
        Overview = 0,
        Housing = 1,
        Earnings = 2,
        Settings = 3,
        Guide = 4
    }

    // 统一深海暗色 + 暖金 + 翡翠绿配色板（与桌面端 SubGuardManager 视觉对齐）
    private static readonly Vector4 ColWinBg = new(0.075f, 0.090f, 0.125f, 0.97f);
    private static readonly Vector4 ColSidebarBg = new(0.055f, 0.067f, 0.096f, 1.00f);
    private static readonly Vector4 ColCardBg = new(0.102f, 0.122f, 0.168f, 1.00f);
    private static readonly Vector4 ColCardBgAlt = new(0.086f, 0.104f, 0.145f, 1.00f);
    private static readonly Vector4 ColCardBorder = new(0.165f, 0.200f, 0.275f, 1.00f);
    private static readonly Vector4 ColFrameBg = new(0.065f, 0.080f, 0.112f, 1.00f);
    private static readonly Vector4 ColFrameHover = new(0.125f, 0.152f, 0.212f, 1.00f);

    private static readonly Vector4 ColText = new(0.92f, 0.94f, 0.98f, 1.00f);
    private static readonly Vector4 ColMuted = new(0.55f, 0.61f, 0.72f, 1.00f);
    private static readonly Vector4 ColGold = new(0.96f, 0.77f, 0.38f, 1.00f);
    private static readonly Vector4 ColGreen = new(0.32f, 0.88f, 0.56f, 1.00f);
    private static readonly Vector4 ColBlue = new(0.42f, 0.75f, 0.98f, 1.00f);
    private static readonly Vector4 ColPurple = new(0.77f, 0.66f, 1.00f, 1.00f);
    private static readonly Vector4 ColAmber = new(0.98f, 0.70f, 0.28f, 1.00f);
    private static readonly Vector4 ColRed = new(0.96f, 0.44f, 0.48f, 1.00f);

    private static readonly Vector4 ColGreenBtn = new(0.15f, 0.54f, 0.31f, 1.00f);
    private static readonly Vector4 ColGreenHover = new(0.19f, 0.65f, 0.38f, 1.00f);
    private static readonly Vector4 ColGreenActive = new(0.12f, 0.44f, 0.25f, 1.00f);

    private static readonly Vector4 ColRedBtn = new(0.55f, 0.16f, 0.20f, 1.00f);
    private static readonly Vector4 ColRedHover = new(0.72f, 0.21f, 0.26f, 1.00f);
    private static readonly Vector4 ColRedActive = new(0.45f, 0.13f, 0.16f, 1.00f);

    private static readonly Vector4 ColSecBtn = new(0.145f, 0.175f, 0.245f, 1.00f);
    private static readonly Vector4 ColSecHover = new(0.195f, 0.235f, 0.325f, 1.00f);
    private static readonly Vector4 ColSecActive = new(0.120f, 0.145f, 0.205f, 1.00f);

    private static readonly Vector4 ColGreenBorder = new(0.20f, 0.54f, 0.34f, 0.95f);
    private static readonly Vector4 ColAmberBorder = new(0.54f, 0.40f, 0.17f, 0.95f);
    private static readonly Vector4 ColRedBorder = new(0.58f, 0.21f, 0.25f, 0.95f);

    private static readonly Vector4 ColPillGreenBg = new(0.10f, 0.24f, 0.16f, 1.00f);
    private static readonly Vector4 ColPillBlueBg = new(0.10f, 0.20f, 0.31f, 1.00f);
    private static readonly Vector4 ColPillPurpleBg = new(0.18f, 0.13f, 0.28f, 1.00f);
    private static readonly Vector4 ColPillAmberBg = new(0.27f, 0.20f, 0.09f, 1.00f);
    private static readonly Vector4 ColPillRedBg = new(0.29f, 0.12f, 0.14f, 1.00f);
    private static readonly Vector4 ColPillNeutralBg = new(0.14f, 0.17f, 0.24f, 1.00f);

    private readonly Plugin plugin;
    private readonly string versionTag;
    public bool MainWindowVisible;
    private NavPage currentPage = NavPage.Overview;
    private int earningsRangeIndex; // 0=全部, 1=近20次, 2=近10次
    private bool confirmClearLoot;

    public UiWindows(Plugin plugin)
    {
        this.plugin = plugin;
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        versionTag = v != null ? $"v{v.Major}.{v.Minor}.{v.Build}.{v.Revision}" : "v1.6";
    }

    public void Draw()
    {
        DrawAlertPopup();
        DrawHousingAlertPopup();
        DrawRunningOverlay();
        if (MainWindowVisible)
            DrawMainWindow();
    }

    #region Floating Popups & Running Overlay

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
        ImGui.SetNextWindowSizeConstraints(new Vector2(420f, 0f), new Vector2(540f, 520f));

        PushPopupStyle(new Vector4(0.95f, 0.72f, 0.20f, 0.95f), new Vector4(0.30f, 0.20f, 0.05f, 0.98f));

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        if (ImGui.Begin("潜水艇归航提醒###SubGuardAlertPopup", flags))
        {
            var title = plugin.IsTestAlertActive
                ? $"[测试预览] 全部 {readySubs.Count} 艘潜水艇已归航！"
                : $"全部 {readySubs.Count} 艘潜水艇已归航！";

            ImGui.TextColored(ColGold, title);
            ImGui.Spacing();

            DrawCard("AlertSubListCard", () =>
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (var sub in readySubs.Take(8))
                {
                    var overdueText = FormatDuration(Math.Max(0, now - sub.ReturnTime));
                    var charTag = string.IsNullOrEmpty(sub.WorldName)
                        ? sub.CharacterName
                        : $"{sub.CharacterName}@{sub.WorldName}";
                    DrawStatusDot(ColGreen);
                    ImGui.SameLine(0f, 6f);
                    ImGui.TextColored(ColText, sub.SubmarineName);
                    ImGui.SameLine(0f, 6f);
                    ImGui.TextColored(ColMuted, $"({charTag})");
                    ImGui.SameLine(0f, 8f);
                    ImGui.TextColored(ColGreen, $"已归航 {overdueText}");
                }

                if (readySubs.Count > 8)
                    ImGui.TextColored(ColMuted, $"……另有 {readySubs.Count - 8} 艘已归航");
            }, ColCardBgAlt, ColCardBorder);

            var remainSec = plugin.GetAutoCollectRemainingSeconds();
            if (remainSec.HasValue)
            {
                ImGui.Spacing();
                var autoText = plugin.IsTestAlertActive
                    ? $"[测试] 正式归航时 {plugin.Config.AlertAutoCollectMinutes} 分钟未点将自动回工房收艇"
                    : $"未操作将在 {FormatDuration(remainSec.Value)} 后自动回工房收艇";
                ImGui.TextColored(ColAmber, autoText);
            }

            ImGui.Spacing();

            if (DrawColoredButton("一键回去收艇", new Vector2(126f, 32f), ColGreenBtn, ColGreenHover, ColGreenActive))
                plugin.StartAutoCollect(isColdStart: false);

            ImGui.SameLine();
            if (DrawColoredButton($"延后{plugin.Config.SnoozeMinutes}分钟", new Vector2(124f, 32f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.SnoozeAlert();

            ImGui.SameLine();
            if (DrawColoredButton("取消本次自动收艇", new Vector2(138f, 32f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.DismissCurrentAlert();
        }
        ImGui.End();
        PopPopupStyle();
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
        ImGui.SetNextWindowSizeConstraints(new Vector2(420f, 0f), new Vector2(540f, 440f));

        var hasCritical = warnings.Any(w => w.Level == HousingAlertLevel.Critical);
        PushPopupStyle(
            hasCritical ? new Vector4(0.95f, 0.34f, 0.36f, 0.96f) : new Vector4(0.96f, 0.68f, 0.22f, 0.95f),
            hasCritical ? new Vector4(0.36f, 0.11f, 0.13f, 0.98f) : new Vector4(0.32f, 0.21f, 0.06f, 0.98f));

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        if (ImGui.Begin("房屋防拆提醒###SubGuardHousingAlertPopup", flags))
        {
            var title = plugin.Housing.IsTestAlertActive
                ? $"[测试预览] 有 {warnings.Count} 处房屋需要进屋保房！"
                : $"有 {warnings.Count} 处房屋接近自动拆除期限！";
            ImGui.TextColored(hasCritical ? ColRed : ColGold, title);
            ImGui.Spacing();

            DrawCard("AlertHouseListCard", () =>
            {
                foreach (var w in warnings.Take(6))
                {
                    var remText = w.DaysRemaining.HasValue ? $"剩余约 {w.DaysRemaining.Value:F1} 天" : "待确认";
                    var tag = w.Estate.HasActiveOfficialNotice() ? "官方拆房预警" : "本地进屋计时";
                    DrawStatusDot(w.Level == HousingAlertLevel.Critical ? ColRed : ColAmber);
                    ImGui.SameLine(0f, 6f);
                    ImGui.TextColored(ColText, $"{w.Estate.EstateTypeDisplay} · {w.Estate.AddressDisplay}");
                    ImGui.SameLine(0f, 6f);
                    ImGui.TextColored(w.Level == HousingAlertLevel.Critical ? ColRed : ColAmber, remText);
                    ImGui.SameLine(0f, 6f);
                    ImGui.TextColored(ColMuted, $"[{tag}]");
                }
            }, ColCardBgAlt, ColCardBorder);

            ImGui.Spacing();

            var canAutoVisitNow = plugin.Config.EnablePersonalHouseAutoVisit
                && warnings.Any(w => w.IsCurrentCharacter && w.Estate.EstateType == "Personal");
            if (canAutoVisitNow)
            {
                if (DrawColoredButton("一键前往个人房保房", new Vector2(150f, 30f), ColGreenBtn, ColGreenHover, ColGreenActive))
                {
                    plugin.Housing.IsTestAlertActive = false;
                    plugin.HousingAutoVisit.StartAutoVisit(isManualTest: true);
                }
                ImGui.SameLine();
            }

            if (DrawColoredButton("任务情报 (Ctrl+U)", new Vector2(138f, 30f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.Housing.OpenTimersWindow();

            ImGui.SameLine();
            if (DrawColoredButton("今天不再提醒", new Vector2(106f, 30f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.Housing.DismissReminderForToday();
        }
        ImGui.End();
        PopPopupStyle();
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
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - 380f, viewport.WorkPos.Y + 90f), ImGuiCond.FirstUseEver);

        PushPopupStyle(ColGreenBorder, new Vector4(0.08f, 0.22f, 0.14f, 0.98f));

        var flags = ImGuiWindowFlags.NoCollapse
                  | ImGuiWindowFlags.AlwaysAutoResize
                  | ImGuiWindowFlags.NoFocusOnAppearing;

        var winTitle = houseBusy && !subBusy
            ? "SubGuard 房屋自动保房/校准中###SubGuardRunningOverlay"
            : "SubGuard 自动收艇中###SubGuardRunningOverlay";
        var statusMsg = houseBusy ? plugin.HousingAutoVisit.StageMessage : plugin.StageMessage;

        if (ImGui.Begin(winTitle, flags))
        {
            ImGui.TextColored(ColGreen, statusMsg);
            ImGui.Spacing();

            if (DrawColoredButton("急停并交还控制权", new Vector2(168f, 30f), ColRedBtn, ColRedHover, ColRedActive))
                plugin.EmergencyStop("用户点击急停");
        }
        ImGui.End();
        PopPopupStyle();
    }

    #endregion

    #region Main Window (Left Sidebar + Right Content Cards)

    private void DrawMainWindow()
    {
        ImGui.SetNextWindowSize(new Vector2(740f, 540f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(640f, 440f), new Vector2(1280f, 960f));

        PushMainWindowStyle();

        var open = ImGui.Begin($"SubGuard 潜水艇与房屋管家 (/sg)###SubGuardMain", ref MainWindowVisible, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (open)
        {
            var avail = ImGui.GetContentRegionAvail();
            const float sidebarW = 148f;

            // ===== 左侧现代导航栏 =====
            ImGui.PushStyleColor(ImGuiCol.ChildBg, ColSidebarBg);
            ImGui.PushStyleColor(ImGuiCol.Border, ColCardBorder);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 12f));
            if (ImGui.BeginChild("SubGuardSidebar", new Vector2(sidebarW, avail.Y), true, ImGuiWindowFlags.NoScrollbar))
            {
                DrawSidebar();
            }
            ImGui.EndChild();
            ImGui.PopStyleVar();
            ImGui.PopStyleColor(2);

            ImGui.SameLine(0f, 10f);

            // ===== 右侧独立滚动内容区 =====
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(4f, 2f));
            if (ImGui.BeginChild("SubGuardContent", new Vector2(0f, avail.Y), false))
            {
                switch (currentPage)
                {
                    case NavPage.Overview:
                        DrawOverviewPage();
                        break;
                    case NavPage.Housing:
                        DrawHousingPage();
                        break;
                    case NavPage.Earnings:
                        DrawEarningsPage();
                        break;
                    case NavPage.Settings:
                        DrawSettingsPage();
                        break;
                    case NavPage.Guide:
                        DrawGuidePage();
                        break;
                }
            }
            ImGui.EndChild();
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
        }
        ImGui.End();

        PopMainWindowStyle();
    }

    private void DrawSidebar()
    {
        // 顶部品牌区
        ImGui.TextColored(ColGold, "SubGuard");
        ImGui.SameLine(0f, 6f);
        ImGui.TextColored(ColMuted, versionTag);
        ImGui.TextColored(ColMuted, "潜水艇与房屋管家");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var alertReadyCount = plugin.GetAlertReadySubmarines().Count;
        var readyCount = plugin.GetReadySubmarines().Count;
        var housingWarns = plugin.Housing.GetWarningEstates();
        var healthIssues = plugin.GetHealthReport().IssueCount;

        DrawNavItem(NavPage.Overview, "舰队概览", alertReadyCount > 0 ? ColGreen : (readyCount > 0 ? ColAmber : null));
        DrawNavItem(NavPage.Housing, "房屋保房", housingWarns.Count > 0
            ? (housingWarns.Any(w => w.Level == HousingAlertLevel.Critical) ? ColRed : ColAmber)
            : null);
        DrawNavItem(NavPage.Earnings, "收益统计", null);
        DrawNavItem(NavPage.Settings, "参数设置", healthIssues > 0 ? ColAmber : null);
        DrawNavItem(NavPage.Guide, "使用说明", null);

        // 底部紧凑运行状态卡
        var bottomH = 62f;
        var remY = ImGui.GetContentRegionAvail().Y;
        if (remY > bottomH + 6f)
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + remY - bottomH);

        DrawCard("SidebarStatus", () =>
        {
            var isBusy = plugin.Stage != AutoCollectStage.Idle || plugin.HousingAutoVisit.IsBusy;
            var dotCol = isBusy ? ColAmber : (readyCount > 0 ? ColGreen : ColBlue);
            var label = plugin.HousingAutoVisit.IsBusy ? "自动保房中"
                : (plugin.Stage != AutoCollectStage.Idle ? "自动收艇中"
                : (readyCount > 0 ? $"{readyCount} 艘已归航" : "监控运行中"));

            DrawStatusDot(dotCol);
            ImGui.SameLine(0f, 6f);
            ImGui.TextColored(ColText, label);

            var subLine = isBusy ? "可随时点急停" : (housingWarns.Count > 0 ? $"{housingWarns.Count} 处房需保房" : "状态正常");
            ImGui.TextColored(housingWarns.Count > 0 && !isBusy ? ColAmber : ColMuted, subLine);
        }, ColCardBgAlt, ColCardBorder, padX: 8f, padY: 7f);
    }

    private void DrawNavItem(NavPage page, string label, Vector4? dotColor)
    {
        var selected = currentPage == page;
        var w = ImGui.GetContentRegionAvail().X;
        var h = 34f;
        var pos = ImGui.GetCursorScreenPos();

        ImGui.PushID((int)page);
        var clicked = ImGui.InvisibleButton("##nav", new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        if (clicked)
            currentPage = page;

        var dl = ImGui.GetWindowDrawList();
        if (selected)
        {
            dl.AddRectFilled(pos, pos + new Vector2(w, h), ImGui.GetColorU32(new Vector4(0.135f, 0.170f, 0.245f, 1.0f)), 7f);
            dl.AddRectFilled(pos + new Vector2(0f, 7f), pos + new Vector2(3f, h - 7f), ImGui.GetColorU32(ColGold), 2f);
        }
        else if (hovered)
        {
            dl.AddRectFilled(pos, pos + new Vector2(w, h), ImGui.GetColorU32(new Vector4(0.105f, 0.130f, 0.188f, 1.0f)), 7f);
        }

        var textCol = selected ? ColText : (hovered ? new Vector4(0.84f, 0.88f, 0.95f, 1.0f) : ColMuted);
        var textY = pos.Y + (h - ImGui.GetTextLineHeight()) * 0.5f;
        dl.AddText(new Vector2(pos.X + 12f, textY), ImGui.GetColorU32(textCol), label);

        if (dotColor.HasValue)
        {
            dl.AddCircleFilled(new Vector2(pos.X + w - 12f, pos.Y + h * 0.5f), 3.6f, ImGui.GetColorU32(dotColor.Value));
        }

        ImGui.PopID();
        ImGui.Dummy(new Vector2(0f, 2f));
    }

    #endregion

    #region Page 1: 舰队概览

    private void DrawOverviewPage()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var readySubs = plugin.GetReadySubmarines();
        var alertReadySubs = plugin.GetAlertReadySubmarines();
        var allSubs = plugin.StateStore.Characters.Values.SelectMany(c => c.Submarines).ToList();
        var sailingSubs = allSubs.Where(s => s.ReturnTime > now).OrderBy(s => s.ReturnTime).ToList();
        var nextSub = sailingSubs.FirstOrDefault();
        var lastSub = sailingSubs.LastOrDefault();
        var isBusy = plugin.Stage != AutoCollectStage.Idle;

        // 1. Hero 顶部主状态与操作卡
        DrawCard("OverviewHero", () =>
        {
            string headline;
            Vector4 headlineCol;
            string subline;

            if (isBusy)
            {
                headline = "正在执行自动收艇流程";
                headlineCol = ColAmber;
                subline = plugin.StageMessage;
            }
            else if (alertReadySubs.Count > 0)
            {
                headline = $"全部 {alertReadySubs.Count} 艘潜水艇已归航，待收取";
                headlineCol = ColGreen;
                subline = "点击下方「一键回去收艇」即可自动传送回部队工房完成收取、修理与重派";
            }
            else if (readySubs.Count > 0 && lastSub != null)
            {
                headline = $"已有 {readySubs.Count} 艘归航 · 等待其余 {sailingSubs.Count} 艘返航后提醒";
                headlineCol = ColAmber;
                subline = $"最晚归航：{lastSub.Name}（剩余 {FormatDuration(lastSub.ReturnTime - now)} · 预计 {DateTimeOffset.FromUnixTimeSeconds(lastSub.ReturnTime).ToLocalTime():MM-dd HH:mm}）；也可提前点下方手动收艇";
            }
            else if (allSubs.Count > 0)
            {
                headline = $"全部 {allSubs.Count} 艘潜水艇航行正常";
                headlineCol = ColText;
                subline = nextSub != null
                    ? $"最近归航：{nextSub.Name}（剩余 {FormatDuration(nextSub.ReturnTime - now)} · 预计 {DateTimeOffset.FromUnixTimeSeconds(nextSub.ReturnTime).ToLocalTime():MM-dd HH:mm}）"
                    : "全部潜水艇待派遣";
            }
            else
            {
                headline = "等待首次同步潜水艇";
                headlineCol = ColBlue;
                subline = "进入一次部队工房（或点右侧同步 AR）即可自动同步 4 艘艇的精确归航时间";
            }

            ImGui.TextColored(headlineCol, headline);
            ImGui.TextColored(ColMuted, subline);
            ImGui.Spacing();

            if (DrawColoredButton("一键回去收艇", new Vector2(128f, 30f), ColGreenBtn, ColGreenHover, ColGreenActive))
                plugin.StartAutoCollect(isColdStart: false);

            ImGui.SameLine();
            if (DrawColoredButton("急停", new Vector2(68f, 30f),
                isBusy ? ColRedBtn : ColSecBtn,
                isBusy ? ColRedHover : ColSecHover,
                isBusy ? ColRedActive : ColSecActive))
            {
                plugin.EmergencyStop("用户点击急停");
            }

            ImGui.SameLine();
            if (DrawColoredButton("同步 AR 数据", new Vector2(104f, 30f), ColSecBtn, ColSecHover, ColSecActive))
            {
                plugin.SyncFromAutoRetainerConfig(forceReload: true);
                plugin.GetHealthReport(forceRefresh: true);
            }

            ImGui.SameLine();
            if (DrawColoredButton("测试归航弹窗", new Vector2(104f, 30f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.IsTestAlertActive = true;
        }, ColCardBg, alertReadySubs.Count > 0 ? ColGreenBorder : ((isBusy || readySubs.Count > 0) ? ColAmberBorder : ColCardBorder));

        ImGui.Spacing();

        // 2. 潜水艇 2x2 状态卡片区
        DrawSectionHeader("部队潜水艇实时状态");

        if (plugin.StateStore.Characters.Count == 0)
        {
            DrawCard("EmptySubCard", () =>
            {
                ImGui.TextColored(ColMuted, "暂无潜水艇记录。进入一次部队工房（或安装并打开 AutoRetainer），插件会自动写入 state.json 与桌面端实时共用。");
            }, ColCardBgAlt, ColCardBorder);
        }
        else
        {
            foreach (var (charKey, ch) in plugin.StateStore.Characters)
            {
                if (ch.Submarines.Count == 0) continue;
                var charHeader = string.IsNullOrEmpty(ch.WorldName) ? ch.Name : $"{ch.Name} @ {ch.WorldName}";
                ImGui.TextColored(ColGold, charHeader);
                ImGui.Spacing();

                var ordered = ch.Submarines.OrderBy(s => s.Slot).ToList();
                var availW = ImGui.GetContentRegionAvail().X;
                const float gap = 8f;
                var cardW = Math.Max(220f, (availW - gap) * 0.5f);

                for (var i = 0; i < ordered.Count; i += 2)
                {
                    var rowStartY = ImGui.GetCursorPosY();
                    var startX = ImGui.GetCursorPosX();

                    DrawSubmarineCard($"{charKey}_{ordered[i].Slot}", ordered[i], now, cardW);
                    var leftBottomY = ImGui.GetCursorPosY();

                    var rightBottomY = leftBottomY;
                    if (i + 1 < ordered.Count)
                    {
                        ImGui.SetCursorPos(new Vector2(startX + cardW + gap, rowStartY));
                        DrawSubmarineCard($"{charKey}_{ordered[i + 1].Slot}", ordered[i + 1], now, cardW);
                        rightBottomY = ImGui.GetCursorPosY();
                    }

                    ImGui.SetCursorPos(new Vector2(startX, Math.Max(leftBottomY, rightBottomY) + 8f));
                }
            }
        }

        // 3. 底部紧凑依赖插件 & 配置体检状态条
        DrawCard("OverviewDepsStrip", () =>
        {
            ImGui.TextColored(ColMuted, "核心依赖：");
            ImGui.SameLine();
            DrawPluginPill("Lifestream", plugin.IsPluginLoaded("Lifestream"), required: true);
            ImGui.SameLine(0f, 6f);
            DrawPluginPill("vnavmesh", plugin.IsPluginLoaded("vnavmesh"), required: true);
            ImGui.SameLine(0f, 6f);
            DrawPluginPill("AutoRetainer", plugin.IsPluginLoaded("AutoRetainer"), required: true);

            ImGui.Spacing();

            var report = plugin.GetHealthReport();
            if (report.IssueCount == 0)
            {
                DrawPillBadge($"配置体检 · 全部 {report.OkCount} 项健康", ColPillGreenBg, ColGreen);
            }
            else
            {
                DrawPillBadge($"配置体检 · 发现 {report.IssueCount} 项待检查", ColPillAmberBg, ColAmber);
                ImGui.SameLine(0f, 8f);
                if (ImGui.SmallButton("前往参数设置查看详情 →"))
                    currentPage = NavPage.Settings;
            }
        }, ColCardBgAlt, ColCardBorder, padX: 11f, padY: 9f);
    }

    private void DrawSubmarineCard(string id, SubmarineRecord sub, long now, float cardW)
    {
        var isIdle = sub.ReturnTime == 0;
        var isReady = sub.ReturnTime > 0 && sub.ReturnTime <= now;
        var isExternal = sub.ExternalCollectedDetectedAtUnix > 0;

        var border = isReady ? ColGreenBorder : (isExternal ? ColAmberBorder : ColCardBorder);
        var dotCol = isReady ? ColGreen : (isIdle ? ColMuted : ColBlue);

        DrawCardFixedWidth($"SubCard_{id}", cardW, () =>
        {
            DrawStatusDot(dotCol);
            ImGui.SameLine(0f, 6f);
            ImGui.TextColored(ColText, sub.Name);
            ImGui.SameLine(0f, 6f);
            DrawPillBadge(sub.Rank > 0 ? $"Lv.{sub.Rank}" : "未同步", ColPillNeutralBg, ColMuted);

            if (isExternal)
            {
                ImGui.SameLine(0f, 5f);
                DrawPillBadge("他人/外部已收", ColPillAmberBg, ColAmber);
                if (ImGui.IsItemHovered())
                {
                    var oldRet = sub.ExternalCollectedReturnTime > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(sub.ExternalCollectedReturnTime).ToLocalTime().ToString("MM-dd HH:mm")
                        : "未知";
                    var detAt = DateTimeOffset.FromUnixTimeSeconds(sub.ExternalCollectedDetectedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
                    ImGui.SetTooltip($"上次归航 ({oldRet}) 在外部/被他人提前收取并重派（于 {detAt} 进工房同步发现，本机未捕获该趟产物）。");
                }
            }

            ImGui.Spacing();

            if (isIdle)
            {
                ImGui.TextColored(ColMuted, "状态：待派遣");
                ImGui.TextColored(ColMuted, "预计归航：—");
            }
            else if (isReady)
            {
                ImGui.TextColored(ColGreen, $"已归航 {FormatDuration(now - sub.ReturnTime)}");
                var retStr = DateTimeOffset.FromUnixTimeSeconds(sub.ReturnTime).ToLocalTime().ToString("MM-dd HH:mm");
                ImGui.TextColored(ColMuted, $"归航时间：{retStr}");
            }
            else
            {
                ImGui.TextColored(ColText, $"剩余 {FormatDuration(sub.ReturnTime - now)}");
                var retStr = DateTimeOffset.FromUnixTimeSeconds(sub.ReturnTime).ToLocalTime().ToString("MM-dd HH:mm");
                ImGui.TextColored(ColMuted, $"预计归航：{retStr}");
            }
        }, ColCardBg, border, padX: 11f, padY: 9f);
    }

    #endregion

    #region Page 2: 房屋保房

    private void DrawHousingPage()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var warnings = plugin.Housing.GetWarningEstates();
        var hasCritical = warnings.Any(w => w.Level == HousingAlertLevel.Critical);
        var visibleEstates = plugin.Housing.Store.Characters
            .SelectMany(kv => kv.Value.Estates
                .Where(e => !e.EstateType.Equals("Shared", StringComparison.OrdinalIgnoreCase))
                .Select(e => (CharKey: kv.Key, Char: kv.Value, Estate: e)))
            .OrderBy(x => x.Estate.EstateType == "Personal" ? 0 : 1)
            .ToList();

        // 1. Hero 顶部操作卡
        DrawCard("HousingHero", () =>
        {
            string headline;
            Vector4 headlineCol;
            if (plugin.HousingAutoVisit.IsBusy)
            {
                headline = "正在执行房屋自动进屋/校准";
                headlineCol = ColAmber;
            }
            else if (warnings.Count > 0)
            {
                var earliest = warnings[0];
                headline = hasCritical
                    ? $"紧急：{earliest.Estate.EstateTypeDisplay}仅剩约 {earliest.DaysRemaining ?? 0:F1} 天！"
                    : $"有 {warnings.Count} 处房屋已进入防拆预警期";
                headlineCol = hasCritical ? ColRed : ColAmber;
            }
            else if (visibleEstates.Count > 0)
            {
                headline = $"共监控 {visibleEstates.Count} 处有期限房产 · 状态安全";
                headlineCol = ColGreen;
            }
            else
            {
                headline = "暂未扫描到名下房屋";
                headlineCol = ColBlue;
            }

            ImGui.TextColored(headlineCol, headline);
            var subDesc = plugin.HousingAutoVisit.IsBusy
                ? plugin.HousingAutoVisit.StageMessage
                : "仅个人房与部队房有 45 天期限（公寓与个人房间永久不过期）；满 25 天未进屋自动提醒/顺路保房，早于 30 天官方短信。";
            ImGui.TextColored(ColMuted, subDesc);
            ImGui.Spacing();

            ImGui.BeginDisabled(plugin.HousingAutoVisit.IsBusy);
            if (DrawColoredButton("一键进屋校准全部房屋", new Vector2(168f, 30f), ColGreenBtn, ColGreenHover, ColGreenActive))
                plugin.HousingAutoVisit.StartCalibrateAllHouses();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("自动依次传送并走进名下个人房与部队房室内完成真实打卡，一次性拉满精确 45 天倒计时（/sg calibrate）。");

            ImGui.SameLine();
            if (plugin.HousingAutoVisit.IsBusy)
            {
                if (DrawColoredButton("急停保房", new Vector2(82f, 30f), ColRedBtn, ColRedHover, ColRedActive))
                    plugin.HousingAutoVisit.EmergencyStop("用户手动急停保房");
                ImGui.SameLine();
            }

            if (DrawColoredButton("刷新房产", new Vector2(84f, 30f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.Housing.ForceScanNow();

            ImGui.SameLine();
            if (DrawColoredButton("任务情报 (Ctrl+U)", new Vector2(132f, 30f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.Housing.OpenTimersWindow();
        }, ColCardBg, hasCritical ? ColRedBorder : (warnings.Count > 0 ? ColAmberBorder : ColCardBorder));

        ImGui.Spacing();

        // 2. 房产卡片列表（模块 A）
        DrawSectionHeader("名下有拆房期限的房产");

        if (visibleEstates.Count == 0)
        {
            DrawCard("EmptyHouseCard", () =>
            {
                ImGui.TextColored(ColMuted, "暂未扫描到个人房或部队房。登录有房角色约 5 秒后自动识别，或点击上方「刷新房产」。");
            }, ColCardBgAlt, ColCardBorder);
        }
        else
        {
            foreach (var (charKey, ch, est) in visibleEstates)
            {
                var level = est.GetAlertLevel(nowUnix, plugin.Config.HousingWarnDays);
                var rem = est.GetEstimatedDaysRemaining(nowUnix);
                var border = level switch
                {
                    HousingAlertLevel.Critical => ColRedBorder,
                    HousingAlertLevel.Warning => ColAmberBorder,
                    _ => ColCardBorder
                };

                ImGui.PushID($"{charKey}_{est.EstateKey}");
                DrawCard($"EstateCard_{charKey}_{est.EstateKey}", () =>
                {
                    // 顶行：类型标签 + 地址 + 角色 + 剩余天数徽章
                    var isPersonal = est.EstateType == "Personal";
                    DrawPillBadge(est.EstateTypeDisplay, isPersonal ? ColPillPurpleBg : ColPillBlueBg, isPersonal ? ColPurple : ColBlue);
                    ImGui.SameLine(0f, 8f);
                    ImGui.TextColored(ColText, est.AddressDisplay);
                    ImGui.SameLine(0f, 8f);
                    var charTag = string.IsNullOrEmpty(ch.WorldName) ? ch.Name : $"{ch.Name}@{ch.WorldName}";
                    ImGui.TextColored(ColMuted, charTag);

                    var (stBg, stFg, stLabel) = level switch
                    {
                        HousingAlertLevel.Critical => (ColPillRedBg, ColRed, est.HasActiveOfficialNotice() ? $"官方预警 · 剩 {rem ?? 0:F1} 天" : $"紧急 · 剩 {rem ?? 0:F1} 天"),
                        HousingAlertLevel.Warning => (ColPillAmberBg, ColAmber, est.HasActiveOfficialNotice() ? $"官方预警 · 剩 {rem ?? 0:F1} 天" : $"需保房 · 剩 {rem ?? 0:F1} 天"),
                        HousingAlertLevel.Normal => (ColPillGreenBg, ColGreen, $"安全 · 剩 {rem ?? 45:F1} 天"),
                        HousingAlertLevel.Paused => (ColPillNeutralBg, ColMuted, "官方暂停拆房"),
                        _ => (ColPillBlueBg, ColBlue, "待进屋校准")
                    };
                    ImGui.SameLine(0f, 10f);
                    DrawPillBadge(stLabel, stBg, stFg);

                    // 中行：45 天彩色进度条
                    ImGui.Spacing();
                    var frac = rem.HasValue ? (float)Math.Clamp(rem.Value / EstateRecord.DemolitionCycleDays, 0.0, 1.0) : 0f;
                    var barCol = level switch
                    {
                        HousingAlertLevel.Critical => ColRed,
                        HousingAlertLevel.Warning => ColAmber,
                        HousingAlertLevel.Normal => ColGreen,
                        HousingAlertLevel.Paused => ColMuted,
                        _ => ColBlue
                    };
                    DrawProgressBar(frac, 6f, barCol);
                    ImGui.Spacing();

                    // 底行：时间详情 + 快捷校准/暂停按钮
                    if (est.HasActiveOfficialNotice())
                    {
                        var dt = DateTimeOffset.FromUnixTimeSeconds(est.OfficialDemolitionNoticeUnix).ToLocalTime().ToString("MM-dd HH:mm");
                        ImGui.TextColored(ColAmber, $"官方拆除准备通知 ({dt})：{est.OfficialNoticeText}");
                    }
                    else if (est.LastVisitedInsideUnix > 0)
                    {
                        var lastStr = DateTimeOffset.FromUnixTimeSeconds(est.LastVisitedInsideUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                        var expStr = DateTimeOffset.FromUnixTimeSeconds(est.LastVisitedInsideUnix + (long)(45 * 86400)).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                        ImGui.TextColored(ColMuted, $"上次进屋：{lastStr}  ·  预计拆房：{expStr}");
                    }
                    else
                    {
                        ImGui.TextColored(ColMuted, "尚未记录进屋时间：点击上方「一键进屋校准全部房屋」或手动进一次室内即可校准。");
                    }

                    if (ImGui.SmallButton("手动标为今日已进屋"))
                        plugin.Housing.ManualCheckIn(charKey, est.EstateKey);
                    ImGui.SameLine();
                    if (ImGui.SmallButton(est.DemolitionPaused ? "恢复倒计时" : "标记官方暂停拆房"))
                        plugin.Housing.TogglePauseDemolition(charKey, est.EstateKey);
                }, ColCardBg, border, padX: 12f, padY: 10f);
                ImGui.PopID();
                ImGui.Spacing();
            }
        }

        // 3. 模块 B 精简快捷卡片（详细天数配置统一收进「参数设置」）
        DrawCard("HousingAutoVisitCard", () =>
        {
            ImGui.TextColored(ColBlue, "个人房自动顺路保房");
            ImGui.SameLine(0f, 8f);
            DrawPillBadge("独立实验模块 · 可随时关闭", ColPillPurpleBg, ColPurple);
            ImGui.Spacing();

            var enableAutoVisit = plugin.Config.EnablePersonalHouseAutoVisit;
            if (ImGui.Checkbox($"启用自动顺路保房（满 {plugin.Config.PersonalHouseAutoVisitAfterDays} 天未进个人房时，冷启动收完艇顺路进门再退出）", ref enableAutoVisit))
            {
                plugin.Config.EnablePersonalHouseAutoVisit = enableAutoVisit;
                plugin.SaveConfig();
            }

            ImGui.Spacing();
            ImGui.BeginDisabled(plugin.HousingAutoVisit.IsBusy);
            if (DrawColoredButton("仅测个人房 (/sg house)", new Vector2(158f, 27f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.HousingAutoVisit.StartAutoVisit(isManualTest: true);
            ImGui.EndDisabled();

            ImGui.SameLine();
            if (DrawColoredButton("调整触发天数与细节 →", new Vector2(158f, 27f), ColSecBtn, ColSecHover, ColSecActive))
                currentPage = NavPage.Settings;

            if (plugin.Housing.Store.LastAutoVisitAtUnix > 0)
            {
                ImGui.Spacing();
                var lastAvStr = DateTimeOffset.FromUnixTimeSeconds(plugin.Housing.Store.LastAutoVisitAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
                ImGui.TextColored(
                    plugin.Housing.Store.LastAutoVisitSuccess ? ColGreen : ColAmber,
                    $"最近执行 ({lastAvStr})：{plugin.Housing.Store.LastAutoVisitMessage}");
            }
        }, ColCardBgAlt, ColCardBorder, padX: 12f, padY: 10f);
    }

    #endregion

    #region Page 3: 收益统计

    private void DrawEarningsPage()
    {
        var stats = plugin.Loot.ComputeStats(lastSessions: null);

        // 1. 顶部 3 栏 KPI 指标卡
        var availW = ImGui.GetContentRegionAvail().X;
        const float gap = 8f;
        var kpiW = Math.Max(140f, (availW - gap * 2f) / 3f);
        var rowY = ImGui.GetCursorPosY();
        var startX = ImGui.GetCursorPosX();

        DrawCardFixedWidth("KpiTotal", kpiW, () =>
        {
            ImGui.TextColored(ColMuted, "累计总收益");
            ImGui.TextColored(ColGold, $"{stats.TotalGil:N0} Gil");
            var ext = stats.ExternalSessionCount > 0 ? $" · {stats.ExternalSessionCount}外" : string.Empty;
            ImGui.TextColored(ColMuted, $"共 {stats.SessionCount} 次 / {stats.VoyageCount} 艘次{ext}");
        }, ColCardBg, ColCardBorder, padX: 10f, padY: 8f);
        var b1 = ImGui.GetCursorPosY();

        ImGui.SetCursorPos(new Vector2(startX + kpiW + gap, rowY));
        DrawCardFixedWidth("KpiAvg", kpiW, () =>
        {
            ImGui.TextColored(ColMuted, "每次平均收益");
            ImGui.TextColored(ColBlue, $"{stats.AvgPerSessionGil:N0} Gil");
            ImGui.TextColored(ColMuted, $"NPC {FormatShortGil(stats.NpcTotalGil)} · 板子 {FormatShortGil(stats.MarketTotalGil)}");
        }, ColCardBg, ColCardBorder, padX: 10f, padY: 8f);
        var b2 = ImGui.GetCursorPosY();

        ImGui.SetCursorPos(new Vector2(startX + (kpiW + gap) * 2f, rowY));
        DrawCardFixedWidth("KpiLatest", kpiW, () =>
        {
            var latest = stats.LatestSession;
            ImGui.TextColored(ColMuted, latest != null ? $"最近一次 (#{latest.SessionIndex})" : "最近一次");
            if (latest == null)
            {
                ImGui.TextColored(ColMuted, "暂无数据");
                ImGui.TextColored(ColMuted, "—");
            }
            else if (latest.IsPureExternal)
            {
                ImGui.TextColored(ColAmber, "他人/外部已收");
                ImGui.TextColored(ColMuted, "不计入均线对比");
            }
            else
            {
                ImGui.TextColored(ColText, $"{latest.TotalGil:N0} Gil");
                if (latest.DeltaFromRecentAvgPct.HasValue)
                {
                    var pct = latest.DeltaFromRecentAvgPct.Value;
                    ImGui.TextColored(pct >= 0 ? ColGreen : ColRed, $"较近5次均 {(pct >= 0 ? "+" : "")}{pct:F1}%");
                }
                else
                {
                    ImGui.TextColored(ColMuted, "首次收艇基准");
                }
            }
        }, ColCardBg, ColCardBorder, padX: 10f, padY: 8f);
        var b3 = ImGui.GetCursorPosY();

        ImGui.SetCursorPos(new Vector2(startX, Math.Max(b1, Math.Max(b2, b3)) + 8f));

        // 2. 工具栏 + 走势曲线图卡片
        string[] chartScopes = ["全部", "近 20 次", "近 10 次"];
        int?[] chartScopeCounts = [null, 20, 10];

        DrawCard("EarningsChartCard", () =>
        {
            ImGui.TextColored(ColText, "每次收艇收益走势");
            ImGui.SameLine(0f, 12f);
            for (var i = 0; i < chartScopes.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, 4f);
                var active = earningsRangeIndex == i;
                if (DrawColoredButton(chartScopes[i], new Vector2(62f, 24f),
                    active ? ColGreenBtn : ColSecBtn,
                    active ? ColGreenHover : ColSecHover,
                    active ? ColGreenActive : ColSecActive))
                {
                    earningsRangeIndex = i;
                }
            }

            ImGui.SameLine(0f, 10f);
            ImGui.BeginDisabled(plugin.Loot.IsRefreshingPrices);
            if (DrawColoredButton(plugin.Loot.IsRefreshingPrices ? "查价中..." : "刷新板子价", new Vector2(88f, 24f), ColSecBtn, ColSecHover, ColSecActive))
                _ = plugin.Loot.RefreshRecentMarketPricesAsync(recentDays: 30);
            ImGui.EndDisabled();

            if (!string.IsNullOrEmpty(plugin.Loot.LastPriceStatus))
            {
                ImGui.SameLine(0f, 8f);
                ImGui.TextColored(ColMuted, plugin.Loot.LastPriceStatus);
            }

            ImGui.Spacing();

            if (stats.Sessions.Count == 0)
            {
                ImGui.TextColored(ColMuted, "暂无产物记录。下次进部队工房收艇时会自动捕获产物并绘制每次走势曲线与变化对比表。");
            }
            else
            {
                var scopeIdx = Math.Clamp(earningsRangeIndex, 0, chartScopeCounts.Length - 1);
                DrawImGuiEarningsChart(stats, chartScopeCounts[scopeIdx]);
            }
        }, ColCardBg, ColCardBorder, padX: 12f, padY: 10f);

        if (stats.Sessions.Count == 0)
            return;

        ImGui.Spacing();

        // 3. 每次收艇变化对比表（注意：表格内自带 DrawList Channel，不包裹在 DrawCard 中）
        if (ImGui.CollapsingHeader($"每次收艇收益与变化对比表（共 {stats.Sessions.Count} 次）###SubEarningsSessions", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("SessionCompareTable", 6, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("次序", ImGuiTableColumnFlags.WidthFixed, 42f);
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
                        ImGui.TextColored(ColAmber, "[他人/外部已收]");
                    else
                        ImGui.TextColored(ColGold, $"{s.TotalGil:N0} Gil");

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
                    ImGui.TextColored(ColGold, $"{row.TotalGil:N0} Gil");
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
                    ImGui.TextColored(item.PriceSource == "MB" ? ColBlue : ColGreen, item.PriceSource == "MB" ? "板子" : "NPC");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{item.LatestUnitPrice:N0}");
                    ImGui.TableNextColumn();
                    ImGui.TextColored(ColGold, $"{item.TotalGil:N0} Gil");
                }
                ImGui.EndTable();
            }
        }
    }

    #endregion

    #region Page 4: 参数设置（将全部配置项统一归类整理）

    private void DrawSettingsPage()
    {
        var changed = false;

        // 卡片 1：潜水艇提醒与自动化
        DrawCard("SetSubmarineCard", () =>
        {
            ImGui.TextColored(ColGold, "潜水艇提醒与自动化");
            ImGui.Spacing();

            var enablePopup = plugin.Config.EnableInGamePopup;
            if (ImGui.Checkbox("有艇归航时在游戏内显示常驻弹窗（不点不消失）", ref enablePopup))
            {
                plugin.Config.EnableInGamePopup = enablePopup;
                changed = true;
            }

            var hideInDuty = plugin.Config.HidePopupInCombatOrDuty;
            if (ImGui.Checkbox("战斗 / 副本 / 过场动画中暂隐弹窗，脱战出本后自动恢复", ref hideInDuty))
            {
                plugin.Config.HidePopupInCombatOrDuty = hideInDuty;
                changed = true;
            }

            var autoOnTimeout = plugin.Config.AutoCollectOnAlertTimeout;
            if (ImGui.Checkbox("弹窗超时未操作自动回工房收艇", ref autoOnTimeout))
            {
                plugin.Config.AutoCollectOnAlertTimeout = autoOnTimeout;
                changed = true;
            }

            ImGui.Spacing();
            var snooze = plugin.Config.SnoozeMinutes;
            ImGui.SetNextItemWidth(96f);
            if (ImGui.InputInt("「延后提醒」时长（分钟）", ref snooze))
            {
                plugin.Config.SnoozeMinutes = Math.Clamp(snooze, 1, 720);
                changed = true;
            }

            var autoTimeoutMin = plugin.Config.AlertAutoCollectMinutes;
            ImGui.SetNextItemWidth(96f);
            if (ImGui.InputInt("超时自动收艇等待（分钟）", ref autoTimeoutMin))
            {
                plugin.Config.AlertAutoCollectMinutes = Math.Clamp(autoTimeoutMin, 1, 720);
                changed = true;
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var useAr = plugin.Config.UseAutoRetainer;
            if (ImGui.Checkbox("回工房后自动联动 AutoRetainer (/ays m e，收完 /ays m d)", ref useAr))
            {
                plugin.Config.UseAutoRetainer = useAr;
                changed = true;
            }

            var autoFuelConfirm = plugin.Config.AutoConfirmFuelPurchase;
            if (ImGui.Checkbox("自动确认工房补购青磷水「是/否」弹窗（防国服买油卡住）", ref autoFuelConfirm))
            {
                plugin.Config.AutoConfirmFuelPurchase = autoFuelConfirm;
                changed = true;
            }

            var coldRun = plugin.Config.ColdStartAutoRun;
            if (ImGui.Checkbox("识别冷启动标记 (coldstart.flag) 并自动选角收艇", ref coldRun))
            {
                plugin.Config.ColdStartAutoRun = coldRun;
                changed = true;
            }

            var coldShutdown = plugin.Config.ColdStartShutdownAfterCollect;
            if (ImGui.Checkbox("冷启动收艇全部完成后自动退出游戏（平时手玩不触发）", ref coldShutdown))
            {
                plugin.Config.ColdStartShutdownAfterCollect = coldShutdown;
                changed = true;
            }

            ImGui.Spacing();
            var extraCmd = plugin.Config.ExtraArriveCommand;
            ImGui.SetNextItemWidth(240f);
            if (ImGui.InputText("到达工房附加命令（可选）", ref extraCmd, 256))
            {
                plugin.Config.ExtraArriveCommand = extraCmd;
                changed = true;
            }
        }, ColCardBg, ColCardBorder);

        ImGui.Spacing();

        // 卡片 2：房屋监控与保房规则（模块 A + 模块 B 清晰分界）
        DrawCard("SetHousingCard", () =>
        {
            ImGui.TextColored(ColGreen, "房屋保房监控与自动顺路保房");
            ImGui.Spacing();

            var enableMon = plugin.Config.EnableHousingMonitor;
            if (ImGui.Checkbox("模块 A · 启用房屋保房状态监控与双端同步", ref enableMon))
            {
                plugin.Config.EnableHousingMonitor = enableMon;
                changed = true;
            }

            var enableRem = plugin.Config.EnableHousingInGameReminder;
            if (ImGui.Checkbox("模块 A · 到期前游戏内弹出防拆提醒窗", ref enableRem))
            {
                plugin.Config.EnableHousingInGameReminder = enableRem;
                changed = true;
            }

            var warnDays = plugin.Config.HousingWarnDays;
            ImGui.SetNextItemWidth(96f);
            if (ImGui.InputInt("提前提醒阈值（剩余 ≤ 天数，默认 20 天 = 满 25 天未进屋）", ref warnDays))
            {
                plugin.Config.HousingWarnDays = Math.Clamp(warnDays, 1, 44);
                changed = true;
            }

            if (DrawColoredButton("预览房屋防拆提醒窗", new Vector2(148f, 26f), ColSecBtn, ColSecHover, ColSecActive))
                plugin.Housing.IsTestAlertActive = true;

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var enableAutoVisit = plugin.Config.EnablePersonalHouseAutoVisit;
            if (ImGui.Checkbox("模块 B · 启用个人房自动顺路保房（可随时独立关闭）", ref enableAutoVisit))
            {
                plugin.Config.EnablePersonalHouseAutoVisit = enableAutoVisit;
                changed = true;
            }

            ImGui.BeginDisabled(!plugin.Config.EnablePersonalHouseAutoVisit);
            var afterDays = plugin.Config.PersonalHouseAutoVisitAfterDays;
            ImGui.SetNextItemWidth(96f);
            if (ImGui.InputInt("距上次进个人房满多少天自动保房（默认 25 天）", ref afterDays))
            {
                plugin.Config.PersonalHouseAutoVisitAfterDays = Math.Clamp(afterDays, 1, 44);
                changed = true;
            }

            var onCold = plugin.Config.PersonalHouseAutoVisitOnColdStart;
            if (ImGui.Checkbox("冷启动收完艇后顺路进个人房室内再退出游戏（推荐）", ref onCold))
            {
                plugin.Config.PersonalHouseAutoVisitOnColdStart = onCold;
                changed = true;
            }

            var onManual = plugin.Config.PersonalHouseAutoVisitOnManualCollect;
            if (ImGui.Checkbox("平时手玩收完艇后也自动顺路前往个人房（默认关闭）", ref onManual))
            {
                plugin.Config.PersonalHouseAutoVisitOnManualCollect = onManual;
                changed = true;
            }
            ImGui.EndDisabled();
        }, ColCardBg, ColCardBorder);

        ImGui.Spacing();

        // 卡片 3：收益统计与查价设置
        DrawCard("SetEarningsCard", () =>
        {
            ImGui.TextColored(ColBlue, "收益统计与 Universalis 查价");
            ImGui.Spacing();

            var enableLoot = plugin.Config.EnableLootTracking;
            if (ImGui.Checkbox("自动记录收艇产物并折算等价金币", ref enableLoot))
            {
                plugin.Config.EnableLootTracking = enableLoot;
                changed = true;
            }

            var enableUni = plugin.Config.EnableUniversalisPricing;
            if (ImGui.Checkbox("对非 NPC 卖店材料自动查询 Universalis 板子价", ref enableUni))
            {
                plugin.Config.EnableUniversalisPricing = enableUni;
                changed = true;
            }

            var worldOverride = plugin.Config.UniversalisWorldOverride;
            ImGui.SetNextItemWidth(180f);
            if (ImGui.InputText("Universalis 服务器/大区（留空=本服）", ref worldOverride, 64))
            {
                plugin.Config.UniversalisWorldOverride = worldOverride;
                changed = true;
            }

            ImGui.Spacing();
            if (!confirmClearLoot)
            {
                if (DrawColoredButton("清空历史收益记录", new Vector2(130f, 26f), ColSecBtn, ColSecHover, ColSecActive))
                    confirmClearLoot = true;
            }
            else
            {
                ImGui.TextColored(ColRed, "确认永久清空全部产物与收益记录？");
                ImGui.SameLine();
                if (DrawColoredButton("确认清空", new Vector2(82f, 24f), ColRedBtn, ColRedHover, ColRedActive))
                {
                    plugin.Loot.ClearAllHistory();
                    confirmClearLoot = false;
                }
                ImGui.SameLine();
                if (DrawColoredButton("取消", new Vector2(58f, 24f), ColSecBtn, ColSecHover, ColSecActive))
                    confirmClearLoot = false;
            }
        }, ColCardBg, ColCardBorder);

        ImGui.Spacing();

        // 卡片 4：配置体检详情与数据路径
        DrawCard("SetHealthCard", () =>
        {
            var report = plugin.GetHealthReport();
            ImGui.TextColored(report.IssueCount == 0 ? ColGreen : ColAmber,
                report.IssueCount == 0
                    ? $"配置体检 · 全部 {report.OkCount} 项核心配置健康"
                    : $"配置体检 · 发现 {report.IssueCount} 项待检查/修复");
            ImGui.SameLine(0f, 10f);
            if (ImGui.SmallButton("重新体检"))
                report = plugin.GetHealthReport(forceRefresh: true);

            ImGui.TextColored(ColMuted, $"上次检测：{report.CheckedAtLocal:HH:mm:ss}（如需自动修复，请退游戏后在桌面 SubGuardManager 点一键修复）");
            ImGui.Spacing();

            foreach (var item in report.Items)
            {
                var (tag, col) = item.Level switch
                {
                    HealthLevel.Ok => ("正常", ColGreen),
                    HealthLevel.Warning => ("提醒", ColAmber),
                    _ => ("异常", ColRed)
                };
                var bg = item.Level switch
                {
                    HealthLevel.Ok => ColPillGreenBg,
                    HealthLevel.Warning => ColPillAmberBg,
                    _ => ColPillRedBg
                };
                DrawPillBadge(tag, bg, col);
                ImGui.SameLine(0f, 6f);
                ImGui.TextColored(ColText, $"[{item.Category}] {item.Title}");
                ImGui.SameLine(0f, 6f);
                ImGui.TextColored(ColMuted, item.Detail);
            }

            ImGui.Spacing();
            ImGui.TextColored(ColMuted, $"配置与状态目录：{plugin.ConfigDir}");
        }, ColCardBgAlt, ColCardBorder);

        if (changed)
            plugin.SaveConfig();
    }

    #endregion

    #region Page 5: 使用说明

    private void DrawGuidePage()
    {
        DrawCard("GuideWorkflowCard", () =>
        {
            ImGui.TextColored(ColGold, "一、双端协同架构（游戏内插件 + 桌面端 SubGuardManager.exe）");
            ImGui.Spacing();
            ImGui.TextColored(ColGreen, "游戏内 SubGuard 插件（在线时负责）：");
            BulletWrapped("进工房自动同步 4 艘艇归航时间与产物收益，自动标记他人/外部提前收取。");
            BulletWrapped("归航弹出常驻提醒窗（副本/战斗自动暂隐），一键或超时联动 Lifestream + AutoRetainer 全自动收艇、买油与修理。");
            BulletWrapped("监控个人房/部队房 45 天防拆倒计时，支持 /sg calibrate 一键进屋校准与冷启动顺路保房。");
            ImGui.Spacing();
            ImGui.TextColored(ColBlue, "桌面端 SubGuardManager.exe（离线时负责）：");
            BulletWrapped("极低占用后台常驻（待机约 2MB 内存 / 0% CPU），支持一键 A 游精简插件模式。");
            BulletWrapped("未开游戏时右下角不抢焦点柔和提醒 + 超时自动冷启动收艇，收完自动安全退出游戏。");
        }, ColCardBg, ColCardBorder);

        ImGui.Spacing();

        DrawCard("GuideCmdsCard", () =>
        {
            ImGui.TextColored(ColGold, "二、常用斜杠命令速查");
            ImGui.Spacing();
            DrawCmdRow("/sg 或 /subguard", "打开 / 关闭主面板");
            DrawCmdRow("/sg collect", "立即一键回部队工房收艇，收完交还控制权");
            DrawCmdRow("/sg calibrate", "一键依次进入名下个人房与部队房室内完成 45 天精确校准");
            DrawCmdRow("/sg house", "单独测试自动传送并进入个人房保房");
            DrawCmdRow("/sg stop", "急停全部自动化（收艇与保房）并交还控制权");
            DrawCmdRow("/sg test", "预览游戏内归航提醒弹窗");
        }, ColCardBg, ColCardBorder);

        ImGui.Spacing();

        DrawCard("GuideDownloadCard", () =>
        {
            ImGui.TextColored(ColGold, "三、配套桌面端下载与项目地址");
            ImGui.Spacing();
            ImGui.TextColored(ColBlue, DesktopReleasesUrl);
            ImGui.Spacing();

            if (DrawColoredButton("打开 GitHub Releases", new Vector2(156f, 28f), ColGreenBtn, ColGreenHover, ColGreenActive))
                OpenExternalUrl(DesktopReleasesUrl);
            ImGui.SameLine();
            if (DrawColoredButton("复制下载地址", new Vector2(110f, 28f), ColSecBtn, ColSecHover, ColSecActive))
            {
                ImGui.SetClipboardText(DesktopReleasesUrl);
                plugin.ChatGui.Print($"[SubGuard] 已复制桌面端下载地址：{DesktopReleasesUrl}");
            }
            ImGui.SameLine();
            if (DrawColoredButton("项目主页", new Vector2(88f, 28f), ColSecBtn, ColSecHover, ColSecActive))
                OpenExternalUrl(GitHubRepoUrl);
        }, ColCardBgAlt, ColCardBorder);
    }

    private static void DrawCmdRow(string cmd, string desc)
    {
        DrawPillBadge(cmd, ColPillNeutralBg, ColGold);
        ImGui.SameLine(0f, 8f);
        ImGui.TextColored(ColText, desc);
    }

    #endregion

    #region Earnings Chart & Formatting Helpers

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
        var color = d > 0 ? ColGreen : (d < 0 ? ColRed : ColMuted);
        ImGui.TextColored(color, text);
    }

    private static void DrawImGuiEarningsChart(LootSummaryStats stats, int? maxPoints)
    {
        var points = maxPoints.HasValue && stats.Sessions.Count > maxPoints.Value
            ? stats.Sessions.Skip(stats.Sessions.Count - maxPoints.Value).ToList()
            : stats.Sessions;
        if (points.Count == 0)
            return;

        var availW = Math.Max(300f, ImGui.GetContentRegionAvail().X);
        const float chartH = 185f;
        var origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        ImGui.InvisibleButton("SubEarningsChartCanvas", new Vector2(availW, chartH));
        var hovered = ImGui.IsItemHovered();
        var mouse = ImGui.GetMousePos();

        var bgCol = ImGui.GetColorU32(new Vector4(0.065f, 0.080f, 0.115f, 1.0f));
        var borderCol = ImGui.GetColorU32(ColCardBorder);
        var gridCol = ImGui.GetColorU32(new Vector4(0.14f, 0.18f, 0.25f, 0.9f));
        var axisTextCol = ImGui.GetColorU32(ColMuted);
        var avgLineCol = ImGui.GetColorU32(ColBlue);
        var lineCol = ImGui.GetColorU32(ColGold);
        var aboveCol = ImGui.GetColorU32(ColGreen);
        var belowCol = ImGui.GetColorU32(new Vector4(0.96f, 0.54f, 0.36f, 1.0f));
        var extCol = ImGui.GetColorU32(ColAmber);

        dl.AddRectFilled(origin, origin + new Vector2(availW, chartH), bgCol, 8f);
        dl.AddRect(origin, origin + new Vector2(availW, chartH), borderCol, 8f);

        const float padL = 54f, padR = 16f, padT = 16f, padB = 26f;
        var plotW = Math.Max(40f, availW - padL - padR);
        var plotH = Math.Max(40f, chartH - padT - padB);

        var rawMax = Math.Max(10_000L, points.Max(p => p.TotalGil));
        var avgGil = stats.AvgPerSessionGil;
        var niceMax = ComputeNiceMax(Math.Max(rawMax, avgGil));

        float MapX(int idx) => points.Count <= 1
            ? origin.X + padL + plotW * 0.5f
            : origin.X + padL + (plotW * idx / (points.Count - 1));

        float MapY(long gil) => origin.Y + padT + plotH * (1f - Math.Clamp((float)gil / niceMax, 0f, 1f));

        for (var g = 0; g <= 4; g++)
        {
            var val = niceMax * g / 4;
            var y = MapY(val);
            dl.AddLine(new Vector2(origin.X + padL, y), new Vector2(origin.X + padL + plotW, y), gridCol, 1f);
            dl.AddText(new Vector2(origin.X + 6f, y - 7f), axisTextCol, FormatShortGil(val));
        }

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
            ImGui.TextColored(ColGold, $"第 #{s.SessionIndex} 次收艇 · {dt}");
            if (s.IsPureExternal)
            {
                ImGui.TextColored(ColAmber, "他人/外部已收（本机未捕获产物）");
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

    #endregion

    #region Modern ImGui Drawing Primitives

    private static void PushMainWindowStyle()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 9f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 12f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 5f));

        ImGui.PushStyleColor(ImGuiCol.WindowBg, ColWinBg);
        ImGui.PushStyleColor(ImGuiCol.Border, ColCardBorder);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(0.055f, 0.068f, 0.098f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(0.075f, 0.092f, 0.132f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, ColFrameBg);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, ColFrameHover);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.16f, 0.20f, 0.28f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, ColGreen);
        ImGui.PushStyleColor(ImGuiCol.Button, ColSecBtn);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ColSecHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ColSecActive);
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.13f, 0.16f, 0.23f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.17f, 0.21f, 0.30f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.15f, 0.19f, 0.27f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.Separator, ColCardBorder);
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg, new Vector4(0.11f, 0.14f, 0.20f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.TableRowBgAlt, new Vector4(0.09f, 0.11f, 0.16f, 0.65f));
    }

    private static void PopMainWindowStyle()
    {
        ImGui.PopStyleColor(17);
        ImGui.PopStyleVar(7);
    }

    private static void PushPopupStyle(Vector4 borderCol, Vector4 titleBg)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 6f));

        ImGui.PushStyleColor(ImGuiCol.WindowBg, ColWinBg);
        ImGui.PushStyleColor(ImGuiCol.Border, borderCol);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, titleBg);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, titleBg);
    }

    private static void PopPopupStyle()
    {
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar(4);
    }

    private static void DrawSectionHeader(string title)
    {
        ImGui.TextColored(new Vector4(0.62f, 0.70f, 0.84f, 1.0f), title);
        ImGui.Dummy(new Vector2(0f, 2f));
    }

    /// <summary>
    /// 使用 DrawList 双通道绘制自适配高度的圆角卡片容器（无嵌套滚动条、自动贴合内容高度）。
    /// 注意：不要把 ImGui.BeginTable 放进此卡片内。
    /// </summary>
    private static void DrawCard(string id, Action drawContent, Vector4 bg, Vector4 border, float padX = 13f, float padY = 11f)
    {
        var availW = Math.Max(60f, ImGui.GetContentRegionAvail().X);
        DrawCardFixedWidth(id, availW, drawContent, bg, border, padX, padY);
    }

    private static void DrawCardFixedWidth(string id, float width, Action drawContent, Vector4 bg, Vector4 border, float padX = 13f, float padY = 11f)
    {
        var dl = ImGui.GetWindowDrawList();
        var startScreen = ImGui.GetCursorScreenPos();
        var startLocal = ImGui.GetCursorPos();

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);

        ImGui.PushID(id);
        ImGui.SetCursorPos(new Vector2(startLocal.X + padX, startLocal.Y + padY));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(startLocal.X + width - padX);
        drawContent();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.PopID();

        var contentMax = ImGui.GetItemRectMax();
        var cardMax = new Vector2(startScreen.X + width, Math.Max(contentMax.Y + padY, startScreen.Y + padY * 2f + 4f));

        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(startScreen, cardMax, ImGui.GetColorU32(bg), 9f);
        dl.AddRect(startScreen, cardMax, ImGui.GetColorU32(border), 9f, ImDrawFlags.None, 1f);
        dl.ChannelsMerge();

        var cardH = cardMax.Y - startScreen.Y;
        ImGui.SetCursorPos(new Vector2(startLocal.X, startLocal.Y + cardH));
        ImGui.Dummy(Vector2.Zero);
    }

    private static void DrawPillBadge(string text, Vector4 bg, Vector4 fg)
    {
        var textSize = ImGui.CalcTextSize(text);
        const float padX = 7f;
        const float padY = 2f;
        var pillSize = new Vector2(textSize.X + padX * 2f, textSize.Y + padY * 2f);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, pos + pillSize, ImGui.GetColorU32(bg), 5f);
        dl.AddText(pos + new Vector2(padX, padY), ImGui.GetColorU32(fg), text);
        ImGui.Dummy(pillSize);
    }

    private static void DrawStatusDot(Vector4 col)
    {
        var lineH = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircleFilled(new Vector2(pos.X + 4.5f, pos.Y + lineH * 0.5f), 4.0f, ImGui.GetColorU32(col));
        ImGui.Dummy(new Vector2(9f, lineH));
    }

    private static void DrawProgressBar(float fraction, float height, Vector4 fillCol)
    {
        var w = Math.Max(40f, ImGui.GetContentRegionAvail().X - 12f);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var radius = height * 0.5f;

        dl.AddRectFilled(pos, pos + new Vector2(w, height), ImGui.GetColorU32(new Vector4(0.14f, 0.17f, 0.24f, 1.0f)), radius);
        var fillW = w * Math.Clamp(fraction, 0f, 1f);
        if (fillW > 1f)
            dl.AddRectFilled(pos, pos + new Vector2(Math.Max(height, fillW), height), ImGui.GetColorU32(fillCol), radius);
        ImGui.Dummy(new Vector2(w, height));
    }

    private static bool DrawColoredButton(string label, Vector2 size, Vector4 bg, Vector4 hover, Vector4 active)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, bg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, active);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    private static void DrawPluginPill(string name, bool loaded, bool required)
    {
        var bg = loaded ? ColPillGreenBg : (required ? ColPillRedBg : ColPillAmberBg);
        var fg = loaded ? ColGreen : (required ? ColRed : ColAmber);
        var label = loaded ? $"{name} · 已加载" : (required ? $"{name} · 缺失" : $"{name} · 未装");
        DrawPillBadge(label, bg, fg);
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

    private static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds < 60) return $"{totalSeconds}秒";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}小时{ts.Minutes}分";
        return $"{ts.Minutes}分{ts.Seconds}秒";
    }

    #endregion
}
