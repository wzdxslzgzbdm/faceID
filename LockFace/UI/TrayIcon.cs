using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinForms = System.Windows.Forms;
using DrawingPoint = System.Drawing.Point;

namespace LockFace;

/// <summary>托盘图标与菜单（只用到 NotifyIcon，不引入 WinForms 消息循环）。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _appIcon;
    private WinForms.ToolStripMenuItem? _lockNowItem;

    public event EventHandler? OpenRequested;
    public event EventHandler? EnrollRequested;
    public event EventHandler? LockNowRequested;
    public event EventHandler? ExitRequested;

    public TrayIcon()
    {
        _appIcon = CreateIcon();
        _icon = new WinForms.NotifyIcon
        {
            Icon = _appIcon,
            Text = "LockFace 隐私屏",
            Visible = true,
        };

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("设置…", null, (_, _) => Raise(OpenRequested));
        menu.Items.Add("重新注册人脸…", null, (_, _) => Raise(EnrollRequested));
        menu.Items.Add(new WinForms.ToolStripSeparator());

        _lockNowItem = new WinForms.ToolStripMenuItem("立即遮挡测试", null, (_, _) => Raise(LockNowRequested));
        menu.Items.Add(_lockNowItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());

        menu.Items.Add("退出", null, (_, _) => Raise(ExitRequested));
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => Raise(OpenRequested);
    }

    /// <summary>按配置显示或隐藏「立即遮挡」菜单项。</summary>
    public void ApplySettings(AppSettings settings)
    {
        if (_lockNowItem is not null)
            _lockNowItem.Visible = settings.ShowLockNowMenu;
        _icon.Text = settings.QuietMode ? "LockFace" : "LockFace 隐私屏";
    }

    private static void Raise(EventHandler? handler)
    {
        if (handler is null)
            return;
        // NotifyIcon 事件在 WinForms 线程上，切回 WPF 的 UI 线程
        System.Windows.Application.Current.Dispatcher.BeginInvoke(
            new Action(() => handler(null, EventArgs.Empty)));
    }

    /// <summary>运行时画一个锁形图标，避免额外图标文件依赖。</summary>
    private static Icon CreateIcon()
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);

            using var bodyBrush = new SolidBrush(System.Drawing.Color.FromArgb(56, 189, 248));
            using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(56, 189, 248), 3f);
            // 锁梁
            g.DrawArc(pen, 9, 4, 14, 16, 180, 180);
            // 锁体
            g.FillRectangle(bodyBrush, 6, 14, 20, 15);
            // 锁孔
            using var hole = new SolidBrush(System.Drawing.Color.FromArgb(15, 23, 42));
            g.FillEllipse(hole, 14, 19, 4, 4);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void ShowBalloon(string title, string text)
    {
        try
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = text;
            _icon.ShowBalloonTip(4000);
        }
        catch
        {
            // 通知失败不影响主流程
        }
    }

    public void Dispose()
    {
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
            _appIcon.Dispose();
        }
        catch
        {
            // ignore
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
