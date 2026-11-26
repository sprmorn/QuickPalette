namespace QuickPalette.Infrastructure.Storage;

using System.Text.Json;
using Serilog;

/// <summary>
/// 启动器首页「已固定」存储（pinned.json）：有序应用 Id 列表，
/// 与 usage.json 同目录。调用方按需 Save() 落盘。
/// </summary>
public class PinnedStore
{
    private readonly string _filePath;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private readonly List<string> _ids = new();

    public PinnedStore(string dataDir, ILogger? logger = null)
    {
        _filePath = Path.Combine(dataDir, "pinned.json");
        _logger = logger;
        Load();
    }

    /// <summary>有序固定列表（置顶顺序即显示顺序）</summary>
    public IReadOnlyList<string> GetIds()
    {
        lock (_gate)
        {
            return _ids.ToArray();
        }
    }

    public bool IsPinned(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }

        lock (_gate)
        {
            return _ids.Contains(appId);
        }
    }

    /// <summary>切换固定；返回是否已固定</summary>
    public bool Toggle(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }

        lock (_gate)
        {
            if (_ids.Remove(appId))
            {
                return false;
            }

            _ids.Insert(0, appId);
            return true;
        }
    }

    /// <summary>置顶（已在列表则挪到最前）</summary>
    public void Pin(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return;
        }

        lock (_gate)
        {
            _ids.Remove(appId);
            _ids.Insert(0, appId);
        }
    }

    public void Unpin(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return;
        }

        lock (_gate)
        {
            _ids.Remove(appId);
        }
    }

    public void Save()
    {
        try
        {
            List<string> snapshot;
            lock (_gate)
            {
                snapshot = new List<string>(_ids);
            }

            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _filePath, true);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "pinned.json 写入失败");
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

            var data = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_filePath));
            if (data != null)
            {
                _ids.AddRange(data.Where(id => !string.IsNullOrWhiteSpace(id)));
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "pinned.json 读取失败，按空集合处理");
        }
    }
}
