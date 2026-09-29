using System.Runtime.InteropServices;
using SkiaSharp;
using WinRT;
using Windows.Graphics.Imaging;

namespace OcrFileManager.Core.Imaging;

/// <summary>
/// SkiaSharp の <see cref="SKBitmap"/> を WinRT の <see cref="SoftwareBitmap"/> へ変換する。
/// PNG へエンコードして読み直すより速いので、PDF のラスタライズ結果はこちらを通す。
/// </summary>
public static class SoftwareBitmapConverter
{
    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }

    /// <summary>
    /// ピクセルを直接コピーして SoftwareBitmap を作る。
    /// 失敗した場合は PNG 経由の変換にフォールバックする。
    /// </summary>
    public static async Task<SoftwareBitmap> ToSoftwareBitmapAsync(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        try
        {
            return CopyPixels(source);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException)
        {
            return await ViaPngAsync(source).ConfigureAwait(false);
        }
    }

    private static unsafe SoftwareBitmap CopyPixels(SKBitmap source)
    {
        // Windows OCR が確実に扱える BGRA8 / Premultiplied に揃える
        SKBitmap? converted = null;
        var src = source;
        if (src.ColorType != SKColorType.Bgra8888 || src.AlphaType != SKAlphaType.Premul)
        {
            converted = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            if (!src.CopyTo(converted, SKColorType.Bgra8888))
            {
                converted.Dispose();
                throw new NotSupportedException("画像を BGRA8888 へ変換できませんでした。");
            }

            src = converted;
        }

        try
        {
            int width = src.Width;
            int height = src.Height;
            var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);

            try
            {
                using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Write);
                using var reference = buffer.CreateReference();

                // CsWinRT 配下では ComImport インターフェイスへ直接キャストできないため As<T>() を使う
                var access = reference.As<IMemoryBufferByteAccess>();
                access.GetBuffer(out byte* destination, out uint capacity);

                var plane = buffer.GetPlaneDescription(0);
                int sourceStride = src.RowBytes;
                int copyBytes = Math.Min(sourceStride, plane.Stride);
                byte* sourcePtr = (byte*)src.GetPixels();

                if (sourcePtr is null) throw new NotSupportedException("画像のピクセル領域を取得できませんでした。");
                if ((long)plane.StartIndex + (long)plane.Stride * height > capacity)
                {
                    throw new NotSupportedException("書き込み先バッファの容量が不足しています。");
                }

                for (int y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(
                        sourcePtr + (long)y * sourceStride,
                        destination + plane.StartIndex + (long)y * plane.Stride,
                        plane.Stride,
                        copyBytes);
                }

                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private static async Task<SoftwareBitmap> ViaPngAsync(SKBitmap source)
    {
        using var image = SKImage.FromBitmap(source);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var handle = await BitmapLoader.CreateDecoderAsync(data.ToArray()).ConfigureAwait(false);
        var page = await BitmapLoader.GetPageAsync(handle.Decoder, 0, 1, 0, 0).ConfigureAwait(false);
        return page.Bitmap;
    }
}
