namespace QuickPalette.App.Screenshot;

using QuickPalette.App.Services;

/// <summary>
/// 截图工具栏「AI 识图」请求：选区原始截图像素（BGRA）+ 用户选中的内置任务或自定义提示词。
/// 由 App 层负责准备图片（本机压缩 JPEG）并调用 DeepSeek 视觉；UI 不直接访问密钥。
/// </summary>
public sealed record ScreenshotAiRecognizeRequest(
    byte[] Bgra,
    int Width,
    int Height,
    AiVisionChoice Choice);
