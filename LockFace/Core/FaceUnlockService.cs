using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using OpenCvSharp;

namespace LockFace;

public enum UnlockOutcome
{
    Success,
    NoFace,
    LowScore,
    CameraError,
    Cancelled,
}

public sealed record UnlockResult(
    UnlockOutcome Outcome,
    double BestScore,
    int Hits,
    int Frames,
    long ElapsedMs,
    string? Detail = null)
{
    public bool IsSuccess => Outcome == UnlockOutcome.Success;
}

/// <summary>
/// 解锁判定：开相机 → 连续抓帧 → 检测/对齐/比对 → 连续命中 N 帧才通过。
/// 单帧不算数，是为了同时抗抖动和抗「举一张照片」。
/// </summary>
public sealed class FaceUnlockService
{
    private readonly AppSettings _settings;
    private readonly FaceEngine _engine;
    private float[]? _template;

    public FaceUnlockService(AppSettings settings, FaceEngine engine)
    {
        _settings = settings;
        _engine = engine;
    }

    public bool HasTemplate => _template is not null;

    public void ReloadTemplate() => _template = TemplateStore.Load();

    public Task<UnlockResult> RunAsync(
        Action<double, int, int>? progress,
        CancellationToken ct)
    {
        return Task.Run(() => Run(progress, ct), ct);
    }

    private UnlockResult Run(Action<double, int, int>? progress, CancellationToken ct)
    {
        _template ??= TemplateStore.Load();
        var sw = Stopwatch.StartNew();
        var tpl = _template;

        if (tpl is null)
            return new UnlockResult(UnlockOutcome.CameraError, 0, 0, 0, sw.ElapsedMilliseconds, "尚未注册人脸");

        using var cam = new CameraSession();
        if (!cam.Open())
        {
            return new UnlockResult(
                UnlockOutcome.CameraError, 0, 0, 0, sw.ElapsedMilliseconds,
                cam.LastError ?? "相机不可用");
        }

        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(3, _settings.RecognizeTimeoutSeconds));
        var maxFrames = Math.Max(6, _settings.MaxFrames);
        var needHits = Math.Max(1, _settings.ConsecutiveHits);
        var threshold = _settings.MatchThreshold;

        var hits = 0;
        var best = 0.0;
        var frames = 0;
        var sawFace = false;

        while (frames < maxFrames && DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            using var frame = cam.Grab();
            if (frame is null)
            {
                Thread.Sleep(30);
                continue;
            }

            frames++;
            var feature = _engine.EmbedFromFrame(frame, out _);
            if (feature is null)
            {
                // 没检测到脸：连续命中清零，但不打断整段流程
                hits = 0;
                progress?.Invoke(best, hits, frames);
                continue;
            }

            sawFace = true;
            var score = FaceEngine.Cosine(tpl, feature);
            if (score > best)
                best = score;

            if (score >= threshold)
                hits++;
            else
                hits = 0;

            progress?.Invoke(best, hits, frames);

            if (hits >= needHits)
            {
                return new UnlockResult(UnlockOutcome.Success, best, hits, frames, sw.ElapsedMilliseconds);
            }
        }

        var outcome = !sawFace ? UnlockOutcome.NoFace : UnlockOutcome.LowScore;
        return new UnlockResult(outcome, best, hits, frames, sw.ElapsedMilliseconds);
    }
}
