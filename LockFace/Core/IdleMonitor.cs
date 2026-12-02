using System.Runtime.InteropServices;

namespace LockFace;

/// <summary>
/// 用 GetLastInputInfo 做会话级空闲检测（不需要管理权限、不需要钩子）。
/// </summary>
/// <remarks>
/// GetLastInputInfo 只能读、不能清零。解锁后如果用户继续发呆，
/// 空闲秒数依然是「很久」，直接重新布防会立刻再次弹出遮罩、形成死循环。
/// 所以 Reset() 会记录当时的空闲基线，必须等到空闲值回落（= 真的发生了新的键鼠输入）
/// 之后，才重新开始计算下一次触发。
/// </remarks>
public sealed class IdleMonitor : IDisposable
{
    private readonly System.Windows.Threading.DispatcherTimer _timer;
    private readonly AppSettings _settings;
    private readonly Func<int> _idleSource;

    private bool _fired;
    private int _baselineIdle = -1;

    /// <summary>空闲达到阈值时触发（在 UI 线程上）。</summary>
    public event EventHandler? IdleReached;

    /// <param name="idleSource">空闲秒数来源，默认读 GetLastInputInfo；测试时可注入。</param>
    public IdleMonitor(AppSettings settings, Func<int>? idleSource = null)
    {
        _settings = settings;
        _idleSource = idleSource ?? IdleSeconds;
        _timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += OnTick;
    }

    public void Start()
    {
        _fired = false;
        _baselineIdle = -1;
        _timer.Start();
        Store.Log($"空闲监视启动，阈值 {_settings.IdleSeconds}s");
    }

    public void Stop() => _timer.Stop();

    /// <summary>遮罩关闭后调用：以当前空闲值为基线，等真正有新输入后才重新布防。</summary>
    public void Reset()
    {
        _fired = false;
        var now = _idleSource();
        _baselineIdle = now >= 0 ? now : -1;
        Store.Log($"空闲监视复位，基线 {_baselineIdle}s（需出现新输入才会再次触发）");
        _timer.Start();
    }

    /// <summary>供测试直接驱动一次判定，避免真的等 1 秒。</summary>
    internal void TickForTest() => OnTick(this, EventArgs.Empty);

    private void OnTick(object? sender, EventArgs e)
    {
        var idle = _idleSource();
        if (idle < 0)
            return;

        // 检测到新的键鼠输入：空闲值回落到基线以下，解除基线限制
        if (_baselineIdle >= 0 && idle < _baselineIdle)
        {
            Store.Log($"检测到新输入，空闲基线解除（{_baselineIdle}s → {idle}s）");
            _baselineIdle = -1;
        }

        if (_fired || _baselineIdle >= 0)
            return;

        if (idle >= Math.Max(1, _settings.IdleSeconds))
        {
            _fired = true;
            _timer.Stop();
            Store.Log($"空闲 {idle}s 达到阈值，触发遮罩");
            IdleReached?.Invoke(this, EventArgs.Empty);
        }
    }

    public static int IdleSeconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
            return -1;
        var elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return (int)(elapsed / 1000);
    }

    public void Dispose() => _timer.Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
