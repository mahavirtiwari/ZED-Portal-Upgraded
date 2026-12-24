# Passwords: from plain text to hashes

The three legacy databases keep passwords in plain text (`Users.Password varchar(50)`), the login procedures compare
them in SQL, and failed attempts are stored with the typed password in `FailedLogins` (SECURITY-FINDINGS #2). The old
sites depend on that column, so it cannot change while they are live. V4 therefore moves in three steps, set by
**`Security:Passwords`** on every V4 host (Main, Consultancy and Surveillance APIs, and every mobile API deployment).

**On the production server** the first deployment with the version of 2026-12-24 moves the setting from `Dual` to `Migrate`
by itself, for the three portals and the three mobile hosts together: see "The move to Migrate" and "After the
deployment" below. Nobody's password changes.

| Mode | When | Login | Passwords V4 sets (change, reset, new accounts) |
|---|---|---|---|
| `Dual` (default when nothing is set) | While any old site or old mobile service uses the same databases | As before: the typed password against the plain column (procedure master values refused, #27). V4 also writes a salted hash of every password it confirms. | Plain column = the password (the old sites read it), plus the hash |
| `Migrate` | From then on (production: from the first deployment after 2026-12-24) | While the account's plain value is still there: once more against it, also when a hash exists (in Dual the plain value was always the newest). It is then replaced by a random value, and from then on only the hash counts. | Plain column = a random value, plus the hash |
| `HashOnly` | When (nearly) every account has a hash | The hash only. An account without a hash cannot sign in until its password is reset. | As Migrate |

How it works (`Zed.Core.Security.PasswordStore`, migration `database/migrations/0005_password_hashes.sql`):

- **Storage.** `dbo.V4UserPasswords (UserId, PasswordHash, HashedAt)` in each database, a side table: the legacy tables and
  procedures are not touched (several `SELECT *` / copy `Users`). The hash is ASP.NET Core's `PasswordHasher` v3
  (PBKDF2-HMAC-SHA512, 128-bit salt, 100,000 iterations), prefixed `u1$`.
- **Same comparison as before.** The procedures compare in a case-insensitive collation and ignore trailing spaces, so
  passwords have always been case-insensitive. Scheme `u1` hashes the normalised password (trimmed at the end,
  upper-case) so nobody is locked out. A later scheme can hash the exact password at the next password change.
- **The procedures still run.** The login procedures also check that the account is active and locked out, its role, and the
  allotment. After the hash matches, V4 calls them with the value stored in `Users.Password`. That is the old password
  the first time, then a random `V4!…` value (49 characters) that only the database holds. A refused password goes to the
  procedure as `V4!REFUSED`, so the failed-login count and lock-out still apply and the typed password is no longer
  written to `FailedLogins`.
- **Random values never work as passwords.** `LegacyPasswords.Matches` refuses them, even typed exactly. This matters
  because the QR code of the pledge certificate holds the initial password (see below).
- **Dual is best-effort.** If 0005 is missing or a hash write fails, the login goes ahead exactly as before and a warning
  is logged ("Password hash not recorded"). In Migrate and HashOnly, errors are not ignored.
- **Plain value authoritative in Dual.** While the old sites live, they still change passwords (their change and forgot
  password pages, admin resets). When the hash and the plain value disagree, the plain value wins and the hash is
  rewritten.
- **Going back.** Setting Migrate or HashOnly back to Dual is safe: accounts whose plain value was already replaced keep
  signing in, and changing their password, with their hash. The command is under "Going back" below.

## Surveillance accounts copied from main (#111)

Main's `SP_INSERT_USER` copies a new agency's or assessor's password into `ZED_SURVEILLANCE.dbo.Users`, and nothing
keeps the copy in step afterwards. On the Surveillance hosts (web and mobile):

- **Dual.** The copy stays that account's surveillance password, as today, and gets its own hash in ZED_SURVEILLANCE.
- **Migrate: a surveillance password that differs from main's** keeps working, and nothing is written for that account,
  until main has a hash and main's password is used once on surveillance. From then on only main's password works there.
  `deploy\Clear-ZedReadablePasswords.ps1` counts these accounts, and its step 3 ends the older password for all of them.
- **Migrate and HashOnly.** When main holds a hash for the same UserId and role, **main's hash is the password** (the
  accounts are mastered in main). The host reads it with `SP_V4_GET_PASSWORD` over `ConnectionStrings:Main`, opened
  read-only. The surveillance copy is replaced by a random value at the first login. The Surveillance portal's Change
  password refuses such accounts ("managed on the main ZED portal"), so the password is changed on main and then works
  on both systems. New accounts created on main after the switch get a random value in both databases and their hash in
  main.
- **Accounts only surveillance has**, or accounts main has no hash for yet, use the surveillance hash, as on the other
  systems.

Blocking still has to be done on both sides (see LIVE-HARDENING).

## Setting up

1. Run `0005_password_hashes.sql` on **all three** databases. It is additive: one new table and three new procedures, and
   it can be run again.
2. Grant the V4 database logins `EXECUTE` on `SP_V4_GET_PASSWORD` and `SP_V4_SET_PASSWORD_HASH`. The Surveillance
   hosts' main login needs only `EXECUTE` on main's `SP_V4_GET_PASSWORD`.
3. Leave `Security:Passwords` unset (Dual). Hashes fill up as people sign in to V4.

## The move to Migrate

`deploy\Update-ZedFromGit.ps1` (run by `Deploy-Zed.ps1`) does it once, in its step "Passwords":

1. It checks that all six applications are part of the run, that the hash table and procedures (0005) are in the three
   databases, and that the login of every application may run them. In Dual a missing right is only a warning in the log;
   in Migrate it would stop sign-ins.
2. If something is missing, the setting stays `Dual`, the reasons are shown in yellow and the deployment goes on. The next
   deployment tries again.
3. Otherwise it writes `Security__Passwords = Migrate` into the **Common** section of the settings file (a copy of the
   previous file, for administrators only, stays next to it) and removes the setting from the other sections. All six
   applications are then installed and restarted in this same run.
4. If the deployment fails and is rolled back, the previous settings file is put back too.

The dry run shows "WILL CHANGE" or the reasons. After the setting has been moved once (`_Passwords_set` in Common), a
`Dual` in the file is taken as somebody's choice, and deployments leave it alone.

## After the deployment

1. Sign in once on each portal and in each app. The deployment's step "Passwords" must say `Dual -> Migrate`, and the
   warning about readable passwords is no longer in Admin → Server Logs when the applications start.
2. Once sign-in is confirmed (a day or more of normal use is a good measure), look at the counts, on the server:

   ```powershell
   .\deploy\Clear-ZedReadablePasswords.ps1
   ```

   This is a PREVIEW: counts per database, no User IDs and no passwords. Nothing is changed.
3. Remove the readable passwords that are no longer needed, in an administrator PowerShell:

   ```powershell
   .\deploy\Clear-ZedReadablePasswords.ps1 -Apply
   ```

   It asks before each step, and only the word shown carries it out:
   - `CLEAR`: `Users.Password` of every account that has a hash (`SP_V4_PURGE_PLAIN_PASSWORDS`, scope `HASHED`), and
     `FailedLogins`. Each hash is first compared with the password it stands for. Where they differ, the account stays
     as it is until its next sign-in, so nobody is locked out.
   - `COPIES`: the passwords in the old copies `UsersBkp` and `DummyUsersForError`. The rows stay.
   - `SURVEILLANCE`, only when there are any: surveillance accounts with another password than on main. Tell them first;
     afterwards only main's password works for them.

   A step cannot be undone. Accounts without a hash are never touched: they move at their next sign-in, so the script can
   be run again some weeks later.
4. Database backups taken before this still hold the readable passwords. Delete them when they are no longer needed.

The script refuses to run while an application is still on `Dual`. It never uses scope `ALL` and never sets `HashOnly`.

## Going back

In an administrator PowerShell on the server; without `-Apply` it only shows what it would do:

```powershell
.\deploy\Set-ZedPasswordMode.ps1 -Mode Dual -Apply
```

It changes the settings file and all six app pools together (the sites are away for some seconds). Everybody keeps their
password, also after the clean-up. Readable passwords that were replaced do not come back; a password set in Dual is kept
in readable form again. `-Mode Migrate -Apply` goes on again.

## Later: HashOnly

A separate decision, when the PREVIEW shows that the accounts still without a hash are ones you accept will need a reset:

1. Set `Security:Passwords=HashOnly` on every host.
2. Run `EXEC dbo.SP_V4_PURGE_PLAIN_PASSWORDS @Mode = 'APPLY', @Scope = 'ALL';` in each database. No plain-text password
   remains after this.

**Never** run a purge, or leave Dual, on databases that an old site still signs in to. It signs in against the plain
value. (The production databases `ZEDV4_…` are V4's own; the old system has its own databases.)

**Resetting an account without a hash:**
- **MSMEs:** *Forgot password* on the MSME login (web) or in the app. The link sets a new password and its hash.
- **Staff, agencies, assessors and consultants:** *Forgot password?* on the staff login of their portal, or a reset link
  sent by their administrator (see "Staff password reset" below). Both set a new password and its hash. MasterAdmin
  accounts get their link from another MasterAdmin.

## Staff password reset

New in V4 (the old sites had no reset for staff). Migration `0008_staff_password_reset.sql`, on **all three** databases:
each portal resets the accounts of its own Users table (Consultancy keeps its own accounts in ZED_CONSULTANT).

- **Forgot password?** on the staff login (`/login`, `/Consultancy/login`, `/surveillance/login`) asks for the User ID and
  the captcha. The answer is always the same and comes before the account is looked up: the lookup, the link and the mail
  run in the background. Nothing is sent for an unknown, blocked or MSME account, one without a valid e-mail address, or
  one of an excluded role; every outcome is written to the log category `Zed.Audit.PasswordReset` (never the token).
- **The link** (`{PublicBaseUrl}/reset-password#token=…`) carries a 256-bit random token in the URL fragment, so it does
  not reach the server's logs or other sites. Only its SHA-256 is stored (`dbo.V4PasswordResets`). It works once, for
  `StaffPasswordReset:ValidMinutes` (30), and stops working when a newer link is sent or another one is used. Using it
  clears the account's failed logins (the lock-out of the legacy login procedures) and sets the password through the
  Security:Passwords mode (Dual: plain value and hash; Migrate/HashOnly: hash and a random plain value). A "password
  changed" mail follows.
- **Limits:** 5 requests per 15 minutes per address, and `StaffPasswordReset:MaxRequestsPerHour` (3) self-service links
  per account and hour (more requests get the same answer and send nothing).
- **Excluded roles:** `StaffPasswordReset:ExcludedRoles` (default empty since 2026-11-22: every staff login, the MasterAdmin
  included, can use *Forgot password?*; it was `7` before) lists the RoleIds that cannot reset with their e-mail account alone.
  Another MasterAdmin then sends them a link (menu *Password Reset Link*), or the Admin a new password (User Management).
- **Links sent by an administrator:** *Reset Link* in the user screens (MasterAdmin: agencies, assessors/consultants;
  an agency: its own assessors; Surveillance: the agency and assessor lists) and the MasterAdmin page *Password Reset
  Link* (any staff account of the portal, `POST api/staff/password-reset/{userId}`). The link goes to the user's
  registered address; the administrator never sees or sets the password. Not for one's own account (use Change
  Password), nor for a blocked one.
- **Surveillance accounts whose password main holds** (from Migrate on, #111): *Forgot password?* on the surveillance
  portal mails them a pointer to the main portal's reset instead (at most every 15 minutes), administrators are told to
  send the link from main, and an older surveillance link no longer works. `StaffPasswordReset:MainPortalUrl` overrides
  the main address (default: the surveillance PublicBaseUrl without `Portal:PathBase`). In Dual their surveillance copy
  is their password on this portal and is reset here, as Change Password does.
- **Sessions:** a reset (and Change Password) ends every session of the account, in every browser, within a minute
  (`Users.SessionStamp`, migration 0040; see "Sessions" below).
- **New accounts:** the welcome mail of a new staff account (agency, assessor, consultant, MSME DFO, Ministry, dashboard
  login, operation admin and sub-user) carries a link of this kind instead of the password: it works once, for 24 hours,
  and is recorded as sent by the creator. The excluded roles do not apply to it. **Master Admin and Super Admin**
  accounts still get the generated password in their mail (the user's decision). With `StaffPasswordReset:Enabled=false`
  every welcome mail carries the password, as before. If the link cannot be recorded, the mail asks the user to use
  *Forgot password?* (a sub-user: to ask its owner for Reset Password). The office copy of the agency and assessor mails
  (Email Settings, "Copy of registration…") is a separate mail with neither the password nor the link. A sub-user's
  link sets its `dbo.V4SubUsers` hash (sub-users have no Users row).
- `StaffPasswordReset:Enabled=false` turns both ways off on a portal.

Setting up: run 0008 on the three databases and grant the V4 logins `EXECUTE` on `SP_V4_STAFF_RESET_ACCOUNT`,
`SP_V4_STAFF_RESET_CREATE`, `SP_V4_STAFF_RESET_FIND` and `SP_V4_STAFF_RESET_USE`. Each portal needs a working SMTP
profile (`Email:Profiles:Default`) and its own `Portal:PublicBaseUrl`.

**Links used in the same second** (migration 0274, 2026-12-24, all three databases): `SP_V4_STAFF_RESET_USE`,
`SP_V4_MSME_RESET_USE` and the sub-users' copy (`StaffPasswordResets.UseSubUserSql`) lock only the links of their own
account, through the two indexes of `dbo.V4PasswordResets` (`FORCESEEK`). Before, closing the account's other links read
the whole table while each request held its own link, and some requests ended as deadlock victims (HTTP 500). Keep both
indexes: the statements name them. Test: `PasswordResetDeadlockDbTests` (needs `ZED_TEST_SQL`).

## MSME password reset

Migration `0009_msme_password_reset.sql` (ZEDCS_V2_LIVE, after 0008) moves the MSME reset onto the same table and rules
as the staff reset (SECURITY-FINDINGS #128). The old procedures `SP_MSME_PWD_UPDATE_TOKEN` / `SP_MSME_PWD_VALIDATE_CODE`
kept every code in clear (`Users.PwdCode`, `ForgotPwdLinks`), never expired them and returned `Users.*`; V4 no longer
calls them.

- **Where links are sent:** "Forgot password" on the MSME login, the staff "Resend Details" (Registered MSMEs,
  Dashboard Admin with "Can make changes") and the MSME app's `Msme/ResetPassword`. The mail goes to the unit's pledge e-mail (`Users.Email` when
  there is none), with `{PublicBaseUrl}/msme/reset-password#token=…`.
- **The link:** 256-bit token in the URL fragment, only its SHA-256 stored in `dbo.V4PasswordResets`, works once for
  `MsmePasswordReset:ValidMinutes` (60), replaced by a newer link. An MSME link cannot be used on the staff reset and
  the reverse. Using it clears the unit's failed logins and its legacy `PwdCode` (so an older link of the old site
  stops working too) and sets the password through the Security:Passwords mode; a "password changed" mail follows.
- **No probing:** the portal answers before the lookup (the lookup, link and mail run in the background), and the app
  now gives the same "A Reset link has been sent…" answer for every ZED ID (it used to say "no User exists").
  Nothing is sent for an unknown or inactive ZED ID or one without an e-mail address; outcomes go to
  `Zed.Audit.PasswordReset`.
- **Limits:** 5 requests per 15 minutes per address (portal) or per ZED ID (app), and
  `MsmePasswordReset:MaxRequestsPerHour` (3) self-service links per ZED ID and hour. Links sent by staff are not counted.
- **Old links:** codes mailed by the old site (`/Msme/ChangePassword?code=…`, `/msme/reset-password?code=…`) are not
  accepted; the page says so and points to "Forgot Password".

Setting up: run 0009 on ZEDCS_V2_LIVE and grant the portal's and the MSME app's logins `EXECUTE` on
`SP_V4_STAFF_RESET_CREATE`, `SP_V4_MSME_RESET_ACCOUNT`, `SP_V4_MSME_RESET_FIND` and `SP_V4_MSME_RESET_USE`.
After decommission: `EXEC dbo.SP_V4_PURGE_LEGACY_RESET_CODES` (counts), then `@Mode = 'APPLY'` clears `Users.PwdCode`
and empties `ForgotPwdLinks` (the old site needs them while it is live).

## Sessions (M12)

Web sessions are a sign-in cookie (120 minutes, sliding). Migration `0040_users_session_stamp.sql` (all three databases)
adds `Users.SessionStamp` (`uniqueidentifier NULL`); sign-in copies it into the cookie and every request compares it
(`Zed.Core.Security.SessionStamps`, the database value kept a minute per user: `Security:SessionStampCacheSeconds`, 60).
A different value ends the session: the cookie is removed and the API answers 401. V4 sets a new value on:

- Change Password and a password reset (staff link, MSME link), for the account;
- block / unblock (Admin's User Management, agencies, assessors, consultants, surveillance agencies and assessors), and
  an account locked by wrong passwords ("ACCOUNT LOCKED" from the login procedure, staff and MSME);
- an edit of a staff login (User Management, assessor) and of an agency (its verification types are its sub-roles; its
  assessors' sessions end too, as the procedure copies them);
- an MSME deactivated by the Dashboard Admin.

On main the copy of the account in ZED_SURVEILLANCE gets a new value too (main's procedures maintain agencies and
assessors there). The Admin's sessions on the Consultancy and Surveillance portals (the hand-over from main) compare
main's value, through the read-only main connection. Sub-users have no Users row: a new password, other screens or a
lock (5 wrong passwords) ends theirs (`SubUserStore.SessionStamp`), as does any change of their owner's stamp.
Logging out does not change the stamp (the user's other devices stay signed in); main's logout also expires the
Consultancy and Surveillance cookies in the same browser (H11). Changes made on the old sites, or by the old SQL jobs,
do not set a new value. NULL until the first change, so deploying 0040 ends no session.

## Also found

- **The pledge certificate QR code contains the initial password.** `SP_MSME_INSERT_UDYAM_DETAILS` builds `QrCodeNo` as
  plant id + `'1'` + `UPPER(@Password)`, and passwords are case-insensitive. Anyone holding a pledge certificate (or its
  QR code) of a unit that never changed its password can sign in as that unit. From Migrate on, V4 passes a random value
  there instead, so new QR codes carry nothing usable.

  Existing certificates keep the initial password, and it stays valid until the unit changes it. Its hash is the same
  password, so the purge does not help. While the plain values still exist (Dual), this query counts the affected
  units in ZEDCS_V2_LIVE:

  ```sql
  SELECT COUNT(*) FROM dbo.Msme M JOIN dbo.Users U ON U.UserId = M.ZedId AND U.RoleId = 5
  WHERE U.Password IS NOT NULL AND RIGHT(M.QrCodeNo, LEN(U.Password) + 1) = '1' + UPPER(U.Password);
  ```

  Those units should be asked to reset their password (the Forgot password mail).
