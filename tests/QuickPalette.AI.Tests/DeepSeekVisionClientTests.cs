using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using QuickPalette.AI.Prompts;
using QuickPalette.AI.Providers;

namespace QuickPalette.AI.Tests;

/// <summary>DeepSeek 视觉客户端（deepseek-flash）：请求协议、data URL 单图、错误分类、超时/取消，全部用 stub HTTP。</summary>
public class DeepSeekVisionClientTests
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

    private static DeepSeekVisionClient Create(StubHandler handler, string apiKey = "deepseek-test-key", TimeSpan? timeout = null)
        => new(new DeepSeekVisionOptions(apiKey, DeepSeekVisionClient.DefaultModel, DeepSeekVisionClient.DefaultBaseUrl,
            timeout ?? TimeSpan.FromSeconds(5)), new HttpClient(handler));

    private static AiVisionRequest Request()
        => VisionAiPrompts.BuildRequest("deepseek-flash", new byte[] { 1, 2, 3, 4 }, VisionAiTask.Explain);

    [Fact]
    public async Task Success_PostsTextAndImageDataUrl_ToDeepSeekChatCompletions()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            """{"choices":[{"message":{"role":"assistant","content":"  图中的报错是连接超时。  "}}]}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.True(result.Success);
        Assert.Equal("图中的报错是连接超时。", result.Content);
        Assert.Equal("https://api.deepseek.com/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("deepseek-test-key", handler.LastRequest.Headers.Authorization.Parameter);

        using var doc = JsonDocument.Parse(handler.LastBody!);
        var root = doc.RootElement;
        Assert.Equal("deepseek-flash", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("disabled", root.GetProperty("thinking").GetProperty("type").GetString());
        var message = root.GetProperty("messages")[0];
        Assert.Equal("user", message.GetProperty("role").GetString());
        var content = message.GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.Equal("text", content[0].GetProperty("type").GetString());
        Assert.Contains("解释这张截图", content[0].GetProperty("text").GetString());
        Assert.Equal("image_url", content[1].GetProperty("type").GetString());
        var imageUrl = content[1].GetProperty("image_url").GetProperty("url").GetString()!;
        Assert.Equal("data:image/jpeg;base64," + Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), imageUrl);
        Assert.Equal("high", content[1].GetProperty("image_url").GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData(400, AiErrorKind.BadRequest)]
    [InlineData(401, AiErrorKind.Unauthorized)]
    [InlineData(402, AiErrorKind.QuotaExceeded)]
    [InlineData(403, AiErrorKind.Unauthorized)]
    [InlineData(422, AiErrorKind.BadRequest)]
    [InlineData(429, AiErrorKind.RateLimited)]
    [InlineData(500, AiErrorKind.ServerError)]
    [InlineData(503, AiErrorKind.ServerError)]
    public async Task HttpError_IsMappedToReadableKind(int status, AiErrorKind expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json((HttpStatusCode)status,
            """{"error":{"message":"test error"}}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(expected, result.ErrorKind);
        Assert.Equal(status, result.StatusCode);
        Assert.Contains("DeepSeek", result.ErrorMessage);
        Assert.Contains("test error", result.ErrorMessage);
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
    [InlineData("https://api.deepseek.com")]
    [InlineData("https://api.deepseek.com/")]
    [InlineData("https://api.deepseek.com/chat/completions")]
    public void ResolveEndpoint_AcceptsRootOrFullEndpoint(string input)
    {
        Assert.Equal("https://api.deepseek.com/chat/completions",
            DeepSeekVisionClient.ResolveEndpoint(input).ToString());
    }

    [Fact]
    public void ResolveEndpoint_RejectsNonHttpsAndCredentials()
    {
        Assert.Throws<ArgumentException>(() => DeepSeekVisionClient.ResolveEndpoint("http://api.deepseek.com"));
        Assert.Throws<ArgumentException>(() => DeepSeekVisionClient.ResolveEndpoint("https://user:pass@api.deepseek.com"));
        Assert.Throws<ArgumentException>(() => DeepSeekVisionClient.ResolveEndpoint("not a url"));
    }
}
