using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Web.Services;

namespace OcrFileManager.Tests;

/// <summary>
/// Web API を実際に立ち上げて叩く結合テスト。
/// 接続先は検証用 DB、OCR エンジンはテスト用実装に差し替えるので結果が安定する。
/// </summary>
[Collection(DatabaseCollection.Name)]
public class WebApiTests : IClassFixture<WebApiTests.Factory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly DatabaseFixture _fixture;
    private readonly Factory _factory;
    private readonly HttpClient _client;

    public WebApiTests(DatabaseFixture fixture, Factory factory)
    {
        _fixture = fixture;
        _factory = factory;
        _factory.ConnectionString = fixture.ConnectionString;
        _client = factory.CreateClient();
    }

    public void Dispose() => _client.Dispose();

    private bool Skip => !_fixture.Available;

    /// <summary>テスト用のホスト。接続先とエンジンだけ差し替える。</summary>
    public sealed class Factory : WebApplicationFactory<Program>
    {
        public string ConnectionString { get; set; } = "";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("urls", "http://127.0.0.1:0");

            builder.ConfigureServices(services =>
            {
                var config = new AppConfig
                {
                    ConnectionString = ConnectionString,
                    UploadFolder = Path.Combine(Path.GetTempPath(), "ocrtest_upload_" + Guid.NewGuid().ToString("N")[..8]),
                };

                config.Defaults.MaxDegreeOfParallelism = 1;
                config.Defaults.MinDimension = 0;

                services.RemoveAll<AppConfig>();
                services.RemoveAll<OcrWebContext>();
                services.AddSingleton(config);
                services.AddSingleton(_ => new OcrWebContext(config, new FakeOcrEngineFactory()));
            });
        }
    }

    private async Task<T> GetAsync<T>(string url)
    {
        var response = await _client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>実行が終わるまで待つ。</summary>
    private async Task<JsonElement> WaitForRunAsync(string runId, int timeoutSeconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            var snapshot = await GetAsync<JsonElement>($"/api/runs/{runId}");
            if (snapshot.GetProperty("completed").GetBoolean()) return snapshot;
            await Task.Delay(150);
        }

        throw new TimeoutException($"実行 {runId} が時間内に終わりませんでした。");
    }

    [Fact]
    public async Task Health_接続状態とOCR言語を返す()
    {
        if (Skip) return;

        var health = await GetAsync<JsonElement>("/api/health");

        Assert.True(health.GetProperty("databaseConnected").GetBoolean());
        Assert.True(health.GetProperty("schemaReady").GetBoolean());
        Assert.Contains(DatabaseFixture.DatabaseName, health.GetProperty("databaseName").GetString());
        Assert.NotEmpty(health.GetProperty("languages").EnumerateArray());
    }

    [Fact]
    public async Task Settings_取得して保存できる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var settings = await GetAsync<JsonElement>("/api/settings");
        Assert.True(settings.GetProperty("renderDpi").GetInt32() > 0);

        var updated = new
        {
            languageTag = "ja",
            normalizeText = true,
            saveTextLines = true,
            renderDpi = 222,
            maxDimension = 9000,
            minDimension = 0,
            maxDegreeOfParallelism = 1,
            skipUnchangedFiles = true,
            maxFileSizeMb = 150,
            targetExtensions = ".pdf;.png",
            excludeFolders = "obj;bin",
            retentionDays = 100,
        };

        var response = await _client.PutAsJsonAsync("/api/settings", updated);
        response.EnsureSuccessStatusCode();

        var saved = await GetAsync<JsonElement>("/api/settings");
        Assert.Equal(222, saved.GetProperty("renderDpi").GetInt32());
        Assert.Equal(".pdf;.png", saved.GetProperty("targetExtensions").GetString());
        Assert.Equal(100, saved.GetProperty("retentionDays").GetInt32());
    }

    [Fact]
    public async Task ファイル指定で実行し履歴と本文を取得できる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var path = _fixture.CreateSampleImage("web_a.png", "Web からの実行");

        var start = await _client.PostAsJsonAsync("/api/jobs/files", new { paths = new[] { path }, force = true });
        start.EnsureSuccessStatusCode();

        var started = await start.Content.ReadFromJsonAsync<JsonElement>(Json);
        var runId = started.GetProperty("runId").GetString()!;

        var snapshot = await WaitForRunAsync(runId);
        var result = snapshot.GetProperty("result");

        Assert.Equal("完了", result.GetProperty("status").GetString());
        Assert.Equal(1, result.GetProperty("success").GetInt32());

        long jobId = result.GetProperty("jobId").GetInt64();

        var jobs = await GetAsync<JsonElement[]>("/api/jobs?top=10");
        Assert.Contains(jobs, x => x.GetProperty("jobId").GetInt64() == jobId);

        var items = await GetAsync<JsonElement[]>($"/api/jobs/{jobId}/items");
        Assert.Single(items);
        Assert.Equal("成功", items[0].GetProperty("status").GetString());

        long jobItemId = items[0].GetProperty("jobItemId").GetInt64();
        var text = await GetAsync<JsonElement>($"/api/items/{jobItemId}/text");
        Assert.False(string.IsNullOrWhiteSpace(text.GetProperty("text").GetString()));

        var pages = await GetAsync<JsonElement[]>($"/api/items/{jobItemId}/pages");
        Assert.Single(pages);
        Assert.Equal(1, pages[0].GetProperty("pageNo").GetInt32());

        var logs = await GetAsync<JsonElement[]>($"/api/jobs/{jobId}/logs");
        Assert.NotEmpty(logs);
    }

    [Fact]
    public async Task アップロードした画像をOCRできる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var path = _fixture.CreateSampleImage("web_upload.png", "アップロード経由");
        var bytes = await File.ReadAllBytesAsync(path);

        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(file, "files", "アップロード.png");
        content.Add(new StringContent("true"), "force");

        var response = await _client.PostAsync("/api/jobs/upload", content);
        response.EnsureSuccessStatusCode();

        var started = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Single(started.GetProperty("saved").EnumerateArray());

        var snapshot = await WaitForRunAsync(started.GetProperty("runId").GetString()!);
        Assert.Equal(1, snapshot.GetProperty("result").GetProperty("success").GetInt32());
    }

    [Fact]
    public async Task アップロードに対象外の形式だけならエラーを返す()
    {
        if (Skip) return;

        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent("テキスト"u8.ToArray()), "files", "memo.txt");

        var response = await _client.PostAsync("/api/jobs/upload", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Contains("OCR できる形式", error.GetProperty("error").GetString());
    }

    [Fact]
    public async Task フォルダ一括の件数確認と実行ができる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var folder = Path.Combine(_fixture.WorkFolder, "web_folder_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.Copy(_fixture.CreateSampleImage("wf1.png", "1 枚目"), Path.Combine(folder, "a.png"));
        File.Copy(_fixture.CreateSampleImage("wf2.png", "2 枚目"), Path.Combine(folder, "b.png"));
        await File.WriteAllTextAsync(Path.Combine(folder, "memo.txt"), "対象外");

        var previewResponse = await _client.PostAsJsonAsync("/api/scan/preview", new
        {
            folderPath = folder,
            includeSubfolders = true,
            extensionFilter = ".png",
        });
        previewResponse.EnsureSuccessStatusCode();

        var preview = await previewResponse.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(2, preview.GetProperty("fileCount").GetInt32());

        var start = await _client.PostAsJsonAsync("/api/jobs/folder", new
        {
            folderPath = folder,
            includeSubfolders = true,
            extensionFilter = ".png",
            force = true,
        });
        start.EnsureSuccessStatusCode();

        var started = await start.Content.ReadFromJsonAsync<JsonElement>(Json);
        var snapshot = await WaitForRunAsync(started.GetProperty("runId").GetString()!);

        Assert.Equal(2, snapshot.GetProperty("result").GetProperty("success").GetInt32());
    }

    [Fact]
    public async Task 同じ内容の2回目はスキップされる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var path = _fixture.CreateSampleImage("web_skip.png", "スキップ確認");

        var first = await _client.PostAsJsonAsync("/api/jobs/files", new { paths = new[] { path }, force = false });
        var firstRun = await first.Content.ReadFromJsonAsync<JsonElement>(Json);
        await WaitForRunAsync(firstRun.GetProperty("runId").GetString()!);

        var second = await _client.PostAsJsonAsync("/api/jobs/files", new { paths = new[] { path }, force = false });
        var secondRun = await second.Content.ReadFromJsonAsync<JsonElement>(Json);
        var snapshot = await WaitForRunAsync(secondRun.GetProperty("runId").GetString()!);

        Assert.Equal(1, snapshot.GetProperty("result").GetProperty("skipped").GetInt32());
        Assert.Equal(0, snapshot.GetProperty("result").GetProperty("success").GetInt32());
    }

    [Fact]
    public async Task 台帳と検索とCSV出力が動く()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var path = _fixture.CreateSampleImage("web_search.png", "検索対象");
        var start = await _client.PostAsJsonAsync("/api/jobs/files", new { paths = new[] { path }, force = true });
        var started = await start.Content.ReadFromJsonAsync<JsonElement>(Json);
        await WaitForRunAsync(started.GetProperty("runId").GetString()!);

        var documents = await GetAsync<JsonElement[]>("/api/documents?top=10");
        Assert.Single(documents);
        Assert.True(documents[0].GetProperty("fileExists").GetBoolean());

        long documentId = documents[0].GetProperty("documentId").GetInt64();
        var documentText = await GetAsync<JsonElement>($"/api/documents/{documentId}/text");
        Assert.False(string.IsNullOrWhiteSpace(documentText.GetProperty("text").GetString()));

        // テスト用エンジンは「テスト行 / 合計1,000円」を返す
        var hits = await GetAsync<JsonElement[]>("/api/search?keyword=テスト行");
        Assert.Single(hits);
        Assert.Empty(await GetAsync<JsonElement[]>("/api/search?keyword=存在しない語句"));

        foreach (var url in new[] { "/api/jobs/export.csv", "/api/documents/export.csv", "/api/search/export.csv?keyword=テスト行" })
        {
            var csv = await _client.GetAsync(url);
            csv.EnsureSuccessStatusCode();

            var bytes = await csv.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());   // Excel 用 BOM
            Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task 監視フォルダをAPIから登録削除できる()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var folder = Path.Combine(_fixture.WorkFolder, "web_watch");
        Directory.CreateDirectory(folder);

        var created = await _client.PostAsJsonAsync("/api/watch-folders", new
        {
            folderPath = folder,
            includeSubfolders = true,
            fileFilter = ".pdf",
        });
        created.EnsureSuccessStatusCode();

        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        int id = body.GetProperty("folderId").GetInt32();

        var rows = await GetAsync<JsonElement[]>("/api/watch-folders");
        Assert.Single(rows);
        Assert.True(rows[0].GetProperty("exists").GetBoolean());

        var toggled = await _client.PostAsync($"/api/watch-folders/{id}/toggle", null);
        toggled.EnsureSuccessStatusCode();
        var toggledBody = await toggled.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.False(toggledBody.GetProperty("isEnabled").GetBoolean());

        var deleted = await _client.DeleteAsync($"/api/watch-folders/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await GetAsync<JsonElement[]>("/api/watch-folders"));
    }

    [Fact]
    public async Task フォルダ参照APIがドライブとサブフォルダを返す()
    {
        if (Skip) return;

        var drives = await GetAsync<JsonElement>("/api/browse");
        Assert.NotEmpty(drives.GetProperty("directories").EnumerateArray());

        var folder = Path.Combine(_fixture.WorkFolder, "browse_test");
        Directory.CreateDirectory(Path.Combine(folder, "child"));

        var listed = await GetAsync<JsonElement>($"/api/browse?path={Uri.EscapeDataString(folder)}");
        Assert.Equal(folder, listed.GetProperty("currentPath").GetString());
        Assert.Single(listed.GetProperty("directories").EnumerateArray());
    }

    [Theory]
    [InlineData("/api/jobs/files", "{\"paths\":[]}")]
    [InlineData("/api/jobs/folder", "{\"folderPath\":\"\"}")]
    [InlineData("/api/scan/preview", "{\"folderPath\":\"Z:\\\\存在しないフォルダ\"}")]
    public async Task 不正な入力は400を返す(string url, string body)
    {
        if (Skip) return;

        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await _client.PostAsync(url, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 存在しないAPIは404のJSONを返す()
    {
        if (Skip) return;

        var response = await _client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task 存在しない実行IDは404を返す()
    {
        if (Skip) return;

        var response = await _client.GetAsync("/api/runs/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var cancel = await _client.PostAsync("/api/runs/does-not-exist/cancel", null);
        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);
    }

    [Fact]
    public async Task 原本ファイルをダウンロードできる()
    {
        if (Skip) return;

        var path = _fixture.CreateSampleImage("web_raw.png", "原本");

        var response = await _client.GetAsync($"/api/files/raw?path={Uri.EscapeDataString(path)}");
        response.EnsureSuccessStatusCode();

        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 0);

        var missing = await _client.GetAsync("/api/files/raw?path=" + Uri.EscapeDataString(Path.Combine(_fixture.WorkFolder, "nope.png")));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 履歴のパージAPIが動く()
    {
        if (Skip) return;
        await _fixture.TruncateAsync();

        var response = await _client.PostAsJsonAsync("/api/history/purge", new { days = 365 });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(body.GetProperty("deleted").GetInt32() >= 0);
    }
}
