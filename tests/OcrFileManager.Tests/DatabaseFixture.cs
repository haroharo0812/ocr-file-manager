using Microsoft.Data.SqlClient;
using OcrFileManager.Core.Data;
using SkiaSharp;

namespace OcrFileManager.Tests;

/// <summary>
/// 結合テスト用の実 DB。専用のデータベース (OcrFileManagerTest) を作って使い、最後に削除する。
/// SQL Server に接続できない環境では <see cref="Available"/> が false になり、各テストはスキップする。
/// </summary>
public sealed class DatabaseFixture : IDisposable
{
    public const string DatabaseName = "OcrFileManagerTest";

    public DatabaseFixture()
    {
        ConnectionString = Environment.GetEnvironmentVariable("OCRTEST_CONNECTION")
            ?? $@"Server=.\SQLEXPRESS;Database={DatabaseName};Integrated Security=true;TrustServerCertificate=true;Encrypt=true;Connect Timeout=10;Application Name=OcrFileManagerTest";

        Database = new Database(ConnectionString);

        try
        {
            new DatabaseInitializer(Database).InitializeAsync().GetAwaiter().GetResult();
            Available = Database.SchemaExistsAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Available = false;
            SkipReason = $"SQL Server に接続できないためスキップします: {ex.Message}";
        }

        WorkFolder = Path.Combine(Path.GetTempPath(), "ocrtest_db_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(WorkFolder);
    }

    public string ConnectionString { get; }

    public Database Database { get; }

    public bool Available { get; }

    public string? SkipReason { get; }

    /// <summary>テスト用のサンプルファイルを置く一時フォルダ。</summary>
    public string WorkFolder { get; }

    /// <summary>テーブルの中身だけを消す (テスト間の独立性確保)。</summary>
    public async Task TruncateAsync()
    {
        if (!Available) return;

        const string sql = """
            DELETE FROM dbo.ocr_log;
            DELETE FROM dbo.ocr_text_line;
            DELETE FROM dbo.ocr_page_result;
            DELETE FROM dbo.ocr_job_item;
            DELETE FROM dbo.ocr_job;
            DELETE FROM dbo.ocr_document;
            DELETE FROM dbo.mst_watch_folder;
            """;

        await using var connection = await Database.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>日本語の文字を描いた PNG を作る。</summary>
    public string CreateSampleImage(string fileName, params string[] lines)
    {
        var path = Path.Combine(WorkFolder, fileName);
        var typeface = SKTypeface.FromFamilyName("Yu Gothic") ?? SKTypeface.FromFamilyName("MS Gothic") ?? SKTypeface.Default;

        using var bitmap = new SKBitmap(new SKImageInfo(1400, 200 + (lines.Length * 90), SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var font = new SKFont(typeface, 56);

            float y = 110;
            foreach (var line in lines)
            {
                canvas.DrawText(line, 70, y, SKTextAlign.Left, font, paint);
                y += 90;
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>ページ数を指定して PDF を作る。</summary>
    public string CreateSamplePdf(string fileName, int pageCount, string titlePrefix = "テスト文書")
    {
        var path = Path.Combine(WorkFolder, fileName);
        var typeface = SKTypeface.FromFamilyName("Yu Gothic") ?? SKTypeface.Default;

        using var stream = File.Create(path);
        using var document = SKDocument.CreatePdf(stream);

        for (int page = 1; page <= pageCount; page++)
        {
            var canvas = document.BeginPage(595, 842);
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var font = new SKFont(typeface, 24);
            canvas.DrawText($"{titlePrefix} {page} ページ", 60, 120, SKTextAlign.Left, font, paint);
            document.EndPage();
        }

        document.Close();
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(WorkFolder)) Directory.Delete(WorkFolder, true);
        }
        catch (IOException)
        {
        }

        if (!Available) return;

        // 検証用 DB を片付ける
        try
        {
            var builder = new SqlConnectionStringBuilder(ConnectionString);
            var name = builder.InitialCatalog;
            builder.InitialCatalog = "master";

            SqlConnection.ClearAllPools();

            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();
            using var command = new SqlCommand(
                $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END",
                connection);
            command.ExecuteNonQuery();
        }
        catch (SqlException)
        {
            // 消せなくてもテスト結果には影響しない
        }
    }
}

/// <summary>DB を共有するテストのコレクション定義。</summary>
[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "database";
}
