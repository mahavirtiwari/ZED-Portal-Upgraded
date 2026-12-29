# Security audit 2026-12-19: steps outside the code

The code changes ship with the normal deploy. They keep today's behaviour until a setting is switched or a step below is
done. This page lists those steps in the order to do them. Finding ids (H-07, M-15, ...) are the audit's
(`security-audit-2026-12-19.md`). Never put a secret value into this file, a ticket or a chat.

Settings are environment variables of the app pools and of Zed.Jobs (`deploy/settings.example.json` lists each one with
its default; `deploy\Set-ZedProductionSettings.ps1` or IIS Manager sets them; recycle the pool afterwards).

## 1. With the deploy (automatic)

- Migrations run by themselves. Read their lines in the deploy log:
  - **0254** (M-08): `dbo.ApiClientTokens.AllowedApiGroups` (empty = every API group, as today); step 2.0.
  - **0255** (H-07): `SP_GET_USER_DETAILS` no longer copies the typed password into `FailedLogins.Password`; old values
    are cleared.
  - **0256** (M-15, L-18, L-19): `dbo.V4SettingsHistory` keeps every change of an Admin setting (who, when, old and new
    value; values of secret keys are never copied). The app roles lose DELETE on the audit tables and UPDATE on their
    columns except the ones V4 itself updates. `zed_v4_jobs` gets its own rights and only it may run
    `SP_V4_INDEX_MAINTENANCE`. `SP_CONSULTANCY_UPDATE_COLUMN_VALUE` is dropped.
  - **0257** (L-20): the old named users (`suraj_ro`, `swamy`, `GeoReportUser`, `ro_qci`, `Ro_User1`) are dropped
    where no login uses them. A `WARNING ... kept (mapped to login ...)` line needs step 2.6.
- The hosts log `Security setting: ...` warnings at start (H-07, L-22) until 2.7 and 2.8 are done.

## 2. One-time server steps (administrator PowerShell / SSMS on the server)

0. **Partner API groups** (M-08), after migration 0254: give each partner only the groups it uses, in
   ZEDV4_ZEDCS_V2_LIVE: `UPDATE dbo.ApiClientTokens SET AllowedApiGroups = '<groups, comma-separated>' WHERE <that
   partner's row>;`. Group keys: `tokens`, `lookups`, `state-certifications`, `incentives`, `udyami`, `udyami-signin`,
   `finance`, `secure`. Empty = every group (today's behaviour).
1. **Folder permissions** (H-09, M-18, M-19, L-24). First the dry run, then apply:
   ```powershell
   .\deploy\Set-ZedServerAcl.ps1                 # lists every change, changes nothing
   .\deploy\Set-ZedServerAcl.ps1 -Apply          # saves the current permissions first, then applies
   ```
   It closes `E:\ZedV4` (settings.json), `keys`, `backups`, `logs`, `E:\Releases` and the Zed.Jobs folder to
   Administrators and SYSTEM, gives each pool read on its own folder, Modify on its own `logs` and `keys\<app>`, and lets
   only the main pool read the other logs (Admin → Server Logs). The Zed.Jobs service key in the registry becomes
   readable by the service only. Afterwards it opens the three portals; check Admin → Server Logs lists every
   application. Undo: the command it prints (`-Restore <folder> -Apply`). Later installs keep this shape.
2. **Signed packages** (H-08). On the machine that publishes packages, once:
   ```powershell
   .\deploy\New-ZedPackageSigningKey.ps1         # private key in %USERPROFILE%\.zed-signing (that user only)
   ```
   Copy the printed `zed-package-signing.public.xml` to the server as `E:\ZedV4\package-signing.public.xml`. From then on
   `Publish-ZedPackage.ps1` uploads `<zip>.sig` with every package, and the server refuses a package without a valid
   signature (`-AllowUnsignedPackage` only in an emergency). Keep a copy of the private key offline; a lost key means a
   new key and a new public key file on the server.
3. **First accounts** (M-20). In SSMS run `database\production\03_disable_first_accounts.sql` (PREVIEW). Give each real
   person their own account (or their real e-mail, then list that account in `@Keep`), then run it with
   `@Mode = 'APPLY'` and `@ExpectedServerName`. It refuses while main would lose its last Master Admin or Admin.
4. **Duplicate users** (M-17). Run `database\security\03_users_unique_check.sql` (read only). Settle each listed UserId
   with its owner, add the missing `Roles` rows (roles 8 and 10 are used without one on some copies), then run the
   statements it prints.
5. **Backups** (M-19). The `backups` folder is closed by step 1. SQL Server Express cannot encrypt backups
   (`BACKUP ... WITH ENCRYPTION` needs Standard or higher): turn on BitLocker for the drive with `E:\ZedV4\backups`, and
   keep copies taken off the server encrypted (BitLocker To Go or an encrypted archive) with the key stored apart.
6. **Legacy users kept by 0257** (L-20), only if the deploy log showed such a line: with the account's owner, in that
   database: `ALTER ROLE [db_owner] DROP MEMBER [<user>]; DROP USER [<user>];`. Never map one of them to a login.
7. **Storage outside the application folders** (L-22). Set `Portal__StorageRoot`, `Portal__AssessmentStorageRoot`,
   `Mobile__StorageRoot` (and the Consultancy `SharedStorageRoot`/`AppStorageRoot`) to folders outside `E:\ZedV4\<app>`
   when a start-up warning names one. Deploys never remove `App_Data` any more.
8. **Passwords** (H-07; docs/PASSWORDS.md has the details).
   1. The next deployment (version of 2026-12-24 or later) moves `Security__Passwords` from `Dual` to `Migrate` by itself,
      for the three portals and the three mobile hosts together, after checking that each of them may read and write the
      hashes. Its step "Passwords" says so, or says why it stays `Dual`. Nobody's password changes. Checked on 2026-12-24:
      nothing in the three databases, the jobs or the mobile APIs needs the readable value any more.
   2. Sign in once on each portal and in each app. Way back: `.\deploy\Set-ZedPasswordMode.ps1 -Mode Dual -Apply`.
   3. Once sign-in is confirmed: `.\deploy\Clear-ZedReadablePasswords.ps1` (counts only), then with `-Apply`. It asks
      before each step: the readable passwords of accounts that have a hash, then the old copies in `UsersBkp` and
      `DummyUsersForError`. It cannot be undone; database backups taken before it still hold the readable passwords.
   4. Later, a separate decision, when (nearly) every account has a hash: `Security__Passwords = HashOnly`, then
      `EXEC dbo.SP_V4_PURGE_PLAIN_PASSWORDS @Mode = 'APPLY', @Scope = 'ALL';` in each database.
   - Not fixed: passwords are still compared case-insensitively for accounts without a V4 hash (legacy behaviour). The
     fix is a new hash scheme (u2) that keeps case; planned with the next password change.
9. **Secrets in the IIS configuration** (L-23). App pool environment variables are stored in
   `C:\Windows\System32\inetsrv\config\applicationHost.config` and its copies (`C:\inetpub\history`,
   `inetsrv\backup`). Check both are readable by Administrators and SYSTEM only (`icacls` on each folder). One
   `Mobile__AppTokenKey` stays shared on purpose (M-13 needs the same key on every site); per-system keys need a code
   change first. Moving the secrets into `E:\ZedV4\settings.json` read at start (closed by step 1) is the follow-up.
10. **AllowedHosts**: set it (Common) to the public host plus any load balancer or health-probe name,
    `zedv3.qci.org.in;<probe name>`. Leave `*` if unsure: a wrong value answers 400 to every request.

## 3. Switches, in this order (each once its condition is met)

1. Right after the deploy: `Mobile__AppTokens__Apps__MSME = Adaptive` and `Mobile__AppTokens__Apps__RA = Adaptive` in the
   Main and MobileMain sections. `Mobile__AppTokenKey` must be set (already required for Adaptive in Production).
2. `...__Apps__SA = Enforce` on the Main and Surveillance mobile hosts; `SA = Enforce` in MobileConsultancy and
   Consultancy; `SURV = Enforce` in MobileSurveillance. Each one once Admin → Server Logs → Mobile app sign-in tokens
   shows no misses for that app.
3. `MSME` and `RA = Enforce` once Server Logs shows no store-app units for some weeks.
4. `Mobile__RefuseMissingDeviceApps__SA = true` (and `__SURV`) once device events show no "Missing" for that app.
5. `Faces__RequireTurnedPhoto = true` once Admin → Face Check's minimum ZED SA / Consultant versions are builds from
   2026-12-14 or later.
6. Optional: `Mobile__Punch__MaxAgeHours = 72`. (`Mobile__Punch__MaxAheadMinutes` is 10 when not set, since 2026-12-30.)
7. M-13: once `Mobile__AppTokenKey` is the same on every site, `Mobile__AppTokens__DatabaseKey = false` on every site.
   Then delete the `dbo.V4Settings` row `SettingKey = 'Mobile.AppTokenSigningKey'` in ZEDV4_ZEDCS_V2_LIVE,
   ZEDV4_ZED_CONSULTANT and ZEDV4_ZED_SURVEILLANCE. Apps that signed in before the key was set sign in once more.
8. `CcAvenue__VerifyOrderStatus = Enforce` (Portals) once Server Logs show
   "CCAvenue status check (Monitor): order ... confirmed" and no "could not be confirmed" errors.
   `CcAvenue__StatusApiUrl` only if CCAvenue gives another address; `RateLimits__PaymentCallback` (30 a minute per
   address) only if real callbacks get 429.
9. `ExternalApi__AllowQueryToken = false` (Main) once every partner sends its token in a header.
10. `Recaptcha__AllowedHostnames = zedv3.qci.org.in` (Portals); `Recaptcha__ExpectedAction` only with a v3 key.
11. `Security__ContentSecurityPolicy = Enforce` after about 2 weeks with no `Zed.Security.Csp` warnings in Server Logs.
12. `Security__HstsMaxAgeDays = 365` and `Security__HstsIncludeSubDomains = true` once every subdomain serves https.
13. `Email__RequireTls = true` (Portals) after a test mail through each of the Admin's mail servers succeeds over TLS.
14. Passwords: Migrate comes with the deployment; then the clean-up script, later HashOnly (2.8).

Left at their defaults unless needed: `Logging__File__ErrorReserveBytes` (25 MB), `Images__MaxPixels` (40 million),
`MsmeAppRegistration__FindAccountsNeutral` (false; true hides the app's unit list on forgot password: the user's
decision).

## 4. GitHub and signing keys

1. **Actions** (M-24): Settings → Actions → General → Workflow permissions: *Read repository contents*; untick *Allow
   GitHub Actions to create and approve pull requests*. The APK workflow asks for write only in its publish job.
2. **Dependabot** (L-17): `.github/dependabot.yml` opens weekly update PRs; also turn on Settings → Code security →
   *Dependabot alerts* and *security updates*. Review each PR; the workflow's actions stay pinned to commit SHAs.
3. **App signing** (M-23, L-15). Release APKs no longer fall back to the debug key (a test build passes
   `-PzedAllowDebugSigning=true`, as `mobile\tools\Build-ZedApk.ps1` does without `-Production`). To leave the shared
   key: create one upload key per app (`keytool -genkeypair`, kept offline), rotate each app to it with APK Signature
   Scheme v3 (`apksigner rotate --out <app>.lineage --old-signer ... --new-signer ...`, build with the lineage), put the
   new fingerprints in `mobile/tools/signing.json` and the per-app keystores in the repository secrets. Retire the old
   debug-keystore lineage once every phone has the rotated update.
4. **Legacy keys** (M-22): rotate with each provider every key listed in docs/SECURITY-FINDINGS.md #3, #29/#48 and C12
   (Udyam access key, the app reCAPTCHA secret, CCAvenue working key and access code, SMTP passwords), set the new values
   on the server, and record the rotation date next to each finding. Never reuse a key taken from the legacy code.
5. **Test tokens** (L-26): on the server, check whether any token in
   `backend/tests/Zed.Main.Api.Tests/ExternalApiTests.cs` (lines 21-28) exists in `dbo.ApiClientTokens`; rotate any
   match (Admin → API clients). Replace them with obviously fake values in the code.
6. **Builds on the server** (I-14): publish the package (`deploy\Publish-ZedPackage.ps1`, signed) before every deploy,
   so the server never runs `npm ci` or `dotnet publish` as Administrator.

## 5. Not fixed (needs a design)

- **M-14** (each pool's login in its own database only): the ZED procedures write the other two databases under the
  caller's login (about 25 procedures in ZEDCS_V2_LIVE, 15 in ZED_SURVEILLANCE: user creation, blocking, payments,
  final submits), and main's Admin edits the other systems' settings. Read-only users in the other databases would break
  these flows. Next step: cross-database ownership chaining (or certificate-signed procedures) for those procedures, then
  `db_datareader` plus EXECUTE on named procedures in the other databases, tested flow by flow on a copy.
- **L-16** jsoup 1.12.2 comes with the CCAvenue payment library of the ZED MSME app; it is replaced when CCAvenue ships a
  newer library.
