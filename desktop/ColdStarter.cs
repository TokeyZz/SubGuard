using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Automation;

namespace SubGuardManager;

public sealed record ColdStartResult(bool Success, string Message);

public static class ColdStarter
{
    private static int runningFlag;

    public static bool IsRunning => Volatile.Read(ref runningFlag) == 1;

    public static Task<ColdStartResult> RunAsync(ManagerConfig config, Action<string> log, CancellationToken ct = default)
    {
        return Task.Run(() => RunCore(config, log, ct), ct);
    }

    private static ColdStartResult RunCore(ManagerConfig config, Action<string> log, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref runningFlag, 1, 0) != 0)
            return new ColdStartResult(false, "冷启动任务已在执行中，跳过重复触发。");

        try
        {
            if (Process.GetProcessesByName("ffxiv_dx11").Length > 0)
            {
                log("检测到 ffxiv_dx11 已在运行，跳过冷启动。");
                return new ColdStartResult(true, "FF14 已在运行，无需冷启动。");
            }

            if (string.IsNullOrWhiteSpace(config.LauncherPath) || !File.Exists(config.LauncherPath))
            {
                var msg = $"找不到启动器：{config.LauncherPath}";
                log($"错误：{msg}");
                return new ColdStartResult(false, msg);
            }

            // 写入冷启动标记
            Directory.CreateDirectory(AppPaths.SubGuardConfigDir);
            WriteColdStartFlag();
            log("已写入冷启动标记 (coldstart.flag)。");

            // 拉起 XIVLauncherCN
            if (Process.GetProcessesByName("XIVLauncherCN").Length == 0)
            {
                log($"正在启动 XIVLauncherCN：{config.LauncherPath}");
                var psi = new ProcessStartInfo
                {
                    FileName = config.LauncherPath,
                    UseShellExecute = true
                };
                if (!string.IsNullOrWhiteSpace(config.AccountArg))
                    psi.Arguments = $"--account \"{config.AccountArg.Trim()}\"";
                Process.Start(psi);
            }
            else
            {
                log("检测到 XIVLauncherCN 已打开，接管自动启动流程...");
            }

            var timeoutSec = Math.Clamp(config.ColdStartTimeoutSeconds, 30, 900);
            var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
            var clickedStart = false;
            var changelogClickedAt = DateTime.MinValue;
            var walker = TreeWalker.ControlViewWalker;

            while (DateTime.UtcNow < deadline)
            {
                if (ct.IsCancellationRequested)
                {
                    ClearColdStartFlag();
                    return new ColdStartResult(false, "冷启动已取消。");
                }

                if (Process.GetProcessesByName("ffxiv_dx11").Length > 0)
                {
                    log("检测到 ffxiv_dx11 已成功启动，冷启动完成！");
                    return new ColdStartResult(true, "已成功拉起 FF14，交由游戏内 SubGuard 自动收艇。");
                }

                var procs = Process.GetProcessesByName("XIVLauncherCN");
                foreach (var p in procs)
                {
                    try
                    {
                        var pidCond = new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id);
                        var wins = AutomationElement.RootElement.FindAll(TreeScope.Children, pidCond);
                        if (wins == null || wins.Count == 0)
                            continue;

                        for (var i = 0; i < wins.Count; i++)
                        {
                            var win = wins[i];
                            var winName = win.Current.Name;

                            // 1. 兼容启动器自更新【更新日志】模态弹窗
                            if (winName == "更新日志" && (DateTime.UtcNow - changelogClickedAt).TotalSeconds >= 5)
                            {
                                var okBtn = FindButtonByText(win, "确定", walker);
                                if (okBtn != null && okBtn.Current.IsEnabled &&
                                    okBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var okPattern))
                                {
                                    ((InvokePattern)okPattern).Invoke();
                                    changelogClickedAt = DateTime.UtcNow;
                                    clickedStart = false;
                                    WriteColdStartFlag();
                                    log("检测到启动器【更新日志】弹窗，已自动点击【确定】，等待安装更新并重启...");
                                    continue;
                                }
                            }

                            // 2. 检测到【更新游戏】时安全中止
                            var updBtn = FindButtonByText(win, "更新游戏", walker);
                            if (updBtn != null)
                            {
                                ClearColdStartFlag();
                                log("检测到【更新游戏】按钮，说明游戏需要更新，已安全中止冷启动。");
                                return new ColdStartResult(false, "检测到游戏需要更新，已安全跳过本次冷启动。");
                            }

                            // 3. 查找并点击【启动游戏】
                            if (!clickedStart)
                            {
                                var startBtn = FindButtonByText(win, "启动游戏", walker);
                                if (startBtn != null && startBtn.Current.IsEnabled &&
                                    startBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var startPattern))
                                {
                                    ((InvokePattern)startPattern).Invoke();
                                    clickedStart = true;
                                    log("已自动点击【启动游戏】按钮，等待 ffxiv_dx11 拉起...");
                                }
                            }
                        }
                    }
                    catch
                    {
                        // 窗口切换瞬间忽略元素失效
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }

                Thread.Sleep(2000);
            }

            ClearColdStartFlag();
            var timeoutMsg = $"超时（{timeoutSec} 秒）未拉起游戏，可能触发了登录风控或快速登录凭据失效。";
            log(timeoutMsg);
            return new ColdStartResult(false, timeoutMsg);
        }
        catch (Exception ex)
        {
            ClearColdStartFlag();
            log($"冷启动异常：{ex.Message}");
            return new ColdStartResult(false, $"冷启动异常：{ex.Message}");
        }
        finally
        {
            Volatile.Write(ref runningFlag, 0);
        }
    }

    private static AutomationElement? FindButtonByText(AutomationElement window, string label, TreeWalker walker)
    {
        var btnCond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, label));
        var direct = window.FindFirst(TreeScope.Descendants, btnCond);
        if (direct != null)
            return direct;

        var txtCond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.NameProperty, label));
        var txt = window.FindFirst(TreeScope.Descendants, txtCond);
        if (txt == null)
            return null;

        var cur = txt;
        while (cur != null && cur.Current.ControlType != ControlType.Button)
            cur = walker.GetParent(cur);

        return cur;
    }

    private static void WriteColdStartFlag()
    {
        File.WriteAllText(AppPaths.ColdStartFlagPath, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), Encoding.UTF8);
    }

    private static void ClearColdStartFlag()
    {
        try
        {
            if (File.Exists(AppPaths.ColdStartFlagPath))
                File.Delete(AppPaths.ColdStartFlagPath);
        }
        catch { }
    }
}
