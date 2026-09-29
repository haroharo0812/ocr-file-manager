using System.Data;
using Microsoft.Data.SqlClient;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Core.Data;

/// <summary>ocr_document の読み書き。</summary>
public sealed class DocumentRepository
{
    private readonly Database _database;

    public DocumentRepository(Database database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <summary>ファイル情報を登録 / 更新し、併せて前回の状態を取得する。</summary>
    public async Task<DocumentUpsertResult> UpsertAsync(
        string filePath,
        long fileSize,
        string? fileHash,
        DateTime? modifiedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        var folder = Path.GetDirectoryName(fullPath) ?? "";

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("dbo.sp_ocr_document_upsert", connection)
        {
            CommandType = CommandType.StoredProcedure,
        };

        command.Parameters.Add("@file_path", SqlDbType.NVarChar, 1000).Value = Truncate(fullPath, 1000);
        command.Parameters.Add("@file_name", SqlDbType.NVarChar, 260).Value = Truncate(Path.GetFileName(fullPath), 260);
        command.Parameters.Add("@folder_path", SqlDbType.NVarChar, 400).Value = Truncate(folder, 400);
        command.Parameters.Add("@file_extension", SqlDbType.NVarChar, 20).Value = Truncate(Path.GetExtension(fullPath).ToLowerInvariant(), 20);
        command.Parameters.Add("@file_size", SqlDbType.BigInt).Value = fileSize;
        command.Parameters.Add("@file_hash", SqlDbType.Char, 64).Value = (object?)fileHash ?? DBNull.Value;
        command.Parameters.Add("@file_modified_at", SqlDbType.DateTime2).Value = (object?)modifiedAt ?? DBNull.Value;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("ファイル情報の登録結果を取得できませんでした。");
        }

        return new DocumentUpsertResult(
            reader.Long("document_id"),
            (ItemStatus)reader.Byte("prev_status"),
            reader.StrOrNull("prev_file_hash"),
            reader.DateOrNull("prev_ocr_at"),
            reader.LongOrNull("prev_job_item_id"));
    }

    /// <summary>OCR 結果を最新状態として反映する。</summary>
    public async Task ApplyResultAsync(
        long documentId,
        long jobId,
        long jobItemId,
        ItemStatus status,
        int pageCount,
        int charCount,
        string? fileHash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("dbo.sp_ocr_document_apply_result", connection)
        {
            CommandType = CommandType.StoredProcedure,
        };

        command.Parameters.Add("@document_id", SqlDbType.BigInt).Value = documentId;
        command.Parameters.Add("@job_id", SqlDbType.BigInt).Value = jobId;
        command.Parameters.Add("@job_item_id", SqlDbType.BigInt).Value = jobItemId;
        command.Parameters.Add("@status", SqlDbType.TinyInt).Value = (byte)status;
        command.Parameters.Add("@page_count", SqlDbType.Int).Value = pageCount;
        command.Parameters.Add("@char_count", SqlDbType.Int).Value = charCount;
        command.Parameters.Add("@file_hash", SqlDbType.Char, 64).Value = (object?)fileHash ?? DBNull.Value;

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>文書一覧。キーワードはファイル名・パスの部分一致。</summary>
    public async Task<List<DocumentRow>> SearchAsync(
        string? keyword = null,
        ItemStatus? status = null,
        int top = 500,
        CancellationToken cancellationToken = default)
    {
        var sql = """
            SELECT TOP (@top) document_id, file_path, file_name, folder_path, file_extension,
                   file_size, file_hash, file_modified_at, page_count, total_char_count,
                   latest_status, latest_job_id, latest_job_item_id, latest_ocr_at, ocr_count,
                   created_at, updated_at
              FROM dbo.ocr_document
             WHERE (@kw IS NULL OR file_path LIKE @kw_like)
               AND (@status IS NULL OR latest_status = @status)
             ORDER BY ISNULL(latest_ocr_at, created_at) DESC, document_id DESC
            """;

        var list = new List<DocumentRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@top", SqlDbType.Int).Value = Math.Clamp(top, 1, 100000);
        command.Parameters.Add("@kw", SqlDbType.NVarChar, 400).Value = string.IsNullOrWhiteSpace(keyword) ? DBNull.Value : keyword;
        command.Parameters.Add("@kw_like", SqlDbType.NVarChar, 402).Value = string.IsNullOrWhiteSpace(keyword) ? DBNull.Value : $"%{Escape(keyword)}%";
        command.Parameters.Add("@status", SqlDbType.TinyInt).Value = status is null ? DBNull.Value : (byte)status.Value;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public async Task<DocumentRow?> GetAsync(long documentId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT document_id, file_path, file_name, folder_path, file_extension,
                   file_size, file_hash, file_modified_at, page_count, total_char_count,
                   latest_status, latest_job_id, latest_job_item_id, latest_ocr_at, ocr_count,
                   created_at, updated_at
              FROM dbo.ocr_document
             WHERE document_id = @id
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = documentId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    private static DocumentRow Map(SqlDataReader reader) => new()
    {
        DocumentId = reader.Long("document_id"),
        FilePath = reader.Str("file_path"),
        FileName = reader.Str("file_name"),
        FolderPath = reader.Str("folder_path"),
        FileExtension = reader.Str("file_extension"),
        FileSize = reader.Long("file_size"),
        FileHash = reader.StrOrNull("file_hash"),
        FileModifiedAt = reader.DateOrNull("file_modified_at"),
        PageCount = reader.Int("page_count"),
        TotalCharCount = reader.Int("total_char_count"),
        LatestStatus = (ItemStatus)reader.Byte("latest_status"),
        LatestJobId = reader.LongOrNull("latest_job_id"),
        LatestJobItemId = reader.LongOrNull("latest_job_item_id"),
        LatestOcrAt = reader.DateOrNull("latest_ocr_at"),
        OcrCount = reader.Int("ocr_count"),
        CreatedAt = reader.Date("created_at"),
        UpdatedAt = reader.Date("updated_at"),
    };

    internal static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>LIKE のワイルドカードをエスケープする。</summary>
    internal static string Escape(string value) =>
        value.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
}
