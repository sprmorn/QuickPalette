namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QuickPalette.AI;
using QuickPalette.App.Screenshot;
using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using QuickPalette.Infrastructure.Preview;

/// <summary>
/// 第四阶段：自然语言找文件（仅本地文件元数据）。
/// 常用时间/类型/目录短语走本地规则，复杂描述才让 DeepSeek 转成 JSON 筛选条件；
/// 命中列表始终由本地 USN 索引返回。模型不生成文件名、不读内容；不支持按大小/内容搜索。
/// </summary>
public partial class AiFileSearchWindow : Window
{
    private const int MaxResults = 200;
    private static readonly string[] LocalTimeFormats =
    {
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy/M/d HH:mm", "yyyy/M/d", "yyyy-MM-dd HH:mm:ss"
    };
    private readonly AiChatService _aiChatService;
    private readonly FileSearchManager _fileSearchManager;
    private readonly IReadOnlyDictionary<string, string> _folderAliases;
    private readonly DispatcherTimer _previewFocusTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private PreviewWindow? _previewWindow;
    private CancellationTokenSource? _requestCts;
    private bool _busy;
    private bool _closed;
    private bool _autoSearchStarted;

    public AiFileSearchWindow(AiChatService aiChatService, FileSearchManager fileSearchManager, string initialQuery)
    {
        _aiChatService = aiChatService;
        _fileSearchManager = fileSearchManager;
        _folderAliases = BuildFolderAliases();
        InitializeComponent();
        _previewFocusTimer.Tick += (_, _) => CheckPreviewForeground();
        TitleIconHost.Content = ToolbarIcons.Create("nav-ai", 18);
        var q = (initialQuery ?? string.Empty).Trim();
        QueryBox.Text = q.Length > 500 ? q[..500] : q;

        Loaded += (_, _) =>
        {
            QueryBox.Focus();
            if (_autoSearchStarted || QueryBox.Text.Trim().Length == 0) return;
            _autoSearchStarted = true;
            _ = RunSearchAsync();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _previewFocusTimer.Stop();
            _requestCts?.Cancel();
            try
            {
                _previewWindow?.HidePreview();
                _previewWindow?.Close();
            }
            catch
            {
                // 窗口已释放等
            }
        };
        Deactivated += (_, _) => Dispatcher.BeginInvoke(new Action(CheckPreviewForeground));
    }

    private static IReadOnlyDictionary<string, string> BuildFolderAliases()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Add("下载", Path.Combine(home, "Downloads"));
            Add("桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Add("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Add("图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            Add("音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            Add("视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        }
        catch
        {
            // 取不到已知目录时仍可使用盘符/类型/时间筛选
        }
        return result;

        void Add(string name, string? path)
        {
            if (!string.IsNullOrWhiteSpace(path)) result[name] = path;
        }
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (!_busy) _ = RunSearchAsync();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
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

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SearchButton.IsEnabled = !busy;
        QueryBox.IsEnabled = !busy;
        FilterEditExpander.IsEnabled = !busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RunSearchAsync()
    {
        if (_busy) return;
        var raw = QueryBox.Text.Trim();
        if (raw.Length == 0)
        {
            StatusText.Text = "请输入想找的文件，例如「上周改过的 pdf 报告」。";
            QueryBox.Focus();
            return;
        }

        _requestCts?.Dispose();
        var cts = new CancellationTokenSource();
        _requestCts = cts;
        SetBusy(true);
        ClearResults();
        FilterSummaryText.Text = "筛选：正在解析…";
        StatusText.Text = "正在理解查询…";

        try
        {
            var local = FileQueryLocalParser.Parse(raw, DateTime.Now, _folderAliases);
            if (local.SizeUnsupported)
            {
                FilterSummaryText.Text = "筛选：未执行（当前索引不含文件大小）";
                StatusText.Text = "当前文件索引不包含文件大小，无法按大小筛选。请改用文件名、类型、时间或目录。";
                return;
            }

            FileMetadataQuery query;
            string mode;
            if (local.Confident && local.Query is not null)
            {
                query = local.Query;
                mode = "本地规则解析（未调用 DeepSeek）";
            }
            else
            {
                StatusText.Text = "正在让 DeepSeek 理解查询…";
                var response = await _aiChatService.CompleteFileQueryAsync(
                    raw, DateTimeOffset.Now, _folderAliases, cts.Token);
                cts.Token.ThrowIfCancellationRequested();

                if (response is { Success: true })
                {
                    var parsed = FileQueryJsonParser.Parse(response.Content);
                    if (parsed.Query is not null)
                    {
                        // 模型只收到目录别名，不收到真实用户目录；真实路径仅在本机映射。
                        query = ResolveFolderAlias(parsed.Query);
                        mode = "DeepSeek 解析";
                    }
                    else if (parsed.Unsupported)
                    {
                        FilterSummaryText.Text = "筛选：未执行（AI 判断该查询依赖不支持的元数据）";
                        StatusText.Text = "未执行搜索：" + parsed.Error;
                        return;
                    }
                    else if (local.Query is not null)
                    {
                        query = local.Query;
                        mode = "AI 未给出可用筛选，使用本地规则回退";
                    }
                    else
                    {
                        query = KeywordFallback(raw);
                        mode = "AI 解析失败，回退为文件名关键词搜索";
                    }
                }
                else if (local.Query is not null)
                {
                    query = local.Query;
                    mode = "AI 暂不可用，使用本地规则回退（" + (response?.ErrorMessage ?? "无返回") + "）";
                }
                else
                {
                    query = KeywordFallback(raw);
                    mode = "AI 暂不可用，回退为文件名关键词搜索（" + (response?.ErrorMessage ?? "无返回") + "）";
                }
            }

            if (!query.HasAnyFilter)
            {
                FilterSummaryText.Text = "筛选：没有可用条件";
                StatusText.Text = "没有可用的筛选条件，请换个说法试试。";
                return;
            }

            await ExecuteSearchAsync(query, mode, cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed)
            {
                StatusText.Text = "已取消。";
                FilterSummaryText.Text = "筛选：已取消";
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "AI file search failed");
            if (!_closed) StatusText.Text = "搜索失败：" + ex.Message;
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

    private async Task ExecuteSearchAsync(FileMetadataQuery query, string mode, CancellationToken ct)
    {
        FilterSummaryText.Text = "筛选：" + DescribeQuery(query);
        LoadFilterEditor(query);
        var engine = _fileSearchManager.Engine;
        if (engine.Count == 0)
        {
            StatusText.Text = mode + " · 本地文件索引尚未就绪（" + _fileSearchManager.Status + "）";
            return;
        }

        StatusText.Text = mode + " · 正在本地搜索…";
        var hits = await Task.Run(() => engine.SearchMetadata(query, MaxResults, ct), ct);
        ct.ThrowIfCancellationRequested();
        RenderResults(hits);
        StatusText.Text = hits.Count == 0
            ? mode + " · 没有找到匹配文件"
            : mode + " · 找到 " + hits.Count + " 条" +
              (hits.Count >= MaxResults ? $"（显示前 {MaxResults} 条）" : string.Empty);
        if (hits.Count == 0) AddEmptyHint();
    }

    /// <summary>模型/本地解析完成后，把条件回填到可编辑区域，用户可在不重新组织语言的情况下纠正。</summary>
    private void LoadFilterEditor(FileMetadataQuery query)
    {
        EditKeywordsBox.Text = string.Join(" ", query.NameKeywords);
        EditExtensionsBox.Text = string.Join(", ", query.Extensions);
        EditAfterBox.Text = query.ModifiedAfterUtc is { } after
            ? after.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;
        EditBeforeBox.Text = query.ModifiedBeforeUtc is { } before
            ? before.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;
        EditPathBox.Text = query.PathContains ?? string.Empty;
        EditDirsOnlyCheck.IsChecked = query.DirectoriesOnly;
        EditAllKeywordsCheck.IsChecked = query.MatchAllNameKeywords;
    }

    private void ApplyFilter_Click(object sender, RoutedEventArgs e) => _ = ApplyEditedFiltersAsync();

    private async Task ApplyEditedFiltersAsync()
    {
        if (_busy) return;
        var error = TryBuildEditedQuery(out var query);
        if (error is not null)
        {
            StatusText.Text = "筛选条件无效：" + error;
            return;
        }

        _requestCts?.Dispose();
        var cts = new CancellationTokenSource();
        _requestCts = cts;
        SetBusy(true);
        ClearResults();
        FilterEditExpander.IsExpanded = false;
        try
        {
            await ExecuteSearchAsync(query!, "手动调整筛选条件", cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed) StatusText.Text = "已取消。";
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Edited AI file filter search failed");
            if (!_closed) StatusText.Text = "搜索失败：" + ex.Message;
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

    private string? TryBuildEditedQuery(out FileMetadataQuery? query)
    {
        query = null;
        var keywords = EditKeywordsBox.Text
            .Split(new[] { ',', '，', ';', '；', '、', ' ', '\t', '\n', '\r' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => k.Trim())
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var extensions = new List<string>();
        foreach (var raw in EditExtensionsBox.Text.Split(
                     new[] { ',', '，', ';', '；', ' ', '\t', '\n', '\r' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ext = raw.Trim().ToLowerInvariant();
            if (ext.StartsWith("*.", StringComparison.Ordinal)) ext = ext[1..];
            if (!ext.StartsWith('.')) ext = "." + ext;
            if (ext.Length is < 2 or > 17 ||
                ext.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or '+')) ||
                ext.Skip(1).All(ch => ch == '.'))
            {
                return "类型无效：" + raw + "（示例：.pdf, .docx）";
            }
            if (!extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) extensions.Add(ext);
        }

        if (!TryParseLocalBound(EditAfterBox.Text, out var afterUtc))
            return "修改时间起无法识别（示例：2026-12-07 00:00）";
        if (!TryParseLocalBound(EditBeforeBox.Text, out var beforeUtc))
            return "修改时间止无法识别（示例：2026-12-14 00:00）";
        if (afterUtc is not null && beforeUtc is not null && afterUtc >= beforeUtc)
            return "修改时间起必须早于止时间";
        if (EditDirsOnlyCheck.IsChecked == true && extensions.Count > 0)
            return "“仅文件夹”和类型条件不能同时使用，请去掉其中一个";

        var path = EditPathBox.Text.Trim();
        if (path.Length > 500) return "路径条件过长";
        query = new FileMetadataQuery
        {
            NameKeywords = keywords,
            MatchAllNameKeywords = EditAllKeywordsCheck.IsChecked == true,
            Extensions = extensions.Take(20).ToList(),
            ModifiedAfterUtc = afterUtc,
            ModifiedBeforeUtc = beforeUtc,
            PathContains = path.Length == 0 ? null : path,
            DirectoriesOnly = EditDirsOnlyCheck.IsChecked == true
        };
        return query.HasAnyFilter ? null : "至少保留一个筛选条件（关键词、类型、时间、路径或仅文件夹）";
    }

    private static bool TryParseLocalBound(string text, out DateTime? utc)
    {
        utc = null;
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0) return true;
        DateTime local;
        if (!DateTime.TryParseExact(raw, LocalTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out local))
        {
            if (!DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out local))
                return false;
        }
        if (local.Kind == DateTimeKind.Utc) utc = local;
        else
        {
            if (local.Kind == DateTimeKind.Unspecified)
                local = DateTime.SpecifyKind(local, DateTimeKind.Local);
            utc = local.ToUniversalTime();
        }
        return true;
    }

    private static FileMetadataQuery KeywordFallback(string raw)
        => new() { NameKeywords = new[] { raw.Length > 60 ? raw[..60] : raw } };

    private FileMetadataQuery ResolveFolderAlias(FileMetadataQuery query)
    {
        if (query.PathContains is { Length: > 0 } alias &&
            _folderAliases.TryGetValue(alias.Trim(), out var mapped))
        {
            return query with { PathContains = mapped };
        }
        return query;
    }

    /// <summary>截图验收钩子用：用合成索引结果渲染列表，不发起网络请求、不读取真实文件。</summary>
    internal void ShowPreviewForTest(
        string query, IReadOnlyList<FileHit> hits, string filterSummary, string status,
        FileMetadataQuery? filter = null, bool expandEditor = false)
    {
        QueryBox.Text = query;
        FilterSummaryText.Text = filterSummary;
        StatusText.Text = status;
        if (filter is not null) LoadFilterEditor(filter);
        FilterEditExpander.IsExpanded = expandEditor;
        RenderResults(hits);
    }

    private static string DescribeQuery(FileMetadataQuery query)
    {
        var parts = new List<string>();
        if (query.NameKeywords.Count == 1)
        {
            parts.Add("文件名含「" + query.NameKeywords[0] + "」");
        }
        else if (query.NameKeywords.Count > 1)
        {
            if (query.MatchAllNameKeywords)
                parts.Add("文件名含「" + string.Join("」且「", query.NameKeywords) + "」");
            else
                parts.Add($"文件名关键词（至少命中 {Math.Max(1, query.NameKeywords.Count - 1)} 个，命中越多越靠前）：" +
                          string.Join(" / ", query.NameKeywords));
        }
        if (query.Extensions.Count > 0)
            parts.Add("类型 " + string.Join(" / ", query.Extensions.Select(e => e.TrimStart('.').ToUpperInvariant())));
        if (query.ModifiedAfterUtc is { } after)
            parts.Add("修改时间 ≥ " + after.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        if (query.ModifiedBeforeUtc is { } before)
            parts.Add("修改时间 < " + before.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        if (!string.IsNullOrWhiteSpace(query.PathContains))
            parts.Add("路径含「" + query.PathContains + "」");
        if (query.DirectoriesOnly) parts.Add("仅文件夹");
        return parts.Count == 0 ? "无" : string.Join(" · ", parts);
    }

    private void ClearResults()
    {
        HidePreviewWindow();
        ResultsHost.Children.Clear();
    }

    private void HidePreviewWindow()
    {
        _previewFocusTimer.Stop();
        _previewWindow?.HidePreview();
    }

    /// <summary>
    /// 复用主界面同一套 PreviewWindow：单击文档结果在文件搜索窗旁显示预览，
    /// 与主面板一样支持文本/Office/PDF（系统处理器优先，失败回落文本抽取）。
    /// </summary>
    private void ShowPreviewForHit(FileEntry entry)
    {
        try
        {
            if (entry.IsDirectory)
            {
                HidePreviewWindow();
                return;
            }
            var ext = Path.GetExtension(entry.Path);
            if (!DocumentTextExtractor.IsSupported(ext) && PreviewHandlerResolver.Shared.Find(ext) is null)
            {
                HidePreviewWindow();
                return;
            }
            if (_previewWindow is null)
            {
                _previewWindow = new PreviewWindow();
                _previewWindow.SetDeactivatedHandler(() => Dispatcher.BeginInvoke(new Action(CheckPreviewForeground)));
            }
            _previewWindow.ShowPreview(entry.Path, entry.Name, TypeLabelFor(entry.Path), this);
            if (!_previewFocusTimer.IsEnabled) _previewFocusTimer.Start();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "AI file search preview failed");
        }
    }

    private static string TypeLabelFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".pdf" => "PDF",
        ".md" or ".markdown" => "Markdown",
        ".docx" => "Word",
        ".xlsx" => "Excel",
        ".pptx" => "PPT",
        ".txt" => "文本",
        ".log" => "日志",
        ".csv" => "CSV",
        _ => Path.GetExtension(path).TrimStart('.').ToUpperInvariant()
    };

    /// <summary>
    /// AI 找文件窗口的预览失焦收起：不能只看 WPF IsActive/顶层句柄。
    /// WPS 表格等 LocalServer 预览处理器会把 et.exe 的 XLMAIN 顶层窗口置前，
    /// 以为“切到外部程序”会在加载瞬间把预览隐藏（用户看到闪一下）。
    /// 这里把本进程窗口、PreviewHost 以及已知 Office/WPS 预览宿主视为仍在预览上下文；
    /// 其他前台应用（Chrome/资源管理器等）才收起预览。定时器兜底处理
    /// “预览窗口从未成为 WPF IsActive、前台后来直接切到别的程序”的情况。
    /// </summary>
    private void CheckPreviewForeground()
    {
        if (_closed || _previewWindow is null || !_previewWindow.IsVisible)
        {
            _previewFocusTimer.Stop();
            return;
        }
        if (IsActive || _previewWindow.IsActive) return;
        var root = GetForegroundRoot();
        if (root == IntPtr.Zero) return;
        if (IsPreviewOwnedForeground(root)) return;
        _previewFocusTimer.Stop();
        _previewWindow.HidePreview();
    }

    private bool IsPreviewOwnedForeground(IntPtr root)
    {
        if (root == new WindowInteropHelper(this).Handle) return true;
        if (_previewWindow is not null && root == new WindowInteropHelper(_previewWindow).Handle) return true;
        try
        {
            GetWindowThreadProcessId(root, out var pid);
            if (pid == 0) return false;
            if (pid == (uint)Environment.ProcessId) return true;
            var processName = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
            return PreviewRelatedProcessNames.Contains(processName);
        }
        catch
        {
            return false;
        }
    }

    private static readonly HashSet<string> PreviewRelatedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // 本项目的预览宿主；系统 Office/WPS 预览器 LocalServer 顶层窗口（如 et.exe 的 XLMAIN）。
        "QuickPalette.PreviewHost", "QuickPalette.PreviewHost32", "prevhost",
        "et", "wps", "wpp", "winword", "excel", "powerpnt"
    };

    private static IntPtr GetForegroundRoot()
    {
        var foreground = GetForegroundWindow();
        return foreground == IntPtr.Zero ? IntPtr.Zero : GetAncestor(foreground, 2);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    /// <summary>截图验收钩子用：模拟单击某条合成结果，显示真实的预览窗口。</summary>
    internal void ShowPreviewForTest(FileEntry entry) => ShowPreviewForHit(entry);

    internal PreviewWindow? PreviewWindowForTest => _previewWindow;

    private void AddEmptyHint()
    {
        ResultsHost.Children.Add(new TextBlock
        {
            Text = "没有找到匹配文件。\n可以试试放宽时间范围、减少文件名关键词，或换个说法（例如「上周改过的 pdf 报告」）。",
            Foreground = (Brush)FindResource("TextSecondary"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(8, 14, 8, 8),
            LineHeight = 20
        });
    }

    private void RenderResults(IReadOnlyList<FileHit> hits)
    {
        ClearResults();
        if (hits.Count == 0) return;

        var secondary = (Brush)FindResource("TextSecondary");
        var rowBrush = (Brush)FindResource("ChipBgBrush");
        var hover = (Brush)FindResource("HoverBrush");

        foreach (var hit in hits)
        {
            var entry = hit.Entry;
            var path = entry.Path;
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            var modified = entry.Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

            var name = new TextBlock
            {
                Text = entry.Name,
                Foreground = (Brush)FindResource("TextPrimary"),
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var meta = new TextBlock
            {
                Text = folder + " · " + modified,
                Foreground = secondary,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            };
            var content = new StackPanel();
            content.Children.Add(name);
            content.Children.Add(meta);

            var row = new Border
            {
                Background = rowBrush,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand,
                Child = content,
                ToolTip = path
            };
            row.MouseEnter += (_, _) => row.Background = hover;
            row.MouseLeave += (_, _) => row.Background = rowBrush;
            row.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 1)
                {
                    ShowPreviewForHit(entry);
                    return;
                }
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    OpenPath(path);
                }
            };

            var menu = new ContextMenu();
            var open = new MenuItem { Header = "打开" };
            open.Click += (_, _) => OpenPath(path);
            menu.Items.Add(open);
            var reveal = new MenuItem { Header = "打开所在文件夹" };
            reveal.Click += (_, _) => RevealPath(path);
            menu.Items.Add(reveal);
            row.ContextMenu = menu;

            ResultsHost.Children.Add(row);
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                StatusText.Text = "文件不存在或已被移动：" + path;
                return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Open AI file search result failed");
            StatusText.Text = "打开失败：" + ex.Message;
        }
    }

    private void RevealPath(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                StatusText.Text = "文件不存在或已被移动：" + path;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Reveal AI file search result failed");
            StatusText.Text = "打开所在文件夹失败：" + ex.Message;
        }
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
