<#
.SYNOPSIS
  Changes how the portals and the mobile hosts keep passwords (Security__Passwords), for all six at the same moment:
  -Mode Dual is the way back from Migrate, -Mode Migrate goes on again. Dry run unless -Apply. docs/PASSWORDS.md.

.DESCRIPTION
  Nobody's password changes, in either direction:
    Migrate   only a salted hash is kept; an account's readable password is replaced by a random value at its next sign-in.
    Dual      as before: a password set from now on is also kept in readable form. An account that already moved signs in
              with its hash; its readable password does not come back.
  Steps: the settings file (Common section, a copy of the previous file next to it), then the environment of the app pools
  ZedV4-*, which are all stopped, changed and started again: the sites are away for some seconds and people stay signed in.
  For Migrate it first checks that every application may read and write the password hashes, and stops if one may not.
  A deployment does not change a mode set with this script. HashOnly is not offered: that is a later, separate step.
  Windows PowerShell 5.1 or later, in an administrator PowerShell on the server.

.EXAMPLE
  .\deploy\Set-ZedPasswordMode.ps1 -Mode Dual
  Shows what would change.
.EXAMPLE
  .\deploy\Set-ZedPasswordMode.ps1 -Mode Dual -Apply
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Dual', 'Migrate')][string]$Mode,
    [string]$Settings = 'E:\ZedV4\settings.json',
    [string]$SqlServer = '.\SQLEXPRESS',
    [string]$DatabasePrefix = 'ZEDV4_',
    [System.Management.Automation.PSCredential]$SqlCredential,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')
if ($Apply -and -not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this in an administrator PowerShell.'
}
if (-not (Test-Path -LiteralPath $Settings)) { throw "Settings file $Settings is missing." }

$json = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
Write-Host "== Security__Passwords -> $Mode ($(if ($Apply) { 'APPLY' } else { 'dry run' }))" -ForegroundColor Cyan
$modes = Get-ZedPasswordModes $json
foreach ($app in $modes.Keys) { Write-Host ("   {0,-19} {1} in the settings file" -f $app, $modes[$app]) }

if ($Mode -eq 'Migrate') {
    $problems = Get-ZedPasswordBlockers $json $SqlServer $DatabasePrefix $SqlCredential
    if ($problems.Count) {
        foreach ($p in $problems) { Write-Host "   - $p" -ForegroundColor Red }
        throw 'Not changed: people could not sign in to these applications in Migrate.'
    }
    Write-Host '   OK  every application may read and write the password hashes' -ForegroundColor Green
}

# The app pools on this machine.
$pools = @()
if (Get-Module -ListAvailable WebAdministration) {
    Import-Module WebAdministration
    $pools = @($ZedPasswordApps.Keys | ForEach-Object { $ZedPasswordApps[$_].Pool } | Where-Object { Test-Path "IIS:\AppPools\$_" })
}
Write-Host "   app pools to change and restart: $(if ($pools.Count) { $pools -join ', ' } else { 'none on this machine' })"
if (-not $Apply) { Write-Host '   Dry run: nothing was changed. Add -Apply.' -ForegroundColor Yellow; return }

Set-ZedPasswordModeValue $json $Mode 'Set-ZedPasswordMode.ps1'
$copy = Save-ZedSettings $json $Settings
Write-Host "   OK  $Settings changed (previous file: $copy)" -ForegroundColor Green

$failed = @()
$running = @($pools | Where-Object { (Get-WebAppPoolState $_).Value -eq 'Started' })
try {
    foreach ($pool in $running) { Stop-WebAppPool $pool }
    foreach ($pool in $running) { for ($i = 0; $i -lt 60 -and (Get-WebAppPoolState $pool).Value -ne 'Stopped'; $i++) { Start-Sleep -Milliseconds 500 } }
    foreach ($pool in $pools) {
        try {
            $filter = "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables"
            $apphost = 'MACHINE/WEBROOT/APPHOST'
            if (Get-WebConfiguration -PSPath $apphost -Filter "$filter/add[@name='$ZedPasswordKey']") {
                Set-WebConfigurationProperty -PSPath $apphost -Filter "$filter/add[@name='$ZedPasswordKey']" -Name value -Value $Mode
            }
            else { Add-WebConfigurationProperty -PSPath $apphost -Filter $filter -Name '.' -Value @{ name = $ZedPasswordKey; value = $Mode } }
        }
        catch { $failed += "$pool not changed: $($_.Exception.Message)" }
    }
}
finally {
    # Whatever happened, the sites come back.
    foreach ($pool in $running) {
        try {
            Start-WebAppPool $pool
            for ($i = 0; $i -lt 60 -and (Get-WebAppPoolState $pool).Value -ne 'Started'; $i++) { Start-Sleep -Milliseconds 500 }
            Write-Host "   OK  $pool restarted with $Mode" -ForegroundColor Green
        }
        catch { $failed += "$pool not started: $($_.Exception.Message)" }
    }
}
if ($failed.Count) { foreach ($f in $failed) { Write-Host "   FAILED $f" -ForegroundColor Red }; throw 'Not every app pool was changed: run this again.' }
Write-Host "   Done: Security__Passwords is $Mode. Now sign in once on each portal to check." -ForegroundColor Green
