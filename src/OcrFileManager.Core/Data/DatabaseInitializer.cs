using System.Reflection;
using System.Text;
using Microsoft.Data.SqlClient;

namespace OcrFileManager.Core.Data;

/// <summary>
/// 埋め込んだ SQL スクリプトを実行して DB を用意する。
/// アプリ単体でセットアップできるようにしてあり、sqlcmd での手動実行と同じ結果になる。
/// </summary>
public sealed class DatabaseInitializer
{
    private const string ResourcePrefix = "OcrFileManager.Core.Sql.";

    /// <summary>実行順。01 のみ master に接続して実行する。</summary>
    private static readonly string[] ScriptNames =
    [
        "01_create_database.sql",
        "02_create_tables.sql",
        "03_create_procedures.sql",
        "04_seed_settings.sql",
    ];

    private readonly Database _database;

    public DatabaseInitializer(Database database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <summary>DB とオブジェクトを作る。既にある場合は何もしない (再実行しても安全)。</summary>
    public async Task<string> InitializeAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var log = new StringBuilder();

        foreach (var name in ScriptNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var script = ApplyDatabaseName(ReadScript(name), _database.DatabaseName);
            var batches = SplitBatches(script);

            progress?.Report($"{name} を実行します ({batches.Count} バッチ)");
            log.AppendLine($"--- {name} ---");

            var useMaster = name.StartsWith("01_", StringComparison.Ordinal);
            await using var connection = useMaster
                ? await _database.OpenMasterAsync(cancellationToken).ConfigureAwait(false)
                : await _database.OpenAsync(cancellationToken).ConfigureAwait(false);

            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await using var command = new SqlCommand(batch, connection) { CommandTimeout = 180 };
                try
                {
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (SqlException ex)
                {
                    var head = batch.Length > 200 ? batch[..200] + "..." : batch;
                    throw new InvalidOperationException(
                        $"{name} の実行に失敗しました。{Environment.NewLine}{ex.Message}{Environment.NewLine}該当バッチ: {head}", ex);
                }
            }

            log.AppendLine("完了");
        }

        progress?.Report("データベースの初期化が完了しました。");
        return log.ToString();
    }

    /// <summary>スクリプト内の既定 DB 名を、接続文字列で指定された名前に差し替える。</summary>
    public static string ApplyDatabaseName(string script, string? databaseName)
    {
        const string defaultName = "OcrFileManager";

        if (string.IsNullOrWhiteSpace(databaseName)
            || string.Equals(databaseName, defaultName, StringComparison.Ordinal))
        {
            return script;
        }

        if (!databaseName.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
        {
            throw new ArgumentException(
                $"データベース名に使えない文字が含まれています: {databaseName}", nameof(databaseName));
        }

        return script
            .Replace($"[{defaultName}]", $"[{databaseName}]", StringComparison.Ordinal)
            .Replace($"N'{defaultName}'", $"N'{databaseName}'", StringComparison.Ordinal);
    }

    public static string ReadScript(string name)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = ResourcePrefix + name;

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"埋め込みリソースが見つかりません: {resourceName}");
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>sqlcmd と同じように、単独行の GO でバッチに分割する。</summary>
    public static List<string> SplitBatches(string script)
    {
        ArgumentNullException.ThrowIfNull(script);

        var batches = new List<string>();
        var current = new StringBuilder();

        foreach (var rawLine in script.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = rawLine.Trim();

            if (trimmed.Equals("GO", StringComparison.OrdinalIgnoreCase)
                || (trimmed.StartsWith("GO", StringComparison.OrdinalIgnoreCase)
                    && trimmed.Length > 2
                    && trimmed[2] is ' ' or '\t'
                    && int.TryParse(trimmed[2..].Trim(), out _)))
            {
                AddBatch(batches, current);
                continue;
            }

            current.AppendLine(rawLine);
        }

        AddBatch(batches, current);
        return batches;

        static void AddBatch(List<string> target, StringBuilder buffer)
        {
            var text = buffer.ToString().Trim();
            if (text.Length > 0) target.Add(text);
            buffer.Clear();
        }
    }
}
