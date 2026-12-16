using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using QuickPalette.AI.Prompts;
using QuickPalette.AI.Providers;

namespace QuickPalette.AI.Tests;

/// <summary>智谱视觉客户端：请求协议、Base64 单图、错误分类、超时/取消，全部用 stub HTTP，不联网。</summary>
public class ZhipuVisionClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public int Calls { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            => _handler = handler;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return await _handler(request, ct);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ZhipuVisionClient Create(StubHandler handler, string apiKey = "zhipu-test-key", TimeSpan? timeout = null)
        => new(new ZhipuVisionOptions(apiKey, ZhipuVisionClient.DefaultModel, ZhipuVisionClient.DefaultBaseUrl,
            timeout ?? TimeSpan.FromSeconds(5)), new HttpClient(handler));

    private static AiVisionRequest Request()
        => VisionAiPrompts.BuildRequest("glm-4.6v-flash", new byte[] { 1, 2, 3, 4 }, VisionAiTask.Explain);

    [Fact]
    public async Task Success_PostsSingleImageAndText_AsOpenAiCompatibleVisionRequest()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            """{"choices":[{"message":{"role":"assistant","content":"  图中的报错是连接超时。  "}}]}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.True(result.Success);
        Assert.Equal("图中的报错是连接超时。", result.Content);
        Assert.Equal("https://open.bigmodel.cn/api/paas/v4/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("zhipu-test-key", handler.LastRequest.Headers.Authorization.Parameter);

        using var doc = JsonDocument.Parse(handler.LastBody!);
        var root = doc.RootElement;
        Assert.Equal("glm-4.6v-flash", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("disabled", root.GetProperty("thinking").GetProperty("type").GetString());
        var message = root.GetProperty("messages")[0];
        Assert.Equal("user", message.GetProperty("role").GetString());
        var content = message.GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.Equal("image_url", content[0].GetProperty("type").GetString());
        var imageUrl = content[0].GetProperty("image_url").GetProperty("url").GetString()!;
        Assert.Equal(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), imageUrl);
        Assert.DoesNotContain("data:", imageUrl);
        Assert.Equal("text", content[1].GetProperty("type").GetString());
        Assert.Contains("解释这张截图", content[1].GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(400, AiErrorKind.BadRequest)]
    [InlineData(401, AiErrorKind.Unauthorized)]
    [InlineData(403, AiErrorKind.Unauthorized)]
    [InlineData(422, AiErrorKind.BadRequest)]
    [InlineData(429, AiErrorKind.RateLimited)]
    [InlineData(500, AiErrorKind.ServerError)]
    [InlineData(503, AiErrorKind.ServerError)]
    public async Task HttpError_IsMappedToReadableKind(int status, AiErrorKind expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json((HttpStatusCode)status,
            """{"error":{"code":"1302","message":"too many requests"}}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(expected, result.ErrorKind);
        Assert.Equal(status, result.StatusCode);
        Assert.Contains("智谱视觉", result.ErrorMessage);
    }

    [Fact]
    public async Task EmptyKey_ReturnsNotConfigured_WithoutHttpCall()
    {
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("must not call"));
        using var client = Create(handler, apiKey: "");
        var result = await client.CompleteAsync(Request());
        Assert.False(result.Success);
        Assert.Equal(AiErrorKind.NotConfigured, result.ErrorKind);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Http429_ProviderCode1305_IsReportedAsPlatformOverload_NotUserRateLimit()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json((HttpStatusCode)429,
            """{"error":{"code":"1305","message":"该模型当前访问量过大，请您稍后再试"}}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(AiErrorKind.ServerError, result.ErrorKind);
        Assert.Equal(429, result.StatusCode);
        Assert.Contains("访问量过大", result.ErrorMessage);
        Assert.Contains("不是你的账户限流", result.ErrorMessage);
        Assert.Contains("该模型当前访问量过大", result.ErrorMessage);
        Assert.DoesNotContain("。：", result.ErrorMessage);
    }

    [Fact]
    public async Task Timeout_IsReportedAsTimeout_NotCallerCancellation()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = Create(handler, timeout: TimeSpan.FromMilliseconds(80));
        var result = await client.CompleteAsync(Request());
        Assert.False(result.Success);
        Assert.Equal(AiErrorKind.Timeout, result.ErrorKind);
    }

    [Fact]
    public async Task CallerCancellation_PropagatesOperationCanceledException()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = Create(handler);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(60));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CompleteAsync(Request(), cts.Token));
    }

    [Theory]
    [InlineData("https://open.bigmodel.cn/api/paas/v4")]
    [InlineData("https://open.bigmodel.cn/api/paas/v4/")]
    [InlineData("https://open.bigmodel.cn/api/paas/v4/chat/completions")]
    public void ResolveEndpoint_AcceptsRootOrFullEndpoint(string input)
    {
        Assert.Equal("https://open.bigmodel.cn/api/paas/v4/chat/completions",
            ZhipuVisionClient.ResolveEndpoint(input).ToString());
    }

    [Fact]
    public void ResolveEndpoint_RejectsNonHttpsAndCredentials()
    {
        Assert.Throws<ArgumentException>(() => ZhipuVisionClient.ResolveEndpoint("http://open.bigmodel.cn/api/paas/v4"));
        Assert.Throws<ArgumentException>(() => ZhipuVisionClient.ResolveEndpoint("https://user:pass@open.bigmodel.cn/api/paas/v4"));
        Assert.Throws<ArgumentException>(() => ZhipuVisionClient.ResolveEndpoint("not a url"));
    }
}
