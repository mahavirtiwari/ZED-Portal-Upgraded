# The APKs from GitHub (2026-12-02)

The three apps are built on GitHub's own machines, not on the server or a PC:

| App | Folder | Package |
|---|---|---|
| ZED MSME (the applicant app) | `mobile/apps/zedmsme` | `com.qci.zed.msmeapp` |
| ZED SA (site assessment) | `mobile/apps/assessor` | `com.qci.zed.siteassessment` |
| ZED Consultant (handholding) | `mobile/apps/consultant` | `com.qci.zed.consultancy` |

ZED Surveillance (`apps/msme`) is retired and not built.

The workflow is `.github/workflows/apks.yml`, named **ZED APKs** in the repository's **Actions** tab. It runs:

- by itself after every push to `main` that changes an app: an app's own folder rebuilds that app; `mobile/packages/shared`
  or the workspace files rebuild all three. A change to docs, the Windows build scripts or the server code builds nothing;
- by hand: **Actions → ZED APKs → Run workflow**, choosing all apps or one, and optionally a version code and name.

Each app is built exactly as `mobile/tools/Build-ZedApk.ps1` builds it on the server (`assembleRelease
-PzedEnvironment=staging`, which means https://zedv3.qci.org.in), and its server setting is read back with `aapt2`. The APKs are
published as the release **`apk-<first 12 characters of the commit>`** on the repository's **Releases** page (you are signed
in, so you can open and download them in the browser). Each APK has a `.sha256` file beside it. The release notes list each
app's version, its signing fingerprint and the changes since the previous APK release. The newest 10 APK releases are kept.

A build takes roughly 20-40 minutes per app on GitHub's machine; the three run side by side. A private repository has a
monthly allowance of GitHub Actions minutes (Settings → Billing): every app built uses its minutes.

## Why the signing key matters

A phone installs an update only when it is signed with **the same key** as the app already on it. The APKs on the phones
today were built on the server by `Build-ZedApk.ps1`, so they carry the server's key. An APK signed with any other key does
not install over them: the user would have to uninstall the app first and could lose work not yet sent from the phone.

So the workflow signs with the server's key, which you give to GitHub once as encrypted repository secrets. It never signs
with a key of its own: without the secrets it stops with a message. And it checks the key against the fingerprint written in
`mobile/tools/signing.json`; while that says `unset`, the APKs are built (and kept on the run page for 7 days) but no release
is published.

## One-time steps (on the server, then in the browser)

Run these in PowerShell on the server. Nothing here changes the server.

**1. See which key signed the APKs the phones have.** Take one of the APKs the server built (they are in `E:\Releases\apk`):

```powershell
Get-ChildItem E:\Releases\apk\*.apk | Sort-Object LastWriteTime -Descending | Select-Object -First 3 Name
```
```powershell
& 'E:\ZedApkTools\jdk-17\bin\keytool.exe' -printcert -jarfile 'E:\Releases\apk\<one of those names>.apk'
```

Note two lines of what it prints: **Owner** and **SHA256**.

- Owner `CN=Android Debug, O=Android, C=US`: the APKs were signed with the server's **debug key** (the usual case: built
  without `-Production`). Go to step 2a.
- Any other owner: they were built with `-Production` and the **upload keystore** given in `ZED_UPLOAD_STORE_FILE`. Go to 2b.

**2a. The debug key.** It is the file `.android\debug.keystore` in the home folder of the Windows account that ran the build.
Find it:

```powershell
Get-ChildItem C:\Users\*\.android\debug.keystore
```

Its alias is `androiddebugkey` and both passwords are `android` (the same on every machine; the file itself is what is
unique). Check that it is the key from step 1 (the SHA256 line must be the same):

```powershell
& 'E:\ZedApkTools\jdk-17\bin\keytool.exe' -list -v -keystore 'C:\Users\<account>\.android\debug.keystore' -alias androiddebugkey -storepass android
```

If two accounts have one, use the one whose SHA256 matches step 1.

**2b. The upload keystore.** Use the `.jks` / `.keystore` file that was in `ZED_UPLOAD_STORE_FILE`, with its alias and its two
passwords. Check it the same way (`keytool -list -v -keystore <file> -alias <alias>`; it asks for the password); the SHA256
must match step 1.

**3. Turn the keystore file into text** (GitHub secrets are text). Replace the path with the file from step 2:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes('C:\Users\<account>\.android\debug.keystore')) | Set-Content -Encoding ascii "$env:USERPROFILE\Desktop\zed-keystore-base64.txt"
```

Open that file in Notepad, select everything (Ctrl+A) and copy it (Ctrl+C) for step 4. Delete the file afterwards.

**4. Add four secrets in GitHub.** In the browser, open the repository → **Settings** → **Secrets and variables** →
**Actions** → **New repository secret**, once for each:

| Name | Value |
|---|---|
| `ZED_KEYSTORE_B64` | the text copied in step 3 |
| `ZED_KEYSTORE_PASSWORD` | the keystore password (`android` for the debug key) |
| `ZED_KEY_ALIAS` | the alias (`androiddebugkey` for the debug key) |
| `ZED_KEY_PASSWORD` | the key password (`android` for the debug key) |

GitHub stores them encrypted; nobody can read them back, and the workflow's logs hide them. The keystore exists on GitHub's
machine only during the build and is deleted after it.

**5. Send the SHA256 line from step 1** (it is not a secret) to whoever maintains the repository, or write it yourself into
`mobile/tools/signing.json` for all three apps, for example:

```json
"zedmsme": "AB:CD:...:EF",
"assessor": "AB:CD:...:EF",
"consultant": "AB:CD:...:EF"
```

Once that is pushed, the next run publishes the release. Never put the keystore file itself in the repository.

## After that

- **Nothing to do by hand.** A push that changes an app builds it and publishes the release.
- To build without a change (or with a new version number): **Actions → ZED APKs → Run workflow**.
- To install: open **Releases**, download the APK on the phone (or copy it), and install it over the existing app.
- If a run stops with "Repository secret(s) missing", step 4 is not done. With "is not the one in mobile/tools/signing.json",
  the secrets hold a different key from the one on the phones: do not change `signing.json` to make it pass; check steps 1-2.

The Play Store builds (`-Production -Bundle`, the upload key, Google's own app signing) are not part of this workflow.
`mobile/docs/BUILD-TEST-APK.md` still describes building by hand on a Windows machine.
