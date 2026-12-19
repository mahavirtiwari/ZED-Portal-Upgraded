<#
.SYNOPSIS
  Tightens the folder and registry permissions of the V4 server (2026-12-19, security audit H-09, M-18, M-19, L-24).
  Dry run unless -Apply. Safe to run again (each step sets the same state); -Restore puts the saved permissions back.
.DESCRIPTION
  Before: the install folder inherited the drive's permissions (Users read, often Authenticated Users modify), so every app
  pool, and any local account, could read every application's files, the server settings file with all the secrets,
  the backups and each other's logs. After:

    <InstallRoot> (E:\ZedV4)         Administrators and SYSTEM only (inheritance removed); the main pool may list it (only
                                     the folder itself: Admin > Server Logs looks for the other applications' logs).
                                     Files directly in it (settings.json, VERSION.txt, package-signing.public.xml) are
                                     Administrators and SYSTEM only.
    each application folder           Administrators, SYSTEM, and its own pool READ (main, consultancy, surveillance,
                                     mobile-main, mobile-consultancy, mobile-surveillance). main also lets the other pools
                                     read its own files (not its subfolders): IIS reads main\web.config for the
                                     applications below it.
      logs\                           its own pool Modify; the main pool read (Server Logs); no longer IIS_IUSRS (all pools).
      App_Data\ and storage folders   (when inside the install folder) their current access kept, plus the pool's Modify.
    keys\                             Administrators and SYSTEM; each keys\<app> keeps its own pool's Modify.
    backups\                          Administrators, SYSTEM and the SQL Server service account (BACKUP DATABASE writes
                                     there).
    logs\ (the deploy logs)           Administrators and SYSTEM.
    ZedJobs\                          Administrators, SYSTEM, and the Zed.Jobs service account READ.
    <ReleasesRoot> (E:\Releases)      Administrators and SYSTEM.
    any other folder in <InstallRoot> its current access kept as it is (made explicit before the parent changes), and
                                     listed, so you can decide about it.
    registry Services\ZedJobs         Administrators and SYSTEM full, the Zed.Jobs service account read (its Environment
                                     value holds the connection strings and keys; before, every local user could read it).

  -Apply first saves the current permissions of every folder it changes and of the registry key (SDDL) into
  <InstallRoot>\backups\acl-<time>\acl-before.json; -Restore <that folder> -Apply puts them back. Then it changes the folders one by one
  and checks that each site still answers (-BaseUrl, unless -NoCheck): a 500.19 there means a pool lost read access;
  run -Restore at once.
  Database backup encryption is not done here (docs/SECURITY-STEPS.md, M-19).
  Windows PowerShell 5.1 or later, in an administrator PowerShell, on the server.
.EXAMPLE
  .\deploy\Set-ZedServerAcl.ps1
  Dry run: shows each folder's current permissions and the icacls commands it would run.
.EXAMPLE
  .\deploy\Set-ZedServerAcl.ps1 -Apply
.EXAMPLE
  .\deploy\Set-ZedServerAcl.ps1 -Restore E:\ZedV4\backups\acl-20261219-2130 -Apply
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = 'E:\ZedV4',
    [string]$ReleasesRoot = 'E:\Releases',
    [string]$JobsDir,
    [string]$JobsService = 'ZedJobs',
    # The SQL Server service account (default: read from the MSSQL$<instance> service).
    [string]$SqlServiceAccount,
    [string]$SqlInstance = 'SQLEXPRESS',
    [string]$BaseUrl = 'https://zedv3.qci.org.in',
    [switch]$NoCheck,
    [string]$Restore,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')
function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "   OK  $Text" -ForegroundColor Green }
function Write-Note([string]$Text) { Write-Host "   $Text" }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this in an administrator PowerShell.' }
$InstallRoot = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
if (-not $JobsDir) { $JobsDir = Join-Path $InstallRoot 'ZedJobs' }
$jobsKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$JobsService"

# Runs icacls; returns its exit code (its messages are shown, never thrown: the caller decides).
function Invoke-Icacls([string]$Path, [string[]]$IcaclsArgs) {
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $out = & icacls $Path @IcaclsArgs /C /Q 2>&1; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $previous }
    foreach ($line in @($out)) { $t = "$line".Trim(); if ($t -and $t -notmatch '^Successfully processed') { Write-Host "      icacls: $t" -ForegroundColor Yellow } }
    $global:LASTEXITCODE = 0
    $code
}

# ---------------------------------------------------------------- restore
if ($Restore) {
    $list = Join-Path $Restore 'acl-before.json'
    if (-not (Test-Path $list)) { throw "$list not found: give the acl-<time> folder that -Apply wrote." }
    Write-Step "Restore the permissions saved in $Restore$(if (-not $Apply) { ' (dry run)' })"
    # The install folder (and the other top folders) first, then the folders below them, as they were saved.
    $saved = @(Get-Content $list -Raw | ConvertFrom-Json) | Sort-Object { $_.Path.Length }
    foreach ($e in $saved) {
        Write-Note "$($e.Path) <- $($e.Sddl.Substring(0, [Math]::Min(60, $e.Sddl.Length)))..."
        if (-not $Apply) { continue }
        try {
            # A new security object: one read with Get-Acl does not write back a DACL that only has inherited entries.
            if ($e.Path -like 'HKLM:\*') {
                $sec = New-Object System.Security.AccessControl.RegistrySecurity
                $sec.SetSecurityDescriptorSddlForm($e.Sddl, 'Access')
                $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($e.Path.Substring(6), [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
                    [System.Security.AccessControl.RegistryRights]::ChangePermissions)
                try { $key.SetAccessControl($sec) } finally { $key.Close() }
            }
            else {
                $sec = New-Object System.Security.AccessControl.DirectorySecurity
                $sec.SetSecurityDescriptorSddlForm($e.Sddl, 'Access')
                (Get-Item -LiteralPath $e.Path -Force).SetAccessControl($sec)
            }
        }
        catch { Write-Host "   could not restore $($e.Path): $($_.Exception.Message)" -ForegroundColor Yellow }
    }
    if ($Apply) { Write-Ok 'restored' } else { Write-Host 'Dry run: add -Apply to restore.' -ForegroundColor Yellow }
    return
}

# ---------------------------------------------------------------- the plan
$admins = '*S-1-5-32-544'; $system = '*S-1-5-18'; $iisUsers = '*S-1-5-32-568'
$apps = [ordered]@{
    'main' = 'ZedV4-Main'; 'consultancy' = 'ZedV4-Consultancy'; 'surveillance' = 'ZedV4-Surveillance'
    'mobile-main' = 'ZedV4-Mobile-Main'; 'mobile-consultancy' = 'ZedV4-Mobile-Consultancy'; 'mobile-surveillance' = 'ZedV4-Mobile-Surveillance'
}
$mainPool = 'IIS APPPOOL\ZedV4-Main'
if (-not $SqlServiceAccount) {
    $svc = Get-CimInstance Win32_Service -Filter "Name='MSSQL`$$SqlInstance'" -ErrorAction SilentlyContinue
    $SqlServiceAccount = if ($svc -and $svc.StartName -and $svc.StartName -notmatch '^(LocalSystem|NT AUTHORITY\\SYSTEM)$') { $svc.StartName } else { "NT SERVICE\MSSQL`$$SqlInstance" }
}
# The storage folders the pools use (their *StorageRoot environment variables), resolved like the hosts do.
$storage = @{}
try {
    Import-Module WebAdministration -ErrorAction Stop
    foreach ($folder in $apps.Keys) {
        $pool = $apps[$folder]
        foreach ($e in @(Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables/add")) {
            if (-not $e -or [string]$e.name -notlike '*StorageRoot' -or -not [string]$e.value) { continue }
            $v = [string]$e.value
            $full = if ([IO.Path]::IsPathRooted($v)) { $v } else { Join-Path (Join-Path $InstallRoot $folder) $v }
            $full = [IO.Path]::GetFullPath($full).TrimEnd('\')
            if (-not $storage[$full]) { $storage[$full] = New-Object System.Collections.Generic.List[string] }
            if (-not $storage[$full].Contains($pool)) { $storage[$full].Add($pool) }
        }
    }
}
catch { Write-Host "   IIS settings not readable ($($_.Exception.Message)): storage folders are kept by the App_Data rule only." -ForegroundColor Yellow }
foreach ($folder in $apps.Keys) {
    # The hosts' defaults (App_Data\storage, App_Data\mobile-storage) when no StorageRoot is set.
    $appData = Join-Path (Join-Path $InstallRoot $folder) 'App_Data'
    if (Test-Path -LiteralPath $appData) {
        if (-not $storage[$appData]) { $storage[$appData] = New-Object System.Collections.Generic.List[string] }
        if (-not $storage[$appData].Contains($apps[$folder])) { $storage[$appData].Add($apps[$folder]) }
    }
}
$inRoot = { param($p) $p.StartsWith($InstallRoot + '\', [StringComparison]::OrdinalIgnoreCase) }

$steps = New-Object System.Collections.Generic.List[object]
function Add-Step([string]$Path, [string]$Why, [string[]]$IcaclsArgs) { $steps.Add([pscustomobject]@{ Path = $Path; Why = $Why; Args = $IcaclsArgs }) }

$known = @('main', 'consultancy', 'surveillance', 'mobile-main', 'mobile-consultancy', 'mobile-surveillance', 'keys', 'backups', 'logs')
$jobsInRoot = & $inRoot ([IO.Path]::GetFullPath($JobsDir).TrimEnd('\'))
if ($jobsInRoot) { $known += (Split-Path -Leaf $JobsDir) }
$others = @(Get-ChildItem -LiteralPath $InstallRoot -Directory -Force -ErrorAction SilentlyContinue | Where-Object { $known -notcontains $_.Name })

# 1. Keep what works today below the folders that change: other folders, App_Data and storage inside the install folder.
foreach ($o in $others) { Add-Step $o.FullName 'not a V4 folder this script knows: its current access is kept (made explicit)' @('/inheritance:d') }
foreach ($s in $storage.Keys) {
    if (-not (& $inRoot $s) -or -not (Test-Path -LiteralPath $s)) { continue }
    Add-Step $s "storage of $($storage[$s] -join ', '): current access kept" @('/inheritance:d')
    foreach ($p in $storage[$s]) { Add-Step $s "storage: $p Modify" @('/grant', "IIS APPPOOL\$($p):(OI)(CI)M") }
}
# 2. The application folders.
$iisReadable = [bool](Get-Module WebAdministration)
foreach ($folder in $apps.Keys) {
    $dir = Join-Path $InstallRoot $folder
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    if ($iisReadable -and -not (Test-Path "IIS:\AppPools\$($apps[$folder])")) { Write-Host "   $dir`: app pool $($apps[$folder]) does not exist; the folder is left as it is." -ForegroundColor Yellow; continue }
    $pool = "IIS APPPOOL\$($apps[$folder])"
    Add-Step $dir "own pool read only" @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F", "$($pool):(OI)(CI)RX")
    if ($folder -eq 'main') { Add-Step $dir 'the other pools read main''s own files (IIS reads main\web.config for the applications below it)' @('/grant', "$($iisUsers):(OI)(NP)(RX)") }
    $logs = Join-Path $dir 'logs'
    if (Test-Path -LiteralPath $logs) {
        Add-Step $logs 'no longer readable by every pool' @('/remove:g', $iisUsers)
        Add-Step $logs 'own pool writes its logs' @('/grant', "$($pool):(OI)(CI)M")
        if ($folder -ne 'main') { Add-Step $logs 'main pool reads them (Admin > Server Logs)' @('/grant', "$($mainPool):(OI)(CI)RX") }
    }
}
# 3. keys, backups, deploy logs, Zed.Jobs, releases.
$keys = Join-Path $InstallRoot 'keys'
if (Test-Path -LiteralPath $keys) {
    foreach ($k in @(Get-ChildItem -LiteralPath $keys -Directory -Force)) {
        if ($apps.Contains($k.Name)) { Add-Step $k.FullName 'own pool keeps its keys' @('/grant', "IIS APPPOOL\$($apps[$k.Name]):(OI)(CI)M") }
        else { Add-Step $k.FullName 'unknown keys folder: current access kept' @('/inheritance:d') }
    }
    Add-Step $keys 'Administrators and SYSTEM' @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F")
}
$backups = Join-Path $InstallRoot 'backups'
if (Test-Path -LiteralPath $backups) { Add-Step $backups "Administrators, SYSTEM, $SqlServiceAccount (database backups)" @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F", "$($SqlServiceAccount):(OI)(CI)M") }
$deployLogs = Join-Path $InstallRoot 'logs'
if (Test-Path -LiteralPath $deployLogs) { Add-Step $deployLogs 'deploy logs: Administrators and SYSTEM' @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F") }
if (Test-Path -LiteralPath $JobsDir) {
    Add-Step $JobsDir "Zed.Jobs: NT SERVICE\$JobsService read" @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F", "NT SERVICE\$($JobsService):(OI)(CI)RX")
}
if (Test-Path -LiteralPath $ReleasesRoot) { Add-Step $ReleasesRoot 'packages: Administrators and SYSTEM' @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F") }
# 4. The install folder itself, last.
Add-Step $InstallRoot 'Administrators and SYSTEM; files in it (settings.json) no longer readable by others' @('/inheritance:r', '/grant:r', "$($admins):(OI)(CI)F", "$($system):(OI)(CI)F")
Add-Step $InstallRoot 'main pool lists it (this folder only: Server Logs finds the other applications)' @('/grant', "$($mainPool):(RX)")

# ---------------------------------------------------------------- show
Write-Step "Folders$(if (-not $Apply) { ' (dry run: nothing changes)' })"
Write-Note "SQL Server service account: $SqlServiceAccount"
if ($others.Count) { Write-Host "   Other folders in $InstallRoot (kept as they are; check them): $(@($others | ForEach-Object Name) -join ', ')" -ForegroundColor Yellow }
foreach ($p in @($storage.Keys | Sort-Object)) { Write-Note ("storage {0} ({1}){2}" -f $p, ($storage[$p] -join ', '), $(if (& $inRoot $p) { ' inside the install folder: move it out (docs/SECURITY-STEPS.md L-22)' } else { '' })) }
$shown = @{}
foreach ($s in $steps) {
    if (-not $shown[$s.Path]) {
        $shown[$s.Path] = $true
        Write-Host ''
        Write-Host "   $($s.Path)  now:" -ForegroundColor White
        & icacls $s.Path 2>$null | Select-Object -SkipLast 2 | ForEach-Object { Write-Host "      $($_.Replace($s.Path, '').Trim())" -ForegroundColor DarkGray }
    }
    Write-Host ("      -> icacls `"{0}`" {1}   ({2})" -f $s.Path, ($s.Args -join ' '), $s.Why)
}
$hasJobsKey = Test-Path $jobsKey
Write-Step 'Registry'
if ($hasJobsKey) {
    Write-Note "$jobsKey  now:"
    (Get-Acl $jobsKey).Access | ForEach-Object { Write-Host "      $($_.IdentityReference): $($_.RegistryRights)$(if ($_.IsInherited) { ' (inherited)' })" -ForegroundColor DarkGray }
    Write-Note "-> Administrators and SYSTEM full control, NT SERVICE\$JobsService read; inheritance removed"
}
else { Write-Note "$jobsKey does not exist (no Zed.Jobs service here): skipped." }

if (-not $Apply) { Write-Host ''; Write-Host 'Dry run finished: nothing was changed. Add -Apply to change the permissions (saved first for -Restore).' -ForegroundColor Yellow; return }

# ---------------------------------------------------------------- apply
$saveDir = Join-Path $InstallRoot ('backups\acl-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $saveDir | Out-Null
# The access part of each security descriptor (SDDL), for -Restore; the registry key's too.
$before = New-Object System.Collections.Generic.List[object]
foreach ($p in @($steps | ForEach-Object Path | Select-Object -Unique)) { $before.Add([pscustomobject]@{ Path = $p; Sddl = (Get-Acl -LiteralPath $p).GetSecurityDescriptorSddlForm('Access') }) }
if ($hasJobsKey) { $before.Add([pscustomobject]@{ Path = $jobsKey; Sddl = (Get-Acl $jobsKey).GetSecurityDescriptorSddlForm('Access') }) }
ConvertTo-Json -InputObject $before.ToArray() -Depth 3 | Set-Content (Join-Path $saveDir 'acl-before.json') -Encoding UTF8
Write-Ok "current permissions saved in $saveDir (undo: .\deploy\Set-ZedServerAcl.ps1 -Restore $saveDir -Apply)"

function Test-Sites {
    if ($NoCheck -or -not $BaseUrl) { return }
    Enable-ZedTls12
    foreach ($path in '/', '/Consultancy/', '/surveillance/') {
        try { $r = Invoke-WebRequest -Uri ($BaseUrl.TrimEnd('/') + $path) -UseBasicParsing -TimeoutSec 60 -MaximumRedirection 5; $code = [int]$r.StatusCode }
        catch { $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 } }
        if ($code -ge 500 -or $code -eq 0) { throw "$BaseUrl$path answers $code after the change. Run at once: .\deploy\Set-ZedServerAcl.ps1 -Restore $saveDir -Apply" }
    }
}

Write-Step 'Changing the folders'
foreach ($s in $steps) {
    $code = Invoke-Icacls $s.Path $s.Args
    if ($code -ne 0) { throw "icacls $($s.Args -join ' ') failed on $($s.Path) (exit code $code). Undo: .\deploy\Set-ZedServerAcl.ps1 -Restore $saveDir -Apply" }
    Write-Ok "$($s.Path): $($s.Why)"
}
Test-Sites
if ($hasJobsKey) {
    Write-Step 'Registry'
    $acl = Get-Acl $jobsKey
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($r in @($acl.Access | Where-Object { -not $_.IsInherited })) { $acl.RemoveAccessRuleSpecific($r) }
    $inherit = [Security.AccessControl.InheritanceFlags]::ContainerInherit
    $none = [Security.AccessControl.PropagationFlags]::None
    foreach ($who in @((New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'), (New-Object Security.Principal.SecurityIdentifier 'S-1-5-18'))) {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule($who, 'FullControl', $inherit, $none, 'Allow')))
    }
    $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule("NT SERVICE\$JobsService", 'ReadKey', $inherit, $none, 'Allow')))
    Set-Acl -LiteralPath $jobsKey -AclObject $acl
    Write-Ok "${jobsKey}: Administrators, SYSTEM, NT SERVICE\$JobsService (read). The running service is not touched (Windows reads the key as SYSTEM when it starts the service)."
}
Write-Host ''
Write-Host "Done. Check: icacls $InstallRoot ; Admin > Server Logs on the main portal lists every application. Undo: .\deploy\Set-ZedServerAcl.ps1 -Restore $saveDir -Apply" -ForegroundColor Green
