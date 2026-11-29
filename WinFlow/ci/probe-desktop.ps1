# Feasibility probe: is there an interactive desktop with Explorer where
# synthetic input works? Writes a report and a screenshot.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
$out = Join-Path $env:RUNNER_TEMP 'probe'
New-Item -ItemType Directory -Force $out | Out-Null
"OS: $((Get-CimInstance Win32_OperatingSystem).Caption) $((Get-CimInstance Win32_OperatingSystem).Version)" | Tee-Object "$out\report.txt"
"Session: $((Get-Process -Id $PID).SessionId)  User: $env:USERNAME" | Tee-Object -Append "$out\report.txt"
"Interactive: $([Environment]::UserInteractive)" | Tee-Object -Append "$out\report.txt"
"Explorer processes: $((Get-Process explorer -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Id)/s$($_.SessionId)" }) -join ', ')" | Tee-Object -Append "$out\report.txt"
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
"Screen: $($b.Width)x$($b.Height)" | Tee-Object -Append "$out\report.txt"
$dir = Join-Path $env:RUNNER_TEMP 'wfprobe'
New-Item -ItemType Directory -Force $dir | Out-Null
Set-Content "$dir\hello.txt" 'hello'
Start-Process explorer.exe $dir
Start-Sleep 4
$root = [System.Windows.Automation.AutomationElement]::RootElement
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'hello.txt')
$item = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
"UIA hello.txt found: $($item -ne $null)" | Tee-Object -Append "$out\report.txt"
if ($item) { "  rect: $($item.Current.BoundingRectangle)" | Tee-Object -Append "$out\report.txt" }
# Synthetic input check: move the cursor and read it back.
[System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(200, 200)
Start-Sleep -Milliseconds 200
"Cursor after set: $([System.Windows.Forms.Cursor]::Position)" | Tee-Object -Append "$out\report.txt"
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
try { $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size); "Screenshot: ok" | Tee-Object -Append "$out\report.txt" } catch { "Screenshot failed: $_" | Tee-Object -Append "$out\report.txt" }
$bmp.Save("$out\screen.png")
