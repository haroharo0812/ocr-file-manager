using Windows.Graphics.Imaging;

namespace OcrFileManager.Core.Ocr;

/// <summary>OCR が返した 1 行。</summary>
public sealed record OcrLineOutcome(
    int LineNo,
    string Text,
    int WordCount,
    int X,
    int Y,
    int Width,
    int Height);

/// <summary>OCR が返した 1 ページ分の結果。</summary>
public sealed record OcrPageOutcome(
    string Text,
    double? TextAngle,
    IReadOnlyList<OcrLineOutcome> Lines)
{
    public static OcrPageOutcome Empty { get; } = new(string.Empty, null, []);

    public int CharCount => Text.Length;

    public int LineCount => Lines.Count;
}

/// <summary>
/// OCR エンジンの抽象。差し替え (Tesseract / クラウド OCR など) を想定する。
/// </summary>
public interface IOcrEngine : IDisposable
{
    /// <summary>エンジン名。履歴に記録する。</summary>
    string EngineName { get; }

    /// <summary>実際に使われている言語タグ。</summary>
    string LanguageTag { get; }

    Task<OcrPageOutcome> RecognizeAsync(SoftwareBitmap bitmap, CancellationToken cancellationToken);
}

/// <summary>OCR エンジンを作る。ワーカーごとに 1 つ生成して使う。</summary>
public interface IOcrEngineFactory
{
    /// <summary>利用可能な言語タグの一覧。</summary>
    IReadOnlyList<OcrLanguageInfo> GetAvailableLanguages();

    /// <summary>エンジンを生成する。languageTag が使えない場合は例外。</summary>
    IOcrEngine Create(string languageTag);
}

/// <summary>インストール済み OCR 言語の情報。</summary>
public sealed record OcrLanguageInfo(string LanguageTag, string DisplayName)
{
    public override string ToString() => $"{DisplayName} ({LanguageTag})";
}
