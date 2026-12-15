namespace QuickPalette.Infrastructure.Security;

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 本机小密钥存储：Windows DPAPI（当前用户范围）+ 独立文件，不进入 settings.json / 普通备份 /
/// 日志。用于保存 AI API Key 等需要隐私保护的短文本。DPAPI 加密后只有同一 Windows 用户能解密。
/// 文件位置：&lt;数据目录&gt;\secrets\&lt;name&gt;.bin。
/// </summary>
public sealed class DpapiSecretStore
{
    private const int CryptProtectUiForbidden = 0x1;
    private readonly string _directory;

    public DpapiSecretStore(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("数据目录不能为空", nameof(dataDirectory));
        _directory = Path.Combine(dataDirectory, "secrets");
    }

    /// <summary>该名称的密钥文件路径（测试/清理用；不包含密钥内容）。</summary>
    public string GetSecretPath(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("密钥名称无效", nameof(name));
        }
        return Path.Combine(_directory, name + ".bin");
    }

    public bool HasSecret(string name) => File.Exists(GetSecretPath(name));

    /// <summary>写入/替换密钥（UTF-8 → DPAPI → 原子替换）。空密钥请使用 Delete。</summary>
    public void Save(string name, string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException("密钥不能为空", nameof(secret));

        Directory.CreateDirectory(_directory);
        var path = GetSecretPath(name);
        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var cipher = Protect(Encoding.UTF8.GetBytes(secret));
            File.WriteAllBytes(tempPath, cipher);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // 尽力清理临时文件
            }
        }
    }

    /// <summary>读取并解密；不存在、损坏或由其他 Windows 用户加密时返回 null（不抛至界面）。</summary>
    public string? Load(string name)
    {
        try
        {
            var path = GetSecretPath(name);
            if (!File.Exists(path)) return null;
            var cipher = File.ReadAllBytes(path);
            if (cipher.Length == 0) return null;
            var plain = Unprotect(cipher);
            var text = Encoding.UTF8.GetString(plain);
            Array.Clear(plain, 0, plain.Length);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>删除已保存的密钥；不存在时静默返回 false。</summary>
    public bool Delete(string name)
    {
        try
        {
            var path = GetSecretPath(name);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] Protect(byte[] plain)
    {
        var input = new DataBlob { cbData = plain.Length, pbData = Marshal.AllocHGlobal(plain.Length) };
        try
        {
            Marshal.Copy(plain, 0, input.pbData, plain.Length);
            DataBlob output;
            if (!CryptProtectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            try
            {
                var cipher = new byte[output.cbData];
                Marshal.Copy(output.pbData, cipher, 0, output.cbData);
                return cipher;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.pbData);
        }
    }

    private static byte[] Unprotect(byte[] cipher)
    {
        var input = new DataBlob { cbData = cipher.Length, pbData = Marshal.AllocHGlobal(cipher.Length) };
        try
        {
            Marshal.Copy(cipher, 0, input.pbData, cipher.Length);
            DataBlob output;
            if (!CryptUnprotectData(ref input, out var description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            try
            {
                var plain = new byte[output.cbData];
                Marshal.Copy(output.pbData, plain, 0, output.cbData);
                return plain;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
                if (description != IntPtr.Zero) LocalFree(description);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        IntPtr szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        out IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
