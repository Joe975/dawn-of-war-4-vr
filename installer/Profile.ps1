# Local player setup. No changes to the Steam folder or the machine's OpenXR settings.
$ErrorActionPreference = 'Stop'
$InstallFiles = @('DawnOfWar4VR.cmd','Launcher.ps1','Profile.ps1','Play.ps1','run-vr.ps1','XrStereo.dll','README.txt')
function New-PlayerConfig([string]$Original,[ValidateSet('Snap','Smooth','KeyboardMouse')][string]$Mode,
    [ValidateRange(15,360)][int]$Speed,[ValidateRange(10,200)][int]$WorldScale,[hashtable]$Extra=@{},[switch]$RecordHands) {
    $native = $Mode -eq 'KeyboardMouse'
    # Motion controls never draw the desktop battlefield. Camera only keeps it for native input.
    $boost = !$native
    $panel = if ($native) { '0.9' } else { '1.2' } # camera only: 30 cm closer for reading
    $settings = [ordered]@{
        Hud = @{ ExtendedLabels=$true; RingSegments=16; LabelCone=60; LabelFadeAngle=20; WorldLabels=$true }; Motion = @{ KeyboardMouse=$native; MotionControls=!$native; SmoothTurn=($Mode -eq 'Smooth')
            SmoothTurnSpeed=$Speed; MenuScreen=$true; PanelDistance=$panel }
        Performance = @{ Stereo=$true; FlatView=$true; HeadsetOnly=$boost; DesktopHudOnly=$false; SubmitMode='RenderEvent' }
        Diagnostics = @{ RecordHands=($RecordHands -and !$native); EarlyBegin=$boost; HeadPath='Off'; HandProbe=''; RenderWhenIdle=$false; AnchorLock=$false
            IgnoreHeadRotation=$false; DesktopBare=$false; DesktopSkip=$false; RightFirst=$false
            GpuTiming=$false; FlushAfterEye0=$false; ShadowCascades=0; ShadowRangeFactor=1
            TerrainPixelError=50; TerrainMaxLod=2; TerrainInstanced=''; TerrainShadows=''; OutlineMode=''
            UiThrottleStride=$(if ($boost) { 2 } else { 0 }); UiThrottleBoostSeconds='0.35'; UiEyeCanvas='Skip'
            HookTimers=''; VolumeOff=''; CamerasOff=''; LightShadowsOff='' }
        View = @{ WorldScale=$WorldScale; EyeCameraMode='Separate'; StereoPath='TwoCameras'; FlipMethod='Rows' }
    }
    foreach ($section in $Extra.Keys) { $settings[$section] = $Extra[$section] }
    $lines = [Collections.Generic.List[string]]::new()
    foreach ($line in ($Original -split '\r?\n')) { $lines.Add($line) }
    foreach ($section in $settings.Keys) {
        $at = $lines.IndexOf("[$section]")
        if ($at -lt 0) { $at=$lines.Count; $lines.Add("[$section]") }
        foreach ($key in $settings[$section].Keys) {
            $v=$settings[$section][$key]
            if ($v -is [bool]) { $v=$v.ToString().ToLowerInvariant() }
            $matchesAt=@()
            for ($i=$at+1; $i -lt $lines.Count -and !$lines[$i].StartsWith('['); ++$i) {
                if ($lines[$i] -match "^\s*$key\s*=") { $matchesAt+=$i }
            }
            if ($matchesAt.Count -gt 1) { throw "Duplicate $key in $section" }
            if ($matchesAt.Count) { $lines[$matchesAt[0]]="$key = $v" }
            else { $lines.Insert($at+1,"$key = $v") }
        }
    }
    return $lines -join [Environment]::NewLine
}

function Confirm-PlayerFiles([string]$Folder,[switch]$UpgradeTarget) {
    $manifest=Get-Content -LiteralPath "$Folder\package.json" -Raw | ConvertFrom-Json
    if ($manifest.build -ne 27447005 -and !($UpgradeTarget -and $manifest.build -eq 27288060)) { throw 'Expected package for Steam build 27447005.' }
    foreach ($name in $InstallFiles) {
        if ((Get-FileHash -LiteralPath "$Folder\$name").Hash -ne $manifest.files.$name) {
            throw "Damaged or modified file $name. Extract a fresh copy."
        }
    }
}

function Install-PlayerFiles([string]$Source,[string]$Destination) {
    Confirm-PlayerFiles $Source
    if (Test-Path -LiteralPath $Destination) {
        if ((Get-Item -LiteralPath $Destination).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Choose a regular install folder.' }
        if (Test-Path -LiteralPath "$Destination\package.json") { Confirm-PlayerFiles $Destination -UpgradeTarget }
        elseif (Get-ChildItem -LiteralPath $Destination -Force) { throw 'Destination already contains unrelated files.' }
    } else { New-Item -Path $Destination -ItemType Directory | Out-Null }
    if ([IO.Path]::GetFullPath($Source) -ne [IO.Path]::GetFullPath($Destination)) {
        foreach ($file in ($InstallFiles + 'package.json')) {
            Copy-Item -LiteralPath "$Source\$file" -Destination "$Destination\$file" -Force
        }
    }
    Confirm-PlayerFiles $Destination
}

function Remove-PlayerFiles([string]$Destination) {
    if ((Get-Item -LiteralPath $Destination).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected install link.' }
    Confirm-PlayerFiles $Destination
    foreach ($file in ($InstallFiles + 'package.json')) {
        Remove-Item -LiteralPath "$Destination\$file"
    }
}

function Confirm-Game([string]$Run) {
    $game="$Run\DawnOfWar4"
    & "$PSScriptRoot\run-vr.ps1" -Run $Run -CheckOnly | Out-Null
    $required=@{
        'DawnOfWar4.exe'='90A1AAE2A57BED4CE67B1FE20FC104EC83E186EB9FAACF683CA2D5FE881B7B41'
        'GameAssembly.dll'='0D9BB04EAFC04D13FD4D30C9CCD1EA6B1A33DAD3E3CDCAE10D43EB1BAA45E900'
        'DawnOfWar4_Data\il2cpp_data\Metadata\global-metadata.dat'='9DB7270776849A089EF1C9C2FCF5A26EC57801D689A6DF975E75ED756194B2D0'
    }
    foreach($name in $required.Keys){
        if((Get-FileHash -LiteralPath "$game\$name").Hash -ne $required[$name]){throw "Unsupported game build at $name. Expected 27447005."}
    }
    foreach($path in 'BepInEx\interop\UnityEngine.CoreModule.dll','BepInEx\config\local.dow4vr.xr-stereo.cfg','winhttp.dll'){
        if(!(Test-Path -LiteralPath "$game\$path" -PathType Leaf)){throw "Missing isolated loader file $path"}
    }
}
