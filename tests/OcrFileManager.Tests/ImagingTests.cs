using OcrFileManager.Core.Imaging;

namespace OcrFileManager.Tests;

/// <summary>画像サイズの調整と PDF の DPI 決定。</summary>
public class ImagingTests
{
    [Fact]
    public void CalculateTargetSize_上限以下かつ下限以上なら等倍()
    {
        var (w, h, scale) = BitmapLoader.CalculateTargetSize(2480, 3508, maxDimension: 10000, minDimension: 1200);

        Assert.Equal(2480, w);
        Assert.Equal(3508, h);
        Assert.Equal(1.0, scale);
    }

    [Fact]
    public void CalculateTargetSize_上限を超えたら縮小する()
    {
        var (w, h, scale) = BitmapLoader.CalculateTargetSize(20000, 10000, maxDimension: 10000, minDimension: 0);

        Assert.Equal(10000, w);
        Assert.Equal(5000, h);
        Assert.Equal(0.5, scale, 3);
    }

    [Fact]
    public void CalculateTargetSize_下限を下回ったら拡大する()
    {
        var (w, h, scale) = BitmapLoader.CalculateTargetSize(300, 200, maxDimension: 10000, minDimension: 1200);

        Assert.Equal(1200, w);
        Assert.Equal(800, h);
        Assert.Equal(4.0, scale, 3);
    }

    [Fact]
    public void CalculateTargetSize_拡大は上限倍率で止める()
    {
        // 100px を 1200px にするには 12 倍必要だが、4 倍で打ち切る
        var (w, _, scale) = BitmapLoader.CalculateTargetSize(100, 100, maxDimension: 10000, minDimension: 1200);

        Assert.Equal(400, w);
        Assert.Equal(BitmapLoader.MaxUpscale, scale, 3);
    }

    [Fact]
    public void CalculateTargetSize_下限0なら拡大しない()
    {
        var (w, h, scale) = BitmapLoader.CalculateTargetSize(300, 200, maxDimension: 10000, minDimension: 0);

        Assert.Equal(300, w);
        Assert.Equal(200, h);
        Assert.Equal(1.0, scale);
    }

    [Fact]
    public void CalculateTargetSize_0以下のサイズでも例外にしない()
    {
        var (w, h, _) = BitmapLoader.CalculateTargetSize(0, 0, 10000, 1200);

        Assert.Equal(1, w);
        Assert.Equal(1, h);
    }

    [Theory]
    // A4 縦 (595 x 842pt)。300dpi でも上限に収まるので指定どおり
    [InlineData(595, 842, 300, 10000, 1200, 300)]
    // A0 相当 (2384 x 3370pt)。300dpi では 14,000px を超えるので落とす
    [InlineData(2384, 3370, 300, 10000, 1200, 213)]
    public void ResolveDpi_ページサイズに応じてDPIを決める(
        double widthPt, double heightPt, int requested, int maxDim, int minDim, int expected)
    {
        var dpi = PdfPageImageSource.ResolveDpi(widthPt, heightPt, requested, maxDim, minDim);

        Assert.Equal(expected, dpi);
    }

    [Fact]
    public void ResolveDpi_小さいページは下限画素数を満たすまでDPIを上げる()
    {
        // レシート相当 (150 x 300pt = 約 5.3 x 10.6cm)。150dpi では長辺 625px しかない
        const int minDimension = 1200;
        double longSideInch = 300 / 72.0;

        var dpi = PdfPageImageSource.ResolveDpi(150, 300, 150, 10000, minDimension);

        Assert.True(dpi > 150, $"DPI が上がっていない (dpi={dpi})");
        Assert.True(longSideInch * dpi >= minDimension, $"下限を満たしていない ({longSideInch * dpi:F0}px)");
    }

    [Fact]
    public void ResolveDpi_決めたDPIで上限を超えない()
    {
        const int maxDimension = 10000;
        double longSideInch = 3370 / 72.0;

        var dpi = PdfPageImageSource.ResolveDpi(2384, 3370, 600, maxDimension, 1200);

        Assert.True(longSideInch * dpi <= maxDimension, $"dpi={dpi} で {longSideInch * dpi:F0}px になり上限を超えている");
    }

    [Theory]
    [InlineData("a.pdf", true)]
    [InlineData("a.PDF", true)]
    [InlineData("a.tif", true)]
    [InlineData("a.tiff", true)]
    [InlineData("a.png", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.heic", true)]
    [InlineData("a.docx", false)]
    [InlineData("a.txt", false)]
    [InlineData("a", false)]
    public void IsSupported_拡張子の判定(string name, bool expected)
    {
        Assert.Equal(expected, PageImageSourceFactory.IsSupported(name));
    }

    [Fact]
    public void IsPdf_PDFだけを判定する()
    {
        Assert.True(PageImageSourceFactory.IsPdf(@"C:\work\a.Pdf"));
        Assert.False(PageImageSourceFactory.IsPdf(@"C:\work\a.tif"));
    }
}
