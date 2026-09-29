using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace OcrFileManager.Core.Imaging;

/// <summary>
/// エンコード済みバイト列を Windows OCR が扱える <see cref="SoftwareBitmap"/> へ変換する。
/// 大きすぎる画像は縮小し (Windows OCR は 1 辺 10,000 px が上限)、
/// 小さすぎる画像は拡大して認識率を確保する。
/// </summary>
public static class BitmapLoader
{
    /// <summary>拡大の上限倍率。これ以上広げてもメモリを食うだけで精度が上がらない。</summary>
    public const double MaxUpscale = 4.0;

    /// <summary>byte 配列を WinRT のランダムアクセスストリームへ載せ替える。</summary>
    public static async Task<IRandomAccessStream> ToRandomAccessStreamAsync(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var stream = new InMemoryRandomAccessStream();
        try
        {
            var writer = new DataWriter(stream);
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
            writer.Dispose();
            stream.Seek(0);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// デコーダと、その元になったストリームの組。
    /// <see cref="BitmapDecoder"/> は IDisposable ではないため、ストリームは利用側で解放する。
    /// </summary>
    public sealed class DecoderHandle : IDisposable
    {
        internal DecoderHandle(BitmapDecoder decoder, IRandomAccessStream stream)
        {
            Decoder = decoder;
            Stream = stream;
        }

        public BitmapDecoder Decoder { get; }

        private IRandomAccessStream Stream { get; }

        public void Dispose() => Stream.Dispose();
    }

    public static async Task<DecoderHandle> CreateDecoderAsync(byte[] bytes)
    {
        var stream = await ToRandomAccessStreamAsync(bytes).ConfigureAwait(false);
        try
        {
            var decoder = await BitmapDecoder.CreateAsync(stream);
            return new DecoderHandle(decoder, stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 指定フレームを SoftwareBitmap として取り出す。
    /// </summary>
    /// <param name="decoder">デコーダ。</param>
    /// <param name="frameIndex">0 起算のフレーム番号。</param>
    /// <param name="pageNo">1 起算のページ番号 (結果に持たせる)。</param>
    /// <param name="maxDimension">1 辺の上限。超える場合は縮小する。</param>
    /// <param name="minDimension">1 辺の下限。下回る場合は拡大する。0 で拡大しない。</param>
    public static async Task<PageBitmap> GetPageAsync(
        BitmapDecoder decoder,
        int frameIndex,
        int pageNo,
        int maxDimension,
        int minDimension)
    {
        ArgumentNullException.ThrowIfNull(decoder);

        var frame = await decoder.GetFrameAsync((uint)frameIndex);

        // EXIF の回転を反映した後の見た目のサイズを基準にする
        int width = (int)frame.OrientedPixelWidth;
        int height = (int)frame.OrientedPixelHeight;
        if (width <= 0 || height <= 0)
        {
            width = (int)frame.PixelWidth;
            height = (int)frame.PixelHeight;
        }

        var (targetWidth, targetHeight, scale) = CalculateTargetSize(width, height, maxDimension, minDimension);

        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)targetWidth,
            ScaledHeight = (uint)targetHeight,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };

        var bitmap = await frame.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);

        return new PageBitmap(pageNo, bitmap, width, height, scale);
    }

    /// <summary>縮小 / 拡大後のサイズと倍率を求める。</summary>
    public static (int Width, int Height, double Scale) CalculateTargetSize(
        int width,
        int height,
        int maxDimension,
        int minDimension)
    {
        if (width <= 0 || height <= 0) return (Math.Max(width, 1), Math.Max(height, 1), 1.0);

        int longSide = Math.Max(width, height);
        double scale = 1.0;

        if (maxDimension > 0 && longSide > maxDimension)
        {
            scale = (double)maxDimension / longSide;
        }
        else if (minDimension > 0 && longSide < minDimension)
        {
            scale = Math.Min((double)minDimension / longSide, MaxUpscale);

            // 拡大しても上限を超えないように抑える
            if (maxDimension > 0 && longSide * scale > maxDimension)
            {
                scale = (double)maxDimension / longSide;
            }
        }

        if (Math.Abs(scale - 1.0) < 0.0001) return (width, height, 1.0);

        int w = Math.Max(1, (int)Math.Round(width * scale));
        int h = Math.Max(1, (int)Math.Round(height * scale));
        return (w, h, scale);
    }
}
