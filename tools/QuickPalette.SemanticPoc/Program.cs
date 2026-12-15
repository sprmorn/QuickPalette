namespace QuickPalette.SemanticPoc;

using System.Diagnostics;
using System.Text;

internal static class Program
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--index", "--limit", "--max-file-kb", "--chunk-chars", "--overlap", "--ext",
        "--top", "--model", "--vocab", "--threads", "--batch", "--max-seq",
        "--files", "--lang", "--workdir"
    };

    private static readonly HashSet<string> FlagOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--keep", "--help"
    };

    private sealed class ParsedArgs
    {
        public List<string> Positionals { get; } = new();
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
            {
                PrintHelp();
                return 0;
            }

            var command = args[0].ToLowerInvariant();
            var parsed = Parse(args.Skip(1).ToArray());
            if (parsed.Flags.Contains("--help"))
            {
                PrintHelp();
                return 0;
            }
            return command switch
            {
                "index" => await IndexAsync(parsed),
                "search" => await SearchAsync(parsed),
                "benchmark" => await BenchmarkAsync(parsed),
                _ => Unknown(command)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                      or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine("错误：" + ex.Message);
            return 1;
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine("未知命令：" + command);
        PrintHelp();
        return 2;
    }

    private static ParsedArgs Parse(string[] args)
    {
        var parsed = new ParsedArgs();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                parsed.Positionals.Add(arg);
                continue;
            }
            if (FlagOptions.Contains(arg))
            {
                parsed.Flags.Add(arg);
                continue;
            }
            if (!ValueOptions.Contains(arg))
                throw new ArgumentException("未知选项：" + arg);
            if (i + 1 >= args.Length) throw new ArgumentException("选项缺少值：" + arg);
            parsed.Values[arg] = args[++i];
        }
        return parsed;
    }

    private static string Value(ParsedArgs parsed, string name, string fallback)
        => parsed.Values.TryGetValue(name, out var value) ? value : fallback;

    private static int IntValue(ParsedArgs parsed, string name, int fallback)
    {
        if (!parsed.Values.TryGetValue(name, out var raw)) return fallback;
        if (!int.TryParse(raw, out var value)) throw new ArgumentException($"选项 {name} 不是整数：{raw}");
        return value;
    }

    private static LocalEmbedder CreateEmbedder(ParsedArgs parsed)
    {
        parsed.Values.TryGetValue("--model", out var model);
        parsed.Values.TryGetValue("--vocab", out var vocab);
        return LocalEmbedder.Create(
            model, vocab,
            IntValue(parsed, "--threads", 2),
            IntValue(parsed, "--batch", 16),
            IntValue(parsed, "--max-seq", 256));
    }

    private static string IndexPath(ParsedArgs parsed)
        => Value(parsed, "--index", SemanticIndexStore.DefaultIndexPath);

    private static async Task<int> IndexAsync(ParsedArgs parsed)
    {
        if (parsed.Positionals.Count == 0) throw new ArgumentException("用法：index <文件夹> [选项]");
        var root = parsed.Positionals[0];
        var ext = TextCorpus.DefaultExtensions;
        if (parsed.Values.TryGetValue("--ext", out var extRaw))
        {
            var parsedExt = extRaw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (parsedExt.Count == 0) throw new ArgumentException("--ext 为空");
            ext = parsedExt;
        }

        var options = new IndexBuildOptions
        {
            Limit = Math.Max(0, IntValue(parsed, "--limit", 5000)),
            MaxFileBytes = Math.Max(1, IntValue(parsed, "--max-file-kb", 512)) * 1024L,
            ChunkChars = Math.Max(100, IntValue(parsed, "--chunk-chars", 700)),
            OverlapChars = Math.Max(0, IntValue(parsed, "--overlap", 100)),
            Extensions = ext
        };
        var indexPath = IndexPath(parsed);
        using var embedder = CreateEmbedder(parsed);
        Console.WriteLine($"embedding model: {embedder.ModelPath} (local ONNX, dim={embedder.Dimension})");
        Console.WriteLine($"index root: {Path.GetFullPath(root)}");
        Console.WriteLine($"index file: {Path.GetFullPath(indexPath)}");
        var stopwatch = Stopwatch.StartNew();
        var (index, stats) = await TextCorpus.BuildIndexAsync(embedder, root, options);
        var save = Stopwatch.StartNew();
        SemanticIndexStore.Save(index, indexPath);
        save.Stop();
        stopwatch.Stop();
        var bytes = new FileInfo(indexPath).Length;
        Console.WriteLine($"files: discovered={stats.FilesDiscovered} indexed={stats.FilesIndexed} skipped={stats.FilesSkipped}");
        Console.WriteLine($"chunks={stats.Chunks} chars={stats.Characters} dimension={index.Dimension}");
        Console.WriteLine($"time: scan={stats.ScanElapsed.TotalSeconds:F2}s embed={stats.EmbedElapsed.TotalSeconds:F2}s save={save.Elapsed.TotalSeconds:F2}s total={stopwatch.Elapsed.TotalSeconds:F2}s");
        if (stats.EmbedElapsed.TotalSeconds > 0)
            Console.WriteLine($"throughput: {stats.Chunks / stats.EmbedElapsed.TotalSeconds:F1} chunks/s (embedding phase only)");
        Console.WriteLine($"index size: {bytes / 1024.0 / 1024.0:F2} MiB ({bytes / Math.Max(1, stats.Chunks) / 1024.0:F2} KiB/chunk)");
        Console.WriteLine($"model fingerprint: {index.ModelFingerprint[..16]}…");
        Console.WriteLine("提示：该文件是独立 POC 索引，删除它即可完全撤销，不影响 USN 文件索引。");
        return 0;
    }

    private static async Task<int> SearchAsync(ParsedArgs parsed)
    {
        var query = string.Join(" ", parsed.Positionals).Trim();
        if (query.Length == 0) throw new ArgumentException("用法：search <查询词> [选项]");
        var indexPath = IndexPath(parsed);
        var index = SemanticIndexStore.Load(indexPath);
        using var embedder = CreateEmbedder(parsed);
        if (!string.Equals(index.ModelFingerprint, embedder.ModelFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("索引与当前 ONNX 模型指纹不一致，请用同一模型重建索引。");

        var topK = Math.Clamp(IntValue(parsed, "--top", 5), 1, 50);
        var sw = Stopwatch.StartNew();
        var queryVector = await embedder.EmbedAsync(query);
        var swEmbed = sw.Elapsed.TotalMilliseconds;
        var ranked = index.Chunks
            .Select((chunk, position) => (Chunk: chunk, Score: Dot(queryVector, chunk.Vector), Position: position))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Position)
            .Take(topK)
            .ToList();
        sw.Stop();

        Console.WriteLine($"query: {query}");
        Console.WriteLine($"index: {index.RootPath} · chunks={index.Chunks.Count} · dim={index.Dimension} · model={Path.GetFileName(embedder.ModelPath)}");
        Console.WriteLine($"latency: embed+search={sw.Elapsed.TotalMilliseconds:F1}ms (embed {swEmbed:F1}ms), top={topK}, cosine similarity");
        for (var rank = 0; rank < ranked.Count; rank++)
        {
            var (chunk, score, _) = ranked[rank];
            Console.WriteLine();
            Console.WriteLine($"#{rank + 1}  {score:F4}  {chunk.RelativePath}:{chunk.StartLine}");
            var preview = chunk.Text.Replace('\n', ' ');
            if (preview.Length > 240) preview = preview[..240] + "…";
            Console.WriteLine("    " + preview);
        }
        return 0;
    }

    private static async Task<int> BenchmarkAsync(ParsedArgs parsed)
    {
        parsed.Values.TryGetValue("--workdir", out var workdir);
        var options = new BenchmarkOptions
        {
            Files = IntValue(parsed, "--files", 2000),
            TopK = IntValue(parsed, "--top", 5),
            Language = Value(parsed, "--lang", "en"),
            Keep = parsed.Flags.Contains("--keep"),
            WorkDirectory = workdir
        };
        using var embedder = CreateEmbedder(parsed);
        return await Benchmark.RunAsync(embedder, options);
    }

    private static double Dot(float[] a, float[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("轻启 · 内容语义检索可行性 POC（独立命令行，不接入主界面）");
        Console.WriteLine();
        Console.WriteLine("  index <文件夹> [--index <文件>] [--ext .cs,.md] [--limit 5000] [--max-file-kb 512]");
        Console.WriteLine("                 [--chunk-chars 700] [--overlap 100] [--model <model.onnx> --vocab <vocab.txt>]");
        Console.WriteLine("  search <查询> [--index <文件>] [--top 5]");
        Console.WriteLine("  benchmark [--files 2000] [--lang en|zh|both] [--top 5] [--keep] [--workdir <目录>]");
        Console.WriteLine();
        Console.WriteLine("共同选项：--threads 2 --batch 16 --max-seq 256 --model <path> --vocab <path>");
        Console.WriteLine("默认模型为 NuGet 资产 all-MiniLM-L6-v2（英语为主，384 维，本地 CPU ONNX，不联网）。");
        Console.WriteLine("默认索引文件：" + SemanticIndexStore.DefaultIndexPath);
        Console.WriteLine("POC 只读用户显式选择的目录内文本/code 文件；不解析 PDF/Office 正文，不做 OCR/图片语义。");
    }
}
