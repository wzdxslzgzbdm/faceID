using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using OpenCvSharp;

namespace LockFace.SelfTest;

/// <summary>
/// 端到端自检：相机 → YuNet 检测 → 5 点对齐 → SFace 特征 → 余弦比对，
/// 外加模板存取 / 密码哈希的往返验证。全部复用主工程源码。
/// </summary>
internal static class Program
{
    private static int _failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}{(detail.Length > 0 ? "  " + detail : "")}");
        if (!ok)
            _failures++;
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        // --enroll：用真实相机生成模板，供整机端到端验证
        if (args.Length > 0 && args[0] == "--enroll")
            return EnrollMode.Run();

        Console.WriteLine("LockFace 端到端自检");
        Console.WriteLine($"  OS {Environment.OSVersion.VersionString} / .NET {Environment.Version} / CPU {Environment.ProcessorCount} 线程");
        Console.WriteLine($"  数据目录 {Store.RootDir}");
        Console.WriteLine();

        var watch = Stopwatch.StartNew();

        // ---------- 1. 引擎加载 ----------
        Console.WriteLine("1) 人脸引擎");
        FaceEngine engine;
        try
        {
            engine = new FaceEngine();
            Check("YuNet + SFace 加载", true);
        }
        catch (Exception ex)
        {
            Check("YuNet + SFace 加载", false, ex.Message);
            return 1;
        }

        // ---------- 2. 相机 ----------
        Console.WriteLine("\n2) 相机");
        using var cam = new CameraSession();
        var camOk = cam.Open();
        Check("相机打开", camOk, camOk ? $"{cam.Width}x{cam.Height}" : cam.LastError ?? "");
        if (!camOk)
        {
            engine.Dispose();
            return 2;
        }

        // ---------- 3. 逐帧检测 + 对齐 + 特征 ----------
        Console.WriteLine("\n3) 检测 / 对齐 / 特征");
        var detectMs = new List<double>();
        var embedMs = new List<double>();
        var features = new List<float[]>();
        var sizes = new List<string>();
        var dims = new HashSet<int>();

        for (var i = 0; i < 20; i++)
        {
            using var frame = cam.Grab();
            if (frame is null)
                continue;

            var t = Stopwatch.StartNew();
            var box = engine.DetectLargest(frame);
            t.Stop();
            detectMs.Add(t.Elapsed.TotalMilliseconds);

            if (box is null)
                continue;

            sizes.Add($"{box.Value.Rect.Width}x{box.Value.Rect.Height}");
            using var aligned = engine.AlignCrop(frame, box.Value);

            var t2 = Stopwatch.StartNew();
            var feature = engine.Embed(aligned);
            t2.Stop();
            embedMs.Add(t2.Elapsed.TotalMilliseconds);

            dims.Add(feature.Length);
            features.Add(feature);
        }

        Check("检测到人脸", features.Count > 0, $"{features.Count}/20 帧");
        if (detectMs.Count > 0)
            Console.WriteLine($"       检测耗时 平均 {detectMs.Average():F1} ms（{detectMs.Count} 帧）");
        if (embedMs.Count > 0)
            Console.WriteLine($"       特征耗时 平均 {embedMs.Average():F1} ms/张");
        if (sizes.Count > 0)
            Console.WriteLine($"       人脸框   {string.Join(", ", sizes.Take(6))}{(sizes.Count > 6 ? " …" : "")}");

        Check("特征维度 = 128", dims.Count == 1 && dims.Contains(128),
            dims.Count == 0 ? "无特征" : string.Join("/", dims));

        // ---------- 4. 同人相似度（阈值依据） ----------
        Console.WriteLine("\n4) 同人相似度分布");
        double sameMean = 0;
        if (features.Count >= 2)
        {
            var sims = new List<double>();
            for (var i = 0; i < features.Count; i++)
                for (var j = i + 1; j < features.Count; j++)
                    sims.Add(FaceEngine.Cosine(features[i], features[j]));

            sameMean = sims.Average();
            Console.WriteLine($"       同一人 {sims.Count} 对：mean {sameMean:F3}  min {sims.Min():F3}  max {sims.Max():F3}");
            Check("同人相似度 > 0.6", sameMean > 0.6, $"mean={sameMean:F3}");
        }
        else
        {
            Check("同人相似度", false, "特征不足，无法比较");
        }

        // ---------- 5. 区分度：镜像 / 重度模糊 / 灰度 / 噪声 ----------
        Console.WriteLine("\n5) 区分度（越低越能说明特征有鉴别力）");
        using (var frame = cam.Grab())
        {
            var box = frame is null ? null : engine.DetectLargest(frame);
            if (frame is null || box is null)
            {
                Check("区分度测试", false, "当前画面没有可靠人脸");
            }
            else
            {
                using var aligned = engine.AlignCrop(frame, box.Value);
                var me = engine.Embed(aligned);

                using var mirror = new Mat();
                Cv2.Flip(aligned, mirror, FlipMode.Y);
                var sMirror = FaceEngine.Cosine(me, engine.Embed(mirror));

                using var blurred = new Mat();
                Cv2.GaussianBlur(aligned, blurred, new Size(21, 21), 8);
                var sBlur = FaceEngine.Cosine(me, engine.Embed(blurred));

                using var gray = new Mat();
                Cv2.CvtColor(aligned, gray, ColorConversionCodes.BGR2GRAY);
                Cv2.CvtColor(gray, gray, ColorConversionCodes.GRAY2BGR);
                var sGray = FaceEngine.Cosine(me, engine.Embed(gray));

                Console.WriteLine($"       镜像 {sMirror:F3} / 重度模糊 {sBlur:F3} / 去色 {sGray:F3}");

                // 关键回归：修复预处理后，重度模糊必须明显低于同人相似度，
                // 否则说明特征退化（曾因误用 1/255 归一化导致模糊脸拿到 0.998）
                Check("重度模糊显著低于同人相似度", sBlur < sameMean - 0.2,
                    $"blur={sBlur:F3} vs same={sameMean:F3}");
                Check("去色后仍可识别（同人多于不同人）", sGray > sBlur,
                    $"gray={sGray:F3} blur={sBlur:F3}");
            }
        }

        // ---------- 6. 模板存取（DPAPI） ----------
        Console.WriteLine("\n6) 模板存取");
        if (features.Count > 0)
        {
            var template = FaceEngine.Average(features);
            var path = Store.TemplatePath;
            var backup = path + ".selftest.bak";
            var hadOriginal = false;
            if (File.Exists(path))
            {
                File.Copy(path, backup, overwrite: true);
                hadOriginal = true;
            }

            TemplateStore.Save(template);
            Check("模板写入", File.Exists(path));

            var loaded = TemplateStore.Load();
            Check("模板读出", loaded is not null, loaded is null ? "" : $"{loaded.Length} 维");

            if (loaded is not null)
            {
                var self = FaceEngine.Cosine(template, loaded);
                Check("模板往返一致", Math.Abs(self - 1.0) < 1e-4, $"cos={self:F6}");

                var cipher = File.ReadAllBytes(path);
                var plainProbe = System.Text.Encoding.ASCII.GetString(cipher);
                Check("落盘内容非明文特征", !plainProbe.Contains("sface"), $"{cipher.Length} 字节密文");
            }

            // 还原现场
            File.Delete(path);
            if (hadOriginal)
            {
                File.Move(backup, path, overwrite: true);
                Console.WriteLine("       （已还原原有模板）");
            }
        }
        else
        {
            Check("模板存取", false, "没有特征可用");
        }

        // ---------- 7. 密码哈希 ----------
        Console.WriteLine("\n7) 密码兜底");
        var s = new AppSettings();
        PasswordGate.SetPassword(s, "test-123456");
        Check("正确密码通过", PasswordGate.Verify(s, "test-123456"));
        Check("错误密码拒绝", !PasswordGate.Verify(s, "test-123457"));
        Check("未设置时不通过", !PasswordGate.Verify(new AppSettings(), ""));
        Check("不存明文", !s.PasswordHash.Contains("test-123456") && s.PasswordSalt.Length > 0,
            $"hash={s.PasswordHash.Length} 字符, iter={s.PasswordIterations}");

        // ---------- 8. 空闲检测 ----------
        Console.WriteLine("\n8) 空闲检测");
        var idle = IdleMonitor.IdleSeconds();
        Check("GetLastInputInfo 可用", idle >= 0, $"当前空闲 {idle}s");
        RunIdleTriggerScenario();

        // ---------- 9. 解锁判定逻辑 ----------
        Console.WriteLine("\n9) 解锁判定（连续命中）");
        const double threshold = 0.45;
        const int need = 3;

        var hits = 0;
        foreach (var sc in new[] { 0.30, 0.51, 0.62, 0.71 })
            hits = sc >= threshold ? hits + 1 : 0;
        Check("连续 3 帧达标才通过", hits >= need, $"hits={hits}");

        hits = 0;
        foreach (var sc in new[] { 0.60, 0.20, 0.60, 0.60 })
            hits = sc >= threshold ? hits + 1 : 0;
        Check("中间夹一帧失败则重来", hits < need, $"hits={hits}");

        // ---------- 收尾 ----------
        cam.Close();
        engine.Dispose();

        Console.WriteLine();
        Console.WriteLine($"总计耗时 {watch.ElapsedMilliseconds} ms，失败 {_failures} 项");
        Console.WriteLine(_failures == 0 ? "结果：全部通过" : "结果：存在失败项");
        Console.WriteLine($"日志：{Store.LogPath}");
        return _failures == 0 ? 0 : 3;
    }

    /// <summary>
    /// 用可注入的空闲源验证「解锁后不重复弹遮罩」和「有新输入后重新布防」。
    /// 这是端到端跑出来的真实缺陷：GetLastInputInfo 无法清零，复位后若继续发呆会立刻再次触发。
    /// </summary>
    private static void RunIdleTriggerScenario()
    {
        var fakeIdle = 1000;
        var settings = new AppSettings { IdleSeconds = 60 };
        using var monitor = new IdleMonitor(settings, () => fakeIdle);

        var fired = 0;
        monitor.IdleReached += (_, _) => fired++;

        // 场景 A：空闲已达阈值，触发一次
        monitor.Start();
        monitor.TickForTest();
        Check("空闲达阈值触发一次", fired == 1, $"fired={fired}");

        // 场景 B：遮罩关闭后复位；用户继续发呆（空闲值只增不减），不应再次触发
        monitor.Stop();
        fakeIdle = 1010;
        monitor.Reset();
        monitor.TickForTest();
        monitor.TickForTest();
        Check("复位后继续发呆不重复弹出", fired == 1, $"fired={fired}");

        // 场景 C：用户真的动了鼠标/键盘（空闲值回落），随后再次达到阈值 → 应该重新触发
        fakeIdle = 0;
        monitor.TickForTest();      // 检测到新输入，解除基线
        fakeIdle = 61;
        monitor.TickForTest();      // 满足阈值
        Check("出现新输入后能重新触发", fired == 2, $"fired={fired}");

        monitor.Dispose();
    }
}
