namespace QuickPalette.App.Services;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>
/// 文件图标缓存：调用系统 Shell（SHGetFileInfo）按扩展名取**关联应用图标**
/// （如 .docx → WPS Word 图标、.png → 看图软件图标），带缓存；失败返回 null 由调用方回退。
/// </summary>
public static class ShellIconCache
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取路径/扩展名的系统关联图标；32px、已冻结、可跨线程</summary>
    public static ImageSource? Get(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        // 索引库路径偶带双反斜杠（如 D:\\dir\file）→ 归一化，否则 Shell 解析失败
        path = path.Trim().Replace("\\\\", "\\");
        if (path.EndsWith('\\') && path.Length > 3)
        {
            path = path.TrimEnd('\\');
        }

        // 缓存键：目录统一"目录"，文件按扩展名（同扩展名共享关联图标）
        var isDir = System.IO.Directory.Exists(path);
        var ext = System.IO.Path.GetExtension(path);
        var key = isDir || ext.Length == 0 ? "<dir>" : ext.ToLowerInvariant();

        return Cache.GetOrAdd(key, _ => Extract(path, isDir, ext.Length == 0 && !System.IO.File.Exists(path)));
    }

    private static ImageSource? Extract(string path, bool isDir, bool assumeDirectory)
    {
        try
        {
            var exists = System.IO.File.Exists(path);
            var treatAsDir = isDir || assumeDirectory;

            var flags = ShgfiIcon | ShgfiSmallIcon;
            var attr = treatAsDir ? FileAttributeDirectory : FileAttributeNormal;
            if (!exists && !isDir)
            {
                flags |= ShgfiUseFileAttributes; // 文件不在磁盘上 → 按扩展名猜关联图标
            }

            var shfi = new ShFileInfo();
            var hr = SHGetFileInfo(path, attr, ref shfi, (uint)Marshal.SizeOf<ShFileInfo>(), flags);
            if (hr == IntPtr.Zero || shfi.HIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    shfi.HIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(shfi.HIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr HIcon;
        public int Icon;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
