using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Ocr;
using OcrFileManager.Core.Services;

namespace OcrFileManager.Web.Services;

/// <summary>
/// Web から使う一式。WinForms 版の <c>AppServices</c> と同じ役割で、
/// 同じ <see cref="OcrJobService"/>・同じデータベースを使う。
/// </summary>
public sealed class OcrWebContext
{
    public OcrWebContext(AppConfig config, IOcrEngineFactory? engineFactory = null, IPageImageSourceFactory? sourceFactory = null)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Database = new Database(config.ConnectionString);
        Jobs = new JobRepository(Database);
        Documents = new DocumentRepository(Database);
        Results = new ResultRepository(Database);
        SettingStore = new SettingRepository(Database);
        Export = new ExportService(Database);
        EngineFactory = engineFactory ?? new WindowsOcrEngineFactory();
        JobService = new OcrJobService(Database, EngineFactory, sourceFactory) { FallbackSettings = config.Defaults };

        UploadFolder = string.IsNullOrWhiteSpace(config.UploadFolder)
            ? Path.Combine(AppContext.BaseDirectory, "uploads")
            : Path.GetFullPath(config.UploadFolder);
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

    /// <summary>ブラウザからアップロードされたファイルの保存先。</summary>
    public string UploadFolder { get; }

    public Task<OcrSettings> LoadSettingsAsync(CancellationToken cancellationToken = default) =>
        SettingStore.LoadAsync(Config.Defaults, cancellationToken);

    /// <summary>アップロード先を日付フォルダ付きで用意する。</summary>
    public string EnsureUploadFolder()
    {
        var folder = Path.Combine(UploadFolder, DateTime.Now.ToString("yyyyMM"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
