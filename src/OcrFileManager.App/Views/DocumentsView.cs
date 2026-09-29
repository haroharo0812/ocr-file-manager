using System.ComponentModel;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App.Views;

/// <summary>
/// OCR 済みファイルの管理台帳タブ。
/// 「どのファイルが、いつ、どの状態で OCR されたか」を一覧で押さえる。
/// </summary>
public sealed class DocumentsView : UserControl
{
    private readonly AppServices _services;

    private readonly BindingList<DocumentRow> _rows = [];
    private readonly DataGridView _grid = UiHelpers.CreateGrid();
    private readonly TextBox _text = new();
    private readonly TextBox _keyword = new();
    private readonly ComboBox _status = new();
    private readonly NumericUpDown _top = new();
    private readonly Button _search = UiHelpers.MakeButton("表示", 90);
    private readonly Button _export = UiHelpers.MakeButton("一覧をCSV出力", 140);
    private readonly Button _openFile = UiHelpers.MakeButton("ファイルを開く", 130);
    private readonly Button _openFolder = UiHelpers.MakeButton("場所を開く", 120);
    private readonly Button _rerun = UiHelpers.MakeButton("選択を再OCR", 130);
    private readonly Label _summary = new();

    public DocumentsView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);

        BuildLayout();
        WireEvents();
    }

    private void BuildLayout()
    {
        _keyword.Width = 300;
        _keyword.Margin = new Padding(3, 6, 3, 3);
        _keyword.PlaceholderText = "ファイル名 / フォルダ名の一部";

        _status.DropDownStyle = ComboBoxStyle.DropDownList;
        _status.Width = 120;
        _status.Margin = new Padding(3, 6, 3, 3);
        _status.Items.AddRange(["すべての状態", "成功", "失敗", "スキップ", "未処理"]);
        _status.SelectedIndex = 0;

        _top.Minimum = 10;
        _top.Maximum = 100000;
        _top.Value = 500;
        _top.Increment = 100;
        _top.Width = 80;
        _top.Margin = new Padding(3, 6, 3, 3);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, AutoScroll = true };
        toolbar.Controls.AddRange(
        [
            new Label { Text = "絞り込み", AutoSize = true, Margin = new Padding(3, 9, 3, 3) },
            _keyword, _status,
            new Label { Text = "最大", AutoSize = true, Margin = new Padding(10, 9, 3, 3) },
            _top,
            _search, _export, _openFile, _openFolder, _rerun,
        ]);

        _grid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(DocumentRow.DocumentId), "文書ID", 70, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(DocumentRow.FileName), "ファイル名", 240),
            UiHelpers.Column(nameof(DocumentRow.LatestStatusName), "最新状態", 80),
            UiHelpers.Column(nameof(DocumentRow.PageCount), "ページ", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(DocumentRow.TotalCharCount), "文字数", 80, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(DocumentRow.OcrCount), "OCR回数", 70, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(DocumentRow.LatestOcrAt), "最終OCR日時", 140, DataGridViewContentAlignment.MiddleLeft, "yyyy/MM/dd HH:mm:ss"),
            UiHelpers.Column(nameof(DocumentRow.FileSize), "サイズ", 90, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(DocumentRow.FileExtension), "種類", 60),
            UiHelpers.Column(nameof(DocumentRow.FolderPath), "フォルダ", 380),
        ]);

        _grid.DataSource = _rows;
        UiHelpers.PaintStatus(_grid, nameof(DocumentRow.LatestStatusName));

        _text.Multiline = true;
        _text.ReadOnly = true;
        _text.ScrollBars = ScrollBars.Both;
        _text.WordWrap = false;
        _text.Dock = DockStyle.Fill;
        _text.Font = new Font("Yu Gothic UI", 9.5F);
        _text.BackColor = SystemColors.Window;

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
        split.Panel1.Controls.Add(_grid);
        split.Panel2.Controls.Add(_text);

        _summary.Dock = DockStyle.Bottom;
        _summary.Height = 26;
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.Text = "「表示」で OCR 済みファイルの一覧を読み込みます。";

        Controls.Add(split);
        Controls.Add(_summary);
        Controls.Add(toolbar);

        HandleCreated += (_, _) => BeginInvoke(() =>
        {
            try { split.SplitterDistance = 320; } catch (InvalidOperationException) { }
        });
    }

    private void WireEvents()
    {
        _search.Click += async (_, _) => await ReloadAsync();
        _keyword.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await ReloadAsync(); }
        };

        _grid.SelectionChanged += async (_, _) => await LoadTextAsync();
        _export.Click += (_, _) => Export();
        _openFile.Click += (_, _) => { if (Selected() is { } row) UiHelpers.OpenWithShell(row.FilePath); };
        _openFolder.Click += (_, _) => { if (Selected() is { } row) UiHelpers.RevealInExplorer(row.FilePath); };
        _rerun.Click += async (_, _) => await RerunAsync();
    }

    private DocumentRow? Selected() => _grid.CurrentRow?.DataBoundItem as DocumentRow;

    public async Task ReloadAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;

            var status = _status.SelectedIndex switch
            {
                1 => ItemStatus.Success,
                2 => ItemStatus.Failed,
                3 => ItemStatus.Skipped,
                4 => ItemStatus.Pending,
                _ => (ItemStatus?)null,
            };

            var rows = await _services.Documents.SearchAsync(
                string.IsNullOrWhiteSpace(_keyword.Text) ? null : _keyword.Text.Trim(),
                status,
                (int)_top.Value);

            _rows.Clear();
            foreach (var row in rows) _rows.Add(row);
            _text.Clear();

            _summary.Text = rows.Count == 0
                ? "該当するファイルがありません。"
                : $"{rows.Count} 件 / 合計 {rows.Sum(x => x.PageCount)} ページ / {rows.Sum(x => (long)x.TotalCharCount):N0} 文字 / " +
                  $"成功 {rows.Count(x => x.LatestStatus == ItemStatus.Success)} / 失敗 {rows.Count(x => x.LatestStatus == ItemStatus.Failed)}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "一覧の取得に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task LoadTextAsync()
    {
        if (Selected() is not { } row)
        {
            _text.Clear();
            return;
        }

        try
        {
            // 直近の実行がスキップでも、その前に成功したときの本文を出す
            var text = await _services.Results.GetLatestDocumentTextAsync(row.DocumentId);
            _text.Text = text.Length > 0 ? text : "(テキストがありません)";
            _text.SelectionStart = 0;
            _text.ScrollToCaret();
        }
        catch (Exception ex)
        {
            _text.Text = "取得に失敗しました: " + OcrJobService.Flatten(ex);
        }
    }

    private void Export()
    {
        if (_rows.Count == 0) return;

        using var dialog = new SaveFileDialog
        {
            Title = "ファイル一覧を CSV 出力",
            Filter = "CSV ファイル|*.csv",
            FileName = $"ocr_documents_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ExportService.ExportDocuments(dialog.FileName, _rows);
            _summary.Text = $"CSV を出力しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "CSV の出力に失敗しました。", ex);
        }
    }

    private async Task RerunAsync()
    {
        var paths = _grid.SelectedRows.Cast<DataGridViewRow>()
            .Select(x => x.DataBoundItem as DocumentRow)
            .Where(x => x is not null)
            .Select(x => x!.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (paths.Count == 0)
        {
            UiHelpers.Info(this, "再 OCR するファイルを選択してください。");
            return;
        }

        if (!UiHelpers.Confirm(this, $"{paths.Count} 件を再 OCR します。よろしいですか？")) return;

        try
        {
            Cursor = Cursors.WaitCursor;
            _rerun.Enabled = false;

            var request = new OcrRunRequest { JobType = JobType.Rerun, ForceReprocess = true };
            request.Files.AddRange(paths);

            var progress = new Progress<JobProgress>(p => _summary.Text = $"{p.Completed}/{p.Total} {p.Message}");
            var result = await _services.JobService.RunAsync(request, progress);

            await ReloadAsync();
            _summary.Text = $"再実行 (ジョブ {result.JobId}): {result.Summary}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "再実行に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
            _rerun.Enabled = true;
        }
    }
}
