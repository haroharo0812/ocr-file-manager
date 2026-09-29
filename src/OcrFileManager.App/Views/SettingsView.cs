using System.ComponentModel;
using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;
using OcrFileManager.Core.Models;

namespace OcrFileManager.App.Views;

/// <summary>
/// 設定タブ。実行時パラメータ (mst_setting) と監視フォルダ (mst_watch_folder) を編集し、
/// DB の初期化・接続確認・履歴のパージもここから行う。
/// </summary>
public sealed class SettingsView : UserControl
{
    private readonly AppServices _services;

    private readonly ComboBox _language = new();
    private readonly CheckBox _normalize = new();
    private readonly CheckBox _saveLines = new();
    private readonly NumericUpDown _dpi = new();
    private readonly NumericUpDown _maxDim = new();
    private readonly NumericUpDown _minDim = new();
    private readonly NumericUpDown _parallel = new();
    private readonly CheckBox _skipUnchanged = new();
    private readonly NumericUpDown _maxSize = new();
    private readonly TextBox _extensions = new();
    private readonly TextBox _excludeFolders = new();
    private readonly NumericUpDown _retention = new();

    private readonly Button _save = UiHelpers.MakeButton("設定を保存", 120);
    private readonly Button _reload = UiHelpers.MakeButton("再読込", 100);
    private readonly Button _testConnection = UiHelpers.MakeButton("接続テスト", 110);
    private readonly Button _initDb = UiHelpers.MakeButton("DB を初期化", 120);
    private readonly Button _purge = UiHelpers.MakeButton("古い履歴を削除", 140);
    private readonly Label _status = new();
    private readonly TextBox _connectionInfo = new();

    private readonly BindingList<WatchFolderRow> _folders = [];
    private readonly DataGridView _folderGrid = UiHelpers.CreateGrid(multiSelect: false);
    private readonly Button _addFolder = UiHelpers.MakeButton("フォルダを追加", 130);
    private readonly Button _deleteFolder = UiHelpers.MakeButton("選択を削除", 110);
    private readonly Button _toggleFolder = UiHelpers.MakeButton("有効/無効", 110);

    public SettingsView(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Dock = DockStyle.Fill;
        Padding = new Padding(8);
        AutoScroll = true;

        BuildLayout();
        WireEvents();
    }

    private void BuildLayout()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 4, 0, 8),
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Width = 240;

        Configure(_dpi, 72, 600, 25);
        Configure(_maxDim, 1000, 10000, 500);
        Configure(_minDim, 0, 6000, 100);
        Configure(_parallel, 1, 16, 1);
        Configure(_maxSize, 1, 4096, 10);
        Configure(_retention, 1, 36500, 30);

        _normalize.Text = "日本語の余分な空白を詰める / 全角英数を半角に整える";
        _saveLines.Text = "行単位のテキストと座標も保存する";
        _skipUnchanged.Text = "内容が前回と同じで成功済みのファイルはスキップする";
        foreach (var check in new[] { _normalize, _saveLines, _skipUnchanged }) check.AutoSize = true;

        _extensions.Width = 420;
        _excludeFolders.Width = 420;

        int row = 0;
        AddRow(table, ref row, "OCR 言語", _language, "PDF ラスタライズ DPI", _dpi);
        AddRow(table, ref row, "画像の上限 (px)", _maxDim, "画像の下限 (px)", _minDim);
        AddRow(table, ref row, "同時処理数", _parallel, "最大ファイルサイズ (MB)", _maxSize);
        AddRow(table, ref row, "履歴の保持日数", _retention, "", null);

        AddWide(table, ref row, "対象拡張子", _extensions);
        AddWide(table, ref row, "除外フォルダ名", _excludeFolders);
        AddWide(table, ref row, "テキスト整形", _normalize);
        AddWide(table, ref row, "行データ", _saveLines);
        AddWide(table, ref row, "再実行の抑制", _skipUnchanged);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        _save.Font = new Font(Font, FontStyle.Bold);
        buttons.Controls.AddRange([_save, _reload, _testConnection, _initDb, _purge]);
        table.Controls.Add(new Label(), 0, row);
        table.Controls.Add(buttons, 1, row);
        table.SetColumnSpan(buttons, 3);
        row++;

        _connectionInfo.ReadOnly = true;
        _connectionInfo.Width = 600;
        _connectionInfo.Multiline = false;
        table.Controls.Add(UiHelpers.MakeLabel("接続文字列", 180), 0, row);
        table.Controls.Add(_connectionInfo, 1, row);
        table.SetColumnSpan(_connectionInfo, 3);

        // ---- 監視フォルダ ----
        _folderGrid.Columns.AddRange(
        [
            UiHelpers.Column(nameof(WatchFolderRow.FolderId), "ID", 50, DataGridViewContentAlignment.MiddleRight),
            UiHelpers.Column(nameof(WatchFolderRow.FolderPath), "フォルダ", 420),
            UiHelpers.Column(nameof(WatchFolderRow.IncludeSubfolders), "サブフォルダ", 90),
            UiHelpers.Column(nameof(WatchFolderRow.FileFilter), "拡張子フィルタ", 240),
            UiHelpers.Column(nameof(WatchFolderRow.IsEnabled), "有効", 60),
            UiHelpers.Column(nameof(WatchFolderRow.LastRunAt), "前回実行", 140, DataGridViewContentAlignment.MiddleLeft, "yyyy/MM/dd HH:mm"),
            UiHelpers.Column(nameof(WatchFolderRow.Note), "メモ", 200),
        ]);

        _folderGrid.DataSource = _folders;

        var folderToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false };
        folderToolbar.Controls.AddRange([_addFolder, _deleteFolder, _toggleFolder]);

        var folderPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
        folderPanel.Controls.Add(_folderGrid);
        folderPanel.Controls.Add(folderToolbar);
        folderPanel.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Text = "一括 OCR で使うフォルダの登録 (フォルダ一括タブから呼び出せます)",
            Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
        });
        folderPanel.Controls.SetChildIndex(_folderGrid, 0);

        _status.Dock = DockStyle.Bottom;
        _status.Height = 26;
        _status.TextAlign = ContentAlignment.MiddleLeft;

        Controls.Add(folderPanel);
        Controls.Add(_status);
        Controls.Add(table);
    }

    private static void Configure(NumericUpDown control, int min, int max, int increment)
    {
        control.Minimum = min;
        control.Maximum = max;
        control.Increment = increment;
        control.Width = 120;
        control.ThousandsSeparator = true;
    }

    private static void AddRow(TableLayoutPanel table, ref int row, string label1, Control control1, string label2, Control? control2)
    {
        table.Controls.Add(UiHelpers.MakeLabel(label1, 180), 0, row);
        table.Controls.Add(control1, 1, row);

        if (control2 is not null)
        {
            table.Controls.Add(UiHelpers.MakeLabel(label2, 180), 2, row);
            table.Controls.Add(control2, 3, row);
        }

        row++;
    }

    private static void AddWide(TableLayoutPanel table, ref int row, string label, Control control)
    {
        table.Controls.Add(UiHelpers.MakeLabel(label, 180), 0, row);
        table.Controls.Add(control, 1, row);
        table.SetColumnSpan(control, 3);
        row++;
    }

    private void WireEvents()
    {
        _save.Click += async (_, _) => await SaveAsync();
        _reload.Click += async (_, _) => await ReloadAsync();
        _testConnection.Click += async (_, _) => await TestConnectionAsync();
        _initDb.Click += async (_, _) => await InitializeDatabaseAsync();
        _purge.Click += async (_, _) => await PurgeAsync();
        _addFolder.Click += async (_, _) => await AddFolderAsync();
        _deleteFolder.Click += async (_, _) => await DeleteFolderAsync();
        _toggleFolder.Click += async (_, _) => await ToggleFolderAsync();
    }

    public async Task ReloadAsync()
    {
        try
        {
            _connectionInfo.Text = _services.Database.ConnectionString;

            await _services.ReloadSettingsAsync();
            ApplyToControls(_services.Settings);
            await ReloadFoldersAsync();

            _status.Text = "設定を読み込みました。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "設定の読み込みに失敗しました。", ex);
        }
    }

    private void ApplyToControls(OcrSettings settings)
    {
        try
        {
            var languages = _services.EngineFactory.GetAvailableLanguages();
            _language.Items.Clear();
            foreach (var language in languages) _language.Items.Add(language);
            _language.SelectedItem = languages.FirstOrDefault(x =>
                string.Equals(x.LanguageTag, settings.LanguageTag, StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _status.Text = "OCR 言語を取得できませんでした: " + ex.Message;
        }

        _normalize.Checked = settings.NormalizeText;
        _saveLines.Checked = settings.SaveTextLines;
        _dpi.Value = Clamp(_dpi, settings.RenderDpi);
        _maxDim.Value = Clamp(_maxDim, settings.MaxDimension);
        _minDim.Value = Clamp(_minDim, settings.MinDimension);
        _parallel.Value = Clamp(_parallel, settings.MaxDegreeOfParallelism);
        _maxSize.Value = Clamp(_maxSize, settings.MaxFileSizeMb);
        _retention.Value = Clamp(_retention, settings.RetentionDays);
        _skipUnchanged.Checked = settings.SkipUnchangedFiles;
        _extensions.Text = settings.TargetExtensions;
        _excludeFolders.Text = settings.ExcludeFolders;
    }

    private static decimal Clamp(NumericUpDown control, int value) =>
        Math.Clamp(value, (int)control.Minimum, (int)control.Maximum);

    private async Task SaveAsync()
    {
        try
        {
            var settings = _services.Settings.Clone();

            if (_language.SelectedItem is Core.Ocr.OcrLanguageInfo language) settings.LanguageTag = language.LanguageTag;
            settings.NormalizeText = _normalize.Checked;
            settings.SaveTextLines = _saveLines.Checked;
            settings.RenderDpi = (int)_dpi.Value;
            settings.MaxDimension = (int)_maxDim.Value;
            settings.MinDimension = (int)_minDim.Value;
            settings.MaxDegreeOfParallelism = (int)_parallel.Value;
            settings.MaxFileSizeMb = (int)_maxSize.Value;
            settings.RetentionDays = (int)_retention.Value;
            settings.SkipUnchangedFiles = _skipUnchanged.Checked;
            settings.TargetExtensions = _extensions.Text.Trim();
            settings.ExcludeFolders = _excludeFolders.Text.Trim();

            await _services.SaveSettingsAsync(settings);
            _status.Text = $"設定を保存しました ({DateTime.Now:HH:mm:ss})。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "設定の保存に失敗しました。", ex);
        }
    }

    private async Task TestConnectionAsync()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            var (ok, message) = await _services.Database.TestConnectionAsync();
            _status.Text = message;

            if (ok && !await _services.Database.SchemaExistsAsync())
            {
                _status.Text += " ただしテーブルが揃っていません。「DB を初期化」を実行してください。";
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task InitializeDatabaseAsync()
    {
        if (!UiHelpers.Confirm(this,
            $"データベースを作成 / 更新します。{Environment.NewLine}" +
            $"既存のテーブルやデータは削除されません (不足分だけ作成します)。{Environment.NewLine}{Environment.NewLine}" +
            $"接続先: {_services.Database.DataSource} / {_services.Database.DatabaseName}"))
        {
            return;
        }

        Cursor = Cursors.WaitCursor;
        _initDb.Enabled = false;

        try
        {
            var progress = new Progress<string>(message => _status.Text = message);
            await new DatabaseInitializer(_services.Database).InitializeAsync(progress);
            await ReloadAsync();
            UiHelpers.Info(this, "データベースの初期化が完了しました。");
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "データベースの初期化に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
            _initDb.Enabled = true;
        }
    }

    private async Task PurgeAsync()
    {
        int days = (int)_retention.Value;
        var before = DateTime.Now.Date.AddDays(-days);

        if (!UiHelpers.Confirm(this,
            $"{before:yyyy/MM/dd} より前に開始したジョブ履歴と、その OCR 結果を削除します。{Environment.NewLine}" +
            "ファイルの登録情報 (管理台帳) は残ります。よろしいですか？"))
        {
            return;
        }

        Cursor = Cursors.WaitCursor;
        try
        {
            var deleted = await _services.Jobs.PurgeAsync(before);
            _status.Text = $"{before:yyyy/MM/dd} より前の履歴 {deleted} 件を削除しました。";
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "履歴の削除に失敗しました。", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    // ---- 監視フォルダ ----

    private async Task ReloadFoldersAsync()
    {
        try
        {
            var folders = await _services.SettingStore.GetWatchFoldersAsync();
            _folders.Clear();
            foreach (var folder in folders) _folders.Add(folder);
        }
        catch (Exception ex)
        {
            _status.Text = "監視フォルダの取得に失敗しました: " + ex.Message;
        }
    }

    private async Task AddFolderAsync()
    {
        using var dialog = new FolderBrowserDialog { Description = "一括 OCR に使うフォルダを選択" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            await _services.SettingStore.UpsertWatchFolderAsync(new WatchFolderRow
            {
                FolderPath = dialog.SelectedPath,
                IncludeSubfolders = true,
                IsEnabled = true,
            });

            await ReloadFoldersAsync();
            _status.Text = "フォルダを登録しました。";
            FoldersChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "フォルダの登録に失敗しました。", ex);
        }
    }

    private async Task DeleteFolderAsync()
    {
        if (_folderGrid.CurrentRow?.DataBoundItem is not WatchFolderRow row) return;
        if (!UiHelpers.Confirm(this, $"「{row.FolderPath}」の登録を削除します。よろしいですか？")) return;

        try
        {
            await _services.SettingStore.DeleteWatchFolderAsync(row.FolderId);
            await ReloadFoldersAsync();
            _status.Text = "登録を削除しました。";
            FoldersChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "削除に失敗しました。", ex);
        }
    }

    private async Task ToggleFolderAsync()
    {
        if (_folderGrid.CurrentRow?.DataBoundItem is not WatchFolderRow row) return;

        try
        {
            row.IsEnabled = !row.IsEnabled;
            await _services.SettingStore.UpsertWatchFolderAsync(row);
            await ReloadFoldersAsync();
            _status.Text = $"「{row.FolderPath}」を{(row.IsEnabled ? "有効" : "無効")}にしました。";
            FoldersChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "更新に失敗しました。", ex);
        }
    }

    /// <summary>監視フォルダの登録内容が変わったとき。フォルダ一括タブの再読込に使う。</summary>
    public event EventHandler? FoldersChanged;
}
