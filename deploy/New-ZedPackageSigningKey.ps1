<#
.SYNOPSIS
  Makes the key pair that signs the prebuilt packages (2026-12-19, security audit H-08). Run it ONCE, on the development
  PC that runs Publish-ZedPackage.ps1, as the Windows user who publishes. Never on GitHub, never on the server.
.DESCRIPTION
  Writes two files into -Folder (default %USERPROFILE%\.zed-signing, which must be outside any Git working tree):
    zed-package-signing.key         the private key: RSA 3072 as XML, protected with Windows DPAPI for this Windows user
                                    (it opens only for this user on this PC; a copy elsewhere is useless). Publish-ZedPackage.ps1
                                    finds it there and signs every package with it.
    zed-package-signing.public.xml  the public key: copy it to the server as E:\ZedV4\package-signing.public.xml. From then
                                    on the server installs only packages signed by this key (an unsigned or changed package
                                    is refused and the commit is built on the server instead).
  The folder is made readable by this user and SYSTEM only. The script prints the key's fingerprint (also in every .sig).
  An existing key is never overwritten (-Replace makes a new pair; the server then needs the new public key, and
  packages signed with the old one are refused).
  Lost PC or key: make a new pair (-Replace) and replace the public key on the server. Leaked key: the same, at once.
  Windows PowerShell 5.1 or later. No module, no download: .NET's RSACng and DPAPI, both part of Windows.
.EXAMPLE
  .\deploy\New-ZedPackageSigningKey.ps1
#>
[CmdletBinding()]
param(
    [string]$Folder = (Join-Path $env:USERPROFILE '.zed-signing'),
    [switch]$Replace
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')

$Folder = [IO.Path]::GetFullPath($Folder)
$keyFile = Join-Path $Folder 'zed-package-signing.key'
$publicFile = Join-Path $Folder 'zed-package-signing.public.xml'

# Never inside a Git working tree: the key must not end up in a commit.
$probe = $Folder
while ($probe) {
    if (Test-Path (Join-Path $probe '.git')) { throw "$Folder is inside the Git working tree $probe. Choose a folder outside any repository." }
    $probe = Split-Path -Parent $probe
}
if ((Test-Path -LiteralPath $keyFile) -and -not $Replace) {
    $existing = Read-ZedPublicKey $publicFile
    $existing.Rsa.Dispose()
    Write-Host "A package signing key exists already: $keyFile (fingerprint $($existing.Fingerprint)). Nothing changed (-Replace makes a new pair)." -ForegroundColor Yellow
    return
}

New-Item -ItemType Directory -Force -Path $Folder | Out-Null
# This user and SYSTEM only (no inherited access), before the key is written.
& icacls $Folder /inheritance:r /grant:r "$($env:USERDOMAIN)\$($env:USERNAME):(OI)(CI)F" 'NT AUTHORITY\SYSTEM:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls could not restrict $Folder." }

Add-Type -AssemblyName System.Security
$rsa = New-Object System.Security.Cryptography.RSACng 3072
try {
    $privateBytes = [Text.Encoding]::UTF8.GetBytes($rsa.ToXmlString($true))
    try {
        $protected = [Security.Cryptography.ProtectedData]::Protect($privateBytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    }
    finally { [Array]::Clear($privateBytes, 0, $privateBytes.Length) }
    $publicXml = $rsa.ToXmlString($false)
}
finally { $rsa.Dispose() }

$utf8 = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText($keyFile, [Convert]::ToBase64String($protected), $utf8)
[IO.File]::WriteAllText($publicFile, $publicXml, $utf8)

# The pair works: sign and check a test text.
$probeFile = Join-Path $Folder 'self-test.zip'
[IO.File]::WriteAllText($probeFile, 'self-test', $utf8)
try {
    $sig = New-ZedPackageSignature $probeFile ('0' * 40) $keyFile
    Test-ZedPackageSignature $probeFile $sig ('0' * 40) $publicFile | Out-Null
}
finally { Remove-Item -LiteralPath $probeFile, "$probeFile.sig" -Force -ErrorAction SilentlyContinue }

Write-Host ''
Write-Host "Package signing key made (fingerprint $(Get-ZedKeyFingerprint $publicXml))." -ForegroundColor Green
Write-Host "  Private key: $keyFile (opens for $($env:USERNAME) on this PC only; never copy it to GitHub or the server)"
Write-Host "  Public key:  $publicFile"
Write-Host ''
Write-Host 'Next (docs/SECURITY-STEPS.md, H-08):'
Write-Host '  1. Copy the PUBLIC key to the server as E:\ZedV4\package-signing.public.xml (Remote Desktop copy and paste is fine).'
Write-Host '  2. On the development PC, the next .\deploy\Publish-ZedPackage.ps1 signs the package (it says "signed and checked").'
Write-Host '  3. On the server, .\deploy\Deploy-Zed.ps1 then says "Package signature required" and installs signed packages only.'
