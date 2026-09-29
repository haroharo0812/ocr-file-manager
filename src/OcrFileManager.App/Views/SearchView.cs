using System.ComponentModel;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App.Views;

/// <summary>
/// 蓄積した OCR 本文をキーワードで探すタブ。
/// 空白区切りで AND 検索し、該当ページの本文を色付きで表示する。
/// </summary>
public sealed class SearchView : UserControl
{
    private readonly AppServices _services;

    private readonly BindingList<SearchHitRow> _hits = [];
    private readonly DataGridView _grid = UiHelpers.CreateGrid();
    private readonly RichTextBox _text = new();
    private readonly TextBox _keyword = new();
    private readonly NumericUpDown _top = new();
    private readonly Button _search = UiHelpers.MakeButton("検索", 90);
    private readonly Button _export = UiHelpers.MakeButton("結果をCSV出力", 140);
    private readonly Button _openFile = UiHelpers.MakeButton("ファイルを開く", 130);
    private readonly Button _openFolder = UiHelpers.MakeButton("場所を開く", 120);
    private readonly Label _summary = new();

    public SearchView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);

        BuildLayout();
        WireEvents();
    }

    private void BuildLayout()
    {
        _keyword.Width = 320;
        _keyword.Margin = new Padding(3, 6, 3, 3);
        _keyword.PlaceholderText = "例: 請求書 合計   (空白区切りで AND 検索)";

        _top.Minimum = 10;
        _top.Maximum = 5000;
        _top.Value = 200;
        _top.Increment = 50;
        _top.Width = 80;
        _top.Margin = new Padding(3, 6, 3, 3);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false };
        toolbar.Controls.AddRange(
        [
            new Label { Text = "キーワード", AutoSize = true, Margin = new Padding(3, 9, 3, 3) },
            _keyword,
            new Label { Text = "最大", AutoSize = true, Margin = new Padding(10, 9, 3, 3) },
            _top,
            _search, _export, _openFile, _openFolder,
        ]);

        _grid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(SearchHitRow.FileName), "ファイル名", 240),
            UiHelpers.Column(nameof(SearchHitRow.PageNo), "ページ", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(SearchHitRow.CharCount), "文字数", 80, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(SearchHitRow.CreatedAt), "OCR日時", 140, DataGridViewContentAlignment.MiddleLeft, "yyyy/MM/dd HH:mm"),
            UiHelpers.Column(nameof(SearchHitRow.TextPreview), "抜粋", 420),
            UiHelpers.Column(nameof(SearchHitRow.FilePath), "パス", 420),
        ]);

        _grid.DataSource = _hits;

        _text.Dock = DockStyle.Fill;
        _text.ReadOnly = true;
        _text.Font = new Font("Yu Gothic UI", 10F);
        _text.WordWrap = false;
        _text.ScrollBars = RichTextBoxScrollBars.Both;
        _text.BackColor = SystemColors.Window;

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
        split.Panel1.Controls.Add(_grid);
        split.Panel2.Controls.Add(_text);

        _summary.Dock = DockStyle.Bottom;
        _summary.Height = 26;
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.Text = "キーワードを入力して検索してください。";

        Controls.Add(split);
        Controls.Add(_summary);
        Controls.Add(toolbar);

        HandleCreated += (_, _) => BeginInvoke(() =>
        {
            try { split.SplitterDistance = 260; } catch (InvalidOperationException) { }
        });
    }

    private void WireEvents()
    {
        _search.Click += async (_, _) => await SearchAsync();
        _keyword.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SearchAsync(); }
        };

        _grid.SelectionChanged += async (_, _) => await LoadTextAsync();
        _export.Click += (_, _) => Export();
        _openFile.Click += (_, _) => { if (Selected() is { } hit) UiHelpers.OpenWithShell(hit.FilePath); };
        _openFolder.Click += (_, _) => { if (Selected() is { } hit) UiHelpers.RevealInExplorer(hit.FilePath); };
    }

    private SearchHitRow? Selected() => _grid.CurrentRow?.DataBoundItem as SearchHitRow;

    private async Task SearchAsync()
    {
        var keyword = _keyword.Text.Trim();
        if (keyword.Length == 0)
        {
            UiHelpers.Info(this, "キーワードを入力してください。");
            return;
        }

        try
        {
            Cursor = Cursors.WaitCursor;
            _summary.Text = "検索中...";

            var hits = await _services.Results.SearchAsync(keyword, (int)_top.Value);

            _hits.Clear();
            foreach (var hit in hits) _hits.Add(hit);
            _text.Clear();

            _summary.Text = hits.Count == 0
                ? $"「{keyword}」に一致するページはありませんでした。"
                : $"「{keyword}」に一致: {hits.Count} ページ / {hits.Select(x => x.DocumentId).Distinct().Count()} ファイル";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "検索に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task LoadTextAsync()
    {
        if (Selected() is not { } hit)
        {
            _text.Clear();
            return;
        }

        try
        {
            var text = await _services.Results.GetPageTextAsync(hit.PageResultId);
            _text.Text = text;
            Highlight(_keyword.Text);
        }
        catch (Exception ex)
        {
            _text.Text = "取得に失敗しました: " + OcrJobService.Flatten(ex);
        }
    }

    /// <summary>該当語を黄色でマークする。</summary>
    private void Highlight(string keyword)
    {
        var words = keyword.Replace('　', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(5)
            .ToList();

        if (words.Count == 0 || _text.TextLength == 0) return;

        int caret = _text.SelectionStart;

        foreach (var word in words)
        {
            int index = 0;
            while (index >= 0 && index < _text.TextLength)
            {
                index = _text.Text.IndexOf(word, index, StringComparison.OrdinalIgnoreCase);
                if (index < 0) break;

                _text.Select(index, word.Length);
                _text.SelectionBackColor = Color.FromArgb(255, 241, 118);
                index += word.Length;
            }
        }

        _text.Select(caret, 0);
        _text.SelectionStart = 0;
        _text.ScrollToCaret();
    }

    private void Export()
    {
        if (_hits.Count == 0) return;

        using var dialog = new SaveFileDialog
        {
            Title = "検索結果を CSV 出力",
            Filter = "CSV ファイル|*.csv",
            FileName = $"ocr_search_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ExportService.ExportSearchHits(dialog.FileName, _hits);
            _summary.Text = $"CSV を出力しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "CSV の出力に失敗しました。", ex);
        }
    }
}
