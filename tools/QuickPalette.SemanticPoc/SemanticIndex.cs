namespace QuickPalette.SemanticPoc;

using System.Text;

/// <summary>一条已嵌入的内容块。索引与 USN 文件名索引完全独立，可由用户直接删除。</summary>
public sealed record IndexedChunk(string RelativePath, int StartLine, string Text, float[] Vector);

/// <summary>内容语义 POC 的独立索引；不包含图片、OCR、云端数据，也不接入主程序。</summary>
public sealed class SemanticIndex
{
    public string RootPath { get; init; } = string.Empty;
    public string ModelFingerprint { get; init; } = string.Empty;
    public int Dimension { get; init; }
    public List<IndexedChunk> Chunks { get; init; } = new();
}

public static class SemanticIndexStore
{
    private const int Magic = 0x31535051; // little-endian bytes "QPS1"
    private const int FormatVersion = 1;
    private const int MaxChunks = 5_000_000;

    /// <summary>与 USN 索引分离的用户级 POC 索引；删掉此文件即可完全撤销。</summary>
    public static string DefaultIndexPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuickPalette", "SemanticPoc", "index.bin");

    public static void Save(SemanticIndex index, string path)
    {
        if (index.Dimension <= 0) throw new InvalidOperationException("Index dimension must be positive.");
        if (index.Chunks.Count > MaxChunks) throw new InvalidOperationException("Too many chunks.");

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: false))
            {
                writer.Write(Magic);
                writer.Write(FormatVersion);
                writer.Write(index.RootPath ?? string.Empty);
                writer.Write(index.ModelFingerprint ?? string.Empty);
                writer.Write(index.Dimension);
                writer.Write(index.Chunks.Count);
                foreach (var chunk in index.Chunks)
                {
                    if (chunk.Vector.Length != index.Dimension)
                        throw new InvalidOperationException("Chunk vector dimension mismatch.");
                    writer.Write(chunk.RelativePath ?? string.Empty);
                    writer.Write(chunk.StartLine);
                    writer.Write(chunk.Text ?? string.Empty);
                    foreach (var value in chunk.Vector) writer.Write(value);
                }
            }
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best-effort */ }
        }
    }

    public static SemanticIndex Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
        try
        {
            if (reader.ReadInt32() != Magic) throw new InvalidDataException("不是 QuickPalette 语义 POC 索引。");
            var version = reader.ReadInt32();
            if (version != FormatVersion) throw new InvalidDataException($"不支持的索引版本：{version}。");
            var root = reader.ReadString();
            var fingerprint = reader.ReadString();
            var dimension = reader.ReadInt32();
            var count = reader.ReadInt32();
            if (dimension is <= 0 or > 16_384) throw new InvalidDataException("索引维度无效。");
            if (count is < 0 or > MaxChunks) throw new InvalidDataException("索引块数量无效。");

            var chunks = new List<IndexedChunk>(Math.Min(count, 100_000));
            for (var i = 0; i < count; i++)
            {
                var relativePath = reader.ReadString();
                var startLine = reader.ReadInt32();
                var text = reader.ReadString();
                var vector = new float[dimension];
                for (var j = 0; j < dimension; j++) vector[j] = reader.ReadSingle();
                chunks.Add(new IndexedChunk(relativePath, startLine, text, vector));
            }
            return new SemanticIndex
            {
                RootPath = root,
                ModelFingerprint = fingerprint,
                Dimension = dimension,
                Chunks = chunks
            };
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("语义 POC 索引文件被截断。", ex);
        }
    }
}
