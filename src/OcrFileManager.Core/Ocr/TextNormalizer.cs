using System.Text;
using System.Text.RegularExpressions;

namespace OcrFileManager.Core.Ocr;

/// <summary>
/// Windows 標準 OCR の出力を日本語文書として読みやすい形へ整える。
/// <para>
/// Windows OCR は日本語を 1 文字ずつ「単語」として返すため、素の出力は
/// 「合 計 金 額 1 , 234 , 567 円」のように文字間へ空白が入る。
/// ここで不要な空白を詰め、桁区切りを復元し、全角英数を半角へ揃える。
/// </para>
/// </summary>
public static partial class TextNormalizer
{
    /// <summary>1 行を整形する。</summary>
    public static string NormalizeLine(string? text, bool convertFullWidth = true)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var work = StripInvisible(text);
        if (convertFullWidth) work = ToHalfWidthAscii(work);
        work = CollapseSpaces(work);
        work = RemoveRedundantSpaces(work);
        work = RestoreDigitGroups(work);

        return work.Trim();
    }

    /// <summary>複数行のテキストを行ごとに整形する。</summary>
    public static string Normalize(string? text, bool convertFullWidth = true)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var normalized = lines.Select(x => NormalizeLine(x, convertFullWidth)).ToList();

        // 末尾の空行だけ落とす (途中の空行は段落の区切りとして残す)
        while (normalized.Count > 0 && normalized[^1].Length == 0) normalized.RemoveAt(normalized.Count - 1);

        return string.Join(Environment.NewLine, normalized);
    }

    /// <summary>ゼロ幅文字や制御文字を取り除き、全角空白を半角空白にする。</summary>
    public static string StripInvisible(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '　':      // 全角空白
                case ' ':      // NBSP
                case ' ':
                case ' ':
                    sb.Append(' ');
                    break;
                case '​':      // ゼロ幅
                case '‌':
                case '‍':
                case '﻿':
                    break;
                default:
                    if (!char.IsControl(c) || c == '\t') sb.Append(c == '\t' ? ' ' : c);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>全角の英数字と記号を半角へ寄せる。カタカナや漢字はそのまま。</summary>
    public static string ToHalfWidthAscii(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is >= '！' and <= '～')
            {
                sb.Append((char)(c - 0xFEE0));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>連続する空白を 1 つにまとめる。</summary>
    public static string CollapseSpaces(string text) => MultiSpaceRegex().Replace(text, " ");

    /// <summary>
    /// 日本語として不要な空白を落とす。
    /// 判定は「前後の文字種」で行い、英単語どうしの空白は残す。
    /// </summary>
    public static string RemoveRedundantSpaces(string text)
    {
        if (text.Length == 0) return text;

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c != ' ')
            {
                sb.Append(c);
                continue;
            }

            // 直前 (整形後) と直後の実文字を見る
            char prev = sb.Length > 0 ? sb[^1] : '\0';
            int next = i + 1;
            while (next < text.Length && text[next] == ' ') next++;
            char after = next < text.Length ? text[next] : '\0';

            if (prev == '\0' || after == '\0') continue;                 // 行頭・行末の空白は捨てる
            if (ShouldDropSpace(prev, after)) continue;

            sb.Append(' ');
        }

        return sb.ToString();
    }

    /// <summary>前後の文字から、その空白を落としてよいか判定する。</summary>
    public static bool ShouldDropSpace(char prev, char next)
    {
        // 和文どうし → 詰める
        if (IsNoSpaceScript(prev) && IsNoSpaceScript(next)) return true;

        // 数字と和文の境目 → 詰める (例: 1,234 円 → 1,234円)
        if (char.IsAsciiDigit(prev) && IsNoSpaceScript(next)) return true;
        if (IsNoSpaceScript(prev) && char.IsAsciiDigit(next)) return true;

        // 閉じ括弧・句読点の前 / 開き括弧の後 → 詰める
        if (IsClosingOrPunctuation(next)) return true;
        if (IsOpening(prev)) return true;

        return false;
    }

    /// <summary>空白を入れない文字種 (漢字・かな・全角記号・半角カナ)。</summary>
    public static bool IsNoSpaceScript(char c) =>
        c is >= '　' and <= '〿'     // CJK 記号・句読点
        || c is >= '぀' and <= 'ヿ'  // ひらがな・カタカナ
        || c is >= 'ㇰ' and <= 'ㇿ'  // カタカナ拡張
        || c is >= '㐀' and <= '䶿'  // 漢字拡張A
        || c is >= '一' and <= '鿿'  // 漢字
        || c is >= '豈' and <= '﫿'  // 互換漢字
        || c is >= '｡' and <= 'ﾟ'; // 半角カナ

    private static bool IsClosingOrPunctuation(char c) =>
        c is ',' or '.' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '%'
        or '、' or '。' or '，' or '．' or '」' or '』' or '）' or '】' or '〕' or '・' or '…';

    private static bool IsOpening(char c) =>
        c is '(' or '[' or '{' or '「' or '『' or '（' or '【' or '〔' or '¥' or '$';

    /// <summary>
    /// 「1 , 234 , 567」のように分解された桁区切りと、
    /// 「2026 - 09 - 12」のようにばらけた連結記号を元に戻す。
    /// </summary>
    public static string RestoreDigitGroups(string text)
    {
        // 前後を「消費しない」判定 (後読み / 先読み) にして、1,234,567 のような多段でも 1 回で処理する
        var work = DigitCommaRegex().Replace(text, ",");
        work = DigitPeriodRegex().Replace(work, ".");
        work = HyphenSlashRegex().Replace(work, "$1");
        return work;
    }

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"(?<=\d) ?, ?(?=\d{3}(?!\d))")]
    private static partial Regex DigitCommaRegex();

    [GeneratedRegex(@"(?<=\d) ?\. ?(?=\d)")]
    private static partial Regex DigitPeriodRegex();

    [GeneratedRegex(@"(?<=[0-9A-Za-z]) ?([-/]) ?(?=[0-9A-Za-z])")]
    private static partial Regex HyphenSlashRegex();
}
