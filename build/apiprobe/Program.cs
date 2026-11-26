using System;
using QuickPalette.App.Services;

class FolderJumpSmoke
{
    static void Main()
    {
        var path = FolderJumpService.GetActiveExplorerPath();
        Console.WriteLine($"资源管理器路径: {path ?? "(无)"}");

        var error = FolderJumpService.TryJump();
        Console.WriteLine(error == null ? "[✓] 跳转执行成功" : "[→] " + error);
    }
}
