using Windows.Graphics.Imaging;

namespace OcrFileManager.Core.Imaging;

/// <summary>
/// OCR にかけるページ画像 1 枚。<see cref="Bitmap"/> は呼び出し側が Dispose する。
/// </summary>
public sealed class PageBitmap : IDisposable
{
    public PageBitmap(int pageNo, SoftwareBitmap bitmap, int originalWidth, int originalHeight, double scaleRatio)
    {
        PageNo = pageNo;
        Bitmap = bitmap;
        OriginalWidth = originalWidth;
        OriginalHeight = originalHeight;
        ScaleRatio = scaleRatio;
    }

    /// <summary>1 起算のページ番号。</summary>
    public int PageNo { get; }

    public SoftwareBitmap Bitmap { get; }

    /// <summary>取り込み前の画素数 (縮小 / 拡大前)。</summary>
    public int OriginalWidth { get; }

    public int OriginalHeight { get; }

    /// <summary>1.0 なら等倍。0.5 なら半分に縮小した。</summary>
    public double ScaleRatio { get; }

    public int Width => Bitmap.PixelWidth;

    public int Height => Bitmap.PixelHeight;

    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// 1 ファイルを「ページの並び」として見せる抽象。
/// PDF は 1 ページ = 1 要素、複数フレームの TIFF は 1 フレーム = 1 要素になる。
/// </summary>
public interface IPageImageSource : IDisposable
{
    string SourcePath { get; }

    /// <summary>総ページ数。</summary>
    int PageCount { get; }

    /// <summary>1 起算のページ番号で画像を取得する。</summary>
    Task<PageBitmap> GetPageAsync(int pageNo, CancellationToken cancellationToken);
}
