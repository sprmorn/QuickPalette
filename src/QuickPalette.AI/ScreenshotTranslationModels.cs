namespace QuickPalette.AI;

/// <summary>截图翻译的输入文字块（本机 OCR 分块后得到；不包含图片像素/路径）。</summary>
public sealed record ScreenshotTranslationInput(int Id, string Text);

/// <summary>模型返回的一条译文；Translation 为空表示该块无需翻译。</summary>
public sealed record ScreenshotTranslationItem(int Id, string Translation);

/// <summary>本地解析校验后的译文集合；MissingCount 表示模型漏掉的输入块数量（部分成功）。</summary>
public sealed record ScreenshotTranslationParseResult(
    bool Success,
    string Error,
    IReadOnlyList<ScreenshotTranslationItem> Items,
    int MissingCount);
