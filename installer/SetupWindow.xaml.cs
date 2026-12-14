using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace SubGuardSetup;

public partial class SetupWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const string PayloadResourceName = "SubGuardSetup.Payload.SubGuardManager.exe";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public SetupWindow()
    {
        InitializeComponent();
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        SubtitleText.Text = $"FF14 潜水艇离线弹窗 + 自动冷启动收艇 + 收益统计（v{ver}）";
        InstallDirBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SubGuardManager");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        }
        catch { }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择 SubGuardManager 安装目录",
            InitialDirectory = Directory.Exists(InstallDirBox.Text)
                ? InstallDirBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        if (dlg.ShowDialog() == true)
            InstallDirBox.Text = dlg.FolderName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        var dir = InstallDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir))
        {
            MessageBox.Show(this, "请先选择有效的安装目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        InstallBtn.IsEnabled = false;
        StatusText.Text = "正在准备安装...";

        try
        {
            // 1. 停止已在运行的旧版 SubGuardManager（支持平滑覆盖升级）
            foreach (var p in Process.GetProcessesByName("SubGuardManager"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }

            Directory.CreateDirectory(dir);
            var targetExe = Path.Combine(dir, "SubGuardManager.exe");

            // 2. 释放内嵌的 SubGuardManager.exe
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName);
            if (stream == null)
                throw new InvalidOperationException("安装包内缺少 SubGuardManager.exe 载荷。");

            using (var fs = File.Create(targetExe))
                stream.CopyTo(fs);

            // 3. 创建快捷方式
            if (DesktopShortcutCheck.IsChecked == true)
            {
                var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FF14 潜水艇管家.lnk");
                CreateShortcut(desktopLnk, targetExe, dir, "FF14 潜水艇管家 (SubGuardManager)");
            }

            if (StartMenuCheck.IsChecked == true)
            {
                var startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "SubGuard");
                Directory.CreateDirectory(startMenuDir);
                var menuLnk = Path.Combine(startMenuDir, "FF14 潜水艇管家.lnk");
                CreateShortcut(menuLnk, targetExe, dir, "FF14 潜水艇管家 (SubGuardManager)");
            }

            // 4. 配置开机自启
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true))
            {
                if (key != null)
                {
                    if (StartupCheck.IsChecked == true)
                        key.SetValue("FF14SubGuardManager", $"\"{targetExe}\" --minimized");
                    else
                        key.DeleteValue("FF14SubGuardManager", throwOnMissingValue: false);
                }
            }

            StatusText.Text = $"安装成功！已部署到：{targetExe}";

            if (LaunchAfterCheck.IsChecked == true)
            {
                Process.Start(new ProcessStartInfo(targetExe)
                {
                    WorkingDirectory = dir,
                    UseShellExecute = true
                });
            }

            MessageBox.Show(this,
                $"SubGuardManager 已成功安装到：\n{targetExe}\n\n接下来请在软件「使用说明」页复制卫月插件库地址安装游戏内 SubGuard 插件。",
                "安装完成",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            StatusText.Text = $"安装失败：{ex.Message}";
            MessageBox.Show(this, $"安装过程中发生错误：\n{ex.Message}", "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetExe, string workDir, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetExe;
        shortcut.WorkingDirectory = workDir;
        shortcut.IconLocation = $"{targetExe},0";
        shortcut.Description = description;
        shortcut.Save();
    }
}
