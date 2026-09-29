using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace OcrFileManager.Core.Ocr;

/// <summary>
/// Windows 標準 OCR (Windows.Media.Ocr) を使う実装。
/// 追加インストール不要・完全オフラインで動く。認識できる言語は
/// 「設定 &gt; 時刻と言語 &gt; 言語と地域」で追加した言語パックに依存する。
/// </summary>
public sealed class WindowsOcrEngine : IOcrEngine
{
    public const string Name = "WindowsOcr";

    private readonly OcrEngine _engine;

    private WindowsOcrEngine(OcrEngine engine)
    {
        _engine = engine;
        LanguageTag = engine.RecognizerLanguage.LanguageTag;
    }

    public string EngineName => Name;

    public string LanguageTag { get; }

    /// <summary>Windows OCR が扱える 1 辺の最大画素数。</summary>
    public static int MaxImageDimension => (int)OcrEngine.MaxImageDimension;

    public static WindowsOcrEngine Create(string languageTag)
    {
        OcrEngine? engine = null;

        if (!string.IsNullOrWhiteSpace(languageTag))
        {
            try
            {
                engine = OcrEngine.TryCreateFromLanguage(new Language(languageTag));
            }
            catch (ArgumentException)
            {
                // 言語タグ自体が不正な場合はユーザープロファイル既定へ落とす
                engine = null;
            }
        }

        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();

        if (engine is null)
        {
            var available = string.Join(", ", GetLanguages().Select(x => x.LanguageTag));
            throw new NotSupportedException(
                $"OCR 言語 '{languageTag}' を利用できません。利用可能: {(available.Length == 0 ? "なし" : available)}。" +
                "Windows の「言語と地域」で言語パックを追加してください。");
        }

        return new WindowsOcrEngine(engine);
    }

    public static IReadOnlyList<OcrLanguageInfo> GetLanguages() =>
        OcrEngine.AvailableRecognizerLanguages
            .Select(x => new OcrLanguageInfo(x.LanguageTag, x.DisplayName))
            .OrderBy(x => x.LanguageTag, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task<OcrPageOutcome> RecognizeAsync(SoftwareBitmap bitmap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        cancellationToken.ThrowIfCancellationRequested();

        var result = await _engine.RecognizeAsync(bitmap);
        cancellationToken.ThrowIfCancellationRequested();

        var lines = new List<OcrLineOutcome>(result.Lines.Count);
        int lineNo = 0;

        foreach (var line in result.Lines)
        {
            lineNo++;

            // 行の外接矩形は単語の矩形から求める (Windows OCR は行の矩形を返さない)
            double left = double.MaxValue, top = double.MaxValue, right = 0, bottom = 0;
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                left = Math.Min(left, r.Left);
                top = Math.Min(top, r.Top);
                right = Math.Max(right, r.Right);
                bottom = Math.Max(bottom, r.Bottom);
            }

            if (line.Words.Count == 0)
            {
                left = top = 0;
            }

            lines.Add(new OcrLineOutcome(
                lineNo,
                line.Text ?? string.Empty,
                line.Words.Count,
                (int)Math.Round(left == double.MaxValue ? 0 : left),
                (int)Math.Round(top == double.MaxValue ? 0 : top),
                (int)Math.Round(Math.Max(0, right - (left == double.MaxValue ? 0 : left))),
                (int)Math.Round(Math.Max(0, bottom - (top == double.MaxValue ? 0 : top)))));
        }

        var text = string.Join(Environment.NewLine, lines.Select(x => x.Text));
        return new OcrPageOutcome(text, result.TextAngle, lines);
    }

    public void Dispose()
    {
        // OcrEngine は解放不要 (WinRT オブジェクト)。インターフェイス整合のため実装のみ用意する。
    }
}

/// <summary>Windows 標準 OCR のエンジン生成。</summary>
public sealed class WindowsOcrEngineFactory : IOcrEngineFactory
{
    public IReadOnlyList<OcrLanguageInfo> GetAvailableLanguages() => WindowsOcrEngine.GetLanguages();

    public IOcrEngine Create(string languageTag) => WindowsOcrEngine.Create(languageTag);
}
