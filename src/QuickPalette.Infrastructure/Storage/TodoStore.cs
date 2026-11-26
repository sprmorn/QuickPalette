namespace QuickPalette.Infrastructure.Storage;

using System.Text.Json;
using Serilog;

/// <summary>首页「待办」存储（home-todo.json）：条目列表，可勾选/删除，原子写。</summary>
public class TodoStore
{
    public sealed class TodoItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; } = string.Empty;
        public bool Done { get; set; }
        public DateTime Created { get; set; } = DateTime.Now;
    }

    private readonly string _filePath;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private readonly List<TodoItem> _items = new();

    public TodoStore(string dataDir, ILogger? logger = null)
    {
        _filePath = Path.Combine(dataDir, "home-todo.json");
        _logger = logger;
        Load();
    }

    public IReadOnlyList<TodoItem> GetItems()
    {
        lock (_gate)
        {
            return _items.ToArray();
        }
    }

    public TodoItem Add(string text)
    {
        var item = new TodoItem { Text = text.Trim() };
        lock (_gate)
        {
            _items.Insert(0, item);
        }

        Save();
        return item;
    }

    public void Toggle(string id)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item != null)
            {
                item.Done = !item.Done;
            }
        }

        Save();
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            _items.RemoveAll(i => i.Id == id);
        }

        Save();
    }

    public void Save()
    {
        try
        {
            List<TodoItem> snapshot;
            lock (_gate)
            {
                snapshot = new List<TodoItem>(_items);
            }

            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _filePath, true);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-todo.json 写入失败");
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

            var data = JsonSerializer.Deserialize<List<TodoItem>>(File.ReadAllText(_filePath));
            if (data != null)
            {
                _items.AddRange(data.Where(i => !string.IsNullOrWhiteSpace(i.Text)));
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-todo.json 读取失败，按空处理");
        }
    }
}
