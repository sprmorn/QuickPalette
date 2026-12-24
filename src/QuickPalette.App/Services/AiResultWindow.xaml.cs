namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;
using QuickPalette.Domain.Models;

/// <summary>AI 文本窗口的来源：决定任务列表、提示词与“将发送”的文案。</summary>
public enum AiResultSource
{
    Ocr = 0,
    Clipboard = 1
}

/// <summary>
/// 文本 AI 操作窗口（OCR / 剪贴板共用）：默认只展示将要发送的内容与提供方，用户选择任务后再点发送。
/// 单轮、不保存历史、不自动写剪贴板；失败/取消可读；关闭窗口取消进行中的请求。
/// </summary>
public partial class AiResultWindow : Window
{
    private readonly AiChatService _service;
    private readonly AiResultSource _source;
    private readonly string _sourceText;
    private readonly string _clippedSource;
    private readonly bool _truncated;
    private readonly int _maxChars;
    private CancellationTokenSource? _requestCts;
    private bool _sending;
    private bool _closed;
    private string _lastMarkdown = string.Empty;

    public AiResultWindow(AiChatService service, string sourceText, AiResultSource source = AiResultSource.Ocr)
    {
        _service = service;
        _source = source;
        _sourceText = sourceText ?? string.Empty;
        if (source == AiResultSource.Clipboard)
        {
            _maxChars = ClipboardAiPrompts.MaxChars;
            _clippedSource = ClipboardAiPrompts.ClipText(_sourceText, out _truncated);
        }
        else
        {
            _maxChars = OcrAiPrompts.MaxOcrChars;
            _clippedSource = OcrAiPrompts.ClipOcrText(_sourceText, out _truncated);
        }

        InitializeComponent();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        ConfigureTasks();
        SourcePreviewBox.Text = _clippedSource;
        UpdateMeta();

        Closed += (_, _) =>
        {
            _closed = true;
            _requestCts?.Cancel();
        };
    }

    private void ConfigureTasks()
    {
        TaskCombo.Items.Clear();
        if (_source == AiResultSource.Clipboard)
        {
            TaskCombo.Items.Add(new ComboBoxItem { Content = "总结要点", Tag = nameof(ClipboardAiTask.Summarize) });
            TaskCombo.Items.Add(new ComboBoxItem { Content = "翻译成中文", Tag = nameof(ClipboardAiTask.TranslateZh) });
            TaskCombo.Items.Add(new ComboBoxItem { Content = "改写润色", Tag = nameof(ClipboardAiTask.Rewrite) });
        }
        else
        {
            TaskCombo.Items.Add(new ComboBoxItem { Content = "解释内容", Tag = nameof(OcrAiTask.Explain) });
            TaskCombo.Items.Add(new ComboBoxItem { Content = "整理要点", Tag = nameof(OcrAiTask.Summarize) });
            TaskCombo.Items.Add(new ComboBoxItem { Content = "翻译成中文", Tag = nameof(OcrAiTask.TranslateZh) });
        }
        foreach (var custom in _service.CustomPrompts)
        {
            TaskCombo.Items.Add(new ComboBoxItem
            {
                Content = custom.Name,
                Tag = custom,
                ToolTip = custom.Prompt
            });
        }
        TaskCombo.SelectedIndex = 0;
    }

    private string SourceLabel => _source == AiResultSource.Clipboard ? "剪贴板文本" : "OCR 文本";

    private void UpdateMeta()
    {
        var total = _sourceText.Length;
        var shown = _clippedSource.Length;
        var info = _truncated
            ? $"原文 {total} 字，超过 {_maxChars} 字上限，仅发送前 {shown} 字"
            : $"{total} 字";
        MetaText.Text = $"将发送：{SourceLabel}（{info}） → DeepSeek · {_service.CurrentModel}";
        PreviewExpander.Header = _truncated
            ? $"查看将发送的 {SourceLabel}（已截断，仅前 {shown} 字）"
            : $"查看将发送的 {SourceLabel}（{total} 字）";
    }

    private string SelectedTaskTag =>
        TaskCombo.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : string.Empty;

    private void SetBusy(bool busy)
    {
        _sending = busy;
        SendButton.IsEnabled = !busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        TaskCombo.IsEnabled = !busy;
        ExtraBox.IsEnabled = !busy;
        if (!busy)
        {
            CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(_lastMarkdown);
        }
    }

    /// <summary>把模型返回的 Markdown 渲染为 WPF 文档（查看是给人看的，复制仍是 Markdown）</summary>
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
        if (_sending || string.IsNullOrWhiteSpace(_sourceText)) return;

        UpdateMeta();
        var sw = Stopwatch.StartNew();
        _requestCts?.Dispose();
        _requestCts = new CancellationTokenSource();
        var cts = _requestCts;

        SetBusy(true);
        CopyButton.IsEnabled = false;
        ClearResult();
        StatusText.Text = "正在请求 DeepSeek…";

        try
        {
            AiChatResponse response;
            if (TaskCombo.SelectedItem is ComboBoxItem { Tag: AiCustomPrompt custom })
            {
                response = _source == AiResultSource.Clipboard
                    ? await _service.CompleteClipboardCustomAsync(_sourceText, custom.Prompt, ExtraBox.Text, cts.Token)
                    : await _service.CompleteOcrCustomAsync(_sourceText, custom.Prompt, ExtraBox.Text, cts.Token);
            }
            else if (_source == AiResultSource.Clipboard)
            {
                var task = Enum.TryParse<ClipboardAiTask>(SelectedTaskTag, ignoreCase: true, out var parsed)
                    ? parsed : ClipboardAiTask.Summarize;
                response = await _service.CompleteClipboardAsync(_sourceText, task, ExtraBox.Text, cts.Token);
            }
            else
            {
                var task = Enum.TryParse<OcrAiTask>(SelectedTaskTag, ignoreCase: true, out var parsed)
                    ? parsed : OcrAiTask.Explain;
                response = await _service.CompleteOcrAsync(_sourceText, task, ExtraBox.Text, cts.Token);
            }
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
            // 剪贴板被占用等情况：不抛到 UI
        }
    }

    /// <summary>截图验收钩子用：直接展示一段已有 Markdown，不发起网络请求。</summary>
    internal void ShowMarkdownForTest(string markdown)
    {
        _closed = false;
        SetDisplayedMarkdown(markdown);
        StatusText.Text = "Markdown 渲染预览";
    }

    internal IReadOnlyList<string> TaskLabelsForTest =>
        TaskCombo.Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString() ?? string.Empty).ToList();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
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
