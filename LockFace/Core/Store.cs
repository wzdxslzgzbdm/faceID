using System.IO;

namespace LockFace;

/// <summary>
/// 设置 / 模板 / 日志的落盘位置。
/// 默认 %LOCALAPPDATA%\LockFace；可用环境变量 LOCKFACE_HOME 覆盖（便携模式、测试用）。
/// 目录不可写时退回程序目录，保证程序永远能启动。
/// </summary>
public static class Store
{
    public static string RootDir { get; } = ResolveRoot();

    public static string SettingsPath => Path.Combine(RootDir, "settings.json");
    public static string TemplatePath => Path.Combine(RootDir, "template.bin");
    public static string LogPath => Path.Combine(RootDir, "lockface.log");
    public static string ModelsDir => Path.Combine(RootDir, "models");

    private static readonly System.Text.Json.JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
    };

    private static string ResolveRoot()
    {
        var candidates = new List<string>();

        var custom = Environment.GetEnvironmentVariable("LOCKFACE_HOME");
        if (!string.IsNullOrWhiteSpace(custom))
            candidates.Add(Path.GetFullPath(custom));

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
            candidates.Add(Path.Combine(local, "LockFace"));

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "data"));

        foreach (var dir in candidates)
        {
            try
            {
                Directory.CreateDirectory(dir);
                Directory.CreateDirectory(Path.Combine(dir, "models"));
                return dir;
            }
            catch
            {
                // 换下一个候选
            }
        }

        // 全都不行：至少返回第一个，让日志能记录失败原因
        return candidates[0];
    }

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log($"设置读取失败，使用默认值: {ex.Message}");
            return new AppSettings();
        }
    }

    public static void Save(AppSettings s)
    {
        try
        {
            File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(s, Json));
        }
        catch (Exception ex)
        {
            Log($"设置保存失败: {ex.Message}");
        }
    }

    private static readonly object LogLock = new();

    /// <summary>带 BOM 的 UTF-8：记事本、PowerShell 都能正确显示中文。</summary>
    private static readonly System.Text.Encoding LogEncoding = new System.Text.UTF8Encoding(true);

    public static void Log(string message)
    {
        try
        {
            lock (LogLock)
            {
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}";
                File.AppendAllText(LogPath, line, LogEncoding);
            }
        }
        catch
        {
            // 日志失败不能影响主流程
        }
    }
}
