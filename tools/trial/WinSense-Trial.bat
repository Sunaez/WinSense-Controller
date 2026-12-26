<# : WinSenseController - trial
@echo off
title WinSenseController trial
set "SELF=%~f0"
net session >nul 2>&1
if errorlevel 1 (
  echo Asking Windows for administrator permission...
  powershell -NoProfile -Command "Start-Process -FilePath $env:SELF -Verb RunAs"
  exit /b
)
powershell -NoProfile -Command "& ([scriptblock]::Create([IO.File]::ReadAllText($env:SELF)))"
echo.
pause
exit /b
#>

# Tries the new WinSenseController service on a PC that has the earlier DualSenseXbox service, and can always go back.
# The earlier service is only switched off, never deleted. Written for the PowerShell that comes with Windows (5.1).

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$new = 'WinSenseController'
$old = 'DualSenseXbox'
$folder = Join-Path $env:ProgramFiles $new
$exe = Join-Path $folder 'WinSense.Service.exe'
$log = Join-Path $env:ProgramData "$new\winsense.log"
$source = Join-Path (Split-Path -Parent $env:SELF) 'service'

function Say($text, $colour = 'Gray') { Write-Host $text -ForegroundColor $colour }

function Stop-One($name) {
    $s = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($s -and $s.Status -ne 'Stopped') {
        Stop-Service -Name $name -Force
        $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
        Start-Sleep -Seconds 1
    }
    return $s
}

function Test-Running($name) {
    $s = Get-Service -Name $name -ErrorAction SilentlyContinue
    return [bool]($s -and $s.Status -eq 'Running')
}

# --- HidHide: only our own entry in its list of allowed programs is ever touched ---

function Get-HidHide {
    if (-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\HidHide')) { return $null }
    $cli = Get-ChildItem -Path "$env:ProgramFiles\Nefarius*" -Filter 'HidHideCLI.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cli) { return $cli.FullName }
    Say "HidHide is installed but its command tool was not found. If the controller doesn't work, open HidHide and add this under Applications: $exe" Yellow
    return $null
}

function Test-HidHideEntry($cli) { return ((& $cli --app-list | Out-String) -like "*$exe*") }

function Add-HidHide {
    $cli = Get-HidHide
    if (-not $cli) { return }
    & $cli --app-reg $exe | Out-Host
    if (Test-HidHideEntry $cli) { Say 'HidHide: the new service is on its allowed list.' }
    else { Say "HidHide: the new service could not be added. Close HidHide and try again, or add this under Applications: $exe" Yellow }
}

function Remove-HidHide {
    $cli = Get-HidHide
    if (-not $cli -or -not (Test-HidHideEntry $cli)) { return }
    if ((& $cli --help | Out-String) -like '*--app-unreg*') { & $cli --app-unreg $exe | Out-Host }
    if (Test-HidHideEntry $cli) { Say "HidHide still lists the new service. It does no harm, and you can remove it in HidHide under Applications: $exe" Yellow }
}

# --- Talking to the new service ---

function Read-Exactly($pipe, $count) {
    $data = New-Object byte[] $count
    $got = 0
    while ($got -lt $count) {
        $n = $pipe.Read($data, $got, $count - $got)
        if ($n -le 0) { throw 'The service closed the connection.' }
        $got += $n
    }
    return ,$data
}

function Ask-Service($message) {
    $message.v = 1
    $message.id = 1
    $body = [Text.Encoding]::UTF8.GetBytes(($message | ConvertTo-Json -Compress))
    $pipe = New-Object IO.Pipes.NamedPipeClientStream('.', $new, [IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $frame = [BitConverter]::GetBytes([int]$body.Length) + $body
        $pipe.Write($frame, 0, $frame.Length)
        $length = [BitConverter]::ToInt32((Read-Exactly $pipe 4), 0)
        $answer = [Text.Encoding]::UTF8.GetString((Read-Exactly $pipe $length)) | ConvertFrom-Json
    } finally { $pipe.Dispose() }
    if ($answer.type -eq 'Error') { throw $answer.error }
    return $answer
}

# --- The menu ---

function Start-Trial {
    if (-not (Test-Path (Join-Path $source 'WinSense.Service.exe'))) {
        throw 'The "service" folder is not next to this file. Right-click the zip, choose Extract All, and run this file from the extracted folder.'
    }
    if ([Environment]::OSVersion.Version.Build -lt 22000) { Say 'This PC is not running Windows 11. WinSenseController is only meant for Windows 11.' Yellow }
    if (-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\ViGEmBus')) { throw 'The ViGEmBus driver is not installed. Nothing was changed.' }
    if (Get-Process -Name 'DS4Windows' -ErrorAction SilentlyContinue) { throw 'DS4Windows is running. Close it first, or the two will clash. Nothing was changed.' }

    $hadOld = [bool](Get-Service -Name $old -ErrorAction SilentlyContinue)
    Say 'This will:'
    if ($hadOld) { Say '  - switch off the earlier DualSense service (it stays installed, and option 2 brings it back)' }
    Say "  - copy the new service to $folder"
    Say '  - start it, and have it start with Windows'
    if (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\HidHide') { Say '  - add the new service to the allowed list in HidHide' }
    Say 'Keep a keyboard or the built-in keys at hand in case the controller stops working.' Yellow
    if ((Read-Host 'Type Y to go ahead') -ne 'Y') { Say 'Nothing changed.'; return }

    try {
        $existing = Stop-One $new
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        Copy-Item -Path (Join-Path $source '*') -Destination $folder -Recurse -Force

        if ($hadOld) {
            Stop-One $old | Out-Null
            Set-Service -Name $old -StartupType Disabled
        }
        if (-not $existing) {
            New-Service -Name $new -BinaryPathName ('"' + $exe + '"') -DisplayName 'WinSenseController' -Description 'Makes a DualSense act as an Xbox 360 controller from startup, before sign-in.' -StartupType Automatic | Out-Null
        }
        & sc.exe failure $new reset= 86400 actions= restart/2000/restart/5000/restart/30000 | Out-Null
        Add-HidHide
        Start-Service -Name $new
        Start-Sleep -Seconds 5
        if (-not (Test-Running $new)) { throw 'The new service started but then stopped.' }
        Ask-Service @{ type = 'getStatus' } | Out-Null
    } catch {
        $reason = $_.Exception.Message
        if ($_.Exception.InnerException) { $reason += ' ' + $_.Exception.InnerException.Message }
        Say "The new service did not work: $reason" Red
        if (Test-Path $log) { Get-Content $log -Tail 15 | Out-Host }
        Say 'Going back to the earlier service...' Yellow
        Undo-Trial
        return
    }
    Say ''
    Say 'The new service is running. Press the PS button on the controller now if it is off.' Green
    Start-Sleep -Seconds 6
    Show-Status
}

# Every step runs even if an earlier one fails, because bringing the earlier service back matters most.
function Try-Step($what, [scriptblock]$step) {
    try { & $step } catch { Say "$what did not work: $($_.Exception.Message)" Yellow }
}

function Undo-Trial {
    Try-Step 'Stopping the new service' { Stop-One $new | Out-Null }
    Try-Step 'Removing the new service' {
        if (Get-Service -Name $new -ErrorAction SilentlyContinue) {
            Set-Service -Name $new -StartupType Disabled
            & sc.exe delete $new | Out-Null
        }
        # Only still there if it did not stop when asked.
        Get-Process -Name 'WinSense.Service' -ErrorAction SilentlyContinue | Stop-Process -Force
    }

    if (Get-Service -Name $old -ErrorAction SilentlyContinue) {
        Try-Step 'Starting the earlier service' {
            Set-Service -Name $old -StartupType Automatic
            if (-not (Test-Running $old)) { Start-Service -Name $old }
            Start-Sleep -Seconds 2
        }
        if (Test-Running $old) { Say 'The earlier DualSense service is back on and starts with Windows.' Green }
        else { Say 'The earlier service is not running. Run DualSense-Xbox-Setup.bat and choose 1 to install it again.' Red }
    } else {
        Say 'The new service is removed. The earlier one is not installed here; DualSense-Xbox-Setup.bat, option 1, installs it.' Yellow
    }

    Try-Step 'Removing the HidHide entry' { Remove-HidHide }
    Try-Step 'Deleting the program folder' { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
    Say "The new service's log and settings are still in $env:ProgramData\$new."
}

function Show-Status {
    foreach ($name in $new, $old) {
        $s = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($s) { Say "$name service: $($s.Status), startup: $($s.StartType)" } else { Say "$name service: not installed" }
    }
    if (Test-Running $new) {
        $status = (Ask-Service @{ type = 'getStatus' }).status
        $text = switch ($status.state) {
            'Working' { 'Working. Your DualSense is acting as an Xbox controller.' }
            'Waiting' { 'Ready. Press the PS button to connect.' }
            'Off' { if ($status.offUntilRestart) { 'Off until the PC restarts.' } else { 'Off, and it stays off after a restart. Option 4 turns it on.' } }
            'Blocked' { "Another program is blocking the controller. $($status.blockedBy) $($status.problem)" }
            'DriverMissing' { 'The virtual controller driver is not installed or not running.' }
            default { "Problem: $($status.problem)" }
        }
        Say $text Cyan
        foreach ($c in $status.controllers) {
            $battery = switch ($c.battery) { 'Unknown' { 'battery unknown' } 'Fault' { 'battery fault' } default { "battery $($c.batteryPercent)% ($($c.battery))" } }
            $rumble = if ($c.rumbleAvailable) { 'rumble works' } else { 'no rumble' }
            $shared = if ($c.shared) { ', shared with another program' } else { '' }
            Say "  Controller $($c.id): $($c.connection), $battery, $rumble$shared, connected for $($c.connectedSeconds) seconds"
        }
        $p = Get-Process -Name 'WinSense.Service' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($p) {
            $hours = ((Get-Date) - $p.StartTime).TotalHours
            Say ('Service: running for {0:N1} hours, {1:N1} seconds of processor time, {2:N0} MB of memory' -f $hours, $p.CPU, ($p.PrivateMemorySize64 / 1MB))
            if ($hours -gt 0) { Say ('Average processor use: {0:N3}% of one core' -f ($p.CPU / ($hours * 36))) }
            $boot = (Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue).LastBootUpTime
            if ($boot) { Say ('Started {0:N0} seconds after Windows did (only meaningful straight after a Restart)' -f ($p.StartTime - $boot).TotalSeconds) }
        }
    }
    if (Test-Path $log) {
        Say ''
        Say 'Latest log lines:'
        Get-Content $log -Tail 15 | Out-Host
    }
}

function Switch-Power {
    if (-not (Test-Running $new)) { Say 'The new service is not running.'; return }
    if ((Ask-Service @{ type = 'getStatus' }).status.state -eq 'Off') {
        Ask-Service @{ type = 'setPower'; power = 'on' } | Out-Null
        Say 'On.' Green
        return
    }
    $choice = Read-Host 'Type 1 to turn off, or 2 to turn off until the PC restarts'
    if ($choice -eq '1') { Ask-Service @{ type = 'setPower'; power = 'off' } | Out-Null; Say 'Off, and it stays off after a restart.' }
    elseif ($choice -eq '2') { Ask-Service @{ type = 'setPower'; power = 'offUntilRestart' } | Out-Null; Say 'Off until the PC restarts.' }
    else { Say 'Nothing changed.' }
}

function Test-Rumble {
    if (-not (Test-Running $new)) { Say 'The new service is not running.'; return }
    Ask-Service @{ type = 'testRumble'; controller = 1 } | Out-Null
    Say 'The controller should have rumbled for about half a second.'
}

try {
    Say 'WinSenseController trial'
    Say ''
    Say '  1  Try the new service'
    Say '  2  Go back to the earlier service'
    Say '  3  Show status'
    Say '  4  Turn off / on'
    Say '  5  Test rumble'
    Say ''
    switch (Read-Host 'Type a number and press Enter') {
        '1' { Start-Trial }
        '2' { Undo-Trial }
        '3' { Show-Status }
        '4' { Switch-Power }
        '5' { Test-Rumble }
        default { Say 'Nothing changed.' }
    }
} catch {
    Say ''
    Say "Stopped: $($_.Exception.Message)" Red
}
