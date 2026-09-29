using System.Text;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.Tests;

/// <summary>CSV / テキストの書き出し。Excel でそのまま開ける形になっているかを見る。</summary>
public class ExportServiceTests : IDisposable
{
    private readonly string _folder;

    public ExportServiceTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "ocrtest_export_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
        }
    }

    private string Path1(string name) => Path.Combine(_folder, name);

    [Fact]
    public void WriteCsv_UTF8のBOM付きで出力する()
    {
        var path = Path1("bom.csv");

        ExportService.WriteCsv(path, ["列1"], [["値"]]);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
    }

    [Fact]
    public void WriteCsv_カンマと引用符と改行をエスケープする()
    {
        var path = Path1("escape.csv");

        ExportService.WriteCsv(path, ["A", "B"], [["a,b", "x\"y"], ["1\r\n2", null]]);

        var text = File.ReadAllText(path, Encoding.UTF8);

        Assert.Contains("\"a,b\"", text);
        Assert.Contains("\"x\"\"y\"", text);
        Assert.Contains("\"1\r\n2\"", text);
    }

    [Fact]
    public void WriteCsv_数値は引用符を付けない()
    {
        var path = Path1("number.csv");

        ExportService.WriteCsv(path, ["件数", "秒"], [new object?[] { 12, 3.5m }]);

        var lines = File.ReadAllLines(path, Encoding.UTF8);

        Assert.Equal("12,3.5", lines[1]);
    }

    [Fact]
    public void WriteCsv_日時は既定書式になる()
    {
        var path = Path1("date.csv");

        ExportService.WriteCsv(path, ["日時"], [[new DateTime(2026, 9, 21, 13, 45, 6)]]);

        Assert.Contains("\"2026/09/21 13:45:06\"", File.ReadAllText(path, Encoding.UTF8));
    }

    [Fact]
    public void ExportJobHistory_ヘッダーと行数が一致する()
    {
        var path = Path1("history.csv");
        var rows = new List<JobHistoryRow>
        {
            new()
            {
                JobId = 1, JobTypeName = "フォルダ一括", StatusName = "完了",
                TotalCount = 3, SuccessCount = 3, StartedAt = new DateTime(2026, 9, 21, 10, 0, 0),
                ElapsedMs = 2500, JobName = "テスト",
            },
            new() { JobId = 2, JobTypeName = "ファイル選択", StatusName = "失敗", FailedCount = 1 },
        };

        ExportService.ExportJobHistory(path, rows);
        var lines = File.ReadAllLines(path, Encoding.UTF8);

        Assert.Equal(3, lines.Length);                 // ヘッダー + 2 行
        Assert.StartsWith("\"ジョブID\"", lines[0]);
        Assert.Contains("\"フォルダ一括\"", lines[1]);
        Assert.Contains("2.5", lines[1]);              // 所要秒
    }

    [Fact]
    public void ExportJobItems_スキップ理由とエラーを出力する()
    {
        var path = Path1("items.csv");
        var rows = new List<JobItemRow>
        {
            new() { JobItemId = 10, FileName = "a.pdf", StatusName = "スキップ", SkipReason = "前回と同じ内容" },
            new() { JobItemId = 11, FileName = "b.tif", StatusName = "失敗", ErrorMessage = "壊れています" },
        };

        ExportService.ExportJobItems(path, rows);
        var text = File.ReadAllText(path, Encoding.UTF8);

        Assert.Contains("前回と同じ内容", text);
        Assert.Contains("壊れています", text);
    }

    [Fact]
    public void ExportSearchHits_抜粋の改行を空白に置き換える()
    {
        var path = Path1("hits.csv");
        var rows = new List<SearchHitRow>
        {
            new() { FileName = "a.pdf", PageNo = 2, TextPreview = "1行目\r\n2行目" },
        };

        ExportService.ExportSearchHits(path, rows);
        var lines = File.ReadAllLines(path, Encoding.UTF8);

        Assert.Equal(2, lines.Length);
        Assert.Contains("1行目  2行目", lines[1]);
    }

    [Fact]
    public void ExportDocuments_台帳を出力する()
    {
        var path = Path1("docs.csv");
        var rows = new List<DocumentRow>
        {
            new() { DocumentId = 1, FileName = "a.pdf", LatestStatus = ItemStatus.Success, PageCount = 3 },
        };

        ExportService.ExportDocuments(path, rows);
        var text = File.ReadAllText(path, Encoding.UTF8);

        Assert.Contains("\"成功\"", text);
        Assert.Contains("\"a.pdf\"", text);
    }

    [Theory]
    [InlineData("請求書 2026", "請求書 2026")]
    [InlineData("a/b:c*d?", "a_b_c_d_")]
    [InlineData("   ", "untitled")]
    [InlineData("", "untitled")]
    public void SanitizeFileName_使えない文字を置き換える(string input, string expected)
    {
        Assert.Equal(expected, ExportService.SanitizeFileName(input));
    }

    [Fact]
    public void WriteCsv_出力先フォルダが無ければ作る()
    {
        var path = Path.Combine(_folder, "sub", "deep", "x.csv");

        ExportService.WriteCsv(path, ["A"], [["1"]]);

        Assert.True(File.Exists(path));
    }
}
