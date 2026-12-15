namespace QuickPalette.App.Services;

using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.AI.Providers;
using QuickPalette.Domain.Models;
using QuickPalette.Infrastructure.Security;
using Serilog;

/// <summary>
/// App 层的 AI 编排（第一阶段只接 DeepSeek）：
/// 读取当前设置 → 从 DPAPI 密钥存储取 Key → 构造一次性 OCR 请求 → 调 DeepSeek 客户端。
/// 本类不缓存设置（通过 Func 读当前值），设置保存后下一次请求立即生效。
/// 不记录 OCR 正文或 API Key。
/// </summary>
public sealed class AiChatService
{
    public const string DeepSeekSecretName = "deepseek";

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

    /// <summary>从 OCR 结果发起一次 AI 处理；错误以 AiChatResponse 返回，不抛普通业务异常。</summary>
    public async Task<AiChatResponse> CompleteOcrAsync(
        string ocrText,
        OcrAiTask task,
        string? extraRequirement,
        CancellationToken cancellationToken = default)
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
            using var client = new DeepSeekChatClient(new DeepSeekOptions(key, model, settings.AiApiBaseUrl));
            var request = OcrAiPrompts.BuildOcrRequest(model, ocrText, task, extraRequirement);
            var response = await client.CompleteAsync(request, cancellationToken);
            if (!response.Success)
            {
                _logger.Warning("AI OCR request failed: {Kind} status={Status} model={Model}",
                    response.ErrorKind, response.StatusCode, model);
            }
            return response;
        }
        catch (OperationCanceledException)
        {
            throw; // 用户取消由窗口处理
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "AI OCR request crashed before/after provider call");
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
                new DeepSeekOptions(apiKey.Trim(), useModel, baseUrl, TimeSpan.FromSeconds(30)));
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
