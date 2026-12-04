# Builds PeripheralBatteryCharge.exe (taskbar label) and PeripheralBatteryChargeProbe.exe (console diagnostics)
# using the C# compiler that ships with Windows (.NET Framework 4.x).
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Get-ChildItem (Join-Path $PSScriptRoot '*.cs') | ForEach-Object FullName
$refs = '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll'
$ico = Join-Path $PSScriptRoot 'app.ico'
if (-not (Test-Path $ico)) { & (Join-Path $PSScriptRoot 'make-icon.ps1') -Kind battery -Out $ico | Out-Null }
$refs += "/win32icon:$ico"
$refs += "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')"  # Win10+ compatibility (layered child window), per-monitor DPI
& $csc /nologo /optimize /target:winexe "/out:$PSScriptRoot\PeripheralBatteryCharge.exe" $refs $src
& $csc /nologo /optimize /target:exe "/out:$PSScriptRoot\PeripheralBatteryChargeProbe.exe" $refs $src
