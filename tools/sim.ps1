# Simitone Android dev helper: compact, text-only output so it is cheap to read.
#   sim.ps1 build            build + install, verifies the installed APK is the new one
#   sim.ps1 bench [-Wait 40] [-Scroll N]   restart app (autostart.txt enters the lot), optionally drag the camera N times, print summary
#   sim.ps1 log <regex> [-Last 40]        filtered logcat (dump, not stream)
#   sim.ps1 hitches                       HITCH lines of the current log
#   sim.ps1 shot [-Scale 0.4]            small screenshot -> tools\out\shot.png
#   sim.ps1 tap <x> <y> | swipe x1 y1 x2 y2 [ms]
param(
    [Parameter(Position = 0)][string]$Cmd = "help",
    [Parameter(Position = 1, ValueFromRemainingArguments = $true)][string[]]$Rest,
    [int]$Wait = 25, [int]$Scroll = 0, [int]$Last = 40, [double]$Scale = 0.4
)
$ErrorActionPreference = "SilentlyContinue"
$pkg = "com.simitone.android"
$adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" # one adb only: mixed adb versions kill each other's server
if (-not (Test-Path $adb)) { $adb = (Get-Command adb).Source }
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot "out"
New-Item -ItemType Directory -Force $out | Out-Null

function Ensure-Device {
    for ($i = 0; $i -lt 3; $i++) {
        $d = & $adb devices | Select-String "device$"
        if ($d) { return $true }
        & $adb reconnect | Out-Null; Start-Sleep 3
    }
    Write-Output "NO_DEVICE"; return $false
}
function Get-Log { & $adb logcat -d -v time 2>$null }

switch ($Cmd) {
    "build" {
        if (-not (Ensure-Device)) { return }
        Push-Location "$root\Client\Simitone\Simitone.Android"
        $err = dotnet build -c Release -p:AndroidEnableProfiledAot=false -p:RunAOTCompilation=false -p:PublishTrimmed=false -p:AndroidLinkMode=None -v q -nologo 2>&1 | Where-Object { $_ -match "error " } | Select-Object -First 5
        Pop-Location
        if ($err) { $err; return }
        $apk = "$root\Client\Simitone\Simitone.Android\bin\Release\net9.0-android\$pkg-Signed.apk"
        & $adb install -r $apk | Select-Object -Last 1
        $t = (& $adb shell dumpsys package $pkg | Select-String "lastUpdateTime" | Select-Object -First 1).Line.Trim()
        "BUILD_OK $t"
    }
    "bench" {
        if (-not (Ensure-Device)) { return }
        & $adb shell am force-stop $pkg
        & $adb logcat -c
        & $adb shell monkey -p $pkg -c android.intent.category.LAUNCHER 1 | Out-Null
        Start-Sleep $Wait
        for ($i = 0; $i -lt $Scroll; $i++) {
            $dir = if ($i % 2 -eq 0) { "900 600 300 400" } else { "300 400 900 600" }
            & $adb shell "input swipe $dir 400"
            Start-Sleep 2
        }
        if ($Scroll -gt 0) { Start-Sleep 3 }
        $log = Get-Log
        $log | Out-File "$out\last.log" -Encoding utf8
        $fps = $log | Select-String "DOTNET.*FPS " | ForEach-Object { $_.Line -replace "^.*FPS ", "" }
        "--- last windows ---"
        $fps | Select-Object -Last 6
        "--- hitches: $(($log | Select-String 'HITCH frame=').Count) | exceptions: $(($log | Select-String 'SIMANTICS_EXC|GAME_CRASH').Count) | regen reasons ---"
        $log | Select-String "STATIC_REGEN reason=(\S+)" | ForEach-Object { $_.Matches[0].Groups[1].Value } | Group-Object | Sort-Object Count -Descending | ForEach-Object { "$($_.Name) x$($_.Count)" }
        "--- worst hitches ---"
        $log | Select-String "HITCH frame=" | ForEach-Object { $_.Line -replace "^.*HITCH ", "" } | Sort-Object { [int]([regex]::Match($_, "period=(\d+)").Groups[1].Value) } -Descending | Select-Object -First 6
    }
    "scrolltest" {
        # drags the camera N times (default 6) without restarting the app; for external profiler captures
        $n = if ($Scroll -gt 0) { $Scroll } else { 6 }
        for ($i = 0; $i -lt $n; $i++) {
            $dir = if ($i % 2 -eq 0) { "900 600 300 400" } else { "300 400 900 600" }
            & $adb shell "input swipe $dir 400"
            Start-Sleep 4
        }
        "SCROLLTEST_DONE $n"
    }
    "flick" {
        # fast camera flicks (60 ms swipes) in all directions, like a real flick, to provoke missing/late blocks
        $n = if ($Scroll -gt 0) { $Scroll } else { 12 }
        $dirs = @("1000 650 200 250", "200 250 1000 650", "1100 300 300 700", "300 700 1100 300", "900 700 300 200", "300 200 900 700")
        for ($i = 0; $i -lt $n; $i++) {
            & $adb shell "input swipe $($dirs[$i % $dirs.Count]) 60"
            Start-Sleep -Milliseconds 700
        }
        "FLICK_DONE $n"
    }
    "start" {
        & $adb shell am force-stop $pkg
        & $adb shell monkey -p $pkg -c android.intent.category.LAUNCHER 1 | Out-Null
        "STARTED"
    }
    "log" {
        Get-Log | Select-String ($Rest -join " ") | Select-Object -Last $Last | ForEach-Object { $_.Line }
    }
    "hitches" {
        Get-Log | Select-String "HITCH frame=" | Select-Object -Last $Last | ForEach-Object { $_.Line -replace "^.*HITCH ", "" }
    }
    "shot" {
        & $adb shell screencap -p /sdcard/sim_shot.png
        & $adb pull /sdcard/sim_shot.png "$out\shot_full.png" | Out-Null
        Add-Type -AssemblyName System.Drawing
        $img = [System.Drawing.Image]::FromFile("$out\shot_full.png")
        $bmp = New-Object System.Drawing.Bitmap $img, ([int]($img.Width * $Scale)), ([int]($img.Height * $Scale))
        $bmp.Save("$out\shot.png"); $bmp.Dispose(); $img.Dispose()
        "$out\shot.png"
    }
    "tap" { & $adb shell "input tap $($Rest[0]) $($Rest[1])" }
    "swipe" { & $adb shell "input swipe $($Rest[0]) $($Rest[1]) $($Rest[2]) $($Rest[3]) $(if ($Rest[4]) { $Rest[4] } else { 300 })" }
    default { Get-Content $PSCommandPath -TotalCount 9 }
}

