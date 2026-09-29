using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcrFileManager.Core.Configuration;

/// <summary>
/// appsettings.json の内容。接続文字列だけはファイルで持ち、
/// 運用パラメータは DB (mst_setting) を正とする。
/// </summary>
public sealed class AppConfig
{
    public const string FileName = "appsettings.json";

    [JsonPropertyName("connectionString")]
    public string ConnectionString { get; set; } =
        @"Server=.\SQLEXPRESS;Database=OcrFileManager;Integrated Security=true;TrustServerCertificate=true;Encrypt=true;Connect Timeout=15;Application Name=OcrFileManager";

    /// <summary>DB に接続できなかった場合に使う既定値。</summary>
    [JsonPropertyName("defaults")]
    public OcrSettings Defaults { get; set; } = new();

    /// <summary>結果テキストの書き出し先 (エクスポート機能の初期フォルダ)。</summary>
    [JsonPropertyName("exportFolder")]
    public string ExportFolder { get; set; } = "";

    /// <summary>
    /// Web 版でブラウザからアップロードされたファイルの保存先。
    /// 空なら実行ファイルの隣の uploads フォルダを使う。
    /// </summary>
    [JsonPropertyName("uploadFolder")]
    public string UploadFolder { get; set; } = "";

    /// <summary>Web 版が待ち受けるポート。</summary>
    [JsonPropertyName("webPort")]
    public int WebPort { get; set; } = 5290;

    [JsonIgnore]
    public string? LoadedFrom { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>実行ディレクトリの appsettings.json を読む。無ければ既定値を返す。</summary>
    public static AppConfig Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, FileName);
        if (!File.Exists(path))
        {
            return new AppConfig();
        }

        try
        {
            var json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            config.Defaults ??= new OcrSettings();
            config.LoadedFrom = path;
            return config;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // 壊れた設定ファイルでアプリが起動できなくなるのを避け、既定値で続行する
            return new AppConfig { LoadedFrom = null };
        }
    }

    public void Save(string? path = null)
    {
        path ??= LoadedFrom ?? Path.Combine(AppContext.BaseDirectory, FileName);
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        LoadedFrom = path;
    }
}
