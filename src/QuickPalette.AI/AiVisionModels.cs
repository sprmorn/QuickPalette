namespace QuickPalette.AI;

/// <summary>与供应商无关的图片理解请求（单图 + 一段文字提示）。</summary>
public sealed record AiVisionRequest(
    string Model,
    byte[] ImageBytes,
    string ImageMediaType,
    string Prompt,
    int MaxTokens = 2000,
    double Temperature = 0.3);

/// <summary>图片理解客户端接口；与文本用的 IAiChatClient 分开，避免强迫纯文本 Provider 实现视觉。</summary>
public interface IAiVisionClient
{
    Task<AiChatResponse> CompleteAsync(AiVisionRequest request, CancellationToken cancellationToken = default);
}
