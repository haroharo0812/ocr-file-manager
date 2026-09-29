namespace OcrFileManager.Core.Imaging;

/// <summary>
/// 画像ファイル (PNG / JPEG / BMP / GIF / TIFF / HEIF) を読む。
/// 複数フレームの TIFF や GIF は 1 フレーム = 1 ページとして扱う。
/// </summary>
public sealed class ImageFilePageImageSource : IPageImageSource
{
    private readonly BitmapLoader.DecoderHandle _handle;
    private readonly int _maxDimension;
    private readonly int _minDimension;
    private bool _disposed;

    private ImageFilePageImageSource(string sourcePath, BitmapLoader.DecoderHandle handle, int maxDimension, int minDimension)
    {
        SourcePath = sourcePath;
        _handle = handle;
        _maxDimension = maxDimension;
        _minDimension = minDimension;
        PageCount = Math.Max(1, (int)handle.Decoder.FrameCount);
    }

    public string SourcePath { get; }

    public int PageCount { get; }

    public static async Task<ImageFilePageImageSource> CreateAsync(
        string path,
        int maxDimension,
        int minDimension,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var handle = await BitmapLoader.CreateDecoderAsync(bytes).ConfigureAwait(false);
        try
        {
            return new ImageFilePageImageSource(path, handle, maxDimension, minDimension);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public async Task<PageBitmap> GetPageAsync(int pageNo, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (pageNo < 1 || pageNo > PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNo), pageNo, $"ページ番号は 1〜{PageCount} で指定してください。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await BitmapLoader.GetPageAsync(_handle.Decoder, pageNo - 1, pageNo, _maxDimension, _minDimension)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }
}
