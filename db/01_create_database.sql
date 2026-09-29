/* =====================================================================
   01_create_database.sql   データベース作成
   対象 : SQL Server 2019 以降 (Express 可)
   実行 : sqlcmd -S .\SQLEXPRESS -E -i 01_create_database.sql
   ===================================================================== */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_ID(N'OcrFileManager') IS NULL
BEGIN
    PRINT N'>>> データベース OcrFileManager を作成します。';
    EXEC (N'CREATE DATABASE [OcrFileManager]');
END
ELSE
BEGIN
    PRINT N'>>> データベース OcrFileManager は既に存在します。';
END
GO
ALTER DATABASE [OcrFileManager] SET RECOVERY SIMPLE;
GO
/* 照合順序は日本語を含むため CI_AS を明示（既定値と異なる環境への保険） */
IF (SELECT collation_name FROM sys.databases WHERE name = N'OcrFileManager')
       NOT IN (N'Japanese_CI_AS', N'SQL_Latin1_General_CP1_CI_AS')
BEGIN
    PRINT N'>>> 既定以外の照合順序です。必要に応じて手動で変更してください。';
END
GO
