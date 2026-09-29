@echo off
rem OCR ファイル管理システム (Web 版) を起動します。ダブルクリックで実行できます。
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-web.ps1" %*
endlocal
