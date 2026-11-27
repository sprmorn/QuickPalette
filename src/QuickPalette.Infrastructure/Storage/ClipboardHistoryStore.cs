namespace QuickPalette.Infrastructure.Storage;

using System.Text.Json;
using Serilog;

/// <summary>
/// 剪贴板历史存储（clipboard-history.json + 图片 PNG 文件）：
/// 文字/文件列表/图片三类条目，支持固定、删除、上限裁剪（固定不裁）。
/// </summary>
public class ClipboardHistoryStore
{
    public sealed class ClipboardItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>text / files / image</summary>
        public string Kind { get; set; } = "text";

        public string? Text { get; set; }

        public List<string> Files { get; set; } = new();

        /// <summary>图片条目的缩略图相对路径（历史目录下）</summary>
        public string? ImageFile { get; set; }

        public DateTime Created { get; set; } = DateTime.Now;

        /// <summary>来源程序名（如 weixin.exe），用于排除列表</summary>
        public string? Source { get; set; }

        public bool Pinned { get; set; }
    }

    private readonly string _filePath;
    private readonly string _imageDir;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private readonly List<ClipboardItem> _items = new();
    private const int MaxItems = 200;

    public ClipboardHistoryStore(string dataDir, ILogger? logger = null)
    {
        _filePath = Path.Combine(dataDir, "clipboard-history.json");
        _imageDir = Path.Combine(dataDir, "clipboard-images");
        _logger = logger;
        Load();
    }

    /// <summary>图片条目的绝对路径</summary>
    public string GetImagePath(ClipboardItem item)
        => string.IsNullOrWhiteSpace(item.ImageFile) ? string.Empty : Path.Combine(_imageDir, item.ImageFile);

    public IReadOnlyList<ClipboardItem> GetItems(string? filter = null)
    {
        lock (_gate)
        {
            IEnumerable<ClipboardItem> q = _items;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                q = q.Where(i =>
                    (i.Text?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true) ||
                    i.Files.Any(f => f.Contains(filter, StringComparison.OrdinalIgnoreCase)));
            }

            // 固定优先，再按时间倒序
            return q.OrderByDescending(i => i.Pinned).ThenByDescending(i => i.Created).ToList();
        }
    }

    /// <summary>记录一条（同内容 60 秒内去重不重复入）</summary>
    public ClipboardItem Record(string kind, string? text, List<string>? files, byte[]? imagePng, string? source)
    {
        lock (_gate)
        {
            // 同内容近期去重（避免 Ctrl+C 连敲刷屏）
            var recentDup = _items.FirstOrDefault(i =>
                i.Kind == kind && i.Created > DateTime.Now.AddSeconds(-60) &&
                (kind == "text" ? i.Text == text :
                 kind == "files" ? i.Files.SequenceEqual(files ?? new List<string>()) :
                 kind == "image"));
            if (recentDup != null && kind != "image")
            {
                recentDup.Created = DateTime.Now;
                return recentDup;
            }

            var item = new ClipboardItem
            {
                Kind = kind,
                Text = text,
                Files = files ?? new List<string>(),
                Source = source,
            };

            if (kind == "image" && imagePng != null && imagePng.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(_imageDir);
                    item.ImageFile = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.png";
                    File.WriteAllBytes(Path.Combine(_imageDir, item.ImageFile), imagePng);
                }
                catch (Exception ex)
                {
                    _logger?.Warning(ex, "clipboard image save failed");
                }
            }

            _items.Insert(0, item);
            Trim();
            Save();
            return item;
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item == null)
            {
                return;
            }

            _items.Remove(item);
            if (!string.IsNullOrWhiteSpace(item.ImageFile))
            {
                try
                {
                    File.Delete(Path.Combine(_imageDir, item.ImageFile));
                }
                catch
                {
                }
            }
        }

        Save();
    }

    public void TogglePin(string id)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item != null)
            {
                item.Pinned = !item.Pinned;
            }
        }

        Save();
    }

    public void ClearUnpinned()
    {
        lock (_gate)
        {
            var toRemove = _items.Where(i => !i.Pinned).ToList();
            foreach (var item in toRemove)
            {
                _items.Remove(item);
                if (!string.IsNullOrWhiteSpace(item.ImageFile))
                {
                    try
                    {
                        File.Delete(Path.Combine(_imageDir, item.ImageFile));
                    }
                    catch
                    {
                    }
                }
            }
        }

        Save();
    }

    private void Trim()
    {
        // 固定不裁；非固定超出上限从尾部裁
        var removable = _items.Where(i => !i.Pinned).ToList();
        var excess = removable.Count - MaxItems;
        for (var i = 0; i < excess && removable.Count > 0; i++)
        {
            var last = removable[^1];
            removable.RemoveAt(removable.Count - 1);
            _items.Remove(last);
            if (!string.IsNullOrWhiteSpace(last.ImageFile))
            {
                try
                {
                    File.Delete(Path.Combine(_imageDir, last.ImageFile));
                }
                catch
                {
                }
            }
        }
    }

    public void Save()
    {
        try
        {
            List<ClipboardItem> snapshot;
            lock (_gate)
            {
                snapshot = new List<ClipboardItem>(_items);
            }

            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _filePath, true);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "clipboard-history.json 写入失败");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var data = JsonSerializer.Deserialize<List<ClipboardItem>>(File.ReadAllText(_filePath));
            if (data != null)
            {
                _items.AddRange(data);
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "clipboard-history.json 读取失败，按空处理");
        }
    }
}
