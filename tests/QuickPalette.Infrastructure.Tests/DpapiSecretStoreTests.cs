using System.Text;
using QuickPalette.Infrastructure.Security;

namespace QuickPalette.Infrastructure.Tests;

/// <summary>API Key 等小密钥的 DPAPI 存储：不落明文、可往返、可删除。</summary>
public class DpapiSecretStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "QuickPaletteTests", "dpapi-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* 清理失败忽略 */ }
    }

    [Fact]
    public void SaveLoadDelete_RoundTrip_AndCiphertextDoesNotContainPlaintext()
    {
        if (!OperatingSystem.IsWindows()) return; // DPAPI 是 Windows 用户范围
        var store = new DpapiSecretStore(_dir);
        const string secret = "sk-quickpalette-test-中文-1234567890";

        Assert.False(store.HasSecret("deepseek"));
        Assert.Null(store.Load("deepseek"));

        store.Save("deepseek", secret);

        Assert.True(store.HasSecret("deepseek"));
        Assert.Equal(secret, store.Load("deepseek"));
        var cipher = File.ReadAllBytes(store.GetSecretPath("deepseek"));
        Assert.True(cipher.Length > 0);
        Assert.DoesNotContain(Encoding.UTF8.GetString(cipher), "quickpalette");
        Assert.False(File.ReadAllText(store.GetSecretPath("deepseek"), Encoding.UTF8).Contains("sk-quickpalette"));

        Assert.True(store.Delete("deepseek"));
        Assert.False(store.HasSecret("deepseek"));
        Assert.Null(store.Load("deepseek"));
    }

    [Fact]
    public void Save_ReplacesExisting_AndEmptySecretIsRejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new DpapiSecretStore(_dir);
        store.Save("deepseek", "first-secret");
        store.Save("deepseek", "second-secret");
        Assert.Equal("second-secret", store.Load("deepseek"));
        Assert.Throws<ArgumentException>(() => store.Save("deepseek", "  "));
        Assert.Throws<ArgumentException>(() => store.GetSecretPath("..\\outside"));
        Assert.False(store.Delete("not-there"));
    }
}
