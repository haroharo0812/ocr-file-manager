using System.Diagnostics;
using OcrFileManager.Core.Services;

namespace OcrFileManager.App;

/// <summary>画面共通の小物。</summary>
internal static class UiHelpers
{
    public const string AppTitle = "OCR ファイル管理システム";

    public static void Error(IWin32Window? owner, string message, Exception? ex = null)
    {
        var text = ex is null ? message : $"{message}{Environment.NewLine}{Environment.NewLine}{OcrJobService.Flatten(ex)}";
        MessageBox.Show(owner, text, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    public static void Info(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static bool Confirm(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, AppTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    /// <summary>エクスプローラーで対象を選択した状態で開く。</summary>
    public static void RevealInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        else if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
    }

    /// <summary>関連付けられたアプリでファイルを開く。</summary>
    public static void OpenWithShell(string path)
    {
        if (!File.Exists(path)) return;
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:F1} MB",
        _ => $"{bytes / 1024.0 / 1024.0 / 1024.0:F2} GB",
    };

    /// <summary>標準的な見た目の DataGridView を作る。</summary>
    public static DataGridView CreateGrid(bool multiSelect = true)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            AutoGenerateColumns = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = multiSelect,
            RowHeadersVisible = false,
            BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 28,
            EnableHeadersVisualStyles = false,
        };

        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(240, 242, 245);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Yu Gothic UI", 9F, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 250, 251);
        grid.RowTemplate.Height = 24;
        return grid;
    }

    public static DataGridViewTextBoxColumn Column(
        string dataProperty,
        string header,
        int width,
        DataGridViewContentAlignment align = DataGridViewContentAlignment.MiddleLeft,
        string? format = null)
    {
        var column = new DataGridViewTextBoxColumn
        {
            DataPropertyName = dataProperty,
            Name = dataProperty,
            HeaderText = header,
            Width = width,
            SortMode = DataGridViewColumnSortMode.Automatic,
        };

        column.DefaultCellStyle.Alignment = align;
        if (format is not null) column.DefaultCellStyle.Format = format;
        return column;
    }

    /// <summary>状態名に応じて行へ色を付ける。</summary>
    public static void PaintStatus(DataGridView grid, string statusColumnName)
    {
        grid.CellFormatting += (s, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
            var row = grid.Rows[e.RowIndex];
            var cell = row.Cells[statusColumnName];
            var status = cell.Value?.ToString() ?? "";

            var color = status switch
            {
                "失敗" => Color.FromArgb(255, 235, 238),
                "スキップ" => Color.FromArgb(255, 249, 226),
                "中止" => Color.FromArgb(255, 243, 224),
                "実行中" => Color.FromArgb(232, 245, 253),
                _ => Color.Empty,
            };

            if (color != Color.Empty)
            {
                row.DefaultCellStyle.BackColor = color;
            }
        };
    }

    /// <summary>ラベル付きの入力行を作る補助。</summary>
    public static Label MakeLabel(string text, int width = 150) => new()
    {
        Text = text,
        AutoSize = false,
        Width = width,
        TextAlign = ContentAlignment.MiddleLeft,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 6, 3, 3),
    };

    public static Button MakeButton(string text, int width = 120) => new()
    {
        Text = text,
        Width = width,
        Height = 30,
        AutoSize = false,
        Margin = new Padding(3, 3, 3, 3),
        UseVisualStyleBackColor = true,
    };
}
