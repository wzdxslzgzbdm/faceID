using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenCvSharp;
using Window = System.Windows.Window;

namespace LockFace;

/// <summary>
/// 注册向导：按提示依次采集 5 个角度，每步抓 3 帧取平均特征，
/// 最后把 5 组特征再做平均并归一化，写入 DPAPI 加密模板。
/// </summary>
public partial class EnrollWindow : Window
{
    private static readonly (string Title, string Guide)[] Steps =
    {
        ("正对屏幕", "请正对屏幕，保持自然表情"),
        ("稍微偏左", "头略微向左转一点"),
        ("稍微偏右", "头略微向右转一点"),
        ("抬头一点", "下巴略微抬高"),
        ("低头一点", "下巴略微收低"),
    };

    private readonly AppSettings _settings;
    private readonly FaceEngine _engine;
    private readonly bool _firstRun;
    private readonly DispatcherTimer _previewTimer;

    private CameraSession? _cam;
    private int _step;
    private bool _capturing;
    private bool _closing;
    private readonly List<float[]> _samples = new();

    public event EventHandler? Enrolled;
    public event EventHandler? Cancelled;

    public EnrollWindow(AppSettings settings, FaceEngine engine, bool firstRun)
    {
        _settings = settings;
        _engine = engine;
        _firstRun = firstRun;
        InitializeComponent();

        if (firstRun)
        {
            SubText.Text =
                "第一次使用：先花 20 秒注册你的脸。全部在本机完成，" +
                "只保存 128 维特征（约 0.5 KB），不保存任何照片、不上传网络。";
            CancelButton.Content = "稍后再说";
        }

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _previewTimer.Tick += (_, _) => PumpPreview();

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _closing = true;
            _previewTimer.Stop();
            _cam?.Dispose();
            _cam = null;
        };
        Closing += (_, _) =>
        {
            if (!_capturing && _step == 0)
                Cancelled?.Invoke(this, EventArgs.Empty);
        };

        UpdateStepUi();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _cam = new CameraSession();
        if (!_cam.Open())
        {
            StatusText.Text = _cam.LastError ?? "摄像头不可用";
            PreviewHint.Text = "无法打开摄像头";
            ActionButton.IsEnabled = false;
            return;
        }

        PreviewHint.Visibility = Visibility.Collapsed;
        ActionButton.IsEnabled = true;
        StatusText.Text = "相机已就绪";
        _previewTimer.Start();
    }

    private void PumpPreview()
    {
        if (_closing || _cam is null)
            return;

        using var frame = _cam.Grab();
        if (frame is null)
            return;

        Preview.Source = ToBitmap(frame);
    }

    private static BitmapSource ToBitmap(Mat frame)
    {
        // 预览要做水平镜像，操作习惯更自然（只影响显示，不影响特征）
        Cv2.Flip(frame, frame, FlipMode.Y);
        var converted = frame.CvtColor(ColorConversionCodes.BGR2RGB);
        var bitmap = BitmapSource.Create(
            converted.Width, converted.Height, 96, 96,
            PixelFormats.Rgb24, null,
            converted.Data, converted.Cols * converted.Rows * 3, converted.Cols * 3);
        bitmap.Freeze();
        converted.Dispose();
        return bitmap;
    }

    private void UpdateStepUi()
    {
        var dots = new[] { Dot1, Dot2, Dot3, Dot4, Dot5 };
        for (var i = 0; i < dots.Length; i++)
        {
            var color = i < _step ? "#4ADE80" : i == _step ? "#38BDF8" : "#1E3A5F";
            dots[i].Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }

        if (_step < Steps.Length)
        {
            GuideText.Text = Steps[_step].Guide;
            ActionButton.Content = $"抓取（{_step + 1}/{Steps.Length}）";
            ActionButton.IsEnabled = _cam is not null;
        }
        else
        {
            GuideText.Text = "注册完成";
            ActionButton.Content = "完成";
        }
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_step >= Steps.Length)
        {
            Complete();
            return;
        }

        if (_capturing || _cam is null)
            return;

        _capturing = true;
        ActionButton.IsEnabled = false;
        StatusText.Text = $"正在采集「{Steps[_step].Title}」…";

        try
        {
            var features = await Task.Run(() => CaptureStep());
            if (_closing)
                return;

            if (features.Count < 2)
            {
                StatusText.Text = "没有采集到清晰的人脸，请靠近一点、正对屏幕后重试";
                ActionButton.IsEnabled = true;
                return;
            }

            _samples.Add(FaceEngine.Average(features));
            _step++;
            StatusText.Text = $"已采集 {_step}/{Steps.Length}（本步有效帧 {features.Count}）";
            UpdateStepUi();

            if (_step >= Steps.Length)
            {
                StatusText.Text = "采集完成，正在生成模板…";
                ActionButton.IsEnabled = true;
                ActionButton.Content = "完成";
            }
        }
        catch (Exception ex)
        {
            Store.Log($"注册采集异常: {ex}");
            StatusText.Text = $"采集失败：{ex.Message}";
            ActionButton.IsEnabled = true;
        }
        finally
        {
            _capturing = false;
        }
    }

    /// <summary>连续抓 12 帧，凡是检测到脸的都转成特征；至少要有 2 帧才算这一步成功。</summary>
    private List<float[]> CaptureStep()
    {
        var features = new List<float[]>();
        if (_cam is null)
            return features;

        for (var i = 0; i < 12 && features.Count < 6; i++)
        {
            using var frame = _cam.Grab();
            if (frame is null)
                continue;

            var feature = _engine.EmbedFromFrame(frame, out _);
            if (feature is not null)
                features.Add(feature);
            Thread.Sleep(60);
        }

        return features;
    }

    private void Complete()
    {
        if (_samples.Count == 0)
        {
            StatusText.Text = "没有可用的特征，请重新采集";
            return;
        }

        var template = FaceEngine.Average(_samples);
        TemplateStore.Save(template);

        _settings.IsEnrolled = true;

        // 首次注册时顺手引导设置兜底密码
        if (!PasswordGate.IsConfigured(_settings))
        {
            var dialog = new PasswordSetupDialog { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Password))
            {
                PasswordGate.SetPassword(_settings, dialog.Password);
                Store.Log("已设置兜底密码");
            }
        }

        Store.Save(_settings);

        // 自检：用模板和样本自身比一遍，确认链路没断
        var self = FaceEngine.Cosine(template, _samples[0]);
        Store.Log($"模板自检余弦={self:F3}");

        _previewTimer.Stop();
        _cam?.Dispose();
        _cam = null;

        Enrolled?.Invoke(this, EventArgs.Empty);
        _closing = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _previewTimer.Stop();
        _cam?.Dispose();
        _cam = null;
        Cancelled?.Invoke(this, EventArgs.Empty);
        _closing = true;
        Close();
    }
}
