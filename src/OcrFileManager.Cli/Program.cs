using System.Globalization;
using System.Text;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Ocr;
using OcrFileManager.Core.Services;

namespace OcrFileManager.Cli;

/// <summary>
/// OCR ファイル管理システムのコマンドライン版。
/// タスクスケジューラからの夜間一括実行や、動作確認に使う。
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var config = AppConfig.Load();
        var database = new Database(config.ConnectionString);
        var options = ArgumentParser.Parse(args);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.WriteLine();
            Console.WriteLine("中止します...");
            cts.Cancel();
        };

        try
        {
            return options.Command switch
            {
                "init-db" => await InitDbAsync(database, cts.Token),
                "languages" => Languages(),
                "settings" => await ShowSettingsAsync(database, config, cts.Token),
                "file" => await RunFilesAsync(database, config, options, cts.Token),
                "folder" => await RunFolderAsync(database, config, options, cts.Token),
                "history" => await HistoryAsync(database, options, cts.Token),
                "items" => await ItemsAsync(database, options, cts.Token),
                "text" => await TextAsync(database, options, cts.Token),
                "search" => await SearchAsync(database, options, cts.Token),
                "docs" => await DocsAsync(database, options, cts.Token),
                "purge" => await PurgeAsync(database, config, options, cts.Token),
                _ => Unknown(options.Command),
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("中止しました。");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("エラー: " + OcrJobService.Flatten(ex));
            return 1;
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"不明なコマンド: {command}");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            OCR ファイル管理システム (CLI)

              ocrcli init-db                                   データベースを作成 / 更新する
              ocrcli languages                                 利用できる OCR 言語を表示する
              ocrcli settings                                  現在の設定を表示する

              ocrcli file <パス> [<パス> ...] [オプション]      ①ファイルを指定して OCR する
              ocrcli folder <フォルダ> [オプション]             ②フォルダ配下を一括 OCR する

              ocrcli history [--top 20]                        ③ジョブ履歴を表示する
              ocrcli items <ジョブID>                           ジョブの明細を表示する
              ocrcli text <明細ID> [--out <ファイル>]           OCR 結果テキストを表示 / 保存する
              ocrcli search <キーワード> [--top 50]             OCR 本文を検索する
              ocrcli docs [--keyword <語>] [--top 50]           登録済みファイルの一覧を表示する
              ocrcli purge [--days 365]                        古い履歴を削除する

            オプション
              --force            前回と同じ内容でも必ず OCR する
              --lang <タグ>      言語を指定する (既定は設定値。例 ja / en-US)
              --no-recursive     サブフォルダを対象にしない (folder のみ)
              --ext <一覧>       対象拡張子を上書きする (例 ".pdf;.tif")
              --out <パス>       CSV / テキストの出力先
            """);
    }

    // ---------- 各コマンド ----------

    private static async Task<int> InitDbAsync(Database database, CancellationToken ct)
    {
        Console.WriteLine($"接続先: {database.DataSource} / {database.DatabaseName}");
        var progress = new Progress<string>(Console.WriteLine);
        await new DatabaseInitializer(database).InitializeAsync(progress, ct);

        var (ok, message) = await database.TestConnectionAsync(ct);
        Console.WriteLine(message);
        return ok ? 0 : 1;
    }

    private static int Languages()
    {
        var languages = new WindowsOcrEngineFactory().GetAvailableLanguages();
        if (languages.Count == 0)
        {
            Console.WriteLine("利用できる OCR 言語がありません。Windows の「言語と地域」で言語パックを追加してください。");
            return 1;
        }

        Console.WriteLine("利用できる OCR 言語:");
        foreach (var language in languages)
        {
            Console.WriteLine($"  {language.LanguageTag,-12} {language.DisplayName}");
        }

        Console.WriteLine($"1 辺の最大画素数: {WindowsOcrEngine.MaxImageDimension}");
        return 0;
    }

    private static async Task<int> ShowSettingsAsync(Database database, AppConfig config, CancellationToken ct)
    {
        var (ok, message) = await database.TestConnectionAsync(ct);
        Console.WriteLine(message);
        if (!ok) return 1;

        var settings = await new SettingRepository(database).LoadAsync(config.Defaults, ct);
        foreach (var pair in settings.ToDictionary().OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"  {pair.Key,-30} {pair.Value}");
        }

        return 0;
    }

    private static async Task<int> RunFilesAsync(Database database, AppConfig config, CliOptions options, CancellationToken ct)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("OCR するファイルを指定してください。");
            return 2;
        }

        var service = CreateService(database, config);
        var result = await service.RunFilesAsync(options.Positional, options.Force, options.Language, CreateProgress(), ct);
        return Report(result);
    }

    private static async Task<int> RunFolderAsync(Database database, AppConfig config, CliOptions options, CancellationToken ct)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("OCR するフォルダを指定してください。");
            return 2;
        }

        var service = CreateService(database, config);
        var result = await service.RunFolderAsync(
            options.Positional[0],
            !options.NoRecursive,
            options.Extensions,
            options.Force,
            options.Language,
            CreateProgress(),
            ct);

        return Report(result);
    }

    private static async Task<int> HistoryAsync(Database database, CliOptions options, CancellationToken ct)
    {
        var rows = await new JobRepository(database).GetHistoryAsync(new JobHistoryFilter { Top = options.Top ?? 20 }, ct);

        Console.WriteLine($"{"ID",6} {"種別",-14} {"状態",-8} {"対象",5} {"成功",5} {"失敗",5} {"skip",5} {"ページ",6} {"秒",8}  開始");
        foreach (var row in rows)
        {
            Console.WriteLine($"{row.JobId,6} {row.JobTypeName,-14} {row.StatusName,-8} {row.TotalCount,5} {row.SuccessCount,5} " +
                              $"{row.FailedCount,5} {row.SkippedCount,5} {row.TotalPageCount,6} {row.ElapsedSec,8:F1}  " +
                              $"{row.StartedAt:yyyy/MM/dd HH:mm:ss}  {row.JobName}");
        }

        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            ExportService.ExportJobHistory(options.Out!, rows);
            Console.WriteLine($"CSV を出力しました: {options.Out}");
        }

        return 0;
    }

    private static async Task<int> ItemsAsync(Database database, CliOptions options, CancellationToken ct)
    {
        if (options.Positional.Count == 0 || !long.TryParse(options.Positional[0], out var jobId))
        {
            Console.Error.WriteLine("ジョブ ID を指定してください。");
            return 2;
        }

        var items = await new JobRepository(database).GetItemsAsync(jobId, ct);
        Console.WriteLine($"{"明細ID",8} {"状態",-8} {"ページ",6} {"文字",8} {"秒",7}  ファイル");
        foreach (var item in items)
        {
            Console.WriteLine($"{item.JobItemId,8} {item.StatusName,-8} {item.PageCount,6} {item.CharCount,8} {item.ElapsedSec,7:F1}  {item.FileName}");
            if (!string.IsNullOrWhiteSpace(item.SkipReason)) Console.WriteLine($"{"",8} └ スキップ理由: {item.SkipReason}");
            if (!string.IsNullOrWhiteSpace(item.ErrorMessage)) Console.WriteLine($"{"",8} └ エラー: {item.ErrorMessage}");
        }

        var logs = await new JobRepository(database).GetLogsAsync(jobId, ct);
        if (logs.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("ログ:");
            foreach (var (createdAt, level, message) in logs)
            {
                Console.WriteLine($"  {createdAt:HH:mm:ss} [{level}] {message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            ExportService.ExportJobItems(options.Out!, items);
            Console.WriteLine($"CSV を出力しました: {options.Out}");
        }

        return 0;
    }

    private static async Task<int> TextAsync(Database database, CliOptions options, CancellationToken ct)
    {
        if (options.Positional.Count == 0 || !long.TryParse(options.Positional[0], out var jobItemId))
        {
            Console.Error.WriteLine("明細 ID を指定してください。");
            return 2;
        }

        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            await new ExportService(database).ExportItemTextAsync(jobItemId, options.Out!, ct);
            Console.WriteLine($"テキストを出力しました: {options.Out}");
            return 0;
        }

        var text = await new ResultRepository(database).GetItemTextAsync(jobItemId, ct);
        Console.WriteLine(text.Length == 0 ? "(結果がありません)" : text);
        return 0;
    }

    private static async Task<int> SearchAsync(Database database, CliOptions options, CancellationToken ct)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("検索キーワードを指定してください。");
            return 2;
        }

        var keyword = string.Join(' ', options.Positional);
        var hits = await new ResultRepository(database).SearchAsync(keyword, options.Top ?? 50, ct);

        Console.WriteLine($"「{keyword}」に一致: {hits.Count} 件");
        foreach (var hit in hits)
        {
            Console.WriteLine($"  [{hit.PageNo}p] {hit.FileName}  (明細ID {hit.JobItemId})");
            Console.WriteLine($"        {hit.TextPreview.Replace("\r", " ").Replace("\n", " ")}");
        }

        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            ExportService.ExportSearchHits(options.Out!, hits);
            Console.WriteLine($"CSV を出力しました: {options.Out}");
        }

        return 0;
    }

    private static async Task<int> DocsAsync(Database database, CliOptions options, CancellationToken ct)
    {
        var rows = await new DocumentRepository(database).SearchAsync(options.Keyword, null, options.Top ?? 50, ct);

        Console.WriteLine($"{"文書ID",7} {"状態",-8} {"ページ",6} {"文字",8}  最終OCR              ファイル");
        foreach (var row in rows)
        {
            Console.WriteLine($"{row.DocumentId,7} {row.LatestStatusName,-8} {row.PageCount,6} {row.TotalCharCount,8}  " +
                              $"{(row.LatestOcrAt is null ? "-".PadRight(19) : row.LatestOcrAt.Value.ToString("yyyy/MM/dd HH:mm:ss"))}  {row.FilePath}");
        }

        if (!string.IsNullOrWhiteSpace(options.Out))
        {
            ExportService.ExportDocuments(options.Out!, rows);
            Console.WriteLine($"CSV を出力しました: {options.Out}");
        }

        return 0;
    }

    private static async Task<int> PurgeAsync(Database database, AppConfig config, CliOptions options, CancellationToken ct)
    {
        var settings = await new SettingRepository(database).LoadAsync(config.Defaults, ct);
        int days = options.Days ?? settings.RetentionDays;
        var before = DateTime.Now.Date.AddDays(-days);

        var deleted = await new JobRepository(database).PurgeAsync(before, ct);
        Console.WriteLine($"{before:yyyy/MM/dd} より前の履歴 {deleted} 件を削除しました。");
        return 0;
    }

    // ---------- 補助 ----------

    private static OcrJobService CreateService(Database database, AppConfig config) =>
        new(database) { FallbackSettings = config.Defaults };

    private static IProgress<JobProgress> CreateProgress() => new Progress<JobProgress>(p =>
    {
        if (p.Total > 0)
        {
            Console.WriteLine($"[{p.Completed,4}/{p.Total,-4} {p.Percent,3}%] {p.Message}");
        }
        else
        {
            Console.WriteLine(p.Message);
        }
    });

    private static int Report(OcrRunResult result)
    {
        Console.WriteLine();
        Console.WriteLine($"ジョブ ID {result.JobId} — {StatusText.Of(result.Status)}");
        Console.WriteLine(result.Summary);
        return result.Status switch
        {
            JobStatus.Completed => result.Failed > 0 ? 3 : 0,
            JobStatus.Canceled => 130,
            _ => 1,
        };
    }
}

/// <summary>コマンドライン引数。</summary>
internal sealed class CliOptions
{
    public string Command { get; set; } = "";
    public List<string> Positional { get; } = [];
    public bool Force { get; set; }
    public bool NoRecursive { get; set; }
    public string? Language { get; set; }
    public string? Extensions { get; set; }
    public string? Out { get; set; }
    public string? Keyword { get; set; }
    public int? Top { get; set; }
    public int? Days { get; set; }
}

internal static class ArgumentParser
{
    public static CliOptions Parse(string[] args)
    {
        var options = new CliOptions { Command = args[0].ToLowerInvariant() };

        for (int i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--force" or "-f":
                    options.Force = true;
                    break;
                case "--no-recursive" or "-n":
                    options.NoRecursive = true;
                    break;
                case "--lang" or "-l":
                    options.Language = Next(args, ref i);
                    break;
                case "--ext" or "-e":
                    options.Extensions = Next(args, ref i);
                    break;
                case "--out" or "-o":
                    options.Out = Next(args, ref i);
                    break;
                case "--keyword" or "-k":
                    options.Keyword = Next(args, ref i);
                    break;
                case "--top" or "-t":
                    options.Top = ParseInt(Next(args, ref i));
                    break;
                case "--days" or "-d":
                    options.Days = ParseInt(Next(args, ref i));
                    break;
                default:
                    options.Positional.Add(arg);
                    break;
            }
        }

        return options;
    }

    private static string? Next(string[] args, ref int index) => index + 1 < args.Length ? args[++index] : null;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
}
