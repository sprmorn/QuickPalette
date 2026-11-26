namespace QuickPalette.Infrastructure.Storage;

using System.Text.Json;
using Serilog;

/// <summary>
/// 首页「倒计时」存储（home-countdown.json）：
/// 内置固定日期节日（元旦/劳动节/国庆/圣诞）+ 用户自定义事件，显示"距 X 天"。
/// </summary>
public class CountdownStore
{
    public sealed class CountdownItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;

        /// <summary>每月日（1-12）</summary>
        public int Month { get; set; } = 1;

        /// <summary>日（1-31）</summary>
        public int Day { get; set; } = 1;

        /// <summary>true=每年重复；false=一次性（含目标年）</summary>
        public bool Yearly { get; set; } = true;

        /// <summary>一次性事件的年份（Yearly=false 时有效）</summary>
        public int Year { get; set; } = DateTime.Now.Year;
    }

    private readonly string _filePath;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private readonly List<CountdownItem> _items = new();

    public CountdownStore(string dataDir, ILogger? logger = null)
    {
        _filePath = Path.Combine(dataDir, "home-countdown.json");
        _logger = logger;
        Load();
    }

    public IReadOnlyList<CountdownItem> GetItems()
    {
        lock (_gate)
        {
            return _items.ToArray();
        }
    }

    public void Add(CountdownItem item)
    {
        lock (_gate)
        {
            _items.Add(item);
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

    /// <summary>距目标日期的天数（今天=0，未来为正；已过=null）</summary>
    public static int? DaysUntil(CountdownItem item, DateTime now)
    {
        var today = now.Date;
        var target = item.Yearly
            ? new DateTime(today.Year, item.Month, item.Day)
            : new DateTime(item.Year, item.Month, item.Day);

        if (item.Yearly && target < today)
        {
            target = target.AddYears(1);
        }

        var days = (int)(target - today).TotalDays;
        return days >= 0 ? days : null;
    }

    public void Save()
    {
        try
        {
            List<CountdownItem> snapshot;
            lock (_gate)
            {
                snapshot = new List<CountdownItem>(_items);
            }

            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _filePath, true);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-countdown.json 写入失败");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                // 首次：内置固定日期节日（不含春节等浮动节日，避免每年维护）
                _items.AddRange(new[]
                {
                    new CountdownItem { Name = "元旦", Month = 1, Day = 1 },
                    new CountdownItem { Name = "劳动节", Month = 5, Day = 1 },
                    new CountdownItem { Name = "国庆节", Month = 10, Day = 1 },
                    new CountdownItem { Name = "圣诞节", Month = 12, Day = 25 },
                });
                return;
            }

            var data = JsonSerializer.Deserialize<List<CountdownItem>>(File.ReadAllText(_filePath));
            if (data != null)
            {
                _items.AddRange(data.Where(i => !string.IsNullOrWhiteSpace(i.Name)));
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "home-countdown.json 读取失败，按空处理");
        }
    }
}
