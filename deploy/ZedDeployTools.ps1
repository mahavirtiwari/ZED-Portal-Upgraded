<#
.SYNOPSIS
  Shared functions of the deploy scripts (dot-sourced; runs nothing by itself):
    - the GitHub release that holds a prebuilt package (Publish-ZedPackage.ps1 writes it, Update-ZedFromGit.ps1 reads it),
    - the comparison of a package folder with an installed folder (Install-ZedIis.ps1, Update-ZedFromGit.ps1),
    - the package signature (2026-12-19, security audit H-08): Publish-ZedPackage.ps1 signs the zip with the private key
      kept on the development PC (New-ZedPackageSigningKey.ps1); the server checks it with the public key.
    - the password mode Security__Passwords in the settings file (2026-12-24: Update-ZedFromGit.ps1, Set-ZedPasswordMode.ps1,
      Clear-ZedReadablePasswords.ps1).
  The GitHub token is the one git already holds for github.com (git credential fill). It is kept in a variable only:
  never printed, logged or written to a file. Windows PowerShell 5.1 or later.
#>

# ---------------------------------------------------------------- GitHub

# pkg-<first 12 characters of the commit>: the same on the PC that publishes and on the server that looks it up.
function Get-ZedPackageTag([string]$Commit) {
    if ($Commit -notmatch '^[0-9a-fA-F]{12,40}$') { throw "Not a commit id: '$Commit'." }
    'pkg-' + $Commit.Substring(0, 12).ToLowerInvariant()
}

# owner/name from https://github.com/owner/name(.git)
function Get-ZedGitHubRepo([string]$RepoUrl) {
    $u = [Uri]$RepoUrl
    if ($u.Host -ne 'github.com') { throw "$RepoUrl is not a github.com repository." }
    $path = $u.AbsolutePath.Trim('/') -replace '\.git$', ''
    if ($path -notmatch '^[^/]+/[^/]+$') { throw "$RepoUrl is not a github.com/<owner>/<name> address." }
    $path
}

# The token git uses for the repository (Git Credential Manager or another helper). Never prompts: $null when git
# holds none. The value stays in memory; callers must not print it.
function Get-ZedGitHubToken([string]$RepoUrl) {
    $u = [Uri]$RepoUrl
    $query = "protocol=$($u.Scheme)`nhost=$($u.Host)`npath=$($u.AbsolutePath.TrimStart('/'))`n"
    if ($u.UserInfo) { $query += "username=$($u.UserInfo.Split(':')[0])`n" }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return $null }
    # The question goes in from a file (it holds the address only, no secret): a pipe from Windows PowerShell or .NET
    # reached git's credential helper wrapper empty here ("missing protocol field"); cmd's redirection does not.
    $file = [System.IO.Path]::GetTempFileName()
    $saved = @{ GIT_TERMINAL_PROMPT = $env:GIT_TERMINAL_PROMPT; GCM_INTERACTIVE = $env:GCM_INTERACTIVE; GIT_ASKPASS = $env:GIT_ASKPASS }
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        [System.IO.File]::WriteAllText($file, $query + "`n", (New-Object System.Text.ASCIIEncoding))
        $env:GIT_TERMINAL_PROMPT = '0'; $env:GCM_INTERACTIVE = 'never'; Remove-Item Env:\GIT_ASKPASS -ErrorAction SilentlyContinue
        $lines = @(& cmd.exe /d /c "git credential fill < `"$file`" 2>nul")
        if ($LASTEXITCODE -ne 0) { return $null }
        foreach ($l in $lines) { $l = "$l"; if ($l -like 'password=*' -and $l.Length -gt 9) { return $l.Substring(9) } }
        return $null
    }
    catch { return $null }
    finally {
        $ErrorActionPreference = $previous
        $global:LASTEXITCODE = 0
        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
        foreach ($k in $saved.Keys) { if ($null -eq $saved[$k]) { Remove-Item "Env:\$k" -ErrorAction SilentlyContinue } else { Set-Item "Env:\$k" $saved[$k] } }
    }
}

function Enable-ZedTls12 {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
}

# The HTTP status of a failed web call (Windows PowerShell 5.1 and PowerShell 7), or 0.
function Get-ZedHttpStatus($ErrorRecord) {
    try { $r = $ErrorRecord.Exception.Response; if ($r) { return [int]$r.StatusCode } } catch { }
    return 0
}

# One GitHub REST call. -Uri is a path under https://api.github.com or a full https URL. Errors carry the status and
# GitHub's message, never the request headers.
function Invoke-ZedGitHub([string]$Method, [string]$Uri, [string]$Token, $Body, [string]$InFile, [string]$ContentType) {
    Enable-ZedTls12
    if ($Uri -notmatch '^https://') { $Uri = 'https://api.github.com/' + $Uri.TrimStart('/') }
    $a = @{
        Method = $Method; Uri = $Uri; UseBasicParsing = $true; UserAgent = 'zed-deploy'
        Headers = @{ Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28' }
    }
    # No token: an anonymous request, enough to read the releases of a public repository.
    if ($Token) { $a.Headers.Authorization = "Bearer $Token" }
    if ($null -ne $Body) { $a.Body = ($Body | ConvertTo-Json -Depth 5); $a.ContentType = 'application/json; charset=utf-8' }
    if ($InFile) { $a.InFile = $InFile; $a.ContentType = $ContentType; $a.TimeoutSec = 3600 }
    # Assigned, then written: an array answer (a list) then reaches the caller item by item (Windows PowerShell 5.1 hands it
    # over as one object otherwise).
    try { $res = Invoke-RestMethod @a; $res }
    catch {
        $status = Get-ZedHttpStatus $_
        $detail = "$($_.ErrorDetails.Message)"
        if (-not $detail) { $detail = $_.Exception.Message }
        $e = New-Object System.Exception("GitHub $Method $($Uri -replace '\?.*$', '') answered $status`: $detail")
        $e.Data['Status'] = $status
        throw $e
    }
}

# Downloads a release asset of a private repository. The API answers with a redirect to a signed download address,
# which must be fetched WITHOUT the token (the storage refuses a second authentication).
function Save-ZedGitHubAsset([string]$AssetApiUrl, [string]$Token, [string]$OutFile) {
    Enable-ZedTls12
    $part = "$OutFile.part"
    Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue
    $req = [System.Net.HttpWebRequest]::Create($AssetApiUrl)
    $req.AllowAutoRedirect = $false
    $req.UserAgent = 'zed-deploy'
    $req.Accept = 'application/octet-stream'
    if ($Token) { $req.Headers.Add('Authorization', "Bearer $Token") }
    $req.Timeout = 60000
    $location = $null
    $resp = $null
    try {
        $resp = $req.GetResponse()
        $code = [int]$resp.StatusCode
        if ($code -ge 300 -and $code -lt 400) { $location = $resp.Headers['Location'] }
        elseif ($code -eq 200) {
            $in = $resp.GetResponseStream(); $out = [System.IO.File]::Create($part)
            try { $in.CopyTo($out) } finally { $out.Dispose(); $in.Dispose() }
        }
        else { throw "GitHub answered $code for the asset." }
    }
    catch [System.Net.WebException] {
        $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
        throw "Download of the asset failed ($status): $($_.Exception.Message)"
    }
    finally { if ($resp) { $resp.Close() } }
    if ($location) {
        $wc = New-Object System.Net.WebClient
        $wc.Headers.Add('User-Agent', 'zed-deploy')
        try { $wc.DownloadFile($location, $part) } finally { $wc.Dispose() }
    }
    if (-not (Test-Path -LiteralPath $part)) { throw 'The asset download wrote no file.' }
    Move-Item -LiteralPath $part -Destination $OutFile -Force
}

# The VERSION.txt of a package zip, read without unpacking it.
function Get-ZedZipVersionText([string]$Zip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [System.IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        $entry = $z.Entries | Where-Object { ($_.FullName -replace '\\', '/') -match '^[^/]+/VERSION\.txt$' } | Select-Object -First 1
        if (-not $entry) { throw "$Zip has no <package>/VERSION.txt." }
        $reader = New-Object System.IO.StreamReader($entry.Open())
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    finally { $z.Dispose() }
}

# The commit a package was built from, from its VERSION.txt: "Source commit: <40>" (packages from 2026-12-02 on), else
# "Commit: <short>". Refuses a package built from a checkout with local changes.
function Get-ZedVersionCommit([string]$VersionText) {
    if ($VersionText -match '(?m)^Commit:.*uncommitted') { throw 'The package was built from a checkout with uncommitted changes.' }
    if ($VersionText -match '(?m)^Source commit:\s*([0-9a-fA-F]{40})') { return $Matches[1].ToLowerInvariant() }
    if ($VersionText -match '(?m)^Commit:\s*([0-9a-fA-F]{7,40})') { return $Matches[1].ToLowerInvariant() }
    throw 'The package VERSION.txt names no commit.'
}

# Finds release pkg-<commit>, downloads its zip into $DownloadDir (or reuses one already there with the right SHA-256),
# checks the SHA-256 and that VERSION.txt names $Commit. Returns @{ Zip; Version; Tag; Reused }. Throws with the reason
# on anything missing or wrong; the caller then builds on the server.
# $PublicKey (2026-12-19, H-08): the server's package public key. Given: the release must hold zed-*.zip.sig, signed by
# that key for this zip and this commit, else the package is refused (the caller then builds the commit here). Not given:
# as before (SHA-256 and commit only), with a warning.
function Get-ZedPrebuiltPackage([string]$RepoUrl, [string]$Commit, [string]$DownloadDir, [string]$PublicKey) {
    $Commit = $Commit.ToLowerInvariant()
    if ($Commit -notmatch '^[0-9a-f]{40}$') { throw "the commit to install is not known in full ('$Commit')." }
    $repo = Get-ZedGitHubRepo $RepoUrl
    $tag = Get-ZedPackageTag $Commit
    $token = Get-ZedGitHubToken $RepoUrl
    # Without a stored credential GitHub is asked anonymously: a public repository's releases need none (a private one
    # then answers 404, reported below as no release).
    if (-not $token) { Write-Host '   No GitHub credential stored here: asking GitHub anonymously (public repository).' }
    if (-not $PublicKey) { Write-ZedUnsignedWarning }
    try {
        $release = Invoke-ZedGitHub GET "repos/$repo/releases/tags/$tag" $token
    }
    catch {
        if ($_.Exception.Data['Status'] -eq 404) { throw "no release $tag on GitHub (Publish-ZedPackage.ps1 was not run for this commit)." }
        throw
    }
    $zipAsset = @($release.assets | Where-Object { $_.name -like 'zed-*.zip' })
    $shaAsset = @($release.assets | Where-Object { $_.name -like 'zed-*.zip.sha256' })
    if ($zipAsset.Count -ne 1 -or $shaAsset.Count -ne 1) { throw "release $tag does not hold exactly one zed-*.zip and its .sha256 (it holds: $(@($release.assets | ForEach-Object { $_.name }) -join ', '))." }
    $zipAsset = $zipAsset[0]; $shaAsset = $shaAsset[0]
    if ($shaAsset.name -ne "$($zipAsset.name).sha256") { throw "release ${tag}: $($shaAsset.name) does not belong to $($zipAsset.name)." }
    if ($zipAsset.name -notmatch '^zed-[A-Za-z0-9._-]+\.zip$') { throw "release ${tag}: unexpected file name $($zipAsset.name)." }
    $sigAsset = @($release.assets | Where-Object { $_.name -eq "$($zipAsset.name).sig" })
    if ($PublicKey -and $sigAsset.Count -ne 1) { throw "release $tag holds no signature ($($zipAsset.name).sig): an unsigned package is refused on a server with a package public key." }

    New-Item -ItemType Directory -Force -Path $DownloadDir | Out-Null
    $zip = Join-Path $DownloadDir $zipAsset.name
    $shaFile = "$zip.sha256"
    Save-ZedGitHubAsset $shaAsset.url $token $shaFile
    $sigFile = "$zip.sig"
    Remove-Item -LiteralPath $sigFile -Force -ErrorAction SilentlyContinue
    if ($sigAsset.Count -eq 1) { Save-ZedGitHubAsset $sigAsset[0].url $token $sigFile }
    $expected = ((Get-Content -LiteralPath $shaFile -TotalCount 1) -split '\s+')[0].ToUpperInvariant()
    if ($expected -notmatch '^[0-9A-F]{64}$') { throw "release $tag`: $($shaAsset.name) holds no SHA-256." }
    $reused = $false
    if ((Test-Path -LiteralPath $zip) -and (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -eq $expected) { $reused = $true }
    else {
        Save-ZedGitHubAsset $zipAsset.url $token $zip
        $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        if ($actual -ne $expected) { Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue; throw "the downloaded $($zipAsset.name) does not match its SHA-256 ($actual, expected $expected)." }
    }
    $signed = $false
    if ($PublicKey) {
        try { Test-ZedPackageSignature $zip $sigFile $Commit $PublicKey | Out-Null }
        catch { Remove-Item -LiteralPath $zip, $shaFile, $sigFile -Force -ErrorAction SilentlyContinue; throw "release ${tag}: $($_.Exception.Message)" }
        $signed = $true
    }
    $versionText = Get-ZedZipVersionText $zip
    $built = Get-ZedVersionCommit $versionText
    if (-not $Commit.StartsWith($built)) { throw "the package in $tag was built from $built, not from $Commit." }
    $version = (($versionText -split "`r?`n") | Select-Object -First 1).Trim()
    @{ Zip = $zip; Version = $version; Tag = $tag; Reused = $reused; Signed = $signed; SizeMb = [math]::Round($zipAsset.size / 1MB, 1) }
}

# ---------------------------------------------------------------- package signature (2026-12-19, security audit H-08)

# The .sig file next to a zip (a release asset zed-<version>.zip.sig), plain text:
#   ZED-PACKAGE-SIGNATURE v1
#   file: zed-<version>.zip
#   sha256: <SHA-256 of the zip, 64 hex digits>
#   commit: <the full commit it was built from>
#   key: <fingerprint of the public key>
#   signature: <base64 RSA-PSS SHA-256 signature of the five lines above, each ending with a line feed>
# The keys are RSA 3072 (System.Security.Cryptography.RSACng, part of Windows; no extra module). The private key file is
# its XML protected with Windows DPAPI for the Windows user who made it (it opens only for that user on that PC); the
# public key file is the plain XML of the public half.

function Get-ZedRsa {
    # RSACng: Windows' own provider; RSACryptoServiceProvider cannot do PSS.
    New-Object System.Security.Cryptography.RSACng
}

function Get-ZedKeyFingerprint([string]$PublicXml) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $h = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($PublicXml.Trim())) } finally { $sha.Dispose() }
    (([BitConverter]::ToString($h) -replace '-', '').Substring(0, 32)).ToLowerInvariant()
}

function Read-ZedPublicKey([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "the package public key $Path does not exist." }
    $xml = (Get-Content -LiteralPath $Path -Raw).Trim()
    if ($xml -notmatch '^<RSAKeyValue>' -or $xml -match '<D>') { throw "$Path is not an RSA public key (an <RSAKeyValue> without private parts)." }
    $rsa = Get-ZedRsa
    $rsa.FromXmlString($xml)
    if ($rsa.KeySize -lt 3072) { $rsa.Dispose(); throw "$Path holds a $($rsa.KeySize)-bit key; 3072 bits or more are needed." }
    @{ Rsa = $rsa; Fingerprint = (Get-ZedKeyFingerprint $xml) }
}

function Read-ZedPrivateKey([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "the package signing key $Path does not exist (New-ZedPackageSigningKey.ps1)." }
    Add-Type -AssemblyName System.Security
    try {
        $bytes = [System.Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String((Get-Content -LiteralPath $Path -Raw).Trim()),
            $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
    }
    catch { throw "the package signing key $Path cannot be opened by $([Environment]::UserName) on this PC (DPAPI): it opens only for the Windows user who made it." }
    try {
        $xml = [System.Text.Encoding]::UTF8.GetString($bytes)
        $rsa = Get-ZedRsa
        $rsa.FromXmlString($xml)
        @{ Rsa = $rsa; Fingerprint = (Get-ZedKeyFingerprint $rsa.ToXmlString($false)) }
    }
    finally { [Array]::Clear($bytes, 0, $bytes.Length) }
}

function Get-ZedSignedLines([string]$FileName, [string]$Sha256, [string]$Commit, [string]$Fingerprint) {
    "ZED-PACKAGE-SIGNATURE v1`nfile: $FileName`nsha256: $($Sha256.ToUpperInvariant())`ncommit: $($Commit.ToLowerInvariant())`nkey: $Fingerprint`n"
}

# Writes <zip>.sig. Returns its path.
function New-ZedPackageSignature([string]$Zip, [string]$Commit, [string]$SigningKey) {
    if ($Commit -notmatch '^[0-9a-f]{40}$') { throw "the commit to sign is not known in full ('$Commit')." }
    $key = Read-ZedPrivateKey $SigningKey
    try {
        $name = [System.IO.Path]::GetFileName($Zip)
        $hash = (Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash
        $text = Get-ZedSignedLines $name $hash $Commit $key.Fingerprint
        $signature = $key.Rsa.SignData([System.Text.Encoding]::UTF8.GetBytes($text), [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pss)
        $sigFile = "$Zip.sig"
        [System.IO.File]::WriteAllText($sigFile, $text + 'signature: ' + [Convert]::ToBase64String($signature) + "`n", (New-Object System.Text.UTF8Encoding($false)))
        $sigFile
    }
    finally { $key.Rsa.Dispose() }
}

# Checks <zip>.sig (or $SigFile) against the public key. $Commit: the full commit expected, or the start of it as
# VERSION.txt names it. Throws with the reason; returns the signed commit.
function Test-ZedPackageSignature([string]$Zip, [string]$SigFile, [string]$Commit, [string]$PublicKey) {
    if (-not $SigFile) { $SigFile = "$Zip.sig" }
    if (-not (Test-Path -LiteralPath $SigFile)) { throw "$([System.IO.Path]::GetFileName($Zip)) has no signature ($([System.IO.Path]::GetFileName($SigFile)) missing): the package is not signed." }
    $lines = @((Get-Content -LiteralPath $SigFile -Raw) -split "`r?`n" | Where-Object { $_ -ne '' })
    if ($lines.Count -ne 6 -or $lines[0] -ne 'ZED-PACKAGE-SIGNATURE v1') { throw "$SigFile is not a ZED package signature." }
    $field = @{}
    foreach ($l in $lines[1..5]) { if ($l -match '^([a-z0-9]+): (.+)$') { $field[$Matches[1]] = $Matches[2] } }
    foreach ($f in 'file', 'sha256', 'commit', 'key', 'signature') { if (-not $field[$f]) { throw "$SigFile has no '$f' line." } }
    $pub = Read-ZedPublicKey $PublicKey
    try {
        if ($field.key -ne $pub.Fingerprint) { throw "the package was signed with key $($field.key), not with the server's key $($pub.Fingerprint) ($PublicKey)." }
        try { $sigBytes = [Convert]::FromBase64String($field.signature) } catch { throw "$SigFile holds no valid signature." }
        $text = Get-ZedSignedLines $field.file $field.sha256 $field.commit $field.key
        $ok = $pub.Rsa.VerifyData([System.Text.Encoding]::UTF8.GetBytes($text), $sigBytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pss)
        if (-not $ok) { throw "the signature in $([System.IO.Path]::GetFileName($SigFile)) is not valid: the package or its signature was changed after signing." }
    }
    finally { $pub.Rsa.Dispose() }
    if ($field.file -ne [System.IO.Path]::GetFileName($Zip)) { throw "the signature is for $($field.file), not for $([System.IO.Path]::GetFileName($Zip))." }
    $actual = (Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash
    if ($actual -ne $field.sha256.ToUpperInvariant()) { throw "$([System.IO.Path]::GetFileName($Zip)) is not the signed file (SHA-256 $actual, signed $($field.sha256))." }
    $signedCommit = $field.commit.ToLowerInvariant()
    if ($Commit -and -not $signedCommit.StartsWith($Commit.ToLowerInvariant())) { throw "the package was signed as commit $signedCommit, not $Commit." }
    $signedCommit
}

# The server's public key: -PackagePublicKey when given, else <InstallRoot>\package-signing.public.xml when it exists.
# Returns $null when none is set up (packages are then taken unsigned, with a warning).
function Resolve-ZedPackagePublicKey([string]$Explicit, [string]$InstallRoot) {
    if ($Explicit) {
        if (-not (Test-Path -LiteralPath $Explicit)) { throw "-PackagePublicKey $Explicit does not exist." }
        return (Resolve-Path -LiteralPath $Explicit).ProviderPath
    }
    if ($InstallRoot) {
        $default = Join-Path $InstallRoot 'package-signing.public.xml'
        if (Test-Path -LiteralPath $default) { return $default }
    }
    $null
}

function Write-ZedUnsignedWarning {
    Write-Host '   WARNING: no package public key on this server (<InstallRoot>\package-signing.public.xml): the prebuilt package is' -ForegroundColor Yellow
    Write-Host '            checked against its own SHA-256 only, which whoever can change the GitHub release can also change.' -ForegroundColor Yellow
    Write-Host '            Set up package signing: docs/SECURITY-STEPS.md (H-08).' -ForegroundColor Yellow
}

# ---------------------------------------------------------------- folder comparison

# Compares a package folder with an installed folder as robocopy /MIR would copy it (directories named in $ExcludeDirs
# and files matching $ExcludeFiles, at any depth, are left out on both sides). Returns $null when identical, else a
# short reason naming a few of the files. Same size and time stamp counts as identical (robocopy keeps the package's
# time stamps); otherwise the contents are compared by SHA-256.
function Compare-ZedFolder([string]$Source, [string]$Dest, [string[]]$ExcludeDirs = @('logs', 'App_Data'), [string[]]$ExcludeFiles = @('app_offline.htm')) {
    if (-not (Test-Path -LiteralPath $Source)) { return "package folder $Source is missing" }
    if (-not (Test-Path -LiteralPath $Dest)) { return 'not installed yet' }
    function Get-Files([string]$Root) {
        $root = (Resolve-Path -LiteralPath $Root).ProviderPath.TrimEnd('\') + '\'
        $map = New-Object 'System.Collections.Generic.Dictionary[string,System.IO.FileInfo]' ([StringComparer]::OrdinalIgnoreCase)
        foreach ($f in [System.IO.Directory]::EnumerateFiles($root, '*', [System.IO.SearchOption]::AllDirectories)) {
            $rel = $f.Substring($root.Length)
            $parts = $rel.Split('\')
            $skip = $false
            for ($i = 0; $i -lt $parts.Count - 1; $i++) { foreach ($d in $ExcludeDirs) { if ($parts[$i] -like $d) { $skip = $true } } }
            foreach ($x in $ExcludeFiles) { if ($parts[-1] -like $x) { $skip = $true } }
            if (-not $skip) { $map[$rel] = New-Object System.IO.FileInfo($f) }
        }
        return ,$map
    }
    $a = Get-Files $Source
    $b = Get-Files $Dest
    $added = @($a.Keys | Where-Object { -not $b.ContainsKey($_) })
    $removed = @($b.Keys | Where-Object { -not $a.ContainsKey($_) })
    $changed = New-Object System.Collections.Generic.List[string]
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        foreach ($k in $a.Keys) {
            if (-not $b.ContainsKey($k)) { continue }
            $fa = $a[$k]; $fb = $b[$k]
            if ($fa.Length -ne $fb.Length) { $changed.Add($k); continue }
            if ($fa.LastWriteTimeUtc -eq $fb.LastWriteTimeUtc) { continue }
            $ha = $null; $hb = $null
            $s = $fa.OpenRead(); try { $ha = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
            $s = $fb.OpenRead(); try { $hb = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
            # The static web assets manifest (*.staticwebassets.endpoints.json) carries the build time of the compressed
            # copies (blazor.*.js.br / .gz) as Last-Modified; its ETags are content hashes. Same apart from those: unchanged.
            if ($ha -ne $hb -and $k -like '*.staticwebassets.endpoints.json') {
                $pattern = '("Name"\s*:\s*"Last-Modified"\s*,\s*"Value"\s*:\s*")[^"]*(")'
                $ta = [regex]::Replace([System.IO.File]::ReadAllText($fa.FullName), $pattern, '$1$2')
                $tb = [regex]::Replace([System.IO.File]::ReadAllText($fb.FullName), $pattern, '$1$2')
                if ($ta -ceq $tb) { $hb = $ha }
            }
            if ($ha -ne $hb) { $changed.Add($k) }
        }
    }
    finally { $sha.Dispose() }
    if (-not $added.Count -and -not $removed.Count -and -not $changed.Count) { return $null }
    $parts = @()
    foreach ($set in @(@{ N = 'changed'; L = @($changed) }, @{ N = 'new'; L = $added }, @{ N = 'to remove'; L = $removed })) {
        if ($set.L.Count) {
            $names = @($set.L | Sort-Object { if ($_ -match '(?i)web\.config$|appsettings') { 0 } else { 1 } }, { $_ } | Select-Object -First 3)
            $parts += "$($set.L.Count) $($set.N) ($($names -join ', ')$(if ($set.L.Count -gt 3) { ', ...' }))"
        }
    }
    'files: ' + ($parts -join '; ')
}

# ---------------------------------------------------------------- Security:Passwords (2026-12-24, docs/PASSWORDS.md)
# Used by Update-ZedFromGit.ps1 (the one-time move from Dual to Migrate), Set-ZedPasswordMode.ps1 (by hand, and back) and
# Clear-ZedReadablePasswords.ps1. Nothing here prints a password, a hash or a connection string.

$ZedPasswordKey = 'Security__Passwords'
# Written in Common when the mode was set by one of these scripts: a later Dual is then somebody's choice, and the
# deployment leaves it alone. Keys starting with _ are notes: Install-ZedIis.ps1 never puts them on an app pool.
$ZedPasswordMark = '_Passwords_set'
$ZedPasswordApps = [ordered]@{
    Main               = @{ Group = 'Portals'; Database = 'Main';         Pool = 'ZedV4-Main' }
    Consultancy        = @{ Group = 'Portals'; Database = 'Consultancy';  Pool = 'ZedV4-Consultancy' }
    Surveillance       = @{ Group = 'Portals'; Database = 'Surveillance'; Pool = 'ZedV4-Surveillance' }
    MobileMain         = @{ Group = 'Mobile';  Database = 'Main';         Pool = 'ZedV4-Mobile-Main' }
    MobileConsultancy  = @{ Group = 'Mobile';  Database = 'Consultancy';  Pool = 'ZedV4-Mobile-Consultancy' }
    MobileSurveillance = @{ Group = 'Mobile';  Database = 'Surveillance'; Pool = 'ZedV4-Mobile-Surveillance' }
}
$ZedPasswordDatabases = [ordered]@{ Main = 'ZEDCS_V2_LIVE'; Consultancy = 'ZED_CONSULTANT'; Surveillance = 'ZED_SURVEILLANCE' }

# One application's settings merged as Install-ZedIis.ps1 merges them (Common, Portals or Mobile, its own section).
function Get-ZedMergedSettings($Json, [string]$App) {
    $merged = @{}
    foreach ($name in 'Common', $ZedPasswordApps[$App].Group, $App) {
        $section = $Json.PSObject.Properties[$name]
        if (-not $section -or $section.Value -isnot [System.Management.Automation.PSCustomObject]) { continue }
        foreach ($p in $section.Value.PSObject.Properties) { if ($p.Name -notlike '_*') { $merged[$p.Name] = [string]$p.Value } }
    }
    $merged
}

# The mode each application gets from the settings file; nothing set means Dual, as in the applications.
function Get-ZedPasswordModes($Json) {
    $modes = [ordered]@{}
    foreach ($app in $ZedPasswordApps.Keys) {
        $value = ([string](Get-ZedMergedSettings $Json $app)[$ZedPasswordKey]).Trim()
        $modes[$app] = if ($value) { $value } else { 'Dual' }
    }
    $modes
}

# The mode in Common only, so that every portal and mobile host gets the same one. Changes $Json in memory.
function Set-ZedPasswordModeValue($Json, [string]$Mode, [string]$By) {
    if (-not $Json.PSObject.Properties['Common']) { $Json | Add-Member -NotePropertyName 'Common' -NotePropertyValue ([pscustomobject]@{}) }
    foreach ($section in @($Json.PSObject.Properties)) {
        if ($section.Name -eq 'Common' -or $section.Value -isnot [System.Management.Automation.PSCustomObject]) { continue }
        if ($section.Value.PSObject.Properties[$ZedPasswordKey]) { $section.Value.PSObject.Properties.Remove($ZedPasswordKey) }
    }
    $Json.Common | Add-Member -NotePropertyName $ZedPasswordKey -NotePropertyValue $Mode -Force
    $Json.Common | Add-Member -NotePropertyName $ZedPasswordMark -NotePropertyValue "$Mode, $(Get-Date -Format 'yyyy-MM-dd HH:mm'), $By" -Force
}

# Writes the settings file after copying the previous one next to it (administrators only); returns the copy's path.
function Save-ZedSettings($Json, [string]$Settings) {
    $backup = "$Settings.$(Get-Date -Format 'yyyyMMdd-HHmmss').bak"
    Copy-Item -LiteralPath $Settings -Destination $backup
    & icacls $backup /inheritance:r /grant:r 'BUILTIN\Administrators:(F)' 'NT AUTHORITY\SYSTEM:(F)' | Out-Null
    $global:LASTEXITCODE = 0
    try {
        [IO.File]::WriteAllText($Settings, ($Json | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $false))
        Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json | Out-Null
    }
    catch { [IO.File]::WriteAllBytes($Settings, [IO.File]::ReadAllBytes($backup)); throw }
    $backup
}

function Connect-ZedDatabase([string]$SqlServer, [string]$Database, [System.Management.Automation.PSCredential]$Credential) {
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $SqlServer; $b['Initial Catalog'] = $Database; $b['TrustServerCertificate'] = $true
    $b['Application Name'] = 'ZED deploy'; $b['Pooling'] = $false
    if ($Credential) { $b['User ID'] = $Credential.UserName; $b['Password'] = $Credential.GetNetworkCredential().Password } else { $b['Integrated Security'] = $true }
    $c = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
    $c.Open()
    $c
}

# Rows of one statement as objects. @Parameters: name -> value.
function Invoke-ZedSql($Connection, [string]$Sql, [hashtable]$Parameters = @{}, [int]$Timeout = 600) {
    $cmd = $Connection.CreateCommand(); $cmd.CommandText = $Sql; $cmd.CommandTimeout = $Timeout
    foreach ($k in $Parameters.Keys) { [void]$cmd.Parameters.AddWithValue($k, $Parameters[$k]) }
    $table = New-Object System.Data.DataTable
    $reader = $cmd.ExecuteReader()
    # Every result is read: an error after the first one (the update behind a procedure's counts) must not go unseen.
    try { $table.Load($reader); while (-not $reader.IsClosed -and $reader.NextResult()) { } } finally { $reader.Close() }
    ,@($table.Rows)
}

# Whether a login may run a procedure of the connected database: as that login where SQL Server can take its place, else
# from its user, roles and grants. $null when the login has no way into the database.
function Test-ZedExecuteRight($Connection, [string]$Login, [string]$Procedure) {
    try {
        $rows = Invoke-ZedSql $Connection @"
DECLARE @r int; DECLARE @s nvarchar(max) = N'EXECUTE AS LOGIN = N''' + REPLACE(@login, '''', '''''') + N''';
SET @r = HAS_PERMS_BY_NAME(@p, N''OBJECT'', N''EXECUTE''); REVERT;';
EXEC sp_executesql @s, N'@p nvarchar(300), @r int OUTPUT', @p = @proc, @r = @r OUTPUT; SELECT @r AS Allowed;
"@ @{ '@login' = $Login; '@proc' = "dbo.$Procedure" }
        if ($rows[0].Allowed -isnot [DBNull]) { return [int]$rows[0].Allowed -eq 1 }
    }
    catch { }
    $rows = Invoke-ZedSql $Connection @"
IF IS_SRVROLEMEMBER('sysadmin', @login) = 1 BEGIN SELECT 1 AS Allowed; RETURN; END;
DECLARE @me int = (SELECT dp.principal_id FROM sys.server_principals sp JOIN sys.database_principals dp ON dp.sid = sp.sid WHERE sp.name = @login AND sp.is_disabled = 0);
IF @me IS NULL BEGIN SELECT CAST(NULL AS int) AS Allowed; RETURN; END;
WITH R AS (SELECT @me AS Id UNION ALL SELECT m.role_principal_id FROM sys.database_role_members m JOIN R ON R.Id = m.member_principal_id),
P AS (SELECT dp.state FROM sys.database_permissions dp WHERE (dp.grantee_principal_id IN (SELECT Id FROM R) OR dp.grantee_principal_id = 0)
      AND dp.permission_name IN ('EXECUTE', 'CONTROL')
      AND (dp.class = 0 OR (dp.class = 3 AND dp.major_id = SCHEMA_ID('dbo')) OR (dp.class = 1 AND dp.major_id = OBJECT_ID(@proc))))
SELECT CASE WHEN EXISTS (SELECT 1 FROM R JOIN sys.database_principals x ON x.principal_id = R.Id WHERE x.name IN ('db_owner', 'dbo')) THEN 1
            WHEN EXISTS (SELECT 1 FROM P WHERE state = 'D') THEN 0 WHEN EXISTS (SELECT 1 FROM P WHERE state IN ('G', 'W')) THEN 1 ELSE 0 END AS Allowed;
"@ @{ '@login' = $Login; '@proc' = "dbo.$Procedure" }
    if ($rows[0].Allowed -is [DBNull]) { return $null }
    [int]$rows[0].Allowed -eq 1
}

# The Windows account of an app pool, for a connection string without a user name.
function Get-ZedPoolLogin([string]$Pool) {
    if (Get-Module -ListAvailable WebAdministration) {
        try {
            Import-Module WebAdministration -ErrorAction Stop
            $model = (Get-Item "IIS:\AppPools\$Pool" -ErrorAction Stop).processModel
            switch ([string]$model.identityType) {
                'SpecificUser' { return [string]$model.userName }
                'LocalSystem' { return 'NT AUTHORITY\SYSTEM' }
                'NetworkService' { return 'NT AUTHORITY\NETWORK SERVICE' }
                'LocalService' { return 'NT AUTHORITY\LOCAL SERVICE' }
            }
        }
        catch { }
    }
    "IIS APPPOOL\$Pool"
}

# What would stop sign-ins in Migrate, as a list of texts (empty = ready). In Dual a host that may not read or write the
# hashes only logs a warning; in Migrate its sign-ins fail. So every host's own login is checked first.
function Get-ZedPasswordBlockers($Json, [string]$SqlServer, [string]$DatabasePrefix, [System.Management.Automation.PSCredential]$Credential) {
    $problems = New-Object System.Collections.Generic.List[string]
    $connections = @{}
    try {
        foreach ($key in $ZedPasswordDatabases.Keys) {
            $name = "$DatabasePrefix$($ZedPasswordDatabases[$key])"
            try {
                $connections[$key] = Connect-ZedDatabase $SqlServer $name $Credential
                $ok = Invoke-ZedSql $connections[$key] "SELECT CASE WHEN OBJECT_ID('dbo.V4UserPasswords','U') IS NOT NULL AND OBJECT_ID('dbo.SP_V4_GET_PASSWORD','P') IS NOT NULL AND OBJECT_ID('dbo.SP_V4_SET_PASSWORD_HASH','P') IS NOT NULL THEN 1 ELSE 0 END AS Ok"
                if ([int]$ok[0].Ok -ne 1) { $problems.Add("$name has no password hash table yet (migration 0005)") }
            }
            catch { $problems.Add("$name could not be checked ($($_.Exception.GetBaseException().Message))") }
        }
        if ($problems.Count) { return ,$problems.ToArray() }
        foreach ($app in $ZedPasswordApps.Keys) {
            $merged = Get-ZedMergedSettings $Json $app
            $own = $ZedPasswordApps[$app].Database
            $needs = @(@{ Db = $own; Procs = 'SP_V4_GET_PASSWORD', 'SP_V4_SET_PASSWORD_HASH' })
            # Agencies and assessors copied from main: the surveillance hosts read main's hash (#111).
            if ($own -eq 'Surveillance') { $needs += @{ Db = 'Main'; Procs = @('SP_V4_GET_PASSWORD') } }
            foreach ($need in $needs) {
                $text = $merged["ConnectionStrings__$($need.Db)"]
                if (-not $text) { $problems.Add("${app}: ConnectionStrings__$($need.Db) is not set"); continue }
                # The generic builder: the applications' SQL client knows keywords this one does not.
                $parts = New-Object System.Data.Common.DbConnectionStringBuilder
                try { $parts.set_ConnectionString($text) } catch { $problems.Add("${app}: ConnectionStrings__$($need.Db) cannot be read"); continue }
                $login = $null
                foreach ($k in 'User ID', 'UID', 'User') { if (-not $login -and $parts.ContainsKey($k)) { $login = [string]$parts[$k] } }
                if (-not $login) { $login = Get-ZedPoolLogin $ZedPasswordApps[$app].Pool }
                foreach ($proc in $need.Procs) {
                    $right = Test-ZedExecuteRight $connections[$need.Db] $login $proc
                    if ($null -eq $right) { $problems.Add("${app}: its login $login is not found in $DatabasePrefix$($ZedPasswordDatabases[$need.Db])"); break }
                    if (-not $right) { $problems.Add("${app}: its login $login may not run $proc in $DatabasePrefix$($ZedPasswordDatabases[$need.Db]) (GRANT EXECUTE)") }
                }
            }
        }
    }
    finally { foreach ($c in $connections.Values) { $c.Dispose() } }
    ,$problems.ToArray()
}

# What a deployment should do about the mode: @{ Action = 'Switch' | 'None'; Text }.
function Get-ZedPasswordPlan($Json, [string[]]$Apps) {
    $modes = Get-ZedPasswordModes $Json
    $distinct = @($modes.Values | ForEach-Object { $_.ToLowerInvariant() } | Select-Object -Unique)
    $mark = if ($Json.PSObject.Properties['Common']) { [string]$Json.Common.$ZedPasswordMark } else { '' }
    if ($distinct -notcontains 'dual') {
        $same = if ($distinct.Count -eq 1) { $modes['Main'] } else { ($modes.Keys | ForEach-Object { "$_ $($modes[$_])" }) -join ', ' }
        return @{ Action = 'None'; Text = "Security__Passwords is $same`: nothing to change" }
    }
    if ($distinct -contains 'hashonly') { return @{ Action = 'None'; Warn = $true; Text = "Security__Passwords differs between applications ($(($modes.Keys | ForEach-Object { "$_ $($modes[$_])" }) -join ', ')): not changed. Give them one mode with Set-ZedPasswordMode.ps1." } }
    if ($mark -match '^Dual') { return @{ Action = 'None'; Text = "Security__Passwords stays Dual: it was set back by hand ($mark). To move on: .\deploy\Set-ZedPasswordMode.ps1 -Mode Migrate -Apply" } }
    if ($mark) { return @{ Action = 'None'; Warn = $true; Text = "Security__Passwords is Dual although it was already moved once ($mark): taken as somebody's choice and not changed. To move on: .\deploy\Set-ZedPasswordMode.ps1 -Mode Migrate -Apply" } }
    $missing = @($ZedPasswordApps.Keys | Where-Object { $Apps -notcontains $_ })
    if ($missing.Count) { return @{ Action = 'None'; Warn = $true; Text = "Security__Passwords stays Dual in this run: all six applications must change together, and $($missing -join ', ') $(if ($missing.Count -eq 1) { 'is' } else { 'are' }) not part of it (-IncludeMobile)." } }
    @{ Action = 'Switch'; Text = 'Security__Passwords: Dual -> Migrate, for the three portals and the three mobile hosts together' }
}
