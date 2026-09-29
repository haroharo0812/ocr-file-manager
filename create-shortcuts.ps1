<#
    デスクトップにショートカットを作成する。

      1. OCR ファイル管理システム            … デスクトップ版 (WinForms)
      2. OCR ファイル管理システム Web版 起動  … ブラウザ版のサーバーを起動し、既定のブラウザで開く
      3. OCR ファイル管理システム Web版 停止  … 起動中のサーバーを落とす

    使い方
      .\create-shortcuts.ps1                      Release ビルドを対象に作成
      .\create-shortcuts.ps1 -Configuration Debug Debug ビルドを対象に作成
      .\create-shortcuts.ps1 -Remove              作成したショートカットを削除
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$desktop = [Environment]::GetFolderPath('Desktop')
$tfm = 'net10.0-windows10.0.19041.0'

# Release はソリューション経由で x64 サブフォルダに出る
$appExe = Join-Path $root "src\OcrFileManager.App\bin\x64\$Configuration\$tfm\win-x64\OcrFileManager.exe"
if (-not (Test-Path $appExe)) {
    $appExe = Join-Path $root "src\OcrFileManager.App\bin\$Configuration\$tfm\win-x64\OcrFileManager.exe"
}

$items = @(
    @{
        Name        = 'OCR ファイル管理システム.lnk'
        Target      = $appExe
        WorkingDir  = (Split-Path $appExe -Parent)
        Icon        = Join-Path $root 'assets\ocr-app.ico'
        Description = 'OCR ファイル管理システム (デスクトップ版)'
    },
    @{
        Name        = 'OCR ファイル管理システム Web版 起動.lnk'
        Target      = Join-Path $root 'start-web.cmd'
        WorkingDir  = $root
        Icon        = Join-Path $root 'assets\ocr-web-start.ico'
        Description = 'OCR ファイル管理システム Web 版を起動して既定のブラウザで開く (http://localhost:5290/)'
    },
    @{
        Name        = 'OCR ファイル管理システム Web版 停止.lnk'
        Target      = Join-Path $root 'stop-web.cmd'
        WorkingDir  = $root
        Icon        = Join-Path $root 'assets\ocr-web-stop.ico'
        Description = 'OCR ファイル管理システム Web 版のサーバーを停止する'
    }
)

if ($Remove) {
    foreach ($item in $items) {
        $path = Join-Path $desktop $item.Name
        if (Test-Path $path) {
            Remove-Item $path -Force
            Write-Host "削除: $($item.Name)" -ForegroundColor Yellow
        }
    }
    return
}

$shell = New-Object -ComObject WScript.Shell

foreach ($item in $items) {
    if (-not (Test-Path $item.Target)) {
        Write-Host "見つからないためスキップ: $($item.Target)" -ForegroundColor Yellow
        continue
    }

    $path = Join-Path $desktop $item.Name
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $item.Target
    $shortcut.WorkingDirectory = $item.WorkingDir
    $shortcut.Description = $item.Description
    if (Test-Path $item.Icon) { $shortcut.IconLocation = "$($item.Icon),0" }
    $shortcut.WindowStyle = 1
    $shortcut.Save()

    Write-Host "作成: $($item.Name)" -ForegroundColor Green
    Write-Host "      → $($item.Target)" -ForegroundColor DarkGray
}

[void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell)

# エクスプローラーにアイコンの更新を知らせる
Add-Type -Namespace Win32 -Name Shell -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr item1, System.IntPtr item2);
'@
[Win32.Shell]::SHChangeNotify(0x8000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host ''
Write-Host "デスクトップ: $desktop" -ForegroundColor Cyan
