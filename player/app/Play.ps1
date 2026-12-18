# One VR session: place the plugin in the VR copy, start the game, remove the plugin when it exits.
# The Steam install is never written. Progress goes to phase.txt for the window.
param([switch]$CheckOnly, [string]$State)
if (!$CheckOnly) { try { $Host.UI.RawUI.WindowTitle = 'Dawn of War IV VR session (closes when the game exits)' } catch {} }
. "$PSScriptRoot\Setup.ps1"
. "$PSScriptRoot\Profile.ps1"
if (!$State) { $State = Join-Path $env:LOCALAPPDATA 'DawnOfWar4VR\player' }
$release = Read-Release $PSScriptRoot
$options = Get-Content -LiteralPath "$State\options.json" -Raw | ConvertFrom-Json
$dest = $options.copy
$game = "$dest\DawnOfWar4"
$plugin = "$game\BepInEx\plugins\XrStereo.dll"
$cfg = "$game\BepInEx\config\local.dow4vr.xr-stereo.cfg"
$lock = "$State\session.lock"
function Write-Phase([string]$Text) { [IO.File]::WriteAllText("$State\phase.txt", $Text) }

# After a crash or a forced shutdown the plugin can still be in place. Remove it first.
function Clear-Session {
    if (Get-Process DawnOfWar4 -ErrorAction SilentlyContinue) { return $false }
    if (Test-Path -LiteralPath $plugin) { Remove-Item -LiteralPath $plugin -Force }
    if (Test-Path -LiteralPath $lock) { Remove-Item -LiteralPath $lock -Force }
    return $true
}

try {
    Write-Phase 'Checking setup...'
    if (Get-Process DawnOfWar4 -ErrorAction SilentlyContinue) { throw 'Dawn of War IV is already running. Quit it first.' }
    if (!(Clear-Session)) { throw 'Dawn of War IV is still running.' }
    $record = Read-VrCopy $dest
    if (!$record) { throw 'Click Install first.' }
    if ((Get-GameBuild $record.root $release) -eq 0) { throw 'Dawn of War IV has updated to a version this release does not support. Wait for a mod update.' }
    if (!(Test-VrCopyCurrent $dest)) { throw 'The game updated since you installed. Click Install again to refresh the VR copy.' }
    $xr = Get-OpenXrLoader $env:DOW4VR_OPENXR_JSON
    if (!$xr.Ok) { throw $xr.Why }
    if ($CheckOnly) { Write-Phase 'Ready to play.'; return }
    if (!(Get-Process steam -ErrorAction SilentlyContinue)) { throw 'Start Steam first.' }
    if (!$options.backup) {
        $saved = Backup-Saves (Join-Path $env:USERPROFILE 'AppData\LocalLow\KingArt GmbH\DawnOfWar4') "$State\backups"
        $options | Add-Member -NotePropertyName backup -NotePropertyValue $(if ($saved) { $saved } else { 'none' }) -Force
        [IO.File]::WriteAllText("$State\options.json", ($options | ConvertTo-Json))
    }
    $original = if (Test-Path -LiteralPath $cfg) { [IO.File]::ReadAllText($cfg) } else { '' }
    $profile = New-PlayerConfig $original $options.mode $options.speed $options.scale @{ OpenXR = @{ LoaderPath = $xr.Loader.Replace('\', '/') } }
    [IO.File]::WriteAllText($cfg, $profile)
    Copy-Item -LiteralPath "$PSScriptRoot\XrStereo.dll" -Destination $plugin -Force
    [IO.File]::WriteAllText($lock, "$(Get-Date -Format o)")
    $env:SteamAppId = $AppId; $env:SteamGameId = $AppId
    $log = "$State\logs\game-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date)
    New-Item -ItemType Directory -Force -Path "$State\logs" | Out-Null
    $process = Start-Process -FilePath "$game\DawnOfWar4.exe" -WorkingDirectory $game -ArgumentList @('-logFile', "`"$log`"") -PassThru
    $bep = "$game\BepInEx\LogOutput.log"
    $first = !(Test-Path -LiteralPath "$game\BepInEx\interop")
    Write-Phase ($(if ($first) { 'First start: BepInEx is preparing the game. This takes several minutes.' } else { 'Starting Dawn of War IV...' }))
    # Read only new log lines each poll.
    $offset = 0L
    while (!$process.WaitForExit(1000)) {
        if (!(Test-Path -LiteralPath $bep)) { continue }
        $stream = [IO.File]::Open($bep, 'Open', 'Read', 'ReadWrite')
        try {
            if ($stream.Length -lt $offset) { $offset = 0 }
            $stream.Seek($offset, 'Begin') | Out-Null
            $text = (New-Object IO.StreamReader($stream)).ReadToEnd()
            $offset = $stream.Length
        } finally { $stream.Dispose() }
        if ($text -match 'Chainloader startup complete') { Write-Phase 'Mod loaded. Waiting for the headset...' }
        if ($text -match 'OpenXR session state: Focused') { Write-Phase "Playing ($($options.mode)). Quit the game normally when you're done." }
        if ($text -match 'build=\d+ known=False') { Write-Phase 'The mod does not recognise this game build and stays off.' }
    }
    Write-Phase "Game closed. Mod removed."
} catch {
    Write-Phase $_.Exception.Message
    throw
} finally {
    if (!$CheckOnly) { [void](Clear-Session) }
}
