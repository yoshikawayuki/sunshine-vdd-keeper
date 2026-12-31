#Requires -Version 5.1
<#
.SYNOPSIS
    Install and start the Parsec VDD keeper for Sunshine lid-closed streaming.

.DESCRIPTION
    Must be run from an elevated PowerShell. It:
      1. Copies the keeper binaries to a stable location (default D:\Sunshine\vdd).
      2. Registers a logon scheduled task that starts the keeper hidden as the
         current user, with no execution time limit and battery-safe settings.
      3. Starts the task and verifies its heartbeat.
      4. Restarts SunshineService so Sunshine re-enumerates the virtual display.
      5. The keeper watches the lid state and SunshineService: the virtual
         display exists only while SunshineService is running and the lid is
         closed. It is created at the configured resolution and refresh rate
         and removed when the lid opens
         or the service stops. The keeper process stays resident as a small
         watcher so it can recreate the display when the service starts again.

    To stop the virtual display later, create D:\Sunshine\vdd\vdd.stop and wait
    a second. To enable it again, delete that file and start the task
    "SunshineVddKeeper" (or sign out and back in).
#>
[CmdletBinding()]
param(
    [string]$InstallDir = 'D:\Sunshine\vdd',
    [string]$ServiceName = 'SunshineService',
    [int]$Width = 3200,
    [int]$Height = 1800,
    [int]$RefreshRate = 144,
    [switch]$SkipSunshineRestart
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principalCheck = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principalCheck.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Administrator privileges are required. Run this script from an elevated PowerShell.'
}

$sourceDir = $PSScriptRoot
$taskName = 'SunshineVddKeeper'
$user = "$env:USERDOMAIN\$env:USERNAME"
$keeperSource = Join-Path $sourceDir 'ParsecVddKeeper.exe'
$ctlSource = Join-Path $sourceDir 'ParsecVddCtl.exe'
$sourceSource = Join-Path $sourceDir 'ParsecVddCtl.cs'
$switcherSource = Join-Path $sourceDir 'SunshineModeSwitcher.exe'
$switcherCodeSource = Join-Path $sourceDir 'SunshineModeSwitcher.cs'
foreach ($file in @($keeperSource, $ctlSource, $sourceSource, $switcherSource, $switcherCodeSource)) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "Required file is missing: $file"
    }
}

if (-not (Test-Path -LiteralPath $InstallDir)) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
}

$keeperExe = Join-Path $InstallDir 'ParsecVddKeeper.exe'
$ctlExe = Join-Path $InstallDir 'ParsecVddCtl.exe'
$switcherExe = Join-Path $InstallDir 'SunshineModeSwitcher.exe'
$modeFile = Join-Path $InstallDir 'mode.txt'
$stopFile = Join-Path $InstallDir 'vdd.stop'
$statusFile = Join-Path $InstallDir 'vdd.status'
$logFile = Join-Path $InstallDir 'sunshine-vdd.log'
$expectedMode = "{0}x{1}@{2}" -f $Width, $Height, $RefreshRate

try {
    Start-Transcript -LiteralPath $logFile -Force | Out-Null
}
catch {
    Write-Warning ("Could not start transcript: {0}" -f $_.Exception.Message)
}

try {
    Write-Host ("Installing VDD keeper to {0}" -f $InstallDir)

    # Stop a previously installed keeper before replacing its executable.
    if (Test-Path -LiteralPath $statusFile) {
        Set-Content -LiteralPath $stopFile -Value 'stop' -Encoding ASCII
        $stopped = $false
        for ($i = 0; $i -lt 20; $i++) {
            Start-Sleep -Milliseconds 500
            if (Test-Path -LiteralPath $statusFile) {
                $statusText = Get-Content -LiteralPath $statusFile -Raw -ErrorAction SilentlyContinue
                if ($statusText -match 'state=(removed|stopped)') {
                    $stopped = $true
                    break
                }
            }
        }
        if (-not $stopped) {
            Write-Warning 'Old keeper did not stop cleanly; stopping the scheduled task.'
            Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
        }
        else {
            Write-Host 'Old keeper stopped and removed its virtual display.'
        }
    }

    # Copy after the old keeper exits so the executable is not locked.
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            Copy-Item -LiteralPath $keeperSource -Destination $keeperExe -Force
            Copy-Item -LiteralPath $ctlSource -Destination $ctlExe -Force
            Copy-Item -LiteralPath $sourceSource -Destination (Join-Path $InstallDir 'ParsecVddCtl.cs') -Force
            Copy-Item -LiteralPath $switcherSource -Destination $switcherExe -Force
            Copy-Item -LiteralPath $switcherCodeSource -Destination (Join-Path $InstallDir 'SunshineModeSwitcher.cs') -Force
            if ($PSCommandPath) {
                Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $InstallDir 'setup-vdd-keeper.ps1') -Force
            }
            break
        }
        catch {
            if ($attempt -eq 5) { throw }
            Start-Sleep -Milliseconds 500
        }
    }

    if (-not (Test-Path -LiteralPath $modeFile)) {
        Set-Content -LiteralPath $modeFile -Value ("{0} {1} {2}" -f $Width, $Height, $RefreshRate) -Encoding ASCII
    }

    if (Test-Path -LiteralPath $stopFile) {
        Remove-Item -LiteralPath $stopFile -Force
    }

    $action = New-ScheduledTaskAction -Execute $keeperExe -Argument ('serve "{0}" "{1}" "{2}" {3} {4} {5}' -f $stopFile, $statusFile, $ServiceName, $Width, $Height, $RefreshRate) -WorkingDirectory $InstallDir
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
    try {
        $trigger.Delay = 'PT5S'
    }
    catch {
        Write-Warning ("Could not set logon trigger delay: {0}" -f $_.Exception.Message)
    }
    $settings = New-ScheduledTaskSettingsSet `
        -AllowStartIfOnBatteries `
        -DontStopIfGoingOnBatteries `
        -ExecutionTimeLimit ([TimeSpan]::Zero) `
        -MultipleInstances IgnoreNew `
        -StartWhenAvailable `
        -RestartCount 3 `
        -RestartInterval (New-TimeSpan -Minutes 1)
    $taskPrincipal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited

    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Principal $taskPrincipal -Description 'Creates the Parsec virtual display only while SunshineService is running and the laptop lid is closed.' -Force | Out-Null
    Write-Host ("Registered scheduled task: {0}" -f $taskName)

    Start-ScheduledTask -TaskName $taskName
    Write-Host 'Started scheduled task; waiting for keeper state...'
    $status = $null
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        if (Test-Path -LiteralPath $statusFile) {
            $status = Get-Content -LiteralPath $statusFile -Raw -ErrorAction SilentlyContinue
            if ($status -match 'state=idle' -or ($status -match 'state=running' -and $status -match ('mode=' + [regex]::Escape($expectedMode)))) {
                break
            }
        }
    }
    if (-not $status) {
        throw "Keeper status file was not created: $statusFile"
    }
    $status1 = $status
    Write-Host '--- keeper status ---'
    Write-Host $status1.Trim()
    if ($status1 -match 'state=running' -and $status1 -notmatch ('mode=' + [regex]::Escape($expectedMode))) {
        Write-Warning ("Keeper is running, but the reported mode is not yet {0}." -f $expectedMode)
    }
    Start-Sleep -Seconds 2
    $status2 = Get-Content -LiteralPath $statusFile -Raw
    if ($status1 -eq $status2) {
        throw 'Keeper heartbeat did not advance. Check Task Scheduler history and the vdd.status file.'
    }
    Write-Host 'Keeper heartbeat is advancing.'

    if ($status1 -match 'state=running') {
        Write-Host '--- ParsecVddCtl mode ---'
        & $ctlExe mode 2>&1 | ForEach-Object { Write-Host $_.ToString() }
    }
    else {
        Write-Host 'Virtual display is idle because the lid is open. It will be created automatically when the lid closes.'
    }

    Write-Host '--- current displays (dxgi-info) ---'
    & 'D:\Sunshine\tools\dxgi-info.exe' 2>&1 |
        Select-String -Pattern 'Output Name|AttachedToDesktop|Resolution' |
        ForEach-Object { Write-Host $_.Line.Trim() }

    try {
        $shell = New-Object -ComObject WScript.Shell
        $desktop = $shell.SpecialFolders.Item('Desktop')
        $shortcutPath = Join-Path $desktop 'Sunshine Mode Switcher.lnk'
        $shortcut = $shell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $switcherExe
        $shortcut.WorkingDirectory = $InstallDir
        $shortcut.Description = 'Switch the Sunshine virtual display resolution'
        $shortcut.IconLocation = "$switcherExe,0"
        $shortcut.Save()
        Write-Host ("Desktop shortcut: {0}" -f $shortcutPath)
    }
    catch {
        Write-Warning ("Could not create desktop shortcut: {0}" -f $_.Exception.Message)
    }

    if (-not $SkipSunshineRestart) {
        $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($null -eq $service) {
            Write-Warning ("Service '{0}' not found; restart Sunshine manually." -f $ServiceName)
        }
        else {
            Write-Host ("Restarting {0} so it re-enumerates the virtual display..." -f $ServiceName)
            Restart-Service -Name $ServiceName -Force
            $service = Get-Service -Name $ServiceName
            $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(30))
            Start-Sleep -Seconds 22
            Write-Host '--- Sunshine startup log (display / configuration / errors) ---'
            $sunshineLog = 'D:\Sunshine\config\sunshine.log'
            if (Test-Path -LiteralPath $sunshineLog) {
                Select-String -LiteralPath $sunshineLog -Pattern 'Sunshine version|dd_configuration_option|Currently available display devices|device_id|display_name|friendly_name|Failed to collect path source data|Display device configuration|CLIENT CONNECTED|streaming session' |
                    Select-Object -First 60 |
                    ForEach-Object { Write-Host ("L{0}: {1}" -f $_.LineNumber, $_.Line) }
            }
            else {
                Write-Warning "Sunshine log not found at $sunshineLog"
            }
        }
    }
    Write-Host 'VDD keeper setup complete.'
}
finally {
    try { Stop-Transcript | Out-Null } catch {}
}
