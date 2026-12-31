#requires -Version 5.1
<#
.SYNOPSIS
    Rebuild the three executables in sunshine-vdd from their C# sources.

.DESCRIPTION
    Uses the .NET Framework C# compiler that ships with Windows.
    Requires Windows PowerShell 5.1 and .NET Framework 4.x.
    Run this if you changed ParsecVddCtl.cs or SunshineModeSwitcher.cs,
    then rerun sunshine-vdd\setup-vdd-keeper.ps1 from an elevated shell
    to deploy the new binaries to D:\Sunshine\vdd.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'sunshine-vdd'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "C# compiler not found: $csc"
}

function Invoke-CscBuild {
    param(
        [string]$Output,
        [string]$Label,
        [string[]]$Arguments
    )
    Write-Host ("Compiling {0} ..." -f $Label)
    & $csc @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw ("Compilation failed: {0}" -f $Label)
    }
    if (-not (Test-Path -LiteralPath $Output)) {
        throw ("Missing build output: {0}" -f $Output)
    }
    Write-Host ("Built {0}" -f $Output)
}

$ctl = Join-Path $src 'ParsecVddCtl.exe'
$keeper = Join-Path $src 'ParsecVddKeeper.exe'
$switcher = Join-Path $src 'SunshineModeSwitcher.exe'
$keeperSource = Join-Path $src 'ParsecVddCtl.cs'
$switcherSource = Join-Path $src 'SunshineModeSwitcher.cs'

foreach ($file in @($keeperSource, $switcherSource)) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw ("Source file is missing: {0}" -f $file)
    }
}

Invoke-CscBuild -Output $ctl -Label 'ParsecVddCtl.exe' -Arguments @(
    '/nologo', '/target:exe', '/platform:x64', '/optimize+',
    ('/out:' + $ctl), $keeperSource
)

Invoke-CscBuild -Output $keeper -Label 'ParsecVddKeeper.exe' -Arguments @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+',
    ('/out:' + $keeper), $keeperSource
)

Invoke-CscBuild -Output $switcher -Label 'SunshineModeSwitcher.exe' -Arguments @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    ('/out:' + $switcher), $switcherSource
)

Write-Host 'Build complete.'
