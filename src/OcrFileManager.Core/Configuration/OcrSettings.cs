using System.Globalization;

namespace OcrFileManager.Core.Configuration;

/// <summary>
/// 実行時パラメータ。既定値はここに持ち、DB の mst_setting で上書きできる。
/// キー名は mst_setting.setting_key と 1 対 1 で対応する。
/// </summary>
public sealed class OcrSettings
{
    public const string KeyLanguageTag = "Ocr.LanguageTag";
    public const string KeyEngineName = "Ocr.EngineName";
    public const string KeyNormalizeText = "Ocr.NormalizeText";
    public const string KeySaveTextLines = "Ocr.SaveTextLines";
    public const string KeyRenderDpi = "Pdf.RenderDpi";
    public const string KeyMaxDimension = "Image.MaxDimension";
    public const string KeyMinDimension = "Image.MinDimension";
    public const string KeyParallelism = "Run.MaxDegreeOfParallelism";
    public const string KeySkipUnchanged = "Run.SkipUnchangedFiles";
    public const string KeyMaxFileSizeMb = "Run.MaxFileSizeMb";
    public const string KeyTargetExtensions = "Scan.TargetExtensions";
    public const string KeyExcludeFolders = "Scan.ExcludeFolders";
    public const string KeyRetentionDays = "History.RetentionDays";

    public string LanguageTag { get; set; } = "ja";
    public string EngineName { get; set; } = "WindowsOcr";
    public bool NormalizeText { get; set; } = true;
    public bool SaveTextLines { get; set; } = true;

    /// <summary>PDF をラスタライズする解像度。</summary>
    public int RenderDpi { get; set; } = 300;

    /// <summary>Windows OCR が扱える最大画素数。これを超えたら縮小する。</summary>
    public int MaxDimension { get; set; } = 10000;

    /// <summary>小さすぎる画像は認識率が落ちるため、この値まで拡大する。0 で拡大しない。</summary>
    public int MinDimension { get; set; } = 1200;

    public int MaxDegreeOfParallelism { get; set; } = 2;
    public bool SkipUnchangedFiles { get; set; } = true;
    public int MaxFileSizeMb { get; set; } = 200;

    public string TargetExtensions { get; set; } = ".pdf;.tif;.tiff;.png;.jpg;.jpeg;.bmp;.gif";
    public string ExcludeFolders { get; set; } = "$RECYCLE.BIN;System Volume Information;.git;node_modules;obj;bin";
    public int RetentionDays { get; set; } = 365;

    public IReadOnlyList<string> TargetExtensionList => SplitList(TargetExtensions)
        .Select(x => x.StartsWith('.') ? x.ToLowerInvariant() : "." + x.ToLowerInvariant())
        .Distinct()
        .ToList();

    public IReadOnlyList<string> ExcludeFolderList => SplitList(ExcludeFolders);

    private static List<string> SplitList(string? source) =>
        (source ?? string.Empty)
        .Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToList();

    /// <summary>mst_setting から読んだ key/value を反映する。未知のキーは無視する。</summary>
    public void ApplyFrom(IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        LanguageTag = Str(values, KeyLanguageTag, LanguageTag);
        EngineName = Str(values, KeyEngineName, EngineName);
        NormalizeText = Bool(values, KeyNormalizeText, NormalizeText);
        SaveTextLines = Bool(values, KeySaveTextLines, SaveTextLines);
        RenderDpi = Clamp(Int(values, KeyRenderDpi, RenderDpi), 72, 600);
        MaxDimension = Clamp(Int(values, KeyMaxDimension, MaxDimension), 1000, 10000);
        MinDimension = Clamp(Int(values, KeyMinDimension, MinDimension), 0, 6000);
        MaxDegreeOfParallelism = Clamp(Int(values, KeyParallelism, MaxDegreeOfParallelism), 1, 16);
        SkipUnchangedFiles = Bool(values, KeySkipUnchanged, SkipUnchangedFiles);
        MaxFileSizeMb = Clamp(Int(values, KeyMaxFileSizeMb, MaxFileSizeMb), 1, 4096);
        TargetExtensions = Str(values, KeyTargetExtensions, TargetExtensions);
        ExcludeFolders = Str(values, KeyExcludeFolders, ExcludeFolders);
        RetentionDays = Clamp(Int(values, KeyRetentionDays, RetentionDays), 1, 36500);
    }

    /// <summary>mst_setting へ保存する形へ変換する。</summary>
    public Dictionary<string, string?> ToDictionary() => new(StringComparer.OrdinalIgnoreCase)
    {
        [KeyLanguageTag] = LanguageTag,
        [KeyEngineName] = EngineName,
        [KeyNormalizeText] = NormalizeText ? "true" : "false",
        [KeySaveTextLines] = SaveTextLines ? "true" : "false",
        [KeyRenderDpi] = RenderDpi.ToString(CultureInfo.InvariantCulture),
        [KeyMaxDimension] = MaxDimension.ToString(CultureInfo.InvariantCulture),
        [KeyMinDimension] = MinDimension.ToString(CultureInfo.InvariantCulture),
        [KeyParallelism] = MaxDegreeOfParallelism.ToString(CultureInfo.InvariantCulture),
        [KeySkipUnchanged] = SkipUnchangedFiles ? "true" : "false",
        [KeyMaxFileSizeMb] = MaxFileSizeMb.ToString(CultureInfo.InvariantCulture),
        [KeyTargetExtensions] = TargetExtensions,
        [KeyExcludeFolders] = ExcludeFolders,
        [KeyRetentionDays] = RetentionDays.ToString(CultureInfo.InvariantCulture),
    };

    public OcrSettings Clone() => (OcrSettings)MemberwiseClone();

    private static string Str(IReadOnlyDictionary<string, string?> d, string key, string fallback) =>
        d.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

    private static bool Bool(IReadOnlyDictionary<string, string?> d, string key, bool fallback)
    {
        if (!d.TryGetValue(key, out var v) || string.IsNullOrWhiteSpace(v)) return fallback;
        v = v.Trim();
        return v.Equals("true", StringComparison.OrdinalIgnoreCase)
            || v.Equals("1", StringComparison.Ordinal)
            || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    private static int Int(IReadOnlyDictionary<string, string?> d, string key, int fallback) =>
        d.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : fallback;

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
