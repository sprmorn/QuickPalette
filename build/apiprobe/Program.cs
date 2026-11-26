using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using QuickPalette.App.Services;

class FinalJumpTest
{
    [STAThread]
    static void Main()
    {
        var t = new Thread(() =>
        {
            using var dlg = new System.Windows.Forms.OpenFileDialog { InitialDirectory = @"C:\Windows", FileName = "预填.txt" };
            dlg.ShowDialog();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        Thread.Sleep(2500);

        // 走正式服务（含完整性检测/CBN/BM_CLICK 全链路）
        var error = FolderJumpService.TryJump(@"D:\Desktop\轻启");
        Console.WriteLine(error == null ? "[✓] 正式服务跳转成功" : "[✗] " + error);
        Thread.Sleep(900);

        var fg = GetForegroundWindow();
        var rect = new RECT();
        GetWindowRect(fg, out rect);
        var bmp = new Bitmap(Math.Max(2, rect.Right - rect.Left), Math.Max(2, rect.Bottom - rect.Top));
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(rect.Left, rect.Top, 0, 0, bmp.Size);
        bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qp_jump_final.png"));
        Console.WriteLine("[✓] 截图已保存 qp_jump_final.png");
        Environment.Exit(0);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
}
