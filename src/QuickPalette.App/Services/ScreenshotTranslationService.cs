namespace QuickPalette.App.Services;

using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;
using QuickPalette.Screenshot.Model;
using Serilog;

/// <summary>
/// 截图翻译：对选区原始位图跑本地 OCR（不重截屏幕），几何分块后只把文字块交给当前文本 AI。
/// 不上传截图、不写文件；坐标保留为裁剪图像素，由 OverlayWindow 转回 DIP 绘制。
/// </summary>
public sealed class ScreenshotTranslationService
{
    private readonly ScreenshotOcrService _ocr;
    private readonly AiChatService _ai;
    private readonly ILogger _logger;

    public ScreenshotTranslationService(ScreenshotOcrService ocr, AiChatService ai, ILogger logger)
    {
        _ocr = ocr;
        _ai = ai;
        _logger = logger;
    }

    public async Task<ScreenshotTranslationOutcome> TranslateAsync(
        byte[] bgra, int width, int height, IProgress<string>? progress, CancellationToken ct)
    {
        if (bgra is null || bgra.Length == 0 || width <= 0 || height <= 0)
            return ScreenshotTranslationOutcome.Fail("截图为空，无法翻译。");

        try
        {
            progress?.Report("正在识别文字…");
            var ocr = await _ocr.RecognizeAsync(bgra, width, height, ct: ct);
            var scale = ScreenshotOcrService.GetUpscaleFactor(width, height);
            var lines = (ocr.Boxes ?? Array.Empty<QuickPalette.Ocr.OcrLineBox>())
                .Select(b => new ScreenshotTextLine(b.Text, b.X / scale, b.Y / scale, b.W / scale, b.H / scale))
                .ToList();
            var blocks = ScreenshotTextBlockBuilder.Build(lines);
            _logger.Debug("Screenshot translation geometry: boxes={Boxes} blocks={Blocks}", lines.Count, blocks.Count);
            if (blocks.Count == 0)
                return ScreenshotTranslationOutcome.Fail("未识别到需要翻译的外语文字。");

            if (blocks.Count > ScreenshotTranslationPrompts.MaxBlocks ||
                blocks.Sum(b => b.Text.Length) > ScreenshotTranslationPrompts.MaxSourceChars)
            {
                return ScreenshotTranslationOutcome.Fail(
                    $"选区文字过多（超过 {ScreenshotTranslationPrompts.MaxBlocks} 段或 {ScreenshotTranslationPrompts.MaxSourceChars} 字），请缩小选区后再翻译。");
            }

            progress?.Report($"正在翻译 {blocks.Count} 段文字…");
            var inputs = blocks.Select(b => new ScreenshotTranslationInput(b.Id, b.Text)).ToList();
            var response = await _ai.CompleteScreenshotTranslationAsync(inputs, ct);
            if (!response.Success)
                return ScreenshotTranslationOutcome.Fail(response.ErrorMessage);

            var parsed = ScreenshotTranslationPrompts.ParseResponse(response.Content, blocks.Select(b => b.Id).ToList());
            if (!parsed.Success) return ScreenshotTranslationOutcome.Fail(parsed.Error);

            var byId = parsed.Items.ToDictionary(i => i.Id, i => i.Translation);
            var translated = new List<ScreenshotTranslatedBlock>();
            foreach (var block in blocks)
            {
                if (!byId.TryGetValue(block.Id, out var text) || string.IsNullOrWhiteSpace(text)) continue;
                text = text.Trim();
                if (string.Equals(text, block.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                translated.Add(new ScreenshotTranslatedBlock(
                    block.Id, block.Text, text, block.X, block.Y, block.Width, block.Height));
            }

            if (translated.Count == 0)
            {
                return ScreenshotTranslationOutcome.Fail(parsed.MissingCount > 0
                    ? "AI 未返回可用译文，请重试。"
                    : "未识别到需要翻译的外语文字（原文可能已经是中文）。");
            }

            var message = parsed.MissingCount > 0
                ? $"已翻译 {translated.Count} 段，另有 {parsed.MissingCount} 段未返回译文。"
                : $"已翻译 {translated.Count} 段文字。";
            return new ScreenshotTranslationOutcome(true, message, translated);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Screenshot translation failed");
            return ScreenshotTranslationOutcome.Fail("翻译失败：" + ex.Message);
        }
    }
}
