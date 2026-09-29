/* =====================================================================
   90_optional_fulltext.sql   (任意) 全文検索インデックスの作成
   ---------------------------------------------------------------------
   前提 : SQL Server に Full-Text Search 機能がインストールされていること。
          未インストールの場合は下の確認クエリが 0 を返すため、
          SQL Server セットアップで「フルテキストとセマンティック抽出」を追加する。
   未導入でもアプリは動作する (sp_ocr_search_text が LIKE 検索で動く)。
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [OcrFileManager];
GO

IF SERVERPROPERTY('IsFullTextInstalled') <> 1
BEGIN
    PRINT N'>>> Full-Text Search が未インストールのため、このスクリプトは何もしません。';
    SET NOEXEC ON;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = N'ft_ocr_catalog')
    CREATE FULLTEXT CATALOG ft_ocr_catalog AS DEFAULT;
GO

IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID(N'dbo.ocr_page_result'))
    CREATE FULLTEXT INDEX ON dbo.ocr_page_result
        (text_content LANGUAGE 1041)              -- 1041 = 日本語
        KEY INDEX PK_ocr_page_result
        ON ft_ocr_catalog
        WITH CHANGE_TRACKING AUTO;
GO

/* 全文検索版の検索プロシージャ。導入後はアプリ設定で切り替えて使える */
CREATE OR ALTER PROCEDURE dbo.sp_ocr_search_text_ft
    @keyword NVARCHAR(400),
    @top     INT = 200
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @q NVARCHAR(500) = N'"' + REPLACE(@keyword, N'"', N'') + N'"';

    SELECT TOP (@top)
           d.document_id, d.file_path, d.file_name,
           p.page_result_id, p.page_no, p.char_count, p.created_at,
           i.job_id, i.job_item_id,
           LEFT(p.text_content, 400) AS text_preview,
           ft.RANK AS rank_score
      FROM CONTAINSTABLE(dbo.ocr_page_result, text_content, @q) AS ft
      INNER JOIN dbo.ocr_page_result AS p ON p.page_result_id = ft.[KEY]
      INNER JOIN dbo.ocr_job_item    AS i ON i.job_item_id    = p.job_item_id
       LEFT JOIN dbo.ocr_document    AS d ON d.document_id    = p.document_id
     ORDER BY ft.RANK DESC, p.created_at DESC;
END
GO

SET NOEXEC OFF;
GO
PRINT N'>>> 全文検索の設定処理を終了しました。';
GO
