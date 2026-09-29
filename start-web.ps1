<#
    OCR ファイル管理システム (Web 版) を、この端末で起動するスクリプト。

    やること
      1. web/ の依存関係が無ければ npm install
      2. 画面 (React) をビルドして src/OcrFileManager.Web/wwwroot へ出力
      3. ASP.NET Core を起動し、既定のブラウザで開く

    画面 (React) のビルドは、web\src などのソースが出力より新しいときだけ行う。

    使い方
      .\start-web.ps1              通常起動（必要なときだけ画面をビルド）
      .\start-web.ps1 -Force       画面を必ずビルドし直す
      .\start-web.ps1 -SkipBuild   画面のビルドを省く
      .\start-web.ps1 -Port 5300   ポートを変える
      .\start-web.ps1 -NoOpen      ブラウザを自動で開かない
#>
[CmdletBinding()]
param(
    [int]$Port = 0,
    [switch]$SkipBuild,
    [switch]$Force,
    [switch]$NoOpen,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Write-Host '=== OCR ファイル管理システム (Web 版) ===' -ForegroundColor Cyan

# ---- 画面 (React) のビルドが要るかどうか ----
function Test-WebBuildNeeded {
    $output = Join-Path $root 'src\OcrFileManager.Web\wwwroot\index.html'
    if (-not (Test-Path $output)) { return $true }

    $builtAt = (Get-Item $output).LastWriteTimeUtc
    $sources = @()
    $sources += Get-ChildItem (Join-Path $root 'web\src') -Recurse -File -ErrorAction SilentlyContinue
    foreach ($name in 'index.html', 'vite.config.ts', 'package.json', 'tsconfig.app.json') {
        $path = Join-Path $root "web\$name"
        if (Test-Path $path) { $sources += Get-Item $path }
    }

    foreach ($file in $sources) {
        if ($file.LastWriteTimeUtc -gt $builtAt) { return $true }
    }

    return $false
}

if ($SkipBuild) {
    Write-Host '[1-2/3] -SkipBuild が指定されたため、画面のビルドを省略します。' -ForegroundColor DarkGray
}
elseif (-not $Force -and -not (Test-WebBuildNeeded)) {
    Write-Host '[1-2/3] 画面は最新です。ビルドを省略します。' -ForegroundColor DarkGray
}
else {
    if (-not (Test-Path (Join-Path $root 'web\node_modules'))) {
        Write-Host '[1/3] npm install を実行します (初回のみ)...' -ForegroundColor Yellow
        Push-Location (Join-Path $root 'web')
        try { npm install } finally { Pop-Location }
    }
    else {
        Write-Host '[1/3] 依存関係は導入済みです。' -ForegroundColor DarkGray
    }

    Write-Host '[2/3] 画面 (React) をビルドします...' -ForegroundColor Yellow
    Push-Location (Join-Path $root 'web')
    try { npm run build } finally { Pop-Location }
}

Write-Host '[3/3] サーバーを起動します...' -ForegroundColor Yellow

$arguments = @('run', '--project', 'src/OcrFileManager.Web/OcrFileManager.Web.csproj', '-c', $Configuration, '--')
if ($Port -gt 0) { $arguments += @('--port', "$Port") }
if (-not $NoOpen) { $arguments += '--open' }

Write-Host ''
Write-Host '  終了するには Ctrl+C を押してください。' -ForegroundColor DarkGray
Write-Host ''

& dotnet @arguments
