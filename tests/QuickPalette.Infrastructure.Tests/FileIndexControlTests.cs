using QuickPalette.Infrastructure.FileIndex;

namespace QuickPalette.Infrastructure.Tests;

/// <summary>主进程 → 提权 FileIndexWorker 的停止标记协议。</summary>
public class FileIndexControlTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "QuickPaletteTests", "control-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* 清理失败忽略 */ }
    }

    [Fact]
    public void StopRequest_IsVisible_And_Clearable()
    {
        Assert.False(FileIndexControl.IsStopRequested(_dir));

        FileIndexControl.RequestStop(_dir);
        Assert.True(FileIndexControl.IsStopRequested(_dir));

        FileIndexControl.ClearStopRequest(_dir);
        Assert.False(FileIndexControl.IsStopRequested(_dir));
    }

    [Fact]
    public void ClearStopRequest_IsIdempotent_WhenMissing()
    {
        FileIndexControl.ClearStopRequest(_dir); // 目录/文件均不存在也不能抛
        FileIndexControl.ClearStopRequest(_dir);
        Assert.False(FileIndexControl.IsStopRequested(_dir));
    }
}
