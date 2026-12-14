using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Automation;

namespace SubGuardManager;

public sealed record ColdStartResult(bool Success, string Message, bool ShouldSuppressRetry = false);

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
            var clickedLogin = false;
            var loginReadyTicks = 0;
            var qrHintLogged = false;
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

                var sawDashboardOrLoggingIn = false;
                AutomationElement? pendingLoginBtn = null;
                AutomationElement? pendingLoginWin = null;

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
                                var okBtn = FindButtonByIdOrText(win, null, "确定", walker);
                                if (IsInteractable(okBtn) &&
                                    okBtn!.TryGetCurrentPattern(InvokePattern.Pattern, out var okPattern))
                                {
                                    ((InvokePattern)okPattern).Invoke();
                                    changelogClickedAt = DateTime.UtcNow;
                                    clickedStart = false;
                                    clickedLogin = false;
                                    loginReadyTicks = 0;
                                    WriteColdStartFlag();
                                    log("检测到启动器【更新日志】弹窗，已自动点击【确定】，等待安装更新并重启...");
                                    sawDashboardOrLoggingIn = true;
                                    continue;
                                }
                            }

                            // 2. 检测到【更新游戏】时安全中止
                            var updBtn = FindButtonByIdOrText(win, null, "更新游戏", walker);
                            if (IsOnScreen(updBtn))
                            {
                                ClearColdStartFlag();
                                log("检测到【更新游戏】按钮，说明游戏需要更新，已安全中止冷启动。");
                                return new ColdStartResult(false, "检测到游戏需要更新，已安全跳过本次冷启动。", ShouldSuppressRetry: true);
                            }

                            // 3. 查找并点击【启动游戏】
                            var startBtn = FindButtonByIdOrText(win, null, "启动游戏", walker);
                            if (IsOnScreen(startBtn))
                            {
                                sawDashboardOrLoggingIn = true;
                                if (!clickedStart && IsInteractable(startBtn) &&
                                    startBtn!.TryGetCurrentPattern(InvokePattern.Pattern, out var startPattern))
                                {
                                    ((InvokePattern)startPattern).Invoke();
                                    clickedStart = true;
                                    log("已自动点击【启动游戏】按钮，等待 ffxiv_dx11 拉起...");
                                }
                                continue;
                            }

                            // 4. 若启动器正在执行自动登录，等待其完成
                            if (HasVisibleText(win, "正在登录"))
                            {
                                sawDashboardOrLoggingIn = true;
                                continue;
                            }

                            // 5. 候选：停留在主登录页（例如短期快速登录 TGT 过期回退到登录页），记录可点击的【登录】按钮
                            if (!clickedLogin && pendingLoginBtn == null)
                            {
                                var loginBtn = FindButtonByIdOrText(win, "LoginButton", "登录", walker);
                                if (IsInteractable(loginBtn))
                                {
                                    pendingLoginBtn = loginBtn;
                                    pendingLoginWin = win;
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

                // 若连续两次轮询都停留在登录页且非扫码模式，自动点击一次【登录】以触发已保存凭据续期登录
                if (!sawDashboardOrLoggingIn && !clickedLogin && pendingLoginBtn != null && pendingLoginWin != null)
                {
                    try
                    {
                        if (IsQrCodeLoginMode(pendingLoginWin))
                        {
                            loginReadyTicks = 0;
                            if (!qrHintLogged)
                            {
                                qrHintLogged = true;
                                log("检测到启动器当前为扫码登录模式，等待手动扫码完成登录...");
                            }
                        }
                        else
                        {
                            loginReadyTicks++;
                            if (loginReadyTicks >= 2 &&
                                IsInteractable(pendingLoginBtn) &&
                                pendingLoginBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var loginPattern))
                            {
                                ((InvokePattern)loginPattern).Invoke();
                                clickedLogin = true;
                                clickedStart = false;
                                loginReadyTicks = 0;
                                log("检测到快速登录会话已失效并停留在登录页，已自动点击【登录】使用已保存凭据重新登录...");
                            }
                        }
                    }
                    catch
                    {
                        loginReadyTicks = 0;
                    }
                }
                else
                {
                    loginReadyTicks = 0;
                }

                Thread.Sleep(2000);
            }

            ClearColdStartFlag();
            var timeoutMsg = $"超时（{timeoutSec} 秒）未拉起游戏，可能触发了登录风控、需要手机确认或长期登录凭据失效。";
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

    private static bool IsOnScreen(AutomationElement? el)
    {
        if (el == null)
            return false;

        try
        {
            if (el.Current.IsOffscreen)
                return false;

            var rect = el.Current.BoundingRectangle;
            return !rect.IsEmpty &&
                   !double.IsInfinity(rect.Width) && !double.IsInfinity(rect.Height) &&
                   rect.Width > 1 && rect.Height > 1;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsInteractable(AutomationElement? el)
    {
        if (!IsOnScreen(el))
            return false;

        try
        {
            return el!.Current.IsEnabled;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasVisibleText(AutomationElement window, string text)
    {
        try
        {
            var cond = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.NameProperty, text));
            var matches = window.FindAll(TreeScope.Descendants, cond);
            if (matches == null)
                return false;

            for (var i = 0; i < matches.Count; i++)
            {
                if (IsOnScreen(matches[i]))
                    return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool IsQrCodeLoginMode(AutomationElement window)
    {
        try
        {
            var combo = window.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "LoginTypeSelection"));
            if (combo != null && IsOnScreen(combo))
            {
                if ((combo.Current.Name ?? string.Empty).Contains("扫码", StringComparison.Ordinal))
                    return true;

                var texts = combo.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                if (texts != null)
                {
                    for (var i = 0; i < texts.Count; i++)
                    {
                        var t = texts[i];
                        if (IsOnScreen(t) && (t.Current.Name ?? string.Empty).Contains("扫码", StringComparison.Ordinal))
                            return true;
                    }
                }
            }

            var userBox = window.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "LoginUsername"));
            var fastCheck = window.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "FastLoginCheckBox"));
            var wegameCheck = window.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "ReadWeGameInfoCheckBox"));

            if (IsOnScreen(fastCheck) && !IsOnScreen(userBox) && !IsOnScreen(wegameCheck))
                return true;
        }
        catch
        {
        }

        return false;
    }

    private static AutomationElement? FindButtonByIdOrText(AutomationElement window, string? automationId, string label, TreeWalker walker)
    {
        if (!string.IsNullOrWhiteSpace(automationId))
        {
            var idCond = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
            var idMatches = window.FindAll(TreeScope.Descendants, idCond);
            if (idMatches != null)
            {
                for (var i = 0; i < idMatches.Count; i++)
                {
                    if (IsOnScreen(idMatches[i]))
                        return idMatches[i];
                }
            }
        }

        var btnCond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, label));
        var btnMatches = window.FindAll(TreeScope.Descendants, btnCond);
        if (btnMatches != null)
        {
            for (var i = 0; i < btnMatches.Count; i++)
            {
                if (IsOnScreen(btnMatches[i]))
                    return btnMatches[i];
            }
        }

        var txtCond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.NameProperty, label));
        var txtMatches = window.FindAll(TreeScope.Descendants, txtCond);
        if (txtMatches != null)
        {
            for (var i = 0; i < txtMatches.Count; i++)
            {
                var txt = txtMatches[i];
                if (!IsOnScreen(txt))
                    continue;

                var cur = txt;
                while (cur != null && cur.Current.ControlType != ControlType.Button)
                    cur = walker.GetParent(cur);

                if (cur != null && IsOnScreen(cur))
                    return cur;
            }
        }

        return null;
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
