using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LockFace;

/// <summary>人脸模板：DPAPI 加密后落盘，只保存 128 维特征，不保存任何原图。</summary>
public static class TemplateStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LockFace.Template.v1");

    public static bool Exists => File.Exists(Store.TemplatePath);

    public static void Save(float[] template)
    {
        var plain = Serialize(template);
        var cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Store.TemplatePath, cipher);
        Store.Log($"模板已保存（{template.Length} 维，{cipher.Length} 字节密文）");
    }

    public static float[]? Load()
    {
        try
        {
            if (!Exists)
                return null;
            var cipher = File.ReadAllBytes(Store.TemplatePath);
            var plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
            return Deserialize(plain);
        }
        catch (Exception ex)
        {
            Store.Log($"模板读取失败: {ex.Message}");
            return null;
        }
    }

    public static void Delete()
    {
        try
        {
            if (Exists)
                File.Delete(Store.TemplatePath);
        }
        catch (Exception ex)
        {
            Store.Log($"模板删除失败: {ex.Message}");
        }
    }

    private static byte[] Serialize(float[] data)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(0x4C46_5431); // "LFT1"
        bw.Write(data.Length);
        foreach (var v in data)
            bw.Write(v);
        bw.Flush();
        return ms.ToArray();
    }

    private static float[] Deserialize(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var br = new BinaryReader(ms);
        var magic = br.ReadInt32();
        if (magic != 0x4C46_5431)
            throw new InvalidDataException("模板魔数不匹配");
        var len = br.ReadInt32();
        if (len is <= 0 or > 4096)
            throw new InvalidDataException($"模板维度异常: {len}");
        var arr = new float[len];
        for (var i = 0; i < len; i++)
            arr[i] = br.ReadSingle();
        return arr;
    }
}

/// <summary>密码兜底：PBKDF2-SHA256 加盐哈希，只存哈希不存明文。</summary>
public static class PasswordGate
{
    public static bool IsConfigured(AppSettings s) =>
        !string.IsNullOrEmpty(s.PasswordHash) && !string.IsNullOrEmpty(s.PasswordSalt);

    public static void SetPassword(AppSettings s, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Derive(password, salt, s.PasswordIterations);
        s.PasswordSalt = Convert.ToBase64String(salt);
        s.PasswordHash = Convert.ToBase64String(hash);
    }

    public static bool Verify(AppSettings s, string password)
    {
        if (!IsConfigured(s))
            return false;
        try
        {
            var salt = Convert.FromBase64String(s.PasswordSalt);
            var expected = Convert.FromBase64String(s.PasswordHash);
            var actual = Derive(password, salt, s.PasswordIterations);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt, int iterations)
    {
        if (iterations < 10_000)
            iterations = 200_000;
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
    }
}
