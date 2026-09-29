<#
    OCR ファイル管理システム (Web 版) を停止するスクリプト。

    start-web.cmd で起動したサーバー (OcrFileManager.Web) と、
    それを起動した dotnet run のプロセスをまとめて落とす。
#>
[CmdletBinding()]
param([switch]$Quiet)

$ErrorActionPreference = 'Stop'

Write-Host '=== OCR ファイル管理システム (Web 版) の停止 ===' -ForegroundColor Cyan

$servers = @(Get-Process -Name 'OcrFileManager.Web' -ErrorAction SilentlyContinue)

# dotnet run から起動している場合の親プロセス (このリポジトリのものだけを対象にする)
$hosts = @(Get-Process -Name 'dotnet' -ErrorAction SilentlyContinue |
    Where-Object {
        try { $_.Path -and (Get-CimInstance Win32_Process -Filter "ProcessId=$($_.Id)").CommandLine -like '*OcrFileManager.Web*' }
        catch { $false }
    })

$targets = @($servers) + @($hosts) | Sort-Object -Property Id -Unique

if ($targets.Count -eq 0) {
    Write-Host '起動していません。' -ForegroundColor DarkGray
}
else {
    foreach ($process in $targets) {
        try {
            Stop-Process -Id $process.Id -Force -ErrorAction Stop
            Write-Host ("停止しました: {0} (PID {1})" -f $process.ProcessName, $process.Id) -ForegroundColor Green
        }
        catch {
            Write-Host ("停止できませんでした: {0} (PID {1}) — {2}" -f $process.ProcessName, $process.Id, $_.Exception.Message) -ForegroundColor Yellow
        }
    }
}

Start-Sleep -Milliseconds 800

if (Get-Process -Name 'OcrFileManager.Web' -ErrorAction SilentlyContinue) {
    Write-Host '警告: まだ残っているプロセスがあります。' -ForegroundColor Yellow
}
else {
    Write-Host 'ポート 5290 は解放されました。' -ForegroundColor DarkGray
}

if (-not $Quiet) {
    Write-Host ''
    Write-Host 'このウィンドウは 4 秒後に閉じます。' -ForegroundColor DarkGray
    Start-Sleep -Seconds 4
}
