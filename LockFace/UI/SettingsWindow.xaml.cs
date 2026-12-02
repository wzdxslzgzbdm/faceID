using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OpenCvSharp;
using Window = System.Windows.Window;

namespace LockFace;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly FaceEngine _engine;
    private bool _loading = true;

    /// <summary>毛玻璃预览用的截图缓存，避免每次拖滑杆都重新截屏。</summary>
    private BitmapSource? _previewShot;

    public event EventHandler? SettingsSaved;

    public SettingsWindow(AppSettings settings, FaceEngine engine)
    {
        _settings = settings;
        _engine = engine;
        InitializeComponent();

        LoadFromSettings();

        _loading = false;
        RefreshLabels();
        RefreshStatus();
        ApplyPreview();
    }

    // ---------------- 载入 / 收集 ----------------

    private void LoadFromSettings()
    {
        // 触发与识别
        IdleSlider.Value = Math.Clamp(_settings.IdleSeconds, 10, 1800);
        ThresholdSlider.Value = Math.Clamp(_settings.MatchThreshold, 0.2, 0.8);
        HitsSlider.Value = Math.Clamp(_settings.ConsecutiveHits, 1, 8);
        AttemptsSlider.Value = Math.Clamp(_settings.MaxFaceAttempts, 1, 5);

        // 外观
        ShowClockCheck.IsChecked = _settings.OverlayShowsClock;
        ClockFormatBox.Text = _settings.ClockFormat;
        DateFormatBox.Text = _settings.DateFormat;
        FontSizeSlider.Value = Math.Clamp(_settings.ClockFontSize, 48, 160);
        AnchorSlider.Value = Math.Clamp(_settings.VerticalAnchor, 0.2, 0.8);
        GreetingBox.Text = _settings.Greeting;
        PreviewCheck.IsChecked = _settings.ShowCameraPreview;
        FadeSlider.Value = Math.Clamp(_settings.FadeInMs, 0, 1200);
        AccentSwatch.Background = ThemeApplier.Brush(_settings.AccentColor, "#38BDF8");
        TextSwatch.Background = ThemeApplier.Brush(_settings.TextColor, "#EAF2FF");

        // 背景
        var backdrop = _settings.Backdrop;
        BdGradient.IsChecked = backdrop == OverlayBackdrop.Gradient;
        BdSolid.IsChecked = backdrop == OverlayBackdrop.Solid;
        BdImage.IsChecked = backdrop == OverlayBackdrop.Image;
        BdFrost.IsChecked = backdrop == OverlayBackdrop.FrostedGlass;
        SolidSwatch.Background = ThemeApplier.Brush(_settings.SolidBackdropColor, "#0B1220");
        ImagePathBox.Text = _settings.BackdropImagePath;
        DimSlider.Value = Math.Clamp(_settings.BackdropImageDim, 0, 0.9);
        OrbCheck.IsChecked = _settings.OrbAnimation;
        FrostSlider.Value = Math.Clamp(_settings.FrostRadius, 4, 60);
        FrostDimSlider.Value = Math.Clamp(_settings.FrostDim, 0, 0.9);
        UpdateBackdropPanels();

        // 行为
        StartupCheck.IsChecked = StartupManager.IsEnabled();
        QuietCheck.IsChecked = _settings.QuietMode;
        LockNowCheck.IsChecked = _settings.ShowLockNowMenu;

        // 安全
        DataPathBox.Text = Store.RootDir;
    }

    private void CollectInto(AppSettings s)
    {
        s.IdleSeconds = (int)IdleSlider.Value;
        s.MatchThreshold = Math.Round(ThresholdSlider.Value, 2);
        s.ConsecutiveHits = (int)HitsSlider.Value;
        s.MaxFaceAttempts = (int)AttemptsSlider.Value;

        s.OverlayShowsClock = ShowClockCheck.IsChecked == true;
        s.ClockFormat = string.IsNullOrWhiteSpace(ClockFormatBox.Text) ? "HH:mm" : ClockFormatBox.Text.Trim();
        s.DateFormat = string.IsNullOrWhiteSpace(DateFormatBox.Text) ? "M月d日 dddd" : DateFormatBox.Text.Trim();
        s.ClockFontSize = (int)FontSizeSlider.Value;
        s.VerticalAnchor = Math.Round(AnchorSlider.Value, 2);
        s.Greeting = GreetingBox.Text.Trim();
        s.ShowCameraPreview = PreviewCheck.IsChecked == true;
        s.FadeInMs = (int)FadeSlider.Value;

        s.Backdrop = BdFrost.IsChecked == true ? OverlayBackdrop.FrostedGlass
                   : BdImage.IsChecked == true ? OverlayBackdrop.Image
                   : BdSolid.IsChecked == true ? OverlayBackdrop.Solid
                   : OverlayBackdrop.Gradient;
        s.BackdropImageDim = Math.Round(DimSlider.Value, 2);
        s.BackdropImagePath = ImagePathBox.Text.Trim();
        s.OrbAnimation = OrbCheck.IsChecked == true;
        s.FrostRadius = Math.Round(FrostSlider.Value, 0);
        s.FrostDim = Math.Round(FrostDimSlider.Value, 2);

        s.RunAtStartup = StartupCheck.IsChecked == true;
        s.QuietMode = QuietCheck.IsChecked == true;
        s.ShowLockNowMenu = LockNowCheck.IsChecked == true;
    }

    // ---------------- 标签与预览 ----------------

    private void RefreshLabels()
    {
        var idle = IdleSlider.Value;
        IdleValueText.Text = idle >= 60
            ? $"{idle / 60:0.#} 分钟"
            : $"{idle:0} 秒";
        ThresholdValueText.Text = ThresholdSlider.Value.ToString("0.00");
        HitsValueText.Text = $"{HitsSlider.Value:0} 帧";
        AttemptsValueText.Text = $"{AttemptsSlider.Value:0} 次";
        FontSizeValueText.Text = $"{FontSizeSlider.Value:0}";

        var anchor = AnchorSlider.Value;
        AnchorValueText.Text = Math.Abs(anchor - 0.5) < 0.03 ? "居中"
            : anchor < 0.5 ? $"偏上 {((0.5 - anchor) * 100):0}%"
            : $"偏下 {((anchor - 0.5) * 100):0}%";

        FadeValueText.Text = FadeSlider.Value <= 0 ? "关闭" : $"{FadeSlider.Value:0} ms";
        DimValueText.Text = $"{DimSlider.Value * 100:0}%";
        if (FrostValueText is not null)
            FrostValueText.Text = $"{FrostSlider.Value:0}";
        if (FrostDimValueText is not null)
            FrostDimValueText.Text = $"{FrostDimSlider.Value * 100:0}%";
    }

    private void RefreshStatus()
    {
        var tpl = TemplateStore.Load();
        TemplateStatusText.Text = tpl is null
            ? "当前没有注册人脸。遮罩只能用密码解除。"
            : $"已注册人脸模板：{tpl.Length} 维特征，DPAPI 加密，仅本机当前用户可解密。";

        PasswordStatusText.Text = PasswordGate.IsConfigured(_settings)
            ? "已设置兜底密码。相机不可用或识别失败时会要求输入它。"
            : "尚未设置兜底密码。建议设置一个，否则相机出问题时会被锁在外面。";
        PasswordStatusText.Foreground = PasswordGate.IsConfigured(_settings)
            ? (Brush)FindResource("TextMutedBrush")
            : ThemeApplier.Brush("#FBBF24", "#FBBF24");
    }

    private void UpdateBackdropPanels()
    {
        if (SolidPanel is null || ImagePanel is null)
            return;
        SolidPanel.Visibility = BdSolid.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ImagePanel.Visibility = BdImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (FrostPanel is not null)
            FrostPanel.Visibility = BdFrost.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (GradientPanel is not null)
            GradientPanel.Visibility = BdGradient.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>把当前界面上的选择反映到右侧小预览里。</summary>
    private void ApplyPreview()
    {
        if (_loading || PreviewClock is null)
            return;

        var accent = ThemeApplier.ParseColor(_settings.AccentColor, "#38BDF8");
        var text = ThemeApplier.ParseColor(_settings.TextColor, "#EAF2FF");

        // 时钟预览
        var now = DateTime.Now;
        PreviewClock.Text = FormatSafe(now, ClockFormatBox.Text, "HH:mm");
        PreviewClock.FontSize = Math.Clamp(FontSizeSlider.Value * 0.36, 16, 44);
        PreviewDate.Text = FormatSafe(now, DateFormatBox.Text, "M月d日 dddd");

        // 背景预览
        PreviewGradientBackdrop(accent, text);

        // 强调色预览
        PreviewClock.Foreground = new SolidColorBrush(text);
        PreviewDate.Foreground = new SolidColorBrush(ThemeApplier.Darken(text, 0.4));
    }

    private void PreviewGradientBackdrop(Color accent, Color text)
    {
        if (PreviewImageLayer is null)
            return;

        // 毛玻璃：现场截一张桌面缩略图做预览
        if (BdFrost.IsChecked == true)
        {
            var shot = _previewShot ??= ScreenBlur.CaptureVirtualScreen();
            if (shot is not null)
            {
                var small = ScreenBlur.Blur(shot, FrostSlider.Value, downscale: 8);
                if (small is not null)
                {
                    PreviewImageLayer.Source = small;
                    PreviewImageLayer.Visibility = Visibility.Visible;
                    PreviewDimLayer.Visibility = Visibility.Visible;
                    PreviewDimLayer.Opacity = FrostDimSlider.Value;
                    PreviewSurface.Background = Brushes.Black;
                    return;
                }
            }
        }

        if (BdImage.IsChecked == true)
        {
            var bmp = ThemeApplier.TryLoadImage(ImagePathBox.Text);
            if (bmp is not null)
            {
                PreviewImageLayer.Source = bmp;
                PreviewImageLayer.Visibility = Visibility.Visible;
                PreviewDimLayer.Visibility = Visibility.Visible;
                PreviewDimLayer.Opacity = DimSlider.Value;
                PreviewSurface.Background = Brushes.Black;
                return;
            }
        }

        PreviewImageLayer.Visibility = Visibility.Collapsed;
        PreviewDimLayer.Visibility = Visibility.Collapsed;

        if (BdSolid.IsChecked == true)
        {
            var c = ((SolidColorBrush)SolidSwatch.Background).Color;
            PreviewSurface.Background = new SolidColorBrush(c);
            return;
        }

        PreviewStop0.Color = ThemeApplier.Darken(accent, 0.72);
        PreviewStop1.Color = Color.FromRgb(0x0B, 0x12, 0x20);
        PreviewStop2.Color = Color.FromRgb(0x05, 0x08, 0x0F);
        PreviewSurface.Background = PreviewBackdrop;
    }

    private static string FormatSafe(DateTime now, string? format, string fallback)
    {
        if (string.IsNullOrWhiteSpace(format))
            return now.ToString(fallback);
        try { return now.ToString(format, new System.Globalization.CultureInfo("zh-CN")); }
        catch { return now.ToString(fallback); }
    }

    // ---------------- 事件 ----------------

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (Page0 is null || sender is not RadioButton rb || rb.Tag is null)
            return;

        var index = int.Parse(rb.Tag.ToString()!);
        var pages = new[] { Page0, Page1, Page2, Page3, Page4, Page5 };
        for (var i = 0; i < pages.Length; i++)
            pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;

        PaneScroll?.ScrollToTop();
    }

    private void AnySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
            return;
        RefreshLabels();
        SyncDraftFromUi();
        ApplyPreview();
    }

    private void AnyText_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading)
            return;
        SyncDraftFromUi();
        ApplyPreview();
    }

    private void Backdrop_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        UpdateBackdropPanels();
        SyncDraftFromUi();
        ApplyPreview();
    }

    /// <summary>把界面值先写进 settings 的影子副本，好让预览用到最新值。</summary>
    private void SyncDraftFromUi()
    {
        if (AccentSwatch is null)
            return;
        _settings.AccentColor = ((SolidColorBrush)AccentSwatch.Background).Color.ToString();
        _settings.TextColor = ((SolidColorBrush)TextSwatch.Background).Color.ToString();
        _settings.SolidBackdropColor = ((SolidColorBrush)SolidSwatch.Background).Color.ToString();
    }

    private void PickAccent_Click(object sender, RoutedEventArgs e)
        => PickColorInto(AccentSwatch);

    private void PickText_Click(object sender, RoutedEventArgs e)
        => PickColorInto(TextSwatch);

    private void PickSolid_Click(object sender, RoutedEventArgs e)
        => PickColorInto(SolidSwatch);

    /// <summary>用系统取色对话框选色；系统不带取色器，这里用一个小调色板窗口代替。</summary>
    private void PickColorInto(Border swatch)
    {
        var current = ((SolidColorBrush)swatch.Background).Color;
        var picker = new ColorPickerDialog(current) { Owner = this };
        if (picker.ShowDialog() != true)
            return;

        swatch.Background = new SolidColorBrush(picker.SelectedColor);
        SyncDraftFromUi();
        ApplyPreview();
    }

    private void PresetScheme_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as Button)?.Tag as string;
        (string accent, string text) = tag switch
        {
            "green" => ("#34D399", "#ECFDF5"),
            "amber" => ("#FBBF24", "#FFFBEB"),
            "violet" => ("#A78BFA", "#F5F3FF"),
            "mono" => ("#94A3B8", "#F1F5F9"),
            _ => ("#38BDF8", "#EAF2FF"),
        };

        AccentSwatch.Background = ThemeApplier.Brush(accent, "#38BDF8");
        TextSwatch.Background = ThemeApplier.Brush(text, "#EAF2FF");
        SyncDraftFromUi();
        ApplyPreview();
    }

    private void BrowseImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择遮罩背景图片",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.webp|所有文件|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog() != true)
            return;

        ImagePathBox.Text = dlg.FileName;
        BdImage.IsChecked = true;
        UpdateBackdropPanels();
        SyncDraftFromUi();
        ApplyPreview();
    }

    // ---------------- 保存 / 重置 ----------------

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SyncDraftFromUi();
        CollectInto(_settings);

        Store.Save(_settings);
        StartupManager.SetEnabled(_settings.RunAtStartup);

        SaveHint.Text = "已保存";
        Store.Log($"设置已保存 空闲={_settings.IdleSeconds}s 阈值={_settings.MatchThreshold} " +
                  $"命中={_settings.ConsecutiveHits} 背景={_settings.Backdrop} 强调色={_settings.AccentColor}");

        SettingsSaved?.Invoke(this, EventArgs.Empty);

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SaveHint.Text = "";
        };
        timer.Start();
    }

    private void ResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        var ok = MessageBox.Show(this, "把外观、背景与配色恢复为默认值？（不影响识别阈值和密码）",
            "恢复默认外观", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ok != MessageBoxResult.OK)
            return;

        _settings.ResetAppearance();
        _loading = true;
        LoadFromSettings();
        _loading = false;
        RefreshLabels();
        ApplyPreview();
        SaveHint.Text = "外观已重置，记得保存";
        Store.Log("外观已恢复默认");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------- 安全相关 ----------------

    private void ReEnroll_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            Close();
            app.ShowEnroll();
        }
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PasswordSetupDialog { Owner = this };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Password))
        {
            PasswordGate.SetPassword(_settings, dialog.Password);
            Store.Save(_settings);
            RefreshStatus();
            Store.Log("密码已更新");
        }
    }

    private void DeleteTemplate_Click(object sender, RoutedEventArgs e)
    {
        var ok = MessageBox.Show(this,
            "删除后只能靠密码解除遮挡，确定删除人脸模板吗？", "确认删除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ok != MessageBoxResult.Yes)
            return;

        TemplateStore.Delete();
        _settings.IsEnrolled = false;
        Store.Save(_settings);
        RefreshStatus();
        SettingsSaved?.Invoke(this, EventArgs.Empty);
    }

    // ---------------- 自检 ----------------

    private async void SelfTest_Click(object sender, RoutedEventArgs e)
    {
        SelfTestOutput.Text = "自检中，请稍候…（约 5 秒）";
        var report = await Task.Run(RunSelfTest);
        SelfTestOutput.Text = report;
        SelfTestOutput.ScrollToEnd();
    }

    private string RunSelfTest()
    {
        var sb = new System.Text.StringBuilder();
        void Line(string s) => sb.AppendLine(s);

        try
        {
            Line($"[环境] {Environment.OSVersion.VersionString} / .NET {Environment.Version}");
            Line($"[CPU ] {Environment.ProcessorCount} 线程");
            Line($"[数据] {Store.RootDir}");
            Line("[模型] YuNet + SFace 已加载");
            Line("");

            using var cam = new CameraSession();
            var openOk = cam.Open();
            if (!openOk)
            {
                Line($"[相机] 失败：{cam.LastError}");
                Line("[提示] 相机不可用时会自动回退到密码解锁。");
                return sb.ToString();
            }

            Line($"[相机] OK {cam.Width}x{cam.Height}");
            Line("");

            float[]? first = null;
            var detectMs = new List<double>();
            var faces = 0;

            for (var i = 0; i < 15; i++)
            {
                using var frame = cam.Grab();
                if (frame is null) continue;

                var t = Stopwatch.StartNew();
                var feature = _engine.EmbedFromFrame(frame, out _);
                t.Stop();
                detectMs.Add(t.Elapsed.TotalMilliseconds);

                if (feature is not null)
                {
                    faces++;
                    first ??= feature;
                }
            }

            if (detectMs.Count > 0)
                Line($"[检测] 15 帧中检出人脸 {faces} 帧，平均 {detectMs.Average():F1} ms/帧");

            if (first is null)
            {
                Line("[比对] 没有检测到人脸，请正对镜头后重试");
                return sb.ToString();
            }

            var tpl = TemplateStore.Load();
            if (tpl is not null)
            {
                var score = FaceEngine.Cosine(tpl, first);
                var pass = score >= _settings.MatchThreshold;
                Line($"[比对] 与已注册模板相似度 {score:F3}（阈值 {_settings.MatchThreshold:F2}）");
                Line($"[结论] {(pass ? "会通过 ✓" : "不会通过 ✗ —— 请重新注册或调低阈值")}");
            }
            else
            {
                Line("[比对] 尚未注册模板，跳过比对");
            }
        }
        catch (Exception ex)
        {
            Line($"[异常] {ex.Message}");
        }

        return sb.ToString();
    }
}
