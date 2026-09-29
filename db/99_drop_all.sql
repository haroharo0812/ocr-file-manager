/* =====================================================================
   99_drop_all.sql   全オブジェクト削除 (検証環境の作り直し用)
   ---------------------------------------------------------------------
   !! 実行するとすべての OCR 結果と履歴が消えます。本番では使わないこと !!
   実行 : sqlcmd -S .\SQLEXPRESS -E -d OcrFileManager -i 99_drop_all.sql
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [OcrFileManager];
GO

IF EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID(N'dbo.ocr_page_result'))
    DROP FULLTEXT INDEX ON dbo.ocr_page_result;
GO

DROP PROCEDURE IF EXISTS dbo.sp_ocr_search_text_ft;
DROP PROCEDURE IF EXISTS dbo.sp_ocr_search_text;
DROP PROCEDURE IF EXISTS dbo.sp_ocr_purge_history;
DROP PROCEDURE IF EXISTS dbo.sp_ocr_job_finish;
DROP PROCEDURE IF EXISTS dbo.sp_ocr_document_apply_result;
DROP PROCEDURE IF EXISTS dbo.sp_ocr_document_upsert;
GO

DROP VIEW IF EXISTS dbo.v_ocr_document_latest;
DROP VIEW IF EXISTS dbo.v_ocr_job_item_detail;
DROP VIEW IF EXISTS dbo.v_ocr_job_history;
GO

DROP TABLE IF EXISTS dbo.ocr_text_line;
DROP TABLE IF EXISTS dbo.ocr_page_result;
DROP TABLE IF EXISTS dbo.ocr_log;
DROP TABLE IF EXISTS dbo.ocr_job_item;
DROP TABLE IF EXISTS dbo.ocr_job;
DROP TABLE IF EXISTS dbo.ocr_document;
DROP TABLE IF EXISTS dbo.mst_watch_folder;
DROP TABLE IF EXISTS dbo.mst_setting;
GO

PRINT N'>>> すべてのオブジェクトを削除しました。';
GO
