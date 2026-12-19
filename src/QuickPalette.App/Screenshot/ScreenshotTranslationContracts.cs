namespace QuickPalette.App.Screenshot;

/// <summary>一段已翻译文字，坐标是翻译所用截图裁剪图的原始像素坐标（左上为 0,0）。</summary>
public sealed record ScreenshotTranslatedBlock(
    int Id,
    string SourceText,
    string TranslationText,
    double X,
    double Y,
    double Width,
    double Height);

/// <summary>截图翻译执行结果；失败时保留原文，ErrorMessage 给界面显示。</summary>
public sealed record ScreenshotTranslationOutcome(
    bool Success,
    string Message,
    IReadOnlyList<ScreenshotTranslatedBlock> Blocks)
{
    public static ScreenshotTranslationOutcome Fail(string message)
        => new(false, message, Array.Empty<ScreenshotTranslatedBlock>());
}

/// <summary>由 App 层提供的翻译管线：OCR（带框）→ 本地分块 → 文本 AI 翻译。UI 不直接访问 AI/密钥。</summary>
public delegate Task<ScreenshotTranslationOutcome> ScreenshotTranslationHandler(
    byte[] bgra,
    int width,
    int height,
    IProgress<string>? progress,
    CancellationToken cancellationToken);
