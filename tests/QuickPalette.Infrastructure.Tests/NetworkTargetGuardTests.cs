using System.Net;
using System.Net.Http;
using QuickPalette.Infrastructure.Net;

namespace QuickPalette.Infrastructure.Tests;

/// <summary>智能链接嗅探的公网目标校验（SSRF 防护）。</summary>
public class NetworkTargetGuardTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("93.184.216.34")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2001:4860:4860::8888")]
    public void PublicAddresses_AreAccepted(string text)
    {
        Assert.True(NetworkTargetGuard.IsPublicAddress(IPAddress.Parse(text)));
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.168.1.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("2001:db8::1")]
    [InlineData("2001::1")]
    [InlineData("2002:7f00:1::1")]
    public void PrivateReservedAndMappedAddresses_AreRejected(string text)
    {
        Assert.False(NetworkTargetGuard.IsPublicAddress(IPAddress.Parse(text)));
    }

    [Theory]
    [InlineData("https://example.com/page")]
    [InlineData("http://example.com/page")]
    [InlineData("https://example.com:443/page")]
    [InlineData("http://example.com:80/page")]
    public void HttpUris_WithDefaultPorts_AreAccepted(string text)
    {
        Assert.True(NetworkTargetGuard.TryValidateHttpUri(new Uri(text), out _));
    }

    [Theory]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///C:/Windows/cmd.exe")]
    [InlineData("https://example.com:8443/page")]
    [InlineData("http://example.com:8080/page")]
    [InlineData("http://user:pass@example.com/page")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    public void UnsafeOrNonDefaultHttpUris_AreRejected(string text)
    {
        Assert.False(NetworkTargetGuard.TryValidateHttpUri(new Uri(text), out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public async Task HttpHandler_ConnectCallback_Rejects_LoopbackHostname()
    {
        // 「localhost」不是 IP 字面量：必须靠 ConnectCallback 在 DNS 解析后拒绝，
        // 不能只在 TryValidateHttpUri 里挡 IP 字面量就算完成。
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = NetworkTargetGuard.ConnectPublicAsync
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("http://localhost/"));
    }
}
