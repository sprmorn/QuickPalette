using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using QuickPalette.AI.Providers;

namespace QuickPalette.AI.Tests;

/// <summary>DeepSeek 客户端测试：请求协议、响应提取、错误分类、超时/取消，全部用 stub HTTP handler，不访问网络。</summary>
public class DeepSeekChatClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public int Calls { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return await _handler(request, ct);
        }
    }

    private static DeepSeekChatClient Create(StubHandler handler, string apiKey = "sk-test-key",
        string baseUrl = DeepSeekChatClient.DefaultBaseUrl, TimeSpan? timeout = null)
    {
        var options = new DeepSeekOptions(apiKey, DeepSeekChatClient.DefaultModel, baseUrl,
            timeout ?? TimeSpan.FromSeconds(5));
        return new DeepSeekChatClient(options, new HttpClient(handler));
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static AiChatRequest Request() => new(
        DeepSeekChatClient.DefaultModel,
        new[] { AiChatMessage.System("sys"), AiChatMessage.User("hello") });

    [Fact]
    public async Task Success_PostsOpenAiCompatibleBody_AndExtractsContent()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            """{"choices":[{"message":{"role":"assistant","content":"  你好  "}}]}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.True(result.Success);
        Assert.Equal("你好", result.Content);
        Assert.Equal("https://api.deepseek.com/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("sk-test-key", handler.LastRequest.Headers.Authorization.Parameter);
        Assert.Equal("application/json", handler.LastRequest.Headers.Accept.ToString());

        using var doc = JsonDocument.Parse(handler.LastBody!);
        var root = doc.RootElement;
        Assert.Equal("deepseek-chat", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        var messages = root.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("hello", messages[1].GetProperty("content").GetString());
        Assert.True(root.GetProperty("max_tokens").GetInt32() > 0);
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
    public async Task HttpError_IsMapped_AndKeepsProviderMessage(int status, AiErrorKind expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json((HttpStatusCode)status,
            """{"error":{"message":"provider says no"}}""")));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(expected, result.ErrorKind);
        Assert.Equal(status, result.StatusCode);
        Assert.Contains("provider says no", result.ErrorMessage);
    }

    [Fact]
    public async Task EmptyApiKey_ReturnsNotConfigured_WithoutHttpCall()
    {
        var handler = new StubHandler((_, _) => throw new Xunit.Sdk.XunitException("should not send"));
        using var client = Create(handler, apiKey: "  ");

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(AiErrorKind.NotConfigured, result.ErrorKind);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("http://api.deepseek.com")]
    [InlineData("not-a-url")]
    [InlineData("https://user:pass@api.deepseek.com")]
    [InlineData("https://api.deepseek.com/chat/completions?x=1&api_key=should-not-leak")]
    public async Task InvalidOrUnsafeBaseUrl_IsRejected_WithoutHttpCall(string baseUrl)
    {
        var handler = new StubHandler((_, _) => throw new Xunit.Sdk.XunitException("should not send"));
        using var client = Create(handler, baseUrl: baseUrl);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(AiErrorKind.InvalidConfiguration, result.ErrorKind);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("not json", AiErrorKind.InvalidResponse)]
    [InlineData("{}", AiErrorKind.InvalidResponse)]
    [InlineData("""{"choices":[]}""", AiErrorKind.InvalidResponse)]
    [InlineData("""{"choices":[{"message":{"content":"   "}}]}""", AiErrorKind.InvalidResponse)]
    public async Task MalformedOrEmptySuccessResponse_IsInvalidResponse(string body, AiErrorKind expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, body)));
        using var client = Create(handler);

        var result = await client.CompleteAsync(Request());

        Assert.False(result.Success);
        Assert.Equal(expected, result.ErrorKind);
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
    [InlineData("https://api.deepseek.com", "https://api.deepseek.com/chat/completions")]
    [InlineData("https://api.deepseek.com/", "https://api.deepseek.com/chat/completions")]
    [InlineData("https://api.deepseek.com/v1", "https://api.deepseek.com/v1/chat/completions")]
    [InlineData("https://api.deepseek.com/chat/completions", "https://api.deepseek.com/chat/completions")]
    [InlineData("https://api.deepseek.com/v1/chat/completions/", "https://api.deepseek.com/v1/chat/completions")]
    public void ResolveEndpoint_NormalizesRootAndFullEndpoint(string input, string expected)
    {
        Assert.Equal(expected, DeepSeekChatClient.ResolveEndpoint(input).ToString());
    }

    [Fact]
    public void ResolveEndpoint_RejectsNonHttpsAndCredentials()
    {
        Assert.Throws<ArgumentException>(() => DeepSeekChatClient.ResolveEndpoint("http://api.deepseek.com"));
        Assert.Throws<ArgumentException>(() => DeepSeekChatClient.ResolveEndpoint("https://user:pass@api.deepseek.com"));
        Assert.Throws<ArgumentException>(() => DeepSeekChatClient.ResolveEndpoint("not a url"));
    }

    [Fact]
    public async Task InjectedHttpClient_IsReusableAfterClientDispose()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            """{"choices":[{"message":{"role":"assistant","content":"OK"}}]}""")));
        using var http = new HttpClient(handler);
        var options = new DeepSeekOptions("sk-test-key", DeepSeekChatClient.DefaultModel);

        using (var first = new DeepSeekChatClient(options, http))
        {
            Assert.True((await first.CompleteAsync(Request())).Success);
        }

        using (var second = new DeepSeekChatClient(options, http))
        {
            Assert.True((await second.CompleteAsync(Request())).Success);
        }
        Assert.Equal(2, handler.Calls);
    }
}
