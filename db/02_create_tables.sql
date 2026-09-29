/* =====================================================================
   02_create_tables.sql   テーブル / ビュー / インデックス 作成
   実行 : sqlcmd -S .\SQLEXPRESS -E -d OcrFileManager -i 02_create_tables.sql
   ※ 再実行可能 (存在チェック付き)
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [OcrFileManager];
GO

/* ---------------------------------------------------------------------
   mst_setting : アプリ設定 (画面から変更できる実行時パラメータ)
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.mst_setting', N'U') IS NULL
BEGIN
CREATE TABLE dbo.mst_setting
(
    setting_key    NVARCHAR(100)  NOT NULL,
    setting_value  NVARCHAR(1000) NULL,
    description    NVARCHAR(400)  NULL,
    updated_at     DATETIME2(3)   NOT NULL CONSTRAINT DF_mst_setting_updated DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_mst_setting PRIMARY KEY CLUSTERED (setting_key)
);
END
GO

/* ---------------------------------------------------------------------
   mst_watch_folder : 一括OCR対象として登録しておくフォルダ
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.mst_watch_folder', N'U') IS NULL
BEGIN
CREATE TABLE dbo.mst_watch_folder
(
    folder_id          INT            NOT NULL IDENTITY(1,1),
    folder_path        NVARCHAR(400)  NOT NULL,
    include_subfolders BIT            NOT NULL CONSTRAINT DF_watch_sub    DEFAULT (1),
    file_filter        NVARCHAR(400)  NULL,
    is_enabled         BIT            NOT NULL CONSTRAINT DF_watch_enable DEFAULT (1),
    note               NVARCHAR(400)  NULL,
    last_run_at        DATETIME2(3)   NULL,
    created_at         DATETIME2(3)   NOT NULL CONSTRAINT DF_watch_created DEFAULT (SYSDATETIME()),
    updated_at         DATETIME2(3)   NOT NULL CONSTRAINT DF_watch_updated DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_mst_watch_folder PRIMARY KEY CLUSTERED (folder_id)
);
CREATE UNIQUE INDEX UX_mst_watch_folder_path ON dbo.mst_watch_folder (folder_path);
END
GO

/* ---------------------------------------------------------------------
   ocr_document : OCR 対象ファイル (実ファイル 1 件 = 1 行)
     path_key  … パスを大文字化した SHA2_256。Windows の大小非依存で一意化する。
                 計算列にすると DML 時に SET QUOTED_IDENTIFIER ON を強制するため通常列とし、
                 dbo.sp_ocr_document_upsert が値を作って格納する。
     file_hash … 中身の SHA2_256。同一内容の再OCRをスキップする判定に使う
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_document', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_document
(
    document_id        BIGINT         NOT NULL IDENTITY(1,1),
    file_path          NVARCHAR(1000) NOT NULL,
    path_key           CHAR(64)       NOT NULL,
    file_name          NVARCHAR(260)  NOT NULL,
    folder_path        NVARCHAR(400)  NOT NULL,
    file_extension     NVARCHAR(20)   NOT NULL,
    file_size          BIGINT         NOT NULL,
    file_hash          CHAR(64)       NULL,
    file_modified_at   DATETIME2(3)   NULL,
    page_count         INT            NOT NULL CONSTRAINT DF_doc_page   DEFAULT (0),
    total_char_count   INT            NOT NULL CONSTRAINT DF_doc_char   DEFAULT (0),
    latest_status      TINYINT        NOT NULL CONSTRAINT DF_doc_status DEFAULT (0),
    latest_job_id      BIGINT         NULL,
    latest_job_item_id BIGINT         NULL,
    latest_ocr_at      DATETIME2(3)   NULL,
    ocr_count          INT            NOT NULL CONSTRAINT DF_doc_cnt    DEFAULT (0),
    created_at         DATETIME2(3)   NOT NULL CONSTRAINT DF_doc_created DEFAULT (SYSDATETIME()),
    updated_at         DATETIME2(3)   NOT NULL CONSTRAINT DF_doc_updated DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_ocr_document PRIMARY KEY CLUSTERED (document_id)
);
CREATE UNIQUE INDEX UX_ocr_document_path_key ON dbo.ocr_document (path_key);
CREATE INDEX IX_ocr_document_file_name ON dbo.ocr_document (file_name);
CREATE INDEX IX_ocr_document_hash      ON dbo.ocr_document (file_hash);
CREATE INDEX IX_ocr_document_status    ON dbo.ocr_document (latest_status, latest_ocr_at DESC);
CREATE INDEX IX_ocr_document_folder    ON dbo.ocr_document (folder_path);
END
GO

/* ---------------------------------------------------------------------
   ocr_job : 実行単位の履歴 (画面の 1 回の実行 = 1 行)
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_job', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_job
(
    job_id           BIGINT         NOT NULL IDENTITY(1,1),
    job_type         TINYINT        NOT NULL,
    job_name         NVARCHAR(200)  NULL,
    target_path      NVARCHAR(1000) NULL,
    options_json     NVARCHAR(MAX)  NULL,
    status           TINYINT        NOT NULL CONSTRAINT DF_job_status  DEFAULT (1),
    total_count      INT            NOT NULL CONSTRAINT DF_job_total   DEFAULT (0),
    success_count    INT            NOT NULL CONSTRAINT DF_job_success DEFAULT (0),
    failed_count     INT            NOT NULL CONSTRAINT DF_job_failed  DEFAULT (0),
    skipped_count    INT            NOT NULL CONSTRAINT DF_job_skipped DEFAULT (0),
    total_page_count INT            NOT NULL CONSTRAINT DF_job_pages   DEFAULT (0),
    total_char_count INT            NOT NULL CONSTRAINT DF_job_chars   DEFAULT (0),
    engine_name      NVARCHAR(100)  NULL,
    language_tag     NVARCHAR(40)   NULL,
    machine_name     NVARCHAR(100)  NULL,
    executed_by      NVARCHAR(200)  NULL,
    started_at       DATETIME2(3)   NOT NULL CONSTRAINT DF_job_started DEFAULT (SYSDATETIME()),
    finished_at      DATETIME2(3)   NULL,
    elapsed_ms       BIGINT         NULL,
    error_message    NVARCHAR(MAX)  NULL,
    CONSTRAINT PK_ocr_job PRIMARY KEY CLUSTERED (job_id)
);
CREATE INDEX IX_ocr_job_started ON dbo.ocr_job (started_at DESC);
CREATE INDEX IX_ocr_job_status  ON dbo.ocr_job (status, started_at DESC);
CREATE INDEX IX_ocr_job_type    ON dbo.ocr_job (job_type, started_at DESC);
END
GO

/* ---------------------------------------------------------------------
   ocr_job_item : ジョブ × ファイル の明細
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_job_item', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_job_item
(
    job_item_id   BIGINT         NOT NULL IDENTITY(1,1),
    job_id        BIGINT         NOT NULL,
    document_id   BIGINT         NULL,
    source_path   NVARCHAR(1000) NOT NULL,
    file_name     NVARCHAR(260)  NOT NULL,
    file_size     BIGINT         NOT NULL CONSTRAINT DF_item_size   DEFAULT (0),
    file_hash     CHAR(64)       NULL,
    status        TINYINT        NOT NULL CONSTRAINT DF_item_status DEFAULT (0),
    page_count    INT            NOT NULL CONSTRAINT DF_item_page   DEFAULT (0),
    char_count    INT            NOT NULL CONSTRAINT DF_item_char   DEFAULT (0),
    engine_name   NVARCHAR(100)  NULL,
    language_tag  NVARCHAR(40)   NULL,
    skip_reason   NVARCHAR(200)  NULL,
    error_message NVARCHAR(MAX)  NULL,
    started_at    DATETIME2(3)   NULL,
    finished_at   DATETIME2(3)   NULL,
    elapsed_ms    BIGINT         NULL,
    created_at    DATETIME2(3)   NOT NULL CONSTRAINT DF_item_created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_ocr_job_item PRIMARY KEY CLUSTERED (job_item_id),
    CONSTRAINT FK_ocr_job_item_job FOREIGN KEY (job_id)      REFERENCES dbo.ocr_job (job_id) ON DELETE CASCADE,
    CONSTRAINT FK_ocr_job_item_doc FOREIGN KEY (document_id) REFERENCES dbo.ocr_document (document_id)
);
CREATE INDEX IX_ocr_job_item_job    ON dbo.ocr_job_item (job_id, job_item_id);
CREATE INDEX IX_ocr_job_item_doc    ON dbo.ocr_job_item (document_id, job_item_id DESC);
CREATE INDEX IX_ocr_job_item_status ON dbo.ocr_job_item (status, created_at DESC);
END
GO

/* ---------------------------------------------------------------------
   ocr_page_result : ページ単位の OCR 本文
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_page_result', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_page_result
(
    page_result_id BIGINT        NOT NULL IDENTITY(1,1),
    job_item_id    BIGINT        NOT NULL,
    document_id    BIGINT        NULL,
    page_no        INT           NOT NULL,
    text_content   NVARCHAR(MAX) NULL,
    char_count     INT           NOT NULL CONSTRAINT DF_page_char DEFAULT (0),
    line_count     INT           NOT NULL CONSTRAINT DF_page_line DEFAULT (0),
    image_width    INT           NULL,
    image_height   INT           NULL,
    scale_ratio    FLOAT         NULL,
    text_angle     FLOAT         NULL,
    elapsed_ms     BIGINT        NULL,
    created_at     DATETIME2(3)  NOT NULL CONSTRAINT DF_page_created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_ocr_page_result PRIMARY KEY CLUSTERED (page_result_id),
    CONSTRAINT FK_ocr_page_result_item FOREIGN KEY (job_item_id) REFERENCES dbo.ocr_job_item (job_item_id) ON DELETE CASCADE
);
CREATE UNIQUE INDEX UX_ocr_page_result_item_page ON dbo.ocr_page_result (job_item_id, page_no);
CREATE INDEX IX_ocr_page_result_doc ON dbo.ocr_page_result (document_id, page_no);
END
GO

/* ---------------------------------------------------------------------
   ocr_text_line : 行単位のテキストと座標 (設定 SaveTextLines = true のときだけ記録)
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_text_line', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_text_line
(
    text_line_id   BIGINT         NOT NULL IDENTITY(1,1),
    page_result_id BIGINT         NOT NULL,
    line_no        INT            NOT NULL,
    text_content   NVARCHAR(2000) NULL,
    word_count     INT            NOT NULL CONSTRAINT DF_line_word DEFAULT (0),
    bbox_x         INT            NULL,
    bbox_y         INT            NULL,
    bbox_width     INT            NULL,
    bbox_height    INT            NULL,
    CONSTRAINT PK_ocr_text_line PRIMARY KEY CLUSTERED (text_line_id),
    CONSTRAINT FK_ocr_text_line_page FOREIGN KEY (page_result_id) REFERENCES dbo.ocr_page_result (page_result_id) ON DELETE CASCADE
);
CREATE INDEX IX_ocr_text_line_page ON dbo.ocr_text_line (page_result_id, line_no);
END
GO

/* ---------------------------------------------------------------------
   ocr_log : 実行ログ (画面のログ欄と同じ内容を残す)
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ocr_log', N'U') IS NULL
BEGIN
CREATE TABLE dbo.ocr_log
(
    log_id      BIGINT        NOT NULL IDENTITY(1,1),
    job_id      BIGINT        NULL,
    job_item_id BIGINT        NULL,
    log_level   NVARCHAR(10)  NOT NULL CONSTRAINT DF_log_level DEFAULT (N'INFO'),
    message     NVARCHAR(MAX) NOT NULL,
    created_at  DATETIME2(3)  NOT NULL CONSTRAINT DF_log_created DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_ocr_log PRIMARY KEY CLUSTERED (log_id)
);
CREATE INDEX IX_ocr_log_job ON dbo.ocr_log (job_id, log_id);
END
GO

/* =====================================================================
   ビュー
   ===================================================================== */
CREATE OR ALTER VIEW dbo.v_ocr_job_history
AS
SELECT
    j.job_id,
    j.job_type,
    CASE j.job_type WHEN 1 THEN N'ファイル選択' WHEN 2 THEN N'フォルダ一括' WHEN 3 THEN N'再実行' ELSE N'不明' END AS job_type_name,
    j.job_name,
    j.target_path,
    j.status,
    CASE j.status WHEN 1 THEN N'実行中' WHEN 2 THEN N'完了' WHEN 3 THEN N'失敗' WHEN 4 THEN N'中止' ELSE N'不明' END AS status_name,
    j.total_count, j.success_count, j.failed_count, j.skipped_count,
    j.total_page_count, j.total_char_count,
    j.engine_name, j.language_tag, j.machine_name, j.executed_by,
    j.started_at, j.finished_at, j.elapsed_ms,
    CAST(j.elapsed_ms / 1000.0 AS DECIMAL(18,2)) AS elapsed_sec,
    j.error_message
FROM dbo.ocr_job AS j;
GO

CREATE OR ALTER VIEW dbo.v_ocr_job_item_detail
AS
SELECT
    i.job_item_id, i.job_id, i.document_id,
    j.job_type, j.started_at AS job_started_at,
    i.source_path, i.file_name, i.file_size, i.file_hash,
    i.status,
    CASE i.status WHEN 0 THEN N'待機' WHEN 1 THEN N'実行中' WHEN 2 THEN N'成功' WHEN 3 THEN N'失敗' WHEN 4 THEN N'スキップ' ELSE N'不明' END AS status_name,
    i.page_count, i.char_count, i.engine_name, i.language_tag,
    i.skip_reason, i.error_message,
    i.started_at, i.finished_at, i.elapsed_ms
FROM dbo.ocr_job_item AS i
INNER JOIN dbo.ocr_job AS j ON j.job_id = i.job_id;
GO

CREATE OR ALTER VIEW dbo.v_ocr_document_latest
AS
SELECT
    d.document_id, d.file_path, d.file_name, d.folder_path, d.file_extension,
    d.file_size, d.file_hash, d.file_modified_at,
    d.page_count, d.total_char_count, d.ocr_count,
    d.latest_status,
    CASE d.latest_status WHEN 0 THEN N'未処理' WHEN 1 THEN N'実行中' WHEN 2 THEN N'成功' WHEN 3 THEN N'失敗' WHEN 4 THEN N'スキップ' ELSE N'不明' END AS latest_status_name,
    d.latest_job_id, d.latest_job_item_id, d.latest_ocr_at,
    d.created_at, d.updated_at
FROM dbo.ocr_document AS d;
GO

PRINT N'>>> テーブル / ビューの作成が完了しました。';
GO
