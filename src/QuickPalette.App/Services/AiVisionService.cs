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
/// DeepSeek 视觉（AI 看图）编排：复用文本 AI 的 API Key / 接口地址，
/// 使用 deepseek-flash（V4.1 Flash 原生多模态）。看图有独立开关 AiVisionEnabled；
/// 只有用户点击发送截图时才调用视觉接口。日志不记录 API Key、图片或模型回复正文。
/// </summary>
public sealed class AiVisionService
{
    public const string ProviderName = "DeepSeek 视觉";
    public const string VisionModel = DeepSeekVisionClient.DefaultModel;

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

    public AiVisionService(string dataDirectory, ILogger logger, Func<Settings> getSettings)
    {
        _secrets = new DpapiSecretStore(dataDirectory);
        _logger = logger;
        _getSettings = getSettings;
    }

    public bool HasSavedKey => !string.IsNullOrWhiteSpace(_secrets.Load(AiChatService.DeepSeekSecretName));

    public string CurrentModel => VisionModel;

    /// <summary>当前设置中的自定义快捷选项（与文字 AI 共用同一份列表）。</summary>
    public IReadOnlyList<AiCustomPrompt> CustomPrompts
        => AiCustomPromptSanitizer.Normalize(_getSettings().AiCustomPrompts);

    public async Task<AiChatResponse> CompleteVisionAsync(
        byte[] jpegBytes,
        VisionAiTask task,
        string? question = null,
        CancellationToken cancellationToken = default)
        => await CompleteVisionCoreAsync(
            jpegBytes,
            () => VisionAiPrompts.BuildRequest(VisionModel, jpegBytes, task, question),
            cancellationToken);

    /// <summary>用户自定义快捷提示词：图片仍是当前截图，自定义指令只影响任务内容。</summary>
    public async Task<AiChatResponse> CompleteVisionCustomAsync(
        byte[] jpegBytes,
        string customPrompt,
        CancellationToken cancellationToken = default)
        => await CompleteVisionCoreAsync(
            jpegBytes,
            () => VisionAiPrompts.BuildCustomRequest(VisionModel, jpegBytes, customPrompt),
            cancellationToken);

    private async Task<AiChatResponse> CompleteVisionCoreAsync(
        byte[] jpegBytes,
        Func<AiVisionRequest> buildRequest,
        CancellationToken cancellationToken)
    {
        var settings = _getSettings();
        if (!settings.AiEnabled)
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "AI 助手未启用。请到 设置 → AI 助手 开启。");
        if (!settings.AiVisionEnabled)
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "AI 看图未启用。请到 设置 → AI 助手 → AI 看图 开启。");

        var key = _secrets.Load(AiChatService.DeepSeekSecretName);
        if (string.IsNullOrWhiteSpace(key))
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "尚未配置 DeepSeek API Key。请到 设置 → AI 助手 填写并保存。");

        try
        {
            using var client = new DeepSeekVisionClient(
                new DeepSeekVisionOptions(key, VisionModel, settings.AiApiBaseUrl), SharedHttpClient);
            var request = buildRequest();
            var response = await client.CompleteAsync(request, cancellationToken);
            if (!response.Success)
            {
                _logger.Warning("AI Vision request failed: {Kind} status={Status} model={Model} message={Message}",
                    response.ErrorKind, response.StatusCode, VisionModel, response.ErrorMessage);
            }
            return response;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "AI Vision request crashed before/after provider call");
            return AiChatResponse.Fail(AiErrorKind.Unknown, "AI 请求失败：" + ex.Message);
        }
    }
}
