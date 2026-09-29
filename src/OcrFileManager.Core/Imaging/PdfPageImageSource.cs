using PDFtoImage;
using SkiaSharp;

namespace OcrFileManager.Core.Imaging;

/// <summary>
/// PDF を PDFium (PDFtoImage) でページ単位にラスタライズして OCR に渡す。
/// 指定 DPI で 1 辺が上限を超える場合は、上限に収まる DPI へ自動で落とす。
/// </summary>
public sealed class PdfPageImageSource : IPageImageSource
{
    /// <summary>PDFium はスレッドセーフではないため、描画は直列化する。</summary>
    private static readonly SemaphoreSlim PdfiumGate = new(1, 1);

    private readonly byte[] _pdfBytes;
    private readonly int _dpi;
    private readonly int _maxDimension;
    private readonly int _minDimension;
    private readonly string? _password;
    private bool _disposed;

    private PdfPageImageSource(string sourcePath, byte[] pdfBytes, int pageCount, int dpi, int maxDimension, int minDimension, string? password)
    {
        SourcePath = sourcePath;
        _pdfBytes = pdfBytes;
        PageCount = pageCount;
        _dpi = dpi;
        _maxDimension = maxDimension;
        _minDimension = minDimension;
        _password = password;
    }

    public string SourcePath { get; }

    public int PageCount { get; }

    public static async Task<PdfPageImageSource> CreateAsync(
        string path,
        int dpi,
        int maxDimension,
        int minDimension,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);

        await PdfiumGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        int pageCount;
        try
        {
            pageCount = Conversion.GetPageCount(bytes, password);
        }
        finally
        {
            PdfiumGate.Release();
        }

        if (pageCount <= 0)
        {
            throw new InvalidOperationException("PDF のページ数を取得できませんでした。破損しているか、パスワードが必要な可能性があります。");
        }

        return new PdfPageImageSource(path, bytes, pageCount, dpi, maxDimension, minDimension, password);
    }

    public async Task<PageBitmap> GetPageAsync(int pageNo, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (pageNo < 1 || pageNo > PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNo), pageNo, $"ページ番号は 1〜{PageCount} で指定してください。");
        }

        cancellationToken.ThrowIfCancellationRequested();

        SKBitmap rendered;
        int renderDpi;
        int originalWidth;
        int originalHeight;

        await PdfiumGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // ページの物理サイズ (pt = 1/72 inch) から、上限に収まる DPI を決める
            var sizePoints = Conversion.GetPageSize(_pdfBytes, pageNo - 1, _password);
            renderDpi = ResolveDpi(sizePoints.Width, sizePoints.Height, _dpi, _maxDimension, _minDimension);

            originalWidth = (int)Math.Round(sizePoints.Width / 72.0 * renderDpi);
            originalHeight = (int)Math.Round(sizePoints.Height / 72.0 * renderDpi);

            rendered = Conversion.ToImage(
                _pdfBytes,
                page: pageNo - 1,
                password: _password,
                options: new RenderOptions(Dpi: renderDpi, WithAnnotations: true, WithFormFill: true, BackgroundColor: SKColors.White));
        }
        finally
        {
            PdfiumGate.Release();
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bitmap = await SoftwareBitmapConverter.ToSoftwareBitmapAsync(rendered).ConfigureAwait(false);
            double scale = renderDpi / 72.0;
            return new PageBitmap(pageNo, bitmap, rendered.Width, rendered.Height, scale);
        }
        finally
        {
            rendered.Dispose();
        }
    }

    /// <summary>
    /// ページサイズと上限から実際に使う DPI を決める。
    /// 小さいページ (レシートなど) は下限画素数を満たすよう DPI を上げる。
    /// </summary>
    public static int ResolveDpi(double widthPoints, double heightPoints, int requestedDpi, int maxDimension, int minDimension)
    {
        if (requestedDpi <= 0) requestedDpi = 300;
        double longSideInch = Math.Max(widthPoints, heightPoints) / 72.0;
        if (longSideInch <= 0) return requestedDpi;

        int dpi = requestedDpi;

        if (minDimension > 0 && longSideInch * dpi < minDimension)
        {
            dpi = (int)Math.Ceiling(minDimension / longSideInch);
        }

        if (maxDimension > 0 && longSideInch * dpi > maxDimension)
        {
            dpi = (int)Math.Floor(maxDimension / longSideInch);
        }

        return Math.Clamp(dpi, 36, 900);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
