using System.Collections.Concurrent;
using System.Threading.Channels;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.Web.Services;

/// <summary>SSE で配る 1 メッセージ。</summary>
public sealed record RunEvent(string Type, object Payload);

/// <summary>進捗 1 件（画面へ返す形）。</summary>
public sealed record RunProgressDto(
    long JobId,
    int Completed,
    int Total,
    int Success,
    int Failed,
    int Skipped,
    int Percent,
    string? CurrentFile,
    string Message,
    string? ItemStatus);

/// <summary>実行の締め（成功・失敗いずれも）。</summary>
public sealed record RunResultDto(
    string RunId,
    long JobId,
    string Status,
    int Total,
    int Success,
    int Failed,
    int Skipped,
    int TotalPages,
    int TotalChars,
    double ElapsedSeconds,
    string Summary,
    IReadOnlyList<string> Log,
    string? Error);

/// <summary>1 回の OCR 実行。ブラウザが離れても走り続け、再接続すると途中から追える。</summary>
public sealed class JobRun
{
    private readonly object _gate = new();
    private readonly List<RunProgressDto> _buffer = [];
    private readonly List<Channel<RunEvent>> _subscribers = [];

    /// <summary>保持する進捗の最大件数。これを超えたら古いものから捨てる。</summary>
    private const int MaxBuffered = 3000;

    internal JobRun(string runId, JobType jobType, string title)
    {
        RunId = runId;
        JobType = jobType;
        Title = title;
        StartedAt = DateTime.Now;
        Cancellation = new CancellationTokenSource();
    }

    public string RunId { get; }

    public JobType JobType { get; }

    public string Title { get; }

    public DateTime StartedAt { get; }

    public CancellationTokenSource Cancellation { get; }

    public bool IsCompleted { get; private set; }

    public RunResultDto? Result { get; private set; }

    public RunProgressDto? Latest { get; private set; }

    public IReadOnlyList<RunProgressDto> Buffered
    {
        get { lock (_gate) return _buffer.ToList(); }
    }

    internal void Publish(RunProgressDto progress)
    {
        List<Channel<RunEvent>> targets;

        lock (_gate)
        {
            _buffer.Add(progress);
            if (_buffer.Count > MaxBuffered) _buffer.RemoveRange(0, _buffer.Count - MaxBuffered);
            Latest = progress;
            targets = [.. _subscribers];
        }

        foreach (var channel in targets) channel.Writer.TryWrite(new RunEvent("progress", progress));
    }

    internal void Complete(RunResultDto result)
    {
        List<Channel<RunEvent>> targets;

        lock (_gate)
        {
            Result = result;
            IsCompleted = true;
            targets = [.. _subscribers];
            _subscribers.Clear();
        }

        foreach (var channel in targets)
        {
            channel.Writer.TryWrite(new RunEvent(result.Error is null ? "done" : "error", result));
            channel.Writer.TryComplete();
        }
    }

    /// <summary>SSE の購読を開始する。まず溜まっている進捗を流し、その後は実況する。</summary>
    public async IAsyncEnumerable<RunEvent> SubscribeAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<RunEvent>(new UnboundedChannelOptions { SingleReader = true });

        List<RunProgressDto> replay;
        RunResultDto? finished;

        lock (_gate)
        {
            replay = [.. _buffer];
            finished = Result;
            if (!IsCompleted) _subscribers.Add(channel);
        }

        foreach (var item in replay) yield return new RunEvent("progress", item);

        if (finished is not null)
        {
            yield return new RunEvent(finished.Error is null ? "done" : "error", finished);
            yield break;
        }

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
        finally
        {
            lock (_gate) _subscribers.Remove(channel);
        }
    }
}

/// <summary>
/// 実行中 / 実行済みのジョブを覚えておく置き場。
/// Web は画面を閉じても処理が続くので、runId をキーに後から進捗と結果を取りに行けるようにする。
/// </summary>
public sealed class JobRunRegistry
{
    private const int MaxRetained = 50;

    private readonly ConcurrentDictionary<string, JobRun> _runs = new(StringComparer.Ordinal);
    private readonly ILogger<JobRunRegistry> _logger;

    public JobRunRegistry(ILogger<JobRunRegistry> logger) => _logger = logger;

    public JobRun Start(
        JobType jobType,
        string title,
        Func<IProgress<JobProgress>, CancellationToken, Task<OcrRunResult>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        var run = new JobRun(Guid.NewGuid().ToString("N"), jobType, title);
        _runs[run.RunId] = run;
        Trim();

        _ = Task.Run(async () =>
        {
            var progress = new Progress<JobProgress>(p => run.Publish(ToDto(p)));

            try
            {
                var result = await work(progress, run.Cancellation.Token).ConfigureAwait(false);

                run.Complete(new RunResultDto(
                    run.RunId,
                    result.JobId,
                    StatusText.Of(result.Status),
                    result.Total,
                    result.Success,
                    result.Failed,
                    result.Skipped,
                    result.TotalPages,
                    result.TotalChars,
                    Math.Round(result.Elapsed.TotalSeconds, 1),
                    result.Summary,
                    result.Log,
                    null));
            }
            catch (OperationCanceledException)
            {
                run.Complete(Failed(run, "中止しました。"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OCR 実行に失敗しました ({RunId})", run.RunId);
                run.Complete(Failed(run, OcrJobService.Flatten(ex)));
            }
            finally
            {
                run.Cancellation.Dispose();
            }
        });

        return run;
    }

    private static RunResultDto Failed(JobRun run, string error) => new(
        run.RunId,
        run.Latest?.JobId ?? 0,
        error.StartsWith("中止", StringComparison.Ordinal) ? "中止" : "失敗",
        run.Latest?.Total ?? 0,
        run.Latest?.Success ?? 0,
        run.Latest?.Failed ?? 0,
        run.Latest?.Skipped ?? 0,
        0,
        0,
        Math.Round((DateTime.Now - run.StartedAt).TotalSeconds, 1),
        error,
        run.Buffered.Select(x => x.Message).ToList(),
        error);

    public JobRun? Get(string runId) => _runs.TryGetValue(runId, out var run) ? run : null;

    public bool Cancel(string runId)
    {
        if (!_runs.TryGetValue(runId, out var run) || run.IsCompleted) return false;

        try
        {
            run.Cancellation.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public IReadOnlyList<JobRun> Active() =>
        _runs.Values.Where(x => !x.IsCompleted).OrderBy(x => x.StartedAt).ToList();

    private static RunProgressDto ToDto(JobProgress p) => new(
        p.JobId, p.Completed, p.Total, p.Success, p.Failed, p.Skipped, p.Percent,
        p.CurrentFile, p.Message, p.ItemStatus is null ? null : StatusText.Of(p.ItemStatus.Value));

    /// <summary>完了済みの古い実行を捨てる。</summary>
    private void Trim()
    {
        if (_runs.Count <= MaxRetained) return;

        foreach (var old in _runs.Values
            .Where(x => x.IsCompleted)
            .OrderBy(x => x.StartedAt)
            .Take(_runs.Count - MaxRetained))
        {
            _runs.TryRemove(old.RunId, out _);
        }
    }
}
