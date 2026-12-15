namespace QuickPalette.AI.Providers;

using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

/// <summary>
/// DeepSeek 官方 API（OpenAI 兼容的 chat completions）的最小客户端。
/// 只做非流式一次性补全：请求超时/取消、HTTP 状态分类、响应文本提取。
/// API Key 不写日志、不出现在异常消息里。
/// </summary>
public sealed class DeepSeekChatClient : IAiChatClient, IDisposable
{
    public const string DefaultBaseUrl = "https://api.deepseek.com";
    public const string DefaultModel = "deepseek-chat";
    public const int DefaultTimeoutSeconds = 60;
    public const int MaxResponseChars = 262_144;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly DeepSeekOptions _options;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public DeepSeekChatClient(DeepSeekOptions options, HttpClient? httpClient = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = httpClient ?? new HttpClient();
        _ownsHttpClient = httpClient is null;
    }

    public async Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken = default)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            return AiChatResponse.Fail(AiErrorKind.NotConfigured, "尚未配置 DeepSeek API Key。");
        }

        if (string.IsNullOrWhiteSpace(_options.Model))
        {
            return AiChatResponse.Fail(AiErrorKind.InvalidConfiguration, "尚未配置 DeepSeek 模型名。");
        }

        if (string.IsNullOrWhiteSpace(request.Model))
        {
            return AiChatResponse.Fail(AiErrorKind.InvalidConfiguration, "模型名为空。");
        }

        Uri endpoint;
        try
        {
            endpoint = ResolveEndpoint(_options.BaseUrl);
        }
        catch (ArgumentException ex)
        {
            return AiChatResponse.Fail(AiErrorKind.InvalidConfiguration, ex.Message);
        }

        using var timeoutCts = new CancellationTokenSource(_options.EffectiveTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var payload = new
            {
                model = request.Model,
                messages = request.Messages
                    .Select(m => new { role = m.Role, content = m.Content })
                    .ToArray(),
                stream = false,
                temperature = request.Temperature,
                max_tokens = request.MaxTokens
            };

            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions),
                Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var body = await ReadBodyLimitedAsync(response, MaxResponseChars, linked.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return MapHttpError(response.StatusCode, status, body);
            }

            var content = ExtractContent(body);
            if (string.IsNullOrWhiteSpace(content))
            {
                return AiChatResponse.Fail(AiErrorKind.InvalidResponse,
                    "DeepSeek 返回了空内容或无法识别的响应格式。", status);
            }

            return AiChatResponse.Ok(content.Trim());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // 用户取消：交给调用方按“已取消”处理，不当错误弹窗
        }
        catch (OperationCanceledException)
        {
            return AiChatResponse.Fail(AiErrorKind.Timeout, "DeepSeek 响应超时，请稍后重试。");
        }
        catch (HttpRequestException ex)
        {
            return AiChatResponse.Fail(AiErrorKind.Network, "网络请求失败：" + ex.Message);
        }
        catch (System.Text.Json.JsonException)
        {
            return AiChatResponse.Fail(AiErrorKind.InvalidResponse, "DeepSeek 返回的不是有效的 JSON。");
        }
        catch (InvalidDataException ex)
        {
            return AiChatResponse.Fail(AiErrorKind.InvalidResponse, ex.Message);
        }
        catch (Exception ex)
        {
            return AiChatResponse.Fail(AiErrorKind.Unknown, "AI 请求失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 把设置里的 API 根地址规范成 chat completions 端点。
    /// 仅接受 https（API Key 不允许明文 HTTP 传输）；支持传根地址或完整 chat/completions 地址。
    /// </summary>
    public static Uri ResolveEndpoint(string? baseUrl)
    {
        var raw = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var baseUri) ||
            !string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(baseUri.Host) ||
            !string.IsNullOrEmpty(baseUri.UserInfo) ||
            !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new ArgumentException("接口地址必须是有效的 https 地址（可填 https://api.deepseek.com）。");
        }

        var path = baseUri.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            path += "/chat/completions";
        }

        var built = new UriBuilder(baseUri)
        {
            Path = path,
            Query = string.Empty,
            Fragment = string.Empty
        };
        return built.Uri;
    }

    private static async Task<string> ReadBodyLimitedAsync(
        HttpResponseMessage response, int maxChars, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[8192];
        var sb = new StringBuilder();
        while (true)
        {
            var n = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (n <= 0) break;
            if (sb.Length + n > maxChars)
            {
                throw new InvalidDataException("DeepSeek 响应体过大，已中止读取。");
            }
            sb.Append(buffer, 0, n);
        }
        return sb.ToString();
    }

    private static AiChatResponse MapHttpError(System.Net.HttpStatusCode statusCode, int status, string body)
    {
        var detail = TryGetErrorMessage(body);
        var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : "：" + detail;
        return status switch
        {
            401 or 403 => AiChatResponse.Fail(AiErrorKind.Unauthorized,
                "DeepSeek API Key 无效或没有权限，请检查 设置 → AI。" + suffix, status),
            402 => AiChatResponse.Fail(AiErrorKind.QuotaExceeded,
                "DeepSeek 账户余额不足，请充值后重试。" + suffix, status),
            429 => AiChatResponse.Fail(AiErrorKind.RateLimited,
                "DeepSeek 请求过于频繁（限流），请稍后重试。" + suffix, status),
            400 or 422 => AiChatResponse.Fail(AiErrorKind.BadRequest,
                "DeepSeek 拒绝了请求，请检查模型名等设置。" + suffix, status),
            >= 500 => AiChatResponse.Fail(AiErrorKind.ServerError,
                $"DeepSeek 服务暂时不可用（HTTP {status}），请稍后重试。" + suffix, status),
            _ => AiChatResponse.Fail(AiErrorKind.Unknown,
                $"DeepSeek 请求失败（HTTP {status}）。" + suffix, status)
        };
    }

    private static string TryGetErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                var text = (message.GetString() ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                return text.Length <= 300 ? text : text[..300] + "…";
            }
        }
        catch (JsonException)
        {
            // 非 JSON 错误体：不直接回显，避免把 HTML 页面塞进界面
        }
        return string.Empty;
    }

    private static string? ExtractContent(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return null;
        }

        var first = choices[0];
        if (first.ValueKind != JsonValueKind.Object ||
            !first.TryGetProperty("message", out var msg) ||
            msg.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
        {
            return content.GetString();
        }

        return null;
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _http.Dispose();
    }
}

/// <summary>DeepSeek 客户端配置。ApiKey 只来自受保护的本机密钥存储，不来自日志/设置 JSON。</summary>
public sealed record DeepSeekOptions(
    string ApiKey,
    string Model = DeepSeekChatClient.DefaultModel,
    string BaseUrl = DeepSeekChatClient.DefaultBaseUrl,
    TimeSpan? Timeout = null)
{
    public TimeSpan EffectiveTimeout => Timeout is { } timeout && timeout > TimeSpan.Zero
        ? timeout
        : TimeSpan.FromSeconds(DeepSeekChatClient.DefaultTimeoutSeconds);
}
