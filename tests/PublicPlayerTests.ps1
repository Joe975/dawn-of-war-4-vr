# Public installer tests against a fake Steam library. Never touches the real game.
# Usage: PublicPlayerTests.ps1 -Package <extracted DawnOfWar4VR-x.y.z folder> -Scratch <new folder>
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Scratch)
$ErrorActionPreference = 'Stop'
if (Test-Path $Scratch) { throw 'Use a fresh scratch path' }
$app = "$Package\app"
. "$app\Setup.ps1"
. "$app\Profile.ps1"
$checks = 0
function Assert-True($Value, $Reason) { if (!$Value) { throw "FAIL: $Reason" }; $script:checks++ }
function Assert-Throws([scriptblock]$Block, $Reason) {
    $threw = $false; try { & $Block } catch { $threw = $true }; Assert-True $threw $Reason
}
function Put([string]$Path, [byte[]]$Bytes) { New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null; [IO.File]::WriteAllBytes($Path, $Bytes) }
function Text([string]$Path, [string]$Value) { Put $Path ([Text.Encoding]::UTF8.GetBytes($Value)) }

# Fake Steam with the game in a second library.
$steam = "$Scratch\Steam"; $lib = "$Scratch\Library"; $root = "$lib\steamapps\common\DoW4"
Text "$steam\steamapps\libraryfolders.vdf" ("`"libraryfolders`"`n{`n `"0`" { `"path`" `"" + $steam.Replace('\', '\\') + "`" }`n `"1`" { `"path`" `"" + $lib.Replace('\', '\\') + "`" }`n}")
Text "$lib\steamapps\appmanifest_2272360.acf" "`"AppState`"`n{`n `"appid`" `"2272360`"`n `"installdir`" `"DoW4`"`n}"
foreach ($f in 'DawnOfWar4\DawnOfWar4.exe', 'DawnOfWar4\GameAssembly.dll', 'DawnOfWar4\UnityPlayer.dll',
    'DawnOfWar4\DawnOfWar4_Data\il2cpp_data\Metadata\global-metadata.dat', 'DawnOfWar4\D3D12\d3d.dll',
    'Addressables\pack.bundle', 'Lang\en.txt', 'biomes\b.dat', 'Config\config.dat', 'flags.bin', 'version.txt') {
    Text "$root\$f" "fixture $f"
}
$sentinels = 'Addressables\pack.bundle', 'DawnOfWar4\DawnOfWar4_Data\il2cpp_data\Metadata\global-metadata.dat', 'Lang\en.txt', 'DawnOfWar4\D3D12\d3d.dll'

# Fake BepInEx zip whose reader holds the limit once.
$limit = [byte[]](0x20, 0, 0, 0x0C, 0); $raised = [byte[]](0x20, 0, 0, 0x10, 0)
$reader = [byte[]](1..64) + $limit + [byte[]](65..128)
$patched = [byte[]](1..64) + $raised + [byte[]](65..128)
$bx = "$Scratch\bx"
Put "$bx\BepInEx\core\LibCpp2IL.dll" $reader
Text "$bx\winhttp.dll" 'doorstop'
Text "$bx\doorstop_config.ini" '[General]'
Text "$bx\dotnet\runtime.dll" 'runtime'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($bx, "$Scratch\bep.zip")
function Hash([byte[]]$b) { [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($b)).Replace('-', '') }

$release = Read-Release $app
$fake = $release | ConvertTo-Json -Depth 5 | ConvertFrom-Json
$fake.games = @([pscustomobject]@{ build = 1234; exe = (Get-Sha256 "$root\DawnOfWar4\DawnOfWar4.exe")
    assembly = (Get-Sha256 "$root\DawnOfWar4\GameAssembly.dll")
    metadata = (Get-Sha256 "$root\DawnOfWar4\DawnOfWar4_Data\il2cpp_data\Metadata\global-metadata.dat") })
$fake.bepinex.sha256 = Get-Sha256 "$Scratch\bep.zip"
$fake.readerPatch.input = Hash $reader
$fake.readerPatch.output = Hash $patched

# Shipped pins agree with the plugin's own build table.
$gameBuild = Get-Content "$PSScriptRoot\..\src\XrStereo\GameBuild.cs" -Raw -ErrorAction SilentlyContinue
if ($gameBuild) {
    $pluginSource = Get-Content "$PSScriptRoot\..\src\XrStereo\XrStereo.cs" -Raw
    Assert-True ($pluginSource.Contains(('[BepInPlugin(PluginId, "Dawn of War IV XR Stereo", "{0}")]' -f $release.version))) 'installer version matches the plugin'
    Assert-True ($gameBuild.Contains($release.games[0].exe) -and $gameBuild.Contains($release.games[0].assembly) -and
        $gameBuild.Contains($release.games[0].metadata)) 'release.json pins match GameBuild.cs'
}
Assert-True ([Convert]::ToBase64String((ConvertFrom-HexBytes $release.readerPatch.find)) -eq [Convert]::ToBase64String($limit) -and
    [Convert]::ToBase64String((ConvertFrom-HexBytes $release.readerPatch.replace)) -eq [Convert]::ToBase64String($raised)) 'reader patch raises 0xC0000 to 0x100000'
Assert-True ($release.readerPatch.find -match '^[0-9A-F]{2}( [0-9A-F]{2})*$' -and $release.readerPatch.about -match 'ldc\.i4') 'reader patch is readable hex with a note'
Assert-True ((ConvertFrom-HexBytes '0a0B ff').Length -eq 3 -and (ConvertFrom-HexBytes '').Length -eq 0) 'hex parser takes spaces and either case'
Assert-Throws { ConvertFrom-HexBytes '20 0' } 'odd hex digits are refused'
Assert-Throws { ConvertFrom-HexBytes 'IAAADAA=' } 'Base64 is refused'

# Launch path: no hidden windows, no execution policy bypass, no Base64 decoding in the package.
foreach ($f in Get-ChildItem -LiteralPath $Package -Recurse -File -Include *.cmd, *.ps1, *.json) {
    $text = [IO.File]::ReadAllText($f.FullName)
    foreach ($flagged in 'Bypass', 'WindowStyle Hidden', 'FromBase64String') {
        Assert-True ($text -notmatch [regex]::Escape($flagged)) "$($f.Name) has no $flagged"
    }
}
$launcher = [IO.File]::ReadAllText("$Package\DawnOfWar4VR.cmd")
Assert-True ($launcher -match 'ExecutionPolicy RemoteSigned' -and $launcher -match 'Unblock-File' -and $launcher -match 'start "[^"]+" powershell') 'launcher unblocks its own files, uses RemoteSigned and stays visible'
# start /min hands the minimised show state to the installer form, which then paints blank (2026-12-18).
Assert-True ($launcher -notmatch '(?m)^\s*start\b[^\r\n]*\s/min\b') 'launcher does not start the installer minimised'
Assert-True ([IO.File]::ReadAllText("$app\Window.ps1") -match "WindowStyle Minimized") 'play session console is minimised, not hidden'

Assert-True ((Find-Game $steam) -eq [IO.Path]::GetFullPath($root)) 'finds the game through libraryfolders.vdf'
Assert-True ($null -eq (Find-Game "$Scratch\NoSteam")) 'no Steam, no game'
Assert-True ((Get-GameBuild $root $fake) -eq 1234) 'supported build'
Assert-True ((Get-GameBuild $root $release) -eq 0) 'fixture is not the real build'

Text "$Scratch\SteamVR\steamxr_win64.json" '{}'
Text "$Scratch\SteamVR\bin\win64\openxr_loader.dll" 'loader'
Text "$Scratch\Other\oculus_openxr_64.json" '{}'
$xr = Get-OpenXrLoader "$Scratch\SteamVR\steamxr_win64.json"
Assert-True ($xr.Ok -and $xr.Loader -like '*SteamVR\bin\win64\openxr_loader.dll') 'SteamVR runtime gives its loader'
Assert-True (!(Get-OpenXrLoader "$Scratch\Other\oculus_openxr_64.json").Ok) 'another runtime is refused with a fix'
Assert-True (!(Get-OpenXrLoader "$Scratch\missing.json").Ok) 'missing runtime is refused'

$zip = Get-BepInEx "$Scratch\cache" $fake { param($url, $to) Copy-Item "$Scratch\bep.zip" $to }
Assert-True ((Get-Sha256 $zip) -eq $fake.bepinex.sha256) 'download is kept only when the hash matches'
$bad = $fake | ConvertTo-Json -Depth 5 | ConvertFrom-Json; $bad.bepinex.sha256 = '00'; $bad.bepinex.file = 'other.zip'
Assert-Throws { Get-BepInEx "$Scratch\cache" $bad { param($url, $to) Copy-Item "$Scratch\bep.zip" $to } } 'hash mismatch refuses the download'
Assert-True (!(Test-Path "$Scratch\cache\other.zip") -and !(Test-Path "$Scratch\cache\other.zip.part")) 'refused download leaves nothing'

Put "$Scratch\twice.dll" ($reader + $limit)
$twice = $fake.readerPatch | ConvertTo-Json | ConvertFrom-Json; $twice.input = Get-Sha256 "$Scratch\twice.dll"
Assert-Throws { Set-ReaderLimit "$Scratch\twice.dll" $twice } 'two limits are refused'
Assert-Throws { Set-ReaderLimit "$bx\winhttp.dll" $fake.readerPatch } 'an unexpected reader is refused'

$copy = "$Scratch\State\game"
Assert-Throws { Install-VrCopy $root "$root\Inside" $zip $fake } 'the copy cannot live inside the Steam folder'
Text "$Scratch\Busy\other.txt" 'not ours'
Assert-Throws { Install-VrCopy $root "$Scratch\Busy" $zip $fake } 'a folder holding other files is refused'
Install-VrCopy $root $copy $zip $fake
foreach ($link in 'Addressables', 'Lang', 'biomes', 'DawnOfWar4\DawnOfWar4_Data', 'DawnOfWar4\D3D12') {
    Assert-True ((Get-Item "$copy\$link" -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) "$link is a link to Steam"
}
Assert-True (!((Get-Item "$copy\Config" -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -and (Test-Path "$copy\Config\config.dat")) 'Config is copied'
Assert-True ((Get-Sha256 "$copy\DawnOfWar4\BepInEx\core\LibCpp2IL.dll") -eq $fake.readerPatch.output) 'reader limit raised in the copy'
Assert-True ((Get-Sha256 "$bx\BepInEx\core\LibCpp2IL.dll") -eq $fake.readerPatch.input) 'source reader untouched'
Assert-True ((Get-Content "$copy\DawnOfWar4\BepInEx\config\BepInEx.cfg" -Raw) -match 'ScanMethodRefs = false') 'BepInEx settings written'
Assert-True (Test-VrCopyCurrent $copy) 'fresh copy is current'
Assert-True ((Read-VrCopy $copy).build -eq 1234) 'records the build'
$beforeSteam = @{}; foreach ($f in Get-ChildItem $root -Recurse -File) { $beforeSteam[$f.FullName] = Get-Sha256 $f.FullName }

$config = "$copy\DawnOfWar4\BepInEx\config"
Text "$config\local.dow4vr.xr-stereo.dashboard.json" '{"layout":2}'
Text "$config\local.dow4vr.xr-stereo.cfg" "[Motion]`r`nViewRadius = 14"
Text "$config\obsolete.cfg" 'other'
Install-VrCopy $root $copy $zip $fake
Assert-True (Test-VrCopyCurrent $copy) 'update reinstalls in place'
Assert-True ((Test-Path "$config\local.dow4vr.xr-stereo.dashboard.json") -and
    [IO.File]::ReadAllText("$config\local.dow4vr.xr-stereo.dashboard.json") -eq '{"layout":2}') 'update preserves dashboard'
Assert-True ([IO.File]::ReadAllText("$config\local.dow4vr.xr-stereo.cfg") -eq "[Motion]`r`nViewRadius = 14") 'update preserves mod config'
Assert-True (!(Test-Path "$config\obsolete.cfg")) 'update only restores mod settings'

Text "$root\DawnOfWar4\GameAssembly.dll" 'game updated'
Assert-True (!(Test-VrCopyCurrent $copy)) 'a Steam update makes the copy stale'
Assert-True ((Get-GameBuild $root $fake) -eq 0) 'and the new build is unsupported'
$prior = Get-Sha256 "$copy\DawnOfWar4\GameAssembly.dll"
Assert-Throws { Install-VrCopy $root $copy $zip $fake } 'patch between preflight and update is refused'
Assert-True ((Get-Sha256 "$copy\DawnOfWar4\GameAssembly.dll") -eq $prior) 'refused update leaves installed copy intact'
Text "$root\DawnOfWar4\GameAssembly.dll" 'fixture DawnOfWar4\GameAssembly.dll'
$beforeSteam["$root\DawnOfWar4\GameAssembly.dll"] = Get-Sha256 "$root\DawnOfWar4\GameAssembly.dll"

# Session: leftover plugin from a crash is removed by the next check.
New-Item -ItemType Directory -Force "$Scratch\State" | Out-Null
[IO.File]::WriteAllText("$Scratch\State\options.json", (@{ root = $root; copy = $copy; mode = 'Smooth'; speed = 90; scale = 50 } | ConvertTo-Json))
Text "$copy\DawnOfWar4\BepInEx\plugins\XrStereo.dll" 'left over'
Text "$Scratch\State\session.lock" 'crash'
$env:DOW4VR_OPENXR_JSON = "$Scratch\SteamVR\steamxr_win64.json"
$playError = $null
try { & "$app\Play.ps1" -CheckOnly -State "$Scratch\State" } catch { $playError = $_.Exception.Message }
Assert-True (!(Test-Path "$copy\DawnOfWar4\BepInEx\plugins\XrStereo.dll") -and !(Test-Path "$Scratch\State\session.lock")) 'crash leftovers removed before launch'
Assert-True ($playError -like '*not support*') "real-build check refuses the fixture game: $playError"

$profile = New-PlayerConfig '' Smooth 90 50 @{ OpenXR = @{ LoaderPath = 'C:/SteamVR/bin/win64/openxr_loader.dll' } }
Assert-True (($profile -split '\r?\n') -contains 'LoaderPath = C:/SteamVR/bin/win64/openxr_loader.dll') 'loader path written to the plugin config'
Assert-True (($profile -split '\r?\n') -contains 'HeadsetOnly = true') 'motion controls render headset-only'
foreach ($line in 'TerrainPixelError = 50', 'TerrainMaxLod = 2', 'OutlineMode = ', 'UiEyeCanvas = Skip', 'UiThrottleStride = 2', 'UiThrottleBoostSeconds = 0.35') {
    Assert-True (($profile -split '\r?\n') -contains $line) "motion profile enables $line"
}
$kbProfile = New-PlayerConfig '' KeyboardMouse 90 50
foreach ($line in 'TerrainPixelError = 50', 'TerrainMaxLod = 2', 'UiEyeCanvas = Skip', 'UiThrottleStride = 0') {
    Assert-True (($kbProfile -split '\r?\n') -contains $line) "camera-only profile sets $line"
}
foreach ($mode in 'Smooth','Snap','KeyboardMouse') {
    $profile = New-PlayerConfig "[Diagnostics]`r`nRecordHands = true" $mode 90 50
    Assert-True (($profile -split '\r?\n') -contains 'RecordHands = false') "controller recording off in $mode"
}

# Window: steps with the fake library, and defaults.
$env:DOW4VR_STEAM_PATH = $steam
$smoke = & "$app\Window.ps1" -Smoke -State "$Scratch\WindowState"
Assert-True ($smoke -contains 'steps found True runtime True build 0 installed False') "window steps: $smoke"
Assert-True ($smoke -contains 'default mode Smooth camera-only False') "window defaults: $smoke"
Assert-True ($smoke -contains 'toggled mode KeyboardMouse turn False speed False') "camera-only toggle: $smoke"
Assert-True ($smoke -contains 'PASS window') 'window smoke'
Remove-Item Env:DOW4VR_STEAM_PATH, Env:DOW4VR_OPENXR_JSON

Remove-VrCopy $copy
Assert-True (!(Test-Path $copy)) 'uninstall removes the copy'
foreach ($k in $beforeSteam.Keys) { Assert-True ((Test-Path $k) -and (Get-Sha256 $k) -eq $beforeSteam[$k]) "Steam file intact: $k" }
Assert-Throws { Remove-VrCopy "$Scratch\Busy" } 'uninstall refuses a folder it did not make'
Assert-True (Test-Path "$Scratch\Busy\other.txt") 'and leaves it alone'
"PASS $checks public installer checks"
