# Dawn of War IV VR player setup. Builds a separate VR copy of the game from the player's own
# Steam install and never writes to the Steam folder. Functions only; Window.ps1 and Play.ps1 call them.
$ErrorActionPreference = 'Stop'
$AppId = '2272360'

function Read-Release([string]$App) { Get-Content -LiteralPath "$App\release.json" -Raw | ConvertFrom-Json }

function Get-Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

# Steam library folders from libraryfolders.vdf, then the one holding the game's app manifest.
function Find-Game([string]$SteamPath) {
    if (!$SteamPath) {
        $SteamPath = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    }
    if (!$SteamPath) { return $null }
    $libraries = @($SteamPath)
    $vdf = Join-Path $SteamPath 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]+)"')) {
            $libraries += $m.Groups[1].Value -replace '\\\\', '\'
        }
    }
    foreach ($library in ($libraries | Select-Object -Unique)) {
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (!(Test-Path -LiteralPath $manifest)) { continue }
        $dir = [regex]::Match([IO.File]::ReadAllText($manifest), '"installdir"\s+"([^"]+)"').Groups[1].Value
        $root = Join-Path $library "steamapps\common\$dir"
        if (Test-GameRoot $root) { return [IO.Path]::GetFullPath($root) }
    }
    return $null
}

function Test-GameRoot([string]$Root) {
    $Root -and (Test-Path -LiteralPath (Join-Path $Root 'DawnOfWar4\DawnOfWar4.exe')) -and
        (Test-Path -LiteralPath (Join-Path $Root 'DawnOfWar4\DawnOfWar4_Data'))
}

# The three files XrStereo pins (GameBuild.cs). Returns the supported build number or 0.
function Get-GameBuild([string]$Root, $Release) {
    $exe = Join-Path $Root 'DawnOfWar4'
    $files = @{ exe = 'DawnOfWar4.exe'; assembly = 'GameAssembly.dll'
        metadata = 'DawnOfWar4_Data\il2cpp_data\Metadata\global-metadata.dat' }
    foreach ($build in $Release.games) {
        $ok = $true
        foreach ($key in $files.Keys) {
            $path = Join-Path $exe $files[$key]
            if (!(Test-Path -LiteralPath $path) -or (Get-Sha256 $path) -ne $build.$key) { $ok = $false; break }
        }
        if ($ok) { return [int]$build.build }
    }
    return 0
}

# SteamVR must be the active OpenXR runtime. The plugin loads SteamVR's own OpenXR loader.
function Get-OpenXrLoader([string]$RuntimeJson) {
    if (!$RuntimeJson) {
        $RuntimeJson = (Get-ItemProperty -Path 'HKLM:\SOFTWARE\Khronos\OpenXR\1' -Name ActiveRuntime -ErrorAction SilentlyContinue).ActiveRuntime
    }
    if (!$RuntimeJson -or !(Test-Path -LiteralPath $RuntimeJson)) { return @{ Ok = $false; Why = 'No OpenXR runtime is set. Open SteamVR settings and make SteamVR the OpenXR runtime.' } }
    if ((Split-Path -Leaf $RuntimeJson) -notlike 'steamxr*') { return @{ Ok = $false; Why = "The OpenXR runtime is $RuntimeJson. Make SteamVR the OpenXR runtime in SteamVR settings." } }
    $loader = Join-Path (Split-Path -Parent $RuntimeJson) 'bin\win64\openxr_loader.dll'
    if (!(Test-Path -LiteralPath $loader)) { return @{ Ok = $false; Why = "SteamVR is missing $loader. Repair SteamVR in Steam." } }
    return @{ Ok = $true; Loader = $loader }
}

# BepInEx be.793 downloaded once into the cache and checked against its pinned hash.
function Get-BepInEx([string]$Cache, $Release, [scriptblock]$Download) {
    $zip = Join-Path $Cache $Release.bepinex.file
    if ((Test-Path -LiteralPath $zip) -and (Get-Sha256 $zip) -eq $Release.bepinex.sha256) { return $zip }
    New-Item -ItemType Directory -Force -Path $Cache | Out-Null
    $part = "$zip.part"
    if ($Download) { & $Download $Release.bepinex.url $part }
    else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        (New-Object Net.WebClient).DownloadFile($Release.bepinex.url, $part)
    }
    if ((Get-Sha256 $part) -ne $Release.bepinex.sha256) { Remove-Item -LiteralPath $part; throw 'BepInEx download did not match its pinned hash. Try again later.' }
    Move-Item -LiteralPath $part -Destination $zip -Force
    return $zip
}

# "20 00 00 0C 00" to bytes. Spaces are optional; anything but hex digit pairs is refused.
function ConvertFrom-HexBytes([string]$Hex) {
    $digits = $Hex -replace '\s', ''
    if ($digits -notmatch '^([0-9A-Fa-f]{2})*$') { throw "Not hex bytes: $Hex" }
    $bytes = [Collections.Generic.List[byte]]::new()
    for ($i = 0; $i -lt $digits.Length; $i += 2) { $bytes.Add([Convert]::ToByte($digits.Substring($i, 2), 16)) }
    return ,$bytes.ToArray()
}

# The stock LibCpp2IL reader caps a registration count below what this game's metadata needs.
# Raise that one ldc.i4 constant. Input and output are pinned; anything else is refused.
function Set-ReaderLimit([string]$Dll, $Patch) {
    $hash = Get-Sha256 $Dll
    if ($hash -eq $Patch.output) { return }
    if ($hash -ne $Patch.input) { throw 'BepInEx metadata reader is not the expected be.793 file.' }
    $bytes = [IO.File]::ReadAllBytes($Dll)
    $from = ConvertFrom-HexBytes $Patch.find; $to = ConvertFrom-HexBytes $Patch.replace
    if ($from.Length -eq 0 -or $from.Length -ne $to.Length) { throw 'Reader patch bytes are malformed.' }
    $hits = @()
    for ($i = 0; $i -le $bytes.Length - $from.Length; $i++) {
        $match = $true
        for ($j = 0; $j -lt $from.Length; $j++) { if ($bytes[$i + $j] -ne $from[$j]) { $match = $false; break } }
        if ($match) { $hits += $i }
    }
    if ($hits.Count -ne 1) { throw "Expected one reader limit, found $($hits.Count)." }
    [Array]::Copy($to, 0, $bytes, $hits[0], $to.Length)
    $tmp = "$Dll.new"
    [IO.File]::WriteAllBytes($tmp, $bytes)
    if ((Get-Sha256 $tmp) -ne $Patch.output) { Remove-Item -LiteralPath $tmp; throw 'Patched reader hash mismatch.' }
    Move-Item -LiteralPath $tmp -Destination $Dll -Force
}

function New-Junction([string]$Link, [string]$Target) {
    New-Item -ItemType Junction -Path $Link -Target $Target | Out-Null
}

# Delete a junction without following it into the Steam folder.
function Remove-Junction([string]$Link) {
    $item = Get-Item -LiteralPath $Link -Force -ErrorAction SilentlyContinue
    if (!$item) { return }
    if (!($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "$Link is not a link." }
    [IO.Directory]::Delete($Link, $false)
}

# Folders linked to Steam (read-only use) and files copied, relative to the game root.
$LinkedDirs = @('Addressables', 'Lang', 'biomes', 'DawnOfWar4\DawnOfWar4_Data', 'DawnOfWar4\D3D12')
$CopiedDirs = @('Config')

function Install-VrCopy([string]$Root, [string]$Dest, [string]$BepZip, $Release) {
    if (!(Test-GameRoot $Root)) { throw 'Choose the Dawn of War IV folder that contains DawnOfWar4\DawnOfWar4.exe.' }
    # Steam can update between opening the window and finishing the loader download.
    $build = Get-GameBuild $Root $Release
    if (!$build) { throw 'The game changed or is unsupported. Check the Steam build before updating the VR copy.' }
    $full = [IO.Path]::GetFullPath($Dest)
    if ($full.StartsWith([IO.Path]::GetFullPath($Root).TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The VR copy must be outside the Steam game folder.'
    }
    $config = "$Dest\DawnOfWar4\BepInEx\config"
    $saved = @()
    if (Test-Path -LiteralPath $Dest) {
        if (!(Test-Path -LiteralPath "$Dest\owned.json")) {
            if (Get-ChildItem -LiteralPath $Dest -Force) { throw "$Dest already holds other files. Choose an empty folder." }
        } else {
            # Keep the two player files outside the replaceable copy, even if installation fails.
            $backup = Join-Path (Split-Path -Parent $full) ("backups\settings-" + [guid]::NewGuid().ToString('N'))
            foreach ($name in 'local.dow4vr.xr-stereo.cfg', 'local.dow4vr.xr-stereo.dashboard.json') {
                $source = Join-Path $config $name
                if (Test-Path -LiteralPath $source -PathType Leaf) {
                    [void][IO.Directory]::CreateDirectory($backup)
                    [IO.File]::Copy($source, "$backup\$name")
                    $saved += $name
                }
            }
            Remove-VrCopy $Dest
        }
    }
    New-Item -ItemType Directory -Force -Path "$Dest\DawnOfWar4" | Out-Null
    $owned = [Collections.Generic.List[string]]::new()
    foreach ($file in Get-ChildItem -LiteralPath $Root -File) { Copy-Item -LiteralPath $file.FullName -Destination $Dest; $owned.Add($file.Name) }
    foreach ($file in Get-ChildItem -LiteralPath "$Root\DawnOfWar4" -File) {
        Copy-Item -LiteralPath $file.FullName -Destination "$Dest\DawnOfWar4"; $owned.Add("DawnOfWar4\$($file.Name)")
    }
    foreach ($dir in $CopiedDirs) {
        if (Test-Path -LiteralPath "$Root\$dir") { Copy-Item -LiteralPath "$Root\$dir" -Destination "$Dest\$dir" -Recurse; $owned.Add($dir) }
    }
    $links = [Collections.Generic.List[string]]::new()
    foreach ($dir in $LinkedDirs) {
        if (Test-Path -LiteralPath "$Root\$dir") { New-Junction "$Dest\$dir" "$Root\$dir"; $links.Add($dir) }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($BepZip, "$Dest\DawnOfWar4")
    foreach ($name in 'BepInEx', 'dotnet', 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt') {
        if (Test-Path -LiteralPath "$Dest\DawnOfWar4\$name") { $owned.Add("DawnOfWar4\$name") }
    }
    Set-ReaderLimit "$Dest\DawnOfWar4\BepInEx\core\LibCpp2IL.dll" $Release.readerPatch
    New-Item -ItemType Directory -Force -Path "$Dest\DawnOfWar4\BepInEx\config", "$Dest\DawnOfWar4\BepInEx\plugins" | Out-Null
    [IO.File]::WriteAllText("$Dest\DawnOfWar4\BepInEx\config\BepInEx.cfg",
        "[IL2CPP]`r`nScanMethodRefs = false`r`n`r`n[Logging]`r`nUnityLogListening = false`r`n")
    foreach ($name in $saved) { [IO.File]::Copy("$backup\$name", "$config\$name") }
    $record = [ordered]@{ root = [IO.Path]::GetFullPath($Root); build = $build
        version = $Release.version; links = $links; owned = $owned }
    [IO.File]::WriteAllText("$Dest\owned.json", ($record | ConvertTo-Json -Depth 4))
}

function Read-VrCopy([string]$Dest) {
    if (!(Test-Path -LiteralPath "$Dest\owned.json")) { return $null }
    Get-Content -LiteralPath "$Dest\owned.json" -Raw | ConvertFrom-Json
}

# The copied binaries still match Steam's. False after a game update.
function Test-VrCopyCurrent([string]$Dest) {
    $record = Read-VrCopy $Dest
    if (!$record) { return $false }
    foreach ($name in 'DawnOfWar4.exe', 'GameAssembly.dll', 'UnityPlayer.dll') {
        $a = Join-Path $Dest "DawnOfWar4\$name"; $b = Join-Path $record.root "DawnOfWar4\$name"
        if (!(Test-Path -LiteralPath $a) -or !(Test-Path -LiteralPath $b) -or (Get-Sha256 $a) -ne (Get-Sha256 $b)) { return $false }
    }
    return $true
}

# Remove exactly what Install-VrCopy made. Links first, so nothing follows them into Steam.
function Remove-VrCopy([string]$Dest) {
    $record = Read-VrCopy $Dest
    if (!$record) { throw "$Dest is not a VR copy made by this installer." }
    if (Get-Process DawnOfWar4 -ErrorAction SilentlyContinue) { throw 'Quit Dawn of War IV first.' }
    foreach ($dir in $record.links) { Remove-Junction (Join-Path $Dest $dir) }
    foreach ($item in $record.owned) {
        $path = Join-Path $Dest $item
        if ([IO.Path]::GetFullPath($path) -notlike ([IO.Path]::GetFullPath($Dest).TrimEnd('\') + '\*')) { throw "Refusing $path" }
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
    Remove-Item -LiteralPath "$Dest\owned.json"
    if (Test-Path -LiteralPath "$Dest\DawnOfWar4") {
        if (!(Get-ChildItem -LiteralPath "$Dest\DawnOfWar4" -Force)) { Remove-Item -LiteralPath "$Dest\DawnOfWar4" }
    }
    if (!(Get-ChildItem -LiteralPath $Dest -Force)) { Remove-Item -LiteralPath $Dest }
}

# One dated copy of the game's save folder before the first VR launch of each install.
function Backup-Saves([string]$Saves, [string]$Backups) {
    if (!(Test-Path -LiteralPath $Saves)) { return $null }
    $target = Join-Path $Backups ('saves-{0:yyyyMMdd-HHmmss}' -f (Get-Date))
    New-Item -ItemType Directory -Force -Path $Backups | Out-Null
    Copy-Item -LiteralPath $Saves -Destination $target -Recurse
    return $target
}
