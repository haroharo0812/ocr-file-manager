using System.Net;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;
using OcrFileManager.Web.Services;

namespace OcrFileManager.Web.Endpoints;

/// <summary>③履歴と結果、管理台帳、全文検索、履歴のパージ。</summary>
public static class HistoryEndpoints
{
    public static void MapHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // ---- ジョブ履歴 ----
        api.MapGet("/jobs", async (
            DateTime? from, DateTime? to, string? jobType, string? status, string? keyword, int? top,
            OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.Jobs.GetHistoryAsync(BuildFilter(from, to, jobType, status, keyword, top), ct);
            return Results.Ok(rows.Select(JobDto.From));
        });

        api.MapGet("/jobs/export.csv", async (
            DateTime? from, DateTime? to, string? jobType, string? status, string? keyword, int? top,
            OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.Jobs.GetHistoryAsync(BuildFilter(from, to, jobType, status, keyword, top), ct);
            var bytes = ExportService.ToCsvBytes(ExportService.BuildJobHistoryCsv(rows));
            return Results.File(bytes, "text/csv", $"ocr_job_history_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        });

        api.MapGet("/jobs/{jobId:long}/items", async (long jobId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var items = await ctx.Jobs.GetItemsAsync(jobId, ct);
            return Results.Ok(items.Select(JobItemDto.From));
        });

        api.MapGet("/jobs/{jobId:long}/items/export.csv", async (long jobId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var items = await ctx.Jobs.GetItemsAsync(jobId, ct);
            var bytes = ExportService.ToCsvBytes(ExportService.BuildJobItemsCsv(items));
            return Results.File(bytes, "text/csv", $"ocr_job_items_{jobId}.csv");
        });

        api.MapGet("/jobs/{jobId:long}/logs", async (long jobId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var logs = await ctx.Jobs.GetLogsAsync(jobId, ct);
            return Results.Ok(logs.Select(x => new LogDto(x.CreatedAt, x.Level, x.Message)));
        });

        // ジョブ内の成功分をまとめて 1 つのテキストにして返す
        api.MapGet("/jobs/{jobId:long}/text.txt", async (long jobId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var items = await ctx.Jobs.GetItemsAsync(jobId, ct);
            var builder = new System.Text.StringBuilder();

            foreach (var item in items.Where(x => x.Status == ItemStatus.Success))
            {
                var text = await ctx.Results.GetItemTextAsync(item.JobItemId, ct);
                if (text.Length == 0) continue;

                builder.AppendLine($"========== {item.FileName} ==========");
                builder.AppendLine(item.SourcePath);
                builder.AppendLine();
                builder.AppendLine(text);
                builder.AppendLine();
            }

            return TextFile(builder.ToString(), $"ocr_job_{jobId}.txt");
        });

        // ---- 明細の結果 ----
        api.MapGet("/items/{jobItemId:long}/text", async (long jobItemId, OcrWebContext ctx, CancellationToken ct) =>
            Results.Ok(new { text = await ctx.Results.GetItemTextAsync(jobItemId, ct) }));

        api.MapGet("/items/{jobItemId:long}/text.txt", async (long jobItemId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var text = await ctx.Results.GetItemTextAsync(jobItemId, ct);
            return TextFile(text, $"ocr_item_{jobItemId}.txt");
        });

        api.MapGet("/items/{jobItemId:long}/pages", async (long jobItemId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var pages = await ctx.Results.GetPagesAsync(jobItemId, true, ct);
            return Results.Ok(pages.Select(PageDto.From));
        });

        api.MapGet("/pages/{pageResultId:long}/text", async (long pageResultId, OcrWebContext ctx, CancellationToken ct) =>
            Results.Ok(new { text = await ctx.Results.GetPageTextAsync(pageResultId, ct) }));

        api.MapGet("/pages/{pageResultId:long}/lines", async (long pageResultId, OcrWebContext ctx, CancellationToken ct) =>
        {
            var lines = await ctx.Results.GetTextLinesAsync(pageResultId, ct);
            return Results.Ok(lines.Select(x => new
            {
                x.LineNo, x.TextContent, x.WordCount, x.BBoxX, x.BBoxY, x.BBoxWidth, x.BBoxHeight,
            }));
        });

        // ---- 管理台帳 ----
        api.MapGet("/documents", async (string? keyword, string? status, int? top, OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.Documents.SearchAsync(
                string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
                ParseItemStatus(status),
                top is > 0 ? top.Value : 500,
                ct);

            return Results.Ok(rows.Select(DocumentDto.From));
        });

        // 直近がスキップでも、その前に成功したときの本文を返す
        api.MapGet("/documents/{documentId:long}/text", async (long documentId, OcrWebContext ctx, CancellationToken ct) =>
            Results.Ok(new { text = await ctx.Results.GetLatestDocumentTextAsync(documentId, ct) }));

        api.MapGet("/documents/export.csv", async (string? keyword, string? status, int? top, OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.Documents.SearchAsync(
                string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
                ParseItemStatus(status),
                top is > 0 ? top.Value : 500,
                ct);

            var bytes = ExportService.ToCsvBytes(ExportService.BuildDocumentsCsv(rows));
            return Results.File(bytes, "text/csv", $"ocr_documents_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        });

        // ---- 全文検索 ----
        api.MapGet("/search", async (string? keyword, int? top, OcrWebContext ctx, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(keyword)) return Results.Ok(Array.Empty<SearchHitDto>());

            var hits = await ctx.Results.SearchAsync(keyword, top is > 0 ? top.Value : 200, ct);
            return Results.Ok(hits.Select(SearchHitDto.From));
        });

        api.MapGet("/search/export.csv", async (string? keyword, int? top, OcrWebContext ctx, CancellationToken ct) =>
        {
            List<SearchHitRow> hits = string.IsNullOrWhiteSpace(keyword)
                ? []
                : await ctx.Results.SearchAsync(keyword, top is > 0 ? top.Value : 200, ct);

            var bytes = ExportService.ToCsvBytes(ExportService.BuildSearchHitsCsv(hits));
            return Results.File(bytes, "text/csv", $"ocr_search_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        });

        // ---- 履歴のパージ ----
        api.MapPost("/history/purge", async (PurgeRequest request, OcrWebContext ctx, CancellationToken ct) =>
        {
            var settings = await ctx.LoadSettingsAsync(ct);
            int days = request.Days is > 0 ? request.Days.Value : settings.RetentionDays;
            var before = DateTime.Now.Date.AddDays(-days);

            var deleted = await ctx.Jobs.PurgeAsync(before, ct);
            return Results.Ok(new { deleted, before });
        });

        // ---- 原本ファイルを開く (プレビュー / ダウンロード) ----
        api.MapGet("/files/raw", (string path) =>
        {
            if (string.IsNullOrWhiteSpace(path)) return Results.BadRequest(new ApiError("パスを指定してください。"));

            var full = Path.GetFullPath(path);
            if (!File.Exists(full)) return Results.NotFound(new ApiError("ファイルが見つかりません。"));
            if (!PageImageSourceFactoryIsSupported(full)) return Results.BadRequest(new ApiError("対応していない形式です。"));

            var contentType = Path.GetExtension(full).ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" or ".jfif" or ".jpe" => "image/jpeg",
                ".gif" => "image/gif",
                ".bmp" or ".dib" => "image/bmp",
                ".tif" or ".tiff" => "image/tiff",
                ".webp" => "image/webp",
                _ => "application/octet-stream",
            };

            return Results.File(File.OpenRead(full), contentType, Path.GetFileName(full), enableRangeProcessing: true);
        });
    }

    private static bool PageImageSourceFactoryIsSupported(string path) =>
        Core.Imaging.PageImageSourceFactory.IsSupported(path);

    private static IResult TextFile(string text, string fileName)
    {
        var bytes = new System.Text.UTF8Encoding(true).GetPreamble()
            .Concat(System.Text.Encoding.UTF8.GetBytes(text))
            .ToArray();

        return Results.File(bytes, "text/plain; charset=utf-8", fileName);
    }

    private static JobHistoryFilter BuildFilter(
        DateTime? from, DateTime? to, string? jobType, string? status, string? keyword, int? top) => new()
    {
        From = from,
        To = to?.Date.AddDays(1),
        JobType = ParseJobType(jobType),
        Status = ParseJobStatus(status),
        Keyword = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
        Top = top is > 0 ? top.Value : 500,
    };

    private static JobType? ParseJobType(string? value) => value switch
    {
        "manual" or "1" => JobType.ManualFiles,
        "folder" or "2" => JobType.FolderBatch,
        "rerun" or "3" => JobType.Rerun,
        _ => null,
    };

    private static JobStatus? ParseJobStatus(string? value) => value switch
    {
        "running" or "1" => JobStatus.Running,
        "completed" or "2" => JobStatus.Completed,
        "failed" or "3" => JobStatus.Failed,
        "canceled" or "4" => JobStatus.Canceled,
        _ => null,
    };

    private static ItemStatus? ParseItemStatus(string? value) => value switch
    {
        "pending" or "0" => ItemStatus.Pending,
        "success" or "2" => ItemStatus.Success,
        "failed" or "3" => ItemStatus.Failed,
        "skipped" or "4" => ItemStatus.Skipped,
        _ => null,
    };
}
