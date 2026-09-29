using Microsoft.Data.SqlClient;

namespace OcrFileManager.Core.Data;

/// <summary>
/// SQL Server への接続を作る。ADO.NET の接続プールに任せるため、
/// 接続は都度開いて閉じる方針にしている。
/// </summary>
public sealed class Database
{
    public Database(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public string DatabaseName => new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;

    public string DataSource => new SqlConnectionStringBuilder(ConnectionString).DataSource;

    public async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqlConnection(ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>master に接続する (データベース作成用)。</summary>
    public async Task<SqlConnection> OpenMasterAsync(CancellationToken cancellationToken = default)
    {
        var builder = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        var connection = new SqlConnection(builder.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>接続確認。画面のステータス表示に使う。</summary>
    public async Task<(bool Ok, string Message)> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("SELECT @@VERSION", connection);
            var version = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "";
            var firstLine = version.Split('\n')[0].Trim();
            return (true, $"接続成功: {DataSource} / {DatabaseName} — {firstLine}");
        }
        catch (Exception ex)
        {
            return (false, $"接続失敗: {ex.Message}");
        }
    }

    /// <summary>必要なテーブルが揃っているか。</summary>
    public async Task<bool> SchemaExistsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT COUNT(*)
              FROM sys.tables
             WHERE name IN (N'mst_setting', N'ocr_document', N'ocr_job', N'ocr_job_item', N'ocr_page_result');
            """;

        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(sql, connection);
            var count = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            return count >= 5;
        }
        catch (SqlException)
        {
            return false;
        }
    }
}
