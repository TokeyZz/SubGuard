using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using Line = System.Windows.Shapes.Line;
using Ellipse = System.Windows.Shapes.Ellipse;
using Polyline = System.Windows.Shapes.Polyline;
using Polygon = System.Windows.Shapes.Polygon;

namespace SubGuardManager;

public sealed class SubCardModel : INotifyPropertyChanged
{
    private string key = string.Empty;
    private string character = string.Empty;
    private string name = string.Empty;
    private string rank = string.Empty;
    private string status = string.Empty;
    private string returnTimeLabel = string.Empty;
    private MediaBrush dotBrush = new SolidColorBrush(MediaColor.FromRgb(94, 181, 247));
    private MediaBrush statusBrush = new SolidColorBrush(MediaColor.FromRgb(220, 228, 242));
    private MediaBrush cardBorderBrush = new SolidColorBrush(MediaColor.FromRgb(37, 45, 63));
    private Visibility externalBadgeVisibility = Visibility.Collapsed;
    private string externalTooltip = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get => key; set => key = value; }
    public string Character { get => character; set => SetField(ref character, value, nameof(Character)); }
    public string Name { get => name; set => SetField(ref name, value, nameof(Name)); }
    public string Rank { get => rank; set => SetField(ref rank, value, nameof(Rank)); }
    public string Status { get => status; set => SetField(ref status, value, nameof(Status)); }
    public string ReturnTimeLabel { get => returnTimeLabel; set => SetField(ref returnTimeLabel, value, nameof(ReturnTimeLabel)); }
    public MediaBrush DotBrush { get => dotBrush; set => SetField(ref dotBrush, value, nameof(DotBrush)); }
    public MediaBrush StatusBrush { get => statusBrush; set => SetField(ref statusBrush, value, nameof(StatusBrush)); }
    public MediaBrush CardBorderBrush { get => cardBorderBrush; set => SetField(ref cardBorderBrush, value, nameof(CardBorderBrush)); }
    public Visibility ExternalBadgeVisibility { get => externalBadgeVisibility; set => SetField(ref externalBadgeVisibility, value, nameof(ExternalBadgeVisibility)); }
    public string ExternalTooltip { get => externalTooltip; set => SetField(ref externalTooltip, value, nameof(ExternalTooltip)); }

    private void SetField<T>(ref T field, T value, string propName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}

public sealed class DoctorItemViewModel
{
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string BadgeText { get; init; } = string.Empty;
    public MediaBrush DotBrush { get; init; } = System.Windows.Media.Brushes.Gray;
    public MediaBrush BorderBrush { get; init; } = System.Windows.Media.Brushes.Gray;
    public MediaBrush BadgeBgBrush { get; init; } = System.Windows.Media.Brushes.Transparent;
    public MediaBrush BadgeFgBrush { get; init; } = System.Windows.Media.Brushes.White;
}

public sealed class EarningsSubRowVm
{
    public string Name { get; init; } = string.Empty;
    public string SubDetail { get; init; } = string.Empty;
    public string TotalText { get; init; } = string.Empty;
    public string AvgText { get; init; } = string.Empty;
}

public sealed class EarningsItemRowVm
{
    public string ItemTitle { get; init; } = string.Empty;
    public string PriceDetail { get; init; } = string.Empty;
    public string SourceLabel { get; init; } = string.Empty;
    public MediaBrush SourceBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public MediaBrush SourceFg { get; init; } = System.Windows.Media.Brushes.White;
    public string TotalText { get; init; } = string.Empty;
}

public sealed class AfkPluginRowVm
{
    public string InternalName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string InternalSubText { get; init; } = string.Empty;
    public string VersionText { get; init; } = string.Empty;
    public string SourceLabel { get; init; } = string.Empty;
    public MediaBrush SourceBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public MediaBrush SourceFg { get; init; } = System.Windows.Media.Brushes.White;
    public string NormalStateText { get; init; } = string.Empty;
    public MediaBrush NormalStateFg { get; init; } = System.Windows.Media.Brushes.Gray;
    public MediaBrush RowBorderBrush { get; init; } = System.Windows.Media.Brushes.Gray;
    public bool IsKept { get; init; }
    public bool CanToggle { get; init; }
    public string ToggleTooltip { get; init; } = string.Empty;
}

public sealed class HousingEstateRowVm
{
    public string TypeLabel { get; init; } = string.Empty;
    public MediaBrush TypeBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public MediaBrush TypeBadgeFg { get; init; } = System.Windows.Media.Brushes.White;
    public string AddressText { get; init; } = string.Empty;
    public string CharacterText { get; init; } = string.Empty;
    public string RemainingBadgeText { get; init; } = string.Empty;
    public MediaBrush StatusBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public MediaBrush StatusBadgeFg { get; init; } = System.Windows.Media.Brushes.White;
    public MediaBrush CardBorderBrush { get; init; } = System.Windows.Media.Brushes.Gray;
    public double ProgressDays { get; init; }
    public MediaBrush ProgressBrush { get; init; } = System.Windows.Media.Brushes.Green;
    public string DetailText { get; init; } = string.Empty;
    public string SourceTagText { get; init; } = string.Empty;
}

public sealed class EarningsSessionRowVm
{
    public string IndexLabel { get; init; } = string.Empty;
    public string TimeText { get; init; } = string.Empty;
    public string SubCountText { get; init; } = string.Empty;
    public string TotalText { get; init; } = string.Empty;
    public MediaBrush TotalBrush { get; init; } = System.Windows.Media.Brushes.Gold;
    public string PrevDeltaText { get; init; } = "—";
    public MediaBrush PrevDeltaFg { get; init; } = System.Windows.Media.Brushes.Gray;
    public MediaBrush PrevBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public string AvgDeltaText { get; init; } = "—";
    public MediaBrush AvgDeltaFg { get; init; } = System.Windows.Media.Brushes.Gray;
    public MediaBrush AvgBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public Visibility ExternalBadgeVisibility { get; init; } = Visibility.Collapsed;
    public string SubBreakdownText { get; init; } = string.Empty;
}

public partial class MainWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    private static readonly MediaBrush BrushReadyDot = Freeze(MediaColor.FromRgb(56, 214, 122));
    private static readonly MediaBrush BrushReadyText = Freeze(MediaColor.FromRgb(95, 232, 148));
    private static readonly MediaBrush BrushReadyBorder = Freeze(MediaColor.FromRgb(49, 138, 86));

    private static readonly MediaBrush BrushSailingDot = Freeze(MediaColor.FromRgb(94, 181, 247));
    private static readonly MediaBrush BrushSailingText = Freeze(MediaColor.FromRgb(230, 237, 248));
    private static readonly MediaBrush BrushDefaultBorder = Freeze(MediaColor.FromRgb(37, 45, 63));

    private static readonly MediaBrush BrushIdleDot = Freeze(MediaColor.FromRgb(120, 132, 155));
    private static readonly MediaBrush BrushWarnDot = Freeze(MediaColor.FromRgb(245, 185, 66));
    private static readonly MediaBrush BrushErrDot = Freeze(MediaColor.FromRgb(240, 96, 108));
    private static readonly MediaBrush BrushWarnBorder = Freeze(MediaColor.FromRgb(115, 86, 36));
    private static readonly MediaBrush BrushErrBorder = Freeze(MediaColor.FromRgb(125, 48, 58));
    private static readonly MediaBrush BrushGoldText = Freeze(MediaColor.FromRgb(245, 195, 106));
    private static readonly MediaBrush BrushExternalText = Freeze(MediaColor.FromRgb(245, 174, 82));
    private static readonly MediaBrush BrushDeltaUpBg = Freeze(MediaColor.FromRgb(23, 56, 40));
    private static readonly MediaBrush BrushDeltaUpFg = Freeze(MediaColor.FromRgb(92, 230, 150));
    private static readonly MediaBrush BrushDeltaDownBg = Freeze(MediaColor.FromRgb(62, 31, 35));
    private static readonly MediaBrush BrushDeltaDownFg = Freeze(MediaColor.FromRgb(245, 134, 120));
    private static readonly MediaBrush BrushDeltaFlatBg = Freeze(MediaColor.FromRgb(28, 35, 50));
    private static readonly MediaBrush BrushDeltaFlatFg = Freeze(MediaColor.FromRgb(140, 154, 179));
    private static readonly MediaBrush BrushChartGrid = Freeze(MediaColor.FromRgb(32, 41, 60));
    private static readonly MediaBrush BrushChartAxisText = Freeze(MediaColor.FromRgb(126, 141, 168));
    private static readonly MediaBrush BrushChartAvgLine = Freeze(MediaColor.FromRgb(88, 166, 255));
    private static readonly MediaBrush BrushChartBelowDot = Freeze(MediaColor.FromRgb(240, 138, 93));
    private static readonly MediaBrush BrushChartAboveDot = Freeze(MediaColor.FromRgb(74, 214, 141));
    private static readonly MediaBrush BrushDevBadgeBg = Freeze(MediaColor.FromRgb(42, 31, 64));
    private static readonly MediaBrush BrushDevBadgeFg = Freeze(MediaColor.FromRgb(196, 166, 255));
    private static readonly MediaBrush BrushOkBadgeBg = Freeze(MediaColor.FromRgb(26, 56, 40));
    private static readonly MediaBrush BrushMbBadgeBg = Freeze(MediaColor.FromRgb(24, 48, 72));
    private static readonly MediaBrush BrushMbBadgeFg = Freeze(MediaColor.FromRgb(105, 192, 255));
    private static readonly MediaBrush BrushWarnBadgeBg = Freeze(MediaColor.FromRgb(64, 49, 24));
    private static readonly MediaBrush BrushErrBadgeBg = Freeze(MediaColor.FromRgb(68, 28, 34));
    private static readonly MediaBrush BrushWarnBadgeFg = Freeze(MediaColor.FromRgb(248, 198, 92));
    private static readonly MediaBrush BrushErrBadgeFg = Freeze(MediaColor.FromRgb(252, 135, 145));
    private static readonly MediaBrush BrushNeutralBadgeBg = Freeze(MediaColor.FromRgb(29, 38, 56));
    private static readonly MediaBrush BrushNeutralBadgeBorder = Freeze(MediaColor.FromRgb(45, 58, 84));
    private static readonly MediaBrush BrushNeutralBadgeFg = Freeze(MediaColor.FromRgb(148, 166, 199));
    private static readonly MediaBrush BrushPausedBadgeBg = Freeze(MediaColor.FromRgb(30, 37, 52));
    private static readonly MediaBrush BrushPausedBadgeFg = Freeze(MediaColor.FromRgb(156, 170, 196));
    private static readonly MediaBrush BrushMutedBlueText = Freeze(MediaColor.FromRgb(159, 176, 206));
    private static readonly MediaBrush BrushAfkWarnBadgeBg = Freeze(MediaColor.FromRgb(61, 46, 22));

    private readonly ManagerConfig config;
    private readonly ObservableCollection<SubCardModel> subCards = [];
    private readonly ObservableCollection<DoctorItemViewModel> doctorItems = [];
    private readonly ObservableCollection<EarningsSubRowVm> earningsSubRows = [];
    private readonly ObservableCollection<EarningsItemRowVm> earningsTopItems = [];
    private readonly ObservableCollection<EarningsSessionRowVm> earningsSessions = [];
    private readonly ObservableCollection<AfkPluginRowVm> afkPluginRows = [];
    private readonly ObservableCollection<HousingEstateRowVm> housingEstateRows = [];
    private List<AfkPluginCandidate> cachedAfkCandidates = [];
    private HousingSnapshot latestHousing = new();
    private long lastHousingUiUpdatedAtUnix = -1;
    private long lastHousingUiRefreshTickSec = -1;
    private int lastHousingUiWarnDays = -1;
    private LootDashboardReport? lastEarningsReport;
    private readonly DispatcherTimer tickTimer;
    private readonly DispatcherTimer savedToastTimer;
    private readonly DispatcherTimer trimTimer;
    private readonly DispatcherTimer updateCheckTimer;
    private AlertPopupWindow? popupWindow;
    private Forms.NotifyIcon? trayIcon;

    private bool allowRealClose;
    private bool isInitializingUi = true;
    private bool isCheckingUpdate;
    private bool isInstallingUpdate;
    private bool isRefreshingMarket;
    private bool afkModeActive;
    private UpdateReleaseInfo? availableUpdate;

    // 离线弹窗与超时状态机
    private bool isTestPopup;
    private bool isHousingPopup;
    private string activeSignature = string.Empty;
    private string dismissedSignature = string.Empty;
    private string launchedSignature = string.Empty;
    private long popupShownAtUnix;
    private long snoozeUntilUnix;
    private long lastTickUnix;
    private long suspendedAtUnix;
    private List<SubViewItem> latestSubs = [];

    public MainWindow(bool startMinimized)
    {
        InitializeComponent();
        SubCardsControl.ItemsSource = subCards;
        DoctorItemsControl.ItemsSource = doctorItems;
        EarningsSubList.ItemsSource = earningsSubRows;
        EarningsTopItemsList.ItemsSource = earningsTopItems;
        EarningsSessionsList.ItemsSource = earningsSessions;
        AfkPluginsList.ItemsSource = afkPluginRows;
        HousingEstatesList.ItemsSource = housingEstateRows;

        config = ConfigStore.Load();
        ConfigStore.Save(config);
        ConfigStore.ApplyStartupRegistry(config.StartWithWindows);

        LoadConfigToUi();
        SidebarVersionText.Text = UpdateService.CurrentVersionTag;
        CurrentVersionText.Text = $"当前版本：{UpdateService.CurrentVersionTag}";
        UpdateStatusText.Text = config.AutoCheckUpdate
            ? "自动检查已开启，将在后台定期检查 GitHub 新版本"
            : "自动检查已关闭，可随时点击右侧按钮手动检查";
        isInitializingUi = false;

        InitTrayIcon();

        savedToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        savedToastTimer.Tick += (_, _) =>
        {
            savedToastTimer.Stop();
            SavedToastBadge.Visibility = Visibility.Collapsed;
        };

        trimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };
        trimTimer.Tick += (_, _) =>
        {
            trimTimer.Stop();
            if (!IsVisible && popupWindow?.IsVisible != true && !ColdStarter.IsRunning && !isInstallingUpdate)
                TrimBackgroundMemory();
        };

        updateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        updateCheckTimer.Tick += (_, _) =>
        {
            if (updateCheckTimer.Interval != TimeSpan.FromHours(12))
                updateCheckTimer.Interval = TimeSpan.FromHours(12);
            if (config.AutoCheckUpdate)
                _ = CheckForUpdateInternalAsync(isManual: false);
        };
        updateCheckTimer.Start();

        tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(startMinimized ? 10 : 1) };
        tickTimer.Tick += (_, _) => OnTick();
        tickTimer.Start();
        lastTickUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        AppendLog($"SubGuardManager {UpdateService.CurrentVersionTag} 已启动并开始后台监控。");
        RefreshAfkModeUi();
        RefreshHousingUi(forceRead: true);
        RefreshSubmarinesAndEvaluate(forceRead: true);

        if (startMinimized)
        {
            ShowInTaskbar = false;
            ScheduleMemoryTrim(2.5);
        }
        else
        {
            RefreshDoctorAudit();
        }
    }

    private AlertPopupWindow EnsurePopupWindow()
    {
        if (popupWindow == null)
        {
            popupWindow = new AlertPopupWindow();
            popupWindow.LaunchRequested += OnPopupLaunchRequested;
            popupWindow.SnoozeRequested += OnPopupSnoozeRequested;
            popupWindow.DismissRequested += OnPopupDismissRequested;
        }
        return popupWindow;
    }

    private void ScheduleMemoryTrim(double delaySeconds = 1.5)
    {
        trimTimer.Stop();
        trimTimer.Interval = TimeSpan.FromSeconds(delaySeconds);
        trimTimer.Start();
    }

    private void TrimBackgroundMemory()
    {
        try
        {
            doctorItems.Clear();
            subCards.Clear();
            earningsSubRows.Clear();
            earningsTopItems.Clear();
            earningsSessions.Clear();
            afkPluginRows.Clear();
            housingEstateRows.Clear();
            cachedAfkCandidates = [];
            EarningsChartCanvas?.Children.Clear();
            lastEarningsReport = null;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            _ = SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    private void UpdateTickFrequency(long nowUnix, bool hasReadySubs)
    {
        var imminentReturn = latestSubs.Any(s => s.ReturnTime > nowUnix && (s.ReturnTime - nowUnix) <= 60);
        var needFastTick = IsVisible || popupWindow?.IsVisible == true || ColdStarter.IsRunning || hasReadySubs || imminentReturn;
        var desired = TimeSpan.FromSeconds(needFastTick ? 1 : 10);
        if (tickTimer.Interval != desired)
            tickTimer.Interval = desired;
    }

    private static SolidColorBrush Freeze(MediaColor c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            var round = 2; // DWMWCP_ROUND (Win11 原生圆角)
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        }
        catch { }
    }

    public void BringToFront()
    {
        trimTimer.Stop();
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        tickTimer.Interval = TimeSpan.FromSeconds(1);
        RefreshAfkModeUi();
        RefreshHousingUi(forceRead: true);
        RefreshSubmarinesAndEvaluate(forceRead: true);
        if (NavDoctor.IsChecked == true)
            RefreshDoctorAudit();
        else if (NavEarnings.IsChecked == true)
            RefreshEarningsView(forceReload: true);
        else if (NavAfkMode.IsChecked == true)
            RefreshAfkPluginsList(reloadFromDisk: true);
        else if (NavHousing.IsChecked == true)
            RefreshHousingUi(forceRead: true);
    }

    private void LoadConfigToUi()
    {
        LauncherPathBox.Text = config.LauncherPath;
        AccountArgBox.Text = config.AccountArg;
        TimeoutSecBox.Text = config.ColdStartTimeoutSeconds.ToString();

        EnablePopupCheck.IsChecked = config.EnableOfflinePopup;
        EnableSoundCheck.IsChecked = config.EnablePopupSound;
        AutoLaunchCheck.IsChecked = config.AutoLaunchOnPopupTimeout;
        AutoLaunchMinBox.Text = config.AutoLaunchTimeoutMinutes.ToString();
        SnoozeMinBox.Text = config.SnoozeMinutes.ToString();

        ShowTrayCheck.IsChecked = config.ShowTrayIcon;
        StartWithWindowsCheck.IsChecked = config.StartWithWindows;
        AutoCheckUpdateCheck.IsChecked = config.AutoCheckUpdate;
        UniversalisWorldBox.Text = config.UniversalisWorld;
        EnableDesktopHousingReminderCheck.IsChecked = config.EnableDesktopHousingReminder;
        DesktopHousingWarnDaysBox.Text = config.DesktopHousingWarnDays.ToString();
    }

    private bool ReadUiToConfig(out string error)
    {
        error = string.Empty;

        if (!int.TryParse(TimeoutSecBox.Text.Trim(), out var timeoutSec) || timeoutSec < 30 || timeoutSec > 900)
        {
            error = "冷启动超时秒数请输入 30 ~ 900 之间的整数。";
            return false;
        }

        if (!int.TryParse(AutoLaunchMinBox.Text.Trim(), out var autoMin) || autoMin < 1 || autoMin > 720)
        {
            error = "超时自动冷启动时间请输入 1 ~ 720 之间的整数。";
            return false;
        }

        if (!int.TryParse(SnoozeMinBox.Text.Trim(), out var snoozeMin) || snoozeMin < 1 || snoozeMin > 720)
        {
            error = "延后提醒时间请输入 1 ~ 720 之间的整数。";
            return false;
        }

        if (!int.TryParse(DesktopHousingWarnDaysBox.Text.Trim(), out var houseWarnDays) || houseWarnDays < 1 || houseWarnDays > 44)
        {
            error = "房屋提前预警天数请输入 1 ~ 44 之间的整数。";
            return false;
        }

        config.LauncherPath = LauncherPathBox.Text.Trim();
        config.AccountArg = AccountArgBox.Text.Trim();
        config.ColdStartTimeoutSeconds = timeoutSec;

        config.EnableOfflinePopup = EnablePopupCheck.IsChecked == true;
        config.EnablePopupSound = EnableSoundCheck.IsChecked == true;
        config.AutoLaunchOnPopupTimeout = AutoLaunchCheck.IsChecked == true;
        config.AutoLaunchTimeoutMinutes = autoMin;
        config.SnoozeMinutes = snoozeMin;

        config.ShowTrayIcon = ShowTrayCheck.IsChecked == true;
        config.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        config.AutoCheckUpdate = AutoCheckUpdateCheck.IsChecked == true;
        config.UniversalisWorld = UniversalisWorldBox.Text.Trim();
        config.EnableDesktopHousingReminder = EnableDesktopHousingReminderCheck.IsChecked == true;
        config.DesktopHousingWarnDays = houseWarnDays;
        return true;
    }

    private void ShowSavedBadge()
    {
        SavedToastBadge.Visibility = Visibility.Visible;
        savedToastTimer.Stop();
        savedToastTimer.Start();
    }

    private void InitTrayIcon()
    {
        Icon icon;
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            if (res != null)
            {
                using var stream = res.Stream;
                icon = new Icon(stream, new System.Drawing.Size(32, 32));
            }
            else if (!string.IsNullOrWhiteSpace(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
            {
                icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath) ?? SystemIcons.Application;
            }
            else
            {
                icon = SystemIcons.Application;
            }
        }
        catch
        {
            icon = SystemIcons.Application;
        }

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开主界面", null, (_, _) => Dispatcher.Invoke(BringToFront));
        menu.Items.Add("立即冷启动收艇", null, (_, _) => Dispatcher.Invoke(() => _ = TriggerColdStartAsync("托盘手动触发")));
        menu.Items.Add("测试右下角弹窗", null, (_, _) => Dispatcher.Invoke(ShowTestPopup));
        menu.Items.Add("检查桌面端更新", null, (_, _) => Dispatcher.Invoke(() =>
        {
            BringToFront();
            NavSystem.IsChecked = true;
            _ = CheckForUpdateInternalAsync(isManual: true);
        }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("隐藏托盘图标（纯后台运行）", null, (_, _) => Dispatcher.Invoke(() =>
        {
            config.ShowTrayIcon = false;
            ShowTrayCheck.IsChecked = false;
            ConfigStore.Save(config);
            UpdateTrayVisibility();
            AppendLog("已隐藏右下角托盘图标；需要调设置时再次双击 SubGuardManager.exe 即可唤出窗口。");
        }));
        menu.Items.Add("彻底退出软件", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        trayIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "SubGuard · FF14 潜水艇管家",
            ContextMenuStrip = menu,
            Visible = config.ShowTrayIcon
        };
        trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(BringToFront);
    }

    private void UpdateTrayVisibility()
    {
        if (trayIcon != null)
            trayIcon.Visible = config.ShowTrayIcon;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            suspendedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return;
        }

        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.BeginInvoke(() =>
            {
                var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var sleptSec = suspendedAtUnix > 0 ? Math.Max(0, nowUnix - suspendedAtUnix) : 0;
                suspendedAtUnix = 0;
                lastTickUnix = nowUnix;

                if (popupShownAtUnix > 0 && sleptSec >= 60)
                {
                    popupShownAtUnix = nowUnix;
                    AppendLog($"检测到系统从睡眠唤醒（休眠 {SubViewItem.FormatDuration(sleptSec)}），已重置归航自动冷启动倒计时。");
                }
                else
                {
                    AppendLog("检测到系统从睡眠唤醒，正在立即检查潜水艇状态...");
                }

                RefreshSubmarinesAndEvaluate(forceRead: true);
            });
        }
    }

    private void OnTick()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 兜底适配 Modern Standby (S0ix) 未派发 PowerModes.Resume 时的系统唤醒墙钟跳变
        if (lastTickUnix > 0 && nowUnix - lastTickUnix > 90)
        {
            var jumpSec = nowUnix - lastTickUnix;
            if (popupShownAtUnix > 0)
            {
                popupShownAtUnix = nowUnix;
                AppendLog($"检测到系统休眠唤醒（时间间隔 {SubViewItem.FormatDuration(jumpSec)}），已重置归航自动冷启动倒计时。");
            }
            lastTickUnix = nowUnix;
            RefreshSubmarinesAndEvaluate(forceRead: true);
            return;
        }

        lastTickUnix = nowUnix;
        RefreshSubmarinesAndEvaluate(forceRead: false);
    }

    private void RefreshSubmarinesAndEvaluate(bool forceRead)
    {
        latestSubs = SubDataReader.ReadAllSubmarines(forceReload: forceRead);

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var readySubs = latestSubs.Where(s => s.IsReady(nowUnix)).ToList();
        var alertReadySubs = SubDataReader.GetAlertReadySubmarines(latestSubs, nowUnix);
        // 仅在真正全员归航（即将弹窗/冷启动）时才做严格进程快照，平时用零分配 FindWindow 即可
        var gameRunning = SubDataReader.IsGameRunning(strictProcessCheck: alertReadySubs.Count > 0);
        UpdateTickFrequency(nowUnix, alertReadySubs.Count > 0);

        // 刷新界面卡片与状态文字（原地更新避免每秒重建闪烁）
        if (IsVisible)
        {
            var sameStructure = subCards.Count == latestSubs.Count;
            if (sameStructure)
            {
                for (var i = 0; i < latestSubs.Count; i++)
                {
                    if (subCards[i].Key != $"{latestSubs[i].CharacterKey}:{latestSubs[i].Slot}")
                    {
                        sameStructure = false;
                        break;
                    }
                }
            }

            if (!sameStructure)
            {
                subCards.Clear();
                foreach (var s in latestSubs)
                {
                    subCards.Add(new SubCardModel { Key = $"{s.CharacterKey}:{s.Slot}" });
                }
            }

            for (var i = 0; i < latestSubs.Count; i++)
            {
                var s = latestSubs[i];
                var card = subCards[i];
                var ready = s.IsReady(nowUnix);
                var idle = s.ReturnTime <= 0;
                card.Character = s.CharacterDisplay;
                card.Name = s.Name;
                card.Rank = s.Rank > 0 ? $"Lv.{s.Rank}" : "未同步";
                card.Status = s.GetStatusText(nowUnix);
                card.ReturnTimeLabel = idle ? "待派遣" : $"预计 {s.ReturnTimeText}";
                card.DotBrush = ready ? BrushReadyDot : (idle ? BrushIdleDot : BrushSailingDot);
                card.StatusBrush = ready ? BrushReadyText : BrushSailingText;
                card.CardBorderBrush = ready ? BrushReadyBorder : (s.IsExternallyCollected ? BrushWarnBorder : BrushDefaultBorder);
                card.ExternalBadgeVisibility = s.IsExternallyCollected ? Visibility.Visible : Visibility.Collapsed;
                card.ExternalTooltip = s.ExternalBadgeTooltip;
            }

            EmptySubsCard.Visibility = subCards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var sailingSubs = latestSubs.Where(s => s.ReturnTime > nowUnix).OrderBy(s => s.ReturnTime).ToList();
            var nextReturn = sailingSubs.FirstOrDefault();
            var lastReturn = sailingSubs.LastOrDefault();
            if (ColdStarter.IsRunning)
            {
                HeroHeadline.Text = "正在自动冷启动收艇...";
                HeroSubline.Text = "正在自动拉起 XIVLauncherCN 并进入游戏完成收艇";
                SidebarStatusDot.Fill = BrushWarnDot;
                SidebarStatusTitle.Text = "冷启动执行中";
            }
            else if (alertReadySubs.Count > 0)
            {
                HeroHeadline.Text = $"全部 {alertReadySubs.Count} 艘潜水艇已归航！";
                HeroSubline.Text = gameRunning
                    ? "FF14 正在运行中，已交由游戏内 SubGuard 弹窗接管提醒"
                    : $"未开游戏状态：点击右侧【立即冷启动收艇】或等待 {config.AutoLaunchTimeoutMinutes} 分钟自动启动";
                SidebarStatusDot.Fill = BrushWarnDot;
                SidebarStatusTitle.Text = $"{alertReadySubs.Count} 艘待收取";
            }
            else if (readySubs.Count > 0 && lastReturn != null)
            {
                HeroHeadline.Text = $"已有 {readySubs.Count} 艘归航 · 等待其余 {sailingSubs.Count} 艘返航后提醒";
                HeroSubline.Text = $"最晚归航：{lastReturn.Name}（{lastReturn.GetStatusText(nowUnix)}，预计 {lastReturn.ReturnTimeText}）；也可点右侧手动收艇";
                SidebarStatusDot.Fill = BrushSailingDot;
                SidebarStatusTitle.Text = $"已归 {readySubs.Count}/{readySubs.Count + sailingSubs.Count} 艘";
            }
            else if (gameRunning)
            {
                HeroHeadline.Text = "FF14 运行中 · 舰队航行正常";
                HeroSubline.Text = nextReturn != null
                    ? $"最近一艘归航：{nextReturn.Name}（{nextReturn.GetStatusText(nowUnix)}，预计 {nextReturn.ReturnTimeText}）"
                    : "已同步状态，游戏内 SubGuard 正在实时监控";
                SidebarStatusDot.Fill = BrushSailingDot;
                SidebarStatusTitle.Text = "游戏运行中";
            }
            else
            {
                HeroHeadline.Text = subCards.Count > 0 ? "全部潜水艇航行中" : "等待首次同步潜水艇";
                HeroSubline.Text = nextReturn != null
                    ? $"最近一艘归航：{nextReturn.Name}（{nextReturn.GetStatusText(nowUnix)}，预计 {nextReturn.ReturnTimeText}）"
                    : "进入一次游戏内的部队工房即可自动同步 4 艘艇的精确归航时间";
                SidebarStatusDot.Fill = BrushReadyDot;
                SidebarStatusTitle.Text = "后台监控中";
            }

            SidebarStatusSub.Text = BuildSidebarStatusSub();
        }

        if (isTestPopup)
            return;

        if (gameRunning || ColdStarter.IsRunning)
        {
            if (popupWindow?.IsVisible == true)
                popupWindow.HideSafely();
            return;
        }

        if (alertReadySubs.Count == 0)
        {
            activeSignature = string.Empty;
            popupShownAtUnix = 0;
            if (!isHousingPopup && popupWindow?.IsVisible == true)
                popupWindow.HideSafely();
            EvaluateHousingOfflineReminder(nowUnix, gameRunning);
            return;
        }

        // 全部潜水艇归航时，潜水艇弹窗优先接管
        if (isHousingPopup)
            isHousingPopup = false;

        var sig = SubDataReader.BuildReadySignature(alertReadySubs);
        if (sig != activeSignature)
        {
            // 若弹窗已在显示/倒计时中，只是另有其他角色舰队陆续全员归航，则静默更新列表，不重复响风铃也不重置倒计时
            var wasAlreadyCounting = popupShownAtUnix > 0
                && !string.IsNullOrEmpty(activeSignature)
                && activeSignature != dismissedSignature
                && activeSignature != launchedSignature
                && snoozeUntilUnix <= nowUnix;

            activeSignature = sig;
            if (!wasAlreadyCounting)
            {
                popupShownAtUnix = 0;
                if (sig != dismissedSignature)
                    snoozeUntilUnix = 0;
            }
        }

        if (sig == dismissedSignature || sig == launchedSignature)
        {
            if (popupWindow?.IsVisible == true)
                popupWindow.HideSafely();
            return;
        }

        if (snoozeUntilUnix > nowUnix)
        {
            if (popupWindow?.IsVisible == true)
                popupWindow.HideSafely();
            return;
        }

        if (popupShownAtUnix == 0)
        {
            popupShownAtUnix = nowUnix;
            if (config.EnableOfflinePopup)
            {
                var pop = EnsurePopupWindow();
                UpdatePopupVisuals(alertReadySubs, nowUnix);
                pop.ShowWithAnimation();
                if (config.EnablePopupSound)
                    SoundHelper.PlayGentleChime();
                AppendLog($"检测到全部 {alertReadySubs.Count} 艘潜水艇已归航，已显示软件右下角提醒弹窗。");
            }
            else
            {
                AppendLog($"检测到全部 {alertReadySubs.Count} 艘潜水艇已归航（已关闭桌面弹窗，进入自动冷启动计时）。");
            }
            return;
        }

        if (config.EnableOfflinePopup)
        {
            var pop = EnsurePopupWindow();
            UpdatePopupVisuals(alertReadySubs, nowUnix);
            if (!pop.IsVisible)
                pop.ShowWithAnimation();
        }
        else if (popupWindow?.IsVisible == true)
        {
            popupWindow.HideSafely();
        }

        if (config.AutoLaunchOnPopupTimeout)
        {
            var timeoutSec = Math.Clamp(config.AutoLaunchTimeoutMinutes, 1, 720) * 60L;
            if (nowUnix - popupShownAtUnix >= timeoutSec)
            {
                launchedSignature = sig;
                popupWindow?.HideSafely();
                AppendLog($"归航提醒已满 {config.AutoLaunchTimeoutMinutes} 分钟未操作，正在自动冷启动收艇...");
                _ = TriggerColdStartAsync($"归航超时 {config.AutoLaunchTimeoutMinutes} 分钟自动触发", sig);
            }
        }
    }

    private void UpdatePopupVisuals(List<SubViewItem> readySubs, long nowUnix)
    {
        var pop = EnsurePopupWindow();
        var title = $"全部 {readySubs.Count} 艘潜水艇已归航！";
        var lines = readySubs.Take(6).Select(s => $"• {s.Name} ({s.CharacterDisplay})  ·  已归航 {SubViewItem.FormatDuration(Math.Max(0, nowUnix - s.ReturnTime))}");
        var body = string.Join("\n", lines);
        if (readySubs.Count > 6)
            body += $"\n……另有 {readySubs.Count - 6} 艘已归航";

        var countdown = string.Empty;
        if (config.AutoLaunchOnPopupTimeout)
        {
            var totalSec = Math.Clamp(config.AutoLaunchTimeoutMinutes, 1, 720) * 60L;
            var left = Math.Max(0L, (popupShownAtUnix + totalSec) - nowUnix);
            countdown = $"未操作将在 {SubViewItem.FormatDuration(left)} 后自动冷启动收艇";
        }

        pop.UpdateContent(title, body, countdown, config.SnoozeMinutes);
    }

    private async Task TriggerColdStartAsync(string reason, string? triggerSig = null)
    {
        AppendLog($"开始冷启动（原因：{reason}）...");
        var result = await ColdStarter.RunAsync(config, msg => Dispatcher.Invoke(() => AppendLog(msg)));
        if (!result.Success)
        {
            AppendLog($"冷启动未完成：{result.Message}");
            if (!result.ShouldSuppressRetry && !string.IsNullOrEmpty(triggerSig) && launchedSignature == triggerSig)
            {
                // 临时失败（如断网/登录超时/风控）不永久锁死本轮，改为延后重试，避免一直不再提醒
                var retryMins = Math.Clamp(config.SnoozeMinutes, 5, 720);
                launchedSignature = string.Empty;
                popupShownAtUnix = 0;
                snoozeUntilUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + retryMins * 60L;
                AppendLog($"已自动延后 {retryMins} 分钟后重新提醒，避免因本次冷启动失败导致漏收。");
            }
        }
    }

    private void ShowTestPopup()
    {
        isTestPopup = true;
        var pop = EnsurePopupWindow();
        var body = "• 潜水艇-1 (采购@龙巢神殿)  ·  已归航 3分12秒\n• 潜水艇-2 (采购@龙巢神殿)  ·  已归航 3分01秒";
        var countdown = config.AutoLaunchOnPopupTimeout
            ? $"[测试预览] 正式归航时 {config.AutoLaunchTimeoutMinutes} 分钟未点将自动冷启动收艇"
            : "[测试预览] 自动超时冷启动当前已关闭";
        pop.UpdateContent("有 2 艘潜水艇已归航！（测试）", body, countdown, config.SnoozeMinutes);
        pop.ShowWithAnimation();
        if (config.EnablePopupSound)
            SoundHelper.PlayGentleChime();
        AppendLog("已弹出右下角软件测试提醒（无视系统通知静音、不抢焦点）。");
    }

    private void OnPopupLaunchRequested()
    {
        if (isTestPopup)
        {
            isTestPopup = false;
            isHousingPopup = false;
            AppendLog("[测试] 已点击【立即冷启动收艇】（测试模式下不会真的启动游戏）。");
            return;
        }

        if (isHousingPopup)
        {
            isHousingPopup = false;
            BringToFront();
            NavHousing.IsChecked = true;
            return;
        }

        var sig = activeSignature;
        launchedSignature = sig;
        _ = TriggerColdStartAsync("用户点击右下角弹窗立即收艇", sig);
    }

    private void OnPopupSnoozeRequested()
    {
        if (isTestPopup)
        {
            isTestPopup = false;
            isHousingPopup = false;
            AppendLog($"[测试] 已点击【延后{config.SnoozeMinutes}分钟提醒】。");
            return;
        }

        if (isHousingPopup)
        {
            isHousingPopup = false;
            AppendLog("已延后房屋防拆提醒至明天。");
            return;
        }

        var mins = Math.Clamp(config.SnoozeMinutes, 1, 720);
        snoozeUntilUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + mins * 60L;
        popupShownAtUnix = 0;
        AppendLog($"已延后 {mins} 分钟提醒，到期后若仍未收艇将再次弹出。");
    }

    private void OnPopupDismissRequested()
    {
        if (isTestPopup)
        {
            isTestPopup = false;
            isHousingPopup = false;
            AppendLog("[测试] 已关闭测试弹窗。");
            return;
        }

        if (isHousingPopup)
        {
            isHousingPopup = false;
            AppendLog("已确认今日房屋防拆提醒。");
            return;
        }

        dismissedSignature = activeSignature;
        snoozeUntilUnix = 0;
        popupShownAtUnix = 0;
        AppendLog("已取消本次归航提醒与自动冷启动（下一批新归航会恢复正常）。");
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (LogBox.Text.Length > 24000)
        {
            var cut = LogBox.Text.IndexOf('\n', LogBox.Text.Length - 12000);
            if (cut > 0)
                LogBox.Text = LogBox.Text[(cut + 1)..];
        }
        LogBox.AppendText(line + Environment.NewLine);
        if (IsVisible)
            LogBox.ScrollToEnd();
        try
        {
            Directory.CreateDirectory(AppPaths.SubGuardConfigDir);
            File.AppendAllText(AppPaths.LogFilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageOverview == null) return;
        PageOverview.Visibility = NavOverview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageEarnings.Visibility = NavEarnings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAfkMode.Visibility = NavAfkMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageHousing.Visibility = NavHousing.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageColdStart.Visibility = NavColdStart.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAlerts.Visibility = NavAlerts.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageDoctor.Visibility = NavDoctor.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSystem.Visibility = NavSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageGuide.Visibility = NavGuide.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        PageHeaderTitle.Text = NavOverview.IsChecked == true ? "舰队概览"
            : NavEarnings.IsChecked == true ? "收益统计"
            : NavAfkMode.IsChecked == true ? "A 游精简模式"
            : NavHousing.IsChecked == true ? "房屋过期监控与保房"
            : NavColdStart.IsChecked == true ? "冷启动设置"
            : NavAlerts.IsChecked == true ? "弹窗与自动化"
            : NavDoctor.IsChecked == true ? "配置体检与修复"
            : NavSystem.IsChecked == true ? "托盘、更新与日志"
            : "使用说明";

        if (NavDoctor.IsChecked == true)
            RefreshDoctorAudit();
        else if (NavEarnings.IsChecked == true)
            RefreshEarningsView(forceReload: true);
        else if (NavAfkMode.IsChecked == true)
        {
            RefreshAfkModeUi();
            RefreshAfkPluginsList(reloadFromDisk: true);
        }
        else if (NavHousing.IsChecked == true)
            RefreshHousingUi(forceRead: true);
        else if (NavOverview.IsChecked == true)
        {
            RefreshAfkModeUi();
            RefreshHousingUi(forceRead: false);
        }
    }

    private string BuildSidebarStatusSub()
    {
        var tray = config.ShowTrayIcon ? "托盘显示" : "托盘隐身";
        return afkModeActive ? $"A游精简中 · {tray}" : $"归航提醒 · {tray}";
    }

    private void OpenAfkModePage_Click(object sender, RoutedEventArgs e)
    {
        NavAfkMode.IsChecked = true;
    }

    private void OpenHousingPage_Click(object sender, RoutedEventArgs e)
    {
        NavHousing.IsChecked = true;
    }

    private void RefreshHousing_Click(object sender, RoutedEventArgs e)
    {
        RefreshHousingUi(forceRead: true);
        AppendLog("已刷新房屋保房状态。");
    }

    private void TestHousingPopup_Click(object sender, RoutedEventArgs e)
    {
        isTestPopup = true;
        isHousingPopup = true;
        var pop = EnsurePopupWindow();
        var body = "• 个人房屋 · 海雾村 1区1号 (采购@龙巢神殿)  ·  剩余约 11.0 天\n  [本地进屋计时 · 满 45 天未进室内将自动拆除]";
        pop.UpdateContent(
            "🏠 房屋防拆提醒（测试预览）",
            body,
            "[测试预览] 剩余天数 ≤ 预警阈值或收到官方 30 天拆房通知时每日提醒一次",
            config.SnoozeMinutes,
            primaryButtonText: "打开房屋保房页",
            secondaryButtonText: "明天再提醒",
            dismissButtonText: "知道了");
        pop.ShowWithAnimation();
        if (config.EnablePopupSound)
            SoundHelper.PlayGentleChime();
        AppendLog("已弹出房屋防拆测试提醒窗。");
    }

    private void EvaluateHousingOfflineReminder(long nowUnix, bool gameRunning)
    {
        latestHousing = HousingDataReader.Read(forceReload: false);
        var warnings = latestHousing.GetWarningEstates(nowUnix, config.DesktopHousingWarnDays);

        if (IsVisible)
            RefreshHousingUi(forceRead: false);

        if (!config.EnableDesktopHousingReminder || !config.EnableOfflinePopup || gameRunning || ColdStarter.IsRunning)
            return;

        if (warnings.Count == 0)
            return;

        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (config.LastHousingReminderDate == today)
            return;

        config.LastHousingReminderDate = today;
        ConfigStore.Save(config);

        isHousingPopup = true;
        var pop = EnsurePopupWindow();
        var lines = warnings.Take(5).Select(w =>
        {
            var rem = w.GetEstimatedDaysRemaining(nowUnix);
            var remStr = rem.HasValue ? $"剩余约 {rem.Value:F1} 天" : "待确认";
            var tag = w.HasActiveOfficialNotice ? "官方拆房预警" : "本地进屋计时";
            return $"• {w.EstateTypeDisplay} · {w.AddressDisplay} ({w.CharacterDisplay})  ·  {remStr} [{tag}]";
        });
        var hasCritical = warnings.Any(w => w.GetAlertLevel(nowUnix, config.DesktopHousingWarnDays) == HousingAlertLevel.Critical);
        pop.UpdateContent(
            hasCritical ? $"🏠 紧急：有 {warnings.Count} 处房屋即将拆除！" : $"🏠 有 {warnings.Count} 处房屋需要进屋保房",
            string.Join("\n", lines),
            "进入房屋室内一次即可重置 45 天倒计时（可在「房屋保房」页查看详情）",
            config.SnoozeMinutes,
            primaryButtonText: "打开房屋保房页",
            secondaryButtonText: "明天再提醒",
            dismissButtonText: "知道了");
        pop.ShowWithAnimation();
        if (config.EnablePopupSound)
            SoundHelper.PlayGentleChime();
        AppendLog($"检测到 {warnings.Count} 处房屋接近自动拆除期限，已显示桌面右下角防拆提醒。");
    }

    private void RefreshHousingUi(bool forceRead)
    {
        latestHousing = HousingDataReader.Read(forceReload: forceRead);
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var warnDays = Math.Clamp(config.DesktopHousingWarnDays, 1, 44);
        var warnings = latestHousing.GetWarningEstates(nowUnix, warnDays);
        var hasCritical = warnings.Any(w => w.GetAlertLevel(nowUnix, warnDays) == HousingAlertLevel.Critical);

        NavHousingDot.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavHousingDot.Fill = hasCritical ? BrushErrDot : BrushWarnDot;

        if (!IsVisible && !forceRead)
            return;

        // 节流：数据未变且预警阈值未变时，每 30 秒才刷新一次 UI 文本与卡片，避免每秒清空重建 WPF 列表
        if (!forceRead
            && latestHousing.UpdatedAtUnix == lastHousingUiUpdatedAtUnix
            && warnDays == lastHousingUiWarnDays
            && lastHousingUiRefreshTickSec > 0
            && (nowUnix - lastHousingUiRefreshTickSec) < 30
            && (NavHousing.IsChecked != true || housingEstateRows.Count == latestHousing.Estates.Count))
        {
            return;
        }
        lastHousingUiUpdatedAtUnix = latestHousing.UpdatedAtUnix;
        lastHousingUiWarnDays = warnDays;
        lastHousingUiRefreshTickSec = nowUnix;

        // 1. 概览页快捷状态条 + 独立页 Hero 卡片
        if (latestHousing.Estates.Count == 0)
        {
            OverviewHousingBadgeText.Text = "待同步";
            OverviewHousingBadge.Background = BrushNeutralBadgeBg;
            OverviewHousingBadge.BorderBrush = BrushNeutralBadgeBorder;
            OverviewHousingBadgeText.Foreground = BrushNeutralBadgeFg;
            OverviewHousingSubText.Text = "登录游戏加载 SubGuard v1.6.0+ 后自动识别名下个人房/部队房并同步 45 天防拆计时。";
            OverviewHousingCard.BorderBrush = BrushDefaultBorder;

            HousingHeroBadgeText.Text = "暂未同步";
            HousingHeroBadge.Background = BrushNeutralBadgeBg;
            HousingHeroBadge.BorderBrush = BrushNeutralBadgeBorder;
            HousingHeroBadgeText.Foreground = BrushNeutralBadgeFg;
        }
        else if (warnings.Count > 0)
        {
            var earliest = warnings[0];
            var rem = earliest.GetEstimatedDaysRemaining(nowUnix);
            var badgeText = hasCritical ? $"紧急 · 剩 {rem ?? 0:F1} 天" : $"{warnings.Count} 处需保房";
            var bg = hasCritical ? BrushErrBadgeBg : BrushWarnBadgeBg;
            var fg = hasCritical ? BrushErrBadgeFg : BrushWarnBadgeFg;
            var bd = hasCritical ? BrushErrBorder : BrushWarnBorder;

            OverviewHousingBadgeText.Text = badgeText;
            OverviewHousingBadge.Background = bg;
            OverviewHousingBadge.BorderBrush = bd;
            OverviewHousingBadgeText.Foreground = fg;
            OverviewHousingSubText.Text = $"{earliest.EstateTypeDisplay}（{earliest.AddressDisplay}）剩余约 {rem ?? 0:F1} 天" + (earliest.HasActiveOfficialNotice ? " · 已捕获官方拆房预警！" : "，请尽快进屋重置 45 天倒计时。");
            OverviewHousingCard.BorderBrush = bd;

            HousingHeroBadgeText.Text = badgeText;
            HousingHeroBadge.Background = bg;
            HousingHeroBadge.BorderBrush = bd;
            HousingHeroBadgeText.Foreground = fg;
        }
        else
        {
            var tracked = latestHousing.Estates.Where(e => e.EstateType != "Shared").ToList();
            var earliest = tracked
                .Where(e => e.GetEstimatedDaysRemaining(nowUnix).HasValue)
                .OrderBy(e => e.GetEstimatedDaysRemaining(nowUnix)!.Value)
                .FirstOrDefault();

            if (earliest != null)
            {
                var rem = earliest.GetEstimatedDaysRemaining(nowUnix)!.Value;
                OverviewHousingBadgeText.Text = $"状态安全 · 最早剩 {rem:F1} 天";
                OverviewHousingBadge.Background = BrushOkBadgeBg;
                OverviewHousingBadge.BorderBrush = BrushReadyBorder;
                OverviewHousingBadgeText.Foreground = BrushReadyText;
                OverviewHousingSubText.Text = $"已监控 {latestHousing.Estates.Count} 处房产 · 最早到期：{earliest.EstateTypeDisplay}（{earliest.AddressDisplay}，剩 {rem:F1} 天）";
                OverviewHousingCard.BorderBrush = BrushDefaultBorder;
            }
            else
            {
                OverviewHousingBadgeText.Text = $"已发现 {latestHousing.Estates.Count} 处 · 待进屋校准";
                OverviewHousingBadge.Background = BrushMbBadgeBg;
                OverviewHousingBadge.BorderBrush = BrushDefaultBorder;
                OverviewHousingBadgeText.Foreground = BrushMbBadgeFg;
                OverviewHousingSubText.Text = $"已识别 {string.Join(" / ", latestHousing.Estates.Select(e => $"{e.EstateTypeDisplay}({e.AddressDisplay})"))}，进一次室内即可开始 45 天精确倒计时。";
                OverviewHousingCard.BorderBrush = BrushDefaultBorder;
            }

            HousingHeroBadgeText.Text = OverviewHousingBadgeText.Text;
            HousingHeroBadge.Background = OverviewHousingBadge.Background;
            HousingHeroBadge.BorderBrush = OverviewHousingBadge.BorderBrush;
            HousingHeroBadgeText.Foreground = OverviewHousingBadgeText.Foreground;
        }

        // 2. 独立页房产卡片列表（仅在处于房屋保房页或强制刷新时构建 ViewModel，减少无关页面分配）
        if (NavHousing.IsChecked == true || forceRead)
        {
            housingEstateRows.Clear();
            foreach (var est in latestHousing.Estates)
            {
                var level = est.GetAlertLevel(nowUnix, warnDays);
                var rem = est.GetEstimatedDaysRemaining(nowUnix);

                var (typeBg, typeFg) = est.EstateType switch
                {
                    "Personal" => (BrushDevBadgeBg, BrushDevBadgeFg),
                    "FreeCompany" => (BrushMbBadgeBg, BrushMbBadgeFg),
                    _ => (BrushPausedBadgeBg, BrushPausedBadgeFg)
                };

                var (stBg, stFg, cardBd, progBrush, remLabel) = level switch
                {
                    HousingAlertLevel.Critical => (BrushErrBadgeBg, BrushErrBadgeFg, BrushErrBorder, BrushErrDot,
                        est.HasActiveOfficialNotice ? $"官方预警 · 剩 {rem ?? 0:F1} 天" : $"紧急 · 剩 {rem ?? 0:F1} 天"),
                    HousingAlertLevel.Warning => (BrushWarnBadgeBg, BrushWarnBadgeFg, BrushWarnBorder, BrushWarnDot,
                        est.HasActiveOfficialNotice ? $"官方预警 · 剩 {rem ?? 0:F1} 天" : $"需保房 · 剩 {rem ?? 0:F1} 天"),
                    HousingAlertLevel.Normal => (BrushOkBadgeBg, BrushReadyText, BrushDefaultBorder, BrushReadyDot,
                        $"安全 · 剩 {rem ?? 45:F1} 天"),
                    HousingAlertLevel.Paused => (BrushPausedBadgeBg, BrushPausedBadgeFg, BrushDefaultBorder, BrushIdleDot,
                        "官方暂停拆房"),
                    _ => (BrushMbBadgeBg, BrushMbBadgeFg, BrushDefaultBorder, BrushSailingDot,
                        "待进屋校准")
                };

                string detail;
                if (est.HasActiveOfficialNotice)
                {
                    var t = DateTimeOffset.FromUnixTimeSeconds(est.OfficialDemolitionNoticeUnix).ToLocalTime().ToString("MM-dd HH:mm");
                    detail = $"已于 {t} 捕获游戏内官方自动拆除准备通知：{est.OfficialNoticeText}";
                }
                else if (est.LastVisitedInsideUnix > 0)
                {
                    var t = DateTimeOffset.FromUnixTimeSeconds(est.LastVisitedInsideUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    var expireAt = DateTimeOffset.FromUnixTimeSeconds(est.LastVisitedInsideUnix + (long)(45 * 86400)).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    detail = $"上次进屋：{t}  ·  预计拆房日期：{expireAt}";
                }
                else
                {
                    detail = "尚未记录本机进屋时间。进一次该房屋室内即可自动开始 45 天倒计时，或在游戏内 /sg → 房屋保房手动校准。";
                }

                var srcTag = est.HasActiveOfficialNotice ? "数据源：官方拆房预警"
                    : est.LastVisitedSource switch
                    {
                        "AutoVisit" => "来源：自动保房打卡",
                        "WorkshopEnter" => "来源：进工坊自动打卡",
                        "ManualCheckIn" => "来源：手动校准",
                        "IndoorEnter" => "来源：进屋自动打卡",
                        _ => "来源：待首次进屋"
                    };

                housingEstateRows.Add(new HousingEstateRowVm
                {
                    TypeLabel = est.EstateTypeDisplay,
                    TypeBadgeBg = typeBg,
                    TypeBadgeFg = typeFg,
                    AddressText = est.AddressDisplay,
                    CharacterText = est.CharacterDisplay,
                    RemainingBadgeText = remLabel,
                    StatusBadgeBg = stBg,
                    StatusBadgeFg = stFg,
                    CardBorderBrush = cardBd,
                    ProgressDays = rem ?? 0,
                    ProgressBrush = progBrush,
                    DetailText = detail,
                    SourceTagText = srcTag
                });
            }

            HousingEmptyText.Visibility = housingEstateRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // 3. 模块 B 最近自动保房摘要
        if (latestHousing.LastAutoVisitAtUnix > 0)
        {
            var avTime = DateTimeOffset.FromUnixTimeSeconds(latestHousing.LastAutoVisitAtUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var icon = latestHousing.LastAutoVisitSuccess ? "✓" : "⚠";
            HousingAutoVisitStatusText.Text = $"{icon} 最近自动保房（{avTime}）：{latestHousing.LastAutoVisitMessage}";
            HousingAutoVisitStatusText.Foreground = latestHousing.LastAutoVisitSuccess ? BrushReadyText : BrushWarnBadgeFg;
        }
        else
        {
            HousingAutoVisitStatusText.Text = "最近自动保房记录：暂无执行记录（可在游戏内 /sg → 房屋保房 点击立即测试）";
            HousingAutoVisitStatusText.Foreground = BrushMutedBlueText;
        }
    }

    private void RefreshAfkModeUi()
    {
        var st = AfkModeService.GetStatus();
        afkModeActive = st.IsActive;
        AfkModeToggle.IsChecked = st.IsActive;
        if (AfkModePageToggle != null)
            AfkModePageToggle.IsChecked = st.IsActive;
        if (NavAfkDot != null)
            NavAfkDot.Visibility = st.IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (AfkResetExtraBtn != null)
            AfkResetExtraBtn.IsEnabled = !st.IsActive;
        if (AfkListLockHintText != null)
            AfkListLockHintText.Visibility = st.IsActive ? Visibility.Visible : Visibility.Collapsed;

        var extras = AfkModeService.ParseExtraKeepPlugins(config.AfkExtraKeepPlugins);
        var plannedKeep = AfkModeService.BuildKeepSet(extras);

        if (st.IsActive)
        {
            var actTime = st.ActivatedAtUnix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(st.ActivatedAtUnix).ToLocalTime().ToString("MM-dd HH:mm")
                : "未知时间";
            var badgeBg = BrushAfkWarnBadgeBg;
            var desc = $"已于 {actTime} 开启：仅保留 {st.KeepPlugins.Count} 个收艇插件（{string.Join(" / ", st.KeepPlugins)}），已安全备份并暂停 {st.DisabledBackupCount} 个其余插件；回归后关闭此开关即可一键精准还原。";

            AfkModeCard.BorderBrush = BrushWarnBorder;
            AfkModeBadge.Background = badgeBg;
            AfkModeBadge.BorderBrush = BrushWarnBorder;
            AfkModeBadgeText.Text = "A 游精简中";
            AfkModeBadgeText.Foreground = BrushGoldText;
            AfkModeDescText.Text = desc;

            if (AfkPageHeroCard != null)
            {
                AfkPageHeroCard.BorderBrush = BrushWarnBorder;
                AfkPageBadge.Background = badgeBg;
                AfkPageBadge.BorderBrush = BrushWarnBorder;
                AfkPageBadgeText.Text = $"A 游精简中 · 仅留 {st.KeepPlugins.Count} 插件";
                AfkPageBadgeText.Foreground = BrushGoldText;
                AfkPageDescText.Text = desc;
            }
        }
        else
        {
            var badgeBg = BrushNeutralBadgeBg;
            var badgeBorder = BrushNeutralBadgeBorder;
            var badgeFg = BrushNeutralBadgeFg;
            var devNote = st.CurrentEnabledDevCount > 0 ? $" + {st.CurrentEnabledDevCount} 个本地开发插件" : string.Empty;
            var extraNote = extras.Count > 0 ? $" + {extras.Count} 个额外自选" : string.Empty;
            var desc = st.DalamudConfigExists
                ? $"当前启用 {st.CurrentEnabledProfileCount} 个常规插件{devNote}。开启后自动备份全部开关，仅保留 4 个收艇核心{extraNote}，加速冷启动并防无关插件报错。"
                : "开启后自动备份所有插件开关，仅保留 4 个收艇核心插件，加速冷启动并防无关插件报错；关闭时一键精准还原。";

            AfkModeCard.BorderBrush = BrushDefaultBorder;
            AfkModeBadge.Background = badgeBg;
            AfkModeBadge.BorderBrush = badgeBorder;
            AfkModeBadgeText.Text = st.DalamudConfigExists ? $"正常模式 · {st.CurrentEnabledProfileCount} 插件" : "正常模式";
            AfkModeBadgeText.Foreground = badgeFg;
            AfkModeDescText.Text = desc;

            if (AfkPageHeroCard != null)
            {
                AfkPageHeroCard.BorderBrush = BrushDefaultBorder;
                AfkPageBadge.Background = badgeBg;
                AfkPageBadge.BorderBrush = badgeBorder;
                AfkPageBadgeText.Text = st.DalamudConfigExists ? $"正常模式 · {st.CurrentEnabledProfileCount} 插件" : "正常模式";
                AfkPageBadgeText.Foreground = badgeFg;
                AfkPageDescText.Text = desc;
            }
        }

        if (AfkListSummaryText != null)
        {
            var activeKeepCount = st.IsActive ? st.KeepPlugins.Count : plannedKeep.Count;
            var extraCount = Math.Max(0, activeKeepCount - AfkModeService.CoreKeepPlugins.Length);
            AfkListSummaryText.Text = st.IsActive
                ? $"当前精简态已保留 {AfkModeService.CoreKeepPlugins.Length} 个核心 + {extraCount} 个额外插件（共 {activeKeepCount} 个）"
                : $"开启后将保留 {AfkModeService.CoreKeepPlugins.Length} 个收艇核心 + {extraCount} 个额外自选（共 {activeKeepCount} 个），其余全部暂禁备份";
        }

        SidebarStatusSub.Text = BuildSidebarStatusSub();
    }

    private void RefreshAfkPluginsList(bool reloadFromDisk)
    {
        if (AfkPluginsList == null) return;

        var extras = AfkModeService.ParseExtraKeepPlugins(config.AfkExtraKeepPlugins);
        if (reloadFromDisk || cachedAfkCandidates.Count == 0)
            cachedAfkCandidates = AfkModeService.ListAllPlugins(extras);

        var keepSet = afkModeActive
            ? new HashSet<string>(AfkModeService.GetStatus().KeepPlugins, StringComparer.OrdinalIgnoreCase)
            : AfkModeService.BuildKeepSet(extras);

        var keyword = (AfkSearchBox?.Text ?? string.Empty).Trim();
        var filterKept = AfkFilterKeptBtn?.IsChecked == true;
        var filterEnabled = AfkFilterEnabledBtn?.IsChecked == true;
        var filterDev = AfkFilterDevBtn?.IsChecked == true;

        var filtered = cachedAfkCandidates.Where(c =>
        {
            var kept = c.IsCore || keepSet.Contains(c.InternalName);
            if (filterKept && !kept) return false;
            if (filterEnabled && !c.IsNormallyEnabled) return false;
            if (filterDev && !c.IsDevPlugin) return false;
            if (!string.IsNullOrEmpty(keyword))
            {
                var hit = c.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || c.InternalName.Contains(keyword, StringComparison.OrdinalIgnoreCase);
                if (!hit) return false;
            }
            return true;
        })
        .OrderByDescending(c => c.IsCore)
        .ThenByDescending(c => c.IsCore || keepSet.Contains(c.InternalName))
        .ThenByDescending(c => c.IsNormallyEnabled)
        .ThenBy(c => c.InternalName, StringComparer.OrdinalIgnoreCase)
        .ToList();

        afkPluginRows.Clear();
        foreach (var c in filtered)
        {
            var kept = c.IsCore || keepSet.Contains(c.InternalName);
            var showSub = !string.Equals(c.DisplayName, c.InternalName, StringComparison.OrdinalIgnoreCase);

            string srcLabel;
            MediaBrush srcBg;
            MediaBrush srcFg;
            if (c.IsCore)
            {
                srcLabel = "核心必留";
                srcBg = BrushOkBadgeBg;
                srcFg = BrushReadyText;
            }
            else if (c.IsDevPlugin)
            {
                srcLabel = "本地开发";
                srcBg = BrushDevBadgeBg;
                srcFg = BrushDevBadgeFg;
            }
            else
            {
                srcLabel = "常规插件";
                srcBg = BrushMbBadgeBg;
                srcFg = BrushMbBadgeFg;
            }

            var canToggle = !c.IsCore && !afkModeActive;
            var tooltip = c.IsCore
                ? "收艇核心插件，A 游精简模式下始终保持启用"
                : (afkModeActive
                    ? "当前正处于 A 游精简模式，关闭总开关还原后即可调整保留列表"
                    : (kept ? "点击取消保留（开启 A 游模式时将暂禁并备份）" : "点击开启保留（开启 A 游模式时将继续启用此插件）"));

            afkPluginRows.Add(new AfkPluginRowVm
            {
                InternalName = c.InternalName,
                DisplayName = c.DisplayName,
                InternalSubText = showSub ? $"({c.InternalName})" : string.Empty,
                VersionText = string.IsNullOrWhiteSpace(c.Version) ? "版本未知" : (c.IsDevPlugin ? "本地开发 DLL" : $"v{c.Version}"),
                SourceLabel = srcLabel,
                SourceBg = srcBg,
                SourceFg = srcFg,
                NormalStateText = c.IsNormallyEnabled ? "平时已启用" : "平时未启用",
                NormalStateFg = c.IsNormallyEnabled ? BrushReadyText : BrushDeltaFlatFg,
                RowBorderBrush = kept ? (c.IsCore ? BrushReadyBorder : BrushWarnBorder) : BrushDefaultBorder,
                IsKept = kept,
                CanToggle = canToggle,
                ToggleTooltip = tooltip
            });
        }

        AfkEmptyListText.Visibility = afkPluginRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AfkFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (isInitializingUi || AfkPluginsList == null) return;
        RefreshAfkPluginsList(reloadFromDisk: false);
    }

    private void AfkSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (isInitializingUi || AfkPluginsList == null) return;
        RefreshAfkPluginsList(reloadFromDisk: false);
    }

    private void RefreshAfkPlugins_Click(object sender, RoutedEventArgs e)
    {
        RefreshAfkModeUi();
        RefreshAfkPluginsList(reloadFromDisk: true);
        ShowSavedBadge();
    }

    private void ResetAfkExtraKeep_Click(object sender, RoutedEventArgs e)
    {
        if (afkModeActive) return;
        config.AfkExtraKeepPlugins = string.Empty;
        ConfigStore.Save(config);
        RefreshAfkModeUi();
        RefreshAfkPluginsList(reloadFromDisk: false);
        ShowSavedBadge();
    }

    private void AfkPluginKeepToggle_Click(object sender, RoutedEventArgs e)
    {
        if (afkModeActive || sender is not System.Windows.Controls.CheckBox cb || cb.Tag is not string internalName)
            return;

        var extras = new HashSet<string>(AfkModeService.ParseExtraKeepPlugins(config.AfkExtraKeepPlugins), StringComparer.OrdinalIgnoreCase);
        if (cb.IsChecked == true)
            extras.Add(internalName);
        else
            extras.Remove(internalName);

        config.AfkExtraKeepPlugins = string.Join(",", extras.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        ConfigStore.Save(config);
        RefreshAfkModeUi();
        RefreshAfkPluginsList(reloadFromDisk: false);
        ShowSavedBadge();
    }

    private void AfkModeToggle_Click(object sender, RoutedEventArgs e)
    {
        var wantEnable = sender is System.Windows.Controls.CheckBox cb && cb.IsChecked == true;
        var st = AfkModeService.GetStatus();

        if (wantEnable)
        {
            var extras = AfkModeService.ParseExtraKeepPlugins(config.AfkExtraKeepPlugins);
            var keepList = AfkModeService.BuildKeepSet(extras);
            var devHint = st.CurrentEnabledDevCount > 0 ? $" 及 {st.CurrentEnabledDevCount} 个本地开发插件" : string.Empty;

            var confirm = System.Windows.MessageBox.Show(
                this,
                $"确定开启「一键 A 游精简模式」吗？\n\n" +
                $"• 将完整备份当前 {st.CurrentEnabledProfileCount} 个常规插件{devHint}的启用状态；\n" +
                $"• 仅保留以下 {keepList.Count} 个插件启用：{string.Join("、", keepList)}；\n" +
                $"• 其余所有非必要插件将暂时禁用，回归后关闭此开关即可一键精准还原。\n\n" +
                $"（操作前请确保 FF14 已关闭）",
                "确认开启一键 A 游精简模式",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
            {
                RefreshAfkModeUi();
                return;
            }

            var res = AfkModeService.EnableAfkMode(extras);
            foreach (var line in res.Details)
                AppendLog($"[A游模式] {line}");

            RefreshAfkModeUi();
            if (NavAfkMode.IsChecked == true)
                RefreshAfkPluginsList(reloadFromDisk: true);
            if (NavDoctor.IsChecked == true)
                RefreshDoctorAudit();

            if (res.Success)
            {
                ShowSavedBadge();
                System.Windows.MessageBox.Show(this, res.Message, "一键 A 游精简模式已开启", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                System.Windows.MessageBox.Show(this, res.Message, "无法开启 A 游模式", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        else
        {
            var confirm = System.Windows.MessageBox.Show(
                this,
                $"确定关闭「一键 A 游精简模式」并还原全部原有插件吗？\n\n" +
                $"• 将从备份精确恢复之前暂停的 {st.DisabledBackupCount} 个插件开关；\n" +
                $"• 原本禁用的插件保持禁用，A 游期间卫月与核心插件的更新配置不会被覆盖。\n\n" +
                $"（操作前请确保 FF14 已关闭）",
                "确认还原全部插件",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
            {
                RefreshAfkModeUi();
                return;
            }

            var res = AfkModeService.DisableAfkModeAndRestore();
            foreach (var line in res.Details)
                AppendLog($"[A游模式] {line}");

            RefreshAfkModeUi();
            if (NavAfkMode.IsChecked == true)
                RefreshAfkPluginsList(reloadFromDisk: true);
            if (NavDoctor.IsChecked == true)
                RefreshDoctorAudit();

            if (res.Success)
            {
                ShowSavedBadge();
                System.Windows.MessageBox.Show(this, res.Message, "插件环境已精准还原", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                System.Windows.MessageBox.Show(this, res.Message, "无法还原插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private int? GetSelectedChartScopeSessions()
    {
        if (Chart10Btn?.IsChecked == true) return 10;
        if (Chart20Btn?.IsChecked == true) return 20;
        return null;
    }

    private static (string Text, MediaBrush Fg, MediaBrush Bg) FormatDeltaBadge(long? deltaGil, double? deltaPct, string emptyText = "首次基准")
    {
        if (!deltaGil.HasValue)
            return (emptyText, BrushDeltaFlatFg, BrushDeltaFlatBg);

        var d = deltaGil.Value;
        var sign = d > 0 ? "+" : (d < 0 ? "-" : "");
        var arrow = d > 0 ? "↑ " : (d < 0 ? "↓ " : "");
        var absShort = LootService.FormatShortAxisGil(Math.Abs(d));
        var pctStr = deltaPct.HasValue ? $" ({(deltaPct.Value >= 0 ? "+" : "")}{deltaPct.Value:F1}%)" : string.Empty;
        var label = $"{arrow}{sign}{absShort}{pctStr}";

        if (d > 0) return (label, BrushDeltaUpFg, BrushDeltaUpBg);
        if (d < 0) return (label, BrushDeltaDownFg, BrushDeltaDownBg);
        return ("持平 (0%)", BrushDeltaFlatFg, BrushDeltaFlatBg);
    }

    private void RefreshEarningsView(bool forceReload)
    {
        // 统一全景展示全部数据，曲线视野仅控制坐标横轴显示最近 N 次
        var report = LootService.BuildReport(lastSessions: null, forceReload: forceReload);
        lastEarningsReport = report;

        EarningsScopeSummaryText.Text = report.ExternalSessionCount > 0
            ? $"共 {report.SessionCount} 次有效收艇 · {report.ExternalSessionCount} 次外部已收"
            : $"共 {report.SessionCount} 次收艇（{report.VoyageCount} 艘次）";

        KpiTotalGil.Text = LootService.FormatGil(report.TotalGil);
        KpiTotalSub.Text = report.SessionCount > 0
            ? $"{LootService.FormatWanHint(report.TotalGil)} · {report.SessionCount} 次（{report.VoyageCount} 艘次）"
            : (report.ExternalVoyageCount > 0 ? $"本机 0 次 · {report.ExternalVoyageCount} 艘他人/外部已收" : "暂无记录");

        if (report.LatestSession != null)
        {
            var latest = report.LatestSession;
            KpiLatestGil.Text = LootService.FormatGil(latest.TotalGil);
            if (latest.DeltaFromRecentAvgPct.HasValue)
            {
                var pct = latest.DeltaFromRecentAvgPct.Value;
                var arrow = pct >= 0 ? "↑" : "↓";
                var prevStr = latest.DeltaFromPrevPct.HasValue
                    ? $" · 较上次 {(latest.DeltaFromPrevPct.Value >= 0 ? "+" : "")}{latest.DeltaFromPrevPct.Value:F1}%"
                    : string.Empty;
                KpiLatestSub.Text = $"{arrow} 较近5次 {(pct >= 0 ? "+" : "")}{pct:F1}%{prevStr}";
                KpiLatestSub.Foreground = pct >= 0 ? BrushDeltaUpFg : BrushDeltaDownFg;
            }
            else
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds(latest.StartedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
                KpiLatestSub.Text = $"#{latest.SessionIndex} · {dt}（首次记录）";
                KpiLatestSub.Foreground = BrushDeltaFlatFg;
            }
        }
        else
        {
            KpiLatestGil.Text = "0 Gil";
            KpiLatestSub.Text = "暂无收艇记录";
            KpiLatestSub.Foreground = BrushDeltaFlatFg;
        }

        KpiAvgSessionGil.Text = LootService.FormatGil(report.AvgPerSessionGil);
        var npcPct = report.TotalGil > 0 ? (double)report.NpcTotalGil / report.TotalGil * 100.0 : 0.0;
        KpiAvgSessionSub.Text = report.VoyageCount > 0
            ? $"单艘均 {report.AvgPerVoyageGil:N0} · NPC {npcPct:F0}% / 板子 {100.0 - npcPct:F0}%"
            : "单艘均值 0 Gil";

        if (report.BestSession != null)
        {
            KpiBestGil.Text = LootService.FormatGil(report.BestSession.TotalGil);
            var bestDt = DateTimeOffset.FromUnixTimeSeconds(report.BestSession.StartedAtUnix).ToLocalTime().ToString("MM-dd");
            var worstStr = report.WorstSession != null ? $"最低 {LootService.FormatShortAxisGil(report.WorstSession.TotalGil)}" : string.Empty;
            KpiBestSub.Text = $"{worstStr} · 最高在 #{report.BestSession.SessionIndex} ({bestDt})";
        }
        else
        {
            KpiBestGil.Text = "0 Gil";
            KpiBestSub.Text = "最低 0 Gil";
        }

        var hasAnyRecord = report.Sessions.Count > 0;
        EmptyEarningsCard.Visibility = hasAnyRecord ? Visibility.Collapsed : Visibility.Visible;
        EarningsChartCard.Visibility = hasAnyRecord ? Visibility.Visible : Visibility.Collapsed;
        EarningsSessionsCard.Visibility = hasAnyRecord ? Visibility.Visible : Visibility.Collapsed;
        EarningsAnalyticsGrid.Visibility = hasAnyRecord ? Visibility.Visible : Visibility.Collapsed;

        // 填充每次收艇变化对比表格（倒序：最新一轮置顶）
        earningsSessions.Clear();
        EarningsSessionsHeader.Text = report.ExternalSessionCount > 0
            ? $"每次收艇收益与变化对比表（共 {report.Sessions.Count} 次，含 {report.ExternalSessionCount} 次外部已收）"
            : $"每次收艇收益与变化对比表（共 {report.Sessions.Count} 次）";

        foreach (var s in report.Sessions.AsEnumerable().Reverse().Take(60))
        {
            var dt = DateTimeOffset.FromUnixTimeSeconds(s.StartedAtUnix).ToLocalTime().ToString("MM-dd HH:mm");
            if (s.IsPureExternal)
            {
                var subNames = string.Join("、", s.Voyages.Select(v => v.SubmarineName));
                earningsSessions.Add(new EarningsSessionRowVm
                {
                    IndexLabel = $"#{s.SessionIndex}",
                    TimeText = dt,
                    SubCountText = $"{s.ExternalSubCount} 艘",
                    TotalText = "外部已收",
                    TotalBrush = BrushExternalText,
                    PrevDeltaText = "不计对比",
                    PrevDeltaFg = BrushDeltaFlatFg,
                    PrevBadgeBg = BrushDeltaFlatBg,
                    AvgDeltaText = "不计均线",
                    AvgDeltaFg = BrushDeltaFlatFg,
                    AvgBadgeBg = BrushDeltaFlatBg,
                    ExternalBadgeVisibility = Visibility.Visible,
                    SubBreakdownText = $"{subNames} 由他人或外部设备提前收取并重派，本机未捕获产物"
                });
            }
            else
            {
                var (prevText, prevFg, prevBg) = FormatDeltaBadge(s.DeltaFromPrevGil, s.DeltaFromPrevPct, "首次记录");
                var (avgText, avgFg, avgBg) = FormatDeltaBadge(s.DeltaFromRecentAvgGil, s.DeltaFromRecentAvgPct, "首次基准");

                var perSubParts = s.Voyages.Select(v =>
                    v.CollectedExternally
                        ? $"{v.SubmarineName}(外部已收)"
                        : $"{v.SubmarineName} {v.TotalGil:N0}");
                var splitNote = s.MarketTotalGil > 0
                    ? $"  |  NPC {s.NpcTotalGil:N0} · 板子 {s.MarketTotalGil:N0}"
                    : string.Empty;

                earningsSessions.Add(new EarningsSessionRowVm
                {
                    IndexLabel = $"#{s.SessionIndex}",
                    TimeText = dt,
                    SubCountText = s.ExternalSubCount > 0 ? $"{s.LocalSubCount}+{s.ExternalSubCount}外" : $"{s.LocalSubCount} 艘",
                    TotalText = LootService.FormatGil(s.TotalGil),
                    TotalBrush = BrushGoldText,
                    PrevDeltaText = prevText,
                    PrevDeltaFg = prevFg,
                    PrevBadgeBg = prevBg,
                    AvgDeltaText = avgText,
                    AvgDeltaFg = avgFg,
                    AvgBadgeBg = avgBg,
                    ExternalBadgeVisibility = s.ExternalSubCount > 0 ? Visibility.Visible : Visibility.Collapsed,
                    SubBreakdownText = string.Join(" · ", perSubParts) + splitNote
                });
            }
        }

        // 填充底部各艇表现
        earningsSubRows.Clear();
        foreach (var s in report.BySubmarine)
        {
            var extNote = s.ExternalCount > 0 ? $" (+{s.ExternalCount}外部)" : string.Empty;
            earningsSubRows.Add(new EarningsSubRowVm
            {
                Name = s.SubmarineName,
                SubDetail = $"{s.CharacterDisplay} · {s.VoyageCount} 趟{extNote}",
                TotalText = LootService.FormatGil(s.TotalGil),
                AvgText = s.VoyageCount > 0 ? $"均趟 {s.AvgPerVoyageGil:N0}" : "仅外部已收"
            });
        }

        // 填充底部高价值产物 Top 榜
        earningsTopItems.Clear();
        foreach (var item in report.TopItems)
        {
            var isMb = item.PriceSource == "MB";
            earningsTopItems.Add(new EarningsItemRowVm
            {
                ItemTitle = item.IsHq ? $"{item.ItemName} (HQ)  ×{item.TotalCount:N0}" : $"{item.ItemName}  ×{item.TotalCount:N0}",
                PriceDetail = $"单价 {item.UnitPrice:N0} Gil",
                SourceLabel = isMb ? "板子" : "NPC",
                SourceBg = isMb ? BrushMbBadgeBg : BrushOkBadgeBg,
                SourceFg = isMb ? BrushMbBadgeFg : BrushReadyText,
                TotalText = LootService.FormatGil(item.TotalGil)
            });
        }

        RenderEarningsChart();
    }

    private void ChartScope_Changed(object sender, RoutedEventArgs e)
    {
        if (isInitializingUi || EarningsChartCanvas == null) return;
        RenderEarningsChart();
    }

    private void EarningsChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (NavEarnings?.IsChecked == true)
            RenderEarningsChart();
    }

    private void RenderEarningsChart()
    {
        if (EarningsChartCanvas == null)
            return;

        EarningsChartCanvas.Children.Clear();
        var report = lastEarningsReport;
        if (report == null || report.Sessions.Count == 0)
            return;

        var width = EarningsChartCanvas.ActualWidth;
        var height = EarningsChartCanvas.ActualHeight;
        if (width < 120 || height < 80)
            return;

        var scope = GetSelectedChartScopeSessions();
        var points = scope.HasValue && report.Sessions.Count > scope.Value
            ? report.Sessions.Skip(report.Sessions.Count - scope.Value).ToList()
            : report.Sessions;

        var effectivePoints = points.Where(p => !p.IsPureExternal).ToList();
        var rawMax = effectivePoints.Count > 0 ? effectivePoints.Max(p => p.TotalGil) : 100_000L;
        if (rawMax <= 0) rawMax = 100_000L;
        var yMax = ComputeNiceAxisMax(rawMax);
        var avgGil = effectivePoints.Count > 0 ? (long)Math.Round(effectivePoints.Average(p => (double)p.TotalGil)) : 0L;

        const double padLeft = 56;
        const double padRight = 24;
        const double padTop = 24;
        const double padBottom = 38;
        var plotW = Math.Max(40, width - padLeft - padRight);
        var plotH = Math.Max(40, height - padTop - padBottom);

        double MapY(long val) => padTop + plotH * (1.0 - Math.Clamp((double)val / yMax, 0.0, 1.0));
        double MapX(int idx) => points.Count == 1
            ? padLeft + plotW / 2.0
            : padLeft + plotW * idx / (points.Count - 1);

        // 1. 水平网格线与左侧 Y 轴刻度（4 档）
        const int gridSteps = 4;
        for (var i = 0; i <= gridSteps; i++)
        {
            var val = yMax * i / gridSteps;
            var y = MapY(val);
            var line = new Line
            {
                X1 = padLeft,
                X2 = padLeft + plotW,
                Y1 = y,
                Y2 = y,
                Stroke = BrushChartGrid,
                StrokeThickness = i == 0 ? 1.2 : 1.0,
                StrokeDashArray = i == 0 ? null : new DoubleCollection { 3, 3 }
            };
            EarningsChartCanvas.Children.Add(line);

            var lbl = new TextBlock
            {
                Text = LootService.FormatShortAxisGil(val),
                FontSize = 10.5,
                Foreground = BrushChartAxisText,
                Width = padLeft - 8,
                TextAlignment = TextAlignment.Right
            };
            Canvas.SetLeft(lbl, 0);
            Canvas.SetTop(lbl, y - 7);
            EarningsChartCanvas.Children.Add(lbl);
        }

        // 2. 平均基准虚线
        if (avgGil > 0)
        {
            var avgY = MapY(avgGil);
            var avgLine = new Line
            {
                X1 = padLeft,
                X2 = padLeft + plotW,
                Y1 = avgY,
                Y2 = avgY,
                Stroke = BrushChartAvgLine,
                StrokeThickness = 1.2,
                Opacity = 0.75,
                StrokeDashArray = new DoubleCollection { 5, 4 }
            };
            EarningsChartCanvas.Children.Add(avgLine);

            var avgBadge = new Border
            {
                Background = Freeze(MediaColor.FromArgb(215, 21, 34, 54)),
                BorderBrush = Freeze(MediaColor.FromRgb(56, 108, 173)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Child = new TextBlock
                {
                    Text = $"均线 {LootService.FormatShortAxisGil(avgGil)}",
                    FontSize = 10,
                    Foreground = BrushMbBadgeFg,
                    FontWeight = FontWeights.SemiBold
                }
            };
            Canvas.SetRight(avgBadge, padRight + 2);
            Canvas.SetTop(avgBadge, Math.Max(4, avgY - 19));
            EarningsChartCanvas.Children.Add(avgBadge);
        }

        // 3. 折线与底部暖金渐变面积（仅连接有效收艇点）
        var lineCoords = new List<(int Idx, CollectSessionSummary Session, WpfPoint Pt)>();
        for (var i = 0; i < points.Count; i++)
        {
            var s = points[i];
            var pt = new WpfPoint(MapX(i), s.IsPureExternal ? MapY(0) : MapY(s.TotalGil));
            if (!s.IsPureExternal)
                lineCoords.Add((i, s, pt));
        }

        if (lineCoords.Count >= 2)
        {
            var areaPts = new PointCollection();
            areaPts.Add(new WpfPoint(lineCoords[0].Pt.X, padTop + plotH));
            foreach (var c in lineCoords)
                areaPts.Add(c.Pt);
            areaPts.Add(new WpfPoint(lineCoords[^1].Pt.X, padTop + plotH));

            var areaBrush = new LinearGradientBrush(
                MediaColor.FromArgb(72, 245, 195, 106),
                MediaColor.FromArgb(4, 245, 195, 106),
                new WpfPoint(0, 0),
                new WpfPoint(0, 1));
            areaBrush.Freeze();

            var area = new Polygon
            {
                Points = areaPts,
                Fill = areaBrush
            };
            EarningsChartCanvas.Children.Add(area);

            var poly = new Polyline
            {
                Points = new PointCollection(lineCoords.Select(c => c.Pt)),
                Stroke = BrushGoldText,
                StrokeThickness = 2.4,
                StrokeLineJoin = PenLineJoin.Round
            };
            EarningsChartCanvas.Children.Add(poly);
        }

        // 4. X 轴标签与数据圆点（带悬停详细对比 Tooltip）
        var maxLabels = Math.Max(2, (int)(plotW / 56));
        var labelStep = Math.Max(1, (int)Math.Ceiling((double)points.Count / maxLabels));
        var showPointValueLabels = points.Count <= 14;

        for (var i = 0; i < points.Count; i++)
        {
            var s = points[i];
            var x = MapX(i);
            var y = s.IsPureExternal ? padTop + plotH - 6 : MapY(s.TotalGil);
            var dt = DateTimeOffset.FromUnixTimeSeconds(s.StartedAtUnix).ToLocalTime();

            if (i % labelStep == 0 || i == points.Count - 1)
            {
                var xLbl = new TextBlock
                {
                    Text = $"#{s.SessionIndex}\n{dt:MM-dd}",
                    FontSize = 10,
                    Foreground = BrushChartAxisText,
                    TextAlignment = TextAlignment.Center,
                    Width = 44
                };
                Canvas.SetLeft(xLbl, Math.Clamp(x - 22, 0, width - 44));
                Canvas.SetTop(xLbl, padTop + plotH + 5);
                EarningsChartCanvas.Children.Add(xLbl);
            }

            // 数值直标（点数不多时直接显示在节点上方）
            if (showPointValueLabels)
            {
                var valLbl = new TextBlock
                {
                    Text = s.IsPureExternal ? "外部" : LootService.FormatShortAxisGil(s.TotalGil),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = s.IsPureExternal ? BrushExternalText : (s.TotalGil >= avgGil ? BrushChartAboveDot : BrushChartBelowDot),
                    TextAlignment = TextAlignment.Center,
                    Width = 52
                };
                Canvas.SetLeft(valLbl, Math.Clamp(x - 26, padLeft, width - 54));
                Canvas.SetTop(valLbl, Math.Max(2, y - 20));
                EarningsChartCanvas.Children.Add(valLbl);
            }

            // 发光外圈 + 实心节点
            var dotBrush = s.IsPureExternal
                ? BrushExternalText
                : (s.TotalGil >= avgGil ? BrushChartAboveDot : BrushChartBelowDot);

            var halo = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = dotBrush,
                Opacity = 0.22,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(halo, x - 7);
            Canvas.SetTop(halo, y - 7);
            EarningsChartCanvas.Children.Add(halo);

            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = s.IsPureExternal ? Freeze(MediaColor.FromRgb(17, 21, 32)) : dotBrush,
                Stroke = s.IsPureExternal ? BrushExternalText : Freeze(MediaColor.FromRgb(17, 21, 32)),
                StrokeThickness = 2,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(dot, x - 4);
            Canvas.SetTop(dot, y - 4);
            EarningsChartCanvas.Children.Add(dot);

            // 18x18 透明交互热区用于 Tooltip
            var tipSb = new StringBuilder();
            tipSb.AppendLine($"第 #{s.SessionIndex} 次收艇 · {dt:yyyy-MM-dd HH:mm}");
            if (s.IsPureExternal)
            {
                tipSb.Append("状态：他人/外部已收（本机未捕获产物）");
            }
            else
            {
                tipSb.AppendLine($"本次收益：{s.TotalGil:N0} Gil（{s.LocalSubCount} 艘）");
                if (s.DeltaFromPrevGil.HasValue)
                {
                    var (pTxt, _, _) = FormatDeltaBadge(s.DeltaFromPrevGil, s.DeltaFromPrevPct);
                    tipSb.AppendLine($"较上次：{pTxt}");
                }
                if (s.DeltaFromRecentAvgGil.HasValue)
                {
                    var (aTxt, _, _) = FormatDeltaBadge(s.DeltaFromRecentAvgGil, s.DeltaFromRecentAvgPct);
                    tipSb.AppendLine($"较近 5 次均值：{aTxt}");
                }
                tipSb.Append(string.Join(" · ", s.Voyages.Select(v => v.CollectedExternally ? $"{v.SubmarineName}(外部)" : $"{v.SubmarineName} {v.TotalGil:N0}")));
            }

            var hit = new Ellipse
            {
                Width = 18,
                Height = 18,
                Fill = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tipSb.ToString().TrimEnd()
            };
            Canvas.SetLeft(hit, x - 9);
            Canvas.SetTop(hit, y - 9);
            EarningsChartCanvas.Children.Add(hit);
        }
    }

    private static long ComputeNiceAxisMax(long rawMax)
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

    private void ReloadEarnings_Click(object sender, RoutedEventArgs e)
    {
        config.UniversalisWorld = UniversalisWorldBox.Text.Trim();
        ConfigStore.Save(config);
        RefreshEarningsView(forceReload: true);
        ShowSavedBadge();
    }

    private async void RefreshMarketPrices_Click(object sender, RoutedEventArgs e)
    {
        if (isRefreshingMarket) return;

        config.UniversalisWorld = UniversalisWorldBox.Text.Trim();
        ConfigStore.Save(config);

        isRefreshingMarket = true;
        RefreshMarketBtn.IsEnabled = false;
        EarningsPriceStatusText.Text = "正在向 Universalis 查询可交易材料的最新板子价...";
        EarningsPriceStatusText.Visibility = Visibility.Visible;

        try
        {
            var (_, _, msg) = await LootService.RefreshMarketPricesAsync(config.UniversalisWorld, recentDays: 30);
            EarningsPriceStatusText.Text = msg;
            AppendLog($"[收益统计] {msg}");
            RefreshEarningsView(forceReload: true);
        }
        catch (Exception ex)
        {
            EarningsPriceStatusText.Text = $"查询 Universalis 失败：{ex.Message}";
            AppendLog($"[收益统计] 查询 Universalis 失败：{ex.Message}");
        }
        finally
        {
            isRefreshingMarket = false;
            RefreshMarketBtn.IsEnabled = true;
        }
    }

    private void ClearEarnings_Click(object sender, RoutedEventArgs e)
    {
        var choice = System.Windows.MessageBox.Show(
            this,
            "确定要永久清空全部潜水艇产物与收益历史记录吗？此操作无法撤销。",
            "确认清空收益记录",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (choice != MessageBoxResult.Yes)
            return;

        LootService.ClearHistory();
        RefreshEarningsView(forceReload: true);
        AppendLog("[收益统计] 已清空全部历史产物与收益记录。");
    }

    private void RefreshDoctorAudit()
    {
        var report = ConfigDoctor.RunAudit();
        doctorItems.Clear();

        foreach (var item in report.Items.OrderByDescending(x => (int)x.Severity))
        {
            var (dot, border, bg, fg, badge) = item.Severity switch
            {
                CheckSeverity.Ok => (BrushReadyDot, BrushDefaultBorder, BrushOkBadgeBg, BrushReadyText, "正常"),
                CheckSeverity.Warning => (BrushWarnDot, BrushWarnBorder, BrushWarnBadgeBg, BrushWarnBadgeFg, item.CanAutoFix ? "可修复" : "注意"),
                _ => (BrushErrDot, BrushErrBorder, BrushErrBadgeBg, BrushErrBadgeFg, item.CanAutoFix ? "可一键修复" : "需游戏内配置")
            };

            doctorItems.Add(new DoctorItemViewModel
            {
                Category = item.Category,
                Title = item.Title,
                Detail = item.Detail,
                BadgeText = badge,
                DotBrush = dot,
                BorderBrush = border,
                BadgeBgBrush = bg,
                BadgeFgBrush = fg
            });
        }

        if (report.IssueCount == 0)
        {
            DoctorHeadline.Text = $"✓ 全部 {report.OkCount} 项插件与启动器配置健康";
            DoctorSubline.Text = "AutoRetainer、Lifestream、XIVLauncherCN 与 SubGuard 均已就绪，可直接无人值守自动收艇";
        }
        else if (report.AutoFixableCount > 0)
        {
            DoctorHeadline.Text = $"发现 {report.IssueCount} 项配置提醒（其中 {report.AutoFixableCount} 项可一键修复）";
            DoctorSubline.Text = "确认 FF14 已退出后，点击右侧【一键初始化 / 修复】即可自动备份原配置并安全补齐缺失项";
        }
        else
        {
            DoctorHeadline.Text = $"发现 {report.IssueCount} 项需在游戏内处理的配置提醒";
            DoctorSubline.Text = "其余自动配置项已全部正常，请按下方橙/红色条目提示在游戏内操作";
        }
    }

    private void RescanDoctor_Click(object sender, RoutedEventArgs e)
    {
        RefreshDoctorAudit();
        AppendLog("已重新扫描 AutoRetainer / Lifestream / XIVLauncherCN / SubGuard 插件配置。");
    }

    private void RepairDoctor_Click(object sender, RoutedEventArgs e)
    {
        var res = ConfigDoctor.RunSafeRepair(includeExitLauncherWhenGameExit: true);
        foreach (var line in res.Logs)
            AppendLog($"[配置修复] {line}");

        RefreshDoctorAudit();

        if (!res.Success)
        {
            System.Windows.MessageBox.Show(this, res.Summary, "无法执行修复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (res.FixedCount > 0)
            ShowSavedBadge();

        System.Windows.MessageBox.Show(this, res.Summary, "插件配置修复完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AutoSaveToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (isInitializingUi) return;

        // 拨动开关独立保存，不受其他页面尚未保存的文本框内容影响
        config.EnableOfflinePopup = EnablePopupCheck.IsChecked == true;
        config.EnablePopupSound = EnableSoundCheck.IsChecked == true;
        config.AutoLaunchOnPopupTimeout = AutoLaunchCheck.IsChecked == true;
        config.ShowTrayIcon = ShowTrayCheck.IsChecked == true;
        config.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        config.AutoCheckUpdate = AutoCheckUpdateCheck.IsChecked == true;

        ConfigStore.Save(config);
        ConfigStore.ApplyStartupRegistry(config.StartWithWindows);
        UpdateTrayVisibility();

        if (!isCheckingUpdate && !isInstallingUpdate && availableUpdate == null)
        {
            UpdateStatusText.Text = config.AutoCheckUpdate
                ? "自动检查已开启，将在后台定期检查 GitHub 新版本"
                : "自动检查已关闭，可随时点击右侧按钮手动检查";
        }

        if (!config.EnableOfflinePopup && !isTestPopup && popupWindow?.IsVisible == true)
            popupWindow.HideSafely();

        SidebarStatusSub.Text = $"归航提醒 · {(config.ShowTrayIcon ? "托盘显示" : "托盘隐身")}";

        ShowSavedBadge();
    }

    private void BrowseLauncher_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 XIVLauncherCN.exe",
            Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*"
        };
        if (File.Exists(LauncherPathBox.Text))
            dlg.InitialDirectory = Path.GetDirectoryName(LauncherPathBox.Text);

        if (dlg.ShowDialog() == true)
            LauncherPathBox.Text = dlg.FileName;
    }

    private void SaveConfig_Click(object sender, RoutedEventArgs e)
    {
        if (!ReadUiToConfig(out var err))
        {
            System.Windows.MessageBox.Show(this, err, "设置校验失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ConfigStore.Save(config);
        ConfigStore.ApplyStartupRegistry(config.StartWithWindows);
        UpdateTrayVisibility();
        ShowSavedBadge();
        AppendLog($"设置已保存（超时自动冷启动：{(config.AutoLaunchOnPopupTimeout ? $"{config.AutoLaunchTimeoutMinutes} 分钟" : "关闭")}，托盘：{(config.ShowTrayIcon ? "显示" : "隐藏")}，开机自启：{(config.StartWithWindows ? "开" : "关")}）。");
    }

    private void RunColdStartNow_Click(object sender, RoutedEventArgs e)
    {
        if (ReadUiToConfig(out _))
            ConfigStore.Save(config);
        _ = TriggerColdStartAsync("主界面手动点击立即冷启动");
    }

    private void TestPopup_Click(object sender, RoutedEventArgs e)
    {
        if (ReadUiToConfig(out _))
            ConfigStore.Save(config);
        ShowTestPopup();
    }

    private void TestSound_Click(object sender, RoutedEventArgs e)
    {
        SoundHelper.PlayGentleChime();
        AppendLog("已播放软件独立提示音。");
    }

    private void OpenConfigDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SubGuardConfigDir);
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.SubGuardConfigDir) { UseShellExecute = true });
        }
        catch { }
    }

    private void CopyDalamudRepo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(AppLinks.DalamudRepoUrl);
            ShowSavedBadge();
            AppendLog($"已复制卫月自定义插件库地址：{AppLinks.DalamudRepoUrl}");
        }
        catch { }
    }

    private void OpenReleases_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUrl(AppLinks.ReleasesLatestUrl);
    }

    private void OpenRepo_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUrl(AppLinks.GitHubRepoUrl);
    }

    private void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        _ = CheckForUpdateInternalAsync(isManual: true);
    }

    private void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        _ = InstallAvailableUpdateAsync();
    }

    private void ViewUpdateDetails_Click(object sender, RoutedEventArgs e)
    {
        NavSystem.IsChecked = true;
    }

    private void SkipUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (availableUpdate == null)
            return;

        config.SkippedUpdateVersion = availableUpdate.TagName;
        ConfigStore.Save(config);
        UpdateBanner.Visibility = Visibility.Collapsed;
        NavUpdateDot.Visibility = Visibility.Collapsed;
        AppendLog($"[更新] 已忽略版本 {availableUpdate.TagName} 的自动提醒（随时可在「托盘、更新与日志」手动检查并更新）。");
    }

    private async Task CheckForUpdateInternalAsync(bool isManual)
    {
        if (isCheckingUpdate || isInstallingUpdate)
            return;

        isCheckingUpdate = true;
        CheckUpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = "正在连接 GitHub 检查新版本...";

        try
        {
            var result = await UpdateService.CheckForUpdateAsync();
            if (!result.Success)
            {
                UpdateStatusText.Text = result.Message;
                if (isManual)
                    AppendLog($"[更新] {result.Message}");
                return;
            }

            if (result.HasUpdate && result.LatestRelease != null)
            {
                var rel = result.LatestRelease;
                availableUpdate = rel;

                if (isManual && string.Equals(config.SkippedUpdateVersion, rel.TagName, StringComparison.OrdinalIgnoreCase))
                {
                    config.SkippedUpdateVersion = string.Empty;
                    ConfigStore.Save(config);
                }

                var sizeLabel = rel.AssetSize > 0 ? $" · {rel.AssetSize / 1024.0:F0} KB" : string.Empty;
                UpdateStatusText.Text = $"✨ 发现新版本 {rel.TagName}{sizeLabel}（当前 {UpdateService.CurrentVersionTag}）";
                InstallUpdateBtn.Visibility = Visibility.Visible;

                if (!string.IsNullOrWhiteSpace(rel.ReleaseNotes))
                {
                    UpdateNotesHeader.Text = $"{rel.TagName} 更新说明";
                    UpdateNotesText.Text = rel.ReleaseNotes.Length > 800
                        ? rel.ReleaseNotes[..800] + "\n..."
                        : rel.ReleaseNotes;
                    UpdateNotesBorder.Visibility = Visibility.Visible;
                }
                else
                {
                    UpdateNotesBorder.Visibility = Visibility.Collapsed;
                }

                var isSkipped = !isManual && string.Equals(config.SkippedUpdateVersion, rel.TagName, StringComparison.OrdinalIgnoreCase);
                if (!isSkipped)
                {
                    UpdateBannerTitle.Text = $"✨ 发现新版本 {rel.TagName}";
                    UpdateBannerSub.Text = $"当前版本 {UpdateService.CurrentVersionTag}{sizeLabel} · 点击右侧即可下载并静默覆盖升级";
                    UpdateBanner.Visibility = Visibility.Visible;
                    NavUpdateDot.Visibility = Visibility.Visible;
                }

                AppendLog($"[更新] 检测到新版本 {rel.TagName}（当前 {UpdateService.CurrentVersionTag}）。");
            }
            else
            {
                availableUpdate = null;
                UpdateBanner.Visibility = Visibility.Collapsed;
                NavUpdateDot.Visibility = Visibility.Collapsed;
                InstallUpdateBtn.Visibility = Visibility.Collapsed;
                UpdateNotesBorder.Visibility = Visibility.Collapsed;
                UpdateStatusText.Text = $"✓ {result.Message}（检查时间：{DateTime.Now:HH:mm:ss}）";

                if (isManual)
                    AppendLog($"[更新] {result.Message}");
            }
        }
        finally
        {
            isCheckingUpdate = false;
            CheckUpdateBtn.IsEnabled = !isInstallingUpdate;
            if (!IsVisible && !isInstallingUpdate)
                ScheduleMemoryTrim(2.0);
        }
    }

    private async Task InstallAvailableUpdateAsync()
    {
        if (availableUpdate == null || isInstallingUpdate)
            return;

        if (ColdStarter.IsRunning)
        {
            System.Windows.MessageBox.Show(
                this,
                "当前正在执行冷启动收艇，请等待本次收艇完成后再执行桌面端更新。",
                "暂无法更新",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var release = availableUpdate;
        isInstallingUpdate = true;
        CheckUpdateBtn.IsEnabled = false;
        InstallUpdateBtn.IsEnabled = false;
        UpdateBannerInstallBtn.IsEnabled = false;
        UpdateBannerSkipBtn.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.IsIndeterminate = true;
        UpdateStatusText.Text = $"正在下载 {release.TagName} 更新安装包...";
        UpdateBannerSub.Text = $"正在下载 {release.TagName} 更新安装包...";
        AppendLog($"[自动更新] 开始下载 {release.TagName}：{release.DownloadUrl}");

        try
        {
            var installerPath = await UpdateService.DownloadInstallerAsync(
                release,
                (pct, received, total) =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (pct >= 0)
                        {
                            UpdateProgressBar.IsIndeterminate = false;
                            UpdateProgressBar.Value = pct;
                            var msg = $"正在下载 {release.TagName}：{pct:F0}%（{received / 1024.0:F0} / {total / 1024.0:F0} KB）";
                            UpdateStatusText.Text = msg;
                            UpdateBannerSub.Text = msg;
                        }
                        else
                        {
                            UpdateProgressBar.IsIndeterminate = true;
                            var msg = $"正在下载 {release.TagName}：已下载 {received / 1024.0:F0} KB...";
                            UpdateStatusText.Text = msg;
                            UpdateBannerSub.Text = msg;
                        }
                    });
                });

            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = 100;
            UpdateStatusText.Text = $"下载完成，正在启动静默覆盖升级至 {release.TagName}...";
            UpdateBannerSub.Text = "下载完成，正在平滑升级并自动重启...";
            AppendLog($"[自动更新] 下载校验通过，正在启动静默升级程序并退出当前版本...");

            UpdateService.LaunchSilentUpgrade(installerPath, relaunchMinimized: !IsVisible);
            ExitApplication();
        }
        catch (Exception ex)
        {
            isInstallingUpdate = false;
            CheckUpdateBtn.IsEnabled = true;
            InstallUpdateBtn.IsEnabled = true;
            UpdateBannerInstallBtn.IsEnabled = true;
            UpdateBannerSkipBtn.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"更新下载失败：{ex.Message}";
            UpdateBannerSub.Text = "自动下载失败，可稍后重试或点「发布页」手动下载";
            AppendLog($"[自动更新] 下载或启动更新失败：{ex.Message}");

            var choice = System.Windows.MessageBox.Show(
                this,
                $"自动下载更新失败：\n{ex.Message}\n\n是否打开 GitHub Releases 页面手动下载？",
                "自动更新失败",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Yes)
                OpenExternalUrl(release.HtmlUrl);
        }
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private void MinWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void HideToBg_Click(object sender, RoutedEventArgs e)
    {
        if (ReadUiToConfig(out _))
        {
            ConfigStore.Save(config);
            UpdateTrayVisibility();
        }
        ShowInTaskbar = false;
        Hide();
        AppendLog("主窗口已隐藏到后台继续监控（再次双击 exe 或点托盘图标可重新打开）。");
        ScheduleMemoryTrim(1.5);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        ExitApplication();
    }

    private void ExitApplication()
    {
        allowRealClose = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        tickTimer.Stop();
        savedToastTimer.Stop();
        trimTimer.Stop();
        updateCheckTimer.Stop();
        popupWindow?.Close();
        if (trayIcon != null)
        {
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayIcon = null;
        }
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!allowRealClose)
        {
            e.Cancel = true;
            ShowInTaskbar = false;
            Hide();
            AppendLog("主窗口已隐藏到后台继续监控（再次双击 exe 或点托盘图标可重新打开）。");
            ScheduleMemoryTrim(1.5);
        }
    }
}
