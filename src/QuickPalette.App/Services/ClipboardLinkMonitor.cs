namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickPalette.Domain.Links;
using Serilog;
using System.IO;

/// <summary>
/// 剪贴板链接监听：AddClipboardFormatListener 事件驱动——
/// 复制即感知（~百毫秒），不复制时零消息零开销（结构性保证不误弹）。
/// 检出链接触发 <see cref="LinkFound"/>；含序列号去重与"本程序自己写剪贴板"的抑制标记。
/// </summary>
public sealed class ClipboardLinkMonitor : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private const int RetryCount = 5;

    private readonly ILogger _logger;
    private readonly Dispatcher _dispatcher;
    private HwndSource? _source;
    private uint _lastSequence;
    private bool _suppressNext;
    private bool _scanRunning;
    private bool _rescanRequested;
    private bool _started;

    /// <summary>
    /// 来源程序排除（由 LinkAssistantService 按设置提供）：在读取剪贴板内容之前调用，
    /// 命中后本次变化完全不读取、不缓存附件、不做链接分类、不写历史。
    /// </summary>
    public Func<string?, bool>? IsSourceExcluded { get; set; }

    /// <summary>检出可识别链接（UI 线程回调）</summary>
    public event Action<LinkSuggestion>? LinkFound;

    /// <summary>剪贴板内容上报（历史记录用）：text/files/imagePng/source（UI 线程）</summary>
    public event Action<string?, IReadOnlyList<string>?, byte[]?, string?>? ContentRecorded;

    public ClipboardLinkMonitor(ILogger logger)
    {
        _logger = logger;
        _dispatcher = Dispatcher.CurrentDispatcher;
    }

    /// <summary>开始监听（创建隐藏消息窗并挂系统剪贴板监听）</summary>
    public void Start()
    {
        if (_source != null)
        {
            return;
        }

        var parameters = new HwndSourceParameters("QuickPaletteClipboardMonitor")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        AddClipboardFormatListener(_source.Handle);
        _started = true;
        _logger.Information("Clipboard link monitor started");
    }

    /// <summary>本程序即将写剪贴板时调用：紧随其后的一次变化不识别（自排除）</summary>
    public void SuppressNext() => _suppressNext = true;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate)
        {
            // 防抖：剪贴板写入可能分多步，静默 120ms 再读
            _ = _dispatcher.InvokeAsync(ScanClipboardAsync, DispatcherPriority.Background, default);
            handled = true;
        }

        return IntPtr.Zero;
    }

    private async void ScanClipboardAsync()
    {
        // 通知合并：扫描/重试期间再有 WM_CLIPBOARDUPDATE 只置一个重扫标记，
        // 等当前扫描结束再补扫一次（避免多个 async void 同时读剪贴板、重复记录）。
        if (_scanRunning)
        {
            _rescanRequested = true;
            return;
        }

        _scanRunning = true;
        try
        {
            do
            {
                _rescanRequested = false;
                await ScanClipboardCoreAsync();
            } while (_rescanRequested);
        }
        finally
        {
            _scanRunning = false;
        }
    }

    private async Task ScanClipboardCoreAsync()
    {
        try
        {
            await Task.Delay(120).ConfigureAwait(true);
            if (!_started) return; // 延迟期间监听被停用/销毁，迟到通知不再处理

            var sequence = GetClipboardSequenceNumber();
            if (sequence == 0 || sequence == _lastSequence)
            {
                return;
            }

            _lastSequence = sequence;

            if (_suppressNext)
            {
                _suppressNext = false;
                _logger.Debug("Clipboard change suppressed (self write)");
                return;
            }

            // 来源排除必须在读内容之前：被排除程序的剪贴板内容完全不读取、不缓存、不分类。
            var source = GetClipboardOwnerName();
            if (IsSourceExcluded?.Invoke(source) == true)
            {
                _logger.Debug("Clipboard change skipped (source excluded): {Source}", source);
                return;
            }

            var text = await ReadClipboardTextAsync();
            IReadOnlyList<string>? files = null;
            byte[]? imagePng = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                // 无文本：尝试文件复制（CF_HDROP），再尝试图片
                files = await ReadClipboardFilesAsync();
                if (files == null || files.Count == 0)
                {
                    imagePng = await ReadClipboardImagePngAsync();
                }
            }

            // 自写守卫：程序自己写剪贴板（粘贴/复制回）不记录，防重复条目
            if (ClipboardWriteGuard.Consume())
            {
                return;
            }

            // 复制即附件：无论是否链接都记录（首页呼出短窗口内展示）
            ClipboardAttachment.Record(text, files);

            // 剪贴板历史：文字/文件/图片 + 来源程序（UI 线程）
            ContentRecorded?.Invoke(text, files, imagePng, source);

            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var suggestion = LinkClassifier.Classify(text);
            if (suggestion == null)
            {
                return;
            }

            _logger.Information("Clipboard link detected: {Category} -> {App} ({Uri})",
                suggestion.Category, suggestion.TargetApp, suggestion.LaunchUri);
            LinkFound?.Invoke(suggestion);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Clipboard link scan failed");
        }
    }

    /// <summary>读取剪贴板文本（占用时短暂异步重试，不阻塞 UI 线程）</summary>
    private static async Task<string?> ReadClipboardTextAsync()
    {
        for (var i = 0; i < RetryCount; i++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch
            {
                await Task.Delay(30);
            }
        }

        return null;
    }

    /// <summary>读取剪贴板文件列表（CF_HDROP）</summary>
    private static async Task<IReadOnlyList<string>?> ReadClipboardFilesAsync()
    {
        for (var i = 0; i < RetryCount; i++)
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var list = Clipboard.GetFileDropList();
                    return list.Count > 0 ? list.Cast<string>().ToArray() : null;
                }

                return null;
            }
            catch
            {
                await Task.Delay(30);
            }
        }

        return null;
    }

    /// <summary>读取剪贴板图片 → PNG 字节（历史缩略图用）</summary>
    private static async Task<byte[]?> ReadClipboardImagePngAsync()
    {
        for (var i = 0; i < RetryCount; i++)
        {
            try
            {
                if (!Clipboard.ContainsImage())
                {
                    return null;
                }

                var img = Clipboard.GetImage();
                if (img == null)
                {
                    return null;
                }

                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                return ms.ToArray();
            }
            catch
            {
                await Task.Delay(30);
            }
        }

        return null;
    }

    /// <summary>剪贴板所有者窗口的进程名（来源程序，用于排除列表）</summary>
    private static string? GetClipboardOwnerName()
    {
        try
        {
            var hwnd = GetClipboardOwner();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
            {
                return null;
            }

            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            return proc.ProcessName + ".exe";
        }
        catch
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardOwner();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>停止监听（保留事件订阅与排除谓词，之后可再次 Start 重新挂监听）。</summary>
    public void Stop()
    {
        _started = false;
        try
        {
            if (_source != null)
            {
                RemoveClipboardFormatListener(_source.Handle);
                _source.RemoveHook(WndProc);
                _source.Dispose();
                _source = null;
            }
        }
        catch
        {
            // 释放失败不影响退出
        }
    }

    public void Dispose() => Stop();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
