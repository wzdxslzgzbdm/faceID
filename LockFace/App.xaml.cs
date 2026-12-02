using System.Windows;

namespace LockFace;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static FaceEngine? Engine { get; private set; }

    private TrayIcon? _tray;
    private IdleMonitor? _idle;
    private OverlayWindow? _overlay;
    private SettingsWindow? _settingsWindow;
    private EnrollWindow? _enrollWindow;
    private bool _busy;

    /// <summary>由自启项传入：启动后直接进托盘，不弹注册向导。</summary>
    public static bool StartMinimized { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Settings = Store.Load();
        StartMinimized = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        Store.Log($"启动 LockFace v{typeof(App).Assembly.GetName().Version} args=[{string.Join(' ', e.Args)}]");

        Engine = new FaceEngine();
        _tray = new TrayIcon();
        _tray.ApplySettings(Settings);
        _tray.OpenRequested += (_, _) => ShowSettings();
        _tray.EnrollRequested += (_, _) => ShowEnroll();
        _tray.LockNowRequested += (_, _) => LockNow();
        _tray.ExitRequested += (_, _) => ExitApp();

        _idle = new IdleMonitor(Settings);
        _idle.IdleReached += (_, _) => BeginOverlay();

        if (TemplateStore.Exists && Settings.RunAtStartup != StartupManager.IsEnabled())
        {
            // 只在用户改过设置时同步，避免每次启动都摸注册表
            StartupManager.SetEnabled(Settings.RunAtStartup);
        }

        if (Settings.IsEnrolled && TemplateStore.Exists)
        {
            if (_tray is not null)
                _tray.ShowBalloon("LockFace 已在后台运行", $"空闲 {Settings.IdleSeconds} 秒后自动遮挡");
            _idle.Start();

            // 调试 / 首次配置用：直接打开设置窗
            if (e.Args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
                ShowSettings();
        }
        else
        {
            Store.Log("尚未注册人脸，打开注册向导");
            ShowEnroll(firstRun: true);
        }
    }

    // ---------------- 遮罩流程 ----------------

    private void BeginOverlay()
    {
        if (_busy || _overlay is not null)
            return;
        if (!TemplateStore.Exists)
        {
            _idle?.Reset();
            return;
        }

        _busy = true;
        _overlay = new OverlayWindow(Settings, Engine!);
        _overlay.Unlocked += (_, _) =>
        {
            _overlay = null;
            _busy = false;
            _idle?.Reset();
            _tray?.ShowBalloon("已通过人脸识别解锁", "遮罩已解除");
        };
        _overlay.Cancelled += (_, _) =>
        {
            _overlay = null;
            _busy = false;
            _idle?.Reset();
        };
        _overlay.Show();
        _overlay.Activate();
    }

    /// <summary>托盘菜单里的「立即遮挡」，方便手动测试。</summary>
    public void LockNow()
    {
        if (_busy)
            return;
        BeginOverlay();
    }

    // ---------------- 窗口 ----------------

    public void ShowSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(Settings, Engine!);
        _settingsWindow.SettingsSaved += (_, _) =>
        {
            _tray?.ApplySettings(Settings);
            _idle?.Stop();
            if (Settings.IsEnrolled && TemplateStore.Exists)
                _idle?.Start();
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void ShowEnroll() => ShowEnroll(firstRun: false);

    private void ShowEnroll(bool firstRun)
    {
        if (_enrollWindow is { IsLoaded: true })
        {
            _enrollWindow.Activate();
            return;
        }

        _enrollWindow = new EnrollWindow(Settings, Engine!, firstRun);
        _enrollWindow.Enrolled += (_, _) =>
        {
            _idle?.Stop();
            _idle?.Start();
            _tray?.ShowBalloon("人脸注册完成", "空闲后将自动遮挡，可用人脸解锁");
            _enrollWindow = null;
        };
        _enrollWindow.Cancelled += (_, _) =>
        {
            _enrollWindow = null;
            if (firstRun && !TemplateStore.Exists)
            {
                if (_tray is not null)
                    _tray.ShowBalloon("尚未注册人脸", "可从托盘菜单重新打开注册向导");
                _idle?.Stop();
            }
        };
        _enrollWindow.Closed += (_, _) => _enrollWindow = null;
        _enrollWindow.Show();
        _enrollWindow.Activate();
    }

    public void ReloadSettings()
    {
        Settings = Store.Load();
    }

    private void ExitApp()
    {
        Store.Log("用户退出");
        _idle?.Stop();
        _idle?.Dispose();
        _overlay?.ForceClose();
        _tray?.Dispose();
        Engine?.Dispose();
        Shutdown();
    }
}
