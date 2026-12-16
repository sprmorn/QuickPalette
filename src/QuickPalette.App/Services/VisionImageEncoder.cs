namespace QuickPalette.App.Services;

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>预处理后真正要上传的视觉图片（缩略图就是同一张缩放图）。</summary>
public sealed record PreparedVisionImage(
    byte[] JpegBytes,
    BitmapSource Preview,
    int Width,
    int Height,
    bool Resized);

/// <summary>
/// 将截图 OCR 的 BGRA 原图压成适合上传的 JPEG：
/// 长边最多 1600px，尝试 85/70/60 质量直到不超过 4MiB（官方图片上限 5MB 的保守余量）。
/// 只在本机内存处理；没有本地文件写入。
/// </summary>
public static class VisionImageEncoder
{
    public const int MaxDimension = 1600;
    public const int MaxUploadBytes = 4 * 1024 * 1024;
    private static readonly (int MaxDimension, int Quality)[] Plans =
    {
        (1600, 85), (1600, 70), (1200, 70), (1000, 60)
    };

    public static PreparedVisionImage Prepare(byte[] bgra, int width, int height)
    {
        if (bgra is null || bgra.Length == 0) throw new ArgumentException("截图图像为空", nameof(bgra));
        if (width <= 0 || height <= 0) throw new ArgumentException("截图尺寸无效");
        var stride = checked(width * 4);
        if (bgra.Length < checked(stride * height)) throw new ArgumentException("截图数据长度不足");

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, bgra, stride);
        source.Freeze();
        foreach (var (maxDimension, quality) in Plans)
        {
            BitmapSource prepared = source;
            var max = Math.Max(width, height);
            if (max > maxDimension)
            {
                var scale = (double)maxDimension / max;
                var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                transformed.Freeze();
                prepared = transformed;
            }

            using var stream = new MemoryStream();
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(prepared));
            encoder.Save(stream);
            if (stream.Length <= MaxUploadBytes)
            {
                var resized = prepared.PixelWidth != width || prepared.PixelHeight != height;
                return new PreparedVisionImage(stream.ToArray(), prepared, prepared.PixelWidth, prepared.PixelHeight, resized);
            }
        }
        throw new InvalidOperationException("截图压缩后仍超过视觉上传大小限制。");
    }
}
