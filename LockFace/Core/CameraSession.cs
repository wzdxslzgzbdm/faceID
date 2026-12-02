using System.Diagnostics;
using OpenCvSharp;

namespace LockFace;

/// <summary>
/// 相机会话：只在需要时打开，用完立刻释放。
/// 实测本机单 RGB 相机冷启动约 0.5~1.6s、30fps、最高 1280x720。
/// </summary>
public sealed class CameraSession : IDisposable
{
    /// <summary>是否已有一路相机在用（全局互斥，避免自己抢自己的设备）。</summary>
    public static bool IsBusy { get; private set; }

    public VideoCapture? Capture { get; private set; }
    public int WarmupFrames { get; set; } = 4;
    public int Width => Capture?.FrameWidth ?? 0;
    public int Height => Capture?.FrameHeight ?? 0;
    public string? LastError { get; private set; }

    /// <summary>打开相机并丢弃预热帧（自动曝光需要几帧才稳定）。</summary>
    public bool Open(int width = 640, int height = 480)
    {
        if (IsBusy)
        {
            LastError = "相机正被其他流程占用";
            return false;
        }

        IsBusy = true;
        var sw = Stopwatch.StartNew();

        try
        {
            // DirectShow 在本机实测可用（MSMF 打不开）
            var cap = new VideoCapture(0, VideoCaptureAPIs.DSHOW);
            if (!cap.IsOpened())
            {
                cap.Dispose();
                cap = new VideoCapture(0, VideoCaptureAPIs.MSMF);
            }

            if (!cap.IsOpened())
            {
                cap.Dispose();
                LastError = "无法打开摄像头（可能被其他程序占用）";
                IsBusy = false;
                return false;
            }

            cap.Set(VideoCaptureProperties.FrameWidth, width);
            cap.Set(VideoCaptureProperties.FrameHeight, height);
            Capture = cap;

            // 预热：这几帧可能偏暗，直接丢弃
            using var warm = new Mat();
            for (var i = 0; i < WarmupFrames; i++)
            {
                if (!cap.Read(warm) || warm.Empty())
                    break;
            }

            Store.Log($"相机就绪 {cap.FrameWidth}x{cap.FrameHeight}，打开耗时 {sw.ElapsedMilliseconds}ms");
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Store.Log($"相机打开异常: {ex}");
            Close();
            return false;
        }
    }

    /// <summary>读一帧；失败返回 null。</summary>
    public Mat? Grab()
    {
        if (Capture is null)
            return null;
        try
        {
            var frame = new Mat();
            if (!Capture.Read(frame) || frame.Empty())
            {
                frame.Dispose();
                return null;
            }
            return frame;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    public void Close()
    {
        try
        {
            Capture?.Release();
            Capture?.Dispose();
        }
        catch
        {
            // 释放失败不影响主流程
        }
        finally
        {
            Capture = null;
            IsBusy = false;
        }
    }

    public void Dispose() => Close();
}
