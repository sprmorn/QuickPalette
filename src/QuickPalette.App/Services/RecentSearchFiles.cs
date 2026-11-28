namespace QuickPalette.App.Services;

using System.IO;
using System.Text.Json;

/// <summary>
/// 首页「最近文件」数据源（1.9.9 换血，替换旧的 Windows Recent/扫盘逻辑）：
/// 只记通过搜索框【搜索过 / 点开过】的文件——结果列表选中（搜索过）、Enter/双击启动（点开过），
/// 按时间去重排序，持久化 %APPDATA%\QuickPalette\recent-search-files.json。
/// </summary>
public static class RecentSearchFiles
{
    public sealed record Tracked(string Path, string Name, DateTime Time);

    private static readonly object Gate = new();
    private static readonly string StoreFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickPalette", "recent-search-files.json");

    private static List<Tracked> _items = new();

    static RecentSearchFiles()
    {
        Load();
    }

    /// <summary>记录一次"搜索/点开文件"（去重置顶，容量 40）</summary>
    public static void Record(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                _items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
                _items.Insert(0, new Tracked(path, System.IO.Path.GetFileName(path), DateTime.Now));
                if (_items.Count > 40)
                {
                    _items.RemoveRange(40, _items.Count - 40);
                }

                Save();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "RecentSearchFiles.Record failed");
        }
    }

    /// <summary>最近 N 个仍存在的文件（按记录时间倒序）</summary>
    public static List<Tracked> Get(int limit = 8)
    {
        lock (Gate)
        {
            return _items.Where(i => File.Exists(i.Path)).Take(limit).ToList();
        }
    }

    private static void Load()
    {
        try
        {
            if (File.Exists(StoreFile))
            {
                _items = JsonSerializer.Deserialize<List<Tracked>>(File.ReadAllText(StoreFile)) ?? new List<Tracked>();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "RecentSearchFiles.Load failed");
            _items = new List<Tracked>();
        }
    }

    private static void Save()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(StoreFile);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(StoreFile, JsonSerializer.Serialize(_items));
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "RecentSearchFiles.Save failed");
        }
    }
}
