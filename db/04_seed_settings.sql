/* =====================================================================
   04_seed_settings.sql   既定設定の投入 (未登録のキーだけ追加)
   実行 : sqlcmd -S .\SQLEXPRESS -E -d OcrFileManager -i 04_seed_settings.sql
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE [OcrFileManager];
GO

DECLARE @seed TABLE (k NVARCHAR(100), v NVARCHAR(1000), d NVARCHAR(400));

INSERT INTO @seed (k, v, d) VALUES
 (N'Ocr.LanguageTag',        N'ja',        N'OCR 言語タグ。ja / en-US など。インストール済みの言語のみ指定できる'),
 (N'Ocr.EngineName',         N'WindowsOcr',N'使用する OCR エンジン名'),
 (N'Ocr.NormalizeText',      N'true',      N'日本語の文字間に入る余分な空白を詰め、全角英数を半角に整える'),
 (N'Ocr.SaveTextLines',      N'true',      N'行単位のテキストと座標を ocr_text_line に保存する'),
 (N'Pdf.RenderDpi',          N'300',       N'PDF をラスタライズするときの解像度 (150〜400 を推奨)'),
 (N'Image.MaxDimension',     N'10000',     N'この画素数を超える画像は縮小する (Windows OCR の上限)'),
 (N'Image.MinDimension',     N'1200',      N'この画素数を下回る画像は拡大して認識率を上げる'),
 (N'Run.MaxDegreeOfParallelism', N'2',     N'同時に処理するファイル数'),
 (N'Run.SkipUnchangedFiles', N'true',      N'内容ハッシュが前回と同じで成功済みのファイルはスキップする'),
 (N'Run.MaxFileSizeMb',      N'200',       N'この容量を超えるファイルはスキップする'),
 (N'Scan.TargetExtensions',  N'.pdf;.tif;.tiff;.png;.jpg;.jpeg;.bmp;.gif', N'OCR 対象の拡張子'),
 (N'Scan.ExcludeFolders',    N'$RECYCLE.BIN;System Volume Information;.git;node_modules;obj;bin', N'走査対象から外すフォルダ名'),
 (N'History.RetentionDays',  N'365',       N'履歴の保持日数 (パージ処理で参照する)');

INSERT INTO dbo.mst_setting (setting_key, setting_value, description)
SELECT s.k, s.v, s.d
  FROM @seed AS s
 WHERE NOT EXISTS (SELECT 1 FROM dbo.mst_setting AS m WHERE m.setting_key = s.k);

SELECT setting_key, setting_value, description FROM dbo.mst_setting ORDER BY setting_key;
GO

PRINT N'>>> 既定設定の投入が完了しました。';
GO
