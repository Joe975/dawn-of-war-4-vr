# Dawn of War IV VR installer window. Five numbered steps, each with a status line.
# Test hooks: -Smoke prints the window's state without showing it. DOW4VR_STEAM_PATH and
# DOW4VR_OPENXR_JSON stand in for the registry.
param([switch]$Smoke, [string]$State)
if (!$Smoke) { try { $Host.UI.RawUI.WindowTitle = 'Dawn of War IV VR installer (closes with its window)' } catch {} }
. "$PSScriptRoot\Setup.ps1"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
if (!$State) { $State = Join-Path $env:LOCALAPPDATA 'DawnOfWar4VR\player' }
$release = Read-Release $PSScriptRoot
$prefs = "$State\options.json"
$saved = if (Test-Path -LiteralPath $prefs) { Get-Content -LiteralPath $prefs -Raw | ConvertFrom-Json } else { $null }
function Pick($name, $fallback) { if ($saved -and $null -ne $saved.$name -and "$($saved.$name)" -ne '') { $saved.$name } else { $fallback } }
$script:root = Pick 'root' (Find-Game $env:DOW4VR_STEAM_PATH)
$copy = Pick 'copy' (Join-Path $State 'game')

$window = New-Object Windows.Forms.Form
$window.Text = "Dawn of War IV VR $($release.version)  |  Unofficial fan mod"
$window.ClientSize = [Drawing.Size]::new(700, 640)
$window.Font = [Drawing.Font]::new('Segoe UI', 10)
$window.StartPosition = 'CenterScreen'
$window.FormBorderStyle = 'FixedDialog'
$window.MaximizeBox = $false
$window.AutoScaleMode = 'Dpi'
$window.Add_Shown({ $window.Activate() })
function Add-Row($type, $caption, $x, $y, $w, $h = 28) {
    $c = New-Object "Windows.Forms.$type"
    $c.Location = [Drawing.Point]::new($x, $y); $c.Size = [Drawing.Size]::new($w, $h); $c.Text = $caption
    $window.Controls.Add($c); return $c
}
$heading = Add-Row Label 'Dawn of War IV VR' 24 14 600 42
$heading.Font = [Drawing.Font]::new('Segoe UI', 18, [Drawing.FontStyle]::Bold)
$null = Add-Row Label 'Unofficial, free fan mod. Not made or endorsed by KING Art, PLAION or Games Workshop. Solo Skirmish only.' 26 56 650 40

$s1 = Add-Row Label '1. Game found' 26 104 200; $s1.Font = [Drawing.Font]::new('Segoe UI', 10, [Drawing.FontStyle]::Bold)
$gameText = Add-Row Label '' 230 104 330 40
$change = Add-Row Button 'Change...' 570 100 104 30
$s2 = Add-Row Label '2. Steam and SteamVR' 26 150 200; $s2.Font = $s1.Font
$runtimeText = Add-Row Label '' 230 150 444 40
$s3 = Add-Row Label '3. Game version' 26 196 200; $s3.Font = $s1.Font
$buildText = Add-Row Label '' 230 196 444 40
$s4 = Add-Row Label '4. Install' 26 242 200; $s4.Font = $s1.Font
$installText = Add-Row Label '' 230 242 330 40
$install = Add-Row Button 'Install' 570 238 104 30
$s5 = Add-Row Label '5. Play in VR' 26 290 200; $s5.Font = $s1.Font

$null = Add-Row Label 'Turning' 50 326 160
$turn = Add-Row ComboBox '' 230 322 300
$turn.DropDownStyle = 'DropDownList'
$turns = @('Snap', 'Smooth')
$turn.Items.AddRange(@('Snap turn', 'Smooth turn'))
$turn.SelectedIndex = [Math]::Max(0, [array]::IndexOf($turns, (Pick 'turn' 'Smooth')))
$null = Add-Row Label 'Turn speed' 50 362 160
$speed = Add-Row NumericUpDown '' 230 358 90
$speed.Maximum = 360; $speed.Minimum = 15; $speed.Value = (Pick 'speed' 90)
$null = Add-Row Label 'degrees per second' 330 362 300
$null = Add-Row Label 'World scale' 50 398 160
$scale = Add-Row NumericUpDown '' 230 394 90
$scale.Maximum = 200; $scale.Minimum = 10; $scale.Value = (Pick 'scale' 50)
$null = Add-Row Label 'game units per metre (default 50)' 330 398 300
$camera = Add-Row CheckBox 'Camera only: headset view of the game camera, keyboard and mouse, no motion controls' 50 432 630
$camera.Checked = (Pick 'mode' 'Smooth') -eq 'KeyboardMouse'
$hint = Add-Row Label '' 50 464 630 40
$play = Add-Row Button 'Play in VR' 50 510 200 44
$play.BackColor = [Drawing.Color]::FromArgb(180, 231, 215)
$logs = Add-Row Button 'Open logs' 262 510 130 44
$uninstall = Add-Row Button 'Uninstall' 404 510 130 44
$status = Add-Row Label '' 26 570 650 60

function Get-Mode { if ($camera.Checked) { 'KeyboardMouse' } else { $turns[$turn.SelectedIndex] } }
function Save-Options {
    New-Item -ItemType Directory -Force -Path $State | Out-Null
    $values = [ordered]@{ root = $script:root; copy = $copy; mode = (Get-Mode); turn = $turns[$turn.SelectedIndex]
        speed = [int]$speed.Value; scale = [int]$scale.Value }
    if ($saved -and $saved.backup) { $values.backup = $saved.backup }
    [IO.File]::WriteAllText($prefs, ($values | ConvertTo-Json))
}

$script:ready = @{}
function Update-Steps {
    $motion = !$camera.Checked
    $turn.Enabled = $motion
    $speed.Enabled = $motion -and $turn.SelectedIndex -eq 1
    $hint.Text = if ($motion) { 'Trigger selects. A or X gives orders. Sticks move and turn. Hold B or Y to recenter.' }
        else { 'Keep the game in focus and play with keyboard and mouse. F8 recenters the view.' }
    $found = Test-GameRoot $script:root
    $gameText.Text = if ($found) { $script:root } else { 'Not found. Click Change and pick the DawnOfWar4 folder in your Steam library.' }
    $xr = Get-OpenXrLoader $env:DOW4VR_OPENXR_JSON
    $steam = [bool](Get-Process steam -ErrorAction SilentlyContinue) -or $env:DOW4VR_OPENXR_JSON
    $runtimeText.Text = if (!$xr.Ok) { $xr.Why } elseif (!$steam) { 'SteamVR is the OpenXR runtime. Start Steam before you play.' } else { 'Steam running, SteamVR is the OpenXR runtime.' }
    $build = if ($found) { Get-GameBuild $script:root $release } else { 0 }
    $buildText.Text = if (!$found) { 'Waiting for step 1.' } elseif ($build) { "Steam build $build, supported." }
        else { "This game version isn't supported by mod $($release.version). After a game update, wait for a mod update." }
    $record = Read-VrCopy $copy
    $current = $record -and (Test-VrCopyCurrent $copy) -and $record.version -eq $release.version
    $installText.Text = if (!$build) { 'Waiting for steps 1 and 3.' } elseif ($current) { "Installed in $copy" }
        elseif ($record) { 'Game or mod updated. Click Update.' } else { "Makes a VR copy in $copy. Your Steam folder isn't changed." }
    $install.Text = if ($record) { 'Update' } else { 'Install' }
    $install.Enabled = [bool]$build
    $play.Enabled = $current -and $xr.Ok
    $uninstall.Enabled = [bool]$record
    $script:ready = @{ found = $found; runtime = $xr.Ok; build = $build; installed = [bool]$current }
}
$turn.Add_SelectedIndexChanged({ Update-Steps })
$camera.Add_CheckedChanged({ Update-Steps })
$change.Add_Click({
    $picker = New-Object Windows.Forms.FolderBrowserDialog
    $picker.Description = 'Pick the DawnOfWar4 folder in steamapps\common'
    if ($script:root) { $picker.SelectedPath = $script:root }
    if ($picker.ShowDialog() -eq 'OK') { $script:root = $picker.SelectedPath; Update-Steps }
    $picker.Dispose()
})
$install.Add_Click({
    try {
        $status.Text = 'Downloading BepInEx and making the VR copy. This can take a minute...'; $window.Refresh()
        $zip = Get-BepInEx "$State\downloads" $release
        Install-VrCopy $script:root $copy $zip $release
        Save-Options
        $status.Text = 'Installed. The first start takes several minutes while BepInEx prepares the game.'
    } catch { $status.Text = $_.Exception.Message }
    Update-Steps
})
$uninstall.Add_Click({
    try { Remove-VrCopy $copy; $status.Text = 'Removed the VR copy. Settings, logs and save backups are kept.' }
    catch { $status.Text = $_.Exception.Message }
    Update-Steps
})
$logs.Add_Click({ New-Item -ItemType Directory -Force -Path "$State\logs" | Out-Null; Start-Process explorer.exe "`"$State\logs`"" })
$timer = New-Object Windows.Forms.Timer
$timer.Interval = 1000
$play.Add_Click({
    try {
        Save-Options
        [IO.File]::WriteAllText("$State\phase.txt", 'Starting checks...')
        # The session runs in its own minimised PowerShell so this window stays responsive.
        $argsList = @('-NoProfile', '-ExecutionPolicy', 'RemoteSigned', '-File', "`"$PSScriptRoot\Play.ps1`"", '-State', "`"$State`"")
        $script:worker = Start-Process -FilePath "$PSHOME\powershell.exe" -WindowStyle Minimized -ArgumentList $argsList -RedirectStandardError "$State\error.txt" -PassThru
        foreach ($b in @($install, $uninstall, $play)) { $b.Enabled = $false }
        $timer.Start()
    } catch { $status.Text = $_.Exception.Message }
})
$timer.Add_Tick({
    $status.Text = Get-Content -LiteralPath "$State\phase.txt" -Raw -ErrorAction SilentlyContinue
    if ($script:worker.HasExited) { $timer.Stop(); Update-Steps }
})
Update-Steps
if ($Smoke) {
    "steps found $($script:ready.found) runtime $($script:ready.runtime) build $($script:ready.build) installed $($script:ready.installed)"
    "default mode $(Get-Mode) camera-only $($camera.Checked)"
    $camera.Checked = $true
    "toggled mode $(Get-Mode) turn $($turn.Enabled) speed $($speed.Enabled)"
    $camera.Checked = $false
    "restored mode $(Get-Mode) turn $($turn.Enabled) speed $($speed.Enabled)"
    'PASS window'
} else { [void]$window.ShowDialog() }
$timer.Dispose()
$window.Dispose()
