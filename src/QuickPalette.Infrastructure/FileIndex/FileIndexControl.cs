namespace QuickPalette.Infrastructure.FileIndex;

/// <summary>
/// 主进程 → 提权 FileIndexWorker 的文件控制协议（Worker 以管理员运行，普通权限只能靠文件发信号）。
/// stop.request 存在即请求当前 Worker 正常收尾退出；主进程重新启用文件搜索时清除。
/// </summary>
public static class FileIndexControl
{
    public const string StopRequestFileName = "stop.request";

    public static string StopRequestPath(string directory) => Path.Combine(directory, StopRequestFileName);

    /// <summary>请求 Worker 退出：写停止标记（不存在则创建目录）。</summary>
    public static void RequestStop(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(StopRequestPath(directory), DateTime.UtcNow.ToString("O"));
    }

    public static bool IsStopRequested(string directory) => File.Exists(StopRequestPath(directory));

    /// <summary>重新启用时清除停止标记；已不存在静默成功。</summary>
    public static void ClearStopRequest(string directory)
    {
        try
        {
            var path = StopRequestPath(directory);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // 与 Worker 退出争用/目录未就绪：下一轮启用或轮询时再处理，不阻塞设置生效
        }
        catch (UnauthorizedAccessException)
        {
            // 同上
        }
    }
}
