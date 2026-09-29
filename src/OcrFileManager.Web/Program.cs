using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Web;
using OcrFileManager.Web.Endpoints;
using OcrFileManager.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// WinForms 版 / CLI 版と同じ appsettings.json を使う
var appConfig = AppConfig.Load(Path.Combine(AppContext.BaseDirectory, AppConfig.FileName));

int port = ResolvePort(args, appConfig);
bool allowRemote = args.Contains("--allow-remote", StringComparer.OrdinalIgnoreCase);

// このアプリはサーバー上の任意のパスを OCR でき、フォルダも参照できる。
// 既定ではループバックだけで待ち受け、外部からは触れないようにする。
// localhost が IPv6 (::1) に解決される環境でも開けるよう、両方の loopback を待ち受ける
builder.WebHost.UseUrls(allowRemote
    ? $"http://0.0.0.0:{port}"
    : $"http://127.0.0.1:{port};http://[::1]:{port}");

builder.Services.AddSingleton(appConfig);
builder.Services.AddSingleton(sp => new OcrWebContext(sp.GetRequiredService<AppConfig>()));
builder.Services.AddSingleton<JobRunRegistry>();
builder.Services.AddProblemDetails();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
});

// 大きな PDF / TIFF のアップロードを許す
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024;
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartHeadersLengthLimit = int.MaxValue;
});

builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(options =>
{
    options.Limits.MaxRequestBodySize = 2L * 1024 * 1024 * 1024;
});

var app = builder.Build();

// ループバック以外からのアクセスを弾く (--allow-remote 指定時を除く)
if (!allowRemote)
{
    app.Use(async (context, next) =>
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote is not null && !IPAddress.IsLoopback(remote))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiError("この端末以外からは利用できません。"));
            return;
        }

        await next();
    });
}

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
    var message = feature?.Error is { } error
        ? OcrFileManager.Core.Services.OcrJobService.Flatten(error)
        : "予期しないエラーが発生しました。";

    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new ApiError(message));
}));

// React のビルド成果物 (wwwroot) を配信する。
// dotnet run ではプロジェクト直下、発行後は実行ファイルの隣を見る
// (プロジェクト直下を優先すると npm run build の結果が再ビルド無しで反映される)
var webRoot = Directory.Exists(app.Environment.WebRootPath ?? string.Empty)
    ? app.Environment.WebRootPath!
    : Path.Combine(AppContext.BaseDirectory, "wwwroot");

if (Directory.Exists(webRoot))
{
    var provider = new PhysicalFileProvider(webRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
}

app.MapSystemEndpoints();
app.MapJobEndpoints();
app.MapHistoryEndpoints();

// SPA なので、API 以外のパスは index.html を返す
app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new ApiError("API が見つかりません。"));
        return;
    }

    var index = Path.Combine(webRoot, "index.html");
    if (!File.Exists(index))
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(
            "画面がまだビルドされていません。web フォルダで npm install && npm run build を実行してください。");
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(index);
});

var address = $"http://127.0.0.1:{port}/";
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine($"OCR ファイル管理システム (Web) を起動しました: {address}");
Console.WriteLine($"データベース: {appConfig.ConnectionString}");
if (allowRemote) Console.WriteLine("警告: --allow-remote が指定されています。信頼できるネットワークでのみ使用してください。");

if (args.Contains("--open", StringComparer.OrdinalIgnoreCase))
{
    try
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"ブラウザを開けませんでした: {ex.Message}");
    }
}

app.Run();

static int ResolvePort(string[] args, AppConfig config)
{
    int index = Array.FindIndex(args, x => x.Equals("--port", StringComparison.OrdinalIgnoreCase));
    if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var fromArgs) && fromArgs is > 0 and < 65536)
    {
        return fromArgs;
    }

    return config.WebPort is > 0 and < 65536 ? config.WebPort : 5280;
}

/// <summary>結合テストから参照できるようにする。</summary>
public partial class Program;
