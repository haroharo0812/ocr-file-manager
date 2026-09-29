using System.Data;
using Microsoft.Data.SqlClient;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Ocr;

namespace OcrFileManager.Core.Data;

/// <summary>ocr_page_result / ocr_text_line の読み書き。</summary>
public sealed class ResultRepository
{
    private readonly Database _database;

    public ResultRepository(Database database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <summary>
    /// 1 ファイル分のページ結果をまとめて保存する。
    /// 同じ job_item_id の既存結果があれば置き換える (再実行時)。
    /// </summary>
    public async Task SavePagesAsync(
        long jobItemId,
        long? documentId,
        IReadOnlyList<PageOcrResult> pages,
        bool saveTextLines,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pages);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await using (var delete = new SqlCommand("DELETE FROM dbo.ocr_page_result WHERE job_item_id = @item", connection, transaction))
            {
                delete.Parameters.Add("@item", SqlDbType.BigInt).Value = jobItemId;
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            const string insertPage = """
                INSERT INTO dbo.ocr_page_result
                    (job_item_id, document_id, page_no, text_content, char_count, line_count,
                     image_width, image_height, scale_ratio, text_angle, elapsed_ms)
                VALUES
                    (@item, @doc, @page, @text, @chars, @lines, @w, @h, @scale, @angle, @elapsed);
                SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                """;

            var lineTable = saveTextLines ? CreateTextLineTable() : null;

            foreach (var page in pages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                long pageResultId;
                await using (var command = new SqlCommand(insertPage, connection, transaction))
                {
                    command.Parameters.Add("@item", SqlDbType.BigInt).Value = jobItemId;
                    command.Parameters.Add("@doc", SqlDbType.BigInt).Value = (object?)documentId ?? DBNull.Value;
                    command.Parameters.Add("@page", SqlDbType.Int).Value = page.PageNo;
                    command.Parameters.Add("@text", SqlDbType.NVarChar, -1).Value = page.Text ?? string.Empty;
                    command.Parameters.Add("@chars", SqlDbType.Int).Value = page.CharCount;
                    command.Parameters.Add("@lines", SqlDbType.Int).Value = page.LineCount;
                    command.Parameters.Add("@w", SqlDbType.Int).Value = page.ImageWidth;
                    command.Parameters.Add("@h", SqlDbType.Int).Value = page.ImageHeight;
                    command.Parameters.Add("@scale", SqlDbType.Float).Value = page.ScaleRatio;
                    command.Parameters.Add("@angle", SqlDbType.Float).Value = (object?)page.TextAngle ?? DBNull.Value;
                    command.Parameters.Add("@elapsed", SqlDbType.BigInt).Value = page.ElapsedMs;

                    pageResultId = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                }

                if (lineTable is null) continue;

                foreach (var line in page.Lines)
                {
                    lineTable.Rows.Add(
                        pageResultId,
                        line.LineNo,
                        line.Text.Length > 2000 ? line.Text[..2000] : line.Text,
                        line.WordCount,
                        line.X,
                        line.Y,
                        line.Width,
                        line.Height);
                }
            }

            if (lineTable is { Rows.Count: > 0 })
            {
                using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction)
                {
                    DestinationTableName = "dbo.ocr_text_line",
                    BatchSize = 2000,
                    BulkCopyTimeout = 180,
                };

                foreach (DataColumn column in lineTable.Columns)
                {
                    bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                }

                await bulk.WriteToServerAsync(lineTable, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static DataTable CreateTextLineTable()
    {
        var table = new DataTable();
        table.Columns.Add("page_result_id", typeof(long));
        table.Columns.Add("line_no", typeof(int));
        table.Columns.Add("text_content", typeof(string));
        table.Columns.Add("word_count", typeof(int));
        table.Columns.Add("bbox_x", typeof(int));
        table.Columns.Add("bbox_y", typeof(int));
        table.Columns.Add("bbox_width", typeof(int));
        table.Columns.Add("bbox_height", typeof(int));
        return table;
    }

    /// <summary>ジョブ明細に紐づくページ結果を取得する。</summary>
    public async Task<List<PageResultRow>> GetPagesAsync(long jobItemId, bool includeText = true, CancellationToken cancellationToken = default)
    {
        var textColumn = includeText ? "text_content" : "CAST(N'' AS NVARCHAR(MAX)) AS text_content";
        var sql = $"""
            SELECT page_result_id, job_item_id, document_id, page_no, {textColumn},
                   char_count, line_count, image_width, image_height, scale_ratio, text_angle, elapsed_ms, created_at
              FROM dbo.ocr_page_result
             WHERE job_item_id = @item
             ORDER BY page_no
            """;

        var list = new List<PageResultRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@item", SqlDbType.BigInt).Value = jobItemId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new PageResultRow
            {
                PageResultId = reader.Long("page_result_id"),
                JobItemId = reader.Long("job_item_id"),
                DocumentId = reader.LongOrNull("document_id"),
                PageNo = reader.Int("page_no"),
                TextContent = reader.Str("text_content"),
                CharCount = reader.Int("char_count"),
                LineCount = reader.Int("line_count"),
                ImageWidth = reader.IntOrNull("image_width"),
                ImageHeight = reader.IntOrNull("image_height"),
                ScaleRatio = reader.DoubleOrNull("scale_ratio"),
                TextAngle = reader.DoubleOrNull("text_angle"),
                ElapsedMs = reader.LongOrNull("elapsed_ms"),
                CreatedAt = reader.Date("created_at"),
            });
        }

        return list;
    }

    /// <summary>1 ページの本文だけを取る。</summary>
    public async Task<string> GetPageTextAsync(long pageResultId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(
            "SELECT text_content FROM dbo.ocr_page_result WHERE page_result_id = @id", connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = pageResultId;

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value as string ?? string.Empty;
    }

    /// <summary>ジョブ明細の全ページを 1 本のテキストに連結する。</summary>
    public async Task<string> GetItemTextAsync(long jobItemId, CancellationToken cancellationToken = default)
    {
        var pages = await GetPagesAsync(jobItemId, includeText: true, cancellationToken).ConfigureAwait(false);
        if (pages.Count == 0) return string.Empty;
        if (pages.Count == 1) return pages[0].TextContent;

        var builder = new System.Text.StringBuilder();
        foreach (var page in pages)
        {
            builder.AppendLine($"----- {page.PageNo} ページ -----");
            builder.AppendLine(page.TextContent);
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 文書に紐づく「最も新しい本文」を返す。
    /// 直近の実行がスキップだった場合でも、その前に成功したときのテキストを拾えるようにする。
    /// </summary>
    public async Task<string> GetLatestDocumentTextAsync(long documentId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (1) job_item_id
              FROM dbo.ocr_page_result
             WHERE document_id = @id
             ORDER BY created_at DESC, page_result_id DESC
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = documentId;

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (value is null || value == DBNull.Value) return string.Empty;

        return await GetItemTextAsync(Convert.ToInt64(value), cancellationToken).ConfigureAwait(false);
    }

    public async Task<List<TextLineRow>> GetTextLinesAsync(long pageResultId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT text_line_id, page_result_id, line_no, text_content, word_count,
                   bbox_x, bbox_y, bbox_width, bbox_height
              FROM dbo.ocr_text_line
             WHERE page_result_id = @id
             ORDER BY line_no
            """;

        var list = new List<TextLineRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = pageResultId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new TextLineRow
            {
                TextLineId = reader.Long("text_line_id"),
                PageResultId = reader.Long("page_result_id"),
                LineNo = reader.Int("line_no"),
                TextContent = reader.Str("text_content"),
                WordCount = reader.Int("word_count"),
                BBoxX = reader.IntOrNull("bbox_x"),
                BBoxY = reader.IntOrNull("bbox_y"),
                BBoxWidth = reader.IntOrNull("bbox_width"),
                BBoxHeight = reader.IntOrNull("bbox_height"),
            });
        }

        return list;
    }

    /// <summary>OCR 本文のキーワード検索 (空白区切りの AND)。</summary>
    public async Task<List<SearchHitRow>> SearchAsync(string keyword, int top = 200, CancellationToken cancellationToken = default)
    {
        var list = new List<SearchHitRow>();
        if (string.IsNullOrWhiteSpace(keyword)) return list;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("dbo.sp_ocr_search_text", connection)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 120,
        };

        command.Parameters.Add("@keyword", SqlDbType.NVarChar, 400).Value = keyword.Trim();
        command.Parameters.Add("@top", SqlDbType.Int).Value = Math.Clamp(top, 1, 5000);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new SearchHitRow
            {
                DocumentId = reader.LongOrNull("document_id"),
                FilePath = reader.Str("file_path"),
                FileName = reader.Str("file_name"),
                PageResultId = reader.Long("page_result_id"),
                PageNo = reader.Int("page_no"),
                CharCount = reader.Int("char_count"),
                CreatedAt = reader.Date("created_at"),
                JobId = reader.Long("job_id"),
                JobItemId = reader.Long("job_item_id"),
                TextPreview = reader.Str("text_preview"),
            });
        }

        return list;
    }
}
