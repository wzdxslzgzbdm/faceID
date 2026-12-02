using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LockFace.UiProbe;

/// <summary>
/// UI 冒烟验证：把每个窗口真实渲染出来存成 PNG，并捕获任何 XAML/绑定异常。
/// 这样即使没有肉眼可见的调试环境，也能确认界面确实能正常布局和绘制。
/// </summary>
internal static class Program
{
    private static string _outDir = "";
    private static string _logPath = "";

    private static void Write(string msg)
    {
        try { File.AppendAllText(_logPath, msg + Environment.NewLine, new System.Text.UTF8Encoding(true)); }
        catch { }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
        catch { /* 无控制台时忽略 */ }

        _outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(_outDir);
        _logPath = Path.Combine(_outDir, "probe.log");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // 主程序在 App.xaml 里合并了 Theme.xaml；探针没有跑 App.xaml，
        // 所以这里手动挂上同一份资源字典，否则窗口里的 StaticResource 会找不到。
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/LockFace;component/UI/Theme.xaml"),
        });

        var failures = 0;

        app.Startup += (_, _) =>
        {
            try
            {
                var settings = Store.Load();
                // 用一组能覆盖各分支的外观配置
                // 注意：不要在这里覆盖 AccentColor / TextColor 等外观项，
                // 否则验证「配置是否生效」时会被默认值掩盖。只设测试必需的最小集合。
                settings.Greeting = string.IsNullOrEmpty(settings.Greeting) ? "欢迎回来" : settings.Greeting;
                settings.OverlayShowsClock = true;
                settings.ShowDate = true;
                settings.FadeInMs = 0;   // 探针不需要动画，否则截到的是半透明帧

                using var engine = new FaceEngine();

                // 1. 设置窗：每页都用新实例（窗口关闭后不能再 Show）
                RenderWindow(new SettingsWindow(settings, engine), "01-settings-trigger.png");

                foreach (var (tag, name) in new[]
                         {
                             ("1", "02-settings-appearance.png"),
                             ("2", "03-settings-backdrop.png"),
                             ("3", "04-settings-behavior.png"),
                             ("4", "05-settings-security.png"),
                             ("5", "06-settings-selftest.png"),
                         })
                {
                    var win = new SettingsWindow(settings, engine);
                    var nav = FindByName<System.Windows.Controls.RadioButton>(win, "Nav" + NameOf(tag));
                    if (nav is not null)
                    {
                        nav.IsChecked = true;
                        nav.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    }
                    RenderWindow(win, name);
                }

                // 2. 取色器
                var picker = new ColorPickerDialog(Color.FromRgb(0x38, 0xBD, 0xF8));
                RenderWindow(picker, "07-colorpicker.png");

                // 3. 密码设置
                var pwd = new PasswordSetupDialog();
                RenderWindow(pwd, "08-password-setup.png");

                // 4. 遮罩窗（渐变 / 纯色 / 图片三种背景）
                settings.Backdrop = OverlayBackdrop.Gradient;
                RenderWindow(new OverlayWindow(settings, engine), "09-overlay-gradient.png");

                settings.Backdrop = OverlayBackdrop.Solid;
                settings.SolidBackdropColor = "#1E1B4B";
                RenderWindow(new OverlayWindow(settings, engine), "10-overlay-solid.png");

                // 浅色背景：验证文字自动转深色
                settings.SolidBackdropColor = "#E2E8F0";
                RenderWindow(new OverlayWindow(settings, engine), "11-overlay-solid-light.png");

                // 毛玻璃：先摆一个已知图案在屏幕上，再渲染遮罩
                settings.Backdrop = OverlayBackdrop.FrostedGlass;
                settings.FrostRadius = 30;
                settings.FrostDim = 0.25;
                ShowTestPattern();
                RenderWindow(new OverlayWindow(settings, engine), "12-overlay-frosted.png");

                // 流动光晕：间隔一段时间抓两帧，验证画面确实在变
                settings.Backdrop = OverlayBackdrop.Gradient;
                settings.OrbAnimation = true;
                RenderAnimationFrames(settings, engine, "13-orb", 2400);

                Write($"完成，图片输出到 {_outDir}");
            }
            catch (Exception ex)
            {
                Write($"[FAIL] 渲染异常: {ex.GetType().Name}: {ex.Message}");
                Write(ex.StackTrace);
                failures++;
            }
            finally
            {
                app.Shutdown();
            }
        };

        app.DispatcherUnhandledException += (_, e) =>
        {
            Write($"[FAIL] 未处理异常: {e.Exception.GetType().Name}: {e.Exception.Message}");
            failures++;
            e.Handled = true;
        };

        app.Run();
        Write(failures == 0 ? "结果：UI 全部渲染成功" : $"结果：{failures} 项失败");
        return failures == 0 ? 0 : 1;
    }

    private static string NameOf(string tag) => tag switch
    {
        "1" => "Appearance",
        "2" => "Backdrop",
        "3" => "Behavior",
        "4" => "Security",
        "5" => "Diagnose",
        _ => "Trigger",
    };

    /// <summary>
    /// 对同一个窗口隔一段时间连拍几帧，用来验证「动画真的在动」。
    /// 光晕是渐变，位移后像素必然变化。
    /// </summary>
    private static void RenderAnimationFrames(AppSettings settings, FaceEngine engine,
        string prefix, int totalMs)
    {
        var win = new OverlayWindow(settings, engine);
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -10000;
        win.Top = -10000;
        win.ShowInTaskbar = false;
        win.Show();
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        win.UpdateLayout();

        var frames = 3;
        var step = totalMs / frames;

        for (var i = 0; i < frames; i++)
        {
            // 关键：要让 DispatcherTimer 真正跑起来，必须泵消息队列。
            // 单纯 Invoke(Background) 会把队列堵住，定时器回调永远排不到。
            var until = DateTime.UtcNow.AddMilliseconds(step);
            while (DateTime.UtcNow < until)
            {
                var frame = new DispatcherFrame();
                var t = new DispatcherTimer(DispatcherPriority.Normal, win.Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(20),
                };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    frame.Continue = false;
                };
                t.Start();
                Dispatcher.PushFrame(frame);
            }

            // 窗口若已关闭就抓不到了，明确报错而不是静默产出废帧
            if (!win.IsVisible)
            {
                Write($"  [FAIL] {prefix}-f{i}.png 窗口已关闭，无法采样");
                break;
            }

            var w = (int)Math.Ceiling(win.ActualWidth);
            var h = (int)Math.Ceiling(win.ActualHeight);
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(win);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            var path = Path.Combine(_outDir, $"{prefix}-f{i}.png");
            using (var fs = File.Create(path))
                enc.Save(fs);

            Write($"  [OK] {prefix}-f{i}.png  {w}x{h}");
        }

        win.Close();
    }

    private static T? FindByName<T>(FrameworkElement root, string name) where T : FrameworkElement
        => root.FindName(name) as T;

    /// <summary>
    /// 在屏幕上摆一张高对比度测试图（黑白方块），
    /// 用来验证毛玻璃确实把细节糊掉了，而不是原样显示。
    /// </summary>
    private static void ShowTestPattern()
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Background = Brushes.White,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
            Width = SystemParameters.PrimaryScreenWidth,
            Height = SystemParameters.PrimaryScreenHeight,
        };

        // 黑白棋盘格：模糊后应该变成均匀灰，边缘消失
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 12, Columns = 20 };
        for (var i = 0; i < 12 * 20; i++)
        {
            var cell = new System.Windows.Controls.Border
            {
                Background = (i + i / 20) % 2 == 0 ? Brushes.Black : Brushes.White,
            };
            grid.Children.Add(cell);
        }

        win.Content = grid;
        win.Show();
        win.UpdateLayout();
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        System.Threading.Thread.Sleep(350);

        // 记录测试图，稍后用于对比
        var w = (int)win.Width;
        var h = (int)win.Height;
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(win);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(Path.Combine(_outDir, "00-screen-pattern.png")))
            enc.Save(fs);

        win.Close();
        System.Threading.Thread.Sleep(120);
    }

    /// <summary>把窗口真实布局并渲染成 PNG。</summary>
    private static void RenderWindow(Window win, string fileName)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -10000;   // 挪到屏幕外，避免遮住操作
        win.Top = -10000;
        win.ShowInTaskbar = false;
        win.Show();

        // 让 WPF 完成一轮布局与渲染
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        win.UpdateLayout();
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        System.Threading.Thread.Sleep(120);

        var w = (int)Math.Ceiling(win.ActualWidth);
        var h = (int)Math.Ceiling(win.ActualHeight);
        if (w <= 0 || h <= 0)
        {
            w = (int)win.Width;
            h = (int)win.Height;
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(win);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        var path = Path.Combine(_outDir, fileName);
        using (var fs = File.Create(path))
            encoder.Save(fs);

        Write($"  [OK] {fileName}  {w}x{h}");

        win.Close();
    }
}
