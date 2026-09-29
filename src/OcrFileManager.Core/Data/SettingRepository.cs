using Microsoft.Data.SqlClient;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Models;

namespace OcrFileManager.Core.Data;

/// <summary>mst_setting と mst_watch_folder の読み書き。</summary>
public sealed class SettingRepository
{
    private readonly Database _database;

    public SettingRepository(Database database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<Dictionary<string, string?>> LoadRawAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("SELECT setting_key, setting_value FROM dbo.mst_setting", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        return result;
    }

    /// <summary>DB の値を反映した設定を返す。DB に繋がらない場合は fallback をそのまま返す。</summary>
    public async Task<OcrSettings> LoadAsync(OcrSettings fallback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fallback);

        var settings = fallback.Clone();
        try
        {
            var raw = await LoadRawAsync(cancellationToken).ConfigureAwait(false);
            settings.ApplyFrom(raw);
        }
        catch (SqlException)
        {
            // DB 未作成・未接続でも既定値で動けるようにする
        }

        return settings;
    }

    public async Task SaveAsync(OcrSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        const string sql = """
            MERGE dbo.mst_setting AS t
            USING (SELECT @k AS setting_key, @v AS setting_value) AS s
               ON t.setting_key = s.setting_key
             WHEN MATCHED THEN UPDATE SET setting_value = s.setting_value, updated_at = SYSDATETIME()
             WHEN NOT MATCHED THEN INSERT (setting_key, setting_value) VALUES (s.setting_key, s.setting_value);
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var pair in settings.ToDictionary())
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            command.Parameters.Add("@k", System.Data.SqlDbType.NVarChar, 100).Value = pair.Key;
            command.Parameters.Add("@v", System.Data.SqlDbType.NVarChar, 1000).Value = (object?)pair.Value ?? DBNull.Value;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---------- 監視フォルダ ----------

    public async Task<List<WatchFolderRow>> GetWatchFoldersAsync(bool enabledOnly = false, CancellationToken cancellationToken = default)
    {
        var sql = """
            SELECT folder_id, folder_path, include_subfolders, file_filter, is_enabled, note, last_run_at
              FROM dbo.mst_watch_folder
            """;
        if (enabledOnly) sql += " WHERE is_enabled = 1";
        sql += " ORDER BY folder_id";

        var list = new List<WatchFolderRow>();

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new WatchFolderRow
            {
                FolderId = reader.Int("folder_id"),
                FolderPath = reader.Str("folder_path"),
                IncludeSubfolders = reader.Bool("include_subfolders"),
                FileFilter = reader.StrOrNull("file_filter"),
                IsEnabled = reader.Bool("is_enabled"),
                Note = reader.StrOrNull("note"),
                LastRunAt = reader.DateOrNull("last_run_at"),
            });
        }

        return list;
    }

    public async Task<int> UpsertWatchFolderAsync(WatchFolderRow row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);

        const string sql = """
            MERGE dbo.mst_watch_folder AS t
            USING (SELECT @path AS folder_path) AS s
               ON t.folder_path = s.folder_path
             WHEN MATCHED THEN UPDATE SET include_subfolders = @sub, file_filter = @filter,
                                          is_enabled = @enabled, note = @note, updated_at = SYSDATETIME()
             WHEN NOT MATCHED THEN INSERT (folder_path, include_subfolders, file_filter, is_enabled, note)
                                  VALUES (@path, @sub, @filter, @enabled, @note);
            SELECT folder_id FROM dbo.mst_watch_folder WHERE folder_path = @path;
            """;

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@path", System.Data.SqlDbType.NVarChar, 400).Value = row.FolderPath;
        command.Parameters.Add("@sub", System.Data.SqlDbType.Bit).Value = row.IncludeSubfolders;
        command.Parameters.Add("@filter", System.Data.SqlDbType.NVarChar, 400).Value = (object?)row.FileFilter ?? DBNull.Value;
        command.Parameters.Add("@enabled", System.Data.SqlDbType.Bit).Value = row.IsEnabled;
        command.Parameters.Add("@note", System.Data.SqlDbType.NVarChar, 400).Value = (object?)row.Note ?? DBNull.Value;

        var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(id);
    }

    public async Task DeleteWatchFolderAsync(int folderId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand("DELETE FROM dbo.mst_watch_folder WHERE folder_id = @id", connection);
        command.Parameters.Add("@id", System.Data.SqlDbType.Int).Value = folderId;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkWatchFolderRunAsync(int folderId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(
            "UPDATE dbo.mst_watch_folder SET last_run_at = SYSDATETIME(), updated_at = SYSDATETIME() WHERE folder_id = @id",
            connection);
        command.Parameters.Add("@id", System.Data.SqlDbType.Int).Value = folderId;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
