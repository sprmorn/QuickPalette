namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;

/// <summary>
/// OCR 结果的 AI 操作窗口：默认只展示将要发送的内容与提供方，用户选择任务后再点发送。
/// 单轮、不保存历史、不自动写剪贴板；失败/取消可读；关闭窗口取消进行中的请求。
/// </summary>
public partial class AiResultWindow : Window
{
    private readonly AiChatService _service;
    private readonly string _sourceText;
    private readonly string _clippedSource;
    private readonly bool _truncated;
    private CancellationTokenSource? _requestCts;
    private bool _sending;
    private bool _closed;

    public AiResultWindow(AiChatService service, string ocrText)
    {
        _service = service;
        _sourceText = ocrText ?? string.Empty;
        _clippedSource = OcrAiPrompts.ClipOcrText(_sourceText, out _truncated);

        InitializeComponent();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        SourcePreviewBox.Text = _clippedSource;
        UpdateMeta();

        Closed += (_, _) =>
        {
            _closed = true;
            _requestCts?.Cancel();
        };
    }

    private void UpdateMeta()
    {
        var total = _sourceText.Length;
        var shown = _clippedSource.Length;
        var info = _truncated
            ? $"原文 {total} 字，超过 {OcrAiPrompts.MaxOcrChars} 字上限，仅发送前 {shown} 字"
            : $"{total} 字";
        MetaText.Text = $"将发送：OCR 文本（{info}） → DeepSeek · {_service.CurrentModel}";
        PreviewExpander.Header = _truncated
            ? $"查看将发送的 OCR 文本（已截断，仅前 {shown} 字）"
            : $"查看将发送的 OCR 文本（{total} 字）";
    }

    private OcrAiTask SelectedTask
    {
        get
        {
            if (TaskCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
                Enum.TryParse<OcrAiTask>(tag, ignoreCase: true, out var task))
            {
                return task;
            }
            return OcrAiTask.Explain;
        }
    }

    private void SetBusy(bool busy)
    {
        _sending = busy;
        SendButton.IsEnabled = !busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        TaskCombo.IsEnabled = !busy;
        ExtraBox.IsEnabled = !busy;
        if (!busy)
        {
            CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(ResultBox.Text);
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
        ResultBox.Clear();
        StatusText.Text = "正在请求 DeepSeek…";

        try
        {
            var response = await _service.CompleteOcrAsync(
                _sourceText, SelectedTask, ExtraBox.Text, cts.Token);
            if (_closed || cts != _requestCts) return;

            if (response.Success)
            {
                ResultBox.Text = response.Content;
                StatusText.Text = $"已完成 · {sw.Elapsed.TotalSeconds:0.0}s";
                CopyButton.IsEnabled = true;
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
            if (!string.IsNullOrWhiteSpace(ResultBox.Text))
            {
                Clipboard.SetText(ResultBox.Text);
                StatusText.Text = "已复制回复";
            }
        }
        catch
        {
            // 剪贴板被占用等情况：不抛到 UI
        }
    }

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
