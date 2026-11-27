namespace QuickPalette.App.Services;

/// <summary>
/// 剪贴板自写守卫：程序自己写剪贴板（复制回/粘贴）前调用 Suppress()，
/// 监听器扫描时消费该标记并跳过记录——防止中转站里出现"自己粘贴出的重复条目"。
/// </summary>
public static class ClipboardWriteGuard
{
    private static int _suppress;

    /// <summary>标记：下一次剪贴板变化是程序自己写的，不记录</summary>
    public static void Suppress() => Interlocked.Exchange(ref _suppress, 1);

    /// <summary>消费标记：true=应跳过本次记录</summary>
    public static bool Consume() => Interlocked.Exchange(ref _suppress, 0) == 1;
}
