using System.ComponentModel;
using OcrFileManager.Core.Imaging;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App.Views;

/// <summary>
/// ①ファイルを選択して手動で OCR を実行するタブ。
/// ドラッグ＆ドロップにも対応する。
/// </summary>
public sealed class FileOcrView : UserControl
{
    private readonly AppServices _services;

    private readonly BindingList<FileEntry> _entries = [];
    private readonly DataGridView _grid = UiHelpers.CreateGrid();
    private readonly TextBox _preview = new();
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly ComboBox _language = new();
    private readonly CheckBox _force = new();
    private readonly Button _addFiles = UiHelpers.MakeButton("ファイルを追加", 130);
    private readonly Button _addFolder = UiHelpers.MakeButton("フォルダから追加", 140);
    private readonly Button _remove = UiHelpers.MakeButton("選択を除外", 110);
    private readonly Button _clear = UiHelpers.MakeButton("一覧をクリア", 120);
    private readonly Button _run = UiHelpers.MakeButton("OCR 実行", 120);
    private readonly Button _cancel = UiHelpers.MakeButton("中止", 80);
    private readonly Button _saveText = UiHelpers.MakeButton("テキストを保存", 130);
    private readonly Button _openFile = UiHelpers.MakeButton("ファイルを開く", 130);
    private readonly Button _openFolder = UiHelpers.MakeButton("フォルダを開く", 130);

    private CancellationTokenSource? _cts;
    private long _currentJobId;

    public FileOcrView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);

        BuildLayout();
        WireEvents();
        LoadLanguages();
        UpdateButtons();
    }

    /// <summary>一覧に表示する 1 行。</summary>
    internal sealed class FileEntry
    {
        public string FileName { get; init; } = "";
        public string Extension { get; init; } = "";
        public string SizeText { get; init; } = "";
        public string StatusName { get; set; } = "未実行";
        public int PageCount { get; set; }
        public int CharCount { get; set; }
        public string Message { get; set; } = "";
        public string FullPath { get; init; } = "";
        public long FileSize { get; init; }
        public long JobItemId { get; set; }
    }

    private void BuildLayout()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            WrapContents = false,
            AutoScroll = false,
            Padding = new Padding(0, 4, 0, 4),
        };

        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Width = 190;
        _language.Margin = new Padding(3, 6, 3, 3);

        _force.Text = "前回と同じ内容でも実行";
        _force.AutoSize = true;
        _force.Margin = new Padding(10, 9, 10, 3);

        _run.Font = new Font(Font, FontStyle.Bold);

        toolbar.Controls.AddRange(
        [
            _addFiles, _addFolder, _remove, _clear,
            new Label { Text = "言語", AutoSize = true, Margin = new Padding(16, 9, 3, 3) },
            _language, _force, _run, _cancel,
        ]);

        // ---- 一覧 ----
        _grid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(FileEntry.FileName), "ファイル名", 260),
            UiHelpers.Column(nameof(FileEntry.Extension), "種類", 60),
            UiHelpers.Column(nameof(FileEntry.SizeText), "サイズ", 80, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(FileEntry.StatusName), "状態", 70),
            UiHelpers.Column(nameof(FileEntry.PageCount), "ページ", 60, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(FileEntry.CharCount), "文字数", 80, DataGridViewContentAlignment.MiddleRight, "N0"),
            UiHelpers.Column(nameof(FileEntry.Message), "メッセージ", 320),
            UiHelpers.Column(nameof(FileEntry.FullPath), "パス", 400),
        ]);

        _grid.DataSource = _entries;
        _grid.AllowDrop = true;
        UiHelpers.PaintStatus(_grid, nameof(FileEntry.StatusName));

        // ---- プレビュー ----
        _preview.Multiline = true;
        _preview.ReadOnly = true;
        _preview.ScrollBars = ScrollBars.Both;
        _preview.WordWrap = false;
        _preview.Dock = DockStyle.Fill;
        _preview.Font = new Font("Yu Gothic UI", 9.5F);
        _preview.BackColor = SystemColors.Window;

        var previewToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            WrapContents = false,
        };
        previewToolbar.Controls.AddRange([_saveText, _openFile, _openFolder]);

        var previewPanel = new Panel { Dock = DockStyle.Fill };
        previewPanel.Controls.Add(_preview);
        previewPanel.Controls.Add(previewToolbar);
        previewPanel.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Text = "OCR 結果テキスト (一覧で行を選ぶと表示します)",
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold),
        });
        previewPanel.Controls.SetChildIndex(_preview, 0);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 280,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(_grid);
        split.Panel2.Controls.Add(previewPanel);

        // ---- 進捗 ----
        _progress.Dock = DockStyle.Fill;
        _progress.Height = 20;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Text = "ファイルを追加して「OCR 実行」を押してください。ドラッグ＆ドロップでも追加できます。";

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            ColumnCount = 1,
            RowCount = 2,
        };
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        bottom.Controls.Add(_progress, 0, 0);
        bottom.Controls.Add(_status, 0, 1);

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(toolbar);
    }

    private void WireEvents()
    {
        _addFiles.Click += (_, _) => AddFilesByDialog();
        _addFolder.Click += (_, _) => AddFilesByFolderDialog();
        _remove.Click += (_, _) => RemoveSelected();
        _clear.Click += (_, _) => { _entries.Clear(); _preview.Clear(); UpdateButtons(); };
        _run.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) => _cts?.Cancel();
        _grid.SelectionChanged += async (_, _) => await ShowSelectedTextAsync();
        _saveText.Click += async (_, _) => await SaveTextAsync();
        _openFile.Click += (_, _) => { if (Selected() is { } e) UiHelpers.OpenWithShell(e.FullPath); };
        _openFolder.Click += (_, _) => { if (Selected() is { } e) UiHelpers.RevealInExplorer(e.FullPath); };

        _grid.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };

        _grid.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
        };
    }

    private void LoadLanguages()
    {
        try
        {
            var languages = _services.EngineFactory.GetAvailableLanguages();
            _language.Items.Clear();
            foreach (var language in languages) _language.Items.Add(language);

            var current = _services.Settings.LanguageTag;
            var match = languages.FirstOrDefault(x => string.Equals(x.LanguageTag, current, StringComparison.OrdinalIgnoreCase));
            _language.SelectedItem = match ?? languages.FirstOrDefault();
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "OCR 言語の一覧を取得できませんでした。", ex);
        }
    }

    /// <summary>設定タブで言語が変わったときに呼ばれる。</summary>
    public void RefreshFromSettings() => LoadLanguages();

    private FileEntry? Selected() =>
        _grid.CurrentRow?.DataBoundItem as FileEntry;

    private void AddFilesByDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "OCR するファイルを選択",
            Multiselect = true,
            Filter = BuildFilter(),
        };

        if (dialog.ShowDialog(this) == DialogResult.OK) AddPaths(dialog.FileNames);
    }

    private void AddFilesByFolderDialog()
    {
        using var dialog = new FolderBrowserDialog { Description = "フォルダ内のファイルを一覧へ追加します" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var files = Directory.EnumerateFiles(dialog.SelectedPath, "*", SearchOption.TopDirectoryOnly)
                .Where(PageImageSourceFactory.IsSupported)
                .ToArray();

            if (files.Length == 0)
            {
                UiHelpers.Info(this, "OCR できるファイルが見つかりませんでした。");
                return;
            }

            AddPaths(files);
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "フォルダを読み取れませんでした。", ex);
        }
    }

    private static string BuildFilter()
    {
        var all = PageImageSourceFactory.PdfExtensions
            .Concat(PageImageSourceFactory.ImageExtensions)
            .Select(x => "*" + x);

        return $"OCR 対象ファイル|{string.Join(";", all)}|PDF|*.pdf|画像 (TIFF/PNG/JPEG など)|*.tif;*.tiff;*.png;*.jpg;*.jpeg;*.bmp;*.gif|すべてのファイル|*.*";
    }

    /// <summary>外部 (起動引数やエクスプローラーの「送る」) から一覧へ追加する。</summary>
    public void AddFiles(IEnumerable<string> paths) => AddPaths(paths);

    private void AddPaths(IEnumerable<string> paths)
    {
        int added = 0, skipped = 0;

        foreach (var raw in paths)
        {
            var expanded = Directory.Exists(raw)
                ? Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories).Where(PageImageSourceFactory.IsSupported)
                : [raw];

            foreach (var path in expanded)
            {
                if (!File.Exists(path)) { skipped++; continue; }
                if (!PageImageSourceFactory.IsSupported(path)) { skipped++; continue; }
                if (_entries.Any(x => string.Equals(x.FullPath, path, StringComparison.OrdinalIgnoreCase))) continue;

                var info = new FileInfo(path);
                _entries.Add(new FileEntry
                {
                    FileName = info.Name,
                    Extension = info.Extension.ToLowerInvariant(),
                    SizeText = UiHelpers.FormatSize(info.Length),
                    FileSize = info.Length,
                    FullPath = info.FullName,
                });
                added++;
            }
        }

        _status.Text = skipped == 0
            ? $"{added} 件を追加しました。合計 {_entries.Count} 件。"
            : $"{added} 件を追加しました ({skipped} 件は対象外)。合計 {_entries.Count} 件。";

        UpdateButtons();
    }

    private void RemoveSelected()
    {
        var targets = _grid.SelectedRows.Cast<DataGridViewRow>()
            .Select(x => x.DataBoundItem as FileEntry)
            .Where(x => x is not null)
            .Cast<FileEntry>()
            .ToList();

        foreach (var entry in targets) _entries.Remove(entry);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool running = _cts is not null;
        _run.Enabled = !running && _entries.Count > 0;
        _cancel.Enabled = running;
        _addFiles.Enabled = _addFolder.Enabled = _remove.Enabled = _clear.Enabled = !running;
        _language.Enabled = _force.Enabled = !running;

        bool hasSelection = Selected() is not null;
        _openFile.Enabled = _openFolder.Enabled = hasSelection;
        _saveText.Enabled = hasSelection && Selected()!.JobItemId > 0;
    }

    private async Task RunAsync()
    {
        if (_entries.Count == 0) return;

        _cts = new CancellationTokenSource();
        UpdateButtons();

        foreach (var entry in _entries)
        {
            entry.StatusName = "待機";
            entry.PageCount = entry.CharCount = 0;
            entry.Message = "";
            entry.JobItemId = 0;
        }

        _entries.ResetBindings();
        _preview.Clear();
        _progress.Value = 0;
        _progress.Maximum = Math.Max(1, _entries.Count);

        var index = _entries
            .Select((entry, i) => (entry, i))
            .ToDictionary(x => x.entry.FullPath, x => x.i, StringComparer.OrdinalIgnoreCase);

        var progress = new Progress<JobProgress>(p =>
        {
            if (p.Total > 0)
            {
                _progress.Maximum = p.Total;
                _progress.Value = Math.Min(p.Completed, p.Total);
            }

            _status.Text = $"{p.Completed}/{p.Total} — 成功 {p.Success} / 失敗 {p.Failed} / スキップ {p.Skipped}  {p.Message}";

            if (p.CurrentFile is not null && p.ItemStatus is { } status && index.TryGetValue(p.CurrentFile, out int row))
            {
                var entry = _entries[row];
                entry.StatusName = StatusText.Of(status);
                entry.Message = p.Message;
                _entries.ResetItem(row);
            }
        });

        try
        {
            var language = (_language.SelectedItem as Core.Ocr.OcrLanguageInfo)?.LanguageTag;
            var result = await _services.JobService.RunFilesAsync(
                _entries.Select(x => x.FullPath).ToList(),
                _force.Checked,
                language,
                progress,
                _cts.Token);

            _currentJobId = result.JobId;
            await ApplyJobItemsAsync(result.JobId);

            _status.Text = $"ジョブ {result.JobId}: {result.Summary}";

            if (result.Failed > 0)
            {
                UiHelpers.Info(this, $"{result.Failed} 件が失敗しました。一覧のメッセージ欄と履歴タブで内容を確認してください。");
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "中止しました。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "OCR の実行に失敗しました。", ex);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            UpdateButtons();
        }
    }

    /// <summary>実行結果 (明細) を一覧へ反映して、テキスト表示できるようにする。</summary>
    private async Task ApplyJobItemsAsync(long jobId)
    {
        try
        {
            var items = await _services.Jobs.GetItemsAsync(jobId);
            foreach (var item in items)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (!string.Equals(_entries[i].FullPath, item.SourcePath, StringComparison.OrdinalIgnoreCase)) continue;

                    var entry = _entries[i];
                    entry.StatusName = item.StatusName;
                    entry.PageCount = item.PageCount;
                    entry.CharCount = item.CharCount;
                    entry.JobItemId = item.JobItemId;
                    entry.Message = item.ErrorMessage ?? item.SkipReason ?? $"{item.ElapsedSec:F1} 秒";
                    _entries.ResetItem(i);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "実行結果の取得に失敗しました。", ex);
        }
    }

    private async Task ShowSelectedTextAsync()
    {
        UpdateButtons();

        var entry = Selected();
        if (entry is null || entry.JobItemId <= 0)
        {
            _preview.Text = entry is null ? "" : "(このファイルはまだ OCR 実行していません)";
            return;
        }

        try
        {
            var text = await _services.Results.GetItemTextAsync(entry.JobItemId);

            // スキップ / 失敗のときは本文が無いので、理由を出して空欄に見せない
            _preview.Text = text.Length > 0
                ? text
                : $"({entry.StatusName}: {(entry.Message.Length > 0 ? entry.Message : "テキストがありません")})";

            _preview.SelectionStart = 0;
            _preview.ScrollToCaret();
        }
        catch (Exception ex)
        {
            _preview.Text = "取得に失敗しました: " + OcrJobService.Flatten(ex);
        }
    }

    private async Task SaveTextAsync()
    {
        var entry = Selected();
        if (entry is null || entry.JobItemId <= 0) return;

        using var dialog = new SaveFileDialog
        {
            Title = "OCR 結果を保存",
            Filter = "テキストファイル|*.txt",
            FileName = ExportService.SanitizeFileName(Path.GetFileNameWithoutExtension(entry.FileName)) + ".txt",
            InitialDirectory = _services.ExportFolder,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            await _services.Export.ExportItemTextAsync(entry.JobItemId, dialog.FileName);
            _status.Text = $"保存しました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "保存に失敗しました。", ex);
        }
    }

    /// <summary>直近に実行したジョブ ID (履歴タブへの受け渡し用)。</summary>
    public long CurrentJobId => _currentJobId;
}
