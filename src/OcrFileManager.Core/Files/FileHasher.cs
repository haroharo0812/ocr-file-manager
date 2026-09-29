using System.Security.Cryptography;

namespace OcrFileManager.Core.Files;

/// <summary>
/// ファイル内容の SHA-256 を求める。
/// 前回と同じ内容なら OCR を省く判定に使う (パスと更新日時だけでは判断できないため)。
/// </summary>
public static class FileHasher
{
    public static async Task<string> ComputeAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        await using var stream = new FileStream(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = 1024 * 128,
            });

        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    /// <summary>文字列の SHA-256 (パスキーの算出などに使う)。</summary>
    public static string ComputeText(string text) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.Unicode.GetBytes(text)));
}
