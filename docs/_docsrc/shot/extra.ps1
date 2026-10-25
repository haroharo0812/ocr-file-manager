param([string]$Exe, [string]$Out)
# 撮影用: 全文検索 (読み取りのみ) と 履歴のジョブログタブを撮る。状態を変えるボタンは押さない。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Ex -Name N -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr h, System.IntPtr hdc, uint f);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int hh, bool r);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Shot($h, $name) {
  $r = New-Object Ex.N+RECT; [Ex.N]::GetWindowRect($h, [ref]$r) | Out-Null
  $b = New-Object System.Drawing.Bitmap(($r.Right - $r.Left), ($r.Bottom - $r.Top)); $g = [System.Drawing.Graphics]::FromImage($b)
  $dc = $g.GetHdc(); [Ex.N]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $g.Dispose()
  $b.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); Write-Host "saved $name"
}
function ByName($root, $name, $type) {
  $c1 = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
  $c2 = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
  $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition($c1, $c2)))
}
$p = Start-Process $Exe -PassThru
try {
  for ($i = 0; $i -lt 60 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh() }
  $h = $p.MainWindowHandle; [Ex.N]::MoveWindow($h, 20, 20, 1400, 900, $true) | Out-Null; Start-Sleep 3
  $main = $AE::FromHandle($h)
  $TI = [System.Windows.Automation.ControlType]::TabItem
  # 全文検索
  (ByName $main '全文検索' $TI).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
  $edits = $main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
  foreach ($e in $edits) { if (-not $e.Current.IsOffscreen) { try { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('請求 合計'); break } catch {} } }
  Start-Sleep -Milliseconds 500
  $btns = $main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, '検索')))
  foreach ($b in $btns) { if (-not $b.Current.IsOffscreen -and $b.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); break } }
  Start-Sleep 12
  Shot $h 'win_05b_全文検索_結果'
  # ③ 履歴と結果 → ジョブログ
  (ByName $main '③ 履歴と結果' $TI).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 3
  $log = ByName $main 'ジョブログ' $TI
  if ($log) { $log.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2; Shot $h 'win_03b_履歴と結果_ジョブログ' }
} finally { if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep 1; if (-not $p.HasExited) { $p.Kill() } } }

