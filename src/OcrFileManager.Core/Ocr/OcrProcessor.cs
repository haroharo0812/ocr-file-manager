using System.Diagnostics;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Imaging;

namespace OcrFileManager.Core.Ocr;

/// <summary>1 ページ分の OCR 結果 (DB 保存前の形)。</summary>
public sealed record PageOcrResult(
    int PageNo,
    string Text,
    int CharCount,
    int LineCount,
    int ImageWidth,
    int ImageHeight,
    double ScaleRatio,
    double? TextAngle,
    long ElapsedMs,
    IReadOnlyList<OcrLineOutcome> Lines);

/// <summary>1 ファイル分の OCR 結果。</summary>
public sealed record DocumentOcrResult(
    string SourcePath,
    int PageCount,
    string FullText,
    int CharCount,
    IReadOnlyList<PageOcrResult> Pages,
    long ElapsedMs,
    string EngineName,
    string LanguageTag);

/// <summary>ページ単位の進捗通知。</summary>
public sealed record PageProgress(string SourcePath, int PageNo, int PageCount, int CharCount);

/// <summary>
/// 1 ファイルをページに分解し、順に OCR をかけてテキストへまとめる。
/// DB には触らない。永続化は <see cref="Services.OcrJobService"/> が行う。
/// </summary>
public sealed class OcrProcessor
{
    private readonly IPageImageSourceFactory _sourceFactory;

    public OcrProcessor(IPageImageSourceFactory sourceFactory)
    {
        _sourceFactory = sourceFactory ?? throw new ArgumentNullException(nameof(sourceFactory));
    }

    public async Task<DocumentOcrResult> ProcessFileAsync(
        string path,
        IOcrEngine engine,
        OcrSettings settings,
        IProgress<PageProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(settings);

        var total = Stopwatch.StartNew();
        var pages = new List<PageOcrResult>();

        using var source = await _sourceFactory.CreateAsync(path, settings, cancellationToken).ConfigureAwait(false);

        for (int pageNo = 1; pageNo <= source.PageCount; pageNo++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pageWatch = Stopwatch.StartNew();
            using var pageBitmap = await source.GetPageAsync(pageNo, cancellationToken).ConfigureAwait(false);
            var outcome = await engine.RecognizeAsync(pageBitmap.Bitmap, cancellationToken).ConfigureAwait(false);
            pageWatch.Stop();

            var lines = settings.NormalizeText
                ? outcome.Lines
                    .Select(x => x with { Text = TextNormalizer.NormalizeLine(x.Text) })
                    .Where(x => x.Text.Length > 0)
                    .ToList()
                : outcome.Lines;

            var text = string.Join(Environment.NewLine, lines.Select(x => x.Text));

            var page = new PageOcrResult(
                pageNo,
                text,
                text.Length,
                lines.Count,
                pageBitmap.Width,
                pageBitmap.Height,
                pageBitmap.ScaleRatio,
                outcome.TextAngle,
                pageWatch.ElapsedMilliseconds,
                lines);

            pages.Add(page);
            progress?.Report(new PageProgress(path, pageNo, source.PageCount, page.CharCount));
        }

        total.Stop();

        var fullText = string.Join(Environment.NewLine + Environment.NewLine, pages.Select(x => x.Text));

        return new DocumentOcrResult(
            path,
            pages.Count,
            fullText,
            pages.Sum(x => x.CharCount),
            pages,
            total.ElapsedMilliseconds,
            engine.EngineName,
            engine.LanguageTag);
    }
}
