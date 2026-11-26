namespace QuickPalette.App.Services;

using System.IO;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 首页「最近文件」：读 Windows 最近使用记录（%APPDATA%\Microsoft\Windows\Recent 的 .lnk），
/// 解析快捷方式目标（IShellLink COM），按修改时间取最近若干——零索引依赖、即时可用。
/// </summary>
public static class RecentFiles
{
    public sealed record RecentFile(string Path, string Name, DateTime Modified);

    private static readonly string RecentDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Recent");

    /// <summary>最近 N 个文件：系统最近记录优先，空则扫常用目录（桌面/文档/下载/图片）最近修改。</summary>
    public static List<RecentFile> Get(int limit = 6)
    {
        var fromLnk = FromRecentShortcuts(limit);
        return fromLnk.Count >= limit ? fromLnk.Take(limit).ToList()
            : fromLnk.Concat(ScanCommonFolders(limit)).Take(limit).ToList();
    }

    /// <summary>从 Windows 最近记录（.lnk）解析</summary>
    private static List<RecentFile> FromRecentShortcuts(int limit)
    {
        var result = new List<RecentFile>();
        try
        {
            if (!System.IO.Directory.Exists(RecentDir))
            {
                return result;
            }

            foreach (var lnk in new DirectoryInfo(RecentDir).GetFiles("*.lnk")
                         .OrderByDescending(f => f.LastWriteTimeUtc)
                         .Take(40))
            {
                var target = ResolveShortcut(lnk.FullName);
                if (target != null && System.IO.File.Exists(target))
                {
                    result.Add(new RecentFile(target, System.IO.Path.GetFileName(target), lnk.LastWriteTime));
                    if (result.Count >= limit)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Read recent shortcuts failed");
        }

        return result;
    }

    private static readonly string[] DocExtensions =
    {
        ".docx", ".doc", ".xlsx", ".xls", ".pptx", ".ppt", ".pdf", ".txt", ".md", ".csv", ".rtf",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".mp4", ".mkv", ".mov",
    };

    /// <summary>扫描常用目录顶层最近修改的文档/图片/视频</summary>
    private static List<RecentFile> ScanCommonFolders(int limit)
    {
        var result = new List<RecentFile>();
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = new[]
            {
                Path.Combine(home, "Desktop"),
                Path.Combine(home, "Documents"),
                Path.Combine(home, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };

            foreach (var dir in candidates.Where(Directory.Exists))
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles()
                             .Where(f => DocExtensions.Contains(f.Extension.ToLowerInvariant()))
                             .OrderByDescending(f => f.LastWriteTimeUtc)
                             .Take(4))
                {
                    result.Add(new RecentFile(file.FullName, file.Name, file.LastWriteTime));
                }
            }

            return result
                .OrderByDescending(f => f.Modified)
                .Take(limit)
                .ToList();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Scan common folders failed");
        }

        return result;
    }

    /// <summary>解析 .lnk 目标路径：优先 Shell.Application IDispatch（CsWinRT 兼容），
    /// 回退二进制解析（MS-SHLLINK 的 LinkInfo.LocalBasePath）。</summary>
    private static string? ResolveShortcut(string lnkPath)
    {
        var path = ResolveViaShellCom(lnkPath);
        return !string.IsNullOrWhiteSpace(path) ? path : ResolveBinary(lnkPath);
    }

    /// <summary>Shell.Application.Namespace(dir).ParseName(file).GetLink.Target.Path</summary>
    private static string? ResolveViaShellCom(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
            {
                return null;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            var dir = System.IO.Path.GetDirectoryName(lnkPath) ?? string.Empty;
            var name = System.IO.Path.GetFileName(lnkPath);
            dynamic folder = shell.Namespace(dir);
            if (folder == null)
            {
                return null;
            }

            dynamic item = folder.ParseName(name);
            if (item == null)
            {
                return null;
            }

            dynamic link = item.GetLink;
            if (link == null)
            {
                return null;
            }

            string target = link.Target.Path;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>二进制解析 MS-SHLLINK：读 LinkInfo 的 LocalBasePath + CommonPathSuffix</summary>
    private static string? ResolveBinary(string lnkPath)
    {
        try
        {
            var bytes = System.IO.File.ReadAllBytes(lnkPath);
            if (bytes.Length < 0x4C)
            {
                return null;
            }

            var flags = BitConverter.ToInt32(bytes, 0x14);
            var hasLinkInfo = (flags & 0x02) != 0;
            if (!hasLinkInfo)
            {
                return null;
            }

            var linkInfoOffset = 0x4C; // 标准头部后紧跟 LinkInfo（未含额外数据时）
            var linkInfoSize = BitConverter.ToInt32(bytes, linkInfoOffset);
            if (linkInfoSize <= 0 || linkInfoOffset + linkInfoSize > bytes.Length)
            {
                return null;
            }

            var headerSize = BitConverter.ToInt32(bytes, linkInfoOffset + 4);
            var basePathOffset = BitConverter.ToInt32(bytes, linkInfoOffset + 16);
            var suffixOffset = BitConverter.ToInt32(bytes, linkInfoOffset + 24);

            string local = ReadAnsiZ(bytes, linkInfoOffset + basePathOffset);
            string suffix = ReadAnsiZ(bytes, linkInfoOffset + suffixOffset);
            var full = local + suffix;
            return string.IsNullOrWhiteSpace(full) ? null : full;
        }
        catch
        {
            return null;
        }
    }

    private static string ReadAnsiZ(byte[] bytes, int offset)
    {
        if (offset < 0 || offset >= bytes.Length)
        {
            return string.Empty;
        }

        var end = offset;
        while (end < bytes.Length && bytes[end] != 0)
        {
            end++;
        }

        return System.Text.Encoding.Default.GetString(bytes, offset, end - offset);
    }
}
