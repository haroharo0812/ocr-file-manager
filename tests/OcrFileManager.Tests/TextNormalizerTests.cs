using OcrFileManager.Core.Ocr;

namespace OcrFileManager.Tests;

/// <summary>
/// Windows OCR の出力整形。実機の出力を元にしたケースを中心に確認する。
/// </summary>
public class TextNormalizerTests
{
    [Theory]
    // 日本語の文字間に入る空白を詰める (Windows OCR は 1 文字ずつ単語として返す)
    [InlineData("株 式 会 社 サ ン プ ル 商 事 御 中", "株式会社サンプル商事御中")]
    [InlineData("請 求 書", "請求書")]
    // 漢字と英字の境目、および「No.」と数字の間は読みやすさのため空白を残す
    [InlineData("請求書 No. 2026", "請求書 No. 2026")]
    // 桁区切りの復元 (多段でも 1 回で処理できること)
    [InlineData("合 計 金 額 1 , 234 , 567 円", "合計金額1,234,567円")]
    [InlineData("1 , 232 , 000 円", "1,232,000円")]
    [InlineData("12 , 345", "12,345")]
    // 小数点
    [InlineData("3 . 14", "3.14")]
    // ハイフン・スラッシュの連結
    [InlineData("INV - 2026 - 0912", "INV-2026-0912")]
    [InlineData("2026 / 09 / 21", "2026/09/21")]
    // 句読点の前の空白は落とす
    [InlineData("Hello , world", "Hello, world")]
    [InlineData("合計 : 1000 円", "合計: 1000円")]
    // 英単語どうしの空白は残す
    [InlineData("Invoice Total Amount", "Invoice Total Amount")]
    // 全角英数は半角へ
    [InlineData("Ｎｏ．１２３", "No.123")]
    // 全角空白は詰める
    [InlineData("東京都　千代田区", "東京都千代田区")]
    public void NormalizeLine_整形結果(string input, string expected)
    {
        Assert.Equal(expected, TextNormalizer.NormalizeLine(input));
    }

    [Fact]
    public void NormalizeLine_空文字とnullは空文字を返す()
    {
        Assert.Equal("", TextNormalizer.NormalizeLine(null));
        Assert.Equal("", TextNormalizer.NormalizeLine(""));
        Assert.Equal("", TextNormalizer.NormalizeLine("   "));
    }

    [Fact]
    public void NormalizeLine_全角変換を切ると全角のまま残る()
    {
        Assert.Equal("Ｎｏ．１２３", TextNormalizer.NormalizeLine("Ｎｏ．１２３", convertFullWidth: false));
    }

    [Fact]
    public void StripInvisible_ゼロ幅文字を除去する()
    {
        Assert.Equal("AB", TextNormalizer.StripInvisible("A​B"));
        Assert.Equal("A B", TextNormalizer.StripInvisible("A B"));
        Assert.Equal("A B", TextNormalizer.StripInvisible("A\tB"));
    }

    [Fact]
    public void Normalize_複数行を行単位で整形し末尾の空行を落とす()
    {
        var input = "請 求 書\r\n合 計 1 , 000 円\r\n\r\n\r\n";
        var expected = string.Join(Environment.NewLine, "請求書", "合計1,000円");

        Assert.Equal(expected, TextNormalizer.Normalize(input));
    }

    [Fact]
    public void Normalize_途中の空行は段落の区切りとして残す()
    {
        var input = "あ い\n\nう え";
        var expected = string.Join(Environment.NewLine, "あい", "", "うえ");

        Assert.Equal(expected, TextNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData('あ', true)]
    [InlineData('漢', true)]
    [InlineData('ア', true)]
    [InlineData('。', true)]
    [InlineData('ｱ', true)]
    [InlineData('A', false)]
    [InlineData('1', false)]
    [InlineData(' ', false)]
    public void IsNoSpaceScript_文字種の判定(char c, bool expected)
    {
        Assert.Equal(expected, TextNormalizer.IsNoSpaceScript(c));
    }

    [Theory]
    [InlineData('あ', 'い', true)]     // 和文どうし
    [InlineData('1', '円', true)]      // 数字 → 和文
    [InlineData('額', '1', true)]      // 和文 → 数字
    [InlineData('a', ',', true)]       // 句読点の前
    [InlineData('(', 'a', true)]       // 開き括弧の後
    [InlineData('a', 'b', false)]      // 英字どうしは残す
    [InlineData('1', '2', false)]      // 数字どうしは残す (桁区切り処理で扱う)
    public void ShouldDropSpace_前後の文字による判定(char prev, char next, bool expected)
    {
        Assert.Equal(expected, TextNormalizer.ShouldDropSpace(prev, next));
    }

    [Fact]
    public void CollapseSpaces_連続空白を1つにまとめる()
    {
        Assert.Equal("a b", TextNormalizer.CollapseSpaces("a     b"));
    }
}
