@echo off
rem OCR ファイル管理システム (Web 版) を停止します。ダブルクリックで実行できます。
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-web.ps1" %*
endlocal
