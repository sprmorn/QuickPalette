namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;
using QuickPalette.Domain.Models;
using QuickPalette.Infrastructure.Preview;

/// <summary>
/// 第六阶段：单文档 AI 助手。用户主动打开一份文档后，本机先用 DocumentTextExtractor 提取文本
/// （txt/md/log/csv/docx/xlsx/pptx/pdf 文本模式），再显式点击发送给 DeepSeek。
/// 单文档、单轮；只把文件名与截断后的正文发给模型，不发送完整路径，不读取其他文件。
/// </summary>
public partial class AiDocumentWindow : Window
{
    private readonly AiChatService _service;
    private readonly string _filePath;
    private readonly string _fileName;
    private string _documentText = string.Empty;
    private bool _documentReady;
    private bool _extracting = true;
    private bool _sending;
    private bool _closed;
    private bool _started;
    private CancellationTokenSource? _requestCts;
    private CancellationTokenSource? _extractionCts;
    private string _lastMarkdown = string.Empty;

    public AiDocumentWindow(AiChatService service, string filePath)
    {
        _service = service;
        _filePath = filePath;
        _fileName = Path.GetFileName(filePath);
        InitializeComponent();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        ConfigureTasks();
        TaskCombo.SelectionChanged += TaskCombo_SelectionChanged;
        FileTitleText.Text = _fileName;
        FileTitleText.ToolTip = _filePath;
        FileMetaText.Text = "正在读取文档…";
        StatusText.Text = "正在提取文档文本…";
        UpdateControls();

        Loaded += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            await LoadDocumentAsync();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _requestCts?.Cancel();
            _extractionCts?.Cancel();
        };
    }

    private void ConfigureTasks()
    {
        TaskCombo.Items.Add(new ComboBoxItem { Content = "总结全文", Tag = nameof(DocumentAiTask.Summarize) });
        TaskCombo.Items.Add(new ComboBoxItem { Content = "提取关键要点", Tag = nameof(DocumentAiTask.KeyPoints) });
        TaskCombo.Items.Add(new ComboBoxItem { Content = "自由提问", Tag = nameof(DocumentAiTask.Ask) });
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

    private DocumentAiTask SelectedTask =>
        TaskCombo.SelectedItem is ComboBoxItem { Tag: string tag } && tag == nameof(DocumentAiTask.Ask)
            ? DocumentAiTask.Ask
            : TaskCombo.SelectedItem is ComboBoxItem { Tag: string tag2 } && tag2 == nameof(DocumentAiTask.KeyPoints)
                ? DocumentAiTask.KeyPoints
                : DocumentAiTask.Summarize;

    private AiCustomPrompt? SelectedCustomOption =>
        TaskCombo.SelectedItem is ComboBoxItem { Tag: AiCustomPrompt custom } ? custom : null;

    private bool IsAskSelected => SelectedCustomOption is null && SelectedTask == DocumentAiTask.Ask;

    private async Task LoadDocumentAsync()
    {
        _extractionCts?.Dispose();
        var cts = new CancellationTokenSource();
        _extractionCts = cts;
        try
        {
            var content = await Task.Run(() => DocumentTextExtractor.Extract(_filePath, cts.Token), cts.Token);
            if (_closed || cts.IsCancellationRequested) return;
            if (content.Format == PreviewFormat.Unsupported || string.IsNullOrWhiteSpace(content.Text))
            {
                _documentReady = false;
                _documentText = string.Empty;
                FileMetaText.Text = "未能提取文档文本";
                StatusText.Text = string.IsNullOrWhiteSpace(content.Text)
                    ? "文档为空或无法提取文本。"
                    : "无法分析这份文档：" + content.Text;
                return;
            }

            _documentText = content.Text;
            _documentReady = true;
            var clipped = DocumentAiPrompts.ClipDocument(_documentText, out var clippedTruncated);
            DocumentPreviewBox.Text = clipped;
            PreviewExpander.Header = $"查看将发送的文档文本（{clipped.Length:N0} 字）";
            var meta = $"格式：{FormatLabel(content.Format)} · 抽取 {_documentText.Length:N0} 字";
            if (content.Truncated) meta += "（抽取本身已截断）";
            if (clippedTruncated)
                meta += $" · 将发送前 {clipped.Length:N0} 字（超过 {DocumentAiPrompts.MaxDocumentChars:N0} 字上限）";
            FileMetaText.Text = meta;
            StatusText.Text = content.Truncated || clippedTruncated
                ? "文档已提取；过长部分已截断，只有点击发送时才调用 DeepSeek。"
                : "文档已提取；只有点击发送时才调用 DeepSeek。";
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭等
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "AI document extraction failed");
            if (!_closed)
            {
                _documentReady = false;
                StatusText.Text = "读取文档失败：" + ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_extractionCts, cts))
            {
                _extractionCts = null;
                cts.Dispose();
                _extracting = false;
                if (!_closed) UpdateControls();
            }
        }
    }

    private static string FormatLabel(PreviewFormat format) => format switch
    {
        PreviewFormat.Text => "文本 / Markdown",
        PreviewFormat.Word => "Word (docx)",
        PreviewFormat.Excel => "Excel (xlsx)",
        PreviewFormat.PowerPoint => "PowerPoint (pptx)",
        PreviewFormat.Pdf => "PDF（文本模式）",
        _ => "不支持的格式"
    };

    private void TaskCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        QuestionPanel.Visibility = IsAskSelected ? Visibility.Visible : Visibility.Collapsed;
        UpdateControls();
    }

    private void QuestionBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateControls();

    private void UpdateControls()
    {
        if (SendButton is null) return; // InitializeComponent 过程中可能提前触发 TextChanged
        var canSend = _documentReady && !_extracting && !_sending;
        TaskCombo.IsEnabled = canSend;
        QuestionBox.IsEnabled = canSend;
        PreviewExpander.IsEnabled = _documentReady && !_sending;
        SendButton.IsEnabled = canSend &&
                               (!IsAskSelected || !string.IsNullOrWhiteSpace(QuestionBox.Text));
        StopButton.Visibility = _sending ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.IsEnabled = !_sending && !string.IsNullOrWhiteSpace(_lastMarkdown);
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
        if (_sending || _extracting || !_documentReady) return;
        var task = SelectedTask;
        var custom = SelectedCustomOption;
        var question = QuestionBox.Text.Trim();
        if (custom is null && task == DocumentAiTask.Ask && question.Length == 0) return;

        _requestCts?.Dispose();
        var cts = new CancellationTokenSource();
        _requestCts = cts;
        _sending = true;
        UpdateControls();
        ClearResult();
        StatusText.Text = custom is null
            ? "正在请求 DeepSeek…"
            : $"正在按「{custom.Name}」请求 DeepSeek…";

        try
        {
            var response = custom is not null
                ? await _service.CompleteDocumentCustomAsync(_fileName, _documentText, custom.Prompt, cts.Token)
                : await _service.CompleteDocumentAsync(
                    _fileName, _documentText, task, task == DocumentAiTask.Ask ? question : null, cts.Token);
            if (_closed || !ReferenceEquals(_requestCts, cts)) return;
            if (response.Success)
            {
                SetDisplayedMarkdown(response.Content);
                StatusText.Text = "已完成";
            }
            else
            {
                StatusText.Text = response.ErrorMessage;
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(_requestCts, cts)) StatusText.Text = "已取消请求。";
        }
        catch (Exception ex)
        {
            if (!_closed && ReferenceEquals(_requestCts, cts)) StatusText.Text = "请求失败：" + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_requestCts, cts))
            {
                _requestCts = null;
                cts.Dispose();
                _sending = false;
                if (!_closed) UpdateControls();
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
            // 已结束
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

    internal IReadOnlyList<string> TaskLabelsForTest =>
        TaskCombo.Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString() ?? string.Empty).ToList();

    /// <summary>验收辅助：等同用户点击发送（走真实 DeepSeek 请求与错误处理）。</summary>
    internal void StartSendForTest() => Send_Click(this, new RoutedEventArgs());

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
