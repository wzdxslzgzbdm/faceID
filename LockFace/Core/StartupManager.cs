using System.IO;
using Microsoft.Win32;

namespace LockFace;

/// <summary>开机自启：写 HKCU\...\Run，普通用户权限即可，无需管理员。</summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LockFace";

    private static string ExePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return path;
            // 兜底：dotnet run 场景
            var baseDir = AppContext.BaseDirectory;
            var candidate = Path.Combine(baseDir, "LockFace.exe");
            return File.Exists(candidate) ? candidate : baseDir;
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var v = key?.GetValue(ValueName) as string;
            return !string.IsNullOrEmpty(v);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(ValueName, $"\"{ExePath}\" --tray");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Store.Log($"开机自启设置失败: {ex.Message}");
        }
    }
}
