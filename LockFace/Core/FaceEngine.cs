using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace LockFace;

public readonly record struct FaceBox(Rect Rect, float Score, Point2f[] Landmarks)
{
    public Point Center => new(Rect.X + Rect.Width / 2, Rect.Y + Rect.Height / 2);
}

/// <summary>
/// 本地人脸引擎：YuNet 检测 5 点 → 相似变换对齐到 112×112 → SFace 出 128 维特征 → 余弦比对。
/// 全程 CPU、不联网；模型从内嵌资源释放到本地缓存。
/// </summary>
/// <remarks>
/// OpenCvSharp 4.14 的封装是精简版：
///   · FaceDetectorYN 只有 Create/Detect，没有 SetInputSize —— 所以检测固定跑 640×480，
///     再按比例把关键点映射回原始分辨率，用原图做对齐（精度不损失）。
///   · 没有 FaceRecognizerSF，SFace 直接用 Dnn.Net 跑 ONNX。
///   · BlobFromImage 在 OpenCvSharp.Dnn.CvDnn 上，不在 Cv2 上。
/// </remarks>
public sealed class FaceEngine : IDisposable
{
    private const float DetScoreThreshold = 0.6f;
    private const int AlignedSize = 112;

    /// <summary>YuNet 的输入固定尺寸（创建后无法再改）。</summary>
    private const int DetWidth = 640;
    private const int DetHeight = 480;

    private const int FeatureDim = 128;

    /// <summary>
    /// SFace 的预处理系数。注意这里是 1.0 而不是 1/255：
    /// OpenCV 官方 FaceRecognizerSF::feature() 内部用的是 blobFromImage(img, 1.0, 112x112, (0,0,0), swapRB=true)，
    /// 直接吃 0~255 的原始像素。用 1/255 也能"跑通"但特征会退化，余弦相似度失去区分度。
    /// </summary>
    private const double SfaceBlobScale = 1.0;

    /// <summary>ArcFace 标准 112×112 参考五点：右眼、左眼、鼻尖、右嘴角、左嘴角。</summary>
    private static readonly Point2f[] ReferenceLandmarks =
    {
        new(38.2946f, 51.6963f),
        new(73.5318f, 51.5014f),
        new(56.0252f, 71.7366f),
        new(41.5493f, 92.3655f),
        new(70.7299f, 92.2041f),
    };

    private readonly object _gate = new();
    private readonly FaceDetectorYN _detector;
    private readonly Net _sface;
    private bool _disposed;

    public FaceEngine()
    {
        var yunetPath = EnsureModel("yunet.onnx", "LockFace.Models.yunet.onnx");
        var sfacePath = EnsureModel("sface.onnx", "LockFace.Models.sface.onnx");

        _detector = FaceDetectorYN.Create(
            yunetPath, "",
            new Size(DetWidth, DetHeight),
            scoreThreshold: DetScoreThreshold,
            nmsThreshold: 0.3f,
            topK: 5000);

        _sface = CvDnn.ReadNetFromOnnx(sfacePath)
                 ?? throw new InvalidOperationException("SFace 模型加载失败");
        _sface.SetPreferableBackend(Backend.DEFAULT);
        _sface.SetPreferableTarget(Target.CPU);
    }

    /// <summary>把内嵌 ONNX 释放到 %LOCALAPPDATA%\LockFace\models，长度不符则重写。</summary>
    private static string EnsureModel(string fileName, string resourceName)
    {
        var target = Path.Combine(Store.ModelsDir, fileName);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"内嵌模型缺失: {resourceName}");

        var expected = stream.Length;
        if (File.Exists(target) && new FileInfo(target).Length == expected)
            return target;

        Directory.CreateDirectory(Store.ModelsDir);
        using var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.CopyTo(fs);
        fs.Flush();
        return target;
    }

    /// <summary>找画面中面积最大的脸；返回的坐标已换算回原始帧分辨率。</summary>
    public FaceBox? DetectLargest(Mat frame)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (frame.Empty())
                return null;

            // 检测固定跑 640×480，再按比例映射回原图
            var needResize = frame.Width != DetWidth || frame.Height != DetHeight;
            Mat? resized = null;
            Mat input;
            if (needResize)
            {
                resized = new Mat();
                Cv2.Resize(frame, resized, new Size(DetWidth, DetHeight), 0, 0, InterpolationFlags.Linear);
                input = resized;
            }
            else
            {
                input = frame;
            }

            try
            {
                using var faces = new Mat();
                var count = _detector.Detect(input, faces);
                if (count <= 0 || faces.Empty() || faces.Rows == 0)
                    return null;

                var rows = faces.Rows;
                var cols = faces.Cols; // 15：x, y, w, h, 5×(x,y), score
                var total = rows * cols;
                var buf = new float[total];
                // 注意：连续时返回的就是 faces 本身，不能放进 using，否则会提前释放仍要读取的 Mat
                var flat = faces.IsContinuous() ? faces : faces.Clone();
                try
                {
                    Marshal.Copy(flat.Data, buf, 0, total);
                }
                finally
                {
                    if (!ReferenceEquals(flat, faces))
                        flat.Dispose();
                }

                var sx = (float)frame.Width / DetWidth;
                var sy = (float)frame.Height / DetHeight;

                FaceBox? best = null;
                for (var i = 0; i < rows; i++)
                {
                    var o = i * cols;
                    var score = buf[o + 14];
                    if (score < DetScoreThreshold)
                        continue;

                    var rx = buf[o] * sx;
                    var ry = buf[o + 1] * sy;
                    var rw = buf[o + 2] * sx;
                    var rh = buf[o + 3] * sy;

                    // 裁到画面内，避免越界
                    var x0 = Math.Max(0, (int)Math.Round(rx));
                    var y0 = Math.Max(0, (int)Math.Round(ry));
                    var x1 = Math.Min(frame.Width, (int)Math.Round(rx + rw));
                    var y1 = Math.Min(frame.Height, (int)Math.Round(ry + rh));
                    if (x1 - x0 < 40 || y1 - y0 < 40)
                        continue; // 太小的脸噪声大，直接丢

                    var rect = new Rect(x0, y0, x1 - x0, y1 - y0);
                    var lm = new Point2f[5];
                    for (var k = 0; k < 5; k++)
                        lm[k] = new Point2f(buf[o + 4 + k * 2] * sx, buf[o + 5 + k * 2] * sy);

                    if (best is null ||
                        rect.Width * rect.Height > best.Value.Rect.Width * best.Value.Rect.Height)
                    {
                        best = new FaceBox(rect, score, lm);
                    }
                }

                return best;
            }
            finally
            {
                resized?.Dispose();
            }
        }
    }

    /// <summary>用 5 点相似变换把脸对齐成 SFace 需要的 112×112。</summary>
    public Mat AlignCrop(Mat frame, FaceBox box)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var src = ToPointsMat(box.Landmarks);
            using var dst = ToPointsMat(ReferenceLandmarks);
            using var affine = Cv2.EstimateAffinePartial2D(
                src, dst, null, RobustEstimationAlgorithms.LMEDS);

            var aligned = new Mat();
            if (affine is null || affine.Empty())
            {
                // 退化兜底：按人脸框放大裁剪，保证不崩
                var r = box.Rect;
                var side = (int)(Math.Max(r.Width, r.Height) * 1.35);
                var cx = r.X + r.Width / 2;
                var cy = r.Y + r.Height / 2;
                var x = Math.Clamp(cx - side / 2, 0, Math.Max(0, frame.Width - side));
                var y = Math.Clamp(cy - side / 2, 0, Math.Max(0, frame.Height - side));
                side = Math.Min(side, Math.Min(frame.Width, frame.Height));
                using var crop = new Mat(frame, new Rect(x, y, Math.Max(1, side), Math.Max(1, side)));
                Cv2.Resize(crop, aligned, new Size(AlignedSize, AlignedSize));
                return aligned;
            }

            Cv2.WarpAffine(frame, aligned, affine, new Size(AlignedSize, AlignedSize),
                InterpolationFlags.Linear, BorderTypes.Constant, Scalar.All(0));
            return aligned;
        }
    }

    /// <summary>对 112×112 对齐脸提取 128 维特征（已 L2 归一化，点积即余弦）。</summary>
    public float[] Embed(Mat alignedFace)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var blob = CvDnn.BlobFromImage(
                alignedFace, SfaceBlobScale, new Size(AlignedSize, AlignedSize),
                Scalar.All(0), swapRB: true, crop: false);

            _sface.SetInput(blob, "");
            using var output = _sface.Forward("");

            var count = (int)output.Total();
            var arr = new float[count];
            var flat = output.IsContinuous() ? output : output.Clone();
            try
            {
                Marshal.Copy(flat.Data, arr, 0, count);
            }
            finally
            {
                if (!ReferenceEquals(flat, output))
                    flat.Dispose();
            }

            return Normalize(arr);
        }
    }

    /// <summary>一帧走完检测 + 对齐 + 特征。</summary>
    public float[]? EmbedFromFrame(Mat frame, out FaceBox box)
    {
        box = default;
        var found = DetectLargest(frame);
        if (found is null)
            return null;

        box = found.Value;
        using var aligned = AlignCrop(frame, found.Value);
        if (aligned.Empty())
            return null;

        return Embed(aligned);
    }

    /// <summary>两个已归一化特征的余弦相似度。</summary>
    public static double Cosine(float[] a, float[] b)
    {
        var n = Math.Min(a.Length, b.Length);
        double dot = 0;
        for (var i = 0; i < n; i++)
            dot += (double)a[i] * b[i];
        return dot;
    }

    /// <summary>多张样本取平均后重新归一化，作为注册模板。</summary>
    public static float[] Average(IReadOnlyList<float[]> samples)
    {
        if (samples.Count == 0)
            throw new ArgumentException("没有可用的特征样本", nameof(samples));

        var dim = samples[0].Length;
        var acc = new double[dim];
        foreach (var s in samples)
        {
            if (s.Length != dim)
                throw new ArgumentException("特征维度不一致", nameof(samples));
            for (var i = 0; i < dim; i++)
                acc[i] += s[i];
        }

        var result = new float[dim];
        for (var i = 0; i < dim; i++)
            result[i] = (float)(acc[i] / samples.Count);

        return Normalize(result);
    }

    /// <summary>L2 归一化，原地修改并返回。</summary>
    public static float[] Normalize(float[] v)
    {
        double norm = 0;
        for (var i = 0; i < v.Length; i++)
            norm += (double)v[i] * v[i];

        norm = Math.Sqrt(norm);
        if (norm > 1e-9)
            for (var i = 0; i < v.Length; i++)
                v[i] = (float)(v[i] / norm);

        return v;
    }

    /// <summary>SFace 输出维度固定 128；读到别的维度说明模型不对。</summary>
    public static int ExpectedFeatureDim => FeatureDim;

    private static Mat ToPointsMat(Point2f[] pts)
    {
        var m = new Mat(pts.Length, 2, MatType.CV_32F);
        var flat = new float[pts.Length * 2];
        for (var i = 0; i < pts.Length; i++)
        {
            flat[i * 2] = pts[i].X;
            flat[i * 2 + 1] = pts[i].Y;
        }
        Marshal.Copy(flat, 0, m.Data, flat.Length);
        return m;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(FaceEngine));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _detector.Dispose();
            _sface.Dispose();
        }
    }
}
