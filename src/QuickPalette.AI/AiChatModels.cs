namespace QuickPalette.AI;

/// <summary>AI 调用的错误分类；界面据此显示可读的提示，不需要解析异常文本。</summary>
public enum AiErrorKind
{
    None = 0,
    NotConfigured,
    InvalidConfiguration,
    Unauthorized,
    QuotaExceeded,
    RateLimited,
    BadRequest,
    ServerError,
    Network,
    Timeout,
    InvalidResponse,
    Unknown
}

/// <summary>聊天补全消息（role：system / user / assistant）。</summary>
public sealed record AiChatMessage(string Role, string Content)
{
    public static AiChatMessage System(string content) => new("system", content);
    public static AiChatMessage User(string content) => new("user", content);
    public static AiChatMessage Assistant(string content) => new("assistant", content);
}

/// <summary>与供应商无关的聊天补全请求。</summary>
public sealed record AiChatRequest(
    string Model,
    IReadOnlyList<AiChatMessage> Messages,
    int MaxTokens = 1024,
    double Temperature = 0.3);

/// <summary>聊天补全结果：失败时带 ErrorKind / ErrorMessage，不向界面抛异常（取消除外）。</summary>
public sealed record AiChatResponse(
    bool Success,
    string Content,
    AiErrorKind ErrorKind,
    string ErrorMessage,
    int? StatusCode)
{
    public static AiChatResponse Ok(string content)
        => new(true, content, AiErrorKind.None, string.Empty, null);

    public static AiChatResponse Fail(AiErrorKind kind, string message, int? statusCode = null)
        => new(false, string.Empty, kind, message, statusCode);
}

/// <summary>
/// AI 供应商接口：第一版只实现 DeepSeek；以后新增其他供应商时实现该接口即可，
/// 界面与调用方不需要知道具体 HTTP 协议。
/// </summary>
public interface IAiChatClient
{
    Task<AiChatResponse> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken = default);
}
