using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using QuickPalette.App.Services;

class MultiJumpTest
{
    static IntPtr _dialog;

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

        // 找到我们的对话框并激活（模拟用户刚点过对话框）
        _dialog = FindDialog();
        Console.WriteLine($"① 找到对话框: 0x{_dialog:X} {( _dialog != IntPtr.Zero ? "[✓]" : "[✗]")}");
        SetForegroundWindow(_dialog);
        Thread.Sleep(400);

        var handle = FolderJumpService.GetActiveDialogHandle();
        Console.WriteLine($"② 抓句柄(激活后): 0x{handle:X} {(handle == _dialog ? "[✓]" : "[✗]")}");

        var wpfApp = new Application();
        wpfApp.Startup += async (_, _) =>
        {
            var win = new Window { Width = 200, Height = 100, Title = "模拟选择器" };
            win.Show();
            win.Activate();
            await System.Threading.Tasks.Task.Delay(600);

            var fg = GetForegroundWindow();
            Console.WriteLine($"③ 前台被抢: fg=0x{fg:X}（应≠对话框）");

            var err = FolderJumpService.TryJump(@"D:\Desktop\轻启", handle);
            Console.WriteLine(err == null ? "④ [✓] 带句柄跳转成功（修复生效）" : "④ [✗] " + err);

            await System.Threading.Tasks.Task.Delay(900);
            var rect = new RECT();
            GetWindowRect(_dialog, out rect);
            if (rect.Right > rect.Left)
            {
                var bmp = new Bitmap(rect.Right - rect.Left, rect.Bottom - rect.Top);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(rect.Left, rect.Top, 0, 0, bmp.Size);
                bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qp_jump_multi.png"));
                Console.WriteLine("⑤ 截图: qp_jump_multi.png");
            }

            Environment.Exit(0);
        };
        wpfApp.Run();
    }

    static IntPtr FindDialog()
    {
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var sb = new StringBuilder(128);
            GetClassName(h, sb, 128);
            if (sb.ToString() == "#32770" && IsWindowVisible(h))
            {
                var title = new StringBuilder(256);
                GetWindowText(h, title, 256);
                if (title.ToString().Contains("打开") || title.ToString().Contains("Open"))
                {
                    found = h;
                    return false;
                }
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
}
