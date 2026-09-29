namespace OcrFileManager.Core.Models;

/// <summary>OCR ジョブの種別。DB の ocr_job.job_type と一致させる。</summary>
public enum JobType : byte
{
    /// <summary>画面でファイルを選んで実行したもの。</summary>
    ManualFiles = 1,

    /// <summary>フォルダ配下を一括で実行したもの。</summary>
    FolderBatch = 2,

    /// <summary>過去の履歴から再実行したもの。</summary>
    Rerun = 3,
}

/// <summary>ジョブ全体の状態。DB の ocr_job.status と一致させる。</summary>
public enum JobStatus : byte
{
    Running = 1,
    Completed = 2,
    Failed = 3,
    Canceled = 4,
}

/// <summary>ファイル単位の状態。DB の ocr_job_item.status / ocr_document.latest_status と一致させる。</summary>
public enum ItemStatus : byte
{
    Pending = 0,
    Running = 1,
    Success = 2,
    Failed = 3,
    Skipped = 4,
}

/// <summary>画面表示用の日本語名。</summary>
public static class StatusText
{
    public static string Of(JobType value) => value switch
    {
        JobType.ManualFiles => "ファイル選択",
        JobType.FolderBatch => "フォルダ一括",
        JobType.Rerun => "再実行",
        _ => "不明",
    };

    public static string Of(JobStatus value) => value switch
    {
        JobStatus.Running => "実行中",
        JobStatus.Completed => "完了",
        JobStatus.Failed => "失敗",
        JobStatus.Canceled => "中止",
        _ => "不明",
    };

    public static string Of(ItemStatus value) => value switch
    {
        ItemStatus.Pending => "待機",
        ItemStatus.Running => "実行中",
        ItemStatus.Success => "成功",
        ItemStatus.Failed => "失敗",
        ItemStatus.Skipped => "スキップ",
        _ => "不明",
    };
}
