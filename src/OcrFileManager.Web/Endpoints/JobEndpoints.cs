using System.Text;
using System.Text.Json;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;
using OcrFileManager.Web.Services;

namespace OcrFileManager.Web.Endpoints;

/// <summary>OCR の実行（①ファイル指定 / ②フォルダ一括 / 再実行）と進捗配信。</summary>
public static class JobEndpoints
{
    private static readonly JsonSerializerOptions SseJson = new(JsonSerializerDefaults.Web);

    public static void MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // ---- ① ファイルを指定して実行（サーバー上のパス） ----
        api.MapPost("/jobs/files", (RunFilesRequest request, OcrWebContext ctx, JobRunRegistry runs) =>
        {
            var paths = Normalize(request.Paths);
            if (paths.Count == 0) return Results.BadRequest(new ApiError("ファイルを 1 つ以上指定してください。"));

            var title = paths.Count == 1 ? $"ファイル選択: {Path.GetFileName(paths[0])}" : $"ファイル選択: {paths.Count} 件";
            var run = runs.Start(JobType.ManualFiles, title, (progress, ct) =>
                ctx.JobService.RunFilesAsync(paths, request.Force, request.LanguageTag, progress, ct));

            return Results.Ok(new StartedRunDto(run.RunId, title));
        });

        // ---- ① ブラウザからアップロードして実行 ----
        api.MapPost("/jobs/upload", async (HttpRequest http, OcrWebContext ctx, JobRunRegistry runs) =>
        {
            if (!http.HasFormContentType) return Results.BadRequest(new ApiError("multipart/form-data で送信してください。"));

            var form = await http.ReadFormAsync();
            var files = form.Files;
            if (files.Count == 0) return Results.BadRequest(new ApiError("ファイルが含まれていません。"));

            bool force = ParseBool(form["force"]);
            string? language = string.IsNullOrWhiteSpace(form["languageTag"]) ? null : form["languageTag"].ToString();

            var folder = ctx.EnsureUploadFolder();
            var saved = new List<string>();
            var rejected = new List<string>();

            foreach (var file in files)
            {
                var name = Path.GetFileName(file.FileName);
                if (string.IsNullOrWhiteSpace(name)) continue;

                if (!PageImageSourceFactory.IsSupported(name))
                {
                    rejected.Add(name);
                    continue;
                }

                var target = UniquePath(folder, name);
                await using (var stream = File.Create(target))
                {
                    await file.CopyToAsync(stream);
                }

                saved.Add(target);
            }

            if (saved.Count == 0)
            {
                return Results.BadRequest(new ApiError(
                    $"OCR できる形式のファイルがありませんでした。{(rejected.Count > 0 ? "対象外: " + string.Join(", ", rejected) : "")}"));
            }

            var title = saved.Count == 1
                ? $"ファイル選択(アップロード): {Path.GetFileName(saved[0])}"
                : $"ファイル選択(アップロード): {saved.Count} 件";

            var run = runs.Start(JobType.ManualFiles, title, (progress, ct) =>
                ctx.JobService.RunFilesAsync(saved, force, language, progress, ct));

            return Results.Ok(new { runId = run.RunId, title, saved, rejected });
        })
        .DisableAntiforgery();

        // ---- ② フォルダ一括 ----
        api.MapPost("/jobs/folder", (RunFolderRequest request, OcrWebContext ctx, JobRunRegistry runs) =>
        {
            var folder = (request.FolderPath ?? "").Trim().Trim('"');
            if (folder.Length == 0) return Results.BadRequest(new ApiError("フォルダを指定してください。"));
            if (!Directory.Exists(folder)) return Results.BadRequest(new ApiError("指定したフォルダが見つかりません。"));

            var full = Path.GetFullPath(folder);
            var title = $"フォルダ一括: {full}";

            var run = runs.Start(JobType.FolderBatch, title, (progress, ct) =>
                ctx.JobService.RunAsync(new OcrRunRequest
                {
                    JobType = JobType.FolderBatch,
                    FolderPath = full,
                    IncludeSubfolders = request.IncludeSubfolders,
                    ExtensionFilter = request.ExtensionFilter,
                    ForceReprocess = request.Force,
                    LanguageTag = request.LanguageTag,
                    WatchFolderId = request.WatchFolderId,
                }, progress, ct));

            return Results.Ok(new StartedRunDto(run.RunId, title));
        });

        // ---- 履歴・台帳からの再実行 ----
        api.MapPost("/jobs/rerun", (RunFilesRequest request, OcrWebContext ctx, JobRunRegistry runs) =>
        {
            var paths = Normalize(request.Paths);
            if (paths.Count == 0) return Results.BadRequest(new ApiError("再実行するファイルを指定してください。"));

            var title = $"再実行: {paths.Count} 件";
            var run = runs.Start(JobType.Rerun, title, (progress, ct) =>
            {
                var rerun = new OcrRunRequest { JobType = JobType.Rerun, ForceReprocess = true };
                rerun.Files.AddRange(paths);
                return ctx.JobService.RunAsync(rerun, progress, ct);
            });

            return Results.Ok(new StartedRunDto(run.RunId, title));
        });

        // ---- 実行中の一覧 ----
        api.MapGet("/runs", (JobRunRegistry runs) => Results.Ok(runs.Active().Select(x => new
        {
            runId = x.RunId,
            title = x.Title,
            startedAt = x.StartedAt,
            latest = x.Latest,
        })));

        // ---- 状態のスナップショット（再接続用） ----
        api.MapGet("/runs/{runId}", (string runId, JobRunRegistry runs) =>
        {
            var run = runs.Get(runId);
            if (run is null) return Results.NotFound(new ApiError("実行が見つかりません。"));

            return Results.Ok(new
            {
                runId = run.RunId,
                title = run.Title,
                startedAt = run.StartedAt,
                completed = run.IsCompleted,
                latest = run.Latest,
                progress = run.Buffered,
                result = run.Result,
            });
        });

        // ---- 進捗の実況 (Server-Sent Events) ----
        api.MapGet("/runs/{runId}/events", async (string runId, HttpContext http, JobRunRegistry runs) =>
        {
            var run = runs.Get(runId);
            if (run is null)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                await http.Response.WriteAsJsonAsync(new ApiError("実行が見つかりません。"));
                return;
            }

            http.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
            http.Response.Headers.CacheControl = "no-cache, no-transform";
            http.Response.Headers.Connection = "keep-alive";
            http.Response.Headers["X-Accel-Buffering"] = "no";

            await http.Response.Body.FlushAsync(http.RequestAborted);

            await foreach (var message in run.SubscribeAsync(http.RequestAborted))
            {
                var json = JsonSerializer.Serialize(message.Payload, SseJson);
                var bytes = Encoding.UTF8.GetBytes($"event: {message.Type}\ndata: {json}\n\n");

                await http.Response.Body.WriteAsync(bytes, http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);

                if (message.Type is "done" or "error") break;
            }
        });

        // ---- 中止 ----
        api.MapPost("/runs/{runId}/cancel", (string runId, JobRunRegistry runs) =>
            runs.Cancel(runId)
                ? Results.Ok(new { canceled = true })
                : Results.BadRequest(new ApiError("すでに終了しているか、実行が見つかりません。")));
    }

    private static List<string> Normalize(IEnumerable<string>? paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var raw in paths ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim().Trim('"'));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (seen.Add(full)) result.Add(full);
        }

        return result;
    }

    /// <summary>同名ファイルがあっても上書きしないよう連番を付ける。</summary>
    private static string UniquePath(string folder, string fileName)
    {
        var target = Path.Combine(folder, fileName);
        if (!File.Exists(target)) return target;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        for (int i = 2; i < 10000; i++)
        {
            target = Path.Combine(folder, $"{stem}_{i}{extension}");
            if (!File.Exists(target)) return target;
        }

        return Path.Combine(folder, $"{stem}_{Guid.NewGuid():N}{extension}");
    }

    private static bool ParseBool(string? value) =>
        value is not null && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");
}
