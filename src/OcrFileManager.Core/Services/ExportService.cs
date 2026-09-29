using System.Globalization;
using System.Text;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Core.Services;

/// <summary>
/// 履歴・結果の書き出し。CSV は Excel でそのまま開けるよう UTF-8 BOM + CRLF で出す。
/// </summary>
public sealed class ExportService
{
    private static readonly UTF8Encoding Utf8WithBom = new(true);

    private readonly ResultRepository _results;
    private readonly JobRepository _jobs;

    public ExportService(Database database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _results = new ResultRepository(database);
        _jobs = new JobRepository(database);
    }

    // ---------- CSV ----------

    /// <summary>CSV の本文を組み立てる（ファイルにも HTTP レスポンスにも使えるように分けてある）。</summary>
    public static string BuildCsv(IEnumerable<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", headers.Select(Quote)));

        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(",", row.Select(Format)));
        }

        return builder.ToString();
    }

    /// <summary>CSV の内容を UTF-8 BOM 付きのバイト列にする（ブラウザからのダウンロード用）。</summary>
    public static byte[] ToCsvBytes(string csv) => Utf8WithBom.GetPreamble().Concat(Utf8WithBom.GetBytes(csv)).ToArray();

    public static void WriteCsv(string path, IEnumerable<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, BuildCsv(headers, rows), Utf8WithBom);
    }

    public static string BuildJobHistoryCsv(IEnumerable<JobHistoryRow> rows) => BuildCsv(
        [
            "ジョブID", "種別", "名称", "対象", "状態", "対象件数", "成功", "失敗", "スキップ",
            "ページ数", "文字数", "エンジン", "言語", "開始", "終了", "所要秒", "実行者", "端末", "エラー",
        ],
        rows.Select(x => new object?[]
        {
            x.JobId, x.JobTypeName, x.JobName, x.TargetPath, x.StatusName,
            x.TotalCount, x.SuccessCount, x.FailedCount, x.SkippedCount,
            x.TotalPageCount, x.TotalCharCount, x.EngineName, x.LanguageTag,
            x.StartedAt, x.FinishedAt, x.ElapsedSec, x.ExecutedBy, x.MachineName, x.ErrorMessage,
        }));

    public static string BuildJobItemsCsv(IEnumerable<JobItemRow> rows) => BuildCsv(
        [
            "明細ID", "ジョブID", "文書ID", "ファイル名", "パス", "サイズ", "状態",
            "ページ数", "文字数", "所要秒", "エンジン", "言語", "スキップ理由", "エラー", "開始", "終了",
        ],
        rows.Select(x => new object?[]
        {
            x.JobItemId, x.JobId, x.DocumentId, x.FileName, x.SourcePath, x.FileSize, x.StatusName,
            x.PageCount, x.CharCount, x.ElapsedSec, x.EngineName, x.LanguageTag,
            x.SkipReason, x.ErrorMessage, x.StartedAt, x.FinishedAt,
        }));

    public static string BuildSearchHitsCsv(IEnumerable<SearchHitRow> rows) => BuildCsv(
        ["文書ID", "ファイル名", "パス", "ページ", "文字数", "OCR日時", "ジョブID", "抜粋"],
        rows.Select(x => new object?[]
        {
            x.DocumentId, x.FileName, x.FilePath, x.PageNo, x.CharCount, x.CreatedAt, x.JobId,
            x.TextPreview.Replace('\r', ' ').Replace('\n', ' '),
        }));

    public static string BuildDocumentsCsv(IEnumerable<DocumentRow> rows) => BuildCsv(
        [
            "文書ID", "ファイル名", "フォルダ", "拡張子", "サイズ", "ページ数", "文字数",
            "最新状態", "最終OCR日時", "OCR回数", "ハッシュ", "更新日時",
        ],
        rows.Select(x => new object?[]
        {
            x.DocumentId, x.FileName, x.FolderPath, x.FileExtension, x.FileSize, x.PageCount, x.TotalCharCount,
            x.LatestStatusName, x.LatestOcrAt, x.OcrCount, x.FileHash, x.UpdatedAt,
        }));

    public static void ExportJobHistory(string path, IEnumerable<JobHistoryRow> rows) =>
        Save(path, BuildJobHistoryCsv(rows));

    public static void ExportJobItems(string path, IEnumerable<JobItemRow> rows) =>
        Save(path, BuildJobItemsCsv(rows));

    public static void ExportSearchHits(string path, IEnumerable<SearchHitRow> rows) =>
        Save(path, BuildSearchHitsCsv(rows));

    public static void ExportDocuments(string path, IEnumerable<DocumentRow> rows) =>
        Save(path, BuildDocumentsCsv(rows));

    private static void Save(string path, string csv)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, csv, Utf8WithBom);
    }

    // ---------- テキスト ----------

    /// <summary>1 明細の OCR 結果をテキストファイルに書き出す。</summary>
    public async Task ExportItemTextAsync(long jobItemId, string path, CancellationToken cancellationToken = default)
    {
        var text = await _results.GetItemTextAsync(jobItemId, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, text, Utf8WithBom, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>ジョブに含まれる成功分すべてを、1 ファイル 1 テキストで書き出す。</summary>
    public async Task<int> ExportJobTextsAsync(long jobId, string folder, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Directory.CreateDirectory(folder);

        var items = await _jobs.GetItemsAsync(jobId, cancellationToken).ConfigureAwait(false);
        int written = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items.Where(x => x.Status == ItemStatus.Success))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var text = await _results.GetItemTextAsync(item.JobItemId, cancellationToken).ConfigureAwait(false);
            if (text.Length == 0) continue;

            var baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(item.FileName));
            var name = $"{baseName}.txt";
            int suffix = 2;
            while (!used.Add(name))
            {
                name = $"{baseName}_{suffix++}.txt";
            }

            await File.WriteAllTextAsync(Path.Combine(folder, name), text, Utf8WithBom, cancellationToken).ConfigureAwait(false);
            written++;
        }

        return written;
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }

        var text = builder.ToString().Trim();
        return text.Length == 0 ? "untitled" : text;
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        DateTime d => Quote(d.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture)),
        bool b => b ? "TRUE" : "FALSE",
        decimal or double or float or int or long or short or byte => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        _ => Quote(value.ToString() ?? ""),
    };

    private static string Quote(string value)
    {
        var text = value.Replace("\"", "\"\"");
        return $"\"{text}\"";
    }
}
