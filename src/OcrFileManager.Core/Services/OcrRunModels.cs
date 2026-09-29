using System.Text.Json.Serialization;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Core.Services;

/// <summary>OCR 実行の指示。</summary>
public sealed class OcrRunRequest
{
    public JobType JobType { get; set; } = JobType.ManualFiles;

    /// <summary>履歴に残す名前。省略時は自動で組み立てる。</summary>
    public string? JobName { get; set; }

    /// <summary>①ファイル選択実行のときの対象ファイル。</summary>
    public List<string> Files { get; } = [];

    /// <summary>②フォルダ一括実行のときの対象フォルダ。</summary>
    public string? FolderPath { get; set; }

    public bool IncludeSubfolders { get; set; } = true;

    /// <summary>拡張子フィルタの上書き (例 ".pdf;.tif")。空なら設定値を使う。</summary>
    public string? ExtensionFilter { get; set; }

    /// <summary>true なら「前回と同じ内容」のスキップ判定を無効にして必ず OCR する。</summary>
    public bool ForceReprocess { get; set; }

    /// <summary>mst_watch_folder から起動した場合の ID (last_run_at の更新に使う)。</summary>
    public int? WatchFolderId { get; set; }

    /// <summary>言語タグの上書き。空なら設定値を使う。</summary>
    public string? LanguageTag { get; set; }
}

/// <summary>進捗通知。画面の進捗バーとログ欄に使う。</summary>
public sealed record JobProgress(
    long JobId,
    int Completed,
    int Total,
    int Success,
    int Failed,
    int Skipped,
    string? CurrentFile,
    string Message,
    ItemStatus? ItemStatus = null)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Round(Completed * 100.0 / Total);
}

/// <summary>実行結果のサマリ。</summary>
public sealed record OcrRunResult(
    long JobId,
    JobStatus Status,
    int Total,
    int Success,
    int Failed,
    int Skipped,
    int TotalPages,
    int TotalChars,
    TimeSpan Elapsed,
    IReadOnlyList<string> Log)
{
    public string Summary =>
        $"対象 {Total} 件 / 成功 {Success} / 失敗 {Failed} / スキップ {Skipped} / {TotalPages} ページ / {TotalChars:N0} 文字 / {Elapsed.TotalSeconds:F1} 秒";
}

/// <summary>options_json に保存する実行条件。後から再現できるようにしておく。</summary>
public sealed class OcrRunOptionsSnapshot
{
    [JsonPropertyName("plannedTotal")] public int PlannedTotal { get; set; }
    [JsonPropertyName("folderPath")] public string? FolderPath { get; set; }
    [JsonPropertyName("includeSubfolders")] public bool IncludeSubfolders { get; set; }
    [JsonPropertyName("extensionFilter")] public string? ExtensionFilter { get; set; }
    [JsonPropertyName("forceReprocess")] public bool ForceReprocess { get; set; }
    [JsonPropertyName("languageTag")] public string? LanguageTag { get; set; }
    [JsonPropertyName("renderDpi")] public int RenderDpi { get; set; }
    [JsonPropertyName("maxDimension")] public int MaxDimension { get; set; }
    [JsonPropertyName("minDimension")] public int MinDimension { get; set; }
    [JsonPropertyName("parallelism")] public int Parallelism { get; set; }
    [JsonPropertyName("normalizeText")] public bool NormalizeText { get; set; }
    [JsonPropertyName("saveTextLines")] public bool SaveTextLines { get; set; }
    [JsonPropertyName("skipUnchanged")] public bool SkipUnchanged { get; set; }
    [JsonPropertyName("maxFileSizeMb")] public int MaxFileSizeMb { get; set; }
    [JsonPropertyName("skippedByScan")] public int SkippedByScan { get; set; }
    [JsonPropertyName("inaccessibleFolders")] public int InaccessibleFolders { get; set; }
}
