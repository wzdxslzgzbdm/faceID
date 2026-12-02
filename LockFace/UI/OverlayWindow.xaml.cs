using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenCvSharp;
using Window = System.Windows.Window;

namespace LockFace;

/// <summary>
/// 全屏遮挡窗：空闲触发后铺满屏幕；检测到键鼠动作时启动人脸识别，
/// 通过则关闭自己，失败 N 次或相机不可用则退到密码面板。
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly AppSettings _settings;
    private readonly FaceEngine _engine;
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _inputPoll;

    /// <summary>毛玻璃用的桌面截图，在窗口显示前就抓好。</summary>
    private readonly BitmapSource? _preCaptured;

    private CancellationTokenSource? _cts;
    private System.Drawing.Point _lastCursor;
    private bool _recognizing;
    private bool _closed;
    private bool _armed;
    private int _faceAttempts;

    /// <summary>流动渐变的动画驱动器；背景非渐变时为 null。</summary>
    private DispatcherTimer? _orbTimer;
    private DateTime _orbStart;
    private double _orbAngle;

    /// <summary>当前强调色，供状态文字复用。</summary>
    public Color AccentColor { get; set; } = Color.FromRgb(0x38, 0xBD, 0xF8);

    /// <summary>当前主文字色。</summary>
    public Color TextColor { get; set; } = Color.FromRgb(0xEA, 0xF2, 0xFF);

    public event EventHandler? Unlocked;
    public event EventHandler? Cancelled;

    public OverlayWindow(AppSettings settings, FaceEngine engine)
    {
        _settings = settings;
        _engine = engine;

        // 毛玻璃必须在窗口显示之前截屏，否则会截到遮罩自己。
        // 构造阶段窗口还没显示，是唯一干净的时机。
        _preCaptured = settings.Backdrop == OverlayBackdrop.FrostedGlass
            ? ScreenBlur.CaptureVirtualScreen()
            : null;

        InitializeComponent();

        // 铺满整个虚拟桌面（多显示器时也覆盖）
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false;
        Topmost = true;

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => UpdateClock();

        // 不用全局钩子：轮询光标位置 + 本窗口的键鼠事件就够了
        _inputPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _inputPoll.Tick += (_, _) => PollCursor();

        Loaded += OnLoaded;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += (_, _) => OnUserActivity();
        PreviewMouseMove += (_, _) => OnUserActivity();
        PreviewMouseWheel += (_, _) => OnUserActivity();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NativeMethods.ShowCursor(false);
        NativeMethods.SetThreadExecutionState(
            NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);

        var taskbar = NativeMethods.FindTaskbar();
        if (taskbar != IntPtr.Zero)
            NativeMethods.ShowWindow(taskbar, NativeMethods.SW_HIDE);

        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            ex |= NativeMethods.WS_EX_TOOLWINDOW;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        catch (Exception ex)
        {
            Store.Log($"遮罩置顶设置失败: {ex.Message}");
        }

        NativeMethods.GetCursorPos(out var p);
        _lastCursor = new System.Drawing.Point(p.X, p.Y);

        UpdateClock();
        _clock.Start();
        _inputPoll.Start();

        ApplyAppearance();

        PreviewBorder.Visibility = _settings.ShowCameraPreview ? Visibility.Visible : Visibility.Collapsed;
        PreviewHint.Text = "准备中…";

        // 遮罩刚弹出时本来就会有一次鼠标移动，先静默一小会儿再布防
        DispatcherTimer? arm = null;
        arm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        arm.Tick += (_, _) =>
        {
            arm?.Stop();
            _armed = true;
            StatusText.Text = "轻触任意键，或移动鼠标开始识别";
            StartRecognition();
        };
        arm.Start();
    }

    // ---------------- 外观 ----------------

    /// <summary>把用户配置的外观落到这个窗口上。</summary>
    private void ApplyAppearance()
    {
        ThemeApplier.ApplyToOverlay(this, _settings);

        // 时钟 / 日期
        ClockPanel.Visibility = _settings.OverlayShowsClock ? Visibility.Visible : Visibility.Collapsed;
        ClockText.FontSize = Math.Clamp(_settings.ClockFontSize, 48, 200);
        DateText.Visibility = _settings.ShowDate ? Visibility.Visible : Visibility.Collapsed;

        // 问候语
        if (!string.IsNullOrWhiteSpace(_settings.Greeting))
        {
            GreetingText.Text = _settings.Greeting;
            GreetingText.Visibility = Visibility.Visible;
        }

        // 垂直位置：把内容整体上下挪一挪
        var offset = (Math.Clamp(_settings.VerticalAnchor, 0.15, 0.85) - 0.5) * Height * 0.5;
        ContentLayer.Margin = new Thickness(0, -offset, 0, offset);

        ApplyBackdrop();

        // 淡入
        if (_settings.FadeInMs > 0)
        {
            RootGrid.Opacity = 0;
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(Math.Clamp(_settings.FadeInMs, 0, 2000)));
            RootGrid.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    /// <summary>按配置切换背景：渐变 / 纯色 / 图片 / 毛玻璃。</summary>
    private void ApplyBackdrop()
    {

        switch (_settings.Backdrop)
        {
            case OverlayBackdrop.FrostedGlass:
                ApplyFrostedBackdrop();
                return;

            case OverlayBackdrop.Image:
                if (ApplyImageBackdrop())
                    return;
                HideOrbs();
                ApplySolidBackdrop();
                return;

            case OverlayBackdrop.Solid:
                HideOrbs();
                ApplySolidBackdrop();
                return;

            default:
                ApplyGradientBackdrop();
                return;
        }
    }

    private void ApplyFrostedBackdrop()
    {
        HideOrbs();

        var shot = _preCaptured;
        if (shot is not null)
        {
            var blurred = ScreenBlur.Blur(shot, _settings.FrostRadius);
            BackdropImage.Source = blurred ?? shot;
            BackdropImage.Visibility = Visibility.Visible;
            BackdropDim.Visibility = Visibility.Visible;
            BackdropDim.Opacity = Math.Clamp(_settings.FrostDim, 0, 0.9);
            RootGrid.Background = Brushes.Black;
            Store.Log($"毛玻璃背景就绪（模糊半径 {_settings.FrostRadius}）");
            return;
        }

        Store.Log("截屏失败，回退为渐变背景");
        ApplyGradientBackdrop();
    }

    private bool ApplyImageBackdrop()
    {
        var bmp = ThemeApplier.TryLoadImage(_settings.BackdropImagePath);
        if (bmp is null)
        {
            Store.Log("背景图不可用，回退为纯色");
            return false;
        }

        BackdropImage.Source = bmp;
        BackdropImage.Visibility = Visibility.Visible;
        BackdropDim.Visibility = Visibility.Visible;
        BackdropDim.Opacity = Math.Clamp(_settings.BackdropImageDim, 0, 0.9);
        RootGrid.Background = Brushes.Black;
        return true;
    }

    private void ApplySolidBackdrop()
    {
        var c = ThemeApplier.ParseColor(_settings.SolidBackdropColor, "#0B1220");
        RootGrid.Background = new SolidColorBrush(c);

        // 纯色背景上按亮度自动选文字色，避免浅色底看不清
        if (!ThemeApplier.IsLightColor(c))
            return;

        ClockText.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1F, 0x2A));
        DateText.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0x53, 0x63));
        StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1F, 0x2A));
        DetailText.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0x53, 0x63));
        FootHint.Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x74, 0x85));
    }

    private void ApplyGradientBackdrop()
    {
        var accent = AccentColor;

        BackdropStop0.Color = ThemeApplier.Darken(accent, 0.72);
        BackdropStop1.Color = (Color)ColorConverter.ConvertFromString("#0B1220");
        BackdropStop2.Color = (Color)ColorConverter.ConvertFromString("#05080F");
        RootGrid.Background = BackdropBrush;

        // 光晕颜色跟随强调色
        Orb1Stop.Color = WithAlpha(ThemeApplier.Darken(accent, 0.35), 0x33);
        Orb2Stop.Color = WithAlpha(ThemeApplier.Darken(accent, 0.55), 0x26);
        Orb3Stop.Color = WithAlpha(ThemeApplier.Darken(accent, 0.25), 0x1F);

        if (OrbLayer is not null)
            OrbLayer.Visibility = Visibility.Visible;

        if (_settings.OrbAnimation)
            StartOrbAnimation();
        else
        {
            _orbStart = DateTime.UtcNow;
            PositionOrbs(0.8);
        }
    }

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    /// <summary>切换到非渐变背景时停掉动画并隐藏光晕，省电。</summary>
    private void HideOrbs()
    {
        _orbTimer?.Stop();
        _orbTimer = null;
        if (OrbLayer is not null)
            OrbLayer.Visibility = Visibility.Collapsed;
    }

    /// <summary>三团柔光沿不同椭圆轨迹缓慢漂移。</summary>
    private void StartOrbAnimation()
    {
        _orbStart = DateTime.UtcNow;
        _orbAngle = 0;
        _orbTimer?.Stop();

        PositionOrbs(0);

        _orbTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _orbTimer.Tick += (_, _) =>
        {
            if (_closed)
            {
                _orbTimer?.Stop();
                return;
            }

            _orbAngle += 0.012;
            PositionOrbs(_orbAngle);
        };
        _orbTimer.Start();
    }

    /// <summary>按角度计算三团光晕的位置。</summary>
    private void PositionOrbs(double angle)
    {
        if (OrbLayer is null)
            return;

        var w = ActualWidth > 0 ? ActualWidth : Width;
        var h = ActualHeight > 0 ? ActualHeight : Height;
        if (w <= 0 || h <= 0)
            return;

        var size = Math.Max(300, Math.Min(w, h) * 1.05);

        var s1 = size;
        var s2 = size * 0.82;
        var s3 = size * 0.70;

        Place(Orb1, 0.50 + 0.26 * Math.Cos(angle * 0.90),
                    0.34 + 0.18 * Math.Sin(angle * 0.70), s1, w, h);

        Place(Orb2, 0.30 + 0.20 * Math.Cos(angle * 0.55 + 2.1),
                    0.62 + 0.16 * Math.Sin(angle * 0.62 + 1.3), s2, w, h);

        Place(Orb3, 0.72 + 0.18 * Math.Cos(angle * 0.75 + 4.2),
                    0.40 + 0.20 * Math.Sin(angle * 0.50 + 3.4), s3, w, h);

        static void Place(FrameworkElement orb, double nx, double ny, double side,
                          double canvasW, double canvasH)
        {
            if (orb is null)
                return;

            orb.Width = side;
            orb.Height = side;
            Canvas.SetLeft(orb, nx * canvasW - side / 2);
            Canvas.SetTop(orb, ny * canvasH - side / 2);
        }
    }

    // ---------------- 时钟 ----------------

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = FormatSafe(now, _settings.ClockFormat, "HH:mm");
        DateText.Text = FormatSafe(now, _settings.DateFormat, "M月d日 dddd");
    }

    /// <summary>用户自定义的时间格式可能写错，兜底成默认格式而不是抛异常。</summary>
    private static string FormatSafe(DateTime now, string? format, string fallback)
    {
        if (string.IsNullOrWhiteSpace(format))
            return now.ToString(fallback);
        try
        {
            return now.ToString(format, new System.Globalization.CultureInfo("zh-CN"));
        }
        catch
        {
            return now.ToString(fallback);
        }
    }

    // ---------------- 输入 ----------------

    private void PollCursor()
    {
        if (_closed || !NativeMethods.GetCursorPos(out var p))
            return;

        var moved = Math.Abs(p.X - _lastCursor.X) > 2 || Math.Abs(p.Y - _lastCursor.Y) > 2;
        _lastCursor = new System.Drawing.Point(p.X, p.Y);

        if (moved)
            OnUserActivity();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (PasswordGate.IsConfigured(_settings))
                ShowPasswordPanel();
            else
                Finish(Unlocked);
            return;
        }

        // 屏蔽可能绕过遮罩的组合键
        if (e.Key is Key.LWin or Key.RWin or Key.System or Key.F4
            || (Keyboard.Modifiers & ModifierKeys.Alt) != 0
            || (Keyboard.Modifiers & ModifierKeys.Windows) != 0)
        {
            e.Handled = true;
        }

        OnUserActivity();
    }

    private void OnUserActivity()
    {
        if (_closed || !_armed || _recognizing)
            return;
        StartRecognition();
    }

    // ---------------- 识别 ----------------

    private async void StartRecognition()
    {
        if (_closed || _recognizing)
            return;

        _recognizing = true;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        var service = new FaceUnlockService(_settings, _engine);
        service.ReloadTemplate();

        SetStatus("正在识别…", "请正对屏幕，保持 2 秒");

        try
        {
            var result = await service.RunAsync(OnProgress, ct);

            if (_closed)
                return;

            Store.Log($"识别结果: {result.Outcome} score={result.BestScore:F3} " +
                      $"hits={result.Hits} frames={result.Frames} elapsed={result.ElapsedMs}ms");

            if (result.IsSuccess)
            {
                SetStatus("识别成功", "", "#4ADE80");
                _clock.Stop();
                _inputPoll.Stop();
                await Task.Delay(320);
                Finish(Unlocked);
                return;
            }

            HandleFailure(result);
        }
        catch (OperationCanceledException)
        {
            // 窗口已关闭
        }
        catch (Exception ex)
        {
            Store.Log($"识别异常: {ex}");
            HandleFailure(new UnlockResult(UnlockOutcome.CameraError, 0, 0, 0, 0, ex.Message));
        }
        finally
        {
            _recognizing = false;
            if (!_closed)
                PreviewHint.Text = "轻触任意键重试";
        }
    }

    private void OnProgress(double bestScore, int hits, int frames)
    {
        if (_closed)
            return;

        // 识别跑在后台线程，进度回调必须切回 UI 线程再动控件
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnProgress(bestScore, hits, frames)));
            return;
        }

        var need = Math.Max(1, _settings.ConsecutiveHits);
        if (hits > 0)
            SetStatus($"识别中… {hits}/{need}", $"相似度 {bestScore:F2}（阈值 {_settings.MatchThreshold:F2}）");
        else
            SetStatus("正在识别…", bestScore > 0
                ? $"相似度偏低 {bestScore:F2}（阈值 {_settings.MatchThreshold:F2}）"
                : "请正对屏幕");

        UpdateRing(frames);
    }

    private void UpdateRing(int frames)
    {
        var p = Math.Min(1.0, frames / 12.0);
        const double radius = 42;
        var angle = p * 359.9;
        var rad = (angle - 90) * Math.PI / 180;
        var x = 48 + radius * Math.Cos(rad);
        var y = 48 + radius * Math.Sin(rad);

        var fig = new PathFigure { StartPoint = new System.Windows.Point(48, 48 - radius) };
        fig.Segments.Add(new ArcSegment
        {
            Point = new System.Windows.Point(x, y),
            Size = new System.Windows.Size(radius, radius),
            IsLargeArc = angle > 180,
            SweepDirection = SweepDirection.Clockwise,
        });
        RingArc.Data = new PathGeometry(new[] { fig });
    }

    private void HandleFailure(UnlockResult result)
    {
        _faceAttempts++;

        var reason = result.Outcome switch
        {
            UnlockOutcome.CameraError => result.Detail ?? "摄像头不可用",
            UnlockOutcome.NoFace => "没有检测到人脸",
            UnlockOutcome.LowScore => $"识别未通过（相似度 {result.BestScore:F2}，阈值 {_settings.MatchThreshold:F2}）",
            _ => "识别失败",
        };

        Store.Log($"识别失败 [{reason}] 第 {_faceAttempts} 次");

        var hasPassword = PasswordGate.IsConfigured(_settings);

        // 相机不可用、或已经失败够次数：不再徒劳重试，直接给二次验证入口
        if (result.Outcome == UnlockOutcome.CameraError
            || _faceAttempts >= Math.Max(1, _settings.MaxFaceAttempts))
        {
            SetStatus("未通过验证", reason);
            ShowPasswordPanel();
            return;
        }

        // 还有重试机会：等下一次键鼠动作再试
        SetStatus("再试一次", reason);
        if (!hasPassword)
            SkipButton.Visibility = Visibility.Visible;
    }

    // ---------------- 密码兜底 ----------------

    private void ShowPasswordPanel()
    {
        _inputPoll.Stop();
        _clock.Stop();
        _armed = false;
        PreviewBorder.Visibility = Visibility.Collapsed;
        StatusText.Text = "请输入密码解除遮挡";
        DetailText.Text = "";

        if (PasswordGate.IsConfigured(_settings))
        {
            PasswordPanel.Visibility = Visibility.Visible;
            PasswordInput.Focus();
        }
        else
        {
            SkipButton.Visibility = Visibility.Visible;
        }
    }

    private void PasswordOk_Click(object sender, RoutedEventArgs e) => TryPassword();

    private void PasswordInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            TryPassword();
        }
    }

    private void TryPassword()
    {
        if (PasswordGate.Verify(_settings, PasswordInput.Password))
        {
            Store.Log("密码验证通过");
            Finish(Unlocked);
            return;
        }

        PasswordError.Text = "密码不正确";
        PasswordInput.Clear();
        PasswordInput.Focus();
        Store.Log("密码验证失败");
    }

    private void SkipButton_Click(object sender, RoutedEventArgs e) => Finish(Unlocked);

    // ---------------- 收尾 ----------------

    private void SetStatus(string title, string detail, string? color = null)
    {
        StatusText.Text = title;
        StatusText.Foreground = color is null
            ? new SolidColorBrush(TextColor)
            : new SolidColorBrush(ThemeApplier.ParseColor(color, TextColor));
        DetailText.Text = detail;
    }

    private void Finish(EventHandler? which)
    {
        if (_closed)
            return;
        _closed = true;

        RestoreSystemState();

        if (which is not null)
            which(this, EventArgs.Empty);

        try
        {
            PreviewImage.Source = null;
            Close();
        }
        catch
        {
            // ignore
        }
    }

    private void RestoreSystemState()
    {
        _clock.Stop();
        _inputPoll.Stop();
        _orbTimer?.Stop();
        _orbTimer = null;
        _cts?.Cancel();

        try
        {
            NativeMethods.ShowCursor(true);
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
            var taskbar = NativeMethods.FindTaskbar();
            if (taskbar != IntPtr.Zero)
                NativeMethods.ShowWindow(taskbar, NativeMethods.SW_SHOW);
        }
        catch (Exception ex)
        {
            Store.Log($"恢复系统状态失败: {ex.Message}");
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closed)
            return;

        _closed = true;
        RestoreSystemState();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    public void ForceClose()
    {
        try
        {
            _closed = true;
            RestoreSystemState();
            Close();
        }
        catch
        {
            // ignore
        }
    }
}
