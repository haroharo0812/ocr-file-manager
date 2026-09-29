using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Imaging;

namespace OcrFileManager.Core.Files;

/// <summary>走査で見つかった 1 ファイル。</summary>
public sealed record ScannedFile(string FullPath, string FileName, long Length, DateTime LastWriteTime)
{
    public string Extension => Path.GetExtension(FullPath).ToLowerInvariant();
}

/// <summary>走査したが対象外にした 1 ファイル。</summary>
public sealed record SkippedFile(string FullPath, string Reason);

/// <summary>走査結果。</summary>
public sealed class ScanResult
{
    public List<ScannedFile> Files { get; } = [];

    public List<SkippedFile> Skipped { get; } = [];

    /// <summary>読み取り権限が無い等で開けなかったフォルダ。</summary>
    public List<string> InaccessibleFolders { get; } = [];

    public long TotalBytes => Files.Sum(x => x.Length);
}

/// <summary>走査条件。</summary>
public sealed class ScanOptions
{
    public bool IncludeSubfolders { get; set; } = true;

    /// <summary>対象拡張子 (先頭のドット込み・小文字)。空なら OCR 可能な全形式。</summary>
    public IReadOnlyList<string> Extensions { get; set; } = [];

    /// <summary>名前が一致するフォルダは降りない。</summary>
    public IReadOnlyList<string> ExcludeFolderNames { get; set; } = [];

    /// <summary>この容量 (MB) を超えるファイルは対象外にする。0 で無制限。</summary>
    public int MaxFileSizeMb { get; set; } = 200;

    public static ScanOptions FromSettings(OcrSettings settings, bool includeSubfolders, string? filterOverride = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var extensions = string.IsNullOrWhiteSpace(filterOverride)
            ? settings.TargetExtensionList
            : filterOverride
                .Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.StartsWith('.') ? x.ToLowerInvariant() : "." + x.ToLowerInvariant())
                .Distinct()
                .ToList();

        return new ScanOptions
        {
            IncludeSubfolders = includeSubfolders,
            Extensions = extensions,
            ExcludeFolderNames = settings.ExcludeFolderList,
            MaxFileSizeMb = settings.MaxFileSizeMb,
        };
    }
}

/// <summary>
/// フォルダ配下を走査して OCR 対象ファイルを集める。
/// 権限の無いフォルダで全体が止まらないよう、1 フォルダずつ自分で降りる。
/// </summary>
public sealed class FileScanner
{
    public ScanResult Scan(string rootFolder, ScanOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootFolder);
        ArgumentNullException.ThrowIfNull(options);

        var result = new ScanResult();
        if (!Directory.Exists(rootFolder))
        {
            throw new DirectoryNotFoundException($"フォルダが見つかりません: {rootFolder}");
        }

        long maxBytes = options.MaxFileSizeMb > 0 ? (long)options.MaxFileSizeMb * 1024 * 1024 : long.MaxValue;
        var excluded = new HashSet<string>(options.ExcludeFolderNames, StringComparer.OrdinalIgnoreCase);
        var extensions = new HashSet<string>(options.Extensions, StringComparer.OrdinalIgnoreCase);

        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(rootFolder));

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = stack.Pop();

            FileInfo[] files;
            try
            {
                files = new DirectoryInfo(folder).GetFiles();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PathTooLongException)
            {
                result.InaccessibleFolders.Add(folder);
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var ext = file.Extension.ToLowerInvariant();

                if (extensions.Count > 0 ? !extensions.Contains(ext) : !PageImageSourceFactory.IsSupported(file.FullName))
                {
                    continue;   // 対象外の拡張子は履歴に残さない (ノイズになるため)
                }

                if ((file.Attributes & FileAttributes.Hidden) != 0 && file.Name.StartsWith("~$", StringComparison.Ordinal))
                {
                    result.Skipped.Add(new SkippedFile(file.FullName, "一時ファイル"));
                    continue;
                }

                if (file.Length == 0)
                {
                    result.Skipped.Add(new SkippedFile(file.FullName, "サイズが 0 バイト"));
                    continue;
                }

                if (file.Length > maxBytes)
                {
                    result.Skipped.Add(new SkippedFile(file.FullName, $"上限 {options.MaxFileSizeMb} MB を超過 ({file.Length / 1024 / 1024} MB)"));
                    continue;
                }

                result.Files.Add(new ScannedFile(file.FullName, file.Name, file.Length, file.LastWriteTime));
            }

            if (!options.IncludeSubfolders) continue;

            try
            {
                foreach (var dir in Directory.GetDirectories(folder))
                {
                    var name = Path.GetFileName(dir);
                    if (excluded.Contains(name)) continue;

                    var attributes = File.GetAttributes(dir);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;   // 再解析ポイントは循環の恐れがあるため辿らない

                    stack.Push(dir);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                result.InaccessibleFolders.Add(folder);
            }
        }

        result.Files.Sort(static (a, b) => string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase));
        return result;
    }
}
