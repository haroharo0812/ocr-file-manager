using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Files;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Ocr;

namespace OcrFileManager.Core.Services;

/// <summary>
/// OCR の実行を取り仕切る中心のサービス。
/// ①ファイル選択実行 ②フォルダ一括実行 の入口を持ち、
/// 実行のたびに ocr_job / ocr_job_item / ocr_page_result へ履歴と結果を残す (③)。
/// </summary>
public sealed class OcrJobService
{
    private readonly Database _database;
    private readonly JobRepository _jobs;
    private readonly DocumentRepository _documents;
    private readonly ResultRepository _results;
    private readonly SettingRepository _settings;
    private readonly IOcrEngineFactory _engineFactory;
    private readonly IPageImageSourceFactory _sourceFactory;

    public OcrJobService(
        Database database,
        IOcrEngineFactory? engineFactory = null,
        IPageImageSourceFactory? sourceFactory = null)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _jobs = new JobRepository(database);
        _documents = new DocumentRepository(database);
        _results = new ResultRepository(database);
        _settings = new SettingRepository(database);
        _engineFactory = engineFactory ?? new WindowsOcrEngineFactory();
        _sourceFactory = sourceFactory ?? new PageImageSourceFactory();
    }

    /// <summary>appsettings.json 側の既定値。DB が読めない場合に使う。</summary>
    public OcrSettings FallbackSettings { get; set; } = new();

    /// <summary>
    /// ①ファイル選択実行。
    /// </summary>
    public Task<OcrRunResult> RunFilesAsync(
        IEnumerable<string> files,
        bool forceReprocess = false,
        string? languageTag = null,
        IProgress<JobProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var request = new OcrRunRequest
        {
            JobType = JobType.ManualFiles,
            ForceReprocess = forceReprocess,
            LanguageTag = languageTag,
        };
        request.Files.AddRange(files);
        return RunAsync(request, progress, cancellationToken);
    }

    /// <summary>
    /// ②フォルダ一括実行。
    /// </summary>
    public Task<OcrRunResult> RunFolderAsync(
        string folderPath,
        bool includeSubfolders = true,
        string? extensionFilter = null,
        bool forceReprocess = false,
        string? languageTag = null,
        IProgress<JobProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var request = new OcrRunRequest
        {
            JobType = JobType.FolderBatch,
            FolderPath = folderPath,
            IncludeSubfolders = includeSubfolders,
            ExtensionFilter = extensionFilter,
            ForceReprocess = forceReprocess,
            LanguageTag = languageTag,
        };
        return RunAsync(request, progress, cancellationToken);
    }

    /// <summary>実行本体。</summary>
    public async Task<OcrRunResult> RunAsync(
        OcrRunRequest request,
        IProgress<JobProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var watch = Stopwatch.StartNew();
        var log = new ConcurrentQueue<string>();
        var settings = await _settings.LoadAsync(FallbackSettings, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(request.LanguageTag)) settings.LanguageTag = request.LanguageTag.Trim();

        // 使える言語かどうかを最初に確かめる (途中で全件失敗するのを防ぐ)
        string effectiveLanguage;
        using (var probe = _engineFactory.Create(settings.LanguageTag))
        {
            effectiveLanguage = probe.LanguageTag;
        }

        if (!string.Equals(effectiveLanguage, settings.LanguageTag, StringComparison.OrdinalIgnoreCase))
        {
            Log(log, progress, 0, 0, 0, 0, 0, 0, null, $"指定言語 '{settings.LanguageTag}' が使えないため '{effectiveLanguage}' で実行します。");
        }

        // 対象ファイルの決定
        var (targets, scanSkipped, inaccessible) = await CollectTargetsAsync(request, settings, cancellationToken).ConfigureAwait(false);

        var snapshot = new OcrRunOptionsSnapshot
        {
            PlannedTotal = targets.Count,
            FolderPath = request.FolderPath,
            IncludeSubfolders = request.IncludeSubfolders,
            ExtensionFilter = request.ExtensionFilter,
            ForceReprocess = request.ForceReprocess,
            LanguageTag = effectiveLanguage,
            RenderDpi = settings.RenderDpi,
            MaxDimension = settings.MaxDimension,
            MinDimension = settings.MinDimension,
            Parallelism = settings.MaxDegreeOfParallelism,
            NormalizeText = settings.NormalizeText,
            SaveTextLines = settings.SaveTextLines,
            SkipUnchanged = settings.SkipUnchangedFiles && !request.ForceReprocess,
            MaxFileSizeMb = settings.MaxFileSizeMb,
            SkippedByScan = scanSkipped.Count,
            InaccessibleFolders = inaccessible.Count,
        };

        var jobName = request.JobName ?? BuildJobName(request, targets.Count);
        var targetPath = request.JobType == JobType.FolderBatch
            ? request.FolderPath
            : targets.Count == 1 ? targets[0].FullPath : $"{targets.Count} ファイル";

        var jobId = await _jobs.CreateJobAsync(
            request.JobType,
            jobName,
            targetPath,
            JsonSerializer.Serialize(snapshot),
            settings.EngineName,
            effectiveLanguage,
            cancellationToken).ConfigureAwait(false);

        await _jobs.AddLogAsync(jobId, null, "INFO", $"{jobName} を開始しました。対象 {targets.Count} 件。", cancellationToken).ConfigureAwait(false);

        foreach (var skipped in scanSkipped)
        {
            log.Enqueue($"[対象外] {skipped.FullPath} — {skipped.Reason}");
        }

        foreach (var folder in inaccessible)
        {
            log.Enqueue($"[警告] フォルダを読み取れませんでした: {folder}");
            await _jobs.AddLogAsync(jobId, null, "WARN", $"フォルダを読み取れませんでした: {folder}", cancellationToken).ConfigureAwait(false);
        }

        int completed = 0, success = 0, failed = 0, skippedCount = 0, totalPages = 0, totalChars = 0;
        int total = targets.Count;
        var canceled = false;

        if (total == 0)
        {
            Log(log, progress, jobId, 0, 0, 0, 0, 0, null, "対象ファイルがありませんでした。");
        }
        else
        {
            var queue = new ConcurrentQueue<ScannedFile>(targets);
            int workerCount = Math.Max(1, Math.Min(settings.MaxDegreeOfParallelism, total));

            var workers = Enumerable.Range(0, workerCount).Select(_ => Task.Run(async () =>
            {
                using var engine = _engineFactory.Create(effectiveLanguage);
                var processor = new OcrProcessor(_sourceFactory);

                while (queue.TryDequeue(out var file))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var outcome = await ProcessOneAsync(jobId, file, engine, processor, settings, request.ForceReprocess, cancellationToken)
                        .ConfigureAwait(false);

                    int done = Interlocked.Increment(ref completed);
                    switch (outcome.Status)
                    {
                        case ItemStatus.Success:
                            Interlocked.Increment(ref success);
                            Interlocked.Add(ref totalPages, outcome.PageCount);
                            Interlocked.Add(ref totalChars, outcome.CharCount);
                            break;
                        case ItemStatus.Skipped:
                            Interlocked.Increment(ref skippedCount);
                            break;
                        default:
                            Interlocked.Increment(ref failed);
                            break;
                    }

                    Log(log, progress, jobId, done, total,
                        Volatile.Read(ref success), Volatile.Read(ref failed), Volatile.Read(ref skippedCount),
                        file.FullPath, outcome.Message, outcome.Status);
                }
            }, cancellationToken)).ToArray();

            try
            {
                await Task.WhenAll(workers).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
        }

        watch.Stop();

        var status = canceled ? JobStatus.Canceled
            : failed > 0 && success == 0 && skippedCount == 0 ? JobStatus.Failed
            : JobStatus.Completed;

        await _jobs.FinishJobAsync(jobId, status,
            canceled ? "利用者の操作により中止しました。" : null,
            CancellationToken.None).ConfigureAwait(false);

        await _jobs.AddLogAsync(jobId, null, canceled ? "WARN" : "INFO",
            $"{StatusText.Of(status)}。成功 {success} / 失敗 {failed} / スキップ {skippedCount} / {totalPages} ページ / {totalChars:N0} 文字。",
            CancellationToken.None).ConfigureAwait(false);

        if (request.WatchFolderId is int watchId)
        {
            await _settings.MarkWatchFolderRunAsync(watchId, CancellationToken.None).ConfigureAwait(false);
        }

        var result = new OcrRunResult(jobId, status, total, success, failed, skippedCount, totalPages, totalChars, watch.Elapsed, log.ToList());

        progress?.Report(new JobProgress(jobId, completed, total, success, failed, skippedCount, null,
            $"{StatusText.Of(status)}: {result.Summary}"));

        return result;
    }

    private sealed record ItemOutcome(ItemStatus Status, int PageCount, int CharCount, string Message);

    private async Task<ItemOutcome> ProcessOneAsync(
        long jobId,
        ScannedFile file,
        IOcrEngine engine,
        OcrProcessor processor,
        OcrSettings settings,
        bool force,
        CancellationToken cancellationToken)
    {
        long? documentId = null;
        long jobItemId = 0;
        string? hash = null;

        try
        {
            hash = await FileHasher.ComputeAsync(file.FullPath, cancellationToken).ConfigureAwait(false);

            var upsert = await _documents
                .UpsertAsync(file.FullPath, file.Length, hash, file.LastWriteTime, cancellationToken)
                .ConfigureAwait(false);
            documentId = upsert.DocumentId;

            jobItemId = await _jobs
                .AddItemAsync(jobId, documentId, file.FullPath, file.Length, hash, cancellationToken)
                .ConfigureAwait(false);

            // 前回と同じ内容で成功済みならスキップする
            if (settings.SkipUnchangedFiles
                && !force
                && upsert.PreviousStatus == ItemStatus.Success
                && !string.IsNullOrEmpty(upsert.PreviousFileHash)
                && string.Equals(upsert.PreviousFileHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                var reason = $"前回と同じ内容 (OCR 済み {upsert.PreviousOcrAt:yyyy/MM/dd HH:mm})";
                await _jobs.CompleteItemAsync(jobItemId, ItemStatus.Skipped, 0, 0, 0, reason, null, cancellationToken).ConfigureAwait(false);
                await _documents.ApplyResultAsync(documentId.Value, jobId, jobItemId, ItemStatus.Skipped, 0, 0, hash, cancellationToken).ConfigureAwait(false);
                return new ItemOutcome(ItemStatus.Skipped, 0, 0, $"[スキップ] {file.FileName} — {reason}");
            }

            await _jobs.MarkItemRunningAsync(jobItemId, engine.EngineName, engine.LanguageTag, cancellationToken).ConfigureAwait(false);

            var ocr = await processor.ProcessFileAsync(file.FullPath, engine, settings, null, cancellationToken).ConfigureAwait(false);

            await _results.SavePagesAsync(jobItemId, documentId, ocr.Pages, settings.SaveTextLines, cancellationToken).ConfigureAwait(false);
            await _jobs.CompleteItemAsync(jobItemId, ItemStatus.Success, ocr.PageCount, ocr.CharCount, ocr.ElapsedMs, null, null, cancellationToken).ConfigureAwait(false);
            await _documents.ApplyResultAsync(documentId.Value, jobId, jobItemId, ItemStatus.Success, ocr.PageCount, ocr.CharCount, hash, cancellationToken).ConfigureAwait(false);

            return new ItemOutcome(ItemStatus.Success, ocr.PageCount, ocr.CharCount,
                $"[成功] {file.FileName} — {ocr.PageCount} ページ / {ocr.CharCount:N0} 文字 / {ocr.ElapsedMs:N0} ms");
        }
        catch (OperationCanceledException)
        {
            if (jobItemId > 0)
            {
                await _jobs.CompleteItemAsync(jobItemId, ItemStatus.Failed, 0, 0, 0, null, "中止されました。", CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex)
        {
            var message = Flatten(ex);

            if (jobItemId == 0)
            {
                // 明細を作る前に落ちた場合でも履歴に残す
                try
                {
                    jobItemId = await _jobs.AddItemAsync(jobId, documentId, file.FullPath, file.Length, hash, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception addEx)
                {
                    await _jobs.AddLogAsync(jobId, null, "ERROR", $"{file.FullPath}: 明細を登録できませんでした。{addEx.Message}", CancellationToken.None).ConfigureAwait(false);
                    return new ItemOutcome(ItemStatus.Failed, 0, 0, $"[失敗] {file.FileName} — {message}");
                }
            }

            await _jobs.CompleteItemAsync(jobItemId, ItemStatus.Failed, 0, 0, 0, null, message, CancellationToken.None).ConfigureAwait(false);
            await _jobs.AddLogAsync(jobId, jobItemId, "ERROR", $"{file.FullPath}: {message}", CancellationToken.None).ConfigureAwait(false);

            if (documentId is long docId)
            {
                await _documents.ApplyResultAsync(docId, jobId, jobItemId, ItemStatus.Failed, 0, 0, hash, CancellationToken.None).ConfigureAwait(false);
            }

            return new ItemOutcome(ItemStatus.Failed, 0, 0, $"[失敗] {file.FileName} — {message}");
        }
    }

    /// <summary>対象ファイルを決める。フォルダ一括なら走査し、ファイル選択なら渡された分を検証する。</summary>
    private async Task<(List<ScannedFile> Targets, List<SkippedFile> Skipped, List<string> Inaccessible)> CollectTargetsAsync(
        OcrRunRequest request,
        OcrSettings settings,
        CancellationToken cancellationToken)
    {
        var skipped = new List<SkippedFile>();
        var inaccessible = new List<string>();

        if (request.JobType == JobType.FolderBatch)
        {
            if (string.IsNullOrWhiteSpace(request.FolderPath))
            {
                throw new ArgumentException("フォルダが指定されていません。", nameof(request));
            }

            var options = ScanOptions.FromSettings(settings, request.IncludeSubfolders, request.ExtensionFilter);
            var scan = await Task.Run(() => new FileScanner().Scan(request.FolderPath!, options, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            skipped.AddRange(scan.Skipped);
            inaccessible.AddRange(scan.InaccessibleFolders);
            return (scan.Files, skipped, inaccessible);
        }

        var targets = new List<ScannedFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long maxBytes = settings.MaxFileSizeMb > 0 ? (long)settings.MaxFileSizeMb * 1024 * 1024 : long.MaxValue;

        foreach (var raw in request.Files)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string path;
            try
            {
                path = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                skipped.Add(new SkippedFile(raw, "パスとして扱えません"));
                continue;
            }

            if (!seen.Add(path)) continue;

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                skipped.Add(new SkippedFile(path, "ファイルが見つかりません"));
                continue;
            }

            if (!PageImageSourceFactory.IsSupported(path))
            {
                skipped.Add(new SkippedFile(path, $"未対応の形式 ({info.Extension})"));
                continue;
            }

            if (info.Length == 0)
            {
                skipped.Add(new SkippedFile(path, "サイズが 0 バイト"));
                continue;
            }

            if (info.Length > maxBytes)
            {
                skipped.Add(new SkippedFile(path, $"上限 {settings.MaxFileSizeMb} MB を超過"));
                continue;
            }

            targets.Add(new ScannedFile(path, info.Name, info.Length, info.LastWriteTime));
        }

        return (targets, skipped, inaccessible);
    }

    private static string BuildJobName(OcrRunRequest request, int count) => request.JobType switch
    {
        JobType.FolderBatch => $"フォルダ一括: {request.FolderPath} ({count} 件)",
        JobType.Rerun => $"再実行 ({count} 件)",
        _ => count == 1 ? $"ファイル選択: {Path.GetFileName(request.Files.FirstOrDefault() ?? "")}" : $"ファイル選択: {count} 件",
    };

    private static void Log(
        ConcurrentQueue<string> log,
        IProgress<JobProgress>? progress,
        long jobId, int completed, int total, int success, int failed, int skipped,
        string? currentFile, string message, ItemStatus? itemStatus = null)
    {
        log.Enqueue(message);
        progress?.Report(new JobProgress(jobId, completed, total, success, failed, skipped, currentFile, message, itemStatus));
    }

    /// <summary>InnerException まで含めた 1 行のメッセージにする。</summary>
    public static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        var current = ex;
        while (current is not null && parts.Count < 4)
        {
            parts.Add($"{current.GetType().Name}: {current.Message}");
            current = current.InnerException;
        }

        var text = string.Join(" / ", parts);
        return text.Length > 3000 ? text[..3000] : text;
    }
}
