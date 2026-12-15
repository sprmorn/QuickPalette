namespace QuickPalette.SemanticPoc;

using System.Security.Cryptography;
using SurrealForge.Vector.Onnx;

/// <summary>
/// 本地 ONNX Embedding 包装：模型与 vocab 从 NuGet 资产或显式路径读取；
/// 不访问网络、不调用云端模型。默认资产为 all-MiniLM-L6-v2（英语为主）。
/// </summary>
public sealed class LocalEmbedder : IDisposable
{
    private readonly OnnxVectorEncoder _encoder;

    private LocalEmbedder(OnnxVectorEncoder encoder, string modelPath, string vocabPath, string fingerprint)
    {
        _encoder = encoder;
        ModelPath = modelPath;
        VocabPath = vocabPath;
        ModelFingerprint = fingerprint;
    }

    public string ModelPath { get; }
    public string VocabPath { get; }
    public string ModelFingerprint { get; }
    public int Dimension => _encoder.Dimension;

    public static LocalEmbedder Create(
        string? modelPath = null,
        string? vocabPath = null,
        int threads = 2,
        int batchSize = 16,
        int maxSequenceLength = 256)
    {
        var baseDir = AppContext.BaseDirectory;
        var model = string.IsNullOrWhiteSpace(modelPath)
            ? Path.Combine(baseDir, "minilm", "model.onnx")
            : Path.GetFullPath(modelPath);
        var vocab = string.IsNullOrWhiteSpace(vocabPath)
            ? Path.Combine(baseDir, "minilm", "vocab.txt")
            : Path.GetFullPath(vocabPath);
        if (!File.Exists(model)) throw new FileNotFoundException("找不到 ONNX Embedding 模型。", model);
        if (!File.Exists(vocab)) throw new FileNotFoundException("找不到 WordPiece vocab.txt。", vocab);

        var options = new OnnxEncoderOptions
        {
            ModelPath = model,
            VocabPath = vocab,
            IntraOpNumThreads = Math.Clamp(threads, 1, 16),
            MaxBatchSize = Math.Clamp(batchSize, 1, 128),
            MaxSequenceLength = Math.Clamp(maxSequenceLength, 16, 512),
            Pooling = PoolingStrategy.Mean,
            NormalizeVectors = true,
            LowerCase = true,
        };
        var encoder = new OnnxVectorEncoder(options);
        return new LocalEmbedder(encoder, model, vocab, Fingerprint(model));
    }

    public ValueTask<float[]> EmbedAsync(string text, CancellationToken ct = default)
        => _encoder.EncodeAsync(text, ct);

    public ValueTask<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
        => _encoder.EncodeAsync(texts, ct);

    public static string Fingerprint(string modelPath)
    {
        using var stream = File.OpenRead(modelPath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public void Dispose() => _encoder.Dispose();
}
