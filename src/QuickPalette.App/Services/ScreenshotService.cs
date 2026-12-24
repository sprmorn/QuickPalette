namespace QuickPalette.App.Services;

using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using QuickPalette.App.Screenshot;
using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using QuickPalette.Screenshot.Capture;
using QuickPalette.Screenshot.Model;
using QuickPalette.Screenshot.Output;
using Serilog;

/// <summary>
/// 截图模块编排：捕获 → 覆盖层（缓存复用）→ 复制 / 保存 / 钉图。
/// 独立于搜索核心：任何异常只影响截图流程，不拖垮主面板。
/// </summary>
public sealed class ScreenshotService : IDisposable
{
    private readonly ILogger _logger;
    private readonly List<OverlayWindow> _overlays = new();
    private readonly List<PinWindow> _pins = new();
    private Settings _settings;
    private bool _active;

    private LongCaptureSession? _longSession;
    private LongCaptureWindow? _longWindow;

    public ScreenshotService(ILogger logger, Settings settings)
    {
        _logger = logger;
        _settings = settings ?? new Settings();
    }

    /// <summary>App 层注入的 AI 截图翻译管线；为空时翻译按钮只提示未配置。</summary>
    public ScreenshotTranslationHandler? TranslationHandler { get; set; }

    /// <summary>设置保存后热更新</summary>
    public void UpdateSettings(Settings settings) => _settings = settings ?? _settings;

    /// <summary>开始截图（Alt+D / &gt;snap / 托盘入口）</summary>
    public void StartCapture()
    {
        try
        {
            if (_active)
            {
                return;
            }

            var monitors = ScreenCaptureService.GetMonitors();
            if (monitors.Count == 0)
            {
                _logger.Warning("No monitor found for capture");
                return;
            }

            var captures = ScreenCaptureService.CaptureAll();
            EnsureOverlays(monitors.Count);
            foreach (var overlay in _overlays)
            {
                overlay.TranslationHandler = TranslationHandler;
                overlay.CustomPromptsProvider = () => AiCustomPromptSanitizer.Normalize(_settings.AiCustomPrompts);
            }

            var config = BuildConfig();

            for (var i = 0; i < monitors.Count && i < captures.Count; i++)
            {
                _overlays[i].Prepare(captures[i].Bitmap, monitors[i], config);
                _overlays[i].Show();
            }

            // 焦点给光标所在屏的覆盖层
            var cursorMonitor = ScreenCaptureService.MonitorIndexFromPixelPoint(monitors, GetCursorPixel());
            _overlays[Math.Clamp(cursorMonitor, 0, _overlays.Count - 1)].Activate();

            foreach (var capture in captures)
            {
                capture.Dispose(); // Prepare 已复制为冻结位图
            }

            _active = true;
            _logger.Information("Screenshot capture started on {Count} monitor(s)", monitors.Count);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Start screenshot capture failed");
            try
            {
                System.Windows.MessageBox.Show(
                    string.Format(Services.UiText.T("app.screenshot.failed"), ex.Message),
                    Services.UiText.T("app.screenshot.failed.title"),
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch
            {
                // 提示失败也不影响退出
            }
        }
    }

    private void EnsureOverlays(int count)
    {
        while (_overlays.Count < count)
        {
            var overlay = new OverlayWindow(_logger);
            overlay.Copied += OnCopied;
            overlay.Saved += OnSaved;
            overlay.Pinned += OnPinned;
            overlay.LongCaptureRequested += rect => OnLongCaptureRequested(overlay, rect);
            overlay.RecordRequested += rect => OnRecordRequested(overlay, rect);
            overlay.OcrRequested += rect => OnOcrRequested(overlay, rect);
            overlay.QrRequested += rect => OnQrRequested(overlay, rect);
            overlay.AiRecognizeRequested += request => OnAiRecognizeRequested(overlay, request);
            overlay.TranslationHandler = TranslationHandler;
            overlay.CustomPromptsProvider = () => AiCustomPromptSanitizer.Normalize(_settings.AiCustomPrompts);
            overlay.Exited += HideAll;
            _overlays.Add(overlay);
        }
    }

    private OverlayWindow.OverlayConfig BuildConfig() => new(
        SmartSelectEnabled: _settings.ScreenshotSmartSelect,
        DefaultTool: ParseTool(_settings.ScreenshotDefaultTool),
        DefaultColor: RgbaColor.Default,
        DefaultWidth: 3,
        MosaicGranularity: Math.Clamp(_settings.ScreenshotMosaicGranularity, 2, 64),
        ColorFormat: ParseColorFormat(_settings.ScreenshotColorFormat));

    // ---------- 长截图 ----------

    /// <summary>进入长截图采集：隐藏覆盖层（露出真实内容供滚动），开实时预览控制窗</summary>
    private void OnLongCaptureRequested(OverlayWindow source, System.Drawing.Rectangle region)
    {
        try
        {
            if (_longSession != null)
            {
                return;
            }

            // 覆盖层进入"遮罩模式"：选区外压暗、选区内透明透出实时内容、点击穿透（滚轮直达网页）
            source.EnterLongCaptureMask();

            var session = new LongCaptureSession(_logger, region);

            // 控制窗放选区右侧（放不下则左侧），DIP 坐标
            var monitors = ScreenCaptureService.GetMonitors();
            var idx = ScreenCaptureService.MonitorIndexFromPixelPoint(
                monitors, new System.Drawing.Point(region.X + region.Width / 2, region.Y + region.Height / 2));
            var monitor = monitors[Math.Clamp(idx, 0, monitors.Count - 1)];
            var scale = monitor.ScaleX;
            var left = region.Right / scale + 16;
            if (left + 380 > monitor.PixelBounds.Right / scale)
            {
                left = region.Left / scale - 380 - 16;
            }

            var position = new Point(Math.Max(4, left), Math.Max(4, region.Top / scale));
            var window = new LongCaptureWindow(session, _logger, position);

            // 窗口创建成功后才置会话状态；任何异常都清掉，避免"第二次点击无效"（守卫被残留状态卡死）
            _longSession = session;
            _longWindow = window;

            session.Finished += img =>
            {
                window.Close();
                _longSession = null;
                _longWindow = null;
                source.ExitLongCaptureMask();
                source.Hide();
                OpenEditor(img);
            };
            session.Cancelled += () =>
            {
                window.Close();
                _longSession = null;
                _longWindow = null;
                // 取消：退出遮罩模式、恢复原覆盖层，继续刚才的选区操作
                source.ExitLongCaptureMask();
                source.Show();
                source.Activate();
                _active = true;
            };

            window.Show();
            session.Start();
            _logger.Information("Long capture started: region {Region}", region);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Start long capture failed");
            // 清残留状态：否则第二次点击被守卫静默挡住（"点图标没反应"）
            _longSession?.Dispose();
            _longSession = null;
            _longWindow = null;
        }
    }

    /// <summary>长截图完成 → 复用覆盖层进入图像编辑（标注/复制/保存/钉图）</summary>
    private void OpenEditor(BitmapSource image)
    {
        try
        {
            var monitors = ScreenCaptureService.GetMonitors();
            EnsureOverlays(1);
            _overlays[0].PrepareExternal(image, monitors[0], BuildConfig());
            _overlays[0].Show();
            _active = true;
            _logger.Information("Long-image editor opened: {W}x{H}px", image.PixelWidth, image.PixelHeight);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Open long-image editor failed");
        }
    }

    private void OnCopied(BitmapSource image)
    {
        _ = image;
        _logger.Information("Screenshot copied to clipboard");
        HideAll();
    }

    private void OnSaved(BitmapSource image)
    {
        SaveToFile(image);
        HideAll();
    }

    private void OnPinned(BitmapSource image, System.Drawing.Rectangle pixelOrigin)
    {
        CreatePin(image, pixelOrigin);
        HideAll();
    }

    /// <summary>请求录屏（携带选区屏幕像素矩形）；App 层接管录制编排</summary>
    public event Action<System.Drawing.Rectangle>? RecordingRequested;

    /// <summary>请求文字识别（携带选区屏幕像素矩形）；App 层接管</summary>
    public event Action<System.Drawing.Rectangle>? OcrRequested;

    /// <summary>请求识别二维码（携带选区屏幕像素矩形）；App 层接管</summary>
    public event Action<System.Drawing.Rectangle>? QrRequested;

    /// <summary>请求 AI 识图（选区原始像素 + 用户选中的内置任务/自定义提示词）；App 层接管并打开结果窗。</summary>
    public event Action<ScreenshotAiRecognizeRequest>? AiRecognizeRequested;

    /// <summary>供 App 在开始新的 AI 结果窗之前收起截图覆盖层。</summary>
    public void HideAllOverlays() => HideAll();

    private void OnAiRecognizeRequested(OverlayWindow source, ScreenshotAiRecognizeRequest request)
    {
        try
        {
            AiRecognizeRequested?.Invoke(request);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "AI recognize request failed");
        }
    }

    /// <summary>进入文字识别：隐藏覆盖层，选区交给识别编排</summary>
    private void OnOcrRequested(OverlayWindow source, System.Drawing.Rectangle region)
    {
        try
        {
            HideAll();
            _logger.Information("OCR requested: {Region}", region);
            OcrRequested?.Invoke(region);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "OCR failed");
        }
    }

    /// <summary>进入扫码：隐藏覆盖层，选区交给识别编排</summary>
    private void OnQrRequested(OverlayWindow source, System.Drawing.Rectangle region)
    {
        try
        {
            HideAll();
            _logger.Information("QR requested: {Region}", region);
            QrRequested?.Invoke(region);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "QR failed");
        }
    }

    /// <summary>进入录屏：隐藏覆盖层，选区交给录制编排</summary>
    private void OnRecordRequested(OverlayWindow source, System.Drawing.Rectangle region)
    {
        try
        {
            HideAll();
            _logger.Information("Recording requested: {Region}", region);
            RecordingRequested?.Invoke(region);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Start recording failed");
        }
    }

    private void HideAll()
    {
        foreach (var overlay in _overlays)
        {
            overlay.ClearFrameOnHide(); // 清残留合成帧，避免下次唤起闪现旧画面
            overlay.Hide();
        }

        _active = false;
    }

    private void SaveToFile(BitmapSource image)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(_settings.ScreenshotSaveDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "轻启截图")
                : _settings.ScreenshotSaveDir;
            Directory.CreateDirectory(dir);

            var stamp = DateTime.Now;
            var path = Path.Combine(dir, FileNameTemplate.Build(_settings.ScreenshotFileNameTemplate, stamp) + ".png");
            if (File.Exists(path))
            {
                path = Path.Combine(dir,
                    FileNameTemplate.Build(_settings.ScreenshotFileNameTemplate, stamp) + "_" + Guid.NewGuid().ToString("N")[..4] + ".png");
            }

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var fs = new FileStream(path, FileMode.CreateNew);
            encoder.Save(fs);

            _logger.Information("Screenshot saved: {Path}", path);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Screenshot save failed");
        }
    }

    private void CreatePin(BitmapSource image, System.Drawing.Rectangle pixelOrigin)
    {
        try
        {
            var pin = new PinWindow(image, _logger, pixelOrigin);
            pin.Closed += (_, _) => _pins.Remove(pin);
            _pins.Add(pin);
            pin.Show();
            _logger.Information("Pin created ({Width}x{Height}px) at ({X},{Y})",
                image.PixelWidth, image.PixelHeight, pixelOrigin.X, pixelOrigin.Y);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Create pin failed");
        }
    }

    private static AnnotationKind ParseTool(string? tool) => tool switch
    {
        "ellipse" => AnnotationKind.Ellipse,
        "arrow" => AnnotationKind.Arrow,
        "brush" => AnnotationKind.Brush,
        "highlight" => AnnotationKind.Highlight,
        "text" => AnnotationKind.Text,
        "mosaic" => AnnotationKind.Mosaic,
        _ => AnnotationKind.Rectangle
    };

    private static ColorFormatKind ParseColorFormat(string? format) => format switch
    {
        "rgb" => ColorFormatKind.Rgb,
        "hsl" => ColorFormatKind.Hsl,
        _ => ColorFormatKind.Hex
    };

    private static System.Drawing.Point GetCursorPixel()
    {
        return GetCursorPos(out var p) ? new System.Drawing.Point(p.X, p.Y) : new System.Drawing.Point(0, 0);
    }

    public void Dispose()
    {
        _longSession?.Dispose();
        _longSession = null;
        try
        {
            _longWindow?.Close();
        }
        catch
        {
            // 关闭失败不阻塞退出
        }

        _longWindow = null;

        foreach (var overlay in _overlays)
        {
            try
            {
                overlay.Close();
            }
            catch
            {
                // 关闭失败不阻塞退出
            }
        }

        _overlays.Clear();

        foreach (var pin in _pins.ToArray())
        {
            try
            {
                pin.Close();
            }
            catch
            {
                // 同上
            }
        }

        _pins.Clear();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);
}
