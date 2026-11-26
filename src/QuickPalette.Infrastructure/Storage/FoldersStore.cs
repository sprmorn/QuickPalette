namespace QuickPalette.Infrastructure.Storage;

using System.Text.Json;
using Serilog;

/// <summary>首页「常用文件夹」存储（home-folders.json）：自选目录列表（默认桌面/下载/文档）。</summary>
public class FoldersStore
{
    private readonly string _filePath;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private readonly List<string> _folders = new();

    public FoldersStore(string dataDir, ILogger? logger = null)
    {
        _filePath = Path.Combine(dataDir, "home-folders.json");
        _logger = logger;
        Load();
    }

    public IReadOnlyList<string> GetFolders()
    {
        lock (_gate)
        {
            return _folders.ToArray();
        }
    }

    public void Add(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        lock (_gate)
        {
            if (!_folders.Contains(path))
            {
                _folders.Add(path);
            }
        }

        Save();
    }

    public void Remove(string path)
    {
        lock (_gate)
        {
            _folders.Remove(path);
        }

        Save();
    }

    public void Save()
    {
        try
        {
            List<string> snapshot;
            lock (_gate)
            {
                snapshot = new List<string>(_folders);
            }

            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _filePath, true);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-folders.json 写入失败");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                // 首次：桌面 / 下载 / 文档
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                foreach (var candidate in new[]
                {
                    Path.Combine(home, "Desktop"),
                    Path.Combine(home, "Downloads"),
                    Path.Combine(home, "Documents"),
                })
                {
                    if (Directory.Exists(candidate))
                    {
                        _folders.Add(candidate);
                    }
                }

                return;
            }

            var data = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_filePath));
            if (data != null)
            {
                _folders.AddRange(data.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)));
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-folders.json 读取失败，按空处理");
        }
    }
}
