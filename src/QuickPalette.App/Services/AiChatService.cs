namespace QuickPalette.App.Services;

using System.Net.Http;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.AI.Providers;
using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using QuickPalette.Infrastructure.Security;
using Serilog;

/// <summary>
/// App 层的 AI 编排（当前只接 DeepSeek）：
/// 读取当前设置 → 从 DPAPI 密钥存储取 Key → 构造一次性文本请求（OCR / 剪贴板）→ 调 DeepSeek 客户端。
/// 本类不缓存设置（通过 Func 读当前值），设置保存后下一次请求立即生效。
/// 不记录原文或 API Key。
/// </summary>
public sealed class AiChatService
{
    public const string DeepSeekSecretName = "deepseek";

    /// <summary>
    /// 复用的连接池（AI 调用低频，但不应每次请求新建/释放 HttpClient）。
    /// 请求超时由 DeepSeekChatClient 的 linked CTS 控制，所以这里关闭 HttpClient 自己的超时；
    /// PooledConnectionLifetime 让 DNS 变化后旧连接会自然轮换。
    /// </summary>
    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly ILogger _logger;
    private readonly DpapiSecretStore _secrets;
    private readonly Func<Settings> _getSettings;

    public AiChatService(string dataDirectory, ILogger logger, Func<Settings> getSettings)
    {
        _logger = logger;
        _getSettings = getSettings;
        _secrets = new DpapiSecretStore(dataDirectory);
    }

    public const string ProviderName = "DeepSeek";

    /// <summary>当前设置里配置的模型（空值回退默认）。</summary>
    public string CurrentModel
    {
        get
        {
            var model = _getSettings().AiModel;
            return string.IsNullOrWhiteSpace(model) ? DeepSeekChatClient.DefaultModel : model.Trim();
        }
    }

    /// <summary>是否已经保存了 DeepSeek API Key（仅查询；不解密到调用方）。</summary>
    public bool HasSavedKey => !string.IsNullOrWhiteSpace(_secrets.Load(DeepSeekSecretName));

    /// <summary>当前设置中的自定义快捷选项（已清洗、限制数量与长度）。</summary>
    public IReadOnlyList<AiCustomPrompt> CustomPrompts
        => AiCustomPromptSanitizer.Normalize(_getSettings().AiCustomPrompts);

    /// <summary>从 OCR 结果发起一次 AI 处理；错误以 AiChatResponse 返回，不抛普通业务异常。</summary>
    public async Task<AiChatResponse> CompleteOcrAsync(
        string ocrText,
        OcrAiTask task,
        string? extraRequirement,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => OcrAiPrompts.BuildOcrRequest(model, ocrText, task, extraRequirement),
            "OCR", cancellationToken);

    /// <summary>OCR 文本 + 用户自定义快捷提示词（提示词只作为任务指令，OCR 文本仍是不可信数据）。</summary>
    public async Task<AiChatResponse> CompleteOcrCustomAsync(
        string ocrText,
        string customPrompt,
        string? extraRequirement = null,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => OcrAiPrompts.BuildOcrRequest(model, ocrText, OcrAiTask.Explain, extraRequirement, customPrompt),
            "OcrCustom", cancellationToken);

    /// <summary>从剪贴板文本发起一次 AI 处理（总结 / 翻译 / 改写）。</summary>
    public async Task<AiChatResponse> CompleteClipboardAsync(
        string text,
        ClipboardAiTask task,
        string? extraRequirement,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => ClipboardAiPrompts.BuildRequest(model, text, task, extraRequirement),
            "Clipboard", cancellationToken);

    /// <summary>剪贴板文本 + 用户自定义快捷提示词。</summary>
    public async Task<AiChatResponse> CompleteClipboardCustomAsync(
        string text,
        string customPrompt,
        string? extraRequirement = null,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => ClipboardAiPrompts.BuildRequest(model, text, ClipboardAiTask.Summarize, extraRequirement, customPrompt),
            "ClipboardCustom", cancellationToken);

    /// <summary>第三阶段：问题 + 用户勾选的少量上下文（未勾选的传 null）。</summary>
    public async Task<AiChatResponse> CompleteContextAsync(
        string question,
        string? clipboardText,
        string? foregroundApp,
        string? foregroundTitle,
        string? recentOcrText,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => ContextAiPrompts.BuildRequest(
                model, question, clipboardText, foregroundApp, foregroundTitle, recentOcrText),
            "Context", cancellationToken);

    /// <summary>第四阶段：让 DeepSeek 仅把自然语言文件查询解析为 JSON 结构化筛选条件（不生成文件列表）。</summary>
    public async Task<AiChatResponse> CompleteFileQueryAsync(
        string query,
        DateTimeOffset nowLocal,
        IReadOnlyDictionary<string, string>? folderAliases,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => FileSearchQueryPrompts.BuildRequest(model, query, nowLocal, folderAliases),
            "FileQuery", cancellationToken);

    /// <summary>第六阶段：单文档 AI 助手（总结 / 关键要点 / 自由提问）。</summary>
    public async Task<AiChatResponse> CompleteDocumentAsync(
        string fileName,
        string documentText,
        DocumentAiTask task,
        string? question = null,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => DocumentAiPrompts.BuildRequest(model, fileName, documentText, task, question),
            "Document", cancellationToken);

    /// <summary>单文档 + 用户自定义快捷提示词。</summary>
    public async Task<AiChatResponse> CompleteDocumentCustomAsync(
        string fileName,
        string documentText,
        string customPrompt,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => DocumentAiPrompts.BuildCustomRequest(model, fileName, documentText, customPrompt),
            "DocumentCustom", cancellationToken);

    /// <summary>截图翻译：只把本机 OCR 分出来的文字块发送给当前文本模型，不上传图片。</summary>
    public async Task<AiChatResponse> CompleteScreenshotTranslationAsync(
        IReadOnlyList<ScreenshotTranslationInput> blocks,
        CancellationToken cancellationToken = default)
        => await CompletePreparedAsync(
            model => ScreenshotTranslationPrompts.BuildRequest(model, blocks),
            "ScreenshotTranslation", cancellationToken);

    private async Task<AiChatResponse> CompletePreparedAsync(
        Func<string, AiChatRequest> buildRequest,
        string operation,
        CancellationToken cancellationToken)
    {
        var settings = _getSettings();
        if (!settings.AiEnabled)
        {
            return AiChatResponse.Fail(AiErrorKind.NotConfigured, "AI 助手未启用。请到 设置 → AI 助手 开启。");
        }

        var key = _secrets.Load(DeepSeekSecretName);
        if (string.IsNullOrWhiteSpace(key))
        {
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "尚未配置 DeepSeek API Key。请到 设置 → AI 助手 填写并保存。");
        }

        var model = CurrentModel;
        try
        {
            using var client = new DeepSeekChatClient(
                new DeepSeekOptions(key, model, settings.AiApiBaseUrl), SharedHttpClient);
            var request = buildRequest(model);
            var response = await client.CompleteAsync(request, cancellationToken);
            if (!response.Success)
            {
                _logger.Warning("AI {Operation} request failed: {Kind} status={Status} model={Model}",
                    operation, response.ErrorKind, response.StatusCode, model);
            }
            return response;
        }
        catch (OperationCanceledException)
        {
            throw; // 用户取消由窗口处理
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "AI {Operation} request crashed before/after provider call", operation);
            return AiChatResponse.Fail(AiErrorKind.Unknown, "AI 请求失败：" + ex.Message);
        }
    }

    /// <summary>设置页的“测试连接”：用界面上尚未保存的值直接发一条最小请求。</summary>
    public async Task<AiChatResponse> TestDeepSeekAsync(
        string apiKey,
        string model,
        string baseUrl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return AiChatResponse.Fail(AiErrorKind.NotConfigured, "请先输入或保存 DeepSeek API Key。");
        }

        var useModel = string.IsNullOrWhiteSpace(model) ? DeepSeekChatClient.DefaultModel : model.Trim();
        try
        {
            using var client = new DeepSeekChatClient(
                new DeepSeekOptions(apiKey.Trim(), useModel, baseUrl, TimeSpan.FromSeconds(30)), SharedHttpClient);
            var request = new AiChatRequest(
                useModel,
                new[] { AiChatMessage.User("只回复：OK") },
                MaxTokens: 32,
                Temperature: 0);
            return await client.CompleteAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "AI connection test failed");
            return AiChatResponse.Fail(AiErrorKind.Unknown, "连接测试失败：" + ex.Message);
        }
    }
}
