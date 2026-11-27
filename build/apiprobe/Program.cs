using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using QuickPalette.App.Services;
using QuickPalette.Infrastructure.Storage;

class DropWmSmoke
{
    [STAThread]
    static void Main()
    {
        var dir = Path.Combine(Path.GetTempPath(), "qp-drop-smoke");
        Directory.CreateDirectory(dir);
        var store = new ClipboardHistoryStore(dir);
        var before = store.GetItems().Count;

        var app = new Application();
        var dict = new ResourceDictionary();
        dict["BgWindow"] = new SolidColorBrush(Color.FromRgb(0x2B, 0x34, 0x46));
        dict["BgWindowBorder"] = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        dict["TextPrimary"] = new SolidColorBrush(Colors.White);
        dict["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF));
        app.Resources.MergedDictionaries.Add(dict);

        app.Startup += async (_, _) =>
        {
            try
            {
                var dock = new DropDockWindow(store, null);
                dock.Show();
                await Task.Delay(400);

                var hwnd = new System.Windows.Interop.WindowInteropHelper(dock).Handle;
                var hDrop = BuildHDrop(new[] { @"D:\测试\拖入文件.docx" });
                PostMessage(hwnd, 0x0233, hDrop, 0); // WM_DROPFILES
                await Task.Delay(400);

                var after = store.GetItems().Count;
                Console.WriteLine(after == before + 1
                    ? "[✓] WM_DROPFILES 处理链成功（新条目已入库）"
                    : $"[✗] 未入库（before={before} after={after}）");

                var last = store.GetItems()[0];
                Console.WriteLine($"  新条目: {last.Kind} {string.Join(";", last.Files)} 来源={last.Source}");
                app.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[✗] " + ex);
                app.Shutdown();
            }
        };
        app.Run();
    }

    // 构造 HDROP：DROPFILES + UTF-16 文件列表（双 null 结尾）
    static IntPtr BuildHDrop(string[] files)
    {
        var sb = new StringBuilder();
        foreach (var f in files)
        {
            sb.Append(f).Append('\0');
        }

        sb.Append('\0');
        var fileBytes = Encoding.Unicode.GetBytes(sb.ToString());
        var total = 20 + fileBytes.Length; // DROPFILES=20 字节
        var hMem = GlobalAlloc(0x0002 /*GMEM_MOVEABLE*/, (uint)total);
        var ptr = GlobalLock(hMem);
        try
        {
            // DROPFILES { DWORD pFiles=20; POINT pt(0,0); BOOL fNC=0; BOOL fWide=1; }
            Marshal.WriteInt32(ptr, 0, 20);
            Marshal.WriteInt32(ptr, 4, 0);
            Marshal.WriteInt32(ptr, 8, 0);
            Marshal.WriteInt32(ptr, 12, 0);
            Marshal.WriteInt32(ptr, 16, 1); // fWide
            Marshal.Copy(fileBytes, 0, ptr + 20, fileBytes.Length);
        }
        finally
        {
            GlobalUnlock(hMem);
        }

        return hMem;
    }

    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint uFlags, uint dwBytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
