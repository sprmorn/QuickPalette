namespace QuickPalette.App.Services;

/// <summary>
/// 剪贴板附件（复制即附件）：记住最近一次复制的文本/文件，
/// 唤起面板的短窗口内作为"附件"展示（Pane 式：刚复制的内容随呼出带进来）。
/// </summary>
public sealed record ClipboardAttachmentItem(string? Text, IReadOnlyList<string> Files, DateTime At)
{
    public bool IsFile => Files.Count > 0;

    /// <summary>链接类内容（链接助手同款分类）：附件条给"直达打开"</summary>
    public QuickPalette.Domain.Links.LinkSuggestion? Link
        => IsFile ? null : QuickPalette.Domain.Links.LinkClassifier.Classify(Text ?? string.Empty);

    public bool IsLink => Link != null;

    /// <summary>展示预览（文件给首个文件名；文本截断）</summary>
    public string Preview
    {
        get
        {
            if (IsFile)
            {
                var name = System.IO.Path.GetFileName(Files[0]);
                return Files.Count == 1 ? name : $"{name} 等 {Files.Count} 个文件";
            }

            var t = (Text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            return t.Length <= 60 ? t : t[..57] + "…";
        }
    }
}

public static class ClipboardAttachment
{
    private static readonly object Gate = new();
    private static readonly List<ClipboardAttachmentItem> History = new();
    private static ClipboardAttachmentItem? _latest;

    /// <summary>记录一次复制（链接助手剪贴板监听统一上报；保留最近 3 条供首页模块展示）</summary>
    public static void Record(string? text, IReadOnlyList<string>? files)
    {
        if (string.IsNullOrWhiteSpace(text) && (files == null || files.Count == 0))
        {
            return;
        }

        var item = new ClipboardAttachmentItem(
            string.IsNullOrWhiteSpace(text) ? null : text,
            files ?? Array.Empty<string>(),
            DateTime.Now);

        lock (Gate)
        {
            _latest = item;
            History.RemoveAll(h => h.Text == item.Text && h.Files.SequenceEqual(item.Files));
            History.Insert(0, item);
            if (History.Count > 3)
            {
                History.RemoveRange(3, History.Count - 3);
            }
        }
    }

    /// <summary>最近 N 条复制（首页剪贴板模块）</summary>
    public static IReadOnlyList<ClipboardAttachmentItem> GetHistory(int max)
    {
        lock (Gate)
        {
            return History.Take(max).ToArray();
        }
    }

    /// <summary>取最近附件（超过 maxAge 视为过期返回 null）</summary>
    public static ClipboardAttachmentItem? GetRecent(TimeSpan maxAge)
    {
        lock (Gate)
        {
            return _latest != null && DateTime.Now - _latest.At <= maxAge ? _latest : null;
        }
    }

    /// <summary>用户手动关闭附件条</summary>
    public static void Dismiss()
    {
        lock (Gate)
        {
            _latest = null;
        }
    }

    /// <summary>从历史移除一条（首页剪贴板模块"删除"）</summary>
    public static void Remove(ClipboardAttachmentItem item)
    {
        lock (Gate)
        {
            History.Remove(item);
            if (_latest == item)
            {
                _latest = History.Count > 0 ? History[0] : null;
            }
        }
    }
}
