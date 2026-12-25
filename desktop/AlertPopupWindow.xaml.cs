using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace SubGuardManager;

public partial class AlertPopupWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public event Action? LaunchRequested;
    public event Action? SnoozeRequested;
    public event Action? DismissRequested;

    private bool isAnimatingIn;

    public AlertPopupWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            if (IsVisible && !isAnimatingIn)
                PositionBottomRight();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // 关键：WS_EX_NOACTIVATE + WS_EX_TOOLWINDOW，弹出绝不抢键盘鼠标焦点，不打断别的游戏
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExToolWindow | WsExNoActivate);
    }

    public void ShowWithAnimation()
    {
        // 先解除上一次可能残留的动画锁定，避免 Top 被 HoldEnd 锁死
        BeginAnimation(TopProperty, null);
        BeginAnimation(OpacityProperty, null);

        if (!IsVisible)
        {
            isAnimatingIn = true;
            Opacity = 0;

            // 先隐形 Show + UpdateLayout 以拿到真实的 ActualWidth/ActualHeight（解决首次弹出尺寸为 0 偏出屏幕的问题）
            Show();
            UpdateLayout();

            var (targetLeft, targetTop) = ComputeBottomRightPosition();
            Left = targetLeft;
            Top = targetTop + 14;

            var opacityAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var topAnim = new DoubleAnimation(targetTop + 14, targetTop, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            topAnim.Completed += (_, _) =>
            {
                // 动画结束后释放 TopProperty 动画锁定，后续内容高度变化可自由贴紧右下角
                BeginAnimation(TopProperty, null);
                isAnimatingIn = false;
                PositionBottomRight();
            };

            BeginAnimation(OpacityProperty, opacityAnim);
            BeginAnimation(TopProperty, topAnim);
        }
        else
        {
            Opacity = 1;
            isAnimatingIn = false;
            PositionBottomRight();
        }
    }

    public void UpdateContent(
        string title,
        string body,
        string countdown,
        int snoozeMinutes,
        string? primaryButtonText = null,
        string? secondaryButtonText = null,
        string? dismissButtonText = null)
    {
        TitleText.Text = title;
        BodyText.Text = body;
        CountdownText.Text = countdown;
        CountdownBadge.Visibility = string.IsNullOrWhiteSpace(countdown) ? Visibility.Collapsed : Visibility.Visible;
        LaunchButton.Content = primaryButtonText ?? "立即冷启动收艇";
        SnoozeButton.Content = secondaryButtonText ?? $"延后{snoozeMinutes}分钟提醒";
        DismissButton.Content = dismissButtonText ?? "取消本次自动收艇";
        UpdateLayout();
        if (IsVisible && !isAnimatingIn)
            PositionBottomRight();
    }

    public void PositionBottomRight()
    {
        BeginAnimation(TopProperty, null);
        var (targetLeft, targetTop) = ComputeBottomRightPosition();
        Left = targetLeft;
        Top = targetTop;
    }

    private (double Left, double Top) ComputeBottomRightPosition()
    {
        var wa = GetPrimaryWorkAreaInDips();
        var w = ActualWidth > 1 ? ActualWidth : (double.IsNaN(Width) ? 420 : Width);
        var h = ActualHeight > 1 ? ActualHeight : (DesiredSize.Height > 1 ? DesiredSize.Height : 230);

        var left = Math.Max(wa.Left + 8, wa.Right - w - 8);
        var top = Math.Max(wa.Top + 8, wa.Bottom - h - 8);
        return (left, top);
    }

    private Rect GetPrimaryWorkAreaInDips()
    {
        try
        {
            var source = PresentationSource.FromVisual(this);
            var primary = Forms.Screen.PrimaryScreen;
            if (source?.CompositionTarget != null && primary != null)
            {
                var waPx = primary.WorkingArea;
                var m = source.CompositionTarget.TransformFromDevice;
                var tl = m.Transform(new System.Windows.Point(waPx.Left, waPx.Top));
                var br = m.Transform(new System.Windows.Point(waPx.Right, waPx.Bottom));
                return new Rect(tl, br);
            }
        }
        catch { }

        return SystemParameters.WorkArea;
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        HideSafely();
        LaunchRequested?.Invoke();
    }

    private void SnoozeButton_Click(object sender, RoutedEventArgs e)
    {
        HideSafely();
        SnoozeRequested?.Invoke();
    }

    private void DismissButton_Click(object sender, RoutedEventArgs e)
    {
        HideSafely();
        DismissRequested?.Invoke();
    }

    public void HideSafely()
    {
        isAnimatingIn = false;
        BeginAnimation(TopProperty, null);
        BeginAnimation(OpacityProperty, null);
        Hide();
    }
}
