using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Files;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Ocr;
using OcrFileManager.Web.Services;

namespace OcrFileManager.Web.Endpoints;

/// <summary>接続状態・設定・監視フォルダ・フォルダ参照。</summary>
public static class SystemEndpoints
{
    public static void MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // ---- 稼働状況 ----
        api.MapGet("/health", async (OcrWebContext ctx, CancellationToken ct) =>
        {
            var (ok, message) = await ctx.Database.TestConnectionAsync(ct);
            bool schema = ok && await ctx.Database.SchemaExistsAsync(ct);

            int recovered = 0;
            if (schema)
            {
                // 前回異常終了して「実行中」のまま残ったジョブを整える (WinForms 版の起動時処理と同じ)
                try { recovered = await ctx.Jobs.RecoverStaleJobsAsync(ct); }
                catch (Exception) { recovered = 0; }
            }

            var languages = SafeLanguages(ctx);
            string? active = null;
            if (schema)
            {
                var settings = await ctx.LoadSettingsAsync(ct);
                active = settings.LanguageTag;
            }

            return Results.Ok(new HealthDto(
                ok, schema, message, ctx.Database.DataSource, ctx.Database.DatabaseName,
                languages, active, WindowsOcrEngine.MaxImageDimension, recovered,
                typeof(SystemEndpoints).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"));
        });

        api.MapPost("/database/initialize", async (OcrWebContext ctx, CancellationToken ct) =>
        {
            try
            {
                var log = await new DatabaseInitializer(ctx.Database).InitializeAsync(null, ct);
                var (ok, message) = await ctx.Database.TestConnectionAsync(ct);
                return Results.Ok(new { ok, message, log });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new ApiError(Core.Services.OcrJobService.Flatten(ex)));
            }
        });

        api.MapGet("/ocr/languages", (OcrWebContext ctx) => Results.Ok(SafeLanguages(ctx)));

        // ---- 設定 ----
        api.MapGet("/settings", async (OcrWebContext ctx, CancellationToken ct) =>
            Results.Ok(SettingsDto.From(await ctx.LoadSettingsAsync(ct))));

        api.MapPut("/settings", async (SettingsDto dto, OcrWebContext ctx, CancellationToken ct) =>
        {
            var current = await ctx.LoadSettingsAsync(ct);
            var updated = dto.ToSettings(current);

            // 値の丸めは OcrSettings 側の規則に合わせる (保存 → 読み直し)
            await ctx.SettingStore.SaveAsync(updated, ct);
            return Results.Ok(SettingsDto.From(await ctx.LoadSettingsAsync(ct)));
        });

        // ---- 監視フォルダ ----
        api.MapGet("/watch-folders", async (OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.SettingStore.GetWatchFoldersAsync(false, ct);
            return Results.Ok(rows.Select(WatchFolderDto.From));
        });

        api.MapPost("/watch-folders", async (WatchFolderRequest request, OcrWebContext ctx, CancellationToken ct) =>
        {
            var folder = (request.FolderPath ?? "").Trim().Trim('"');
            if (folder.Length == 0) return Results.BadRequest(new ApiError("フォルダを指定してください。"));
            if (!Directory.Exists(folder)) return Results.BadRequest(new ApiError("指定したフォルダが見つかりません。"));

            var id = await ctx.SettingStore.UpsertWatchFolderAsync(new WatchFolderRow
            {
                FolderPath = Path.GetFullPath(folder),
                IncludeSubfolders = request.IncludeSubfolders,
                FileFilter = string.IsNullOrWhiteSpace(request.FileFilter) ? null : request.FileFilter.Trim(),
                IsEnabled = request.IsEnabled,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            }, ct);

            return Results.Ok(new { folderId = id });
        });

        api.MapDelete("/watch-folders/{id:int}", async (int id, OcrWebContext ctx, CancellationToken ct) =>
        {
            await ctx.SettingStore.DeleteWatchFolderAsync(id, ct);
            return Results.NoContent();
        });

        api.MapPost("/watch-folders/{id:int}/toggle", async (int id, OcrWebContext ctx, CancellationToken ct) =>
        {
            var rows = await ctx.SettingStore.GetWatchFoldersAsync(false, ct);
            var row = rows.FirstOrDefault(x => x.FolderId == id);
            if (row is null) return Results.NotFound(new ApiError("登録が見つかりません。"));

            row.IsEnabled = !row.IsEnabled;
            await ctx.SettingStore.UpsertWatchFolderAsync(row, ct);
            return Results.Ok(WatchFolderDto.From(row));
        });

        // ---- フォルダ参照 (フォルダ選択ダイアログの代わり) ----
        api.MapGet("/browse", async (string? path, OcrWebContext ctx, CancellationToken ct) =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    var roots = DriveInfo.GetDrives()
                        .Where(x => x.IsReady)
                        .Select(x => new BrowseEntryDto($"{x.Name} ({x.DriveType})", x.RootDirectory.FullName))
                        .ToList();

                    return Results.Ok(new BrowseDto(null, null, roots, 0));
                }

                var full = Path.GetFullPath(path.Trim().Trim('"'));
                if (!Directory.Exists(full)) return Results.BadRequest(new ApiError("フォルダが見つかりません。"));

                var settings = await ctx.LoadSettingsAsync(ct);
                var extensions = settings.TargetExtensionList.ToHashSet(StringComparer.OrdinalIgnoreCase);

                var directories = new DirectoryInfo(full)
                    .EnumerateDirectories()
                    .Where(x => (x.Attributes & FileAttributes.System) == 0)
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(x => new BrowseEntryDto(x.Name, x.FullName))
                    .ToList();

                int fileCount = new DirectoryInfo(full)
                    .EnumerateFiles()
                    .Count(x => extensions.Contains(x.Extension.ToLowerInvariant()));

                return Results.Ok(new BrowseDto(full, Path.GetDirectoryName(full), directories, fileCount));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException)
            {
                return Results.BadRequest(new ApiError($"フォルダを読み取れません: {ex.Message}"));
            }
        });

        // ---- 一括実行前の件数確認 ----
        api.MapPost("/scan/preview", async (ScanPreviewRequest request, OcrWebContext ctx, CancellationToken ct) =>
        {
            var folder = (request.FolderPath ?? "").Trim().Trim('"');
            if (folder.Length == 0) return Results.BadRequest(new ApiError("フォルダを指定してください。"));
            if (!Directory.Exists(folder)) return Results.BadRequest(new ApiError("指定したフォルダが見つかりません。"));

            var settings = await ctx.LoadSettingsAsync(ct);
            var options = ScanOptions.FromSettings(settings, request.IncludeSubfolders, request.ExtensionFilter);

            var scan = await Task.Run(() => new FileScanner().Scan(folder, options, ct), ct);

            var groups = scan.Files
                .GroupBy(x => x.Extension)
                .OrderByDescending(x => x.Count())
                .Select(x => new ExtensionGroupDto(x.Key, x.Count(), x.Sum(f => f.Length)))
                .ToList();

            return Results.Ok(new ScanPreviewDto(
                scan.Files.Count,
                scan.TotalBytes,
                groups,
                scan.Skipped.Take(200).Select(x => new SkippedDto(x.FullPath, x.Reason)).ToList(),
                scan.InaccessibleFolders.Take(50).ToList()));
        });
    }

    private static List<LanguageDto> SafeLanguages(OcrWebContext ctx)
    {
        try
        {
            return ctx.EngineFactory.GetAvailableLanguages()
                .Select(x => new LanguageDto(x.LanguageTag, x.DisplayName))
                .ToList();
        }
        catch (Exception)
        {
            // OCR ランタイムが使えない環境でも画面自体は開けるようにする
            return [];
        }
    }
}
