namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.AI;
using QuickPalette.AI.Prompts;
using QuickPalette.App.Screenshot;

/// <summary>
/// 截图 AI 看图：单图、单轮、显式发送；打开前本机已压成 JPEG 并展示缩略图。
/// 默认不发原图；只有点击「发送截图给 DeepSeek」才调用 DeepSeek deepseek-flash（V4.1 Flash 原生多模态）。
/// </summary>
public partial class AiVisionWindow : Window
{
    private readonly AiVisionService _service;
    private readonly PreparedVisionImage _image;
    private bool _sending;
    private bool _closed;
    private CancellationTokenSource? _requestCts;
    private string _lastMarkdown = string.Empty;

    public AiVisionWindow(AiVisionService service, PreparedVisionImage image)
    {
        _service = service;
        _image = image;
        InitializeComponent();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        ConfigureTasks();
        TaskCombo.SelectionChanged += TaskCombo_SelectionChanged;
        QuestionBox.TextChanged += (_, _) => UpdateControls();
        ImagePreview.Source = image.Preview;
        var model = service.CurrentModel;
        ImageMetaText.Text = $"将发送给 DeepSeek 视觉 · {model} · {image.Width}×{image.Height} JPEG · {image.JpegBytes.Length / 1024.0:F0} KB" +
                             (image.Resized ? " · 已缩小（原截图更大）" : string.Empty);
        UpdateControls();
        Closed += (_, _) =>
        {
            _closed = true;
            _requestCts?.Cancel();
        };
    }

    private void ConfigureTasks()
    {
        TaskCombo.Items.Add(new ComboBoxItem { Content = "解释截图内容", Tag = nameof(VisionAiTask.Explain) });
        TaskCombo.Items.Add(new ComboBoxItem { Content = "提取表格为 Markdown", Tag = nameof(VisionAiTask.TableToMarkdown) });
        TaskCombo.Items.Add(new ComboBoxItem { Content = "翻译界面文字成中文", Tag = nameof(VisionAiTask.TranslateZh) });
        TaskCombo.Items.Add(new ComboBoxItem { Content = "自由提问", Tag = nameof(VisionAiTask.Ask) });
        TaskCombo.SelectedIndex = 0;
    }

    private VisionAiTask SelectedTask =>
        TaskCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
        Enum.TryParse<VisionAiTask>(tag, out var task) ? task : VisionAiTask.Explain;

    private void TaskCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        QuestionPanel.Visibility = SelectedTask == VisionAiTask.Ask ? Visibility.Visible : Visibility.Collapsed;
        UpdateControls();
    }

    private void UpdateControls()
    {
        if (SendButton is null) return;
        SendButton.IsEnabled = !_sending &&
                               (SelectedTask != VisionAiTask.Ask || !string.IsNullOrWhiteSpace(QuestionBox.Text));
        QuestionBox.IsEnabled = !_sending;
        TaskCombo.IsEnabled = !_sending;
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
        if (_sending) return;
        var task = SelectedTask;
        var question = QuestionBox.Text.Trim();
        if (task == VisionAiTask.Ask && question.Length == 0) return;

        _requestCts?.Dispose();
        var cts = new CancellationTokenSource();
        _requestCts = cts;
        _sending = true;
        UpdateControls();
        ClearResult();
        StatusText.Text = "正在请求 DeepSeek 视觉…";

        try
        {
            var response = await _service.CompleteVisionAsync(
                _image.JpegBytes, task, task == VisionAiTask.Ask ? question : null, cts.Token);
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
