using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Ocr;
using Windows.Graphics.Imaging;

namespace OcrFileManager.Tests;

/// <summary>テスト用のページ画像。実ファイルを読まずにページ数だけを再現する。</summary>
internal sealed class FakePageImageSource : IPageImageSource
{
    private readonly int _width;
    private readonly int _height;

    public FakePageImageSource(string path, int pageCount, int width = 16, int height = 16)
    {
        SourcePath = path;
        PageCount = pageCount;
        _width = width;
        _height = height;
    }

    public string SourcePath { get; }

    public int PageCount { get; }

    public int DisposeCount { get; private set; }

    public Task<PageBitmap> GetPageAsync(int pageNo, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, _width, _height, BitmapAlphaMode.Premultiplied);
        return Task.FromResult(new PageBitmap(pageNo, bitmap, _width, _height, 1.0));
    }

    public void Dispose() => DisposeCount++;
}

internal sealed class FakePageImageSourceFactory : IPageImageSourceFactory
{
    private readonly Func<string, IPageImageSource> _create;

    public FakePageImageSourceFactory(Func<string, IPageImageSource> create) => _create = create;

    public FakePageImageSource? Last { get; private set; }

    public Task<IPageImageSource> CreateAsync(string path, OcrSettings settings, CancellationToken cancellationToken)
    {
        var source = _create(path);
        Last = source as FakePageImageSource;
        return Task.FromResult(source);
    }
}

/// <summary>テスト用 OCR エンジン。ページごとに決め打ちの行を返す。</summary>
internal sealed class FakeOcrEngine : IOcrEngine
{
    private readonly Func<int, IReadOnlyList<string>> _linesForPage;
    private int _callCount;

    public FakeOcrEngine(Func<int, IReadOnlyList<string>>? linesForPage = null)
    {
        _linesForPage = linesForPage ?? (_ => ["テ ス ト 行", "合 計 1 , 000 円"]);
    }

    public string EngineName => "FakeOcr";

    public string LanguageTag => "ja";

    public int CallCount => _callCount;

    public bool Disposed { get; private set; }

    public Task<OcrPageOutcome> RecognizeAsync(SoftwareBitmap bitmap, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int page = Interlocked.Increment(ref _callCount);

        var texts = _linesForPage(page);
        var lines = texts
            .Select((text, i) => new OcrLineOutcome(i + 1, text, text.Split(' ').Length, 10, 20 + (i * 30), 300, 24))
            .ToList();

        return Task.FromResult(new OcrPageOutcome(string.Join(Environment.NewLine, texts), 0.0, lines));
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeOcrEngineFactory : IOcrEngineFactory
{
    private readonly Func<IOcrEngine> _create;

    public FakeOcrEngineFactory(Func<IOcrEngine>? create = null) => _create = create ?? (() => new FakeOcrEngine());

    public List<string> RequestedLanguages { get; } = [];

    public IReadOnlyList<OcrLanguageInfo> GetAvailableLanguages() => [new("ja", "日本語 (テスト)")];

    public IOcrEngine Create(string languageTag)
    {
        lock (RequestedLanguages) RequestedLanguages.Add(languageTag);
        return _create();
    }
}
