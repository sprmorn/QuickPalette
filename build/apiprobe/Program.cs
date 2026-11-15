using System;
using System.Runtime.InteropServices;
using System.Windows;
using QuickPalette.App.Services;

class DemoModeSmoke
{
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);

    [STAThread]
    static void Main()
    {
        var app = new Application();
        app.Startup += (_, _) =>
        {
            var win = new Window { Width = 300, Height = 200, Title = "probe" };
            win.Show();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;

            DemoMode.Apply(hwnd);
            GetWindowDisplayAffinity(hwnd, out var a1);
            Console.WriteLine($"默认状态 affinity=0x{a1:X}（期望 0x11 隐形）{(a1 == 0x11 ? " [✓]" : " [✗]")}");

            DemoMode.SetVisible(true);
            GetWindowDisplayAffinity(hwnd, out var a2);
            Console.WriteLine($"演示模式 affinity=0x{a2:X}（期望 0x0 可见）{(a2 == 0 ? " [✓]" : " [✗]")}");

            DemoMode.SetVisible(false);
            GetWindowDisplayAffinity(hwnd, out var a3);
            Console.WriteLine($"恢复后 affinity=0x{a3:X}（期望 0x11 隐形）{(a3 == 0x11 ? " [✓]" : " [✗]")}");

            app.Shutdown();
        };
        app.Run();
    }
}
