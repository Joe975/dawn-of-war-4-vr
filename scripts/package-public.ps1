# Build the public player ZIP: player\ plus the shared profile, the plugin and the notices.
# Usage: package-public.ps1 -Plugin <XrStereo.dll> -Destination <new folder>
param([Parameter(Mandatory)][string]$Plugin, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$release = Get-Content -LiteralPath "$repo\player\app\release.json" -Raw | ConvertFrom-Json
if ((Test-Path $Destination) -or (Test-Path "$Destination.zip")) { throw 'Use a new output directory.' }
$name = "DawnOfWar4VR-$($release.version)"
$top = Join-Path $Destination $name
New-Item -ItemType Directory -Path "$top\app" | Out-Null
Copy-Item "$repo\player\DawnOfWar4VR.cmd", "$repo\player\README.txt", "$repo\player\THIRD_PARTY_NOTICES.txt", "$repo\LICENSE" $top
Copy-Item "$repo\player\app\Setup.ps1", "$repo\player\app\Play.ps1", "$repo\player\app\Window.ps1", "$repo\player\app\release.json" "$top\app"
Copy-Item "$repo\installer\Profile.ps1" "$top\app\Profile.ps1"
Copy-Item $Plugin "$top\app\XrStereo.dll"
$files = [ordered]@{}
foreach ($f in Get-ChildItem -LiteralPath $top -Recurse -File) {
    $files[$f.FullName.Substring($top.Length + 1)] = (Get-FileHash -LiteralPath $f.FullName).Hash
}
[IO.File]::WriteAllText("$top\app\files.json", ($files | ConvertTo-Json))
$zip = Join-Path $Destination "$name.zip"
# Not Compress-Archive: on Windows PowerShell 5.1 it writes backslashes into entry names, which
# the ZIP format doesn't allow and some extractors and mod managers turn into odd file names.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -LiteralPath $top -Recurse -File | Sort-Object FullName) {
        $entry = "$name/" + $f.FullName.Substring($top.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
$zipHash = (Get-FileHash -LiteralPath $zip).Hash
"$zip"
"SHA-256 $zipHash  size $((Get-Item $zip).Length)"
