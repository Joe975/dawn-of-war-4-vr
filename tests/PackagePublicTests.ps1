# Package script tests: builds a public package from a stand-in plugin and checks the ZIP itself.
# Usage: PackagePublicTests.ps1 -Scratch <new folder>
param([Parameter(Mandatory)][string]$Scratch)
$ErrorActionPreference = 'Stop'
if (Test-Path $Scratch) { throw 'Use a fresh scratch path' }
$checks = 0
function Assert-True($Value, $Reason) { if (!$Value) { throw "FAIL: $Reason" }; $script:checks++ }
$repo = Split-Path -Parent $PSScriptRoot
$release = Get-Content -LiteralPath "$repo\player\app\release.json" -Raw | ConvertFrom-Json
$name = "DawnOfWar4VR-$($release.version)"

New-Item -ItemType Directory -Path $Scratch | Out-Null
$plugin = "$Scratch\XrStereo.dll"
[IO.File]::WriteAllBytes($plugin, [byte[]](1..200))
$out = "$Scratch\out"
$report = & "$repo\scripts\package-public.ps1" -Plugin $plugin -Destination $out
$zip = "$out\$name.zip"
Assert-True (Test-Path -LiteralPath $zip) "package script writes $name.zip"
Assert-True (($report -join "`n") -match [regex]::Escape((Get-FileHash -LiteralPath $zip).Hash)) 'reports the ZIP hash'

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try { $entries = @($archive.Entries | ForEach-Object { $_.FullName }) } finally { $archive.Dispose() }
Assert-True ($entries.Count -gt 0) 'ZIP has entries'
foreach ($e in $entries) {
    Assert-True (!$e.Contains('\')) "entry uses forward slashes: $e"
    Assert-True ($e.StartsWith("$name/")) "entry is inside the $name folder: $e"
    Assert-True ($e -notmatch '\.(zip|7z|rar)$') "no nested archive: $e"
}
$expected = 'DawnOfWar4VR.cmd', 'LICENSE', 'README.txt', 'THIRD_PARTY_NOTICES.txt', 'app/files.json', 'app/Play.ps1',
    'app/Profile.ps1', 'app/release.json', 'app/Setup.ps1', 'app/Window.ps1', 'app/XrStereo.dll'
$got = $entries | ForEach-Object { $_.Substring($name.Length + 1) }
Assert-True ((Compare-Object $expected $got | Measure-Object).Count -eq 0) "ZIP holds exactly the player files: $($got -join ', ')"

# Extracted files match the hashes the package recorded.
[IO.Compression.ZipFile]::ExtractToDirectory($zip, "$Scratch\x")
$top = "$Scratch\x\$name"
$recorded = Get-Content -LiteralPath "$top\app\files.json" -Raw | ConvertFrom-Json
foreach ($p in $recorded.PSObject.Properties) {
    Assert-True ((Get-FileHash -LiteralPath (Join-Path $top $p.Name)).Hash -eq $p.Value) "extracted $($p.Name) matches files.json"
}
Assert-True ((Get-FileHash -LiteralPath "$top\app\XrStereo.dll").Hash -eq (Get-FileHash -LiteralPath $plugin).Hash) 'plugin is the one given'
"PASS $checks package checks"
