using System.ComponentModel;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App.Views;

/// <summary>
/// ③履歴と結果を見るタブ。
/// 上段でジョブを選び、中段でファイル明細、下段で OCR 本文を確認する。
/// </summary>
public sealed class HistoryView : UserControl
{
    private readonly AppServices _services;

    private readonly BindingList<JobHistoryRow> _jobs = [];
    private readonly BindingList<JobItemRow> _items = [];
    private readonly DataGridView _jobGrid = UiHelpers.CreateGrid(multiSelect: false);
    private readonly DataGridView _itemGrid = UiHelpers.CreateGrid();
    private readonly TextBox _text = new();
    private readonly TextBox _log = new();
    private readonly TabControl _detailTabs = new();

    private readonly DateTimePicker _from = new();
    private readonly DateTimePicker _to = new();
    private readonly CheckBox _usePeriod = new();
    private readonly ComboBox _type = new();
    private readonly ComboBox _status = new();
    private readonly TextBox _keyword = new();
    private readonly NumericUpDown _top = new();
    private readonly Button _search = UiHelpers.MakeButton("検索", 90);
    private readonly Button _exportJobs = UiHelpers.MakeButton("履歴をCSV出力", 140);
    private readonly Button _exportItems = UiHelpers.MakeButton("明細をCSV出力", 140);
    private readonly Button _exportTexts = UiHelpers.MakeButton("テキスト一括出力", 150);
    private readonly Button _saveText = UiHelpers.MakeButton("テキストを保存", 130);
    private readonly Button _openFile = UiHelpers.MakeButton("ファイルを開く", 130);
    private readonly Button _openFolder = UiHelpers.MakeButton("場所を開く", 120);
    private readonly Button _rerun = UiHelpers.MakeButton("選択を再OCR", 130);
    private readonly Label _summary = new();

    private CancellationTokenSource? _cts;

    public HistoryView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);

        BuildLayout();
        WireEvents();
    }

    private void BuildLayout()
    {
        // ---- 検索条件 ----
        _usePeriod.Text = "期間";
        _usePeriod.AutoSize = true;
        _usePeriod.Margin = new Padding(3, 9, 3, 3);

        foreach (var picker in new[] { _from, _to })
        {
            picker.Format = DateTimePickerFormat.Short;
            picker.Width = 110;
            picker.Enabled = false;
            picker.Margin = new Padding(3, 6, 3, 3);
        }

        _from.Value = DateTime.Today.AddDays(-30);
        _to.Value = DateTime.Today;

        _type.DropDownStyle = ComboBoxStyle.DropDownList;
        _type.Width = 130;
        _type.Margin = new Padding(3, 6, 3, 3);
        _type.Items.AddRange(["すべての種別", "ファイル選択", "フォルダ一括", "再実行"]);
        _type.SelectedIndex = 0;

        _status.DropDownStyle = ComboBoxStyle.DropDownList;
        _status.Width = 110;
        _status.Margin = new Padding(3, 6, 3, 3);
        _status.Items.AddRange(["すべての状態", "実行中", "完了", "失敗", "中止"]);
        _status.SelectedIndex = 0;

        _keyword.Width = 200;
        _keyword.Margin = new Padding(3, 6, 3, 3);
        _keyword.PlaceholderText = "名称 / 対象パス";

        _top.Minimum = 10;
        _top.Maximum = 100000;
        _top.Value = 500;
        _top.Increment = 50;
        _top.Width = 80;
        _top.Margin = new Padding(3, 6, 3, 3);

        var filter = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, WrapContents = false, AutoScroll = true };
        filter.Controls.AddRange(
        [
            _usePeriod, _from, new Label { Text = "〜", AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _to,
            _type, _status, _keyword,
            new Label { Text = "最大", AutoSize = true, Margin = new Padding(10, 9, 3, 3) }, _top,
            _search, _exportJobs,
        ]);

        // ---- ジョブ一覧 ----
        _jobGrid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(JobHistoryRow.JobId), "ID", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.StartedAt), "開始日時", 140, DataGridViewContentAlignment.MiddleLeft, "yyyy/MM/dd HH:mm:ss"),
            UiHelpers.Column(nameof(JobHistoryRow.JobTypeName), "種別", 100),
            UiHelpers.Column(nameof(JobHistoryRow.StatusName), "状態", 70),
            UiHelpers.Column(nameof(JobHistoryRow.TotalCount), "対象", 55, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.SuccessCount), "成功", 55, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.FailedCount), "失敗", 55, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.SkippedCount), "スキップ", 65, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.TotalPageCount), "ページ", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobHistoryRow.TotalCharCount), "文字数", 80, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(JobHistoryRow.ElapsedSec), "所要秒", 70, DataGridViewContentAlignment.MiddleRight, "N1"),
            UiHelpers.Column(nameof(JobHistoryRow.LanguageTag), "言語", 60),
            UiHelpers.Column(nameof(JobHistoryRow.ExecutedBy), "実行者", 150),
            UiHelpers.Column(nameof(JobHistoryRow.JobName), "名称", 320),
        ]);

        _jobGrid.DataSource = _jobs;
        UiHelpers.PaintStatus(_jobGrid, nameof(JobHistoryRow.StatusName));

        // ---- 明細一覧 ----
        _itemGrid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(JobItemRow.JobItemId), "明細ID", 70, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobItemRow.FileName), "ファイル名", 240),
            UiHelpers.Column(nameof(JobItemRow.StatusName), "状態", 70),
            UiHelpers.Column(nameof(JobItemRow.PageCount), "ページ", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(JobItemRow.CharCount), "文字数", 80, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(JobItemRow.ElapsedSec), "所要秒", 70, DataGridViewContentAlignment.MiddleRight, "N1"),
            UiHelpers.Column(nameof(JobItemRow.SkipReason), "スキップ理由", 200),
            UiHelpers.Column(nameof(JobItemRow.ErrorMessage), "エラー", 300),
            UiHelpers.Column(nameof(JobItemRow.SourcePath), "パス", 420),
        ]);

        _itemGrid.DataSource = _items;
        UiHelpers.PaintStatus(_itemGrid, nameof(JobItemRow.StatusName));

        // ---- 本文 / ログ ----
        foreach (var box in new[] { _text, _log })
        {
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Both;
            box.WordWrap = false;
            box.Dock = DockStyle.Fill;
            box.BackColor = SystemColors.Window;
        }

        _text.Font = new Font("Yu Gothic UI", 9.5F);
        _log.Font = new Font("Consolas", 9F);

        var textPage = new TabPage("OCR 結果テキスト");
        textPage.Controls.Add(_text);
        var logPage = new TabPage("ジョブログ");
        logPage.Controls.Add(_log);

        _detailTabs.Dock = DockStyle.Fill;
        _detailTabs.TabPages.Add(textPage);
        _detailTabs.TabPages.Add(logPage);

        var itemToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, AutoScroll = true };
        itemToolbar.Controls.AddRange([_saveText, _openFile, _openFolder, _rerun, _exportItems, _exportTexts]);

        var itemPanel = new Panel { Dock = DockStyle.Fill };
        var itemSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
        };
        itemSplit.Panel1.Controls.Add(_itemGrid);
        itemSplit.Panel2.Controls.Add(_detailTabs);
        itemPanel.Controls.Add(itemSplit);
        itemPanel.Controls.Add(itemToolbar);

        var mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };
        mainSplit.Panel1.Controls.Add(_jobGrid);
        mainSplit.Panel2.Controls.Add(itemPanel);

        _summary.Dock = DockStyle.Bottom;
        _summary.Height = 26;
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.Text = "「検索」で履歴を表示します。";

        Controls.Add(mainSplit);
        Controls.Add(_summary);
        Controls.Add(filter);

        // 初期のスプリッタ位置は表示後に決める (小さいままだと例外になるため)
        HandleCreated += (_, _) => BeginInvoke(() =>
        {
            TrySetSplitter(mainSplit, 240);
            TrySetSplitter(itemSplit, Math.Max(300, itemSplit.Width / 2));
        });
    }

    private static void TrySetSplitter(SplitContainer container, int distance)
    {
        try
        {
            container.SplitterDistance = distance;
        }
        catch (InvalidOperationException)
        {
            // レイアウト確定前で設定できない場合は既定位置のままにする
        }
    }

    private void WireEvents()
    {
        _usePeriod.CheckedChanged += (_, _) => _from.Enabled = _to.Enabled = _usePeriod.Checked;
        _search.Click += async (_, _) => await LoadJobsAsync();
        _keyword.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadJobsAsync(); }
        };

        _jobGrid.SelectionChanged += async (_, _) => await LoadItemsAsync();
        _itemGrid.SelectionChanged += async (_, _) => await LoadTextAsync();

        _exportJobs.Click += (_, _) => ExportJobs();
        _exportItems.Click += (_, _) => ExportItems();
        _exportTexts.Click += async (_, _) => await ExportTextsAsync();
        _saveText.Click += async (_, _) => await SaveTextAsync();
        _openFile.Click += (_, _) => { if (SelectedItem() is { } item) UiHelpers.OpenWithShell(item.SourcePath); };
        _openFolder.Click += (_, _) => { if (SelectedItem() is { } item) UiHelpers.RevealInExplorer(item.SourcePath); };
        _rerun.Click += async (_, _) => await RerunAsync();
    }

    private JobHistoryRow? SelectedJob() => _jobGrid.CurrentRow?.DataBoundItem as JobHistoryRow;

    private JobItemRow? SelectedItem() => _itemGrid.CurrentRow?.DataBoundItem as JobItemRow;

    /// <summary>タブが表示されたとき、および他タブでの実行後に呼ばれる。</summary>
    public async Task ReloadAsync() => await LoadJobsAsync();

    public async Task LoadJobsAsync(long? selectJobId = null)
    {
        try
        {
            Cursor = Cursors.WaitCursor;

            var filter = new JobHistoryFilter
            {
                Top = (int)_top.Value,
                Keyword = string.IsNullOrWhiteSpace(_keyword.Text) ? null : _keyword.Text.Trim(),
                From = _usePeriod.Checked ? _from.Value.Date : null,
                To = _usePeriod.Checked ? _to.Value.Date.AddDays(1) : null,
                JobType = _type.SelectedIndex switch { 1 => JobType.ManualFiles, 2 => JobType.FolderBatch, 3 => JobType.Rerun, _ => null },
                Status = _status.SelectedIndex switch { 1 => JobStatus.Running, 2 => JobStatus.Completed, 3 => JobStatus.Failed, 4 => JobStatus.Canceled, _ => null },
            };

            var rows = await _services.Jobs.GetHistoryAsync(filter);

            _jobs.Clear();
            foreach (var row in rows) _jobs.Add(row);

            _summary.Text = rows.Count == 0
                ? "該当する履歴がありません。"
                : $"{rows.Count} 件のジョブ / 成功 {rows.Sum(x => x.SuccessCount)} / 失敗 {rows.Sum(x => x.FailedCount)} / " +
                  $"スキップ {rows.Sum(x => x.SkippedCount)} / 合計 {rows.Sum(x => x.TotalPageCount)} ページ";

            if (selectJobId is long id)
            {
                var index = rows.FindIndex(x => x.JobId == id);
                if (index >= 0) _jobGrid.CurrentCell = _jobGrid.Rows[index].Cells[1];
            }
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "履歴の取得に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task LoadItemsAsync()
    {
        _items.Clear();
        _text.Clear();
        _log.Clear();

        if (SelectedJob() is not { } job) return;

        try
        {
            var items = await _services.Jobs.GetItemsAsync(job.JobId);
            foreach (var item in items) _items.Add(item);

            var logs = await _services.Jobs.GetLogsAsync(job.JobId);
            _log.Text = string.Join(Environment.NewLine,
                logs.Select(x => $"{x.CreatedAt:yyyy/MM/dd HH:mm:ss} [{x.Level}] {x.Message}"));

            if (!string.IsNullOrWhiteSpace(job.ErrorMessage))
            {
                _log.AppendText(Environment.NewLine + "ジョブのエラー: " + job.ErrorMessage);
            }
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "明細の取得に失敗しました。", ex);
        }
    }

    private async Task LoadTextAsync()
    {
        if (SelectedItem() is not { } item)
        {
            _text.Clear();
            return;
        }

        try
        {
            var text = await _services.Results.GetItemTextAsync(item.JobItemId);
            _text.Text = text.Length > 0
                ? text
                : item.Status switch
                {
                    ItemStatus.Skipped => $"(スキップ: {item.SkipReason})",
                    ItemStatus.Failed => $"(失敗: {item.ErrorMessage})",
                    _ => "(テキストがありません)",
                };

            _text.SelectionStart = 0;
            _text.ScrollToCaret();
        }
        catch (Exception ex)
        {
            _text.Text = "取得に失敗しました: " + OcrJobService.Flatten(ex);
        }
    }

    private void ExportJobs()
    {
        if (_jobs.Count == 0) return;

        using var dialog = new SaveFileDialog
        {
            Title = "ジョブ履歴を CSV 出力",
            Filter = "CSV ファイル|*.csv",
            FileName = $"ocr_job_history_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ExportService.ExportJobHistory(dialog.FileName, _jobs);
            _summary.Text = $"CSV を出力しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "CSV の出力に失敗しました。", ex);
        }
    }

    private void ExportItems()
    {
        if (_items.Count == 0) return;

        using var dialog = new SaveFileDialog
        {
            Title = "明細を CSV 出力",
            Filter = "CSV ファイル|*.csv",
            FileName = $"ocr_job_items_{SelectedJob()?.JobId}_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ExportService.ExportJobItems(dialog.FileName, _items);
            _summary.Text = $"CSV を出力しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "CSV の出力に失敗しました。", ex);
        }
    }

    private async Task ExportTextsAsync()
    {
        if (SelectedJob() is not { } job) return;

        using var dialog = new FolderBrowserDialog
        {
            Description = $"ジョブ {job.JobId} の OCR 結果をテキストで書き出すフォルダ",
            SelectedPath = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Cursor = Cursors.WaitCursor;
            var count = await _services.Export.ExportJobTextsAsync(job.JobId, dialog.SelectedPath);
            UiHelpers.Info(this, $"{count} 件のテキストを出力しました。{Environment.NewLine}{dialog.SelectedPath}");
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "テキストの出力に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task SaveTextAsync()
    {
        if (SelectedItem() is not { } item) return;

        using var dialog = new SaveFileDialog
        {
            Title = "OCR 結果を保存",
            Filter = "テキストファイル|*.txt",
            FileName = ExportService.SanitizeFileName(Path.GetFileNameWithoutExtension(item.FileName)) + ".txt",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            await _services.Export.ExportItemTextAsync(item.JobItemId, dialog.FileName);
            _summary.Text = $"保存しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "保存に失敗しました。", ex);
        }
    }

    /// <summary>選択した明細のファイルを、もう一度 OCR する (再実行ジョブとして記録)。</summary>
    private async Task RerunAsync()
    {
        var paths = _itemGrid.SelectedRows.Cast<DataGridViewRow>()
            .Select(x => x.DataBoundItem as JobItemRow)
            .Where(x => x is not null)
            .Select(x => x!.SourcePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (paths.Count == 0)
        {
            UiHelpers.Info(this, "再実行する明細を選択してください。");
            return;
        }

        var missing = paths.Where(x => !File.Exists(x)).ToList();
        if (missing.Count == paths.Count)
        {
            UiHelpers.Info(this, "選択したファイルが見つかりません。移動または削除された可能性があります。");
            return;
        }

        if (!UiHelpers.Confirm(this, $"{paths.Count} 件を再 OCR します。よろしいですか？" +
            (missing.Count > 0 ? $"{Environment.NewLine}(うち {missing.Count} 件は見つからないため失敗として記録されます)" : "")))
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _rerun.Enabled = false;

        try
        {
            Cursor = Cursors.WaitCursor;

            var request = new OcrRunRequest { JobType = JobType.Rerun, ForceReprocess = true };
            request.Files.AddRange(paths);

            var progress = new Progress<JobProgress>(p => _summary.Text = $"{p.Completed}/{p.Total} {p.Message}");
            var result = await _services.JobService.RunAsync(request, progress, _cts.Token);

            await LoadJobsAsync(result.JobId);
            _summary.Text = $"再実行 (ジョブ {result.JobId}): {result.Summary}";
        }
        catch (OperationCanceledException)
        {
            _summary.Text = "中止しました。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "再実行に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
            _cts?.Dispose();
            _cts = null;
            _rerun.Enabled = true;
        }
    }
}
