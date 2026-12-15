namespace QuickPalette.SemanticPoc;

using System.Diagnostics;
using System.Text;

public sealed record IndexBuildOptions
{
    public int Limit { get; init; } = 5000;
    public long MaxFileBytes { get; init; } = 512 * 1024;
    public int ChunkChars { get; init; } = 700;
    public int OverlapChars { get; init; } = 100;
    public IReadOnlySet<string> Extensions { get; init; } = TextCorpus.DefaultExtensions;
    public IReadOnlySet<string> ExcludedDirectories { get; init; } = TextCorpus.DefaultExcludedDirectories;
}

public sealed record IndexBuildStats(
    int FilesDiscovered,
    int FilesIndexed,
    int FilesSkipped,
    int Chunks,
    long Characters,
    TimeSpan ScanElapsed,
    TimeSpan EmbedElapsed);

public sealed record TextChunk(int StartLine, string Text);

/// <summary>
/// 仅文本/code 的文本抽取、分块和嵌入。明确不做 OCR、PDF/Office 正文解析、图片语义。
/// 只处理用户显式给出的根目录和允许扩展名；跳过 bin/obj/node_modules 等噪声目录。
/// </summary>
public static class TextCorpus
{
    public static readonly IReadOnlySet<string> DefaultExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".cs", ".ts", ".tsx", ".js", ".jsx", ".json", ".xml", ".xaml",
        ".yml", ".yaml", ".ps1", ".py", ".java", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".sql",
        ".html", ".htm", ".css", ".log", ".ini", ".conf", ".toml", ".sh", ".bat", ".cmd"
    };

    public static readonly IReadOnlySet<string> DefaultExcludedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", "bin", "obj", "node_modules", "dist", "packages", "target", ".venv"
    };

    public static IReadOnlyList<string> EnumerateFiles(
        string root,
        IReadOnlySet<string> extensions,
        IReadOnlySet<string> excludedDirectories,
        int limit)
    {
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot)) throw new DirectoryNotFoundException(fullRoot);
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(fullRoot);

        while (stack.Count > 0 && (limit <= 0 || results.Count < limit))
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (limit > 0 && results.Count >= limit) break;
                FileAttributes attrs;
                try { attrs = File.GetAttributes(entry); }
                catch { continue; }
                if ((attrs & FileAttributes.ReparsePoint) != 0) continue;

                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (!excludedDirectories.Contains(Path.GetFileName(entry))) stack.Push(entry);
                    continue;
                }

                var ext = Path.GetExtension(entry);
                if (extensions.Contains(ext)) results.Add(entry);
            }
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return limit > 0 && results.Count > limit ? results.GetRange(0, limit) : results;
    }

    public static IReadOnlyList<TextChunk> ChunkText(string text, int maxChars, int overlapChars)
    {
        maxChars = Math.Max(100, maxChars);
        overlapChars = Math.Clamp(overlapChars, 0, maxChars / 2);
        text = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0) return Array.Empty<TextChunk>();
        if (text.Length <= maxChars) return new[] { new TextChunk(1, text.Trim()) };

        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lineStarts.Add(i + 1);
        }

        var chunks = new List<TextChunk>();
        var position = 0;
        while (position < text.Length)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            if (position >= text.Length) break;

            var end = Math.Min(position + maxChars, text.Length);
            if (end < text.Length)
            {
                var lowerBound = position + maxChars / 2;
                for (var j = end; j > lowerBound; j--)
                {
                    if (text[j - 1] != '\n' && text[j - 1] != '。' && text[j - 1] != '！' && text[j - 1] != '？')
                        continue;
                    end = j;
                    break;
                }
            }

            if (end <= position) end = Math.Min(position + maxChars, text.Length);
            var piece = text[position..end].Trim();
            if (piece.Length > 0)
            {
                var startLine = LineAt(lineStarts, position);
                chunks.Add(new TextChunk(startLine, piece));
            }
            if (end >= text.Length) break;
            position = Math.Max(position + 1, end - overlapChars);
        }
        return chunks;
    }

    public static async Task<(SemanticIndex Index, IndexBuildStats Stats)> BuildIndexAsync(
        LocalEmbedder embedder,
        string root,
        IndexBuildOptions options,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var fullRoot = Path.GetFullPath(root);
        var files = EnumerateFiles(fullRoot, options.Extensions, options.ExcludedDirectories, options.Limit);
        var metadata = new List<(string RelativePath, int StartLine, string Text)>();
        var texts = new List<string>();
        var indexedFiles = 0;
        var skippedFiles = 0;
        long characters = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file);
                if (info.Length > options.MaxFileBytes)
                {
                    skippedFiles++;
                    continue;
                }

                var text = await File.ReadAllTextAsync(file, ct);
                if (IsLikelyBinary(text))
                {
                    skippedFiles++;
                    continue;
                }

                var chunks = ChunkText(text, options.ChunkChars, options.OverlapChars);
                if (chunks.Count == 0)
                {
                    skippedFiles++;
                    continue;
                }

                var relative = Path.GetRelativePath(fullRoot, file);
                foreach (var chunk in chunks)
                {
                    metadata.Add((relative, chunk.StartLine, chunk.Text));
                    texts.Add(chunk.Text);
                    characters += chunk.Text.Length;
                }
                indexedFiles++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {
                skippedFiles++;
            }
        }
        var scanElapsed = sw.Elapsed;
        if (texts.Count == 0)
        {
            return (new SemanticIndex
            {
                RootPath = fullRoot,
                ModelFingerprint = embedder.ModelFingerprint,
                Dimension = embedder.Dimension
            }, new IndexBuildStats(files.Count, 0, skippedFiles, 0, 0, scanElapsed, TimeSpan.Zero));
        }

        var embedStopwatch = Stopwatch.StartNew();
        var vectors = await embedder.EmbedBatchAsync(texts, ct);
        embedStopwatch.Stop();
        if (vectors.Length != texts.Count)
            throw new InvalidOperationException("Embedding count mismatch.");

        var chunksOut = new List<IndexedChunk>(texts.Count);
        for (var i = 0; i < texts.Count; i++)
        {
            chunksOut.Add(new IndexedChunk(metadata[i].RelativePath, metadata[i].StartLine, metadata[i].Text, vectors[i]));
        }

        return (new SemanticIndex
        {
            RootPath = fullRoot,
            ModelFingerprint = embedder.ModelFingerprint,
            Dimension = embedder.Dimension,
            Chunks = chunksOut
        }, new IndexBuildStats(files.Count, indexedFiles, skippedFiles, chunksOut.Count, characters, scanElapsed, embedStopwatch.Elapsed));
    }

    private static bool IsLikelyBinary(string text)
    {
        if (text.IndexOf('\0') >= 0) return true;
        var sample = Math.Min(text.Length, 4096);
        if (sample == 0) return false;
        var control = 0;
        for (var i = 0; i < sample; i++)
        {
            var c = text[i];
            if (c < 0x20 && c is not ('\n' or '\r' or '\t')) control++;
        }
        return control * 10 > sample;
    }

    private static int LineAt(List<int> lineStarts, int position)
    {
        var lo = 0;
        var hi = lineStarts.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lineStarts[mid] <= position) lo = mid + 1;
            else hi = mid - 1;
        }
        return hi + 1;
    }
}
