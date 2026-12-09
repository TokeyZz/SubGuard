using System.Threading;
using System.Windows;

namespace SubGuardManager;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Local\\FF14SubGuardManager_SingleInstance";
    private const string WakeEventName = "Local\\FF14SubGuardManager_WakeUp";

    private Mutex? singleInstanceMutex;
    private EventWaitHandle? wakeEvent;
    private MainWindow? mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        singleInstanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // 已有后台实例（即使托盘已隐藏），发信号唤出主窗口后退出当前副本
            try
            {
                using var evt = EventWaitHandle.OpenExisting(WakeEventName);
                evt.Set();
            }
            catch { }

            Shutdown();
            return;
        }

        wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        mainWindow = new MainWindow(startMinimized);
        MainWindow = mainWindow;
        if (!startMinimized)
            mainWindow.Show();

        // 后台线程监听“再次双击 exe 唤出主窗口”信号
        var watcher = new Thread(() =>
        {
            while (wakeEvent != null)
            {
                try
                {
                    if (wakeEvent.WaitOne())
                    {
                        Dispatcher.BeginInvoke(() => mainWindow?.BringToFront());
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true
        };
        watcher.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { wakeEvent?.Dispose(); } catch { }
        try { singleInstanceMutex?.ReleaseMutex(); } catch { }
        try { singleInstanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
