using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Files;

namespace OcrFileManager.Tests;

/// <summary>フォルダ走査 (②フォルダ一括の対象決定)。</summary>
public class FileScannerTests : IDisposable
{
    private readonly string _root;

    public FileScannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ocrtest_scan_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 後始末の失敗はテスト結果に影響させない
        }
    }

    private string Write(string relativePath, int sizeBytes = 16)
    {
        var full = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, new byte[sizeBytes]);
        return full;
    }

    private static ScanOptions Options(bool recursive = true, string? extensions = null, int maxMb = 200) => new()
    {
        IncludeSubfolders = recursive,
        Extensions = extensions is null
            ? [".pdf", ".tif", ".png"]
            : extensions.Split(';', StringSplitOptions.RemoveEmptyEntries),
        ExcludeFolderNames = ["obj", "bin", "$RECYCLE.BIN"],
        MaxFileSizeMb = maxMb,
    };

    [Fact]
    public void Scan_対象拡張子だけを集める()
    {
        Write("a.pdf");
        Write("b.png");
        Write("c.docx");
        Write("d.txt");

        var result = new FileScanner().Scan(_root, Options());

        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Files, x => x.FileName == "a.pdf");
        Assert.Contains(result.Files, x => x.FileName == "b.png");
    }

    [Fact]
    public void Scan_サブフォルダを含める場合と含めない場合()
    {
        Write("top.pdf");
        Write(Path.Combine("sub", "nested.pdf"));
        Write(Path.Combine("sub", "deep", "deeper.pdf"));

        var recursive = new FileScanner().Scan(_root, Options(recursive: true));
        var flat = new FileScanner().Scan(_root, Options(recursive: false));

        Assert.Equal(3, recursive.Files.Count);
        Assert.Single(flat.Files);
        Assert.Equal("top.pdf", flat.Files[0].FileName);
    }

    [Fact]
    public void Scan_除外フォルダには降りない()
    {
        Write("keep.pdf");
        Write(Path.Combine("obj", "skip.pdf"));
        Write(Path.Combine("bin", "skip2.pdf"));

        var result = new FileScanner().Scan(_root, Options());

        Assert.Single(result.Files);
        Assert.Equal("keep.pdf", result.Files[0].FileName);
    }

    [Fact]
    public void Scan_サイズ0はスキップ理由付きで記録する()
    {
        Write("empty.pdf", sizeBytes: 0);
        Write("ok.pdf");

        var result = new FileScanner().Scan(_root, Options());

        Assert.Single(result.Files);
        Assert.Single(result.Skipped);
        Assert.Contains("0 バイト", result.Skipped[0].Reason);
    }

    [Fact]
    public void Scan_上限を超えるサイズはスキップする()
    {
        Write("big.pdf", sizeBytes: 3 * 1024 * 1024);
        Write("small.pdf", sizeBytes: 1024);

        var result = new FileScanner().Scan(_root, Options(maxMb: 2));

        Assert.Single(result.Files);
        Assert.Equal("small.pdf", result.Files[0].FileName);
        Assert.Contains("上限", result.Skipped[0].Reason);
    }

    [Fact]
    public void Scan_合計サイズとパス順の並びを返す()
    {
        Write("b.pdf", 100);
        Write("a.pdf", 200);

        var result = new FileScanner().Scan(_root, Options());

        Assert.Equal(300, result.TotalBytes);
        Assert.Equal("a.pdf", result.Files[0].FileName);
        Assert.Equal("b.pdf", result.Files[1].FileName);
    }

    [Fact]
    public void Scan_存在しないフォルダは例外()
    {
        var missing = Path.Combine(_root, "nothing");

        Assert.Throws<DirectoryNotFoundException>(() => new FileScanner().Scan(missing, Options()));
    }

    [Fact]
    public void Scan_中止トークンで打ち切れる()
    {
        Write("a.pdf");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new FileScanner().Scan(_root, Options(), cts.Token));
    }

    [Fact]
    public void ScanOptions_設定から作ると拡張子が正規化される()
    {
        var settings = new OcrSettings { TargetExtensions = "pdf; .TIF ;png" };

        var options = ScanOptions.FromSettings(settings, includeSubfolders: false);

        Assert.Equal([".pdf", ".tif", ".png"], options.Extensions);
        Assert.False(options.IncludeSubfolders);
    }

    [Fact]
    public void ScanOptions_フィルタ上書きが優先される()
    {
        var settings = new OcrSettings { TargetExtensions = ".pdf;.png" };

        var options = ScanOptions.FromSettings(settings, true, "TIF;.jpg");

        Assert.Equal([".tif", ".jpg"], options.Extensions);
    }
}
