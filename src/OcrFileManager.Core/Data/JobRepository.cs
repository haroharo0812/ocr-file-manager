using System.Data;
using Microsoft.Data.SqlClient;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Core.Data;

/// <summary>ocr_job / ocr_job_item / ocr_log の読み書き。</summary>
public sealed class JobRepository
{
    private readonly Database _database;

    public JobRepository(Database database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    // ---------- 登録・更新 ----------

    public async Task<long> CreateJobAsync(
        JobType jobType,
        string? jobName,
        string? targetPath,
        string? optionsJson,
        string engineName,
        string languageTag,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO dbo.ocr_job
                (job_type, job_name, target_path, options_json, status, engine_name, language_tag, machine_name, executed_by)
            VALUES
                (@type, @name, @target, @options, 1, @engine, @lang, @machine, @user);
            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@type", SqlDbType.TinyInt).Value = (byte)jobType;
        command.Parameters.Add("@name", SqlDbType.NVarChar, 200).Value = (object?)jobName ?? DBNull.Value;
        command.Parameters.Add("@target", SqlDbType.NVarChar, 1000).Value = (object?)targetPath ?? DBNull.Value;
        command.Parameters.Add("@options", SqlDbType.NVarChar).Value = (object?)optionsJson ?? DBNull.Value;
        command.Parameters.Add("@engine", SqlDbType.NVarChar, 100).Value = engineName;
        command.Parameters.Add("@lang", SqlDbType.NVarChar, 40).Value = languageTag;
        command.Parameters.Add("@machine", SqlDbType.NVarChar, 100).Value = Environment.MachineName;
        command.Parameters.Add("@user", SqlDbType.NVarChar, 200).Value = $@"{Environment.UserDomainName}\{Environment.UserName}";

        var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(id);
    }

    public async Task<long> AddItemAsync(
        long jobId,
        long? documentId,
        string sourcePath,
        long fileSize,
        string? fileHash,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO dbo.ocr_job_item (job_id, document_id, source_path, file_name, file_size, file_hash, status)
            VALUES (@job, @doc, @path, @name, @size, @hash, 0);
            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@job", SqlDbType.BigInt).Value = jobId;
        command.Parameters.Add("@doc", SqlDbType.BigInt).Value = (object?)documentId ?? DBNull.Value;
        command.Parameters.Add("@path", SqlDbType.NVarChar, 1000).Value = DocumentRepository.Truncate(sourcePath, 1000);
        command.Parameters.Add("@name", SqlDbType.NVarChar, 260).Value = DocumentRepository.Truncate(Path.GetFileName(sourcePath), 260);
        command.Parameters.Add("@size", SqlDbType.BigInt).Value = fileSize;
        command.Parameters.Add("@hash", SqlDbType.Char, 64).Value = (object?)fileHash ?? DBNull.Value;

        var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(id);
    }

    public async Task MarkItemRunningAsync(long jobItemId, string engineName, string languageTag, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE dbo.ocr_job_item
               SET status = 1, started_at = SYSDATETIME(), engine_name = @engine, language_tag = @lang
             WHERE job_item_id = @id
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = jobItemId;
        command.Parameters.Add("@engine", SqlDbType.NVarChar, 100).Value = engineName;
        command.Parameters.Add("@lang", SqlDbType.NVarChar, 40).Value = languageTag;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteItemAsync(
        long jobItemId,
        ItemStatus status,
        int pageCount,
        int charCount,
        long elapsedMs,
        string? skipReason = null,
        string? errorMessage = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE dbo.ocr_job_item
               SET status = @status,
                   page_count = @pages,
                   char_count = @chars,
                   elapsed_ms = @elapsed,
                   skip_reason = @skip,
                   error_message = @error,
                   started_at = ISNULL(started_at, SYSDATETIME()),
                   finished_at = SYSDATETIME()
             WHERE job_item_id = @id
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = jobItemId;
        command.Parameters.Add("@status", SqlDbType.TinyInt).Value = (byte)status;
        command.Parameters.Add("@pages", SqlDbType.Int).Value = pageCount;
        command.Parameters.Add("@chars", SqlDbType.Int).Value = charCount;
        command.Parameters.Add("@elapsed", SqlDbType.BigInt).Value = elapsedMs;
        command.Parameters.Add("@skip", SqlDbType.NVarChar, 200).Value = (object?)skipReason ?? DBNull.Value;
        command.Parameters.Add("@error", SqlDbType.NVarChar).Value = (object?)errorMessage ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task FinishJobAsync(long jobId, JobStatus? status = null, string? errorMessage = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("dbo.sp_ocr_job_finish", connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@job_id", SqlDbType.BigInt).Value = jobId;
        command.Parameters.Add("@status", SqlDbType.TinyInt).Value = status is null ? DBNull.Value : (byte)status.Value;
        command.Parameters.Add("@error_message", SqlDbType.NVarChar).Value = (object?)errorMessage ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddLogAsync(long? jobId, long? jobItemId, string level, string message, CancellationToken cancellationToken = default)
    {
        const string sql = "INSERT INTO dbo.ocr_log (job_id, job_item_id, log_level, message) VALUES (@job, @item, @level, @msg)";

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@job", SqlDbType.BigInt).Value = (object?)jobId ?? DBNull.Value;
        command.Parameters.Add("@item", SqlDbType.BigInt).Value = (object?)jobItemId ?? DBNull.Value;
        command.Parameters.Add("@level", SqlDbType.NVarChar, 10).Value = level;
        command.Parameters.Add("@msg", SqlDbType.NVarChar).Value = message;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>異常終了で「実行中」のまま残ったジョブを起動時に整える。</summary>
    public async Task<int> RecoverStaleJobsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE dbo.ocr_job_item
               SET status = 3,
                   error_message = ISNULL(error_message, N'アプリ終了により中断されました。'),
                   finished_at = ISNULL(finished_at, SYSDATETIME())
             WHERE status IN (0, 1)
               AND job_id IN (SELECT job_id FROM dbo.ocr_job WHERE status = 1);

            UPDATE dbo.ocr_job
               SET status = 4,
                   error_message = ISNULL(error_message, N'アプリ終了により中断されました。'),
                   finished_at = ISNULL(finished_at, SYSDATETIME()),
                   elapsed_ms = ISNULL(elapsed_ms, DATEDIFF_BIG(MILLISECOND, started_at, SYSDATETIME()))
             WHERE status = 1;
            SELECT @@ROWCOUNT;
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        var count = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(count);
    }

    // ---------- 参照 ----------

    public async Task<List<JobHistoryRow>> GetHistoryAsync(JobHistoryFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        const string sql = """
            SELECT TOP (@top) job_id, job_type, job_type_name, job_name, target_path, status, status_name,
                   total_count, success_count, failed_count, skipped_count,
                   total_page_count, total_char_count, engine_name, language_tag,
                   machine_name, executed_by, started_at, finished_at, elapsed_ms, error_message
              FROM dbo.v_ocr_job_history
             WHERE (@from IS NULL OR started_at >= @from)
               AND (@to   IS NULL OR started_at <  @to)
               AND (@type IS NULL OR job_type = @type)
               AND (@status IS NULL OR status = @status)
               AND (@kw IS NULL OR ISNULL(job_name, N'') LIKE @kw_like OR ISNULL(target_path, N'') LIKE @kw_like)
             ORDER BY started_at DESC, job_id DESC
            """;

        var list = new List<JobHistoryRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@top", SqlDbType.Int).Value = Math.Clamp(filter.Top, 1, 100000);
        command.Parameters.Add("@from", SqlDbType.DateTime2).Value = (object?)filter.From ?? DBNull.Value;
        command.Parameters.Add("@to", SqlDbType.DateTime2).Value = (object?)filter.To ?? DBNull.Value;
        command.Parameters.Add("@type", SqlDbType.TinyInt).Value = filter.JobType is null ? DBNull.Value : (byte)filter.JobType.Value;
        command.Parameters.Add("@status", SqlDbType.TinyInt).Value = filter.Status is null ? DBNull.Value : (byte)filter.Status.Value;
        command.Parameters.Add("@kw", SqlDbType.NVarChar, 400).Value = string.IsNullOrWhiteSpace(filter.Keyword) ? DBNull.Value : filter.Keyword;
        command.Parameters.Add("@kw_like", SqlDbType.NVarChar, 402).Value = string.IsNullOrWhiteSpace(filter.Keyword)
            ? DBNull.Value
            : $"%{DocumentRepository.Escape(filter.Keyword)}%";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new JobHistoryRow
            {
                JobId = reader.Long("job_id"),
                JobType = (JobType)reader.Byte("job_type"),
                JobTypeName = reader.Str("job_type_name"),
                JobName = reader.StrOrNull("job_name"),
                TargetPath = reader.StrOrNull("target_path"),
                Status = (JobStatus)reader.Byte("status"),
                StatusName = reader.Str("status_name"),
                TotalCount = reader.Int("total_count"),
                SuccessCount = reader.Int("success_count"),
                FailedCount = reader.Int("failed_count"),
                SkippedCount = reader.Int("skipped_count"),
                TotalPageCount = reader.Int("total_page_count"),
                TotalCharCount = reader.Int("total_char_count"),
                EngineName = reader.StrOrNull("engine_name"),
                LanguageTag = reader.StrOrNull("language_tag"),
                MachineName = reader.StrOrNull("machine_name"),
                ExecutedBy = reader.StrOrNull("executed_by"),
                StartedAt = reader.Date("started_at"),
                FinishedAt = reader.DateOrNull("finished_at"),
                ElapsedMs = reader.LongOrNull("elapsed_ms"),
                ErrorMessage = reader.StrOrNull("error_message"),
            });
        }

        return list;
    }

    public async Task<List<JobItemRow>> GetItemsAsync(long jobId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT job_item_id, job_id, document_id, source_path, file_name, file_size, file_hash,
                   status, status_name, page_count, char_count, engine_name, language_tag,
                   skip_reason, error_message, started_at, finished_at, elapsed_ms
              FROM dbo.v_ocr_job_item_detail
             WHERE job_id = @job
             ORDER BY job_item_id
            """;

        var list = new List<JobItemRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@job", SqlDbType.BigInt).Value = jobId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new JobItemRow
            {
                JobItemId = reader.Long("job_item_id"),
                JobId = reader.Long("job_id"),
                DocumentId = reader.LongOrNull("document_id"),
                SourcePath = reader.Str("source_path"),
                FileName = reader.Str("file_name"),
                FileSize = reader.Long("file_size"),
                FileHash = reader.StrOrNull("file_hash"),
                Status = (ItemStatus)reader.Byte("status"),
                StatusName = reader.Str("status_name"),
                PageCount = reader.Int("page_count"),
                CharCount = reader.Int("char_count"),
                EngineName = reader.StrOrNull("engine_name"),
                LanguageTag = reader.StrOrNull("language_tag"),
                SkipReason = reader.StrOrNull("skip_reason"),
                ErrorMessage = reader.StrOrNull("error_message"),
                StartedAt = reader.DateOrNull("started_at"),
                FinishedAt = reader.DateOrNull("finished_at"),
                ElapsedMs = reader.LongOrNull("elapsed_ms"),
            });
        }

        return list;
    }

    public async Task<List<(DateTime CreatedAt, string Level, string Message)>> GetLogsAsync(long jobId, CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT created_at, log_level, message FROM dbo.ocr_log WHERE job_id = @job ORDER BY log_id";

        var list = new List<(DateTime, string, string)>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@job", SqlDbType.BigInt).Value = jobId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add((reader.Date("created_at"), reader.Str("log_level"), reader.Str("message")));
        }

        return list;
    }

    /// <summary>保持期間を超えた履歴を削除する。戻り値は削除したジョブ件数。</summary>
    public async Task<int> PurgeAsync(DateTime beforeDate, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("dbo.sp_ocr_purge_history", connection)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 300,
        };

        command.Parameters.Add("@before_date", SqlDbType.DateTime2).Value = beforeDate;
        var deleted = command.Parameters.Add("@deleted", SqlDbType.Int);
        deleted.Direction = ParameterDirection.Output;

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return deleted.Value is int n ? n : 0;
    }
}
