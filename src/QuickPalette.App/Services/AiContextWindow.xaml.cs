namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;

/// <summary>
/// 第三阶段：轻量上下文提问窗口（单轮、不保存历史）。
/// 上下文只来自当前剪贴板文本、最后一个非轻启前台窗口的进程名/标题、最近一次 OCR 文本；
/// 每一项都要用户勾选，发送前可展开查看；不会自动读取选中文字、浏览器页面或磁盘文件。
/// 回复以 Markdown 渲染后的格式展示（复制仍为 Markdown 原文）。
/// </summary>
public partial class AiContextWindow : Window
{
    private readonly AiChatService _service;
    private readonly AiContextSnapshot _snapshot;
    private readonly bool _hasClipboard;
    private readonly bool _hasForeground;
    private readonly bool _hasOcr;
    private CancellationTokenSource? _requestCts;
    private bool _sending;
    private bool _closed;
    private string _lastMarkdown = string.Empty;

    public AiContextWindow(AiChatService service, AiContextSnapshot snapshot, string initialQuestion = "")
    {
        _service = service;
        _snapshot = snapshot;
        _hasClipboard = !string.IsNullOrWhiteSpace(snapshot.ClipboardText);
        _hasForeground = !string.IsNullOrWhiteSpace(snapshot.ForegroundApp) ||
                         !string.IsNullOrWhiteSpace(snapshot.ForegroundTitle);
        _hasOcr = !string.IsNullOrWhiteSpace(snapshot.RecentOcrText);

        InitializeComponent();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        ConfigureChips();
        QuestionBox.Text = ContextAiPrompts.ClipQuestion(initialQuestion, out _);
        UpdateContextUi();
        UpdateSendButtonState();

        Closed += (_, _) =>
        {
            _closed = true;
            _requestCts?.Cancel();
        };
    }

    private void ConfigureChips()
    {
        if (_snapshot.ClipboardSkippedByExclusion && !_hasClipboard)
        {
            ClipboardChip.Content = "剪贴板文本（来源在排除名单中，已跳过）";
        }
        else if (_hasClipboard)
        {
            ClipboardChip.Content = $"剪贴板文本（{_snapshot.ClipboardText!.Length} 字）";
            ClipboardChip.IsChecked = true;
        }
        else
        {
            ClipboardChip.Content = "剪贴板文本（无文本）";
        }
        ClipboardChip.IsEnabled = _hasClipboard;

        if (_hasForeground)
        {
            ForegroundChip.Content = $"前台应用：{_snapshot.ForegroundApp ?? "窗口"}";
            ForegroundChip.IsChecked = true;
        }
        else
        {
            ForegroundChip.Content = "前台应用（无）";
        }
        ForegroundChip.IsEnabled = _hasForeground;

        if (_hasOcr)
        {
            OcrChip.Content = $"最近 OCR 文本（{_snapshot.RecentOcrText!.Length} 字）";
            // 最近 OCR 可能来自更早的任务，默认不发送；用户主动勾选才作为上下文。
            OcrChip.IsChecked = false;
        }
        else
        {
            OcrChip.Content = "最近 OCR 文本（无）";
        }
        OcrChip.IsEnabled = _hasOcr;
    }

    private void UpdateContextUi()
    {
        var clip = ClipboardChip.IsChecked == true && _hasClipboard ? _snapshot.ClipboardText : null;
        var includeForeground = ForegroundChip.IsChecked == true && _hasForeground;
        var app = includeForeground ? _snapshot.ForegroundApp : null;
        var title = includeForeground ? _snapshot.ForegroundTitle : null;
        var ocr = OcrChip.IsChecked == true && _hasOcr ? _snapshot.RecentOcrText : null;

        var context = ContextAiPrompts.BuildContextText(clip, app, title, ocr, out _);
        ContextPreviewBox.Text = context.Length > 0 ? context : "（未勾选任何上下文）";
        ContextPreviewExpander.Header = context.Length > 0
            ? $"查看将发送的上下文（{context.Length} 字）"
            : "查看将发送的上下文（未勾选）";

        var parts = new List<string>();
        if (clip is not null) parts.Add("剪贴板文本");
        if (includeForeground) parts.Add("前台应用");
        if (ocr is not null) parts.Add("最近 OCR 文本");
        MetaText.Text = parts.Count == 0
            ? $"将发送：你的问题 → DeepSeek · {_service.CurrentModel}"
            : $"将发送：你的问题 + {string.Join(" / ", parts)} → DeepSeek · {_service.CurrentModel}";
    }

    private void Context_Changed(object sender, RoutedEventArgs e) => UpdateContextUi();

    private void QuestionBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => UpdateSendButtonState();

    private void UpdateSendButtonState()
    {
        if (SendButton is null) return;
        SendButton.IsEnabled = !_sending && !string.IsNullOrWhiteSpace(QuestionBox.Text);
    }

    private void SetBusy(bool busy)
    {
        _sending = busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        QuestionBox.IsEnabled = !busy;
        ClipboardChip.IsEnabled = !busy && _hasClipboard;
        ForegroundChip.IsEnabled = !busy && _hasForeground;
        OcrChip.IsEnabled = !busy && _hasOcr;
        UpdateSendButtonState();
        CopyButton.IsEnabled = !busy && !string.IsNullOrWhiteSpace(_lastMarkdown);
    }

    private void SetDisplayedMarkdown(string markdown)
    {
        _lastMarkdown = markdown ?? string.Empty;
        var foreground = (Brush)FindResource("TextPrimary");
        var secondary = (Brush)FindResource("TextSecondary");
        var accent = (Brush)FindResource("AccentBrush");
        var codeBackground = (Brush)FindResource("BgInput");
        var border = (Brush)FindResource("BgInputBorder");
        ResultView.Document = MarkdownRenderer.Render(
            _lastMarkdown, foreground, secondary, accent, codeBackground, border, NavigateMarkdownLink);
        CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(_lastMarkdown);
    }

    private void ClearResult()
    {
        _lastMarkdown = string.Empty;
        ResultView.Document.Blocks.Clear();
        CopyButton.IsEnabled = false;
    }

    private static void NavigateMarkdownLink(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https" or "mailto")) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Open AI markdown link failed");
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_sending) return;
        var question = QuestionBox.Text.Trim();
        if (question.Length == 0) return;

        UpdateContextUi();
        var clip = ClipboardChip.IsChecked == true && _hasClipboard ? _snapshot.ClipboardText : null;
        var includeForeground = ForegroundChip.IsChecked == true && _hasForeground;
        var app = includeForeground ? _snapshot.ForegroundApp : null;
        var title = includeForeground ? _snapshot.ForegroundTitle : null;
        var ocr = OcrChip.IsChecked == true && _hasOcr ? _snapshot.RecentOcrText : null;

        _requestCts?.Dispose();
        _requestCts = new CancellationTokenSource();
        var cts = _requestCts;
        var sw = Stopwatch.StartNew();

        SetBusy(true);
        ClearResult();
        StatusText.Text = "正在请求 DeepSeek…";

        try
        {
            var response = await _service.CompleteContextAsync(question, clip, app, title, ocr, cts.Token);
            if (_closed || cts != _requestCts) return;

            if (response.Success)
            {
                SetDisplayedMarkdown(response.Content);
                StatusText.Text = $"已完成 · {sw.Elapsed.TotalSeconds:0.0}s";
            }
            else
            {
                StatusText.Text = response.ErrorMessage;
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed && cts == _requestCts) StatusText.Text = "已取消请求。";
        }
        catch (Exception ex)
        {
            if (!_closed && cts == _requestCts) StatusText.Text = "请求失败：" + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_requestCts, cts))
            {
                _requestCts = null;
                cts.Dispose();
                if (!_closed) SetBusy(false);
            }
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _requestCts?.Cancel();
            StatusText.Text = "正在取消…";
        }
        catch
        {
            // 已结束/已释放
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_lastMarkdown))
            {
                Clipboard.SetText(_lastMarkdown);
                StatusText.Text = "已复制 Markdown";
            }
        }
        catch
        {
            // 剪贴板被占用等
        }
    }

    /// <summary>截图验收钩子用：直接展示一段已有 Markdown，不发起网络请求。</summary>
    internal void ShowMarkdownForTest(string markdown)
    {
        _closed = false;
        SetDisplayedMarkdown(markdown);
        StatusText.Text = "Markdown 渲染预览";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 鼠标键已释放等竞态
        }
    }
}
