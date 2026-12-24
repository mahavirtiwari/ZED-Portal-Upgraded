<#
.SYNOPSIS
  Updates an installed V4 server from Git in one run: build, back up, migrate, install, test, and roll back the files
  if the test fails. Dry run unless -Apply.

.DESCRIPTION
  For a server where V4 is already installed (staging: docs/STAGING.md section 4; production: docs/CUTOVER.md). It uses
  the other deploy scripts and adds the backup and the rollback of the files:

    1. Checks       administrator, Git / .NET 10 SDK / Node.js (when it builds), the settings file, free disk space,
                    no folder on a temporary disk; shows the installed version and the commit to install.
    2. Build        Build-ZedRelease.ps1 -Ref <branch, tag or commit> into <ReleasesRoot> (tests included unless
                    -SkipTests). Or -Package: an existing package folder or .zip (its .sha256 is checked when present;
                    with a package public key, its .sig too: docs/SECURITY-STEPS.md H-08).
    3. Backup       copies each application folder to be replaced (and Zed.Jobs with -IncludeJobs) to
                    <InstallRoot>\backups\<time>\ (logs\ left out) with backup.json. Then, before the migrations, a
                    database backup (BACKUP DATABASE ... WITH COPY_ONLY, and COMPRESSION where the edition has it; the
                    log chain and the DBA's own backups are not disturbed) of each database the migrations change:
                    ZEDCS_V2_LIVE, ZED_CONSULTANT and ZED_SURVEILLANCE, with -DatabasePrefix their prefixed names. The
                    files go to -DatabaseBackupDir: by default <InstallRoot>\backups\<time>\database when SQL Server runs
                    on this machine (its service account gets Modify there); for SQL Server on another machine
                    -DatabaseBackupDir is required (a folder on that machine or a share its service account can write).
                    The file rollback cannot undo migrations; these backups can (RESTORE DATABASE ... WITH REPLACE, with
                    the portals stopped). -SkipDatabaseBackup leaves them out (not advised); -SkipMigrations needs none.
                    Those in the backup folders stay for the newest -KeepDatabaseBackups updates (default 2).
    4. Migrations   Invoke-ZedDatabaseScripts.ps1 -Apply -SkipFixes (the migrations are additive and safe to re-run;
                    -IncludeMailOutbox runs 0003 again, which the Email Templates need once). -SkipMigrations skips it.
    5. Install      Install-ZedIis.ps1 -Apply for -Apps (default: the three web portals; -IncludeMobile adds the three
                    mobile hosts). App pool settings come from the settings file as before.
    6. Jobs         with -IncludeJobs: stops the Zed.Jobs service, replaces its files, starts it again. The server's
                    appsettings*.json (the jobs switched on there) are kept; the repository's appsettings.json is put
                    beside them as appsettings.package.json, to compare for new entries.
    2c. Passwords   (2026-12-24, docs/PASSWORDS.md) once: Security__Passwords in the settings file goes from Dual (or not set)
                    to Migrate for all six applications together, after a check that every one of them may read and write
                    the password hashes. If the check finds a problem, it stays Dual, the reason is shown and the update
                    goes on. If the update fails, the previous settings file is put back. After it has been moved once, a
                    Dual in the settings file is somebody's choice and stays: Set-ZedPasswordMode.ps1 changes it by hand.
    7. Test         Test-ZedDeployment.ps1 against -BaseUrl, for the applications installed. When step 5, 6 or 7 fails
                    (also an install that stops half way), the files of step 3 are put back, app_offline.htm is removed
                    and the pools restarted (unless -NoAutoRollback). The database changes stay: they are additive and
                    the previous version runs on them.

  Faster updates (2026-12-02):
    - Prebuilt package. Without -Package (and without -NoPrebuilt) the Checks ask GitHub for release pkg-<first 12
      characters of the commit to install> (Publish-ZedPackage.ps1 makes it on the development PC after the tests), with
      the credential git already holds for the repository. When it is there, its zip is downloaded to
      <ReleasesRoot>\downloads (a dry run downloads it too; the update then reuses it), its SHA-256 is checked, and its
      VERSION.txt must name that commit; it is then installed as with -Package, and nothing is built here. No release, no
      credential, a download error or a check that fails: the reason is shown and the commit is built here as before.
      2026-12-19 (H-08): with a package public key (<InstallRoot>\package-signing.public.xml or -PackagePublicKey) the
      release must also hold zed-<version>.zip.sig, signed by the development PC's key for that zip and that commit; a
      missing or invalid signature counts as a failed check (built here instead). Without a key: as before, with a warning.
    - Changed applications only. The package is compared with what is installed (Install-ZedIis.ps1 -ListChanged: the
      files, the app pool settings and environment variables, the IIS application; for Zed.Jobs its files, the kept
      settings left out). Only the applications that differ are backed up, stopped, copied and restarted; the others are
      "unchanged, left running". -InstallAll installs all of them, as before. The smoke test still covers every one.
    - Changed migrations only: Invoke-ZedDatabaseScripts.ps1 skips a migration whose file is unchanged since it last
      succeeded on that database and whose objects are there. -RunAllMigrations runs every one, as before.
    - A dry run no longer needs an administrator (it changes nothing); -Apply still does.

  -Rollback <backup folder> -Apply puts a backup back by hand (for example the day after an update).
  -Environment Production (default: https://zedv3.qci.org.in, site ZEDV4, the ZEDV4_ databases on .\SQLEXPRESS) or
  Staging (the same, with the test checks) chooses the site, the database prefix, the address and the test options;
  every one of them can also be given on its own. Production needs the server's settings file set for Production
  first (docs/PRODUCTION.md): with the test settings still there, the smoke test fails and the update is rolled back. Log: <InstallRoot>\logs\update-<time>.log.
  Windows PowerShell 5.1 or later, in an administrator PowerShell.

.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1
  Dry run on production: shows the installed version, the commit main points at and the database plan. Nothing changes.
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -Apply -IncludeMailOutbox
  Production: builds main, backs up, runs the migrations (and 0003 again), installs the three portals, tests.
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -Ref 254cfd6 -IncludeMobile -IncludeJobs -Apply
  A chosen commit, with the mobile hosts and Zed.Jobs.
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -Package E:\Releases\zed-2026.10.24-1700-254cfd6.zip -Apply
  Installs a package built elsewhere (Build-ZedRelease.ps1 on a build PC), without building on the server.
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -IncludeMobile -IncludeJobs -NoPrebuilt -InstallAll -RunAllMigrations -Apply
  As before 2026-12-02: builds on the server, runs every migration and installs every application.
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -Rollback E:\ZedV4\backups\20261024-1712 -Apply
.EXAMPLE
  .\deploy\Update-ZedFromGit.ps1 -Environment Production -SqlServer PRODSQL01 -DatabaseBackupDir F:\SqlBackups\ZedUpdate -Settings E:\ZedV4\settings.json -Apply
  SQL Server on another machine: the database backups go to F:\SqlBackups\ZedUpdate on PRODSQL01.
#>
[CmdletBinding(DefaultParameterSetName = 'Update')]
param(
    [ValidateSet('Production', 'Staging')][string]$Environment = 'Production',
    [Parameter(ParameterSetName = 'Update')][string]$Ref = 'main',
    [Parameter(ParameterSetName = 'Update')][string]$RepoUrl = 'https://github.com/mahavirtiwari/ZED-Portal-Upgraded.git',
    # A package folder or .zip to install instead of building one.
    [Parameter(ParameterSetName = 'Update')][string]$Package,
    [Parameter(ParameterSetName = 'Update')][string]$ReleasesRoot = 'E:\Releases',
    [Parameter(ParameterSetName = 'Update')]
    [ValidateSet('Main', 'Consultancy', 'Surveillance', 'MobileMain', 'MobileConsultancy', 'MobileSurveillance')]
    [string[]]$Apps = @('Main', 'Consultancy', 'Surveillance'),
    [Parameter(ParameterSetName = 'Update')][switch]$IncludeMobile,
    [Parameter(ParameterSetName = 'Update')][switch]$IncludeJobs,
    [Parameter(ParameterSetName = 'Update')][switch]$IncludeMailOutbox,
    [Parameter(ParameterSetName = 'Update')][switch]$SkipMigrations,
    # Folder for the database backups taken before the migrations, as SQL Server sees it (on the SQL Server machine).
    [Parameter(ParameterSetName = 'Update')][string]$DatabaseBackupDir,
    [Parameter(ParameterSetName = 'Update')][switch]$SkipDatabaseBackup,
    [Parameter(ParameterSetName = 'Update')][switch]$SkipTests,
    [Parameter(ParameterSetName = 'Update')][switch]$NoAutoRollback,
    # Build on this server even when GitHub has a prebuilt package of the commit (release pkg-<commit>).
    [Parameter(ParameterSetName = 'Update')][switch]$NoPrebuilt,
    # 2026-12-19 (security audit H-08): the package public key (New-ZedPackageSigningKey.ps1). Default:
    # <InstallRoot>\package-signing.public.xml when it exists. With a key, only packages signed by it are installed: an
    # unsigned or changed prebuilt package is refused and the commit is built here instead; -Package needs its .sig too.
    [Parameter(ParameterSetName = 'Update')][string]$PackagePublicKey,
    # With a package public key: install a -Package that carries no valid signature anyway (a package built by hand).
    [Parameter(ParameterSetName = 'Update')][switch]$AllowUnsignedPackage,
    # Install every application (and Zed.Jobs with -IncludeJobs), also those already installed exactly as in the package.
    [Parameter(ParameterSetName = 'Update')][switch]$InstallAll,
    # Run every migration, also those unchanged since they last succeeded on the database.
    [Parameter(ParameterSetName = 'Update')][switch]$RunAllMigrations,
    [Parameter(ParameterSetName = 'Update')][int]$KeepReleases = 5,
    [Parameter(ParameterSetName = 'Update')][int]$KeepDatabaseBackups = 2,
    [Parameter(Mandatory, ParameterSetName = 'Rollback')][string]$Rollback,
    [string]$Settings = 'E:\ZedV4\settings.json',
    [string]$InstallRoot = 'E:\ZedV4',
    [string]$SiteName,
    [string]$SqlServer,
    [System.Management.Automation.PSCredential]$SqlCredential,
    [string]$DatabasePrefix,
    [string]$BaseUrl,
    [string]$JobsService = 'ZedJobs',
    [string]$JobsDir,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')
# No Set-StrictMode here: it would carry over into Install-ZedIis.ps1 and the other scripts this one runs, which are
# not written for it (Install-ZedIis reads $app.System, absent on the web portals).
$deployDir = $PSScriptRoot
$timestamp = Get-Date -Format 'yyyyMMdd-HHmm'
$started = Get-Date

# Per environment; anything given on the command line wins.
$preset = @{
    # Production is https://zedv3.qci.org.in on this server (2026-11-06, docs/PRODUCTION.md): site ZEDV4, the ZEDV4_ databases
    # on .\SQLEXPRESS. Staging keeps the same site with the test checks (noindex), for a test copy set up like before.
    Production = @{ SiteName = 'ZEDV4'; DatabasePrefix = 'ZEDV4_'; SqlServer = '.\SQLEXPRESS'; BaseUrl = 'https://zedv3.qci.org.in'; Trust = $true; NoIndex = $false }
    Staging    = @{ SiteName = 'ZEDV4'; DatabasePrefix = 'ZEDV4_'; SqlServer = '.\SQLEXPRESS'; BaseUrl = 'https://zedv3.qci.org.in'; Trust = $true; NoIndex = $true }
}[$Environment]
if (-not $PSBoundParameters.ContainsKey('SiteName')) { $SiteName = $preset.SiteName }
if (-not $PSBoundParameters.ContainsKey('DatabasePrefix')) { $DatabasePrefix = $preset.DatabasePrefix }
if (-not $SqlServer) { $SqlServer = $preset.SqlServer }
if (-not $BaseUrl) { $BaseUrl = $preset.BaseUrl }
if (-not $JobsDir) { $JobsDir = Join-Path $InstallRoot 'ZedJobs' }
if ($IncludeMobile) { $Apps = @($Apps + 'MobileMain', 'MobileConsultancy', 'MobileSurveillance' | Select-Object -Unique) }
if ($PSCmdlet.ParameterSetName -eq 'Update') { $PackagePublicKey = Resolve-ZedPackagePublicKey $PackagePublicKey $InstallRoot }

# Install-ZedIis.ps1's folder and pool per application.
$catalog = [ordered]@{
    Main               = @{ Folder = 'main';                Pool = 'ZedV4-Main';                Test = 'Main' }
    Consultancy        = @{ Folder = 'consultancy';         Pool = 'ZedV4-Consultancy';         Test = 'Consultancy' }
    Surveillance       = @{ Folder = 'surveillance';        Pool = 'ZedV4-Surveillance';        Test = 'Surveillance' }
    MobileMain         = @{ Folder = 'mobile-main';         Pool = 'ZedV4-Mobile-Main';         Test = 'MobileMain' }
    MobileConsultancy  = @{ Folder = 'mobile-consultancy';  Pool = 'ZedV4-Mobile-Consultancy';  Test = 'MobileConsultancy' }
    MobileSurveillance = @{ Folder = 'mobile-surveillance'; Pool = 'ZedV4-Mobile-Surveillance'; Test = 'MobileSurveillance' }
}

function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "   OK  $Text" -ForegroundColor Green }
function Write-Note([string]$Text) { Write-Host "   $Text" }

function Assert-NotTemporaryDisk([string]$Path) {
    $root = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($Path))
    if (Test-Path (Join-Path $root 'DATALOSS_WARNING_README.txt')) { throw "$Path is on a temporary disk ($root): choose a folder on a data disk." }
}

# Runs one of the deploy scripts in this process (credentials pass through). Errors stop the update; -ExitCode also
# for a script that reports failures by its exit code (the others can leave robocopy's 1, which means "copied").
function Invoke-DeployScript([string]$Name, [hashtable]$Arguments, [switch]$ExitCode) {
    $file = Join-Path $deployDir $Name
    if (-not (Test-Path $file)) { throw "$file is missing." }
    $global:LASTEXITCODE = 0
    & $file @Arguments
    if ($ExitCode -and $LASTEXITCODE -ne 0) { throw "$Name ended with exit code $LASTEXITCODE." }
    $global:LASTEXITCODE = 0
}

function Get-InstalledVersion {
    # <InstallRoot>\VERSION.txt is written after each update that passed its smoke test (2026-12-02); not inside an
    # application folder, so it never makes an application look changed.
    foreach ($file in @((Join-Path $InstallRoot 'VERSION.txt'), (Join-Path $InstallRoot 'main\VERSION.txt'))) {
        if (Test-Path $file) { return (Get-Content $file -TotalCount 1) }
    }
    return '(no VERSION.txt yet)'
}

# A package folder from -Package: a folder as it is; a .zip (its .sha256 checked when present) unpacked once into
# <ReleasesRoot>\<zip name> (into a temporary folder first, so a stopped unpack is never taken for a package).
function Resolve-Package([string]$Path) {
    if ($Path -notlike '*.zip') {
        # A folder cannot carry a signature.
        if ($PackagePublicKey -and -not $AllowUnsignedPackage) { throw "$Path is a folder: with a package public key ($PackagePublicKey) only a signed .zip is installed (or add -AllowUnsignedPackage)." }
        return $Path
    }
    $hashFile = "$Path.sha256"
    if (Test-Path $hashFile) {
        $expected = ((Get-Content $hashFile -TotalCount 1) -split '\s+')[0]
        $actual = (Get-FileHash $Path -Algorithm SHA256).Hash
        if ($expected -ne $actual) { throw "$Path does not match $hashFile." }
        Write-Ok 'package checksum matches'
    }
    # 2026-12-19 (H-08): the signature of the development PC's key, for this zip and the commit its VERSION.txt names.
    if ($PackagePublicKey) {
        try {
            $signedCommit = Test-ZedPackageSignature $Path "$Path.sig" (Get-ZedVersionCommit (Get-ZedZipVersionText $Path)) $PackagePublicKey
            Write-Ok "package signature valid (commit $($signedCommit.Substring(0, 12)), key $PackagePublicKey)"
        }
        catch {
            if (-not $AllowUnsignedPackage) { throw "${Path}: $($_.Exception.Message) Use a signed package, or add -AllowUnsignedPackage for a package built by hand." }
            Write-Host "   WARNING: $($_.Exception.Message) Installed anyway (-AllowUnsignedPackage)." -ForegroundColor Yellow
        }
    }
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Path)
    $unzipped = Join-Path $ReleasesRoot $name
    if (-not (Test-Path (Join-Path $unzipped 'VERSION.txt'))) {
        $temp = Join-Path $ReleasesRoot ".unzip-$name"
        if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
        if (Test-Path $unzipped) { Remove-Item $unzipped -Recurse -Force }
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::ExtractToDirectory($Path, $temp)
        $inner = Join-Path $temp $name
        if (-not (Test-Path (Join-Path $inner 'VERSION.txt'))) { $inner = $temp }
        if (-not (Test-Path (Join-Path $inner 'VERSION.txt'))) { throw "$Path holds no package (no VERSION.txt)." }
        Move-Item $inner $unzipped
        if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
        # A zip copied from another machine marks its files as from the internet; the scripts in it would not run.
        Get-ChildItem (Join-Path $unzipped 'deploy') -File -ErrorAction SilentlyContinue | Unblock-File
        Write-Ok "unpacked to $unzipped ($([int]$watch.Elapsed.TotalSeconds) s)"
    }
    return $unzipped
}

# Which applications (and Zed.Jobs) differ from what is installed: Install-ZedIis.ps1 -ListChanged of the package, and the
# Zed.Jobs folder compared here. Returns @{ Apps; Jobs }. A package whose Install-ZedIis.ps1 cannot tell gets everything.
function Get-ChangePlan([string]$PackageDir) {
    $plan = @{ Apps = @(); Jobs = [bool]$IncludeJobs }
    $install = Join-Path $PackageDir 'deploy\Install-ZedIis.ps1'
    if ($InstallAll) {
        $plan.Apps = @($Apps)
        Write-Note "every application$(if ($IncludeJobs) { ' and Zed.Jobs' }) (-InstallAll)"
        return $plan
    }
    if (-not (Select-String -Path $install -Pattern 'ListChanged' -SimpleMatch -Quiet)) {
        $plan.Apps = @($Apps)
        Write-Note 'the package''s Install-ZedIis.ps1 cannot compare: every application is installed'
        return $plan
    }
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $rows = @(& $install -Package $PackageDir -Settings $Settings -InstallRoot $InstallRoot -Apps $Apps -EnvironmentName $Environment -SiteName $SiteName -ListChanged 3>$null |
        Where-Object { $_ -and $_.PSObject.Properties['ZedApp'] })
    $global:LASTEXITCODE = 0
    foreach ($name in $Apps) {
        $row = $rows | Where-Object { $_.ZedApp -eq $name } | Select-Object -First 1
        if (-not $row -or $row.Changed) { $plan.Apps += $name; Write-Note ("{0,-19} install: {1}" -f $name, $(if ($row) { $row.Reason } else { 'not compared' })) }
        else { Write-Note ("{0,-19} unchanged, left running ({1})" -f $name, $row.Reason) }
    }
    if ($IncludeJobs) {
        $jobsPackage = Join-Path $PackageDir 'jobs'
        $why = @()
        $svc = Get-Service $JobsService -ErrorAction SilentlyContinue
        if (-not $svc) { $why += "service $JobsService is missing" } elseif ($svc.Status -ne 'Running') { $why += "service $JobsService is $($svc.Status)" }
        if (Test-Path (Join-Path $JobsDir 'appsettings.json')) {
            # The server's appsettings*.json are kept by the install (step 6): left out here too.
            $files = Compare-ZedFolder $jobsPackage $JobsDir @('logs') @('app_offline.htm', 'appsettings.json', 'appsettings.*.json')
            if ($files) { $why += $files }
            $pkgSettings = Join-Path $jobsPackage 'appsettings.json'; $srvCopy = Join-Path $JobsDir 'appsettings.package.json'
            if (-not (Test-Path $srvCopy) -or (Get-FileHash $pkgSettings).Hash -ne (Get-FileHash $srvCopy).Hash) { $why += "the repository's appsettings.json changed" }
        }
        else {
            $files = Compare-ZedFolder $jobsPackage $JobsDir
            if ($files) { $why += $files }
        }
        $plan.Jobs = [bool]$why.Count
        if ($plan.Jobs) { Write-Note ("{0,-19} install: {1}" -f 'Zed.Jobs', ($why -join '; ')) } else { Write-Note ("{0,-19} unchanged, left running" -f 'Zed.Jobs') }
    }
    Write-Note "(compared in $([int]$watch.Elapsed.TotalSeconds) s)"
    return $plan
}

# Stops each pool, waits until it has stopped (IIS refuses a start while it is still stopping), starts it. A pool that
# does not start is reported and the others are still started; the caller gets an error at the end.
function Restart-Pools([string[]]$Names) {
    Import-Module WebAdministration
    $failed = @()
    foreach ($n in $Names) {
        $pool = $catalog[$n].Pool
        if (-not (Test-Path "IIS:\AppPools\$pool")) { continue }
        try {
            if ((Get-WebAppPoolState $pool).Value -eq 'Started') { Stop-WebAppPool $pool }
            for ($i = 0; $i -lt 60 -and (Get-WebAppPoolState $pool).Value -ne 'Stopped'; $i++) { Start-Sleep -Seconds 1 }
            Start-WebAppPool $pool
            for ($i = 0; $i -lt 30 -and (Get-WebAppPoolState $pool).Value -ne 'Started'; $i++) { Start-Sleep -Seconds 1 }
            Write-Ok "restarted $pool ($((Get-WebAppPoolState $pool).Value))"
        }
        catch {
            Write-Host "   $pool did not start: $($_.Exception.Message)" -ForegroundColor Red
            $failed += $pool
        }
    }
    if ($failed.Count) { throw "App pools not started: $($failed -join ', '). Start them in IIS Manager." }
}

function Copy-Folder([string]$From, [string]$To, [string[]]$KeepFiles = @()) {
    New-Item -ItemType Directory -Force -Path $To | Out-Null
    # Files named in KeepFiles (and app_offline.htm) are neither copied nor removed: the server's copy stays.
    # 2026-12-19 (security audit L-22): App_Data (uploads when a StorageRoot is left at its default) is never copied into a
    # backup nor removed by a rollback.
    & robocopy $From $To /MIR /R:3 /W:5 /NFL /NDL /NJH /NJS /NP /XD logs App_Data /XF app_offline.htm @KeepFiles | Out-Null
    # robocopy: 0-7 is success (files copied, extra files removed, ...), 8 and above is a failure.
    if ($LASTEXITCODE -ge 8) { throw "robocopy $From -> $To failed (exit code $LASTEXITCODE)." }
    $global:LASTEXITCODE = 0
}

# The app pools' environment variables and Zed.Jobs' service environment as they were before the install: a rollback puts
# them back with the files, so the previous code never starts with settings it does not know (for example Production with
# a database prefix, which the code before 2026-11-06 refuses). They hold connection strings and keys: the file is
# encrypted for this machine (DPAPI) and readable by administrators only.
$EnvironmentFile = 'environment.bin'
function Save-Environment([string[]]$Names, [string]$File) {
    Import-Module WebAdministration
    $pools = [ordered]@{}
    foreach ($n in $Names) {
        $pool = $catalog[$n].Pool
        if (-not (Test-Path "IIS:\AppPools\$pool")) { continue }
        $pools[$pool] = @(Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables/add" |
            ForEach-Object { [ordered]@{ name = [string]$_.name; value = [string]$_.value } })
    }
    $jobsKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$JobsService"
    $jobs = if (Test-Path $jobsKey) { [ordered]@{ saved = $true; values = @((Get-ItemProperty $jobsKey -Name Environment -ErrorAction SilentlyContinue).Environment | Where-Object { $_ }) } } else { [ordered]@{ saved = $false } }
    Add-Type -AssemblyName System.Security
    $bytes = [Text.Encoding]::UTF8.GetBytes(([ordered]@{ pools = $pools; jobs = $jobs } | ConvertTo-Json -Depth 6))
    [IO.File]::WriteAllBytes($File, [Security.Cryptography.ProtectedData]::Protect($bytes, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine))
    & icacls $File /inheritance:r /grant:r 'BUILTIN\Administrators:(F)' 'NT AUTHORITY\SYSTEM:(F)' | Out-Null
    return @($pools.Keys)
}
function Restore-Environment([string]$File, [bool]$Jobs) {
    Import-Module WebAdministration
    Add-Type -AssemblyName System.Security
    $bytes = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($File), $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    $saved = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    foreach ($p in $saved.pools.PSObject.Properties) {
        if (-not (Test-Path "IIS:\AppPools\$($p.Name)")) { continue }
        $filter = "system.applicationHost/applicationPools/add[@name='$($p.Name)']/environmentVariables"
        Clear-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -ErrorAction SilentlyContinue
        foreach ($v in @($p.Value)) { if ($v) { Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -Value @{ name = $v.name; value = $v.value } } }
        Write-Ok "environment of $($p.Name) put back"
    }
    if ($Jobs -and $saved.jobs.saved) {
        $jobsKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$JobsService"
        $values = [string[]]@($saved.jobs.values | Where-Object { $_ })
        if ($values.Count) { New-ItemProperty -Path $jobsKey -Name Environment -PropertyType MultiString -Value $values -Force | Out-Null }
        else { Remove-ItemProperty -Path $jobsKey -Name Environment -ErrorAction SilentlyContinue }
        Write-Ok "environment of $JobsService put back"
    }
}

# Puts a backup folder back: app_offline.htm while copying, the previous environment settings, then the pools (and
# Zed.Jobs) restart.
function Restore-Backup([string]$Folder) {
    $manifestFile = Join-Path $Folder 'backup.json'
    if (-not (Test-Path $manifestFile)) { throw "$Folder has no backup.json: not a backup of this script." }
    $manifest = Get-Content $manifestFile -Raw | ConvertFrom-Json
    Write-Step "Restore $Folder (version $($manifest.Version), taken $($manifest.Taken))"
    $restoreApps = @($manifest.Apps)
    foreach ($name in $restoreApps) {
        $folderName = $catalog[$name].Folder
        $dest = Join-Path $InstallRoot $folderName
        Write-Note "$name <- $(Join-Path $Folder $folderName)"
        if (-not $Apply) { continue }
        Set-Content (Join-Path $dest 'app_offline.htm') '<html><body>Updating, back in a minute.</body></html>' -Encoding UTF8
        Copy-Folder (Join-Path $Folder $folderName) $dest
        Remove-Item (Join-Path $dest 'app_offline.htm') -Force -ErrorAction SilentlyContinue
    }
    $environment = Join-Path $Folder $EnvironmentFile
    if (Test-Path $environment) {
        Write-Note "app pool$(if ($manifest.Jobs) { ' and Zed.Jobs' }) environment <- $environment"
        if ($Apply) { Restore-Environment $environment ([bool]$manifest.Jobs) }
    }
    if ($manifest.Jobs) {
        Write-Note "Zed.Jobs <- $(Join-Path $Folder 'ZedJobs')"
        if ($Apply) {
            Stop-Service $JobsService -ErrorAction SilentlyContinue
            Copy-Folder (Join-Path $Folder 'ZedJobs') $JobsDir
            Start-Service $JobsService
            Write-Ok "started $JobsService"
        }
    }
    if ($Apply) { Restart-Pools $restoreApps; Write-Ok 'restored.' } else { Write-Note 'Dry run: add -Apply to restore.' }
}

# An install that stopped half way leaves app_offline.htm ("being updated") in the folders it reached.
function Remove-OfflinePages([string[]]$Names) {
    foreach ($name in $Names) {
        $page = Join-Path (Join-Path $InstallRoot $catalog[$name].Folder) 'app_offline.htm'
        if (Test-Path $page) { Remove-Item $page -Force -ErrorAction SilentlyContinue; Write-Ok "removed $page" }
    }
}

# The databases the migrations change (Invoke-ZedDatabaseScripts.ps1 runs them on these three only), as named on the instance.
function Get-MigratedDatabases { @('ZEDCS_V2_LIVE', 'ZED_CONSULTANT', 'ZED_SURVEILLANCE' | ForEach-Object { "$DatabasePrefix$_" }) }

# SQL Server on this machine: its backups can go to a folder here, which this script creates and opens to its service.
function Test-LocalSqlServer {
    $hostName = (($SqlServer -replace '^(tcp|np|lpc):', '') -split '[\\,]')[0].Trim()
    return @('.', 'localhost', '(local)', '127.0.0.1', '::1', $env:COMPUTERNAME) -contains $hostName
}

# One query against master with sqlcmd (as Invoke-ZedDatabaseScripts.ps1: the password through the environment only).
function Invoke-MasterQuery([string]$Query) {
    $tool = Get-Command sqlcmd -ErrorAction SilentlyContinue
    if (-not $tool) { throw 'sqlcmd was not found: install the SQL Server command line tools, or give -SkipDatabaseBackup.' }
    $a = @('-S', $SqlServer, '-d', 'master', '-b', '-h', '-1', '-W', '-Q', "SET NOCOUNT ON; $Query")
    if ($SqlCredential) { $a += @('-U', $SqlCredential.UserName); $env:SQLCMDPASSWORD = $SqlCredential.GetNetworkCredential().Password } else { $a += '-E' }
    if ($preset.Trust) { $a += '-C' }
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $out = @(& $tool.Source @a 2>&1 | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
        if ($SqlCredential) { Remove-Item Env:\SQLCMDPASSWORD -ErrorAction SilentlyContinue }
    }
    $global:LASTEXITCODE = 0
    if ($code -ne 0) { throw "sqlcmd on $SqlServer failed (exit code $code): $($out -join ' ')" }
    return ,$out
}

# COPY_ONLY backups of the migrated databases into $Folder (as SQL Server sees it); returns the files written.
function Backup-Databases([string]$Folder) {
    $edition = (Invoke-MasterQuery "SELECT CAST(SERVERPROPERTY('Edition') AS nvarchar(128));")[0]
    # Backup compression: Standard, Enterprise and Developer; not Express or Web.
    $compress = $edition -notmatch 'Express|Web'
    $names = (Get-MigratedDatabases | ForEach-Object { "N'$_'" }) -join ', '
    $sizes = @{}
    foreach ($line in (Invoke-MasterQuery "SELECT d.name + N'|' + CAST(SUM(CAST(f.size AS bigint)) * 8 / 1024 AS nvarchar(20)) FROM sys.databases d JOIN sys.master_files f ON f.database_id = d.database_id AND f.type = 0 WHERE d.name IN ($names) GROUP BY d.name;")) {
        $c = $line.Split('|'); if ($c.Count -eq 2) { $sizes[$c[0]] = [int64]$c[1] }
    }
    if (Test-LocalSqlServer) {
        New-Item -ItemType Directory -Force -Path $Folder | Out-Null
        $account = $null
        try { $account = (Invoke-MasterQuery "SELECT service_account FROM sys.dm_server_services WHERE servicename LIKE N'SQL Server (%';")[0] } catch { }
        if (-not $account) {
            $instance = if ($SqlServer -match '\\(.+)$') { $Matches[1] } else { 'MSSQLSERVER' }
            $account = if ($instance -ieq 'MSSQLSERVER') { 'NT SERVICE\MSSQLSERVER' } else { "NT SERVICE\MSSQL`$$instance" }
        }
        if ($account -notmatch '^(LocalSystem|NT AUTHORITY\\SYSTEM)$') {
            & icacls $Folder /grant "$($account):(OI)(CI)M" /Q | Out-Null
            if ($LASTEXITCODE -ne 0) { Write-Host "   Could not give $account Modify on $Folder (icacls exit code $LASTEXITCODE); the backup may be refused." -ForegroundColor Yellow }
            $global:LASTEXITCODE = 0
        }
        $total = ($sizes.Values | Measure-Object -Sum).Sum
        $drive = Get-PSDrive -Name ([System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($Folder)).Substring(0, 1))
        if ($total -and $drive.Free / 1MB -lt $total) {
            Write-Host "   Only $([math]::Round($drive.Free / 1GB, 1)) GB free on $($drive.Name): for databases of $([math]::Round($total / 1024, 1)) GB (a compressed backup is usually smaller)." -ForegroundColor Yellow
        }
    }
    $files = @()
    foreach ($db in (Get-MigratedDatabases)) {
        if (-not $sizes.ContainsKey($db)) { Write-Note "$db is not on $SqlServer`: nothing to back up (the migrations will report it)."; continue }
        $file = "$($Folder.TrimEnd('\'))\$db-$timestamp.bak"
        Write-Note "$db ($($sizes[$db]) MB of data files) -> $file$(if ($compress) { ' (compressed)' })"
        $with = 'COPY_ONLY, INIT' + $(if ($compress) { ', COMPRESSION' } else { '' })
        Invoke-MasterQuery "BACKUP DATABASE [$($db.Replace(']', ']]'))] TO DISK = N'$($file.Replace("'", "''"))' WITH $with;" | Out-Null
        Write-Ok "$db backed up"
        $files += $file
    }
    return $files   # the caller wraps it in @(): a flat list of the backup files
}

# The one-time move of Security__Passwords from Dual to Migrate (docs/PASSWORDS.md). Before the comparison with what is
# installed: the setting is in Common, so every application counts as changed and gets it in this same run. Returns the
# copy of the previous settings file when it changed it.
function Switch-PasswordMode {
    Write-Step 'Passwords (Security__Passwords, docs/PASSWORDS.md)'
    try {
        $json = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
        $plan = Get-ZedPasswordPlan $json $Apps
        if ($plan.Action -ne 'Switch') { Write-Host "   $($plan.Text)" -ForegroundColor $(if ($plan.Warn) { 'Yellow' } else { 'Gray' }); return }
        $problems = if ($SqlServer) { Get-ZedPasswordBlockers $json $SqlServer $DatabasePrefix $SqlCredential } else { ,@('no -SqlServer given to check the databases') }
        if ($problems.Count) {
            Write-Host '   Security__Passwords stays Dual in this run (sign-in works as before). It would move to Migrate, but:' -ForegroundColor Yellow
            foreach ($p in $problems) { Write-Host "     - $p" -ForegroundColor Yellow }
            return
        }
        Write-Ok 'every application may read and write the password hashes'
        if (-not $Apply) { Write-Note "WILL CHANGE in $Settings`: $($plan.Text)"; return }
        Set-ZedPasswordModeValue $json 'Migrate' 'Update-ZedFromGit.ps1'
        $copy = Save-ZedSettings $json $Settings
        Write-Ok "CHANGED in $Settings`: $($plan.Text)"
        Write-Note "previous settings file: $copy"
        Write-Note 'Passwords stay the same for everybody. To go back: .\deploy\Set-ZedPasswordMode.ps1 -Mode Dual -Apply'
        return $copy
    }
    catch { Write-Host "   Security__Passwords not changed: $($_.Exception.Message)" -ForegroundColor Yellow }
}

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
# 2026-12-02: only -Apply needs an administrator; a dry run changes nothing (on the server it still needs one to read IIS).
if ($Apply -and -not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this in an administrator PowerShell.' }
New-Item -ItemType Directory -Force -Path (Join-Path $InstallRoot 'logs') | Out-Null
$log = Join-Path $InstallRoot "logs\update-$timestamp.log"
Start-Transcript -Path $log | Out-Null
$previousSettings = $null; $updated = $false
try {
    if ($PSCmdlet.ParameterSetName -eq 'Rollback') {
        Restore-Backup $Rollback
        return
    }

    # 1. Checks
    Write-Step "Checks ($Environment, site '$SiteName', $(if ($Apply) { 'APPLY' } else { 'dry run' }))"
    foreach ($p in @($InstallRoot, $ReleasesRoot)) { Assert-NotTemporaryDisk $p }
    if (-not (Test-Path $Settings)) { throw "Settings file $Settings is missing (deploy\settings.example.json lists the names)." }
    if (-not $SkipMigrations -and -not $SqlServer) { throw 'Give -SqlServer (the instance with the ZED databases), or -SkipMigrations.' }
    if ($DatabasePrefix -and $DatabasePrefix -notmatch '^[A-Za-z][A-Za-z0-9_]{0,19}$') { throw "-DatabasePrefix '$DatabasePrefix': letters, digits and _ only (e.g. ZEDV4_)." }
    # The database backup before the migrations (step 3): on by default.
    $backupDatabases = -not $SkipMigrations -and -not $SkipDatabaseBackup
    if ($backupDatabases) {
        if (-not $DatabaseBackupDir) {
            if (-not (Test-LocalSqlServer)) {
                throw "SQL Server $SqlServer is on another machine: give -DatabaseBackupDir, a folder on that machine (or a share its service account can write) for the database backups taken before the migrations. -SkipDatabaseBackup leaves them out (not advised)."
            }
            $DatabaseBackupDir = Join-Path $InstallRoot "backups\$timestamp\database"
        }
        elseif (Test-LocalSqlServer) { Assert-NotTemporaryDisk $DatabaseBackupDir }
        Write-Ok "database backup before the migrations: $((Get-MigratedDatabases) -join ', ') -> $DatabaseBackupDir$(if (-not (Test-LocalSqlServer)) { " (on $SqlServer)" })"
    }
    elseif ($SkipDatabaseBackup -and -not $SkipMigrations) {
        Write-Host '   No database backup (-SkipDatabaseBackup): the file rollback cannot undo the migrations.' -ForegroundColor Yellow
    }
    $drive = Get-PSDrive -Name ([System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($InstallRoot)).Substring(0, 1))
    $freeGb = [math]::Round($drive.Free / 1GB, 1)
    if ($freeGb -lt 5) { throw "Only $freeGb GB free on $($drive.Name):. A build, a backup and a package need about 5 GB." }
    Write-Ok "$freeGb GB free on $($drive.Name):"
    Write-Ok "installed now: $(Get-InstalledVersion)"
    Write-Ok "applications: $($Apps -join ', ')$(if ($IncludeJobs) { ', Zed.Jobs' })"
    $prebuilt = $null
    if (-not $Package) {
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $remote = @(& git ls-remote $RepoUrl $Ref "refs/heads/$Ref" "refs/tags/$Ref" 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -match '^[0-9a-f]{40}\s' })
        $commit = $null
        if ($remote.Count) { $commit = $remote[0].Substring(0, 40); Write-Ok "$Ref is $($commit.Substring(0, 12)) on $RepoUrl" }
        else {
            Write-Note "$Ref is not a branch or tag on $RepoUrl; it is taken as a commit."
            $c = & git -C (Split-Path -Parent $PSScriptRoot) rev-parse --verify --quiet "$Ref^{commit}" 2>$null
            if ($LASTEXITCODE -eq 0 -and "$c" -match '^[0-9a-f]{40}$') { $commit = "$c" }
        }
        $ErrorActionPreference = $previous
        $global:LASTEXITCODE = 0

        # 2026-12-02: a package built on the development PC after the tests (Publish-ZedPackage.ps1), from GitHub.
        if ($NoPrebuilt) { Write-Note 'prebuilt package not looked for (-NoPrebuilt): the commit is built here.' }
        elseif (-not $commit) { Write-Host "   Prebuilt package not looked for: the full commit of '$Ref' is not known here. Building it here instead." -ForegroundColor Yellow }
        else {
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            try {
                $prebuilt = Get-ZedPrebuiltPackage $RepoUrl $commit (Join-Path $ReleasesRoot 'downloads') $PackagePublicKey
                $Package = $prebuilt.Zip
                Write-Ok ("prebuilt package from GitHub release {0}: {1} ({2} MB; {5} checked; {3} in {4} s)" -f
                    $prebuilt.Tag, $prebuilt.Version, $prebuilt.SizeMb, $(if ($prebuilt.Reused) { 'already downloaded' } else { 'downloaded' }), [int]$watch.Elapsed.TotalSeconds,
                    $(if ($prebuilt.Signed) { 'signature, SHA-256 and commit' } else { 'SHA-256 and commit (not signed)' }))
            }
            catch {
                Write-Host "   Prebuilt package not used: $($_.Exception.Message)" -ForegroundColor Yellow
                Write-Host '   Building the commit on this server instead, as before (about 13 minutes).' -ForegroundColor Yellow
            }
        }
    }
    if (-not $Package) {
        foreach ($tool in 'git', 'dotnet', 'node', 'npm') {
            if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not installed: install it, or build elsewhere and use -Package." }
        }
    }

    if (-not $Apply) {
        Switch-PasswordMode | Out-Null
        if ($Package) {
            Write-Step 'Applications (compared with what is installed)'
            $dryPackage = Resolve-Package $Package
            Write-Ok "package $dryPackage ($(Get-Content (Join-Path $dryPackage 'VERSION.txt') -TotalCount 1))"
            Get-ChangePlan $dryPackage | Out-Null
        }
        else { Write-Step 'Applications: compared with what is installed after the build (the apply run builds first)' }
        if (-not $SkipMigrations) {
            Write-Step 'Database plan (dry run of Invoke-ZedDatabaseScripts.ps1)'
            $db = @{ Server = $SqlServer; SkipFixes = $true }
            if ($SqlCredential) { $db.Credential = $SqlCredential }
            if ($preset.Trust) { $db.TrustServerCertificate = $true }
            if ($DatabasePrefix) { $db.DatabasePrefix = $DatabasePrefix }
            if ($IncludeMailOutbox) { $db.IncludeMailOutbox = $true }
            if ($RunAllMigrations) { $db.RunAll = $true }
            Invoke-DeployScript 'Invoke-ZedDatabaseScripts.ps1' $db -ExitCode
        }
        $what = if ($prebuilt) { ' (the prebuilt package was only downloaded and unpacked)' } else { '' }
        Write-Step ('Dry run: nothing was built, installed or changed' + $what + '. Add -Apply to update.')
        return
    }

    # 2. Build, or take the given (or prebuilt) package
    if ($Package) {
        Write-Step $(if ($prebuilt) { "Package from GitHub release $($prebuilt.Tag) (nothing is built here)" } else { "Package $Package" })
        $Package = Resolve-Package $Package
    }
    else {
        Write-Step "Build $Ref"
        $build = @{ Output = $ReleasesRoot; Ref = $Ref; RepoUrl = $RepoUrl; NoZip = $true }
        if ($SkipTests) { $build.SkipTests = $true }
        Invoke-DeployScript 'Build-ZedRelease.ps1' $build
        $Package = Get-ChildItem $ReleasesRoot -Directory -Filter 'zed-*' | Where-Object { Test-Path (Join-Path $_.FullName 'VERSION.txt') } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $Package -or -not (Test-Path (Join-Path $Package 'VERSION.txt'))) { throw "No package with VERSION.txt at '$Package'." }
    $newVersion = Get-Content (Join-Path $Package 'VERSION.txt') -TotalCount 1
    Write-Ok "package $Package ($newVersion)"
    # The package's own deploy scripts install it (they match its applications and migrations).
    $deployDir = Join-Path $Package 'deploy'

    # 2c. Before the comparison, which then sees the changed setting.
    $previousSettings = Switch-PasswordMode

    # 2b. What differs from what is installed (2026-12-02): only that is backed up, stopped, copied and restarted.
    Write-Step 'Applications (compared with what is installed)'
    $changePlan = Get-ChangePlan $Package
    $installApps = @($changePlan.Apps)
    $installJobs = [bool]$changePlan.Jobs

    # 3. Backup
    $backup = Join-Path $InstallRoot "backups\$timestamp"
    Write-Step "Backup to $backup"
    # The folder must exist even when no application changed: the environment settings and backup.json are written to it.
    New-Item -ItemType Directory -Force -Path $backup | Out-Null
    $backedUp = @()
    foreach ($name in $installApps) {
        $source = Join-Path $InstallRoot $catalog[$name].Folder
        if (Test-Path $source) { Copy-Folder $source (Join-Path $backup $catalog[$name].Folder); $backedUp += $name; Write-Ok $name }
        else { Write-Note "$name is not installed yet: nothing to back up." }
    }
    $jobsBackedUp = $false
    if ($installJobs -and (Test-Path $JobsDir)) { Copy-Folder $JobsDir (Join-Path $backup 'ZedJobs'); $jobsBackedUp = $true; Write-Ok 'Zed.Jobs' }
    if (-not $installApps.Count -and -not $installJobs) { Write-Note 'no application changed: no application files to back up.' }
    $savedPools = @(Save-Environment $installApps (Join-Path $backup $EnvironmentFile))
    Write-Ok "environment settings of $(if ($savedPools.Count) { $savedPools -join ', ' } else { 'no app pool yet' })$(if ($jobsBackedUp) { " and $JobsService" }) (encrypted, administrators only)"
    $manifest = [pscustomobject]@{ Version = (Get-InstalledVersion); Taken = (Get-Date -Format s); Apps = $backedUp; Jobs = $jobsBackedUp; Replacing = $newVersion; Databases = @() }
    $manifest | ConvertTo-Json | Set-Content (Join-Path $backup 'backup.json') -Encoding UTF8

    # 3b. Database backup: the file rollback cannot undo the migrations.
    $databaseBackups = @()
    if ($backupDatabases) {
        Write-Step "Database backup to $DatabaseBackupDir$(if (-not (Test-LocalSqlServer)) { " on $SqlServer" }) (COPY_ONLY)"
        $databaseBackups = @(Backup-Databases $DatabaseBackupDir)
        $manifest.Databases = $databaseBackups
        $manifest | ConvertTo-Json | Set-Content (Join-Path $backup 'backup.json') -Encoding UTF8
        Write-Ok "database backups: $($databaseBackups -join ', ')"
        Write-Note 'To undo the migrations: stop the portals, then RESTORE DATABASE [<name>] FROM DISK = N''<file>'' WITH REPLACE for each.'
    }
    elseif (-not $SkipMigrations) { Write-Step 'Database backup skipped (-SkipDatabaseBackup)' }

    # 4. Migrations
    if ($SkipMigrations) { Write-Step 'Migrations skipped (-SkipMigrations)' }
    else {
        Write-Step "Migrations on $SqlServer$(if ($DatabasePrefix) { " (prefix $DatabasePrefix)" })"
        $db = @{ Server = $SqlServer; Apply = $true; SkipFixes = $true }
        if ($SqlCredential) { $db.Credential = $SqlCredential }
        if ($preset.Trust) { $db.TrustServerCertificate = $true }
        if ($DatabasePrefix) { $db.DatabasePrefix = $DatabasePrefix }
        if ($IncludeMailOutbox) { $db.IncludeMailOutbox = $true }
        if ($RunAllMigrations) { $db.RunAll = $true }
        Invoke-DeployScript 'Invoke-ZedDatabaseScripts.ps1' $db -ExitCode
    }

    # 5. Install, 6. Jobs, 7. Test; the files go back when one of them fails.
    $installed = $false
    try {
        if ($installApps.Count) {
            $left = @($Apps | Where-Object { $installApps -notcontains $_ })
            Write-Step "Install $($installApps -join ', ') into site '$SiteName'$(if ($left.Count) { " (unchanged, left running: $($left -join ', '))" })"
            $iisArgs = @{
                Package = $Package; Settings = $Settings; InstallRoot = $InstallRoot; Apps = $installApps
                EnvironmentName = $Environment; SiteName = $SiteName; Apply = $true
            }
            # The comparison above decided what to install; a package whose Install-ZedIis.ps1 compares would do it again.
            if (Select-String -Path (Join-Path $deployDir 'Install-ZedIis.ps1') -Pattern 'InstallAll' -SimpleMatch -Quiet) { $iisArgs.InstallAll = $true }
            Invoke-DeployScript 'Install-ZedIis.ps1' $iisArgs
        }
        else { Write-Step "Install: no application changed; all left running ($($Apps -join ', '))" }
        $installed = $true

        if ($IncludeJobs -and -not $installJobs) { Write-Step 'Zed.Jobs unchanged, left running' }
        if ($installJobs) {
            Write-Step "Zed.Jobs in $JobsDir"
            if (-not (Get-Service $JobsService -ErrorAction SilentlyContinue)) { throw "Service $JobsService is missing: install it first (docs/JOBS.md)." }
            Stop-Service $JobsService
            (Get-Service $JobsService).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
            # The server's settings say which jobs run (all are off in the repository): keep them on every update.
            $jobsPackage = Join-Path $Package 'jobs'
            $keep = if (Test-Path (Join-Path $JobsDir 'appsettings.json')) { @('appsettings.json', 'appsettings.*.json') } else { @() }
            Copy-Folder $jobsPackage $JobsDir -KeepFiles $keep
            if ($keep.Count -gt 0) {
                Copy-Item (Join-Path $jobsPackage 'appsettings.json') (Join-Path $JobsDir 'appsettings.package.json') -Force
                Write-Ok "kept the server's Zed.Jobs settings; the repository's are in appsettings.package.json (compare for new jobs)"
                # Jobs that must run in production (on in the repository since 2026-12-18): warn when the kept settings have them off.
                try {
                    $serverJobs = @((Get-Content (Join-Path $JobsDir 'appsettings.json') -Raw | ConvertFrom-Json).Jobs.Schedules)
                    foreach ($name in 'Certificate_Expiry', 'AutoMail_Recertification') {
                        $job = $serverJobs | Where-Object { $_.Name -eq $name } | Select-Object -First 1
                        if (-not $job -or -not $job.Enabled) {
                            Write-Host "   WARN Zed.Jobs: '$name' is off or missing in the server's appsettings.json: set ""Enabled"": true (copy the entry from appsettings.package.json), keep the old SQL Agent job off, then restart $JobsService" -ForegroundColor Yellow
                        }
                    }
                }
                catch { Write-Host "   WARN Zed.Jobs: could not read the server's appsettings.json to check the expiry and renewal jobs: $($_.Exception.Message)" -ForegroundColor Yellow }
            }
            Start-Service $JobsService
            Write-Ok "started $JobsService"
        }

        Write-Step "Test $BaseUrl"
        $tested = @($Apps | ForEach-Object { $catalog[$_].Test })
        $skip = @($catalog.Keys | ForEach-Object { $catalog[$_].Test } | Where-Object { $tested -notcontains $_ })
        $test = @{ BaseUrl = $BaseUrl }
        if ($skip.Count) { $test.Skip = $skip }
        # No visible label on staging (docs/STAGING.md section 4; the Checks refuse a settings file that sets one).
        if ($preset.NoIndex) { $test.ExpectNoIndex = $true }
        Invoke-DeployScript 'Test-ZedDeployment.ps1' $test -ExitCode
        $updated = $true
        Write-Ok "$newVersion is installed and answers."
        Copy-Item (Join-Path $Package 'VERSION.txt') (Join-Path $InstallRoot 'VERSION.txt') -Force
    }
    catch {
        $failure = $_
        Write-Host "   FAILED: $($failure.Exception.Message)" -ForegroundColor Red
        if ($NoAutoRollback) {
            Write-Host "   To put the previous files back: .\deploy\Update-ZedFromGit.ps1 -Rollback $backup -Apply" -ForegroundColor Yellow
            if (-not $installed) { Write-Host '   The install stopped half way: a portal may still show "being updated" (app_offline.htm) until then.' -ForegroundColor Yellow }
        }
        else {
            # Also when Install-ZedIis.ps1 stopped half way: a portal it reached is offline or half copied.
            Write-Host '   Putting the previous files back.' -ForegroundColor Yellow
            try { Restore-Backup $backup }
            catch { Write-Host "   The restore failed too: $($_.Exception.Message). Run .\deploy\Update-ZedFromGit.ps1 -Rollback $backup -Apply" -ForegroundColor Red }
            # A portal with nothing to restore (new on this server) must not stay on "being updated" either.
            Remove-OfflinePages $Apps
        }
        if (-not $installed) {
            $iisRollback = Get-ChildItem $InstallRoot -Filter 'rollback-*.json' -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $started } |
                Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($iisRollback) { Write-Host "   IIS settings the install changed (app pools, applications): .\deploy\Install-ZedIis.ps1 -Rollback $($iisRollback.FullName) -Apply" -ForegroundColor Yellow }
        }
        throw $failure
    }

    # Old packages (zed-* with VERSION.txt) and backups (with backup.json): the newest -KeepReleases of each stay.
    # Nothing else in those folders is touched (the build checkout _src, a checkout of these scripts, zips).
    foreach ($set in @(@{ Dir = (Join-Path $InstallRoot 'backups'); Mark = 'backup.json' }, @{ Dir = $ReleasesRoot; Mark = 'VERSION.txt' })) {
        if (-not (Test-Path $set.Dir)) { continue }
        Get-ChildItem $set.Dir -Directory |
            Where-Object { ($set.Mark -eq 'backup.json' -or $_.Name -like 'zed-*') -and (Test-Path (Join-Path $_.FullName $set.Mark)) } |
            Where-Object { $_.FullName -ne $Package -and -not $PSScriptRoot.StartsWith($_.FullName, [StringComparison]::OrdinalIgnoreCase) } |
            Sort-Object LastWriteTime -Descending | Select-Object -Skip $KeepReleases |
            ForEach-Object { Remove-Item $_.FullName -Recurse -Force; Write-Note "removed old $($_.FullName)" }
    }
    # Downloaded prebuilt packages (zip and .sha256): the newest -KeepReleases stay.
    $downloads = Join-Path $ReleasesRoot 'downloads'
    if (Test-Path $downloads) {
        Get-ChildItem $downloads -File -Filter 'zed-*.zip' | Sort-Object LastWriteTime -Descending | Select-Object -Skip $KeepReleases |
            ForEach-Object { Remove-Item $_.FullName, "$($_.FullName).sha256", "$($_.FullName).sig" -Force -ErrorAction SilentlyContinue; Write-Note "removed old $($_.FullName)" }
    }
    # Database backups are large: those in the backup folders (the default place) stay for the newest -KeepDatabaseBackups
    # updates only. A -DatabaseBackupDir elsewhere is the DBA's to tidy.
    $backupsDir = Join-Path $InstallRoot 'backups'
    if (Test-Path $backupsDir) {
        Get-ChildItem $backupsDir -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'database') } |
            Sort-Object Name -Descending | Select-Object -Skip $KeepDatabaseBackups |
            ForEach-Object { Remove-Item (Join-Path $_.FullName 'database') -Recurse -Force; Write-Note "removed old database backups in $($_.FullName)" }
    }
    Write-Step "Done: $newVersion. Backup of the previous files: $backup. Log: $log"
    if ($databaseBackups.Count) { Write-Note "Database backups taken before the migrations: $($databaseBackups -join ', ')" }
    if ($previousSettings) { Write-Note 'Security__Passwords is Migrate now. Next, once sign-in is confirmed: docs/PASSWORDS.md, "After the deployment".' }
}
finally {
    # The app pools went back to Dual with the files (or were never changed): the settings file must say the same.
    if ($previousSettings -and -not $updated -and -not $NoAutoRollback) {
        [IO.File]::WriteAllBytes($Settings, [IO.File]::ReadAllBytes($previousSettings))
        Write-Host "   Security__Passwords is Dual again: $Settings put back from $previousSettings. The next update tries again." -ForegroundColor Yellow
    }
    Stop-Transcript | Out-Null
}
