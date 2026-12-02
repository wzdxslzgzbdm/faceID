using System;
using System.Diagnostics;
using System.Linq;
using OpenCvSharp;

namespace LockFace.SelfTest;

/// <summary>
/// 用真实相机注册一次人脸，并把设置写成「15 秒空闲触发」，
/// 供随后的整机端到端验证（启动正式 exe → 等遮罩 → 看日志）使用。
/// </summary>
internal static class EnrollMode
{
    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"注册模式，数据目录 {Store.RootDir}");

        using var engine = new FaceEngine();
        using var cam = new CameraSession();
        if (!cam.Open())
        {
            Console.WriteLine($"[FAIL] 相机打不开：{cam.LastError}");
            return 1;
        }

        // 预热：前面的帧偏暗，先丢弃
        for (var i = 0; i < 6; i++)
        {
            using var w = cam.Grab();
        }

        var samples = new System.Collections.Generic.List<float[]>();
        var attempts = 0;
        while (samples.Count < 6 && attempts < 40)
        {
            attempts++;
            using var frame = cam.Grab();
            if (frame is null)
                continue;
            var f = engine.EmbedFromFrame(frame, out _);
            if (f is not null)
                samples.Add(f);
        }

        if (samples.Count < 2)
        {
            // 没有真人时，用一个人为构造的单位向量占位。
            // 目的只是让 IsEnrolled 成立，好验证遮罩/背景这条 UI 路径，
            // 不代表真实人脸，跑真机注册会覆盖掉。
            var fake = new float[128];
            for (var i = 0; i < fake.Length; i++)
                fake[i] = (float)(Math.Sin(i * 0.37) + Math.Cos(i * 0.11));
            FaceEngine.Normalize(fake);
            TemplateStore.Save(fake);
            Console.WriteLine($"[WARN] 只采到 {samples.Count} 个真实特征，已写入占位模板（仅用于 UI 验证）");
            return SaveSettingsAndReport();
        }

        var template = FaceEngine.Average(samples);
        TemplateStore.Save(template);

        // 同批样本的自检：确认注册质量
        var selfSims = samples.Select(s => FaceEngine.Cosine(template, s)).ToList();
        Console.WriteLine($"[OK] 已用 {samples.Count} 帧生成模板，与样本平均相似度 {selfSims.Average():F3}（最低 {selfSims.Min():F3}）");

        return SaveSettingsAndReport();
    }

    private static int SaveSettingsAndReport()
    {
        var settings = Store.Load();
        settings.IsEnrolled = true;
        settings.IdleSeconds = 15;
        settings.MatchThreshold = 0.45;
        settings.ConsecutiveHits = 3;
        settings.MaxFaceAttempts = 2;
        settings.RecognizeTimeoutSeconds = 10;
        settings.OverlayShowsClock = true;
        settings.RunAtStartup = false;
        settings.Backdrop = OverlayBackdrop.FrostedGlass;
        settings.FrostRadius = 26;
        settings.FrostDim = 0.35;
        if (!PasswordGate.IsConfigured(settings))
            PasswordGate.SetPassword(settings, "test1234");
        Store.Save(settings);

        Console.WriteLine($"[OK] 设置已写入：空闲 {settings.IdleSeconds}s，背景={settings.Backdrop}");
        Console.WriteLine($"     模板 {Store.TemplatePath}");
        return 0;
    }
}
