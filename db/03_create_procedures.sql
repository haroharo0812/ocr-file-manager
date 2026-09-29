/* =====================================================================
   03_create_procedures.sql   ストアドプロシージャ
   実行 : sqlcmd -S .\SQLEXPRESS -E -d OcrFileManager -i 03_create_procedures.sql
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [OcrFileManager];
GO

/* ---------------------------------------------------------------------
   sp_ocr_document_upsert
     ファイル情報を登録 / 更新し document_id を返す。
     併せて「前回の状態」も返すため、呼び出し側は 1 往復でスキップ判定ができる。
   --------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_document_upsert
    @file_path        NVARCHAR(1000),
    @file_name        NVARCHAR(260),
    @folder_path      NVARCHAR(400),
    @file_extension   NVARCHAR(20),
    @file_size        BIGINT,
    @file_hash        CHAR(64)     = NULL,
    @file_modified_at DATETIME2(3) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @path_key CHAR(64) = CONVERT(CHAR(64), HASHBYTES('SHA2_256', UPPER(@file_path)), 2);

    DECLARE @document_id   BIGINT,
            @prev_status   TINYINT,
            @prev_hash     CHAR(64),
            @prev_ocr_at   DATETIME2(3),
            @prev_job_item BIGINT;

    SELECT @document_id   = document_id,
           @prev_status   = latest_status,
           @prev_hash     = file_hash,
           @prev_ocr_at   = latest_ocr_at,
           @prev_job_item = latest_job_item_id
      FROM dbo.ocr_document
     WHERE path_key = @path_key;

    IF @document_id IS NULL
    BEGIN
        BEGIN TRY
            INSERT INTO dbo.ocr_document
                (file_path, path_key, file_name, folder_path, file_extension, file_size, file_hash, file_modified_at)
            VALUES
                (@file_path, @path_key, @file_name, @folder_path, @file_extension, @file_size, @file_hash, @file_modified_at);

            SET @document_id = CAST(SCOPE_IDENTITY() AS BIGINT);
        END TRY
        BEGIN CATCH
            /* 並列実行で同じパスが同時に登録された場合は既存行を採用する */
            IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;

            SELECT @document_id = document_id,
                   @prev_status = latest_status,
                   @prev_hash   = file_hash
              FROM dbo.ocr_document
             WHERE path_key = @path_key;
        END CATCH
    END
    ELSE
    BEGIN
        UPDATE dbo.ocr_document
           SET file_path        = @file_path,   -- 大小の表記揺れを最新に合わせる
               file_name        = @file_name,
               folder_path      = @folder_path,
               file_extension   = @file_extension,
               file_size        = @file_size,
               file_hash        = ISNULL(@file_hash, file_hash),
               file_modified_at = ISNULL(@file_modified_at, file_modified_at),
               updated_at       = SYSDATETIME()
         WHERE document_id = @document_id;
    END

    SELECT @document_id           AS document_id,
           ISNULL(@prev_status, 0) AS prev_status,
           @prev_hash             AS prev_file_hash,
           @prev_ocr_at           AS prev_ocr_at,
           @prev_job_item         AS prev_job_item_id;
END
GO

/* ---------------------------------------------------------------------
   sp_ocr_document_apply_result
     OCR 完了後の最新状態を ocr_document に反映する。
   --------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_document_apply_result
    @document_id BIGINT,
    @job_id      BIGINT,
    @job_item_id BIGINT,
    @status      TINYINT,
    @page_count  INT = 0,
    @char_count  INT = 0,
    @file_hash   CHAR(64) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.ocr_document
       SET latest_status      = @status,
           latest_job_id      = @job_id,
           latest_job_item_id = @job_item_id,
           latest_ocr_at      = CASE WHEN @status IN (2, 3) THEN SYSDATETIME() ELSE latest_ocr_at END,
           page_count         = CASE WHEN @status = 2 THEN @page_count ELSE page_count END,
           total_char_count   = CASE WHEN @status = 2 THEN @char_count ELSE total_char_count END,
           file_hash          = ISNULL(@file_hash, file_hash),
           ocr_count          = ocr_count + CASE WHEN @status = 2 THEN 1 ELSE 0 END,
           updated_at         = SYSDATETIME()
     WHERE document_id = @document_id;
END
GO

/* ---------------------------------------------------------------------
   sp_ocr_job_finish
     明細を集計してジョブを締める。
     @status : 2=完了 3=失敗 4=中止 (NULL なら失敗有無から自動判定)
   --------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_job_finish
    @job_id        BIGINT,
    @status        TINYINT       = NULL,
    @error_message NVARCHAR(MAX) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @total INT, @success INT, @failed INT, @skipped INT, @pages INT, @chars INT;

    SELECT @total   = COUNT(*),
           @success = SUM(CASE WHEN status = 2 THEN 1 ELSE 0 END),
           @failed  = SUM(CASE WHEN status = 3 THEN 1 ELSE 0 END),
           @skipped = SUM(CASE WHEN status = 4 THEN 1 ELSE 0 END),
           @pages   = SUM(page_count),
           @chars   = SUM(char_count)
      FROM dbo.ocr_job_item
     WHERE job_id = @job_id;

    IF @status IS NULL
        SET @status = CASE WHEN ISNULL(@failed, 0) > 0 AND ISNULL(@success, 0) = 0 THEN 3 ELSE 2 END;

    UPDATE dbo.ocr_job
       SET status           = @status,
           total_count      = ISNULL(@total, 0),
           success_count    = ISNULL(@success, 0),
           failed_count     = ISNULL(@failed, 0),
           skipped_count    = ISNULL(@skipped, 0),
           total_page_count = ISNULL(@pages, 0),
           total_char_count = ISNULL(@chars, 0),
           finished_at      = SYSDATETIME(),
           elapsed_ms       = DATEDIFF_BIG(MILLISECOND, started_at, SYSDATETIME()),
           error_message    = ISNULL(@error_message, error_message)
     WHERE job_id = @job_id;
END
GO

/* ---------------------------------------------------------------------
   sp_ocr_search_text
     OCR 本文のキーワード検索。全文検索インデックス無しでも動くよう LIKE を使う。
     @keyword は空白区切りの AND 条件 (最大 5 語)。
   --------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_search_text
    @keyword NVARCHAR(400),
    @top     INT = 200
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @words TABLE (word NVARCHAR(200));
    INSERT INTO @words (word)
    SELECT TOP (5) LTRIM(RTRIM(value))
      FROM STRING_SPLIT(REPLACE(@keyword, N'　', N' '), N' ')
     WHERE LTRIM(RTRIM(value)) <> N'';

    IF NOT EXISTS (SELECT 1 FROM @words) RETURN;

    DECLARE @cnt INT = (SELECT COUNT(*) FROM @words);

    ;WITH hit AS
    (
        SELECT p.page_result_id
          FROM dbo.ocr_page_result AS p
         CROSS APPLY (SELECT COUNT(*) AS c
                        FROM @words AS w
                       WHERE p.text_content LIKE N'%' + w.word + N'%') AS m
         WHERE m.c = @cnt
    )
    SELECT TOP (@top)
           d.document_id,
           d.file_path,
           d.file_name,
           p.page_result_id,
           p.page_no,
           p.char_count,
           p.created_at,
           i.job_id,
           i.job_item_id,
           LEFT(p.text_content, 400) AS text_preview
      FROM hit
      INNER JOIN dbo.ocr_page_result AS p ON p.page_result_id = hit.page_result_id
      INNER JOIN dbo.ocr_job_item    AS i ON i.job_item_id    = p.job_item_id
       LEFT JOIN dbo.ocr_document    AS d ON d.document_id    = p.document_id
     ORDER BY p.created_at DESC, p.page_no;
END
GO

/* ---------------------------------------------------------------------
   sp_ocr_purge_history
     指定日より古いジョブ履歴を削除する (明細・本文・行は連鎖削除)。
   --------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_purge_history
    @before_date DATETIME2(3),
    @deleted     INT = NULL OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM dbo.ocr_log WHERE created_at < @before_date;

    DELETE FROM dbo.ocr_job WHERE started_at < @before_date;
    SET @deleted = @@ROWCOUNT;

    /* 参照が消えた文書の最新情報を整える */
    UPDATE d
       SET latest_job_id      = NULL,
           latest_job_item_id = NULL,
           updated_at         = SYSDATETIME()
      FROM dbo.ocr_document AS d
     WHERE d.latest_job_item_id IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.ocr_job_item AS i WHERE i.job_item_id = d.latest_job_item_id);
END
GO

PRINT N'>>> ストアドプロシージャの作成が完了しました。';
GO
