<#
.SYNOPSIS
  Builds a V4 release package: the three portals (API + Angular build), the mobile services host and Zed.Jobs.

.DESCRIPTION
  Output: <Output>\zed-<Version>\
    main\            Zed.Main.Api          + Angular "main"         (IIS application /)
    consultancy\     Zed.Consultancy.Api   + Angular "consultancy"  (IIS application /Consultancy)
    surveillance\    Zed.Surveillance.Api  + Angular "surveillance" (IIS application /surveillance)
    mobile\          Zed.Main.MobileApi    (deployed three times by Install-ZedIis.ps1, Mobile:System per copy)
    jobs\            Zed.Jobs              (Windows service, docs/JOBS.md)
    database\        migrations and fixes, for the DBA
    deploy\          Install-ZedIis.ps1, Invoke-ZedDatabaseScripts.ps1, Test-ZedDeployment.ps1 and the other
                     deployment scripts, with the settings templates; run them from the package folder
                     (.\deploy\...), where they find database\ beside them
    VERSION.txt

  No settings or secrets go into the package: appsettings.Development.json is removed, and the servers get their
  settings as app pool environment variables (Install-ZedIis.ps1) or service environment (Zed.Jobs).
  Windows PowerShell 5.1 or later.

.EXAMPLE
  .\deploy\Publish-Zed.ps1 -Output D:\Releases
.EXAMPLE
  .\deploy\Publish-Zed.ps1 -Output D:\Releases -SkipTests -SkipNpmCi   # quick rebuild on a dev machine
.NOTES
  2026-12-02: npm ci only when package-lock.json or node_modules changed; one restore, then each host published with
  --no-restore; the assemblies are stamped with backend's Git tree id, so unchanged backend code builds identical files.
#>
[CmdletBinding()]
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\publish'),
    [string]$Version = (Get-Date -Format 'yyyy.MM.dd-HHmm'),
    [switch]$SkipTests,
    # npm ci deletes and reinstalls node_modules; skip it on a machine where it is already installed. Without it, npm ci
    # is still skipped when package-lock.json, node_modules and Node.js are as the last npm ci of this script left them.
    [switch]$SkipNpmCi,
    # With -SkipTests: where the tests ran instead (written to VERSION.txt), e.g. "passed on the development PC before the push".
    [string]$TestsNote
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$backend = Join-Path $repo 'backend'
$frontend = Join-Path $repo 'frontend'
$target = Join-Path $Output "zed-$Version"

function Invoke-Native([string]$Title, [scriptblock]$Command, [string]$WorkingDirectory = $repo) {
    Write-Host "==> $Title" -ForegroundColor Cyan
    Push-Location $WorkingDirectory
    # Windows PowerShell turns a native tool's stderr (warnings too) into errors; judge by the exit code instead.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Command 2>&1 | ForEach-Object { if ($_ -is [System.Management.Automation.ErrorRecord]) { Write-Host $_.Exception.Message } else { $_ } }
        if ($LASTEXITCODE -ne 0) { throw "$Title failed (exit code $LASTEXITCODE)." }
    }
    finally {
        $ErrorActionPreference = $previous
        Pop-Location
    }
}

if (Test-Path $target) { throw "$target already exists. Choose another -Version or remove it." }
foreach ($tool in 'dotnet', 'npm', 'npx') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on the PATH." }
}

# 2026-12-02: npm ci takes about two minutes. It is skipped when package-lock.json, node_modules (npm's own record of what is
# installed, node_modules\.package-lock.json) and the Node.js major version are what the last npm ci here left; the marker
# file says so. Anything different (or no marker) runs npm ci as before.
$npmMarker = Join-Path $frontend 'node_modules\.zed-npm-ci.txt'
function Get-NpmState {
    $installed = Join-Path $frontend 'node_modules\.package-lock.json'
    if (-not (Test-Path $installed)) { return $null }
    $node = ((& node --version) -replace '^v', '').Split('.')[0]
    "lock=$((Get-FileHash (Join-Path $frontend 'package-lock.json') -Algorithm SHA256).Hash) installed=$((Get-FileHash $installed -Algorithm SHA256).Hash) node=$node"
}
if (-not $SkipNpmCi) {
    $state = Get-NpmState
    if ($state -and (Test-Path $npmMarker) -and ((Get-Content $npmMarker -Raw).Trim() -eq $state)) {
        Write-Host '==> npm ci skipped: package-lock.json and node_modules are unchanged since the last npm ci' -ForegroundColor Cyan
    }
    else {
        Invoke-Native 'npm ci' { npm ci --no-audit --no-fund } $frontend
        $state = Get-NpmState
        if ($state) { Set-Content -Path $npmMarker -Value $state -Encoding ASCII }
    }
}

if (-not $SkipTests) {
    # One test project at a time (-m:1): all five at once ran a server out of memory (2026-11-22).
    Invoke-Native 'Backend tests' { dotnet test (Join-Path $backend 'Zed.slnx') -c Release -m:1 }
    Invoke-Native 'Frontend tests' { npx ng test main --watch=false } $frontend
}

New-Item -ItemType Directory -Force -Path $target | Out-Null
$angularOut = Join-Path $target '_angular'

$portals = @(
    @{ Folder = 'main';         Project = 'Zed.Main.Api';         Angular = 'main' },
    @{ Folder = 'consultancy';  Project = 'Zed.Consultancy.Api';  Angular = 'consultancy' },
    @{ Folder = 'surveillance'; Project = 'Zed.Surveillance.Api'; Angular = 'surveillance' }
)
$hosts = $portals + @(
    @{ Folder = 'mobile'; Project = 'Zed.Main.MobileApi' },
    @{ Folder = 'jobs';   Project = 'Zed.Jobs' }
)

foreach ($p in $portals) {
    $out = Join-Path $angularOut $p.Angular
    Invoke-Native "ng build $($p.Angular)" { npx ng build $p.Angular --configuration production --output-path $out } $frontend
}

# 2026-12-02: the assemblies carry the Git tree id of backend\ (not the build time), and no Source Link (it names the commit):
# a commit that does not change backend\ then builds byte-identical files, and Install-ZedIis.ps1 leaves those applications
# running. Restored once, then each host published without a restore of its own.
$sourceId = $null
if (Get-Command git -ErrorAction SilentlyContinue) { $sourceId = "$(& git -C $repo rev-parse --short=12 HEAD:backend 2>$null)".Trim() }
if (-not $sourceId) { $sourceId = $Version }
foreach ($h in $hosts) {
    $proj = Join-Path $backend "src\$($h.Project)"
    Invoke-Native "dotnet restore $($h.Project)" { dotnet restore $proj --nologo -v q }
}
foreach ($h in $hosts) {
    $out = Join-Path $target $h.Folder
    $proj = Join-Path $backend "src\$($h.Project)"
    Invoke-Native "dotnet publish $($h.Project)" { dotnet publish $proj -c Release -o $out --nologo --no-restore "-p:SourceRevisionId=$sourceId" -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -p:Deterministic=true }
    # Development settings hold local connection strings and dummy keys; a server must never load them.
    Get-ChildItem $out -Filter 'appsettings.Development*.json' | Remove-Item -Force
    # 2026-12-02: debug symbols of the native libraries (libSkiaSharp.pdb is 92 MB for each of three platforms, in each of the
    # five hosts: 1.4 of the package's 1.8 GB). Nothing loads them at run time; the package goes over the network now.
    if (Test-Path (Join-Path $out 'runtimes')) { Get-ChildItem (Join-Path $out 'runtimes') -Recurse -File -Filter '*.pdb' | Remove-Item -Force }
}

foreach ($p in $portals) {
    $browser = Join-Path (Join-Path $angularOut $p.Angular) 'browser'
    if (-not (Test-Path (Join-Path $browser 'index.html'))) { throw "Angular build $($p.Angular) produced no index.html." }
    $wwwroot = Join-Path (Join-Path $target $p.Folder) 'wwwroot'
    New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
    Copy-Item (Join-Path $browser '*') $wwwroot -Recurse -Force
}
Remove-Item $angularOut -Recurse -Force

Copy-Item (Join-Path $repo 'database') (Join-Path $target 'database') -Recurse
Get-ChildItem (Join-Path $target 'database') -Recurse -Directory -Filter 'logs' | Remove-Item -Recurse -Force
# The deployment scripts resolve database\ as ..\database, so they run from the package as they do from the repository.
# Only the shipped files: no filled-in settings or logs a developer may have left in the folder.
$deployOut = New-Item -ItemType Directory -Force -Path (Join-Path $target 'deploy')
Get-ChildItem (Join-Path $repo 'deploy') -File | Where-Object { $_.Extension -eq '.ps1' -or $_.Name -like '*.example.json' } |
    Copy-Item -Destination $deployOut.FullName

$commit = ''
$fullCommit = ''
if (Get-Command git -ErrorAction SilentlyContinue) {
    $commit = (& git -C $repo rev-parse --short HEAD 2>$null)
    $fullCommit = "$(& git -C $repo rev-parse HEAD 2>$null)".Trim()
    if ((& git -C $repo status --porcelain 2>$null)) { $commit += ' (uncommitted changes)'; $fullCommit = '' }
}
$lines = @(
    "ZED portal V4 $Version",
    "Commit: $commit",
    "Built: $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz')) on $env:COMPUTERNAME",
    "Tests: $(if (-not $SkipTests) { 'passed' } elseif ($TestsNote) { $TestsNote } else { 'skipped' })"
)
# The full commit: the server checks a downloaded package against the commit it installs (ZedDeployTools.ps1).
if ($fullCommit) { $lines += "Source commit: $fullCommit" }
$lines | Set-Content -Path (Join-Path $target 'VERSION.txt') -Encoding UTF8

Write-Host "Package ready: $target" -ForegroundColor Green
