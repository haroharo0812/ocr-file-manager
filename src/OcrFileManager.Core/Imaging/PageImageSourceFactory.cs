using OcrFileManager.Core.Configuration;

namespace OcrFileManager.Core.Imaging;

/// <summary>拡張子から適切な <see cref="IPageImageSource"/> を作る。</summary>
public interface IPageImageSourceFactory
{
    Task<IPageImageSource> CreateAsync(string path, OcrSettings settings, CancellationToken cancellationToken);
}

public sealed class PageImageSourceFactory : IPageImageSourceFactory
{
    /// <summary>PDF の拡張子。</summary>
    public static readonly string[] PdfExtensions = [".pdf"];

    /// <summary>Windows Imaging Component が扱える画像の拡張子。</summary>
    public static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".heic", ".heif", ".webp", ".ico"];

    /// <summary>OCR を試せる拡張子かどうか。</summary>
    public static bool IsSupported(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return false;
        return PdfExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)
            || ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsPdf(string path) =>
        PdfExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public async Task<IPageImageSource> CreateAsync(string path, OcrSettings settings, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(settings);

        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"ファイルが見つかりません: {path}", path);
        }

        if (IsPdf(path))
        {
            return await PdfPageImageSource.CreateAsync(
                path, settings.RenderDpi, settings.MaxDimension, settings.MinDimension, password: null, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!IsSupported(path))
        {
            throw new NotSupportedException($"OCR に対応していない形式です: {Path.GetExtension(path)}");
        }

        return await ImageFilePageImageSource.CreateAsync(
            path, settings.MaxDimension, settings.MinDimension, cancellationToken)
            .ConfigureAwait(false);
    }
}
