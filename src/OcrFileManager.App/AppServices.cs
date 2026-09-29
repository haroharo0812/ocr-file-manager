using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Ocr;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App;

/// <summary>
/// 画面から使うサービスをひとまとめにする。
/// アプリ起動時に 1 つ作り、各タブへ渡す。
/// </summary>
public sealed class AppServices
{
    public AppServices(AppConfig config)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Database = new Database(config.ConnectionString);
        Jobs = new JobRepository(Database);
        Documents = new DocumentRepository(Database);
        Results = new ResultRepository(Database);
        SettingStore = new SettingRepository(Database);
        Export = new ExportService(Database);
        EngineFactory = new WindowsOcrEngineFactory();
        JobService = new OcrJobService(Database, EngineFactory) { FallbackSettings = config.Defaults };
        Settings = config.Defaults.Clone();
    }

    public AppConfig Config { get; }

    public Database Database { get; }

    public JobRepository Jobs { get; }

    public DocumentRepository Documents { get; }

    public ResultRepository Results { get; }

    public SettingRepository SettingStore { get; }

    public ExportService Export { get; }

    public OcrJobService JobService { get; }

    public IOcrEngineFactory EngineFactory { get; }

    /// <summary>最後に読み込んだ設定。設定タブで保存すると更新される。</summary>
    public OcrSettings Settings { get; private set; }

    public event EventHandler? SettingsChanged;

    public async Task ReloadSettingsAsync(CancellationToken cancellationToken = default)
    {
        Settings = await SettingStore.LoadAsync(Config.Defaults, cancellationToken).ConfigureAwait(false);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveSettingsAsync(OcrSettings settings, CancellationToken cancellationToken = default)
    {
        await SettingStore.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
        Settings = settings;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>エクスポートの初期フォルダ。</summary>
    public string ExportFolder =>
        string.IsNullOrWhiteSpace(Config.ExportFolder)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Config.ExportFolder;
}
