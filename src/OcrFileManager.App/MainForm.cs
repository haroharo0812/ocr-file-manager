using OcrFileManager.App.Views;
using OcrFileManager.Core.Data;

namespace OcrFileManager.App;

/// <summary>
/// メイン画面。タブで機能を分ける。
///   ①ファイル選択 OCR / ②フォルダ一括 OCR / ③履歴と結果 / 管理台帳 / 全文検索 / 設定
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppServices _services;
    private readonly TabControl _tabs = new();
    private readonly StatusStrip _statusStrip = new();
    private readonly ToolStripStatusLabel _dbLabel = new();

    private FileOcrView _fileView = null!;
    private FolderOcrView _folderView = null!;
    private HistoryView _historyView = null!;
    private DocumentsView _documentsView = null!;
    private SearchView _searchView = null!;
    private SettingsView _settingsView = null!;

    private readonly string[] _initialFiles;

    public MainForm(AppServices services, string[]? initialFiles = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _initialFiles = initialFiles ?? [];

        Text = UiHelpers.AppTitle;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1000, 640);
        Size = new Size(1320, 840);
        Font = new Font("Yu Gothic UI", 9F);

        // 実行ファイルに埋め込んだアイコンをタイトルバーとタスクバーにも使う
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (Exception)
        {
            // アイコンが取れなくても起動は続ける
        }

        BuildLayout();
        Shown += async (_, _) => await OnShownAsync();
    }

    private void BuildLayout()
    {
        _fileView = new FileOcrView(_services);
        _folderView = new FolderOcrView(_services);
        _historyView = new HistoryView(_services);
        _documentsView = new DocumentsView(_services);
        _searchView = new SearchView(_services);
        _settingsView = new SettingsView(_services);

        _tabs.Dock = DockStyle.Fill;
        _tabs.Padding = new Point(14, 6);
        AddTab("① ファイル選択 OCR", _fileView);
        AddTab("② フォルダ一括 OCR", _folderView);
        AddTab("③ 履歴と結果", _historyView);
        AddTab("管理台帳", _documentsView);
        AddTab("全文検索", _searchView);
        AddTab("設定", _settingsView);

        _tabs.SelectedIndexChanged += async (_, _) => await OnTabChangedAsync();

        _dbLabel.Spring = true;
        _dbLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusStrip.Items.Add(_dbLabel);
        _statusStrip.Items.Add(new ToolStripStatusLabel
        {
            Text = $"v{typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}",
        });

        _services.SettingsChanged += (_, _) =>
        {
            _fileView.RefreshFromSettings();
            _folderView.RefreshFromSettings();
        };

        _settingsView.FoldersChanged += async (_, _) => await _folderView.ReloadRegisteredAsync();

        Controls.Add(_tabs);
        Controls.Add(_statusStrip);

        // コマンドライン / 「送る」から渡されたファイルを ① タブへ入れておく
        if (_initialFiles.Length > 0) _fileView.AddFiles(_initialFiles);
    }

    private void AddTab(string title, Control view)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(view);
        _tabs.TabPages.Add(page);
    }

    private async Task OnShownAsync()
    {
        var (ok, message) = await _services.Database.TestConnectionAsync();
        _dbLabel.Text = message;

        if (!ok)
        {
            _dbLabel.ForeColor = Color.Firebrick;

            if (UiHelpers.Confirm(this,
                $"データベースに接続できませんでした。{Environment.NewLine}{message}{Environment.NewLine}{Environment.NewLine}" +
                $"接続先: {_services.Database.DataSource} / {_services.Database.DatabaseName}{Environment.NewLine}" +
                "今すぐデータベースを作成しますか？ (SQL Server へ接続できる場合のみ成功します)"))
            {
                await InitializeDatabaseAsync();
            }
            else
            {
                _tabs.SelectedTab = _tabs.TabPages[^1];   // 設定タブへ
            }

            return;
        }

        if (!await _services.Database.SchemaExistsAsync())
        {
            if (UiHelpers.Confirm(this,
                "必要なテーブルが見つかりません。データベースを初期化しますか？"))
            {
                await InitializeDatabaseAsync();
            }
            else
            {
                _tabs.SelectedTab = _tabs.TabPages[^1];
                return;
            }
        }

        await AfterDatabaseReadyAsync();
    }

    private async Task InitializeDatabaseAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var progress = new Progress<string>(text => _dbLabel.Text = text);
            await new DatabaseInitializer(_services.Database).InitializeAsync(progress);

            var (ok, message) = await _services.Database.TestConnectionAsync();
            _dbLabel.Text = message;
            _dbLabel.ForeColor = ok ? SystemColors.ControlText : Color.Firebrick;

            if (ok) await AfterDatabaseReadyAsync();
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "データベースの初期化に失敗しました。設定タブで接続先を確認してください。", ex);
            _tabs.SelectedTab = _tabs.TabPages[^1];
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task AfterDatabaseReadyAsync()
    {
        try
        {
            // 前回アプリが異常終了して「実行中」のまま残った履歴を整える
            var recovered = await _services.Jobs.RecoverStaleJobsAsync();
            if (recovered > 0)
            {
                _dbLabel.Text += $"  (中断された履歴 {recovered} 件を中止として記録しました)";
            }

            await _services.ReloadSettingsAsync();
            _fileView.RefreshFromSettings();
            _folderView.RefreshFromSettings();
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "初期処理に失敗しました。", ex);
        }
    }

    private async Task OnTabChangedAsync()
    {
        try
        {
            switch (_tabs.SelectedIndex)
            {
                case 2:
                    await _historyView.ReloadAsync();
                    break;
                case 3:
                    await _documentsView.ReloadAsync();
                    break;
                case 5:
                    await _settingsView.ReloadAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            UiHelpers.Error(this, "画面の読み込みに失敗しました。", ex);
        }
    }
}
