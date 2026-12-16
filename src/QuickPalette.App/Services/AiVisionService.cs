namespace QuickPalette.App.Services;

using System.Net.Http;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.AI.Providers;
using QuickPalette.Domain.Models;
using QuickPalette.Infrastructure.Security;
using Serilog;

/// <summary>
/// 智谱视觉（AI 看图）编排：独立密钥名 zhipu，独立开关 AiVisionEnabled；
/// 与 DeepSeek 文本助手分开，只有用户点击发送截图时才调用视觉接口。
/// 日志不记录 API Key、图片或模型回复正文。
/// </summary>
public sealed class AiVisionService
{
    public const string ZhipuSecretName = "zhipu";
    public const string ProviderName = "智谱视觉";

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

    public bool HasSavedKey => !string.IsNullOrWhiteSpace(_secrets.Load(ZhipuSecretName));

    public string CurrentModel
    {
        get
        {
            var model = _getSettings().AiVisionModel;
            return string.IsNullOrWhiteSpace(model) ? ZhipuVisionClient.DefaultModel : model.Trim();
        }
    }

    public async Task<AiChatResponse> CompleteVisionAsync(
        byte[] jpegBytes,
        VisionAiTask task,
        string? question = null,
        CancellationToken cancellationToken = default)
    {
        var settings = _getSettings();
        if (!settings.AiEnabled)
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "AI 助手未启用。请到 设置 → AI 助手 开启。");
        if (!settings.AiVisionEnabled)
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "AI 看图未启用。请到 设置 → AI 助手 → 智谱视觉 开启。");

        var key = _secrets.Load(ZhipuSecretName);
        if (string.IsNullOrWhiteSpace(key))
            return AiChatResponse.Fail(AiErrorKind.NotConfigured,
                "尚未配置智谱 API Key。请到 设置 → AI 助手 → 智谱视觉 填写并保存。");

        var model = CurrentModel;
        try
        {
            using var client = new ZhipuVisionClient(new ZhipuVisionOptions(key, model), SharedHttpClient);
            var request = VisionAiPrompts.BuildRequest(model, jpegBytes, task, question);
            var response = await client.CompleteAsync(request, cancellationToken);
            if (!response.Success)
            {
                _logger.Warning("AI Vision request failed: {Kind} status={Status} model={Model} message={Message}",
                    response.ErrorKind, response.StatusCode, model, response.ErrorMessage);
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
