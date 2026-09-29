using OcrFileManager.Core.Files;
using OcrFileManager.Core.Models;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App.Views;

/// <summary>
/// ②指定フォルダ配下のファイルをすべて OCR するタブ。
/// 事前に対象件数を数えられるようにし、よく使う条件は監視フォルダとして登録できる。
/// </summary>
public sealed class FolderOcrView : UserControl
{
    private readonly AppServices _services;

    private readonly TextBox _folder = new();
    private readonly Button _browse = UiHelpers.MakeButton("参照...", 90);
    private readonly CheckBox _recursive = new();
    private readonly TextBox _extensions = new();
    private readonly CheckBox _force = new();
    private readonly ComboBox _language = new();
    private readonly ComboBox _registered = new();
    private readonly Button _loadRegistered = UiHelpers.MakeButton("条件を読込", 110);
    private readonly Button _saveRegistered = UiHelpers.MakeButton("条件を登録", 110);
    private readonly Button _count = UiHelpers.MakeButton("対象を数える", 130);
    private readonly Button _run = UiHelpers.MakeButton("OCR 実行", 120);
    private readonly Button _cancel = UiHelpers.MakeButton("中止", 80);
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Label _counters = new();
    private readonly TextBox _log = new();

    private CancellationTokenSource? _cts;

    public FolderOcrView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);

        BuildLayout();
        WireEvents();
        RefreshFromSettings();
        UpdateButtons();
    }

    private void BuildLayout()
    {
        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            RowCount = 5,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 4, 0, 8),
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _folder.Dock = DockStyle.Fill;
        _folder.AllowDrop = true;

        _recursive.Text = "サブフォルダも対象にする";
        _recursive.Checked = true;
        _recursive.AutoSize = true;

        _force.Text = "前回と同じ内容でも実行する (スキップしない)";
        _force.AutoSize = true;

        _extensions.Dock = DockStyle.Fill;
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Width = 190;
        _registered.DropDownStyle = ComboBoxStyle.DropDownList;
        _registered.Dock = DockStyle.Fill;

        form.Controls.Add(UiHelpers.MakeLabel("対象フォルダ"), 0, 0);
        form.Controls.Add(_folder, 1, 0);
        form.Controls.Add(_browse, 2, 0);
        form.SetColumnSpan(_browse, 2);

        form.Controls.Add(UiHelpers.MakeLabel("対象拡張子"), 0, 1);
        form.Controls.Add(_extensions, 1, 1);
        form.Controls.Add(_language, 2, 1);
        form.SetColumnSpan(_language, 2);

        var checks = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        checks.Controls.AddRange([_recursive, _force]);
        form.Controls.Add(UiHelpers.MakeLabel("オプション"), 0, 2);
        form.Controls.Add(checks, 1, 2);
        form.SetColumnSpan(checks, 3);

        form.Controls.Add(UiHelpers.MakeLabel("登録済みの条件"), 0, 3);
        form.Controls.Add(_registered, 1, 3);
        form.Controls.Add(_loadRegistered, 2, 3);
        form.Controls.Add(_saveRegistered, 3, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        _run.Font = new Font(Font, FontStyle.Bold);
        actions.Controls.AddRange([_count, _run, _cancel]);
        form.Controls.Add(new Label(), 0, 4);
        form.Controls.Add(actions, 1, 4);
        form.SetColumnSpan(actions, 3);

        // ---- ログ ----
        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Both;
        _log.WordWrap = false;
        _log.Dock = DockStyle.Fill;
        _log.Font = new Font("Consolas", 9F);
        _log.BackColor = SystemColors.Window;

        var logPanel = new Panel { Dock = DockStyle.Fill };
        logPanel.Controls.Add(_log);
        logPanel.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Text = "実行ログ",
            Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
        });
        logPanel.Controls.SetChildIndex(_log, 0);

        // ---- 進捗 ----
        _progress.Dock = DockStyle.Fill;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Text = "フォルダを指定して「OCR 実行」を押してください。";
        _counters.Dock = DockStyle.Fill;
        _counters.TextAlign = ContentAlignment.MiddleLeft;
        _counters.Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 74, ColumnCount = 1, RowCount = 3 };
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        bottom.Controls.Add(_progress, 0, 0);
        bottom.Controls.Add(_counters, 0, 1);
        bottom.Controls.Add(_status, 0, 2);

        Controls.Add(logPanel);
        Controls.Add(bottom);
        Controls.Add(form);
    }

    private void WireEvents()
    {
        _browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "OCR するフォルダを選択", SelectedPath = _folder.Text };
            if (dialog.ShowDialog(this) == DialogResult.OK) _folder.Text = dialog.SelectedPath;
        };

        _folder.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };

        _folder.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            {
                _folder.Text = Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]) ?? paths[0];
            }
        };

        _count.Click += async (_, _) => await CountAsync();
        _run.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) => _cts?.Cancel();
        _loadRegistered.Click += (_, _) => LoadRegistered();
        _saveRegistered.Click += async (_, _) => await SaveRegisteredAsync();
        _folder.TextChanged += (_, _) => UpdateButtons();
    }

    /// <summary>設定変更時に呼ばれる。既定の拡張子と言語、登録フォルダを読み直す。</summary>
    public void RefreshFromSettings()
    {
        _extensions.Text = _services.Settings.TargetExtensions;
        _force.Checked = !_services.Settings.SkipUnchangedFiles;

        try
        {
            var languages = _services.EngineFactory.GetAvailableLanguages();
            _language.Items.Clear();
            foreach (var language in languages) _language.Items.Add(language);
            _language.SelectedItem = languages.FirstOrDefault(x =>
                string.Equals(x.LanguageTag, _services.Settings.LanguageTag, StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault();
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "OCR 言語の一覧を取得できませんでした。", ex);
        }

        _ = ReloadRegisteredAsync();
    }

    public async Task ReloadRegisteredAsync()
    {
        try
        {
            var folders = await _services.SettingStore.GetWatchFoldersAsync();
            _registered.Items.Clear();
            foreach (var folder in folders) _registered.Items.Add(new WatchFolderItem(folder));
            if (_registered.Items.Count > 0) _registered.SelectedIndex = 0;
        }
        catch
        {
            // DB 未初期化のときは何も表示しない
        }
    }

    private sealed record WatchFolderItem(WatchFolderRow Row)
    {
        public override string ToString() =>
            $"{Row.FolderPath}{(Row.IncludeSubfolders ? " (サブフォルダ含む)" : "")}{(Row.IsEnabled ? "" : " [無効]")}";
    }

    private void LoadRegistered()
    {
        if (_registered.SelectedItem is not WatchFolderItem item) return;

        _folder.Text = item.Row.FolderPath;
        _recursive.Checked = item.Row.IncludeSubfolders;
        if (!string.IsNullOrWhiteSpace(item.Row.FileFilter)) _extensions.Text = item.Row.FileFilter;
        _status.Text = $"登録条件を読み込みました。前回実行: {(item.Row.LastRunAt is null ? "なし" : item.Row.LastRunAt.Value.ToString("yyyy/MM/dd HH:mm"))}";
    }

    private async Task SaveRegisteredAsync()
    {
        if (!ValidateFolder(out var folder)) return;

        try
        {
            await _services.SettingStore.UpsertWatchFolderAsync(new WatchFolderRow
            {
                FolderPath = folder,
                IncludeSubfolders = _recursive.Checked,
                FileFilter = string.IsNullOrWhiteSpace(_extensions.Text) ? null : _extensions.Text.Trim(),
                IsEnabled = true,
            });

            await ReloadRegisteredAsync();
            _status.Text = "この条件を登録しました。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "登録に失敗しました。", ex);
        }
    }

    private bool ValidateFolder(out string folder)
    {
        folder = _folder.Text.Trim().Trim('"');
        if (folder.Length == 0)
        {
            UiHelpers.Info(this, "対象フォルダを指定してください。");
            return false;
        }

        if (!Directory.Exists(folder))
        {
            UiHelpers.Info(this, "指定したフォルダが見つかりません。");
            return false;
        }

        return true;
    }

    private void UpdateButtons()
    {
        bool running = _cts is not null;
        bool hasFolder = _folder.Text.Trim().Length > 0;

        _run.Enabled = !running && hasFolder;
        _count.Enabled = !running && hasFolder;
        _cancel.Enabled = running;
        _browse.Enabled = _recursive.Enabled = _force.Enabled = _extensions.Enabled = !running;
        _language.Enabled = _loadRegistered.Enabled = _saveRegistered.Enabled = _registered.Enabled = !running;
    }

    private async Task CountAsync()
    {
        if (!ValidateFolder(out var folder)) return;

        _status.Text = "対象を数えています...";
        Cursor = Cursors.WaitCursor;

        try
        {
            var options = ScanOptions.FromSettings(_services.Settings, _recursive.Checked, _extensions.Text);
            var scan = await Task.Run(() => new FileScanner().Scan(folder, options));

            var lines = new List<string>
            {
                $"■ 対象件数: {scan.Files.Count} 件 / 合計 {UiHelpers.FormatSize(scan.TotalBytes)}",
            };

            foreach (var group in scan.Files.GroupBy(x => x.Extension).OrderByDescending(x => x.Count()))
            {
                lines.Add($"    {group.Key,-8} {group.Count(),6} 件  {UiHelpers.FormatSize(group.Sum(x => x.Length))}");
            }

            if (scan.Skipped.Count > 0)
            {
                lines.Add($"■ 対象外: {scan.Skipped.Count} 件");
                lines.AddRange(scan.Skipped.Take(50).Select(x => $"    {x.FullPath} — {x.Reason}"));
                if (scan.Skipped.Count > 50) lines.Add($"    ... 他 {scan.Skipped.Count - 50} 件");
            }

            if (scan.InaccessibleFolders.Count > 0)
            {
                lines.Add($"■ 読み取れないフォルダ: {scan.InaccessibleFolders.Count} 件");
                lines.AddRange(scan.InaccessibleFolders.Take(20).Select(x => "    " + x));
            }

            _log.Text = string.Join(Environment.NewLine, lines);
            _status.Text = $"{scan.Files.Count} 件が対象です。";
            _counters.Text = $"対象 {scan.Files.Count} 件 / 対象外 {scan.Skipped.Count} 件";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "走査に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task RunAsync()
    {
        if (!ValidateFolder(out var folder)) return;

        _cts = new CancellationTokenSource();
        UpdateButtons();

        _log.Clear();
        _progress.Value = 0;
        _progress.Maximum = 100;
        var buffer = new List<string>();

        var progress = new Progress<JobProgress>(p =>
        {
            if (p.Total > 0)
            {
                _progress.Maximum = p.Total;
                _progress.Value = Math.Min(p.Completed, p.Total);
                _counters.Text = $"{p.Completed}/{p.Total} ({p.Percent}%)  成功 {p.Success} / 失敗 {p.Failed} / スキップ {p.Skipped}";
            }

            _status.Text = p.CurrentFile is null ? p.Message : Path.GetFileName(p.CurrentFile);

            buffer.Add(p.Message);
            if (buffer.Count >= 20)
            {
                AppendLog(buffer);
                buffer.Clear();
            }
        });

        try
        {
            var language = (_language.SelectedItem as Core.Ocr.OcrLanguageInfo)?.LanguageTag;
            var result = await _services.JobService.RunFolderAsync(
                folder,
                _recursive.Checked,
                _extensions.Text,
                _force.Checked,
                language,
                progress,
                _cts.Token);

            AppendLog(buffer);
            buffer.Clear();

            // 走査時の対象外なども含めた全ログを表示する
            _log.Text = string.Join(Environment.NewLine, result.Log);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();

            _status.Text = $"ジョブ {result.JobId}: {StatusText.Of(result.Status)}";
            _counters.Text = result.Summary;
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

    private void AppendLog(IEnumerable<string> lines)
    {
        var text = string.Join(Environment.NewLine, lines);
        if (text.Length == 0) return;

        _log.AppendText(text + Environment.NewLine);
    }
}
