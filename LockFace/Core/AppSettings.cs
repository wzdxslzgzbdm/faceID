namespace LockFace;

/// <summary>遮罩背景的呈现方式。</summary>
public enum OverlayBackdrop
{
    /// <summary>深色渐变氛围光（默认）。</summary>
    Gradient = 0,

    /// <summary>纯色填充。</summary>
    Solid = 1,

    /// <summary>用户自定义图片，自动裁切铺满。</summary>
    Image = 2,

    /// <summary>毛玻璃：截取当前桌面并模糊，透出轮廓但看不清内容。</summary>
    FrostedGlass = 3,
}

/// <summary>用户可见的全部配置，持久化到 %LOCALAPPDATA%\LockFace\settings.json。</summary>
public sealed class AppSettings
{
    // ---------------- 触发与识别 ----------------

    /// <summary>空闲多少秒后弹出遮罩。0 表示立即。</summary>
    public int IdleSeconds { get; set; } = 120;

    /// <summary>余弦相似度阈值。实测同人同场景 0.92~0.94，0.45 是防误拒的折中。</summary>
    public double MatchThreshold { get; set; } = 0.45;

    /// <summary>判定通过需要的连续命中帧数（抗翻拍/抗抖动）。</summary>
    public int ConsecutiveHits { get; set; } = 3;

    /// <summary>识别失败多少次后强制改用密码。</summary>
    public int MaxFaceAttempts { get; set; } = 2;

    /// <summary>整段识别的最长等待，超过则回退密码。</summary>
    public int RecognizeTimeoutSeconds { get; set; } = 12;

    /// <summary>抓帧数量上限。</summary>
    public int MaxFrames { get; set; } = 40;

    // ---------------- 外观 ----------------

    /// <summary>遮挡时显示时钟。</summary>
    public bool OverlayShowsClock { get; set; } = true;

    /// <summary>时钟格式，标准 .NET 时间格式字符串。</summary>
    public string ClockFormat { get; set; } = "HH:mm";

    /// <summary>显示日期行。</summary>
    public bool ShowDate { get; set; } = true;

    /// <summary>日期格式。</summary>
    public string DateFormat { get; set; } = "M月d日 dddd";

    /// <summary>时钟字号（小时部分）。</summary>
    public int ClockFontSize { get; set; } = 96;

    /// <summary>遮罩上显示的问候语；为空则不显示。</summary>
    public string Greeting { get; set; } = "";

    /// <summary>背景呈现方式。</summary>
    public OverlayBackdrop Backdrop { get; set; } = OverlayBackdrop.Gradient;

    /// <summary>纯色背景色（#RRGGBB）。</summary>
    public string SolidBackdropColor { get; set; } = "#0B1220";

    /// <summary>背景图片绝对路径；Backdrop = Image 时生效。</summary>
    public string BackdropImagePath { get; set; } = "";

    /// <summary>背景图片的暗化蒙层不透明度 0~0.9，保证文字可读。</summary>
    public double BackdropImageDim { get; set; } = 0.45;

    /// <summary>毛玻璃模糊强度（模糊半径）。</summary>
    public double FrostRadius { get; set; } = 24;

    /// <summary>毛玻璃的暗化蒙层不透明度 0~0.9。</summary>
    public double FrostDim { get; set; } = 0.35;

    /// <summary>强调色（进度环、数值、按钮）。</summary>
    public string AccentColor { get; set; } = "#38BDF8";

    /// <summary>主文字颜色。</summary>
    public string TextColor { get; set; } = "#EAF2FF";

    /// <summary>识别时显示摄像头预览。</summary>
    public bool ShowCameraPreview { get; set; } = true;

    /// <summary>遮罩淡入时长（毫秒）。</summary>
    public int FadeInMs { get; set; } = 220;

    /// <summary>渐变背景是否播放光晕流动动画。</summary>
    public bool OrbAnimation { get; set; } = true;

    /// <summary>时钟与内容整体在屏幕上的垂直位置 0~1。</summary>
    public double VerticalAnchor { get; set; } = 0.5;

    // ---------------- 行为 ----------------

    /// <summary>开机自动启动。</summary>
    public bool RunAtStartup { get; set; }

    /// <summary>安静模式：不弹托盘气泡。</summary>
    public bool QuietMode { get; set; }

    /// <summary>托盘图标显示「立即遮挡」菜单项。</summary>
    public bool ShowLockNowMenu { get; set; } = true;

    // ---------------- 安全 ----------------

    /// <summary>用于密码兜底的口令哈希（PBKDF2），绝不保存明文。</summary>
    public string PasswordSalt { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public int PasswordIterations { get; set; } = 200_000;

    /// <summary>是否已完成人脸注册。</summary>
    public bool IsEnrolled { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    /// <summary>把外观相关项恢复为默认值，其余（阈值、密码、注册状态）保持不动。</summary>
    public void ResetAppearance()
    {
        var defaults = new AppSettings
        {
            OverlayShowsClock = OverlayShowsClock,
            RunAtStartup = RunAtStartup,
            QuietMode = QuietMode,
        };

        ClockFormat = defaults.ClockFormat;
        ShowDate = true;
        DateFormat = defaults.DateFormat;
        ClockFontSize = defaults.ClockFontSize;
        Greeting = "";
        Backdrop = defaults.Backdrop;
        SolidBackdropColor = defaults.SolidBackdropColor;
        BackdropImagePath = "";
        BackdropImageDim = defaults.BackdropImageDim;
        FrostRadius = defaults.FrostRadius;
        FrostDim = defaults.FrostDim;
        AccentColor = defaults.AccentColor;
        TextColor = defaults.TextColor;
        ShowCameraPreview = defaults.ShowCameraPreview;
        FadeInMs = defaults.FadeInMs;
        OrbAnimation = defaults.OrbAnimation;
        VerticalAnchor = defaults.VerticalAnchor;
        ShowLockNowMenu = defaults.ShowLockNowMenu;
    }
}
