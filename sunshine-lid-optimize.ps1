#requires -Version 5.1
<#
.SYNOPSIS
    Optimize this PC for Sunshine streaming while the laptop lid is closed.

.DESCRIPTION
    Applies two layers of changes:
      1. Current Windows power scheme (AC and battery):
         - Lid close action: Do nothing
         - Turn off display: Never
         - Sleep: Never
         - Hibernate: Never
      2. Sunshine configuration for this machine:
         - dd_configuration_option = ensure_active, so Sunshine activates the
           display before capturing if Windows has marked it inactive.
         - By default the capture target is left on Automatic (the primary
           display). The VDD keeper creates the Parsec virtual display only
           while SunshineService is running and the lid is closed, and removes
           it when the lid opens or the service stops. Sunshine therefore uses
           the internal panel when open and the virtual display when closed.
         - Resolution, refresh rate and HDR management are disabled so Sunshine
           leaves the virtual display at the mode maintained by the VDD keeper
           (3200x1800@144) and does not try to switch it to an unsupported
           client refresh rate such as 120 Hz.
         - Use -OutputName <device_id> only if you want to pin capture to one
           specific display again.
         - Restart the SunshineService so the new settings take effect.

    Run from an elevated PowerShell ("Run as administrator").
    Use -WhatIf to preview every change without modifying anything.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\sunshine-lid-optimize.ps1 -WhatIf

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\sunshine-lid-optimize.ps1
#>
[CmdletBinding()]
param(
    [string]$SunshineDir = 'D:\Sunshine',
    [string]$OutputName = '',
    [string]$ServiceName = 'SunshineService',
    [switch]$SkipPower,
    [switch]$SkipSunshine,
    [switch]$NoRestart,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'

function Assert-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Administrator privileges are required. Open PowerShell with "Run as administrator" and run this script again. Use -WhatIf to preview without elevation.'
    }
}

if (-not $WhatIf) {
    Assert-Administrator
}

$script:PowerFailures = New-Object System.Collections.Generic.List[string]

function Invoke-PowerCfg {
    param(
        [string[]]$PowerArgs,
        [string]$Label
    )

    $commandLine = 'powercfg ' + ($PowerArgs -join ' ')
    if ($WhatIf) {
        Write-Host ("[WhatIf] {0}    # {1}" -f $commandLine, $Label)
        return
    }

    $output = & powercfg.exe @PowerArgs 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        $message = ("{0} -> powercfg exit {1}: {2}" -f $Label, $LASTEXITCODE, $output.Trim())
        $script:PowerFailures.Add($message)
        Write-Warning $message
    }
    else {
        Write-Host ("OK: {0}" -f $Label)
    }
}

if (-not $SkipPower) {
    Write-Host '=== Windows power policy (current scheme, AC + battery) ==='
    $schemeText = (& powercfg.exe /getactivescheme 2>&1 | Out-String)
    $guidMatch = [regex]::Match($schemeText, '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}')
    if (-not $guidMatch.Success) {
        throw "Unable to determine the active power scheme GUID. powercfg said: $schemeText"
    }
    $activeScheme = $guidMatch.Value
    Write-Host ("Active scheme: {0}" -f $activeScheme)

    # GUIDs are language independent (the UI is localized, the GUIDs are not).
    $settings = @(
        [pscustomobject]@{
            Name  = 'Lid close action = Do nothing'
            Sub   = '4f971e89-eebd-4455-a8de-9e59040e7347' # SUB_BUTTONS
            Set   = '5ca83367-6e45-459f-a27b-476b1d01c936' # LIDACTION
            Value = '0'
        },
        [pscustomobject]@{
            Name  = 'Turn off display = Never'
            Sub   = '7516b95f-f776-4464-8c53-06167f40cc99' # SUB_VIDEO
            Set   = '3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e' # VIDEOIDLE
            Value = '0'
        },
        [pscustomobject]@{
            Name  = 'Sleep = Never'
            Sub   = '238c9fa8-0aad-41ed-83f4-97be242c8f20' # SUB_SLEEP
            Set   = '29f6c1db-86da-48c5-9fdb-f2b67b1f44da' # STANDBYIDLE
            Value = '0'
        },
        [pscustomobject]@{
            Name  = 'Hibernate = Never'
            Sub   = '238c9fa8-0aad-41ed-83f4-97be242c8f20' # SUB_SLEEP
            Set   = '9d7815a6-7ee4-497e-8888-515a05f02364' # HIBERNATEIDLE
            Value = '0'
        }
    )

    foreach ($setting in $settings) {
        Invoke-PowerCfg -PowerArgs @('/setacvalueindex', $activeScheme, $setting.Sub, $setting.Set, $setting.Value) -Label ("{0} (AC)" -f $setting.Name)
        Invoke-PowerCfg -PowerArgs @('/setdcvalueindex', $activeScheme, $setting.Sub, $setting.Set, $setting.Value) -Label ("{0} (battery)" -f $setting.Name)
    }

    Invoke-PowerCfg -PowerArgs @('/setactive', $activeScheme) -Label 'Re-activate the modified power scheme'

    if (-not $WhatIf -and $script:PowerFailures.Count -eq 0) {
        Write-Host ''
        Write-Host '--- Effective values for this scheme ---'
        $schemeKey = "HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\$activeScheme"
        foreach ($setting in $settings) {
            $valueKey = Join-Path $schemeKey ("{0}\{1}" -f $setting.Sub, $setting.Set)
            $props = Get-ItemProperty -LiteralPath $valueKey -ErrorAction SilentlyContinue
            if ($null -ne $props) {
                Write-Host ("{0}: AC={1}, DC={2}" -f $setting.Name, $props.ACSettingIndex, $props.DCSettingIndex)
            }
        }
    }
}

if (-not $SkipSunshine) {
    Write-Host ''
    Write-Host '=== Sunshine display settings ==='
    $configPath = Join-Path $SunshineDir 'config\sunshine.conf'
    if (-not (Test-Path -LiteralPath $configPath)) {
        throw ("Sunshine configuration not found: {0}" -f $configPath)
    }

    $desired = [ordered]@{}
    if (-not [string]::IsNullOrWhiteSpace($OutputName)) {
        $desired['output_name'] = $OutputName
    }
    $desired['dd_configuration_option'] = 'ensure_active'
    $desired['dd_resolution_option'] = 'disabled'
    $desired['dd_refresh_rate_option'] = 'disabled'
    $desired['dd_hdr_option'] = 'disabled'
    $managedKeys = @(
        'output_name',
        'dd_configuration_option',
        'dd_resolution_option',
        'dd_manual_resolution',
        'dd_refresh_rate_option',
        'dd_manual_refresh_rate',
        'dd_hdr_option'
    )

    $lines = @(Get-Content -LiteralPath $configPath -Encoding UTF8)
    $newLines = New-Object System.Collections.Generic.List[string]
    $sectionComment = '# Keep an active capture target while the laptop lid is closed'
    foreach ($line in $lines) {
        if ($line.Trim() -eq $sectionComment) {
            continue # drop the old marker; it is re-added once below
        }
        $keyMatch = [regex]::Match($line, '^\s*([A-Za-z0-9_]+)\s*=')
        if ($keyMatch.Success -and ($desired.Contains($keyMatch.Groups[1].Value) -or ($managedKeys -contains $keyMatch.Groups[1].Value))) {
            continue # drop the old value; it is re-added below
        }
        $newLines.Add($line)
    }
    while ($newLines.Count -gt 0 -and $newLines[$newLines.Count - 1].Trim() -eq '') {
        $newLines.RemoveAt($newLines.Count - 1)
    }
    if ($newLines.Count -gt 0) {
        $newLines.Add('')
    }
    $newLines.Add($sectionComment)
    foreach ($key in $desired.Keys) {
        $newLines.Add(("{0} = {1}" -f $key, $desired[$key]))
    }
    $newText = (($newLines -join "`r`n") + "`r`n")
    $currentText = [System.IO.File]::ReadAllText($configPath)

    if ($currentText -eq $newText) {
        Write-Host ("Sunshine config already up to date: {0}" -f $configPath)
    }
    elseif ($WhatIf) {
        Write-Host ("[WhatIf] Update {0}" -f $configPath)
        foreach ($key in $desired.Keys) {
            Write-Host ("[WhatIf]   set {0} = {1}" -f $key, $desired[$key])
        }
    }
    else {
        $backupPath = ("{0}.bak-{1}" -f $configPath, (Get-Date -Format 'yyyyMMdd-HHmmss'))
        Copy-Item -LiteralPath $configPath -Destination $backupPath
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($configPath, $newText, $utf8NoBom)
        Write-Host ("Updated {0}" -f $configPath)
        Write-Host ("Backup saved to {0}" -f $backupPath)
    }

    if ($NoRestart) {
        Write-Host 'Skipped restart (-NoRestart). Restart SunshineService manually to apply.'
    }
    elseif ($WhatIf) {
        Write-Host ("[WhatIf] Restart-Service -Name {0}" -f $ServiceName)
    }
    else {
        $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($null -eq $service) {
            Write-Warning ("Service '{0}' was not found. Restart Sunshine manually so it reloads its config." -f $ServiceName)
        }
        else {
            Write-Host ("Restarting {0} ..." -f $ServiceName)
            Restart-Service -Name $ServiceName -Force
            $service = Get-Service -Name $ServiceName
            $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(30))
            Write-Host ("{0} is running." -f $ServiceName)
        }
    }
}

Write-Host ''
if ($script:PowerFailures.Count -gt 0) {
    Write-Warning 'Some power settings could not be applied:'
    foreach ($failure in $script:PowerFailures) {
        Write-Warning ("  {0}" -f $failure)
    }
}
elseif ($WhatIf) {
    Write-Host 'Preview only. Nothing was changed.'
}
else {
    Write-Host 'Done. Test by starting a Moonlight stream, then closing the lid and waiting more than 5 minutes.'
}
