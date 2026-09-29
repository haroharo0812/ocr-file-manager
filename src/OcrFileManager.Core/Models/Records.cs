namespace OcrFileManager.Core.Models;

/// <summary>ocr_document の 1 行。</summary>
public sealed class DocumentRow
{
    public long DocumentId { get; init; }
    public string FilePath { get; init; } = "";
    public string FileName { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public string FileExtension { get; init; } = "";
    public long FileSize { get; init; }
    public string? FileHash { get; init; }
    public DateTime? FileModifiedAt { get; init; }
    public int PageCount { get; init; }
    public int TotalCharCount { get; init; }
    public ItemStatus LatestStatus { get; init; }
    public long? LatestJobId { get; init; }
    public long? LatestJobItemId { get; init; }
    public DateTime? LatestOcrAt { get; init; }
    public int OcrCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    public string LatestStatusName => StatusText.Of(LatestStatus);
}

/// <summary>sp_ocr_document_upsert の戻り。前回状態を含む。</summary>
public sealed record DocumentUpsertResult(
    long DocumentId,
    ItemStatus PreviousStatus,
    string? PreviousFileHash,
    DateTime? PreviousOcrAt,
    long? PreviousJobItemId);

/// <summary>ジョブ履歴の 1 行 (v_ocr_job_history)。</summary>
public sealed class JobHistoryRow
{
    public long JobId { get; init; }
    public JobType JobType { get; init; }
    public string JobTypeName { get; init; } = "";
    public string? JobName { get; init; }
    public string? TargetPath { get; init; }
    public JobStatus Status { get; init; }
    public string StatusName { get; init; } = "";
    public int TotalCount { get; init; }
    public int SuccessCount { get; init; }
    public int FailedCount { get; init; }
    public int SkippedCount { get; init; }
    public int TotalPageCount { get; init; }
    public int TotalCharCount { get; init; }
    public string? EngineName { get; init; }
    public string? LanguageTag { get; init; }
    public string? MachineName { get; init; }
    public string? ExecutedBy { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime? FinishedAt { get; init; }
    public long? ElapsedMs { get; init; }
    public string? ErrorMessage { get; init; }

    public decimal ElapsedSec => ElapsedMs is null ? 0m : Math.Round(ElapsedMs.Value / 1000m, 2);
}

/// <summary>ジョブ明細の 1 行 (v_ocr_job_item_detail)。</summary>
public sealed class JobItemRow
{
    public long JobItemId { get; init; }
    public long JobId { get; init; }
    public long? DocumentId { get; init; }
    public string SourcePath { get; init; } = "";
    public string FileName { get; init; } = "";
    public long FileSize { get; init; }
    public string? FileHash { get; init; }
    public ItemStatus Status { get; init; }
    public string StatusName { get; init; } = "";
    public int PageCount { get; init; }
    public int CharCount { get; init; }
    public string? EngineName { get; init; }
    public string? LanguageTag { get; init; }
    public string? SkipReason { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTime? StartedAt { get; init; }
    public DateTime? FinishedAt { get; init; }
    public long? ElapsedMs { get; init; }

    public decimal ElapsedSec => ElapsedMs is null ? 0m : Math.Round(ElapsedMs.Value / 1000m, 2);
}

/// <summary>ページ単位の OCR 結果 (ocr_page_result)。</summary>
public sealed class PageResultRow
{
    public long PageResultId { get; init; }
    public long JobItemId { get; init; }
    public long? DocumentId { get; init; }
    public int PageNo { get; init; }
    public string TextContent { get; init; } = "";
    public int CharCount { get; init; }
    public int LineCount { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public double? ScaleRatio { get; init; }
    public double? TextAngle { get; init; }
    public long? ElapsedMs { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>行単位の OCR 結果 (ocr_text_line)。</summary>
public sealed class TextLineRow
{
    public long TextLineId { get; init; }
    public long PageResultId { get; init; }
    public int LineNo { get; init; }
    public string TextContent { get; init; } = "";
    public int WordCount { get; init; }
    public int? BBoxX { get; init; }
    public int? BBoxY { get; init; }
    public int? BBoxWidth { get; init; }
    public int? BBoxHeight { get; init; }
}

/// <summary>全文検索のヒット 1 件。</summary>
public sealed class SearchHitRow
{
    public long? DocumentId { get; init; }
    public string FilePath { get; init; } = "";
    public string FileName { get; init; } = "";
    public long PageResultId { get; init; }
    public int PageNo { get; init; }
    public int CharCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public long JobId { get; init; }
    public long JobItemId { get; init; }
    public string TextPreview { get; init; } = "";
}

/// <summary>mst_watch_folder の 1 行。</summary>
public sealed class WatchFolderRow
{
    public int FolderId { get; init; }
    public string FolderPath { get; set; } = "";
    public bool IncludeSubfolders { get; set; } = true;
    public string? FileFilter { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string? Note { get; set; }
    public DateTime? LastRunAt { get; init; }
}

/// <summary>ジョブ履歴の検索条件。</summary>
public sealed class JobHistoryFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public JobType? JobType { get; set; }
    public JobStatus? Status { get; set; }
    public string? Keyword { get; set; }
    public int Top { get; set; } = 500;
}
