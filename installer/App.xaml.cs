using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;

namespace SubGuardSetup;

public partial class App : Application
{
    internal const string PayloadResourceName = "SubGuardSetup.Payload.SubGuardManager.exe";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? [];
        var isSilent = args.Any(a =>
            a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/silent", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-s", StringComparison.OrdinalIgnoreCase));

        if (!isSilent)
        {
            var win = new SetupWindow();
            MainWindow = win;
            win.Show();
            return;
        }

        var targetDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SubGuardManager");
        var waitPid = 0;
        var relaunchMinimized = false;

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if ((a.Equals("--dir", StringComparison.OrdinalIgnoreCase) || a.Equals("/dir", StringComparison.OrdinalIgnoreCase)) &&
                i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                targetDir = args[++i].Trim().Trim('"');
            }
            else if (a.Equals("--wait-pid", StringComparison.OrdinalIgnoreCase) &&
                     i + 1 < args.Length && int.TryParse(args[i + 1], out var pid))
            {
                waitPid = pid;
                i++;
            }
            else if (a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
            {
                relaunchMinimized = true;
            }
        }

        var exitCode = RunSilentUpgrade(targetDir, waitPid, relaunchMinimized);
        Environment.Exit(exitCode);
    }

    private static int RunSilentUpgrade(string targetDir, int waitPid, bool relaunchMinimized)
    {
        try
        {
            AppendManagerLog($"[自动更新] 开始静默覆盖升级到目录：{targetDir}");

            // 1. 等待发起更新的旧版进程优雅退出
            if (waitPid > 0)
            {
                try
                {
                    using var parent = Process.GetProcessById(waitPid);
                    parent.WaitForExit(6000);
                }
                catch { }
            }

            // 2. 清理仍残留的 SubGuardManager 进程
            foreach (var p in Process.GetProcessesByName("SubGuardManager"))
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }

            Directory.CreateDirectory(targetDir);
            var targetExe = Path.Combine(targetDir, "SubGuardManager.exe");
            var stagedExe = targetExe + ".new";

            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("安装包内缺少 SubGuardManager.exe 载荷。");

                using var fs = File.Create(stagedExe);
                stream.CopyTo(fs);
            }

            // 3. 带重试替换目标文件（等待 Windows 释放旧 exe 文件句柄）
            Exception? lastEx = null;
            var replaced = false;
            for (var attempt = 0; attempt < 15; attempt++)
            {
                try
                {
                    File.Move(stagedExe, targetExe, overwrite: true);
                    replaced = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    Thread.Sleep(300);
                }
            }

            if (!replaced)
            {
                try { File.Delete(stagedExe); } catch { }
                throw lastEx ?? new IOException("无法替换目标 SubGuardManager.exe。");
            }

            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            AppendManagerLog($"[自动更新] 已成功覆盖升级至 v{ver}，正在重启 SubGuardManager...");

            // 4. 启动新版 SubGuardManager
            var psi = new ProcessStartInfo(targetExe)
            {
                WorkingDirectory = targetDir,
                UseShellExecute = true
            };
            if (relaunchMinimized)
                psi.Arguments = "--minimized";

            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            AppendManagerLog($"[自动更新] 静默升级失败：{ex.Message}");
            return 1;
        }
    }

    private static void AppendManagerLog(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "XIVLauncherCN", "pluginConfigs", "SubGuard");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "manager.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
    }
}
