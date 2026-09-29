using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Ocr;

namespace OcrFileManager.Tests;

/// <summary>1 ファイルをページ分解して OCR する処理。</summary>
public class OcrProcessorTests
{
    private static OcrSettings Settings(bool normalize = true) => new()
    {
        NormalizeText = normalize,
        SaveTextLines = true,
        RenderDpi = 300,
        MaxDimension = 10000,
        MinDimension = 0,
    };

    [Fact]
    public async Task ProcessFileAsync_ページ数分だけ認識する()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, pageCount: 3));
        var engine = new FakeOcrEngine();
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.tif", engine, Settings());

        Assert.Equal(3, result.PageCount);
        Assert.Equal(3, result.Pages.Count);
        Assert.Equal(3, engine.CallCount);
        Assert.Equal([1, 2, 3], result.Pages.Select(x => x.PageNo));
        Assert.Equal("FakeOcr", result.EngineName);
        Assert.Equal("ja", result.LanguageTag);
    }

    [Fact]
    public async Task ProcessFileAsync_整形を有効にすると空白が詰まる()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 1));
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.png", new FakeOcrEngine(), Settings(normalize: true));

        Assert.Contains("テスト行", result.FullText);
        Assert.Contains("合計1,000円", result.FullText);
    }

    [Fact]
    public async Task ProcessFileAsync_整形を無効にすると素の出力のまま()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 1));
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.png", new FakeOcrEngine(), Settings(normalize: false));

        Assert.Contains("テ ス ト 行", result.FullText);
    }

    [Fact]
    public async Task ProcessFileAsync_整形で空になった行は落とす()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 1));
        var engine = new FakeOcrEngine(_ => ["有効な行", "   ", ""]);
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.png", engine, Settings());

        Assert.Single(result.Pages[0].Lines);
        Assert.Equal(1, result.Pages[0].LineCount);
        Assert.Equal("有効な行", result.Pages[0].Text);
    }

    [Fact]
    public async Task ProcessFileAsync_文字数とページ本文の連結()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 2));
        var engine = new FakeOcrEngine(page => [$"ページ{page}"]);
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.pdf", engine, Settings());

        Assert.Equal("ページ1", result.Pages[0].Text);
        Assert.Equal("ページ2", result.Pages[1].Text);
        Assert.Equal(result.Pages.Sum(x => x.CharCount), result.CharCount);
        // ページ間は空行で区切る
        Assert.Equal($"ページ1{Environment.NewLine}{Environment.NewLine}ページ2", result.FullText);
    }

    [Fact]
    public async Task ProcessFileAsync_行の座標を保持する()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 1));
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.png", new FakeOcrEngine(), Settings());
        var line = result.Pages[0].Lines[0];

        Assert.Equal(10, line.X);
        Assert.Equal(20, line.Y);
        Assert.Equal(300, line.Width);
        Assert.Equal(24, line.Height);
    }

    [Fact]
    public async Task ProcessFileAsync_進捗をページごとに通知する()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 3));
        var processor = new OcrProcessor(factory);
        var reports = new List<PageProgress>();

        await processor.ProcessFileAsync(
            @"C:\dummy\a.tif",
            new FakeOcrEngine(),
            Settings(),
            new SynchronousProgress<PageProgress>(reports.Add));

        Assert.Equal(3, reports.Count);
        Assert.Equal([1, 2, 3], reports.Select(x => x.PageNo));
        Assert.All(reports, x => Assert.Equal(3, x.PageCount));
    }

    [Fact]
    public async Task ProcessFileAsync_画像サイズを結果に残す()
    {
        var factory = new FakePageImageSourceFactory(path => new FakePageImageSource(path, 1, width: 1240, height: 1754));
        var processor = new OcrProcessor(factory);

        var result = await processor.ProcessFileAsync(@"C:\dummy\a.png", new FakeOcrEngine(), Settings());

        Assert.Equal(1240, result.Pages[0].ImageWidth);
        Assert.Equal(1754, result.Pages[0].ImageHeight);
    }

    [Fact]
    public async Task ProcessFileAsync_中止されると例外になりソースは解放される()
    {
        var source = new FakePageImageSource(@"C:\dummy\a.tif", 5);
        var factory = new FakePageImageSourceFactory(_ => source);
        var processor = new OcrProcessor(factory);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            processor.ProcessFileAsync(@"C:\dummy\a.tif", new FakeOcrEngine(), Settings(), null, cts.Token));

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task ProcessFileAsync_ページ取得が失敗すると例外を伝える()
    {
        var factory = new FakePageImageSourceFactory(_ => throw new FileNotFoundException("無い"));
        var processor = new OcrProcessor(factory);

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            processor.ProcessFileAsync(@"C:\dummy\missing.png", new FakeOcrEngine(), Settings()));
    }

    /// <summary>Progress&lt;T&gt; は非同期に発火するためテストでは同期実行する。</summary>
    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }
}
