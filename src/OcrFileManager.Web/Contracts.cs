using System.Text.Json.Serialization;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Web;

// ---------- 受け取るもの ----------

public sealed class RunFilesRequest
{
    public List<string> Paths { get; set; } = [];
    public bool Force { get; set; }
    public string? LanguageTag { get; set; }
}

public sealed class RunFolderRequest
{
    public string FolderPath { get; set; } = "";
    public bool IncludeSubfolders { get; set; } = true;
    public string? ExtensionFilter { get; set; }
    public bool Force { get; set; }
    public string? LanguageTag { get; set; }
    public int? WatchFolderId { get; set; }
}

public sealed class ScanPreviewRequest
{
    public string FolderPath { get; set; } = "";
    public bool IncludeSubfolders { get; set; } = true;
    public string? ExtensionFilter { get; set; }
}

public sealed class WatchFolderRequest
{
    public string FolderPath { get; set; } = "";
    public bool IncludeSubfolders { get; set; } = true;
    public string? FileFilter { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string? Note { get; set; }
}

public sealed class PurgeRequest
{
    public int? Days { get; set; }
}

// ---------- 返すもの ----------

public sealed record HealthDto(
    bool DatabaseConnected,
    bool SchemaReady,
    string Message,
    string DataSource,
    string DatabaseName,
    IReadOnlyList<LanguageDto> Languages,
    string? ActiveLanguage,
    int MaxImageDimension,
    int RecoveredJobs,
    string Version);

public sealed record LanguageDto(string LanguageTag, string DisplayName);

public sealed record SettingsDto(
    string LanguageTag,
    bool NormalizeText,
    bool SaveTextLines,
    int RenderDpi,
    int MaxDimension,
    int MinDimension,
    int MaxDegreeOfParallelism,
    bool SkipUnchangedFiles,
    int MaxFileSizeMb,
    string TargetExtensions,
    string ExcludeFolders,
    int RetentionDays)
{
    public static SettingsDto From(OcrSettings s) => new(
        s.LanguageTag, s.NormalizeText, s.SaveTextLines, s.RenderDpi, s.MaxDimension, s.MinDimension,
        s.MaxDegreeOfParallelism, s.SkipUnchangedFiles, s.MaxFileSizeMb, s.TargetExtensions, s.ExcludeFolders,
        s.RetentionDays);

    public OcrSettings ToSettings(OcrSettings baseline)
    {
        var settings = baseline.Clone();
        settings.LanguageTag = LanguageTag;
        settings.NormalizeText = NormalizeText;
        settings.SaveTextLines = SaveTextLines;
        settings.RenderDpi = RenderDpi;
        settings.MaxDimension = MaxDimension;
        settings.MinDimension = MinDimension;
        settings.MaxDegreeOfParallelism = MaxDegreeOfParallelism;
        settings.SkipUnchangedFiles = SkipUnchangedFiles;
        settings.MaxFileSizeMb = MaxFileSizeMb;
        settings.TargetExtensions = TargetExtensions;
        settings.ExcludeFolders = ExcludeFolders;
        settings.RetentionDays = RetentionDays;
        return settings;
    }
}

public sealed record ScanPreviewDto(
    int FileCount,
    long TotalBytes,
    IReadOnlyList<ExtensionGroupDto> ByExtension,
    IReadOnlyList<SkippedDto> Skipped,
    IReadOnlyList<string> InaccessibleFolders);

public sealed record ExtensionGroupDto(string Extension, int Count, long Bytes);

public sealed record SkippedDto(string Path, string Reason);

public sealed record JobDto(
    long JobId,
    string JobType,
    string? JobName,
    string? TargetPath,
    string Status,
    int TotalCount,
    int SuccessCount,
    int FailedCount,
    int SkippedCount,
    int TotalPageCount,
    int TotalCharCount,
    string? EngineName,
    string? LanguageTag,
    string? MachineName,
    string? ExecutedBy,
    DateTime StartedAt,
    DateTime? FinishedAt,
    decimal ElapsedSec,
    string? ErrorMessage)
{
    public static JobDto From(JobHistoryRow r) => new(
        r.JobId, r.JobTypeName, r.JobName, r.TargetPath, r.StatusName,
        r.TotalCount, r.SuccessCount, r.FailedCount, r.SkippedCount,
        r.TotalPageCount, r.TotalCharCount, r.EngineName, r.LanguageTag,
        r.MachineName, r.ExecutedBy, r.StartedAt, r.FinishedAt, r.ElapsedSec, r.ErrorMessage);
}

public sealed record JobItemDto(
    long JobItemId,
    long JobId,
    long? DocumentId,
    string FileName,
    string SourcePath,
    long FileSize,
    string Status,
    int PageCount,
    int CharCount,
    decimal ElapsedSec,
    string? EngineName,
    string? LanguageTag,
    string? SkipReason,
    string? ErrorMessage,
    DateTime? StartedAt,
    DateTime? FinishedAt)
{
    public static JobItemDto From(JobItemRow r) => new(
        r.JobItemId, r.JobId, r.DocumentId, r.FileName, r.SourcePath, r.FileSize, r.StatusName,
        r.PageCount, r.CharCount, r.ElapsedSec, r.EngineName, r.LanguageTag,
        r.SkipReason, r.ErrorMessage, r.StartedAt, r.FinishedAt);
}

public sealed record PageDto(
    long PageResultId,
    int PageNo,
    int CharCount,
    int LineCount,
    int? ImageWidth,
    int? ImageHeight,
    double? TextAngle,
    long? ElapsedMs,
    string TextContent)
{
    public static PageDto From(PageResultRow r) => new(
        r.PageResultId, r.PageNo, r.CharCount, r.LineCount, r.ImageWidth, r.ImageHeight,
        r.TextAngle, r.ElapsedMs, r.TextContent);
}

public sealed record LogDto(DateTime CreatedAt, string Level, string Message);

public sealed record DocumentDto(
    long DocumentId,
    string FilePath,
    string FileName,
    string FolderPath,
    string FileExtension,
    long FileSize,
    int PageCount,
    int TotalCharCount,
    string LatestStatus,
    long? LatestJobId,
    long? LatestJobItemId,
    DateTime? LatestOcrAt,
    int OcrCount,
    bool FileExists)
{
    public static DocumentDto From(DocumentRow r) => new(
        r.DocumentId, r.FilePath, r.FileName, r.FolderPath, r.FileExtension, r.FileSize,
        r.PageCount, r.TotalCharCount, r.LatestStatusName, r.LatestJobId, r.LatestJobItemId,
        r.LatestOcrAt, r.OcrCount, File.Exists(r.FilePath));
}

public sealed record SearchHitDto(
    long? DocumentId,
    string FileName,
    string FilePath,
    long PageResultId,
    int PageNo,
    int CharCount,
    DateTime CreatedAt,
    long JobId,
    long JobItemId,
    string TextPreview)
{
    public static SearchHitDto From(SearchHitRow r) => new(
        r.DocumentId, r.FileName, r.FilePath, r.PageResultId, r.PageNo, r.CharCount,
        r.CreatedAt, r.JobId, r.JobItemId, r.TextPreview);
}

public sealed record WatchFolderDto(
    int FolderId,
    string FolderPath,
    bool IncludeSubfolders,
    string? FileFilter,
    bool IsEnabled,
    string? Note,
    DateTime? LastRunAt,
    bool Exists)
{
    public static WatchFolderDto From(WatchFolderRow r) => new(
        r.FolderId, r.FolderPath, r.IncludeSubfolders, r.FileFilter, r.IsEnabled, r.Note,
        r.LastRunAt, Directory.Exists(r.FolderPath));
}

/// <summary>フォルダ選択ダイアログの代わりになる簡易ブラウザ。</summary>
public sealed record BrowseDto(
    string? CurrentPath,
    string? ParentPath,
    IReadOnlyList<BrowseEntryDto> Directories,
    int MatchingFileCount);

public sealed record BrowseEntryDto(string Name, string FullPath);

public sealed record StartedRunDto(string RunId, string Title);

public sealed record ApiError(string Message)
{
    [JsonPropertyName("error")]
    public string Error => Message;
}
