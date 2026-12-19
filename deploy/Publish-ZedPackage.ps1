<#
.SYNOPSIS
  Builds the release package of a pushed commit on this (development) PC and puts it on GitHub as release
  pkg-<first 12 characters of the commit>, so the server installs it without building (Update-ZedFromGit.ps1).
.DESCRIPTION
  Run it after the full test run passed and the commit is pushed (2026-12-02):
    1. Checks       the commit (default: HEAD of this checkout) exists on GitHub; git holds a credential for the
                    repository (git credential fill; the token is kept in memory only, never printed or written).
    2. Build        Build-ZedRelease.ps1 -Ref <commit> -SkipTests into -Output (default: zed-packages beside this
                    repository; its own clean checkout in <Output>\_src). The tests are not run again: they passed before
                    the push, and VERSION.txt says so. A zip of this commit already built there (with a matching .sha256)
                    is reused unless -Rebuild.
    3. Release      creates release pkg-<commit> on GitHub (pre-release, at that commit), or reuses it and replaces its
                    files, and uploads zed-<version>.zip and zed-<version>.zip.sha256, and zed-<version>.zip.sig when
                    the package signing key is on this PC (2026-12-19, security audit H-08: -SigningKey; a server with
                    the public key installs only signed packages).
    4. Prune        keeps the newest -Keep pkg-* releases (default 5); older ones and their tags are deleted. Local
                    packages: the newest 3 stay in -Output.
  The server's Deploy-Zed.ps1 / Update-ZedFromGit.ps1 find the release by the commit they install, download the zip,
  check its SHA-256 and that VERSION.txt names that commit, and build on the server only when any of that fails.
  Runs one at a time per -Output folder (2026-12-14): a second run waits for the first to end (up to 2 hours).
  Needs Git, the .NET 10 SDK and Node.js 24 (as Build-ZedRelease.ps1). Windows PowerShell 5.1 or later.
.PARAMETER Commit
  The commit to package (default: HEAD of this checkout). It must be pushed.
.PARAMETER Output
  Folder for the build checkout and the packages (default: <parent of this repository>\zed-packages).
.PARAMETER Keep
  How many pkg-* releases stay on GitHub (default 5).
.PARAMETER Rebuild
  Build again even when a package of this commit is already in -Output.
.PARAMETER NoUpload
  Build (or reuse) the package only; nothing is sent to GitHub.
.PARAMETER SigningKey
  The package signing key (New-ZedPackageSigningKey.ps1; DPAPI-protected, opens only for the Windows user who made it).
  Default: %USERPROFILE%\.zed-signing\zed-package-signing.key when it exists. Without it the package is published
  unsigned, with a warning (a server with the public key then builds the commit itself).
.EXAMPLE
  .\deploy\Publish-ZedPackage.ps1
  After the tests and git push: packages HEAD and publishes release pkg-<commit>.
#>
[CmdletBinding()]
param(
    [string]$Commit = 'HEAD',
    [string]$Output,
    [string]$RepoUrl = 'https://github.com/mahavirtiwari/ZED-Portal-Upgraded.git',
    [int]$Keep = 5,
    [switch]$Rebuild,
    [switch]$NoUpload,
    [string]$SigningKey
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')
$repoDir = Split-Path -Parent $PSScriptRoot
if (-not $Output) { $Output = Join-Path (Split-Path -Parent $repoDir) 'zed-packages' }
if (-not $SigningKey) {
    $defaultKey = Join-Path $env:USERPROFILE '.zed-signing\zed-package-signing.key'
    if (Test-Path -LiteralPath $defaultKey) { $SigningKey = $defaultKey }
}
elseif (-not (Test-Path -LiteralPath $SigningKey)) { throw "-SigningKey $SigningKey does not exist." }
$started = Get-Date
function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Write-Ok([string]$Text) { Write-Host "   OK  $Text" -ForegroundColor Green }
function Write-Note([string]$Text) { Write-Host "   $Text" }
function Get-Seconds($Since) { [int]((Get-Date) - $Since).TotalSeconds }

# 2026-12-14: one publish at a time per -Output folder (they share its _src checkout). A second run waits here for the
# first to end, so no caller needs its own wait loop. The lock is a named mutex: Windows frees it when its process ends,
# even after a crash (the next run then reads it as abandoned and goes on).
$lockName = 'Global\ZedPublish-' + ([BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash(
    [System.Text.Encoding]::UTF8.GetBytes(([System.IO.Path]::GetFullPath($Output)).TrimEnd('\').ToLowerInvariant()))) -replace '-', '').Substring(0, 16)
$lock = New-Object System.Threading.Mutex($false, $lockName)
$locked = $false
try { $locked = $lock.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $locked = $true }
if (-not $locked) {
    Write-Host "Another publish into $Output is running: waiting for it to end (up to 2 hours)..." -ForegroundColor Yellow
    try { $locked = $lock.WaitOne([TimeSpan]::FromHours(2)) } catch [System.Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw "Another publish into $Output has been running for over 2 hours: check it, then run again." }
    Write-Host "The other publish ended after $(Get-Seconds $started) s; going on." -ForegroundColor Yellow
}
try {

# ---------------------------------------------------------------- 1. Checks
Write-Step 'Checks'
$full = "$(& git -C $repoDir rev-parse --verify "$Commit^{commit}" 2>$null)".Trim()
if ($LASTEXITCODE -ne 0 -or $full -notmatch '^[0-9a-f]{40}$') { throw "'$Commit' is not a commit in $repoDir." }
$global:LASTEXITCODE = 0
$subject = "$(& git -C $repoDir log -1 --format=%s $full)".Trim()
$tag = Get-ZedPackageTag $full
$repo = Get-ZedGitHubRepo $RepoUrl
Write-Ok "commit $($full.Substring(0, 12))  $subject"
if ((& git -C $repoDir status --porcelain 2>$null)) { Write-Note 'This checkout has local changes: they are not in the package (it is built from the pushed commit).' }

$token = $null
if (-not $NoUpload) {
    $token = Get-ZedGitHubToken $RepoUrl
    if (-not $token) { throw "git holds no credential for $RepoUrl (git credential fill). Push once with git (it stores one), then run again." }
    try { Invoke-ZedGitHub GET "repos/$repo/commits/$full" $token | Out-Null }
    catch {
        if ($_.Exception.Data['Status'] -in 404, 422) { throw "Commit $($full.Substring(0, 12)) is not on GitHub yet: push it first (git push), then run again." }
        throw
    }
    Write-Ok "the commit is on GitHub ($repo); release $tag"
}

# ---------------------------------------------------------------- 2. Build
Write-Step "Build $($full.Substring(0, 12)) into $Output"
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$zip = $null
if (-not $Rebuild) {
    foreach ($z in @(Get-ChildItem $Output -File -Filter 'zed-*.zip' | Sort-Object LastWriteTime -Descending)) {
        $shaFile = "$($z.FullName).sha256"
        if (-not (Test-Path $shaFile)) { continue }
        try {
            $built = Get-ZedVersionCommit (Get-ZedZipVersionText $z.FullName)
            if (-not $full.StartsWith($built)) { continue }
            $expected = ((Get-Content $shaFile -TotalCount 1) -split '\s+')[0]
            if ((Get-FileHash $z.FullName -Algorithm SHA256).Hash -ne $expected) { continue }
            $zip = $z.FullName
            Write-Ok "reusing $zip (built before from this commit; -Rebuild builds again)"
            break
        } catch { continue }
    }
}
$buildSeconds = 0
if (-not $zip) {
    $t = Get-Date
    & (Join-Path $PSScriptRoot 'Build-ZedRelease.ps1') -Output $Output -Ref $full -RepoUrl $RepoUrl -SkipTests `
        -TestsNote 'passed on the development PC before the push (not run again in this build)'
    # The newest zip written by this build (its name ends with the commit as the build checkout abbreviates it).
    $zip = Get-ChildItem $Output -File -Filter 'zed-*.zip' | Where-Object { $_.LastWriteTime -ge $t } | Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $zip -or -not (Test-Path "$zip.sha256")) { throw "Build-ZedRelease.ps1 left no new zed-*.zip with its .sha256 in $Output." }
    $buildSeconds = Get-Seconds $t
    Write-Ok "built $zip in $buildSeconds s"
}
$versionText = Get-ZedZipVersionText $zip
$built = Get-ZedVersionCommit $versionText
if ($built -ne $full) { throw "$zip names commit $built, not $full (VERSION.txt without 'Source commit:'?). Run with -Rebuild." }
$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Ok "$([System.IO.Path]::GetFileName($zip)) ($sizeMb MB), SHA-256 $(((Get-Content "$zip.sha256" -TotalCount 1) -split '\s+')[0])"

# 2026-12-19 (security audit H-08): the signature the server checks with its public key.
Remove-Item -LiteralPath "$zip.sig" -Force -ErrorAction SilentlyContinue
if ($SigningKey) {
    $sigFile = New-ZedPackageSignature $zip $full $SigningKey
    $publicTwin = [System.IO.Path]::ChangeExtension($SigningKey, '.public.xml')
    if (Test-Path -LiteralPath $publicTwin) { Test-ZedPackageSignature $zip $sigFile $full $publicTwin | Out-Null; Write-Ok "signed and checked: $([System.IO.Path]::GetFileName($sigFile)) (key $SigningKey)" }
    else { Write-Ok "signed: $([System.IO.Path]::GetFileName($sigFile)) (key $SigningKey)" }
}
else {
    Write-Host "   WARNING: no package signing key ($(Join-Path $env:USERPROFILE '.zed-signing\zed-package-signing.key')): the package is published UNSIGNED." -ForegroundColor Yellow
    Write-Host '            A server with the package public key will not install it and builds the commit itself. docs/SECURITY-STEPS.md (H-08).' -ForegroundColor Yellow
}

# Local packages: the newest 3 (folders and zips) stay.
Get-ChildItem $Output -Directory -Filter 'zed-*' | Where-Object { Test-Path (Join-Path $_.FullName 'VERSION.txt') } |
    Sort-Object LastWriteTime -Descending | Select-Object -Skip 3 | ForEach-Object { Remove-Item $_.FullName -Recurse -Force; Write-Note "removed old $($_.FullName)" }
Get-ChildItem $Output -File -Filter 'zed-*.zip' | Where-Object { $_.FullName -ne $zip } | Sort-Object LastWriteTime -Descending | Select-Object -Skip 2 |
    ForEach-Object { Remove-Item $_.FullName, "$($_.FullName).sha256", "$($_.FullName).sig" -Force -ErrorAction SilentlyContinue; Write-Note "removed old $($_.FullName)" }

if ($NoUpload) { Write-Step "Done (-NoUpload): $zip. Nothing was sent to GitHub."; return }

# ---------------------------------------------------------------- 3. Release
Write-Step "GitHub release $tag"
$release = $null
try { $release = Invoke-ZedGitHub GET "repos/$repo/releases/tags/$tag" $token }
catch { if ($_.Exception.Data['Status'] -ne 404) { throw } }
$version = (($versionText -split "`r?`n") | Select-Object -First 1).Trim()
$body = "Prebuilt package of $($full.Substring(0, 12)) ($subject).`n`n$version`n`nInstalled by deploy\Deploy-Zed.ps1 / Update-ZedFromGit.ps1 on the server, which find this release by the commit (Publish-ZedPackage.ps1)."
if ($release) {
    Write-Note "release $tag exists (id $($release.id)): its files are replaced"
    Invoke-ZedGitHub PATCH "repos/$repo/releases/$($release.id)" $token @{ body = $body; name = "Package $version" } | Out-Null
    foreach ($a in @($release.assets)) { Invoke-ZedGitHub DELETE "repos/$repo/releases/assets/$($a.id)" $token | Out-Null; Write-Note "removed old file $($a.name)" }
}
else {
    $release = Invoke-ZedGitHub POST "repos/$repo/releases" $token @{
        tag_name = $tag; target_commitish = $full; name = "Package $version"; body = $body; draft = $false; prerelease = $true
    }
    Write-Ok "created release $tag (id $($release.id)) at $($full.Substring(0, 12))"
}
$t = Get-Date
$uploadBase = "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name="
$uploads = @(@{ Path = $zip; Type = 'application/zip' }, @{ Path = "$zip.sha256"; Type = 'text/plain' })
if (Test-Path -LiteralPath "$zip.sig") { $uploads += @{ Path = "$zip.sig"; Type = 'text/plain' } }
foreach ($f in $uploads) {
    $name = [System.IO.Path]::GetFileName($f.Path)
    $asset = Invoke-ZedGitHub POST ($uploadBase + [Uri]::EscapeDataString($name)) $token $null $f.Path $f.Type
    if ([int64]$asset.size -ne (Get-Item $f.Path).Length) { throw "GitHub holds $($asset.size) bytes of $name, expected $((Get-Item $f.Path).Length)." }
    Write-Ok "uploaded $name ($([math]::Round($asset.size / 1MB, 1)) MB)"
}
$uploadSeconds = Get-Seconds $t

# The server's view: the release is found by the commit, the files are there.
$check = Invoke-ZedGitHub GET "repos/$repo/releases/tags/$tag" $token
$names = @($check.assets | ForEach-Object { $_.name })
if ($names.Count -ne $uploads.Count) { throw "Release $tag holds $($names.Count) files after the upload: $($names -join ', ')." }
Write-Ok "release $tag holds $($names -join ' and ')"

# ---------------------------------------------------------------- 4. Prune
Write-Step "Prune: the newest $Keep pkg-* releases stay"
$all = New-Object System.Collections.Generic.List[object]
for ($page = 1; $page -le 10; $page++) {
    $batch = @(Invoke-ZedGitHub GET "repos/$repo/releases?per_page=100&page=$page" $token)
    foreach ($r in $batch) { if ($r.tag_name -like 'pkg-*') { $all.Add($r) } }
    if ($batch.Count -lt 100) { break }
}
$old = @($all | Sort-Object { [DateTime]$_.created_at } -Descending | Select-Object -Skip $Keep)
foreach ($r in $old) {
    if ($r.tag_name -eq $tag) { continue }
    Invoke-ZedGitHub DELETE "repos/$repo/releases/$($r.id)" $token | Out-Null
    try { Invoke-ZedGitHub DELETE "repos/$repo/git/refs/tags/$($r.tag_name)" $token | Out-Null } catch { Write-Note "tag $($r.tag_name): $($_.Exception.Message)" }
    Write-Note "removed release and tag $($r.tag_name)"
}
Write-Ok "$([math]::Min($all.Count, $Keep)) pkg-* release(s) kept$(if ($old.Count) { ", $($old.Count) removed" })"

Write-Step "Done in $(Get-Seconds $started) s (build $buildSeconds s, upload $uploadSeconds s): release $tag, $([System.IO.Path]::GetFileName($zip))"
Write-Note 'On the server: git pull, then .\deploy\Deploy-Zed.ps1 -IncludeJobs -SkipTests (it downloads this package).'

}
finally {
    if ($locked) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
