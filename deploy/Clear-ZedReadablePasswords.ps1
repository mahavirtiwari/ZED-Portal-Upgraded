<#
.SYNOPSIS
  Removes the readable passwords that are no longer needed from the three ZED databases. Shows counts only; changes nothing
  unless -Apply, and then asks before each step. Run it after the deployment that set Security__Passwords to Migrate, once
  sign-in is confirmed on the portals and the apps (docs/PASSWORDS.md).

.DESCRIPTION
  Step 1  Users.Password of every account that has a hash (SP_V4_PURGE_PLAIN_PASSWORDS, scope HASHED), and the passwords
          left in FailedLogins. Before that, each stored hash is checked against the readable password it stands for. Where
          they differ, the account is left as it is (its out-of-date hash is removed) and moves at its next sign-in, so this
          step locks nobody out. Accounts without a hash are never touched: they too move at their next sign-in.
  Step 2  The old copies in UsersBkp and DummyUsersForError, where those tables exist: Password is set to NULL, the rows stay.
  Step 3  Only if there are any: surveillance accounts whose password differs from the same account's on the main portal.
          They keep both until this step; after it, only the main portal's password works on the surveillance portal.
  A step runs only after its word is typed. None of it can be undone, and nobody's password changes. Older database backups
  still hold the readable passwords.
  It refuses to run unless every application is on Migrate. It never uses scope ALL and never sets HashOnly.
  Only counts are shown: no User ID, password or hash. Windows PowerShell 5.1 or later, as a user who may change the databases.

.EXAMPLE
  .\deploy\Clear-ZedReadablePasswords.ps1
  PREVIEW: counts per database.
.EXAMPLE
  .\deploy\Clear-ZedReadablePasswords.ps1 -Apply
#>
[CmdletBinding()]
param(
    [string]$Settings = 'E:\ZedV4\settings.json',
    [string]$SqlServer = '.\SQLEXPRESS',
    [string]$DatabasePrefix = 'ZEDV4_',
    [System.Management.Automation.PSCredential]$SqlCredential,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ZedDeployTools.ps1')

# ---------------------------------------------------------------- only in Migrate
if (-not (Test-Path -LiteralPath $Settings)) { throw "Settings file $Settings is missing." }
$modes = Get-ZedPasswordModes (Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json)
$dual = @($modes.Keys | Where-Object { $modes[$_] -ne 'Migrate' })
if (Get-Module -ListAvailable WebAdministration) {
    try {
        Import-Module WebAdministration -ErrorAction Stop
        foreach ($app in $ZedPasswordApps.Keys) {
            $pool = $ZedPasswordApps[$app].Pool
            if (-not (Test-Path "IIS:\AppPools\$pool")) { continue }
            $set = Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables/add[@name='$ZedPasswordKey']"
            if (-not $set -or [string]$set.value -ne 'Migrate') { $dual += "$app (app pool $pool)" }
        }
    }
    catch { throw "The app pools could not be read ($($_.Exception.Message)): run this in an administrator PowerShell." }
}
if ($dual.Count) { throw "Security__Passwords is not Migrate for: $(@($dual | Select-Object -Unique) -join ', '). Nothing was changed. Deploy first, or run .\deploy\Set-ZedPasswordMode.ps1 -Mode Migrate -Apply." }

# ---------------------------------------------------------------- checking hashes (PasswordStore.Verify, scheme u1)
if (-not ('ZedPasswordCheck' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
public static class ZedPasswordCheck
{
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string id, string impl, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr h, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr h, byte[] pwd, int cbPwd, byte[] salt, int cbSalt, ulong iterations, byte[] key, int cbKey, uint flags);

    static uint Read(byte[] b, int at) { return ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3]; }

    static bool Verify(IntPtr sha512, string hash, string password)
    {
        if (string.IsNullOrEmpty(hash) || password == null || !hash.StartsWith("u1$", StringComparison.Ordinal)) return false;
        byte[] b;
        try { b = Convert.FromBase64String(hash.Substring(3)); } catch (FormatException) { return false; }
        if (b.Length < 13 || b[0] != 1 || Read(b, 1) != 2) return false;
        uint iterations = Read(b, 5); int saltLength = (int)Read(b, 9);
        if (saltLength < 16 || b.Length - 13 - saltLength < 16) return false;
        byte[] salt = new byte[saltLength], expected = new byte[b.Length - 13 - saltLength], actual = new byte[b.Length - 13 - saltLength];
        Buffer.BlockCopy(b, 13, salt, 0, salt.Length); Buffer.BlockCopy(b, 13 + saltLength, expected, 0, expected.Length);
        byte[] typed = Encoding.UTF8.GetBytes(password.TrimEnd().ToUpperInvariant());
        int status = BCryptDeriveKeyPBKDF2(sha512, typed, typed.Length, salt, salt.Length, iterations, actual, actual.Length, 0);
        if (status != 0) throw new InvalidOperationException("BCryptDeriveKeyPBKDF2 failed: " + status);
        int diff = 0; for (int i = 0; i < expected.Length; i++) diff |= expected[i] ^ actual[i];
        return diff == 0;
    }

    // Half of the processors, so that the sites on this machine stay quick.
    public static bool[] VerifyAll(string[] hashes, string[] passwords)
    {
        IntPtr h; int status = BCryptOpenAlgorithmProvider(out h, "SHA512", null, 8);
        if (status != 0) throw new InvalidOperationException("BCryptOpenAlgorithmProvider failed: " + status);
        try
        {
            bool[] ok = new bool[hashes.Length];
            Parallel.For(0, hashes.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i => { ok[i] = Verify(h, hashes[i], passwords[i]); });
            return ok;
        }
        finally { BCryptCloseAlgorithmProvider(h, 0); }
    }
}
'@
}

$readable = "U.Password IS NOT NULL AND LEN(U.Password) > 0 AND NOT (LEN(U.Password) = 49 AND LEFT(U.Password, 3) = 'V4!')"
$connections = [ordered]@{}
function Read-Text($Value) { if ($null -eq $Value -or $Value -is [DBNull]) { $null } else { [string]$Value } }

# The accounts of one database that have a hash (their own or, on surveillance, main's) and still a readable password,
# sorted by what may happen to them:
#   Clear    the hash they will sign in with is of this password
#   Stale    their own hash is of another (older) password: they must keep the readable one until they sign in
#   Differs  surveillance only: main holds another password for the same account
#   Waiting  surveillance only: as Differs, but main has no hash yet: both stay until the account has signed in on main
#   NoHash   surveillance only: main's hash is of this password, but there is none here yet (moves at the next sign-in)
function Get-Accounts([string]$Key) {
    $rows = Invoke-ZedSql $connections[$Key] "SELECT U.UserId, U.RoleId, U.Password, P.PasswordHash FROM dbo.Users U LEFT JOIN dbo.V4UserPasswords P ON P.UserId = U.UserId WHERE $readable$(if ($Key -ne 'Surveillance') { ' AND P.UserId IS NOT NULL' })"
    $main = @{}
    if ($Key -eq 'Surveillance') {
        # Main's row as SP_V4_GET_PASSWORD picks it: the active one, then the newest.
        foreach ($m in (Invoke-ZedSql $connections['Main'] "SELECT UserId, RoleId, Password, PasswordHash FROM (SELECT U.UserId, U.RoleId, U.Password, P.PasswordHash, ROW_NUMBER() OVER (PARTITION BY U.UserId ORDER BY CASE WHEN U.IsActive = 1 THEN 0 ELSE 1 END, U.Id DESC) AS N FROM dbo.Users U LEFT JOIN dbo.V4UserPasswords P ON P.UserId = U.UserId) X WHERE N = 1")) {
            $main["$($m.UserId)".Trim()] = @{ Role = "$($m.RoleId)"; Hash = [string]$m.PasswordHash; Password = [string]$m.Password }
        }
    }
    $list = @(foreach ($r in $rows) {
        $id = [string]$r.UserId; $m = $main[$id.Trim()]
        $same = $m -and $m.Role -eq "$($r.RoleId)"
        $fromMain = $same -and $m.Hash
        # Compared as the applications do (PasswordStore): letter case and trailing spaces do not count.
        $waiting = $same -and -not $m.Hash -and $m.Password -and -not $m.Password.StartsWith('V4!') -and
            $m.Password.TrimEnd().ToUpperInvariant() -cne ([string]$r.Password).TrimEnd().ToUpperInvariant()
        if (-not $fromMain -and $r.PasswordHash -is [DBNull]) { continue }
        [pscustomobject]@{ UserId = $id; Password = [string]$r.Password; OwnHash = [string]$r.PasswordHash; Hash = $(if ($fromMain) { $m.Hash } else { [string]$r.PasswordHash }); FromMain = [bool]$fromMain; Waiting = [bool]$waiting; Kind = '' }
    })
    if ($list.Count) {
        if ($list.Count -gt 2000) { Write-Host "   checking $($list.Count) hashes of $($ZedPasswordDatabases[$Key]), this can take some minutes" }
        $ok = [ZedPasswordCheck]::VerifyAll([string[]]@($list | ForEach-Object { $_.Hash }), [string[]]@($list | ForEach-Object { $_.Password }))
        for ($i = 0; $i -lt $list.Count; $i++) { $list[$i].Kind = if ($list[$i].Waiting) { 'Waiting' } elseif ($ok[$i]) { if ($list[$i].OwnHash) { 'Clear' } else { 'NoHash' } } elseif ($list[$i].FromMain) { 'Differs' } else { 'Stale' } }
        # Two rows of one User ID share one hash: the account is cleared only when all its rows agree.
        foreach ($g in ($list | Group-Object { $_.UserId.Trim().ToUpperInvariant() } | Where-Object { $_.Count -gt 1 })) {
            $other = $g.Group | Where-Object { $_.Kind -ne 'Clear' } | Select-Object -First 1
            if ($other) { foreach ($a in $g.Group) { $a.Kind = $other.Kind } }
        }
    }
    ,$list
}

function Get-Counts([string]$Key, $Accounts) {
    $c = $connections[$Key]
    $all = (Invoke-ZedSql $c "SELECT COUNT(*) AS N, COUNT(P.UserId) AS Hashed, ISNULL(SUM(CASE WHEN P.UserId IS NULL AND $readable THEN 1 ELSE 0 END), 0) AS NoHash FROM dbo.Users U LEFT JOIN dbo.V4UserPasswords P ON P.UserId = U.UserId")[0]
    $copies = [ordered]@{}
    foreach ($t in 'FailedLogins', 'UsersBkp', 'DummyUsersForError') {
        $there = (Invoke-ZedSql $c "SELECT CASE WHEN OBJECT_ID('dbo.$t', 'U') IS NOT NULL AND COL_LENGTH('dbo.$t', 'Password') IS NOT NULL THEN 1 ELSE 0 END AS N")[0].N
        $copies[$t] = if ($there -eq 1) { [int](Invoke-ZedSql $c "SELECT COUNT(*) AS N FROM dbo.$t WHERE Password IS NOT NULL")[0].N } else { $null }
    }
    [pscustomobject]@{
        Accounts = [int]$all.N; WithHash = [int]$all.Hashed
        NoHash = [int]$all.NoHash - @($Accounts | Where-Object { $_.Kind -eq 'Differs' -and -not $_.OwnHash }).Count
        Clear = @($Accounts | Where-Object { $_.Kind -eq 'Clear' }).Count; Stale = @($Accounts | Where-Object { $_.Kind -in 'Stale', 'Waiting' }).Count
        Differs = @($Accounts | Where-Object { $_.Kind -eq 'Differs' }).Count; Copies = $copies
    }
}

function Show-Counts([string]$Key, $n) {
    Write-Host ''
    Write-Host "== $DatabasePrefix$($ZedPasswordDatabases[$Key])" -ForegroundColor Cyan
    Write-Host ("   {0,8}  accounts, {1} of them with a hash" -f $n.Accounts, $n.WithHash)
    Write-Host ("   {0,8}  step 1: readable passwords no longer needed" -f $n.Clear)
    Write-Host ("   {0,8}  step 1: passwords in FailedLogins" -f $(if ($null -eq $n.Copies['FailedLogins']) { '-' } else { $n.Copies['FailedLogins'] }))
    foreach ($t in 'UsersBkp', 'DummyUsersForError') { Write-Host ("   {0,8}  step 2: passwords in the old copy {1}{2}" -f $(if ($null -eq $n.Copies[$t]) { '-' } else { $n.Copies[$t] }), $t, $(if ($null -eq $n.Copies[$t]) { ' (no such table)' })) }
    if ($Key -eq 'Surveillance') { Write-Host ("   {0,8}  step 3: password here differs from the main portal's" -f $n.Differs) }
    Write-Host ("   {0,8}  stay readable until the next sign-in: no hash yet" -f $n.NoHash)
    Write-Host ("   {0,8}  stay readable until the next sign-in: older hash, or another password on the main portal" -f $n.Stale)
}

function Confirm-Step([string]$Text, [string]$Word) {
    Write-Host ''
    Write-Host "-- $Text" -ForegroundColor Cyan
    $answer = Read-Host "   This cannot be undone. Type $Word to do it (anything else skips it)"
    if ($answer -cne $Word) { Write-Host '   Skipped: nothing was changed.' -ForegroundColor Yellow; return $false }
    $true
}

# Takes the listed accounts out of the reach of scope HASHED: removes their own hash, but only while both the hash and the
# readable password are still the ones that were checked (somebody may have signed in since).
function Remove-Hash($Connection, $Accounts) {
    foreach ($a in $Accounts) {
        [void](Invoke-ZedSql $Connection @"
DELETE P FROM dbo.V4UserPasswords P WHERE P.UserId = @id AND P.PasswordHash = @hash COLLATE Latin1_General_BIN2
  AND EXISTS (SELECT 1 FROM dbo.Users U WHERE U.UserId = P.UserId AND $readable);
"@ @{ '@id' = $a.UserId; '@hash' = $a.OwnHash })
    }
}

try {
    Write-Host "Readable passwords on $SqlServer$(if ($Apply) { '' } else { ' (PREVIEW: counts only, nothing is changed)' })"
    foreach ($key in $ZedPasswordDatabases.Keys) { $connections[$key] = Connect-ZedDatabase $SqlServer "$DatabasePrefix$($ZedPasswordDatabases[$key])" $SqlCredential }
    $accounts = @{}; $counts = @{}
    foreach ($key in $ZedPasswordDatabases.Keys) { $accounts[$key] = Get-Accounts $key; $counts[$key] = Get-Counts $key $accounts[$key]; Show-Counts $key $counts[$key] }
    if (-not $Apply) { Write-Host ''; Write-Host 'PREVIEW: nothing was changed. Add -Apply to be asked step by step.' -ForegroundColor Yellow; return }

    $sum = { param($f) ($counts.Values | ForEach-Object $f | Measure-Object -Sum).Sum }
    $step1 = (& $sum { $_.Clear }) + (& $sum { [int]$_.Copies['FailedLogins'] })
    $step2 = & $sum { [int]$_.Copies['UsersBkp'] + [int]$_.Copies['DummyUsersForError'] }
    $differs = $counts['Surveillance'].Differs

    if (-not $step1) { Write-Host ''; Write-Host '-- Step 1: nothing to remove.' }
    elseif (Confirm-Step "Step 1: remove $step1 readable passwords of accounts that have a hash, and from FailedLogins. Sign-in on the portals and in the apps has been checked." 'CLEAR') {
        foreach ($key in $ZedPasswordDatabases.Keys) {
            Remove-Hash $connections[$key] @($accounts[$key] | Where-Object { $_.Kind -in 'Stale', 'Differs', 'Waiting' -and $_.OwnHash })
            [void](Invoke-ZedSql $connections[$key] "EXEC dbo.SP_V4_PURGE_PLAIN_PASSWORDS @Mode = 'APPLY', @Scope = 'HASHED'")
            Write-Host "   OK  $DatabasePrefix$($ZedPasswordDatabases[$key])" -ForegroundColor Green
        }
    }

    if (-not $step2) { Write-Host ''; Write-Host '-- Step 2: nothing to remove.' }
    elseif (Confirm-Step "Step 2: empty $step2 passwords in the old copies UsersBkp and DummyUsersForError (the rows stay)." 'COPIES') {
        foreach ($key in $ZedPasswordDatabases.Keys) {
            foreach ($t in 'UsersBkp', 'DummyUsersForError') {
                if ($null -eq $counts[$key].Copies[$t]) { continue }
                [void](Invoke-ZedSql $connections[$key] "UPDATE dbo.$t SET Password = NULL WHERE Password IS NOT NULL")
                Write-Host "   OK  $DatabasePrefix$($ZedPasswordDatabases[$key]).dbo.$t" -ForegroundColor Green
            }
        }
    }

    if ($differs -and (Confirm-Step "Step 3: $differs surveillance account(s) have another password on the main portal. Afterwards only the main portal's password works for them; tell them first." 'SURVEILLANCE')) {
        foreach ($a in @($accounts['Surveillance'] | Where-Object { $_.Kind -eq 'Differs' })) {
            [void](Invoke-ZedSql $connections['Surveillance'] "UPDATE U SET Password = 'V4!' + CONVERT(varchar(46), CRYPT_GEN_RANDOM(23), 2) FROM dbo.Users U WHERE U.UserId = @id AND U.Password = @pwd AND $readable" @{ '@id' = $a.UserId; '@pwd' = $a.Password })
        }
        Write-Host '   OK  done' -ForegroundColor Green
    }

    Write-Host ''; Write-Host 'Now:'
    foreach ($key in $ZedPasswordDatabases.Keys) { $accounts[$key] = Get-Accounts $key; Show-Counts $key (Get-Counts $key $accounts[$key]) }
}
finally { $accounts = $null; foreach ($c in $connections.Values) { $c.Dispose() } }
