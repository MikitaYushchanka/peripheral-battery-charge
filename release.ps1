# Packs a release from the project sources:
#   release\v<version>\PeripheralBatteryCharge-v<version>.zip  (exe, probe exe, README, LICENSE)
#   release\v<version>\SHA256.txt
# The version is read from AssemblyInformationalVersion in PeripheralBatteryCharge.cs.
# Refuses to run if that version was already packed: bump the version for every release.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$m = [regex]::Match([IO.File]::ReadAllText("$root\PeripheralBatteryCharge.cs"), 'AssemblyInformationalVersion\("([^"]+)"\)')
if (-not $m.Success) { throw 'AssemblyInformationalVersion not found in PeripheralBatteryCharge.cs' }
$ver = $m.Groups[1].Value
$name = "PeripheralBatteryCharge-v$ver"
$out = Join-Path $root "release\v$ver"
if (Test-Path $out) { throw "release\v$ver already exists: bump the version in PeripheralBatteryCharge.cs" }

# build from a clean copy of the sources
$src = Join-Path $out 'src'; $stage = Join-Path $out $name
New-Item -ItemType Directory -Force $src, $stage | Out-Null
Copy-Item (Join-Path $root '*.cs') $src
foreach ($f in 'build.ps1', 'make-icon.ps1', 'app.ico', 'app.manifest', 'README.md', 'LICENSE') { Copy-Item (Join-Path $root $f) $src }
& (Join-Path $src 'build.ps1')
foreach ($f in 'PeripheralBatteryCharge.exe', 'PeripheralBatteryChargeProbe.exe', 'README.md', 'LICENSE') { Copy-Item (Join-Path $src $f) $stage }

# zip (retry: antivirus may briefly lock freshly written exe files)
$zip = Join-Path $out "$name.zip"
for ($i = 1; ; $i++) {
    try { Compress-Archive -Path "$stage\*" -DestinationPath $zip -Force; break }
    catch { if ($i -ge 5) { throw }; Start-Sleep 2 }
}
Remove-Item $src -Recurse -Force

$hashes = foreach ($p in $zip, "$stage\PeripheralBatteryCharge.exe", "$stage\PeripheralBatteryChargeProbe.exe") {
    '{0}  {1}' -f (Get-FileHash $p -Algorithm SHA256).Hash, (Split-Path $p -Leaf)
}
[IO.File]::WriteAllLines((Join-Path $out 'SHA256.txt'), $hashes)
"Release v$ver -> $out"
$hashes
