using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Ocr;
using OcrFileManager.Core.Services;

namespace OcrFileManager.Tests;

/// <summary>
/// SQL Server を使った結合テスト。
/// OCR エンジンは結果を固定したいので既定ではテスト用の実装を使い、
/// 1 本だけ Windows 標準 OCR を通して実機の経路も確認する。
/// </summary>
[Collection(DatabaseCollection.Name)]
public class OcrJobServiceIntegrationTests
{
    private readonly DatabaseFixture _fixture;

    public OcrJobServiceIntegrationTests(DatabaseFixture fixture) => _fixture = fixture;

    private bool Skip => !_fixture.Available;

    private OcrJobService CreateService(IOcrEngineFactory? engineFactory = null) =>
        new(_fixture.Database, engineFactory ?? new FakeOcrEngineFactory())
        {
            FallbackSettings = new OcrSettings
            {
                LanguageTag = "ja",
                MaxDegreeOfParallelism = 1,
                SaveTextLines = true,
                SkipUnchangedFiles = true,
                MinDimension = 0,
            },
        };

    private async Task ResetAsync()
    {
        await _fixture.TruncateAsync();
        await new SettingRepository(_fixture.Database).SaveAsync(new OcrSettings
        {
            LanguageTag = "ja",
            MaxDegreeOfParallelism = 1,
            SaveTextLines = true,
            SkipUnchangedFiles = true,
            MinDimension = 0,
        });
    }

    [Fact]
    public async Task DB初期化で必要なテーブルが揃う()
    {
        if (Skip) return;

        Assert.True(await _fixture.Database.SchemaExistsAsync());

        var (ok, message) = await _fixture.Database.TestConnectionAsync();
        Assert.True(ok, message);
    }

    [Fact]
    public async Task 設定を保存して読み直せる()
    {
        if (Skip) return;
        await ResetAsync();

        var repository = new SettingRepository(_fixture.Database);
        var settings = new OcrSettings { RenderDpi = 222, LanguageTag = "en-US", SaveTextLines = false };

        await repository.SaveAsync(settings);
        var loaded = await repository.LoadAsync(new OcrSettings());

        Assert.Equal(222, loaded.RenderDpi);
        Assert.Equal("en-US", loaded.LanguageTag);
        Assert.False(loaded.SaveTextLines);
    }

    [Fact]
    public async Task ファイル選択実行で履歴と結果が記録される()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSampleImage("invoice_a.png", "請求書", "合計 1,000 円");
        var service = CreateService();

        var result = await service.RunFilesAsync([path]);

        Assert.Equal(JobStatus.Completed, result.Status);
        Assert.Equal(1, result.Total);
        Assert.Equal(1, result.Success);
        Assert.Equal(1, result.TotalPages);

        var jobs = new JobRepository(_fixture.Database);
        var items = await jobs.GetItemsAsync(result.JobId);

        Assert.Single(items);
        Assert.Equal(ItemStatus.Success, items[0].Status);
        Assert.Equal(Path.GetFileName(path), items[0].FileName);
        Assert.Equal("FakeOcr", items[0].EngineName);

        // ページ本文と行データが保存されている
        var results = new ResultRepository(_fixture.Database);
        var pages = await results.GetPagesAsync(items[0].JobItemId);

        Assert.Single(pages);
        Assert.Contains("合計1,000円", pages[0].TextContent);

        var lines = await results.GetTextLinesAsync(pages[0].PageResultId);
        Assert.NotEmpty(lines);
        Assert.All(lines, x => Assert.True(x.BBoxWidth > 0));

        // 管理台帳にも反映される
        var documents = await new DocumentRepository(_fixture.Database).SearchAsync();
        Assert.Single(documents);
        Assert.Equal(ItemStatus.Success, documents[0].LatestStatus);
        Assert.Equal(1, documents[0].OcrCount);
    }

    [Fact]
    public async Task 内容が同じファイルは2回目にスキップされる()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSampleImage("same_b.png", "同じ内容");
        var service = CreateService();

        var first = await service.RunFilesAsync([path]);
        var second = await service.RunFilesAsync([path]);

        Assert.Equal(1, first.Success);
        Assert.Equal(0, second.Success);
        Assert.Equal(1, second.Skipped);

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(second.JobId);
        Assert.Equal(ItemStatus.Skipped, items[0].Status);
        Assert.Contains("前回と同じ内容", items[0].SkipReason);
    }

    [Fact]
    public async Task 強制指定ならスキップせず再実行する()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSampleImage("force_c.png", "強制実行");
        var service = CreateService();

        await service.RunFilesAsync([path]);
        var forced = await service.RunFilesAsync([path], forceReprocess: true);

        Assert.Equal(1, forced.Success);
        Assert.Equal(0, forced.Skipped);

        var documents = await new DocumentRepository(_fixture.Database).SearchAsync();
        Assert.Equal(2, documents[0].OcrCount);
    }

    [Fact]
    public async Task 内容が変わったファイルは再度OCRされる()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSampleImage("changed_d.png", "初版");
        var service = CreateService();
        await service.RunFilesAsync([path]);

        // 同じパスで中身を差し替える
        _fixture.CreateSampleImage("changed_d.png", "改訂版", "追記あり");

        var second = await service.RunFilesAsync([path]);

        Assert.Equal(1, second.Success);
        Assert.Equal(0, second.Skipped);
    }

    [Fact]
    public async Task フォルダ一括実行で配下をまとめて処理する()
    {
        if (Skip) return;
        await ResetAsync();

        var folder = Path.Combine(_fixture.WorkFolder, "batch_" + Guid.NewGuid().ToString("N")[..6]);
        var sub = Path.Combine(folder, "sub");
        Directory.CreateDirectory(sub);

        File.Copy(_fixture.CreateSampleImage("batch1.png", "1 枚目"), Path.Combine(folder, "a.png"));
        File.Copy(_fixture.CreateSampleImage("batch2.png", "2 枚目"), Path.Combine(sub, "b.png"));
        File.WriteAllText(Path.Combine(folder, "memo.txt"), "OCR 対象外");

        var service = CreateService();
        var result = await service.RunFolderAsync(folder);

        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Success);

        var job = (await new JobRepository(_fixture.Database)
            .GetHistoryAsync(new JobHistoryFilter { Top = 1 })).Single();

        Assert.Equal(JobType.FolderBatch, job.JobType);
        Assert.Equal(folder, job.TargetPath);
    }

    [Fact]
    public async Task サブフォルダを含めない指定が効く()
    {
        if (Skip) return;
        await ResetAsync();

        var folder = Path.Combine(_fixture.WorkFolder, "flat_" + Guid.NewGuid().ToString("N")[..6]);
        var sub = Path.Combine(folder, "sub");
        Directory.CreateDirectory(sub);

        File.Copy(_fixture.CreateSampleImage("flat1.png", "直下"), Path.Combine(folder, "a.png"));
        File.Copy(_fixture.CreateSampleImage("flat2.png", "配下"), Path.Combine(sub, "b.png"));

        var result = await CreateService().RunFolderAsync(folder, includeSubfolders: false);

        Assert.Equal(1, result.Total);
    }

    [Fact]
    public async Task 複数ページPDFはページごとに結果を残す()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSamplePdf("multi_e.pdf", pageCount: 3);
        var result = await CreateService().RunFilesAsync([path]);

        Assert.Equal(1, result.Success);
        Assert.Equal(3, result.TotalPages);

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(result.JobId);
        var pages = await new ResultRepository(_fixture.Database).GetPagesAsync(items[0].JobItemId);

        Assert.Equal(3, pages.Count);
        Assert.Equal([1, 2, 3], pages.Select(x => x.PageNo));
        Assert.All(pages, x => Assert.True(x.ImageWidth > 0 && x.ImageHeight > 0));
    }

    [Fact]
    public async Task 壊れたファイルは失敗として記録し他のファイルは処理を続ける()
    {
        if (Skip) return;
        await ResetAsync();

        var broken = Path.Combine(_fixture.WorkFolder, "broken_f.pdf");
        File.WriteAllText(broken, "これは PDF ではありません");
        var good = _fixture.CreateSampleImage("good_f.png", "正常なファイル");

        var result = await CreateService().RunFilesAsync([broken, good]);

        Assert.Equal(2, result.Total);
        Assert.Equal(1, result.Success);
        Assert.Equal(1, result.Failed);
        Assert.Equal(JobStatus.Completed, result.Status);   // 一部成功なので「完了」

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(result.JobId);
        var failed = items.Single(x => x.Status == ItemStatus.Failed);

        Assert.False(string.IsNullOrWhiteSpace(failed.ErrorMessage));

        var logs = await new JobRepository(_fixture.Database).GetLogsAsync(result.JobId);
        Assert.Contains(logs, x => x.Level == "ERROR");
    }

    [Fact]
    public async Task 未対応の拡張子や存在しないファイルは明細に残さずログに出す()
    {
        if (Skip) return;
        await ResetAsync();

        var notSupported = Path.Combine(_fixture.WorkFolder, "memo_g.txt");
        File.WriteAllText(notSupported, "テキスト");
        var missing = Path.Combine(_fixture.WorkFolder, "no_such_file_g.png");

        var result = await CreateService().RunFilesAsync([notSupported, missing]);

        Assert.Equal(0, result.Total);
        Assert.Contains(result.Log, x => x.Contains("未対応の形式"));
        Assert.Contains(result.Log, x => x.Contains("ファイルが見つかりません"));
    }

    [Fact]
    public async Task OCR本文をキーワードで検索できる()
    {
        if (Skip) return;
        await ResetAsync();

        var engineFactory = new FakeOcrEngineFactory(() =>
            new FakeOcrEngine(_ => ["見積書 EST-2026-0451", "合計金額 2,750,000 円"]));

        var path = _fixture.CreateSampleImage("search_h.png", "検索対象");
        var result = await CreateService(engineFactory).RunFilesAsync([path]);
        Assert.Equal(1, result.Success);

        var results = new ResultRepository(_fixture.Database);

        var hits = await results.SearchAsync("見積書");
        Assert.Single(hits);
        Assert.Equal(1, hits[0].PageNo);
        Assert.Contains("見積書", hits[0].TextPreview);

        // 空白区切りは AND 条件
        Assert.Single(await results.SearchAsync("見積書 合計金額"));
        Assert.Empty(await results.SearchAsync("見積書 存在しない語"));
        Assert.Empty(await results.SearchAsync("   "));
    }

    [Fact]
    public async Task 履歴の絞り込みが条件どおり効く()
    {
        if (Skip) return;
        await ResetAsync();

        var service = CreateService();
        var path = _fixture.CreateSampleImage("filter_i.png", "絞り込み");
        var folder = Path.Combine(_fixture.WorkFolder, "filter_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.Copy(path, Path.Combine(folder, "a.png"));

        await service.RunFilesAsync([path]);
        await service.RunFolderAsync(folder);

        var jobs = new JobRepository(_fixture.Database);

        Assert.Equal(2, (await jobs.GetHistoryAsync(new JobHistoryFilter())).Count);
        Assert.Single(await jobs.GetHistoryAsync(new JobHistoryFilter { JobType = JobType.ManualFiles }));
        Assert.Single(await jobs.GetHistoryAsync(new JobHistoryFilter { JobType = JobType.FolderBatch }));
        Assert.Equal(2, (await jobs.GetHistoryAsync(new JobHistoryFilter { Status = JobStatus.Completed })).Count);
        Assert.Empty(await jobs.GetHistoryAsync(new JobHistoryFilter { Status = JobStatus.Failed }));
        Assert.Empty(await jobs.GetHistoryAsync(new JobHistoryFilter { From = DateTime.Today.AddDays(1) }));
        Assert.Single(await jobs.GetHistoryAsync(new JobHistoryFilter { Keyword = Path.GetFileName(folder) }));
    }

    [Fact]
    public async Task 古い履歴をパージすると結果も消えるが台帳は残る()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSampleImage("purge_j.png", "パージ対象");
        var result = await CreateService().RunFilesAsync([path]);

        var jobs = new JobRepository(_fixture.Database);

        // 開始日時を過去に倒してからパージする
        await ExecuteAsync($"UPDATE dbo.ocr_job SET started_at = DATEADD(DAY, -400, started_at) WHERE job_id = {result.JobId}");

        var deleted = await jobs.PurgeAsync(DateTime.Now.AddDays(-365));

        Assert.Equal(1, deleted);
        Assert.Empty(await jobs.GetHistoryAsync(new JobHistoryFilter()));
        Assert.Empty(await jobs.GetItemsAsync(result.JobId));

        var documents = await new DocumentRepository(_fixture.Database).SearchAsync();
        Assert.Single(documents);
        Assert.Null(documents[0].LatestJobItemId);
    }

    [Fact]
    public async Task 中断されたジョブを起動時に中止として整える()
    {
        if (Skip) return;
        await ResetAsync();

        var jobs = new JobRepository(_fixture.Database);
        var jobId = await jobs.CreateJobAsync(JobType.ManualFiles, "中断テスト", null, null, "FakeOcr", "ja");
        await jobs.AddItemAsync(jobId, null, @"C:\dummy\x.png", 10, null);

        var recovered = await jobs.RecoverStaleJobsAsync();

        Assert.True(recovered >= 1);

        var job = (await jobs.GetHistoryAsync(new JobHistoryFilter { Top = 1 })).Single();
        Assert.Equal(JobStatus.Canceled, job.Status);

        var items = await jobs.GetItemsAsync(jobId);
        Assert.Equal(ItemStatus.Failed, items[0].Status);
    }

    [Fact]
    public async Task 監視フォルダを登録更新削除できる()
    {
        if (Skip) return;
        await ResetAsync();

        var repository = new SettingRepository(_fixture.Database);
        var folder = Path.Combine(_fixture.WorkFolder, "watch_k");
        Directory.CreateDirectory(folder);

        var id = await repository.UpsertWatchFolderAsync(new WatchFolderRow
        {
            FolderPath = folder,
            IncludeSubfolders = true,
            FileFilter = ".pdf",
            IsEnabled = true,
        });

        Assert.True(id > 0);

        // 同じパスで更新しても行は増えない
        await repository.UpsertWatchFolderAsync(new WatchFolderRow
        {
            FolderPath = folder,
            IncludeSubfolders = false,
            FileFilter = ".tif",
            IsEnabled = false,
            Note = "メモ",
        });

        var rows = await repository.GetWatchFoldersAsync();
        Assert.Single(rows);
        Assert.False(rows[0].IncludeSubfolders);
        Assert.Equal(".tif", rows[0].FileFilter);
        Assert.Equal("メモ", rows[0].Note);

        Assert.Empty(await repository.GetWatchFoldersAsync(enabledOnly: true));

        await repository.MarkWatchFolderRunAsync(id);
        Assert.NotNull((await repository.GetWatchFoldersAsync())[0].LastRunAt);

        await repository.DeleteWatchFolderAsync(id);
        Assert.Empty(await repository.GetWatchFoldersAsync());
    }

    [Fact]
    public async Task 監視フォルダ指定で実行すると前回実行日時が更新される()
    {
        if (Skip) return;
        await ResetAsync();

        var repository = new SettingRepository(_fixture.Database);
        var folder = Path.Combine(_fixture.WorkFolder, "watchrun_l");
        Directory.CreateDirectory(folder);
        File.Copy(_fixture.CreateSampleImage("watchrun.png", "監視"), Path.Combine(folder, "a.png"), true);

        var id = await repository.UpsertWatchFolderAsync(new WatchFolderRow { FolderPath = folder });

        var request = new OcrRunRequest
        {
            JobType = JobType.FolderBatch,
            FolderPath = folder,
            WatchFolderId = id,
        };

        await CreateService().RunAsync(request);

        Assert.NotNull((await repository.GetWatchFoldersAsync())[0].LastRunAt);
    }

    [Fact]
    public async Task 実行を中止すると中止として記録される()
    {
        if (Skip) return;
        await ResetAsync();

        var folder = Path.Combine(_fixture.WorkFolder, "cancel_m");
        Directory.CreateDirectory(folder);
        for (int i = 0; i < 5; i++)
        {
            File.Copy(_fixture.CreateSampleImage($"cancel{i}.png", $"{i} 枚目"), Path.Combine(folder, $"{i}.png"), true);
        }

        using var cts = new CancellationTokenSource();

        // 1 件目の完了を見てから中止する
        var progress = new Progress<JobProgress>(p =>
        {
            if (p.Completed >= 1) cts.Cancel();
        });

        var result = await CreateService().RunFolderAsync(folder, progress: progress, cancellationToken: cts.Token);

        Assert.Equal(JobStatus.Canceled, result.Status);

        var job = (await new JobRepository(_fixture.Database).GetHistoryAsync(new JobHistoryFilter { Top = 1 })).Single();
        Assert.Equal(JobStatus.Canceled, job.Status);
        Assert.Contains("中止", job.ErrorMessage ?? "");
    }

    [Fact]
    public async Task 結果テキストをファイルへ書き出せる()
    {
        if (Skip) return;
        await ResetAsync();

        var path = _fixture.CreateSamplePdf("export_n.pdf", pageCount: 2);
        var result = await CreateService().RunFilesAsync([path]);

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(result.JobId);
        var export = new ExportService(_fixture.Database);

        var outputFolder = Path.Combine(_fixture.WorkFolder, "out_" + Guid.NewGuid().ToString("N")[..6]);
        var written = await export.ExportJobTextsAsync(result.JobId, outputFolder);

        Assert.Equal(1, written);
        var file = Directory.GetFiles(outputFolder).Single();
        var text = await File.ReadAllTextAsync(file);
        Assert.Contains("1 ページ", text);      // ページ区切りの見出しが入る

        var single = Path.Combine(outputFolder, "single.txt");
        await export.ExportItemTextAsync(items[0].JobItemId, single);
        Assert.True(File.Exists(single));
    }

    [Fact]
    public async Task 並列実行でも全件が記録される()
    {
        if (Skip) return;
        await ResetAsync();

        await new SettingRepository(_fixture.Database).SaveAsync(new OcrSettings
        {
            MaxDegreeOfParallelism = 4,
            SkipUnchangedFiles = true,
            MinDimension = 0,
        });

        var folder = Path.Combine(_fixture.WorkFolder, "parallel_o");
        Directory.CreateDirectory(folder);
        for (int i = 0; i < 8; i++)
        {
            File.Copy(_fixture.CreateSampleImage($"p{i}.png", $"並列 {i}"), Path.Combine(folder, $"{i}.png"), true);
        }

        var result = await CreateService().RunFolderAsync(folder);

        Assert.Equal(8, result.Total);
        Assert.Equal(8, result.Success);

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(result.JobId);
        Assert.Equal(8, items.Count);
        Assert.All(items, x => Assert.Equal(ItemStatus.Success, x.Status));
    }

    [Fact]
    public async Task Windows標準OCRで実際に文字を読み取れる()
    {
        if (Skip) return;

        IOcrEngineFactory factory = new WindowsOcrEngineFactory();
        if (factory.GetAvailableLanguages().Count == 0) return;   // OCR 言語パックが無い環境ではスキップ

        await ResetAsync();

        var path = _fixture.CreateSampleImage("real_ocr.png", "請求書番号 INV-2026-0912", "合計金額 1,232,000 円");
        var service = new OcrJobService(_fixture.Database, factory, new PageImageSourceFactory())
        {
            FallbackSettings = new OcrSettings { LanguageTag = "ja", MaxDegreeOfParallelism = 1, MinDimension = 0 },
        };

        var result = await service.RunFilesAsync([path]);

        Assert.Equal(1, result.Success);
        Assert.True(result.TotalChars > 0, "文字が 1 つも読み取れていない");

        var items = await new JobRepository(_fixture.Database).GetItemsAsync(result.JobId);
        var text = await new ResultRepository(_fixture.Database).GetItemTextAsync(items[0].JobItemId);

        Assert.Contains("請求", text);
        Assert.Contains("1,232,000", text);
        Assert.Equal("WindowsOcr", items[0].EngineName);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await _fixture.Database.OpenAsync();
        await using var command = new Microsoft.Data.SqlClient.SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
