namespace QuickPalette.App.Screenshot;

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using QuickPalette.App.Services;
using QuickPalette.Domain.Models;
using QuickPalette.Screenshot.Capture;
using QuickPalette.Screenshot.Detect;
using QuickPalette.Screenshot.Model;
using Serilog;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingImaging = System.Drawing.Imaging;
using Path = System.Windows.Shapes.Path;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

/// <summary>
/// 截图覆盖层（单显示器）：选区 → 标注 → 复制/保存/钉图。
/// 交互对标 Snipaste：拖拽框选 / 智能框选（窗口级）/ Tab 暂无 / Esc 退出 / 右键退出；
/// 标注工具（V/R/O/A/P/H/T/M/E）、Ctrl+Z/Y 撤销重做、Ctrl+C 复制、Ctrl+S 保存、Ctrl+D 钉图。
/// 窗口只隐藏不销毁（由 ScreenshotService 缓存复用）。
/// </summary>
public partial class OverlayWindow : Window
{
    /// <summary>覆盖层行为配置（来自 settings.json）</summary>
    public sealed record OverlayConfig(
        bool SmartSelectEnabled,
        AnnotationKind DefaultTool,
        RgbaColor DefaultColor,
        double DefaultWidth,
        int MosaicGranularity,
        ColorFormatKind ColorFormat);

    private readonly ILogger _logger;
    private readonly CommandStack _stack = new();

    private MonitorInfo _monitor;
    private BitmapSource _baseImage;
    private double _scale = 1.0;
    private OverlayConfig _config;

    /// <summary>图像在窗口中的显示矩形与像素比例（普通模式=全窗×自身缩放；外部图像编辑=适配矩形）</summary>
    private Rect _imageDisplayRect;
    private double _imageScale = 1.0;

    private AnnotationDocument _doc;

    // AI 截图翻译状态：译文块坐标为窗口 DIP；_translationShowOriginal=true 时隐藏覆盖层显示原文。
    private IReadOnlyList<ScreenshotTranslatedBlock> _translationBlocks = Array.Empty<ScreenshotTranslatedBlock>();
    private bool _translationShowOriginal;
    private bool _translating;
    private CancellationTokenSource? _translationCts;
    private int _translationGeneration;
    private string _translationMessage = string.Empty;
    private ContextMenu? _aiRecognizeMenu;

    /// <summary>App 层注入的翻译管线（OCR + 文本 AI）；为空时只显示提示，不调用模型。</summary>
    public ScreenshotTranslationHandler? TranslationHandler { get; set; }

    // 选区状态
    private bool _hasSelection;
    private Rect _selection;
    private Point _dragStart;
    private bool _dragging;

    // 智能框选候选：按下时暂存，抬起未拖拽才算"单击选中"（拖拽始终是手动框选）
    private bool _smartCandidatePending;
    private Rect _pendingSmartRect;

    // 选择态交互（拖动/缩放选区）
    private enum SelectDragMode
    {
        None,
        Move,
        Resize
    }

    private SelectDragMode _selectMode;
    private int _resizeHandle = -1;
    private Rect _selectStart;

    /// <summary>选区调整手柄：0=左上 1=上 2=右上 3=右 4=右下 5=下 6=左下 7=左</summary>
    private readonly System.Windows.Shapes.Rectangle[] _handles = new System.Windows.Shapes.Rectangle[8];

    // 当前工具
    private string _tool = "Rectangle";
    private RgbaColor _color;
    private double _width = 3;
    private double _fontSize = 24;
    private bool _erasing;
    private AnnotationObject? _drawing;

    /// <summary>绘制起点（按下瞬间固定；不能用当前 Frame 左上角——反向拖拽时会跟着鼠标漂移）</summary>
    private Point _drawingStart;

    // 取色器当前采样色
    private RgbaColor _pickerColor = RgbaColor.White;

    // 长截图遮罩模式：选区外压暗、选区内透明透出实时内容、窗口点击穿透
    private bool _longCaptureMask;

    /// <summary>结果回调（由 ScreenshotService 处理剪贴板/文件/钉图）；钉图附带选区屏幕像素位置（钉回原位）</summary>
    public event Action<BitmapSource>? Copied;
    public event Action<BitmapSource>? Saved;
    public event Action<BitmapSource, System.Drawing.Rectangle>? Pinned;

    /// <summary>请求长截图（携带选区屏幕像素矩形）；主覆盖层由服务隐藏，进入滚动采集</summary>
    public event Action<System.Drawing.Rectangle>? LongCaptureRequested;

    /// <summary>请求录屏（携带选区屏幕像素矩形）；主覆盖层由服务隐藏，进入录制</summary>
    public event Action<System.Drawing.Rectangle>? RecordRequested;

    /// <summary>请求文字识别（携带选区屏幕像素矩形）</summary>
    public event Action<System.Drawing.Rectangle>? OcrRequested;

    /// <summary>请求识别二维码（携带选区屏幕像素矩形）</summary>
    public event Action<System.Drawing.Rectangle>? QrRequested;

    /// <summary>请求 AI 识图（选区原始像素 + 用户选中的内置任务/自定义提示词）；App 层负责压缩并调用 DeepSeek 视觉。</summary>
    public event Action<ScreenshotAiRecognizeRequest>? AiRecognizeRequested;

    /// <summary>当前设置里的自定义 AI 快捷选项（由 ScreenshotService 注入，随设置热更新）。</summary>
    public Func<IReadOnlyList<AiCustomPrompt>>? CustomPromptsProvider { get; set; }

    public event Action? Exited;

    public OverlayWindow(ILogger logger)
    {
        InitializeComponent();

        _logger = logger;
        _monitor = new MonitorInfo(0, new System.Drawing.Rectangle(0, 0, 1920, 1080), 1, 1);
        _config = new OverlayConfig(true, AnnotationKind.Rectangle, RgbaColor.Default, 3, 12, ColorFormatKind.Hex);
        _baseImage = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        _baseImage.Freeze();
        _doc = new AnnotationDocument(1, 1);

        SourceInitialized += (_, _) => PositionPixelPerfect();
        Loaded += (_, _) => Keyboard.Focus(this);
        ContentRendered += (_, _) => GrabForegroundAndFocus();

        // 覆盖层缓存复用：每次重新可见都要重新激活 + 拿键盘焦点
        //（Loaded 只触发一次；且仅 Keyboard.Focus 不够——窗口不在前台时键盘输入到不了，
        //  表现为"未框选时 Esc/快捷键没反应，点了鼠标之后才正常"）
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is true)
            {
                Dispatcher.BeginInvoke(GrabForegroundAndFocus, DispatcherPriority.Input);
            }
        };

        CreateHandles();
        WireToolbar();
    }

    /// <summary>抢前台 + 键盘焦点（唤起/复用唤起都要做，否则键盘输入到不了覆盖层）</summary>
    private void GrabForegroundAndFocus()
    {
        try
        {
            Activate();
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                // Windows 前台锁：直接 SetForegroundWindow 常被拒绝（键盘输入仍去旧窗口）。
                // 用 AttachThreadInput 附着前台线程后夺取，而不是 Alt 解锁技巧——
                // 注入 Alt 会激活菜单模式、吞掉紧接着的第一个按键（Esc/快捷键"按第二次才有反应"）
                var foreground = GetForegroundWindow();
                var foregroundThread = GetWindowThreadProcessId(foreground, IntPtr.Zero);
                var currentThread = GetCurrentThreadId();
                var attached = foregroundThread != 0 && AttachThreadInput(currentThread, foregroundThread, true);
                try
                {
                    SetForegroundWindow(hwnd);
                    BringWindowToTop(hwnd);
                }
                finally
                {
                    if (attached)
                    {
                        AttachThreadInput(currentThread, foregroundThread, false);
                    }
                }

                _logger.Information("Overlay grab-foreground: hwnd={Hwnd} attached={Attached}", hwnd, attached);
            }
        }
        catch (Exception ex)
        {
            // 激活失败不阻塞（仍可通过鼠标点击激活）
            _logger.Warning(ex, "Overlay grab-foreground failed");
        }

        Keyboard.Focus(this);
    }

    /// <summary>创建 8 个选区调整手柄（四角 + 四边中点），叠在定位层最上方</summary>
    private void CreateHandles()
    {
        for (var i = 0; i < _handles.Length; i++)
        {
            var handle = new System.Windows.Shapes.Rectangle
            {
                Width = 8,
                Height = 8,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = Brushes.White,
                Stroke = new SolidColorBrush(Color.FromRgb(76, 141, 255)),
                StrokeThickness = 1.5,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _handles[i] = handle;
            LayoutCanvas.Children.Add(handle);
        }
    }

    /// <summary>装填本次捕获并复用窗口（覆盖层缓存：只隐藏不销毁）</summary>
    public void Prepare(DrawingBitmap captured, MonitorInfo monitor, OverlayConfig config)
    {
        _monitor = monitor;
        _scale = monitor.ScaleX;
        _config = config;
        _color = config.DefaultColor;
        _width = config.DefaultWidth;
        _tool = config.DefaultTool switch
        {
            AnnotationKind.Rectangle => "Rectangle",
            AnnotationKind.Ellipse => "Ellipse",
            AnnotationKind.Arrow => "Arrow",
            AnnotationKind.Brush => "Brush",
            AnnotationKind.Highlight => "Highlight",
            AnnotationKind.Text => "Text",
            AnnotationKind.Mosaic => "Mosaic",
            _ => "Rectangle"
        };

        _baseImage = ToFrozenBitmapSource(captured);
        BaseImage.Source = _baseImage;
        BaseImage.Stretch = Stretch.Fill;

        // 覆盖整块显示器（DIP = 像素/scale；SourceInitialized 后用像素坐标再精确置位）
        Width = monitor.PixelBounds.Width / _scale;
        Height = monitor.PixelBounds.Height / _scale;
        Left = monitor.PixelBounds.Left / _scale;
        Top = monitor.PixelBounds.Top / _scale;
        FullRect.Rect = new Rect(0, 0, Width, Height);
        _imageDisplayRect = new Rect(0, 0, Width, Height);
        _imageScale = _scale;
        _doc = new AnnotationDocument((float)Width, (float)Height);

        ResetForReuse();
        Toolbar.SetTool(_tool);

        // 窗口句柄就绪后置位像素级覆盖；未就绪则等 SourceInitialized
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
        {
            PositionPixelPerfect();
        }

        // 显示前预渲染：复用的覆盖层隐藏期间 DWM 保留上一帧合成画面，
        // 直接 Show 会先闪现上一次截图（再过一帧才是新内容）
        Opacity = 1;
        PrimeFrame();
    }

    /// <summary>显示前把新内容推进渲染管线（尽量让隐藏期的合成帧就是新画面）</summary>
    private void PrimeFrame()
    {
        try
        {
            UpdateLayout();
            var probe = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
            probe.Render(this); // 触发完整布局 + 渲染遍历
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        }
        catch
        {
            // 预渲染失败不影响功能（最多闪一次旧画面）
        }
    }

    /// <summary>
    /// 隐藏前清帧：把透明帧推入渲染管线后再隐藏，
    /// 使残留的合成帧为空白——下次 Show 不会闪现上一次截图。
    /// </summary>
    public void ClearFrameOnHide()
    {
        try
        {
            Opacity = 0;
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>
    /// 外部图像编辑模式（长截图结果等）：整图适配显示、标注导出回原始分辨率。
    /// 选区默认铺满图像；移动/缩放选区即裁剪。
    /// </summary>
    public void PrepareExternal(BitmapSource image, MonitorInfo monitor, OverlayConfig config)
    {
        _monitor = monitor;
        _scale = monitor.ScaleX;
        _config = config with { SmartSelectEnabled = false }; // 编辑图像，不做屏幕智能框选
        _color = config.DefaultColor;
        _width = config.DefaultWidth;
        _fontSize = 24;
        _tool = "Select";

        _baseImage = image;
        BaseImage.Source = image;
        BaseImage.Stretch = Stretch.Uniform;

        Width = monitor.PixelBounds.Width / _scale;
        Height = monitor.PixelBounds.Height / _scale;
        Left = monitor.PixelBounds.Left / _scale;
        Top = monitor.PixelBounds.Top / _scale;
        FullRect.Rect = new Rect(0, 0, Width, Height);

        // 图像等比适配窗口：显示矩形 + 像素比例（导出时按此还原原始分辨率）
        var k = Math.Min(Width / image.PixelWidth, Height / image.PixelHeight);
        var dw = image.PixelWidth * k;
        var dh = image.PixelHeight * k;
        _imageDisplayRect = new Rect((Width - dw) / 2, (Height - dh) / 2, dw, dh);
        _imageScale = image.PixelWidth / dw;

        _doc = new AnnotationDocument((float)Width, (float)Height);
        ResetForReuse();
        Toolbar.SetTool(_tool);
        SetTool(_tool);

        // 选区默认铺满图像
        ShowSelectionRect(_imageDisplayRect);
        CommitSelection();

        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
        {
            PositionPixelPerfect();
        }

        Opacity = 1;
        PrimeFrame();
    }

    /// <summary>像素级精确置位（绕过 WPF 跨 DPI 坐标系的模糊地带）</summary>
    private void PositionPixelPerfect()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var b = _monitor.PixelBounds;
            SetWindowPos(hwnd, HwndTopmost, b.Left, b.Top, b.Width, b.Height, SwpShowWindow);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Overlay SetWindowPos failed, fallback to WPF placement");
        }
    }

    private void WireToolbar()
    {
        Toolbar.ToolSelected += tag => SetTool(tag);
        Toolbar.UndoRequested += Undo;
        Toolbar.RedoRequested += Redo;
        Toolbar.CopyRequested += () => Finish(emit: Copy);
        Toolbar.SaveRequested += () => Finish(emit: SaveAndCopy);
        Toolbar.PinRequested += () => Finish(emit: Pin);
        Toolbar.LongCaptureRequested += () =>
        {
            if (_hasSelection)
            {
                LongCaptureRequested?.Invoke(GetSelectionPixelBounds());
            }
        };
        Toolbar.RecordRequested += () =>
        {
            if (_hasSelection)
            {
                RecordRequested?.Invoke(GetSelectionPixelBounds());
            }
        };
        Toolbar.OcrRequested += () =>
        {
            if (_hasSelection)
            {
                OcrRequested?.Invoke(GetSelectionPixelBounds());
            }
        };
        Toolbar.TranslateRequested += () => _ = RequestTranslationAsync();
        Toolbar.CancelTranslationRequested += CancelTranslation;
        Toolbar.ToggleTranslationRequested += ToggleTranslation;
        Toolbar.CopyTranslationRequested += CopyAllTranslation;
        Toolbar.CopySourceTextRequested += CopyAllSourceText;
        Toolbar.ClearTranslationRequested += ClearTranslation;
        Toolbar.AiRecognizeRequested += ShowAiRecognizeMenu;
        Toolbar.QrRequested += () =>
        {
            if (_hasSelection)
            {
                QrRequested?.Invoke(GetSelectionPixelBounds());
            }
        };
        Toolbar.ExitRequested += Exit;
        Toolbar.ColorSelected += c =>
        {
            _color = c;
        };
        Toolbar.WidthSelected += w => _width = w;
        Toolbar.FontSizeSelected += f => _fontSize = f;
    }

    private void SetTool(string tag)
    {
        _tool = tag;
        Toolbar.SetTool(tag);
        Cursor = Cursors.Cross;
        UpdateHandles();
    }

    #region 撤销 / 重做 / 结果输出

    private void Undo()
    {
        _stack.Undo(_doc);
        SyncCanvas();
        RefreshHistoryState();
    }

    private void Redo()
    {
        _stack.Redo(_doc);
        SyncCanvas();
        RefreshHistoryState();
    }

    private void RefreshHistoryState() => Toolbar.SetHistoryState(_stack.CanUndo, _stack.CanRedo);

    /// <summary>合成"底图 + 标注"的最终图像（像素级，按显示器缩放）</summary>
    private BitmapSource RenderComposite()
    {
        var dipWidth = Math.Max(1, _selection.Width);
        var dipHeight = Math.Max(1, _selection.Height);
        var pixelWidth = Math.Max(1, (int)Math.Round(dipWidth * _imageScale));
        var pixelHeight = Math.Max(1, (int)Math.Round(dipHeight * _imageScale));

        var grid = new Grid { Width = dipWidth, Height = dipHeight };

        var crop = CropBase(_selection);
        if (crop != null)
        {
            grid.Children.Add(new Image
            {
                Source = crop,
                Width = dipWidth,
                Height = dipHeight,
                Stretch = Stretch.Fill
            });
        }

        var canvas = new Canvas { Width = dipWidth, Height = dipHeight, ClipToBounds = true };
        if (_translationBlocks.Count > 0 && !_translationShowOriginal)
        {
            foreach (var block in _translationBlocks)
            {
                var element = BuildTranslationElement(block, interactive: false);
                if (element == null) continue;
                ShiftForExport(element);
                canvas.Children.Add(element);
            }
        }
        foreach (var annotation in _doc.Annotations)
        {
            var element = BuildElement(annotation);
            if (element != null)
            {
                ShiftForExport(element); // 窗口坐标 → 选区局部坐标
                canvas.Children.Add(element);
            }
        }

        grid.Children.Add(canvas);
        grid.Measure(new Size(dipWidth, dipHeight));
        grid.Arrange(new Rect(0, 0, dipWidth, dipHeight));
        grid.UpdateLayout();

        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * _imageScale, 96 * _imageScale, PixelFormats.Pbgra32);
        rtb.Render(grid);
        rtb.Freeze();
        return rtb;
    }

    private void Copy(BitmapSource image)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));

            // CF_DIB + PNG 流双格式：QQ/微信 等 IM 读 CF_DIB（byte[] 形式的 PNG 它们读不了，
            // 会提示"图片不支持"）；PNG 流保留透明通道与原图质量
            var data = new System.Windows.DataObject();
            data.SetImage(image);
            var stream = new MemoryStream();
            encoder.Save(stream);
            stream.Position = 0;
            data.SetData("PNG", stream);
            Clipboard.SetDataObject(data, true);
            Copied?.Invoke(image);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Screenshot copy failed");
        }
    }

    private void Save(BitmapSource image)
    {
        try
        {
            Saved?.Invoke(image);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Screenshot save failed");
        }
    }

    /// <summary>保存并复制（Ctrl+S / 保存按钮）：写文件的同时进剪贴板</summary>
    private void SaveAndCopy(BitmapSource image)
    {
        Save(image);
        Copy(image);
    }

    private void Pin(BitmapSource image)
    {
        try
        {
            Pinned?.Invoke(image, GetSelectionPixelBounds());
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Screenshot pin failed");
        }
    }

    /// <summary>选区的屏幕像素矩形（钉图定位用：钉回截图原位置）</summary>
    private System.Drawing.Rectangle GetSelectionPixelBounds()
    {
        var b = _monitor.PixelBounds;
        return new System.Drawing.Rectangle(
            b.X + (int)Math.Round(_selection.X * _scale),
            b.Y + (int)Math.Round(_selection.Y * _scale),
            Math.Max(1, (int)Math.Round(_selection.Width * _scale)),
            Math.Max(1, (int)Math.Round(_selection.Height * _scale)));
    }

    /// <summary>输出类动作：有选区先合成，无选区按全屏</summary>
    private void Finish(Action<BitmapSource> emit)
    {
        if (!_hasSelection)
        {
            SelectAll();
        }

        if (!_hasSelection)
        {
            return;
        }

        emit(RenderComposite());
        Exit();
    }

    #endregion

    #region AI 截图翻译

    private byte[]? CaptureTranslationPixels(out int width, out int height, out double originX, out double originY)
    {
        width = height = 0;
        originX = _selection.X;
        originY = _selection.Y;
        var crop = CropBase(_selection);
        if (crop == null) return null;

        BitmapSource source = crop;
        if (crop.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(crop, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            source = converted;
        }

        width = source.PixelWidth;
        height = source.PixelHeight;
        var px = Math.Max(0, (int)Math.Round((_selection.X - _imageDisplayRect.X) * _imageScale));
        var py = Math.Max(0, (int)Math.Round((_selection.Y - _imageDisplayRect.Y) * _imageScale));
        originX = _imageDisplayRect.X + px / _imageScale;
        originY = _imageDisplayRect.Y + py / _imageScale;
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        source.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private async Task RequestTranslationAsync()
    {
        if (!_hasSelection || _translating) return;
        if (TranslationHandler == null)
        {
            Toolbar.SetTranslationMessage("AI 翻译服务尚未初始化，请重启轻启后再试。");
            PositionToolbarSafely();
            return;
        }

        if (TextInput.Visibility == Visibility.Visible) CommitText();

        byte[]? pixels = CaptureTranslationPixels(out var width, out var height, out var originX, out var originY);
        if (pixels == null)
        {
            Toolbar.SetTranslationMessage("当前选区截图为空，无法翻译。");
            PositionToolbarSafely();
            return;
        }

        var generation = ++_translationGeneration;
        var cts = new CancellationTokenSource();
        _translationCts = cts;
        _translating = true;
        _translationBlocks = Array.Empty<ScreenshotTranslatedBlock>();
        _translationShowOriginal = false;
        _translationMessage = string.Empty;
        SyncTranslationCanvas();
        Toolbar.SetTranslationBusy("正在识别文字…");
        PositionToolbarSafely();

        var progress = new Progress<string>(message =>
        {
            if (generation == _translationGeneration && _translating)
            {
                Toolbar.SetTranslationBusy(message);
                PositionToolbarSafely();
            }
        });

        try
        {
            var outcome = await TranslationHandler(pixels, width, height, progress, cts.Token);
            if (generation != _translationGeneration) return;
            if (!outcome.Success)
            {
                _translating = false;
                _translationMessage = outcome.Message;
                SyncTranslationCanvas();
                Toolbar.SetTranslationMessage(outcome.Message);
                PositionToolbarSafely();
                return;
            }

            var dipBlocks = outcome.Blocks
                .Select(b => b with
                {
                    X = originX + b.X / _imageScale,
                    Y = originY + b.Y / _imageScale,
                    Width = b.Width / _imageScale,
                    Height = b.Height / _imageScale
                })
                .Where(b => b.Width > 0 && b.Height > 0 && !string.IsNullOrWhiteSpace(b.TranslationText))
                .ToList();
            _translationBlocks = dipBlocks;
            _translationShowOriginal = false;
            _translationMessage = outcome.Message;
            _translating = false;
            SyncTranslationCanvas();
            Toolbar.SetTranslationResult(outcome.Message, dipBlocks.Count, false);
            SetTool("Select");
            PositionToolbarSafely();
        }
        catch (OperationCanceledException)
        {
            if (generation == _translationGeneration)
            {
                _translating = false;
                Toolbar.SetTranslationMessage("已取消翻译。");
                PositionToolbarSafely();
            }
        }
        catch (Exception ex)
        {
            if (generation == _translationGeneration)
            {
                _translating = false;
                _logger.Warning(ex, "Screenshot translation UI failed");
                Toolbar.SetTranslationMessage("翻译失败：" + ex.Message);
                PositionToolbarSafely();
            }
        }
        finally
        {
            if (ReferenceEquals(_translationCts, cts))
            {
                _translationCts = null;
                _translating = false;
            }
            cts.Dispose();
        }
    }

    private void CancelTranslation()
    {
        if (!_translating) return;
        _translationCts?.Cancel();
    }

    private void ToggleTranslation()
    {
        if (_translationBlocks.Count == 0) return;
        _translationShowOriginal = !_translationShowOriginal;
        SyncTranslationCanvas();
        Toolbar.SetTranslationResult(_translationMessage, _translationBlocks.Count, _translationShowOriginal);
        PositionToolbarSafely();
    }

    private void ClearTranslation()
    {
        _translationGeneration++;
        _translationCts?.Cancel();
        _translating = false;
        _translationBlocks = Array.Empty<ScreenshotTranslatedBlock>();
        _translationShowOriginal = false;
        _translationMessage = string.Empty;
        SyncTranslationCanvas();
        Toolbar.HideTranslationPanel();
        PositionToolbarSafely();
    }

    private void ResetTranslationState()
    {
        _translationGeneration++;
        _translationCts?.Cancel();
        _translating = false;
        _translationBlocks = Array.Empty<ScreenshotTranslatedBlock>();
        _translationShowOriginal = false;
        _translationMessage = string.Empty;
        TranslationCanvas.Children.Clear();
        TranslationCanvas.Visibility = Visibility.Collapsed;
        Toolbar.HideTranslationPanel();
    }

    private void CopyAllTranslation() => CopyTranslationText(
        string.Join("\n\n", _translationBlocks.Select(b => b.TranslationText)), "已复制全部译文");

    private void CopyAllSourceText() => CopyTranslationText(
        string.Join("\n\n", _translationBlocks.Select(b => b.SourceText)), "已复制原文");

    private void CopyTranslationText(string text, string message)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            Toolbar.SetTranslationResult(message, _translationBlocks.Count, _translationShowOriginal);
            PositionToolbarSafely();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Copy translated text failed");
        }
    }

    private void TranslationBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool != "Select" || sender is not FrameworkElement { Tag: ScreenshotTranslatedBlock block }) return;
        CopyTranslationText(block.TranslationText, "已复制本段译文");
        e.Handled = true;
    }

    private void SyncTranslationCanvas()
    {
        TranslationCanvas.Children.Clear();
        if (_translationBlocks.Count == 0 || _translationShowOriginal)
        {
            TranslationCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        if (_hasSelection)
        {
            TranslationCanvas.Width = Width;
            TranslationCanvas.Height = Height;
            TranslationCanvas.Clip = new RectangleGeometry(_selection);
        }
        foreach (var block in _translationBlocks)
        {
            var element = BuildTranslationElement(block, interactive: true);
            if (element != null) TranslationCanvas.Children.Add(element);
        }
        TranslationCanvas.Visibility = Visibility.Visible;
    }

    private UIElement? BuildTranslationElement(ScreenshotTranslatedBlock block, bool interactive)
    {
        var translation = (block.TranslationText ?? string.Empty).Trim();
        if (translation.Length == 0) return null;

        var width = Math.Max(12, block.Width + 4);
        var height = Math.Max(10, block.Height + 2);
        const double padX = 3;
        const double padY = 1;
        var text = new TextBlock
        {
            Text = translation,
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Left,
            Width = Math.Max(4, width - padX * 2),
            IsHitTestVisible = false
        };

        var fontSize = Math.Clamp(height * 0.58, 9, 40);
        while (fontSize > 8)
        {
            text.FontSize = fontSize;
            text.Measure(new Size(text.Width, double.PositiveInfinity));
            if (text.DesiredSize.Height + padY * 2 <= Math.Max(height, fontSize * 1.35)) break;
            fontSize -= 0.5;
        }
        text.FontSize = fontSize;

        var border = new Border
        {
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xFF, 0x1F, 0x29, 0x37)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(padX, padY, padX, padY),
            Child = text,
            Width = width,
            MinHeight = height,
            SnapsToDevicePixels = true
        };
        if (interactive)
        {
            border.Tag = block;
            border.ToolTip = "点击复制本段译文\n\n原文：" + block.SourceText;
            border.MouseLeftButtonDown += TranslationBlock_MouseLeftButtonDown;
        }
        Canvas.SetLeft(border, Math.Max(0, block.X - 2));
        Canvas.SetTop(border, Math.Max(0, block.Y - 1));
        return border;
    }

    private void PositionToolbarSafely()
    {
        if (_hasSelection && !_longCaptureMask) PositionToolbar();
    }

    internal Task TriggerTranslationForTestAsync() => RequestTranslationAsync();
    internal int TranslationBlockCount => _translationBlocks.Count;
    internal BitmapSource RenderCompositeForTest() => RenderComposite();
    internal void ShowAiRecognizeMenuForTest() => ShowAiRecognizeMenu();
    internal void CloseAiRecognizeMenuForTest()
    {
        if (_aiRecognizeMenu is not null) _aiRecognizeMenu.IsOpen = false;
    }
    internal void TriggerAiRecognizeForTest(AiVisionChoice choice) => RequestAiRecognize(choice);

    #endregion

    #region AI 识图（DeepSeek 视觉）

    /// <summary>
    /// 点击工具栏「AI 识图」：贴着按钮弹出选项菜单（内置任务 + 设置里的自定义选项）。
    /// 选中某个具体任务/自定义选项后直接交给 App 发送；「自由提问」打开确认窗输入问题后再发送。
    /// </summary>
    private void ShowAiRecognizeMenu()
    {
        if (!_hasSelection) return;

        var menu = new ContextMenu
        {
            PlacementTarget = Toolbar.AiRecognizeAnchor,
            Placement = PlacementMode.Top
        };
        _aiRecognizeMenu = menu;
        foreach (var choice in AiVisionChoice.BuiltIns)
        {
            var captured = choice;
            var item = new MenuItem
            {
                Header = choice.IsAsk ? choice.Label + "…" : choice.Label,
                ToolTip = choice.IsAsk ? "打开窗口输入问题后再发送" : null
            };
            item.Click += (_, _) => RequestAiRecognize(captured);
            menu.Items.Add(item);
        }

        var customs = CustomPromptsProvider?.Invoke() ?? Array.Empty<AiCustomPrompt>();
        menu.Items.Add(new Separator());
        if (customs.Count > 0)
        {
            menu.Items.Add(new MenuItem { Header = "自定义选项", IsEnabled = false });
            foreach (var custom in customs)
            {
                var captured = AiVisionChoice.FromCustom(custom);
                var item = new MenuItem { Header = custom.Name, ToolTip = custom.Prompt };
                item.Click += (_, _) => RequestAiRecognize(captured);
                menu.Items.Add(item);
            }
        }
        else
        {
            menu.Items.Add(new MenuItem
            {
                Header = "可在 设置 → AI 助手 添加自定义选项",
                IsEnabled = false
            });
        }

        menu.IsOpen = true;
    }

    private void RequestAiRecognize(AiVisionChoice choice)
    {
        if (!_hasSelection) return;
        if (TextInput.Visibility == Visibility.Visible) CommitText();
        var pixels = CaptureTranslationPixels(out var width, out var height, out _, out _);
        if (pixels == null)
        {
            Toolbar.SetTranslationMessage("当前选区截图为空，无法识图。");
            PositionToolbarSafely();
            return;
        }
        AiRecognizeRequested?.Invoke(new ScreenshotAiRecognizeRequest(pixels, width, height, choice));
    }

    #endregion

    #region 鼠标交互

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);

        if (_selectMode != SelectDragMode.None)
        {
            UpdateSelectionManipulation(pos);
            return;
        }

        if (_dragging)
        {
            UpdateSelectionFromDrag(pos);
            return;
        }

        if (_erasing)
        {
            EraseAt(pos);
            return;
        }

        if (_drawing != null)
        {
            UpdateDrawing(pos);
            return;
        }

        if (!_hasSelection && _config.SmartSelectEnabled)
        {
            UpdateSmartRect(pos);
        }

        // 选择态光标反馈：手柄=缩放箭头，选区内=移动
        if (_hasSelection && _tool == "Select")
        {
            var handle = HitTestHandle(pos);
            Cursor = handle switch
            {
                0 or 4 => Cursors.SizeNWSE,
                2 or 6 => Cursors.SizeNESW,
                1 or 5 => Cursors.SizeNS,
                3 or 7 => Cursors.SizeWE,
                _ => _selection.Contains(pos) ? Cursors.SizeAll : Cursor
            };
        }

        // 取色器：空闲移动时实时采样（放大镜 + HEX/RGB/HSL）
        UpdatePicker(pos);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 工具栏/文字输入框上的点击不算画布操作（点进输入框不应重置文字）
        if (IsInsideElement(e.OriginalSource, Toolbar) || IsInsideElement(e.OriginalSource, TextInput))
        {
            return;
        }

        var pos = e.GetPosition(this);
        Keyboard.Focus(this);

        if (!_hasSelection)
        {
            // 智能框选候选：先暂存，抬手时按"单击/拖拽"分流（拖拽=手动框选，单击=选中候选）
            if (_config.SmartSelectEnabled && SmartRect.Visibility == Visibility.Visible)
            {
                _pendingSmartRect = new Rect(
                    Canvas.GetLeft(SmartRect), Canvas.GetTop(SmartRect),
                    SmartRect.Width, SmartRect.Height);
                _smartCandidatePending = true;
                _dragging = true;
                _dragStart = pos;
                CaptureMouse();
                return;
            }

            _dragging = true;
            _dragStart = pos;
            CaptureMouse();
            return;
        }

        // 已有选区
        if (_tool == "Select")
        {
            // 手柄 → 缩放选区
            var handle = HitTestHandle(pos);
            if (handle >= 0)
            {
                _selectMode = SelectDragMode.Resize;
                _resizeHandle = handle;
                _selectStart = _selection;
                _dragStart = pos;
                CaptureMouse();
                return;
            }

            // 选区内 → 拖动选区
            if (_selection.Contains(pos))
            {
                _selectMode = SelectDragMode.Move;
                _selectStart = _selection;
                _dragStart = pos;
                CaptureMouse();
                return;
            }
        }

        // 选区外拖拽 = 重新框选
        if (!_selection.Contains(pos))
        {
            _dragging = true;
            _dragStart = pos;
            CaptureMouse();
            return;
        }

        BeginToolAction(pos);
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();

            var pos = e.GetPosition(this);
            var moved = Math.Abs(pos.X - _dragStart.X) > 4 || Math.Abs(pos.Y - _dragStart.Y) > 4;

            if (_smartCandidatePending)
            {
                _smartCandidatePending = false;
                if (moved)
                {
                    // 拖拽 = 手动框选（忽略智能候选）
                    UpdateSelectionFromDrag(pos);
                    CommitSelection();
                }
                else
                {
                    // 单击 = 选中悬停高亮的候选窗口
                    SelectRect(_pendingSmartRect);
                }

                return;
            }

            if (moved)
            {
                UpdateSelectionFromDrag(pos);
                CommitSelection();
            }

            return;
        }

        if (_erasing)
        {
            _erasing = false;
            ReleaseMouseCapture();
            return;
        }

        if (_selectMode != SelectDragMode.None)
        {
            _selectMode = SelectDragMode.None;
            _resizeHandle = -1;
            ReleaseMouseCapture();
            return;
        }

        EndToolAction();
    }

    private void Window_MouseRightButtonUp(object sender, MouseButtonEventArgs e) => Exit();

    /// <summary>选择态拖拽：拖动 = 平移选区；手柄 = 缩放选区（对角锚定，窗口内钳制）</summary>
    private void UpdateSelectionManipulation(Point pos)
    {
        var dx = pos.X - _dragStart.X;
        var dy = pos.Y - _dragStart.Y;

        if (_selectMode == SelectDragMode.Move)
        {
            var x = Math.Clamp(_selectStart.X + dx, 0, Math.Max(0, Width - _selectStart.Width));
            var y = Math.Clamp(_selectStart.Y + dy, 0, Math.Max(0, Height - _selectStart.Height));
            ShowSelectionRect(new Rect(x, y, _selectStart.Width, _selectStart.Height));
            return;
        }

        double left = _selectStart.Left, top = _selectStart.Top, right = _selectStart.Right, bottom = _selectStart.Bottom;
        switch (_resizeHandle)
        {
            case 0: left += dx; top += dy; break;
            case 1: top += dy; break;
            case 2: right += dx; top += dy; break;
            case 3: right += dx; break;
            case 4: right += dx; bottom += dy; break;
            case 5: bottom += dy; break;
            case 6: left += dx; bottom += dy; break;
            case 7: left += dx; break;
        }

        // 最小 8 DIP（对角锚定），再钳制在窗口内
        if (right - left < 8)
        {
            if (_resizeHandle is 0 or 6 or 7) left = right - 8; else right = left + 8;
        }

        if (bottom - top < 8)
        {
            if (_resizeHandle is 0 or 1 or 2) top = bottom - 8; else bottom = top + 8;
        }

        left = Math.Clamp(left, 0, Width);
        top = Math.Clamp(top, 0, Height);
        right = Math.Clamp(right, 0, Width);
        bottom = Math.Clamp(bottom, 0, Height);

        ShowSelectionRect(new Rect(left, top, right - left, bottom - top));
    }

    /// <summary>手柄位置（0=左上 1=上 2=右上 3=右 4=右下 5=下 6=左下 7=左）</summary>
    private Point HandlePosition(int index) => index switch
    {
        0 => new Point(_selection.Left, _selection.Top),
        1 => new Point(_selection.Left + _selection.Width / 2, _selection.Top),
        2 => new Point(_selection.Right, _selection.Top),
        3 => new Point(_selection.Right, _selection.Top + _selection.Height / 2),
        4 => new Point(_selection.Right, _selection.Bottom),
        5 => new Point(_selection.Left + _selection.Width / 2, _selection.Bottom),
        6 => new Point(_selection.Left, _selection.Bottom),
        _ => new Point(_selection.Left, _selection.Top + _selection.Height / 2)
    };

    /// <summary>命中手柄（容差 6 DIP），返回 0..7 或 -1</summary>
    private int HitTestHandle(Point pos)
    {
        for (var i = 0; i < _handles.Length; i++)
        {
            var h = HandlePosition(i);
            if (Math.Abs(pos.X - h.X) <= 6 && Math.Abs(pos.Y - h.Y) <= 6)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>手柄显隐与定位（仅选择态 + 有选区时显示）</summary>
    private void UpdateHandles()
    {
        var visible = _hasSelection && _tool == "Select";
        for (var i = 0; i < _handles.Length; i++)
        {
            var handle = _handles[i];
            handle.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
            {
                continue;
            }

            var p = HandlePosition(i);
            Canvas.SetLeft(handle, p.X - 4);
            Canvas.SetTop(handle, p.Y - 4);
        }
    }

    private void UpdateSelectionFromDrag(Point pos)
    {
        SmartRect.Visibility = Visibility.Collapsed; // 手动框选中，不再显示智能高亮

        var x = Math.Min(_dragStart.X, pos.X);
        var y = Math.Min(_dragStart.Y, pos.Y);
        var w = Math.Abs(pos.X - _dragStart.X);
        var h = Math.Abs(pos.Y - _dragStart.Y);

        ShowSelectionRect(new Rect(x, y, w, h));
    }

    private void CommitSelection()
    {
        if (_selection.Width < 4 || _selection.Height < 4)
        {
            return;
        }

        ResetTranslationState();
        _hasSelection = true;
        SmartRect.Visibility = Visibility.Collapsed;

        // 标注画布铺满窗口、裁剪到选区（标注锚定图像：移动/缩放选区不丢标注）
        AnnotationCanvas.Width = Width;
        AnnotationCanvas.Height = Height;
        AnnotationCanvas.Clip = new RectangleGeometry(_selection);
        AnnotationCanvas.Visibility = Visibility.Visible;
        TranslationCanvas.Width = Width;
        TranslationCanvas.Height = Height;
        TranslationCanvas.Clip = new RectangleGeometry(_selection);
        SyncCanvas();
        RefreshHistoryState();

        // 默认选择状态：框内拖动移动选区、手柄调大小、选区外重新框选；绘制需先选工具
        SetTool("Select");

        // 工具栏置于选区下方（越界翻到上方）
        PositionToolbar();
        UpdateHandles();
    }

    private void SelectRect(Rect rect)
    {
        ShowSelectionRect(rect);
        CommitSelection();
    }

    private void SelectAll()
    {
        SelectRect(new Rect(0, 0, Width, Height));
    }

    private void ShowSelectionRect(Rect rect)
    {
        _selection = rect;
        _hasSelection = rect.Width >= 4 && rect.Height >= 4;

        Canvas.SetLeft(SelectionBorder, rect.X);
        Canvas.SetTop(SelectionBorder, rect.Y);
        SelectionBorder.Width = rect.Width;
        SelectionBorder.Height = rect.Height;
        SelectionBorder.Visibility = _hasSelection ? Visibility.Visible : Visibility.Collapsed;

        HoleRect.Rect = rect;
        AnnotationCanvas.Clip = new RectangleGeometry(rect);
        TranslationCanvas.Clip = new RectangleGeometry(rect);

        SizeBadge.Visibility = _hasSelection ? Visibility.Visible : Visibility.Collapsed;
        SizeText.Text = string.Create(CultureInfo.InvariantCulture,
            $"{(int)Math.Round(rect.Width * _imageScale)} × {(int)Math.Round(rect.Height * _imageScale)}");
        Canvas.SetLeft(SizeBadge, rect.X);
        Canvas.SetTop(SizeBadge, Math.Max(0, rect.Y - 30));

        UpdateHandles();
    }

    private void UpdateSmartRect(Point pos)
    {
        var pixelPoint = new System.Drawing.Point(
            (int)Math.Round(_monitor.PixelBounds.X + pos.X * _scale),
            (int)Math.Round(_monitor.PixelBounds.Y + pos.Y * _scale));

        var window = WindowDetector.FindWindowAtPixel(pixelPoint);
        if (window == null)
        {
            SmartRect.Visibility = Visibility.Collapsed;
            return;
        }

        var b = window.PixelBounds;
        var rect = new Rect(
            (b.X - _monitor.PixelBounds.X) / _scale,
            (b.Y - _monitor.PixelBounds.Y) / _scale,
            b.Width / _scale,
            b.Height / _scale);

        SmartRect.Visibility = Visibility.Visible;
        Canvas.SetLeft(SmartRect, rect.X);
        Canvas.SetTop(SmartRect, rect.Y);
        SmartRect.Width = rect.Width;
        SmartRect.Height = rect.Height;
        ToolTip = string.IsNullOrEmpty(window.Title) ? null : window.Title;
    }

    #region 取色器

    /// <summary>实时取色：光标处采样，放大镜 + HEX/RGB/HSL 三格式跟随显示（在渲染进程内读底图，无跨进程开销）</summary>
    private void UpdatePicker(Point pos)
    {
        try
        {
            var px = (int)Math.Round((pos.X - _imageDisplayRect.X) * _imageScale);
            var py = (int)Math.Round((pos.Y - _imageDisplayRect.Y) * _imageScale);
            if (px < 0 || py < 0 || px >= _baseImage.PixelWidth || py >= _baseImage.PixelHeight)
            {
                PickerBadge.Visibility = Visibility.Collapsed;
                PickerCursor.Visibility = Visibility.Collapsed;
                return;
            }

            // 采样 1px（Bgra32：B,G,R,A）
            var pixel = new byte[4];
            _baseImage.CopyPixels(new Int32Rect(px, py, 1, 1), pixel, 4, 0);
            _pickerColor = new RgbaColor(pixel[2], pixel[1], pixel[0], pixel[3]);

            // 放大镜：11×11 像素网格，最近邻放大
            const int gridSize = 11;
            var gx = Math.Clamp(px - gridSize / 2, 0, Math.Max(0, _baseImage.PixelWidth - gridSize));
            var gy = Math.Clamp(py - gridSize / 2, 0, Math.Max(0, _baseImage.PixelHeight - gridSize));
            var magnifier = new CroppedBitmap(_baseImage, new Int32Rect(gx, gy, gridSize, gridSize));
            RenderOptions.SetBitmapScalingMode(MagnifierImage, BitmapScalingMode.NearestNeighbor);
            MagnifierImage.Source = magnifier;

            PickerSwatch.Background = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(_pickerColor.A, _pickerColor.R, _pickerColor.G, _pickerColor.B));
            PickerText.Text =
                $"{ColorFormat.Format(_pickerColor, ColorFormatKind.Hex)}\n" +
                $"{ColorFormat.Format(_pickerColor, ColorFormatKind.Rgb)}\n" +
                $"{ColorFormat.Format(_pickerColor, ColorFormatKind.Hsl)}";

            // 浮层跟随光标（越界翻转）
            var badgeX = pos.X + 24;
            if (badgeX + 140 > Width)
            {
                badgeX = pos.X - 164;
            }

            var badgeY = pos.Y + 24;
            if (badgeY + 190 > Height)
            {
                badgeY = pos.Y - 214;
            }

            Canvas.SetLeft(PickerBadge, Math.Max(0, badgeX));
            Canvas.SetTop(PickerBadge, Math.Max(0, badgeY));
            Canvas.SetLeft(PickerCursor, pos.X - 7);
            Canvas.SetTop(PickerCursor, pos.Y - 7);
            PickerBadge.Visibility = Visibility.Visible;
            PickerCursor.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Color picker sample failed");
        }
    }

    /// <summary>中键：复制当前颜色（主格式在设置中选择：HEX/RGB/HSL），不退出截图态</summary>
    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        try
        {
            var text = ColorFormat.Format(_pickerColor, _config.ColorFormat);
            Clipboard.SetText(text);
            PickerText.Text = $"✓ {text}";
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Color picker copy failed");
        }
    }

    #endregion

    private void PositionToolbar()
    {
        Toolbar.Visibility = Visibility.Visible;
        Toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Toolbar.DesiredSize;
        if (size.Width < 1 || size.Height < 1)
        {
            size = new Size(460, 80); // 未完成测量时的兜底尺寸（防定位算出 NaN/越界）
        }

        var x = Math.Max(0, Math.Min(_selection.Right - size.Width, Width - size.Width));
        var y = _selection.Bottom + 8;
        if (y + size.Height > Height)
        {
            y = Math.Max(0, _selection.Top - size.Height - 8);
        }

        Canvas.SetLeft(Toolbar, x);
        Canvas.SetTop(Toolbar, y);
    }

    private bool IsInsideElement(object? source, DependencyObject target)
    {
        for (DependencyObject? d = source as DependencyObject; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, target))
            {
                return true;
            }
        }

        return false;
    }

    #endregion

    #region 标注绘制

    private void BeginToolAction(Point pos)
    {
        switch (_tool)
        {
            case "Eraser":
                EraseAt(pos);
                _erasing = true;
                CaptureMouse(); // 拖动连续擦
                return;
            case "Text":
                BeginText(pos);
                return;
        }

        var kind = _tool switch
        {
            "Rectangle" => AnnotationKind.Rectangle,
            "Ellipse" => AnnotationKind.Ellipse,
            "Arrow" => AnnotationKind.Arrow,
            "Brush" => AnnotationKind.Brush,
            "Highlight" => AnnotationKind.Highlight,
            "Mosaic" => AnnotationKind.Mosaic,
            _ => AnnotationKind.Rectangle
        };

        _drawing = new AnnotationObject
        {
            Kind = kind,
            Style = new AnnotationStyle
            {
                Color = _color,
                StrokeWidth = kind == AnnotationKind.Highlight ? Math.Max(8, _width * 4) : _width,
                Opacity = kind == AnnotationKind.Highlight ? 0.4 : 1.0,
                FontSize = 16,
                MosaicGranularity = _config.MosaicGranularity
            }
        };

        _drawingStart = pos; // 按下瞬间固定起点
        if (kind == AnnotationKind.Arrow)
        {
            // 箭头保留拖拽方向：Points[0]=起点、Points[1]=终点（外接框只用于命中/定位）
            _drawing.Points.Add(ToDoc(pos));
        }
        else if (kind is AnnotationKind.Brush or AnnotationKind.Highlight)
        {
            _drawing.Points.Add(ToDoc(pos));
        }
        else
        {
            _drawing.Frame = new System.Drawing.RectangleF((float)pos.X, (float)pos.Y, 0, 0);
        }

        CaptureMouse(); // 拖出窗口仍跟手

        _doc.Add(_drawing);
        SyncCanvas();
    }

    private void EndToolAction()
    {
        if (_drawing == null)
        {
            return;
        }

        var drawing = _drawing;
        _drawing = null;
        ReleaseMouseCapture();

        // 拖拽太小（误点）不入历史
        if (drawing.Kind is AnnotationKind.Brush or AnnotationKind.Highlight)
        {
            if (drawing.Points.Count < 2)
            {
                _doc.Remove(drawing.Id);
                SyncCanvas();
                return;
            }
        }
        else if (drawing.Kind == AnnotationKind.Arrow)
        {
            // 箭头按起止距离判退化（水平/垂直箭头是合法图形，不能用外接框判）
            var valid = drawing.Points.Count >= 2 && Distance(drawing.Points[0], drawing.Points[1]) >= 2;
            if (!valid)
            {
                _doc.Remove(drawing.Id);
                SyncCanvas();
                return;
            }
        }
        else if (drawing.Frame.Width < 2 || drawing.Frame.Height < 2)
        {
            // 退化图形（误点/水平垂直拖拽）不入历史
            _doc.Remove(drawing.Id);
            SyncCanvas();
            return;
        }

        // 绘制预览已挂在文档上：撤掉预览再走命令栈入正式历史（保证撤销语义一致）
        var index = _doc.Remove(drawing);
        _stack.Execute(new AddAnnotationCommand(drawing, index >= 0 ? index : _doc.Annotations.Count), _doc);
        RefreshHistoryState();
        SyncCanvas();
    }

    /// <summary>绘制/拖拽过程中刷新当前对象几何</summary>
    private void UpdateDrawing(Point pos)
    {
        if (_drawing == null)
        {
            return;
        }

        var local = ToDoc(pos);
        if (_drawing.Kind is AnnotationKind.Brush or AnnotationKind.Highlight)
        {
            _drawing.Points.Add(local);
        }
        else
        {
            // 始终以按下瞬间的起点为对角基准（反向拖拽也不会漂移）
            var sx = (float)_drawingStart.X;
            var sy = (float)_drawingStart.Y;
            var frame = System.Drawing.RectangleF.FromLTRB(
                Math.Min(sx, local.X), Math.Min(sy, local.Y),
                Math.Max(sx, local.X), Math.Max(sy, local.Y));
            _drawing.Frame = frame;

            if (_drawing.Kind == AnnotationKind.Arrow)
            {
                // 箭头终点跟随鼠标（方向锚点）
                if (_drawing.Points.Count >= 2)
                {
                    _drawing.Points[1] = local;
                }
                else
                {
                    _drawing.Points.Add(local);
                }
            }
        }

        SyncCanvas();
    }

    /// <summary>
    /// 橡皮擦：画笔/荧光笔 = 点擦（擦掉光标附近的笔迹片段，剩余段拆成新笔画，可撤销）；
    /// 形状/文字/马赛克 = 点击删除整个对象。
    /// </summary>
    private void EraseAt(Point pos)
    {
        var doc = ToDoc(pos);
        var hit = _doc.HitTest(doc, 6);
        if (hit == null)
        {
            return;
        }

        if (hit.Kind is AnnotationKind.Brush or AnnotationKind.Highlight)
        {
            var radius = (float)(6 + hit.Style.StrokeWidth / 2);
            var pieces = StrokeSplitter.Split(hit, doc, radius);

            // 未命中任何点（擦过空隙）：不产生命令
            if (pieces.Count == 1 && pieces[0].Points.Count == hit.Points.Count)
            {
                return;
            }

            var index = _doc.IndexOf(hit.Id);
            _stack.Execute(new SplitStrokeCommand(hit, pieces, index), _doc);
        }
        else
        {
            var index = _doc.IndexOf(hit.Id);
            _stack.Execute(new RemoveAnnotationCommand(hit, index), _doc);
        }

        SyncCanvas();
        RefreshHistoryState();
    }

    /// <summary>文档坐标两点距离（箭头退化判定用）</summary>
    private static double Distance(System.Drawing.PointF a, System.Drawing.PointF b)
        => Math.Sqrt((a.X - b.X) * (double)(a.X - b.X) + (a.Y - b.Y) * (double)(a.Y - b.Y));

    /// <summary>
    /// 窗口坐标 → 文档坐标：标注锚定于图像（窗口坐标系，移动/缩放选区不丢标注），
    /// 导出时再平移到选区局部坐标。
    /// </summary>
    private System.Drawing.PointF ToDoc(Point windowPos)
        => new((float)windowPos.X, (float)windowPos.Y);

    /// <summary>文档 → 画布元素（展示与导出共用）</summary>
    private UIElement? BuildElement(AnnotationObject annotation)
    {
        var brush = new SolidColorBrush(
            System.Windows.Media.Color.FromArgb(
                annotation.Style.Color.A, annotation.Style.Color.R, annotation.Style.Color.G, annotation.Style.Color.B))
        {
            Opacity = annotation.Style.Opacity
        };

        switch (annotation.Kind)
        {
            case AnnotationKind.Rectangle:
                return Place(new Rectangle
                {
                    Width = Math.Max(0, annotation.Frame.Width),
                    Height = Math.Max(0, annotation.Frame.Height),
                    Stroke = brush,
                    StrokeThickness = annotation.Style.StrokeWidth
                }, annotation.Frame.X, annotation.Frame.Y);

            case AnnotationKind.Ellipse:
                return Place(new Ellipse
                {
                    Width = Math.Max(0, annotation.Frame.Width),
                    Height = Math.Max(0, annotation.Frame.Height),
                    Stroke = brush,
                    StrokeThickness = annotation.Style.StrokeWidth
                }, annotation.Frame.X, annotation.Frame.Y);

            case AnnotationKind.Arrow:
            {
                var geometry = BuildArrowGeometry(annotation);
                return Place(new Path
                {
                    Data = geometry,
                    Stroke = brush,
                    StrokeThickness = annotation.Style.StrokeWidth,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                }, 0, 0);
            }

            case AnnotationKind.Brush:
            case AnnotationKind.Highlight:
            {
                var polyline = new Polyline
                {
                    Stroke = brush,
                    StrokeThickness = annotation.Style.StrokeWidth,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                foreach (var p in annotation.Points)
                {
                    polyline.Points.Add(new Point(p.X, p.Y));
                }

                return polyline;
            }

            case AnnotationKind.Text:
                return Place(new TextBlock
                {
                    Text = annotation.Text,
                    Foreground = brush,
                    FontSize = annotation.Style.FontSize,
                    FontWeight = FontWeights.SemiBold
                }, annotation.Frame.X, annotation.Frame.Y);

            case AnnotationKind.Mosaic:
            {
                var crop = CropBase(new Rect(annotation.Frame.X, annotation.Frame.Y,
                    annotation.Frame.Width, annotation.Frame.Height));
                if (crop == null)
                {
                    return null;
                }

                var granularity = Math.Max(2, annotation.Style.MosaicGranularity);
                var down = new TransformedBitmap(crop, new ScaleTransform(
                    1.0 / granularity, 1.0 / granularity));
                down.Freeze();

                var image = new Image
                {
                    Source = down,
                    Width = Math.Max(0, annotation.Frame.Width),
                    Height = Math.Max(0, annotation.Frame.Height),
                    Stretch = Stretch.Fill
                };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality); // 最近邻 = 像素化
                return Place(image, annotation.Frame.X, annotation.Frame.Y);
            }

            default:
                return null;
        }
    }

    /// <summary>把窗口坐标系的元素平移到选区局部坐标（导出合成用）</summary>
    private void ShiftForExport(UIElement element)
    {
        if (element is Polyline polyline)
        {
            var shifted = new PointCollection();
            foreach (var p in polyline.Points)
            {
                shifted.Add(new Point(p.X - _selection.X, p.Y - _selection.Y));
            }

            polyline.Points = shifted;
        }
        else
        {
            var x = Canvas.GetLeft(element);
            if (!double.IsNaN(x))
            {
                Canvas.SetLeft(element, x - _selection.X);
            }

            var y = Canvas.GetTop(element);
            if (!double.IsNaN(y))
            {
                Canvas.SetTop(element, y - _selection.Y);
            }
        }
    }

    private static UIElement Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        return element;
    }

    private static Geometry BuildArrowGeometry(AnnotationObject annotation)
    {
        // 方向锚点优先（Points[0]=起点 → Points[1]=终点）；无锚点时退回外接框对角
        Point start, end;
        if (annotation.Points.Count >= 2)
        {
            start = new Point(annotation.Points[0].X, annotation.Points[0].Y);
            end = new Point(annotation.Points[1].X, annotation.Points[1].Y);
        }
        else
        {
            var f = annotation.Frame;
            start = new Point(f.Left, f.Top);
            end = new Point(f.Right, f.Bottom);
        }

        var direction = end - start;
        if (direction.Length < 0.01)
        {
            return new LineGeometry(start, end);
        }

        direction.Normalize();
        // 箭头头部长度随箭头长度收敛（10~40 DIP），并随描边加粗
        var headLength = Math.Clamp(direction.Length * 0.25, 10, 40) + annotation.Style.StrokeWidth * 2;
        var basePoint = end - direction * headLength;
        var normal = new Vector(-direction.Y, direction.X);

        var geometry = new GeometryGroup();
        geometry.Children.Add(new LineGeometry(start, end));
        geometry.Children.Add(new LineGeometry(end, basePoint + normal * headLength * 0.45));
        geometry.Children.Add(new LineGeometry(end, basePoint - normal * headLength * 0.45));
        return geometry;
    }

    /// <summary>选区 DIP 矩形 → 底图像素裁剪框（按图像显示矩形换算，越界钳制）</summary>
    private CroppedBitmap? CropBase(Rect dipRect)
    {
        var x = Math.Max(0, (int)Math.Round((dipRect.X - _imageDisplayRect.X) * _imageScale));
        var y = Math.Max(0, (int)Math.Round((dipRect.Y - _imageDisplayRect.Y) * _imageScale));
        var w = Math.Min(_baseImage.PixelWidth - x, (int)Math.Round(dipRect.Width * _imageScale));
        var h = Math.Min(_baseImage.PixelHeight - y, (int)Math.Round(dipRect.Height * _imageScale));
        if (w <= 0 || h <= 0)
        {
            return null;
        }

        var cropped = new CroppedBitmap(_baseImage, new Int32Rect(x, y, w, h));
        cropped.Freeze();
        return cropped;
    }

    /// <summary>重建标注画布内容</summary>
    private void SyncCanvas()
    {
        AnnotationCanvas.Children.Clear();
        foreach (var annotation in _doc.Annotations)
        {
            var element = BuildElement(annotation);
            if (element != null)
            {
                AnnotationCanvas.Children.Add(element);
            }
        }

        // 绘制中的对象也占文档一席，但 Undo 栈里还没有 → 无需处理
    }

    #endregion

    #region 文字标注

    private void BeginText(Point pos)
    {
        // 已有输入框未提交：先提交旧文字，再在新位置开新框（点别处=放置完成+继续添加）
        CommitText();

        TextInput.Visibility = Visibility.Visible;
        Canvas.SetLeft(TextInput, pos.X);
        Canvas.SetTop(TextInput, pos.Y);
        TextInput.Width = 240;
        TextInput.Text = string.Empty;
        TextInput.FontSize = _fontSize;
        TextInput.Foreground = new SolidColorBrush(
            System.Windows.Media.Color.FromArgb(_color.A, _color.R, _color.G, _color.B));
        TextInput.Focus();
    }

    private void TextInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TextInput.Visibility = Visibility.Collapsed;
            Focus();
            e.Handled = true;
        }
    }

    private void TextInput_LostFocus(object sender, RoutedEventArgs e) => CommitText();

    private void CommitText()
    {
        if (TextInput.Visibility != Visibility.Visible)
        {
            return;
        }

        TextInput.Visibility = Visibility.Collapsed;
        Focus();

        var text = TextInput.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var pos = new Point(Canvas.GetLeft(TextInput), Canvas.GetTop(TextInput));
        var annotation = new AnnotationObject
        {
            Kind = AnnotationKind.Text,
            Text = text,
            Style = new AnnotationStyle { Color = _color, FontSize = (int)_fontSize },
            Frame = new System.Drawing.RectangleF((float)pos.X, (float)pos.Y, 240, (float)_fontSize + 8)
        };
        _stack.Execute(new AddAnnotationCommand(annotation, _doc.Annotations.Count), _doc);
        SyncCanvas();
        RefreshHistoryState();
    }

    #endregion

    #region 键盘

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (TextInput.Visibility == Visibility.Visible)
        {
            return; // 文字输入中把键盘让给输入框
        }

        // 抢前台的 Alt 解锁会把紧接着的按键标成 Key.System（Alt 组合）——
        // 还原真实键，否则第一个 Esc/工具快捷键会被误判丢弃（"按第二次才有反应"）
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.Z: Undo(); e.Handled = true; return;
                case Key.Y: Redo(); e.Handled = true; return;
                case Key.C: Finish(Copy); e.Handled = true; return;
                case Key.S: Finish(SaveAndCopy); e.Handled = true; return;
                case Key.D: Finish(Pin); e.Handled = true; return;
                case Key.A:
                    if (!_hasSelection)
                    {
                        SelectAll();
                    }

                    e.Handled = true;
                    return;
            }

            return;
        }

        switch (key)
        {
            case Key.Escape:
                Exit();
                e.Handled = true;
                break;
            case Key.L:
                // 长截图（需已有选区）
                if (_hasSelection)
                {
                    LongCaptureRequested?.Invoke(GetSelectionPixelBounds());
                    e.Handled = true;
                }

                break;
            case Key.V: SetTool("Select"); break;
            case Key.R: SetTool("Rectangle"); break;
            case Key.O: SetTool("Ellipse"); break;
            case Key.A: SetTool("Arrow"); break;
            case Key.P: SetTool("Brush"); break;
            case Key.H: SetTool("Highlight"); break;
            case Key.T: SetTool("Text"); break;
            case Key.M: SetTool("Mosaic"); break;
            case Key.E: SetTool("Eraser"); break;
        }
    }

    #endregion

    private void Exit()
    {
        try
        {
            ResetTranslationState();
            ClearFrameOnHide(); // 清残留合成帧：否则下次唤起闪现本次截图画面
            Hide();
            Exited?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Overlay exit failed");
        }
    }

    /// <summary>
    /// 长截图遮罩模式：隐藏底图与工具（选区洞透明 → 透出实时内容供滚动），
    /// 保留压暗遮罩与选区边框；窗口整体点击穿透（滚轮/点击直达下方应用）。
    /// </summary>
    public void EnterLongCaptureMask()
    {
        _longCaptureMask = true;
        BaseImage.Visibility = Visibility.Collapsed;
        Toolbar.Visibility = Visibility.Collapsed;
        SizeBadge.Visibility = Visibility.Collapsed;
        TextInput.Visibility = Visibility.Collapsed;
        AnnotationCanvas.Visibility = Visibility.Collapsed;
        TranslationCanvas.Visibility = Visibility.Collapsed;
        PickerBadge.Visibility = Visibility.Collapsed;
        PickerCursor.Visibility = Visibility.Collapsed;
        foreach (var handle in _handles)
        {
            handle.Visibility = Visibility.Collapsed;
        }

        SelectionBorder.Visibility = Visibility.Visible;

        // 边框与遮罩洞外扩出捕获区：选区边框/遮罩边缘不能被拍进长图
        //（否则每帧的边界像素在拼接缝上形成蓝线）
        var inflated = Rect.Inflate(_selection, 3, 3);
        HoleRect.Rect = inflated;
        Canvas.SetLeft(SelectionBorder, inflated.X);
        Canvas.SetTop(SelectionBorder, inflated.Y);
        SelectionBorder.Width = inflated.Width;
        SelectionBorder.Height = inflated.Height;

        SetClickThrough(true);
    }

    /// <summary>退出长截图遮罩模式（恢复常规覆盖层内容与交互）</summary>
    public void ExitLongCaptureMask()
    {
        _longCaptureMask = false;
        SetClickThrough(false);

        // 恢复边框与遮罩到精确选区
        HoleRect.Rect = _selection;
        Canvas.SetLeft(SelectionBorder, _selection.X);
        Canvas.SetTop(SelectionBorder, _selection.Y);
        SelectionBorder.Width = _selection.Width;
        SelectionBorder.Height = _selection.Height;

        BaseImage.Visibility = Visibility.Visible;
        if (_hasSelection)
        {
            SizeBadge.Visibility = Visibility.Visible;
            AnnotationCanvas.Visibility = Visibility.Visible;
            TranslationCanvas.Visibility = _translationBlocks.Count > 0 && !_translationShowOriginal
                ? Visibility.Visible
                : Visibility.Collapsed;
            Toolbar.Visibility = Visibility.Visible;
            UpdateHandles();
        }
    }

    /// <summary>窗口点击穿透开关（长截图遮罩期让滚轮/点击直达下方应用）</summary>
    private void SetClickThrough(bool enabled)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var ex = GetWindowLong(hwnd, GwlExstyle);
            SetWindowLong(hwnd, GwlExstyle, enabled ? ex | WsExTransparent : ex & ~WsExTransparent);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Set click-through failed");
        }
    }

    /// <summary>重置到初始态（窗口复用前调用）</summary>
    public void ResetForReuse()
    {
        _hasSelection = false;
        _selection = new Rect();
        _dragging = false;
        _erasing = false;
        _selectMode = SelectDragMode.None;
        _resizeHandle = -1;
        _drawing = null;
        _doc = new AnnotationDocument((float)Width, (float)Height);
        _stack.Clear();
        ResetTranslationState();
        RefreshHistoryState();
        AnnotationCanvas.Children.Clear();
        AnnotationCanvas.Visibility = Visibility.Collapsed;
        SelectionBorder.Visibility = Visibility.Collapsed;
        SizeBadge.Visibility = Visibility.Collapsed;
        SmartRect.Visibility = Visibility.Collapsed;
        TextInput.Visibility = Visibility.Collapsed;
        Toolbar.Visibility = Visibility.Collapsed;
        HoleRect.Rect = Rect.Empty;
        ToolTip = null;
        UpdateHandles();
    }

    /// <summary>捕获位图 → 冻结 BitmapSource（不经 HBitmap，无泄漏）</summary>
    private static BitmapSource ToFrozenBitmapSource(DrawingBitmap bitmap)
    {
        var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, DrawingImaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var source = BitmapSource.Create(
                bitmap.Width, bitmap.Height, 96, 96,
                PixelFormats.Bgra32, null, data.Scan0, data.Stride * bitmap.Height, data.Stride);
            source.Freeze();
            return source;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private const int HwndTopmost = -1;
    private const uint SwpShowWindow = 0x0040;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, int hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int GwlExstyle = -20;
    private const int WsExTransparent = 0x20;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
}
