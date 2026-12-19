# Mobile API (phase 6)

The ZED MSME app, the site assessor app (`/SA/...`) and the remote-assessment app (`/RA/...`; despite the
name its user is the MSME, signing in with the ZED ID) call the old
`SwachhSurvekshanServices` site. The apps are installed on users' phones and cannot be changed
quickly, so V4 serves them in two layers:

1. **v1, compatible** (`backend/src/Zed.Main.MobileApi`): the same addresses, field names, request
   formats and response formats as the old site. No app update needed.
2. **v2, token-based** (design below): for the next app release. Identity comes from a sign-in
   token, never from the request body.

The mobile payment actions that the apps open on the web portal (`Pay/GetToken`,
`Pay/GetTokenRSA`, `Pay/successtransmobile`, ...) stay on the portal (`Zed.Main.Api`) at their old
addresses, built on the same compatibility layer.

## v1: what "compatible" means

Everything below lives in `backend/src/Zed.Core/Mobile` and is covered by
`tests/Zed.Main.MobileApi.Tests/LegacyCompatibilityTests.cs`.

| Old behaviour (ASP.NET MVC 5) | V4 |
|---|---|
| Route `{controller}/{action}/{id}`, any letter case | `LegacyMobileController` carries `[Route("[controller]/[action]/{id?}")]`. A portal controller sets its own `[Route]`. |
| Default model binder: query string, route, JSON body and form fields merged, case-insensitive; `deviceInfo.deviceId` and `photos[0].photoId` form keys; numbers sent as strings and the reverse; a complex parameter is never null | `LegacyModelBinder` + `LegacyJson.Read`. A complex parameter reads the whole request; a simple one (`string userName`) reads the field with its name. |
| `HttpPostedFileBase` parameters and properties | `IFormFile` / `List<IFormFile>` parameters and properties, matched by form field name (including `photos[0].file_data`). |
| `Json(x)` (JavaScriptSerializer): declared property names, nulls included, dates as `"\/Date(ms)\/"`, `application/json` | `LegacyJson(x)` |
| `Content(JsonConvert.SerializeObject(dataSet))`: tables by name, ISO dates, `text/html` | `LegacyContent(LegacyResults.DataSetJson(sets, names))`. Password, OTP and token columns are left out. |
| `row["X"].ToString()` for dates and numbers: server regional format | Set `Mobile:Culture` to the old server's culture. **Check one live response before cut-over.** |
| Unhandled exception: HTML error page, often `ex.Message` in the body | 500 with `{"status":"0","errorMessage":"An error has occurred, please try again later."}`. Details go to the log only. |
| `checkMsmeVersion` / `msmeVersionNo` | `Mobile:CheckMsmeVersion` / `Mobile:MsmeVersion` |

### Rules for porting an action

- Copy the request and response classes field for field into `Models/` (names, casing, order).
  Fields the old code never set still appear, as null.
- Same procedure, same parameters, same result-set mapping. Read rows with `Text()`, `Int()` and
  `Bool()` (`MobileRows`), which never throw where the old `Convert.ToInt32(...)` did.
- Keep the old `status` / `errorMessage` texts. Where the old code returned `ex.Message`, return a
  fixed message and log the exception.
- **Files**: build every path with `MobileStorage` (`Folder(...)`, `FileName(...)`,
  `UploadedName(...)`, `SaveBase64Async`, `SaveAsync`). Each request value must be a plain name;
  extensions come from an allow-list. `MobileStorage.Root` is `Mobile:StorageRoot`, which in
  production points at the old site's folder so the portal keeps finding the files
  (`mobileapi/Photos/...`, `mobileapi/SaPhotos/...`).
- **Never** write request bodies to disk. The old code saved every request, passwords included, to
  `App_Data/Json`. Log only the action, the user and the outcome.
- Mark every action that acts for a user with `[DeviceBound(MobileApps.X, "fieldName", ...)]`. It checks the app
  sign-in token and the device against the field of the **bound model** (the object the action acts on), never a field
  of the raw request (finding H1).
- Logins call `IDeviceBindings.RememberAsync` on success, answer `appToken` (`AppTokens.IssueAsync`), use
  `LoginThrottle`, and check `LegacyPasswords.MatchesStored` (the procedures contain hard-coded master passwords).
- **Stage checks** (MSME app): before a write, `SP_APP_MSME_STATUS` (the procedure behind the app's own
  buttons) must show the matching stage: basic information only before final submit; evidences and photos
  before final submit or while the current NC is open; NC replies only while the current NC is open;
  facilitator details only for a paid level; financial assistance only with a completed certification.
  Otherwise the old `{"status":"0","errorMessage":"Invalid Details."}` is returned and the refusal logged.
- **Assessor allotment** (site assessor app): the assessor in the request must be the unit's lead or
  co-assessor for that certification (`MsmeCertifications.SiteAssessorId/CoAssessorId`); section allotment
  and the closing meeting are lead-only, final submit co-assessor-only.
- Where an ownership check is possible without breaking the app (for example, the assessor named
  in the request must be allotted to the unit named in the request), add it and return the old
  failure shape.

## Device binding (protection without an app update)

The old services had no sign-in after login: every call names the user in the body (`zedId`,
`userName`, `saId`), so anyone who knows a ZED ID could act for that MSME. V4 cannot add a token
without an app update, but the apps send `deviceInfo.deviceId` with most calls.

- On every successful login the device is recorded (`dbo.MobileDeviceBindings`,
  `database/migrations/0001_mobile_devices.sql`).
- An action marked `[DeviceBound]` checks that the calling device has logged in as the user named
  in the request.
- `Mobile:DeviceBinding` (2026-11-18: Monitor now leaves each app at its own mode, the staff apps SA and SURV at **Enforce** with one phone per user; see "One phone per staff user" below):
  - `Monitor` (default): nothing is refused; calls from unknown devices and calls without a
    device id are recorded in `dbo.MobileDeviceEvents` (at most one row per user, device, action
    and outcome every 10 minutes).
  - `Enforce`: calls from an unknown device are refused with
    `{"status":"0","errorMessage":"This device is not registered for your account. Please login again."}`.
    Users with no recorded device yet (not logged in since go-live) are not blocked.
  - `Mobile:RefuseMissingDevice: true` also refuses calls that send no device id.
- **Roll-out**: run Monitor for two to four weeks. Then look at the events:
  ```sql
  SELECT Path, Outcome, COUNT(*) n, COUNT(DISTINCT UserKey) users
  FROM dbo.MobileDeviceEvents WHERE At > DATEADD(day, -14, SYSDATETIME())
  GROUP BY Path, Outcome ORDER BY n DESC;
  ```
  Actions that show `Missing` for most users are ones where the app never sends `deviceInfo`;
  device binding cannot protect those, and they wait for v2. Switch to `Enforce` once `Unknown`
  is rare among genuine users (phone changes and reinstalls log in again, which registers the
  new device).
- Limits: a device id is not a secret. Binding stops callers who only know a ZED ID; it does not
  stop someone who has the victim's device id. The app sign-in token (below) closes that gap for the rebuilt apps.
- The user is read from the action's bound model (finding H1). A complex parameter binds the nested `request` object
  when the body has one, so `{"zedId":"A","request":{"zedId":"B"}}` acts on B and is checked as B. A blank first field
  is skipped as the actions skip it (`First(saId, userName)`). The raw request is read only when no parameter has any
  of the fields.

## App sign-in token (finding C1)

Every call after login used to name its user in the body. Now every successful app login also answers a signed token,
and the rebuilt apps send it back on every call. **The contract is fixed** (the React Native apps are built against it):

- **Login answer**: the string field `appToken` at the top level of the JSON, next to `status`, in every successful
  login: `Msme/Login`, `RA/Login`, `SA/Login`, `SA/SignIn` (site assessor app on Main and Surveillance; consultant and TU verifier / DFO
  app on Consultancy), `Surveillance/Login`. Failed logins and all other answers do not have the field (the installed
  apps see the old layout).
- **Every later call** (JSON and multipart alike, including the app's calls to the portals: payments, technology
  upgradation): the HTTP header `X-Zed-App-Token: <appToken>`.
- **Refusal**: exactly like the device-binding refusal, HTTP 200 `application/json`
  `{"status":"0","errorMessage":"Your sign-in has expired. Please sign in again.","refId":null,"token":null}`. The
  apps take this text as "sign out and show the login page".
- **Content** (nothing secret): the app (`MobileApps`: `MSME`, `SA`, `RA`, `SURV`), the user id the login checked
  (`Users.UserId`: the ZED ID for MSME and RA, the assessor / consultant / DFO otherwise), the unit's ZED ID the login
  was for, the deployment (a Main token is not taken by Consultancy or Surveillance), the user's session stamp
  (`dbo.Users.SessionStamp`, `Zed.Core.Security.SessionStamps`) and the issue and expiry times. Lifetime
  `Mobile:AppTokenDays` (default 30: field users stay signed in offline for days). `Zed.Core.Mobile.AppTokens`.
- **Protection**: HMAC-SHA256 with `Mobile:AppTokenKey` (base64 of at least 32 random bytes, a secret: settings
  section `Common`, so that a deployment's mobile host and its portal hold the same key). Without the key the token is
  protected with ASP.NET Data Protection, which only the issuing host can read: the portals then see every app token
  as invalid. **Set the key before any app is enforced**; tokens issued before it stay good on the mobile host.
  2026-12-01: tokens are also signed with a key kept in the issuing system's own database (`dbo.V4Settings` row
  `Mobile.AppTokenSigningKey`, base64 of 32 random bytes, created once by the first host that needs it; never shown), so
  a deployment's mobile host and portal read each other's tokens whatever their settings:
  `h2.{payload}.{database MAC}[.{settings MAC}]` (the settings MAC when `Mobile:AppTokenKey` is set too). A reader checks
  the MAC it holds a key for. Without that row (no `dbo.V4Settings`) the tokens stay `h1.` (settings key) or `d1.`. Before
  this, a portal without the mobile host's key refused every certificate and report of the ZED MSME app with the
  "sign-in has expired" text and the app signed out on each tap.
- **Revocation**: the session stamp in the token must still be the user's (read at most once a minute per host). A
  password change or a block that bumps the stamp ends the user's app tokens within a minute. If the stamp cannot be
  read (e.g. the column is missing), the error is logged and tokens are not refused for it.

What a call is checked against (the identity the action acts on):

| Where | App | Token must match |
|---|---|---|
| `[DeviceBound]` actions of the MSME and RA apps (Main mobile host; portal `Pay/*`, `SurveillancePay/*`, `ConsultancyPay/*`, `Msme/Get*PaymentDetailsByType`) | `MSME`, `RA` | unit = the ZED ID of the bound model |
| `RA/CheckAssessment`, `RA/SubmitSelfie` (also called by the rebuilt ZED MSME app, which signs in through `msme/login` and never holds an RA token) | `RA`, or `MSME` when the call carries an MSME app token (`[DeviceBound(..., AlsoApp = MSME)]`) | unit = the ZED ID of the bound model; with an MSME token also the MSME app's devices. The mode is `RA`'s. The other `RA/*` calls take `RA` tokens only |
| `[DeviceBound]` actions of the site assessor and consultant apps (`SA/*`; portal `FinancialAssistance/SubmitOpenMeeting`) | `SA` | user = `saId` / `userName` of the bound model (the allotment check of each action covers the unit) |
| Site assessor app 2.0 reads `SA/Assessments`, `SA/Assessment`, `SA/Notifications`, `SA/Reports` (Main and Surveillance mobile hosts) | `SA` | user = `saId`; **always enforced** (`TokenRequired`), see "Site assessor app 2.0" |
| Portal `GET SA/AppReport`, `GET SA/AppReportLink` (Main and Surveillance portals) | `SA` | the token's assessor must be the record's lead or co-assessor; always required |
| Bronze surveillance app, every call after login that names a unit (`Surveillance/*`) | `SURV` | user = the unit's allotted desktop assessor, unit = the ZED ID of the call |
| ZED SA's Bronze surveillance calls `SA/BronzeSurveillance`, `SA/BronzeSurveillanceSession` (Surveillance mobile host, 2026-11-21) | `SA` | user = `saId`; **always enforced** (`TokenRequired`); the session answers a `SURV` token for the unit, used on `Surveillance/*` as above |
| Consultancy portal `FinancialAssistance/GetDetails`, `ValidateEvidence`, `updatetechnology`, `FinalSubmit` (consultant app, DFO) | `SA` | user = the application's allotted DFO, unit = the ZED ID of the call |
| `Msme/SubmitSurveillancePhoto` (Surveillance mobile host) | `MSME` | unit; no MSME signs in on that deployment, so it can only be monitored |
| `Msme/GetMsmeStatus`, `GetNcDetailsByType`, `SubmitNcRequirement`, `SubmitNcProduct`, `SubmitSiteExteriorInfo`, `FinalSubmit` (Surveillance mobile host, the ZED MSME app's surveillance NC replies) | `MSME`, **issued by Main** | unit = the ZED ID of the call; **always enforced** (below, "Surveillance") |

### Modes

`Mobile:AppTokens:Mode` = `Off` | `Monitor` | `Adaptive` | `Enforce` (default **Monitor**), and per app
`Mobile:AppTokens:Apps:<MSME|SA|RA|SURV>`, which wins over the mode. Set them on the mobile host **and** on the portal
of the same deployment (the portal checks the app's calls to it). Each deployment has its own settings, so `SA` on the
Consultancy hosts is the consultant app and on Main / Surveillance the site assessor app.

- `Monitor`: the token is checked when present; a missing, invalid, expired, revoked or other user's token is logged and
  recorded in `dbo.MobileDeviceEvents` (`Outcome` `TokenMissing`, `TokenInvalid`, `TokenExpired`, `TokenOtherUser`,
  `TokenOtherApp`, `TokenRevoked`; at most one row per user, path and outcome every 10 minutes), and the call goes on.
- `Adaptive` (2026-12-19, security audit C-01): for the apps whose old store builds cannot send the token (MSME, RA).
  A call that **sends** a token that is not valid for the unit / user is refused (only the rebuilt apps send one). A
  call that sends **no** token is refused when the unit (MSME and RA: the ZED ID, either app) or the user has signed in
  with a rebuilt app on this deployment (a row in `dbo.MobileDeviceBindings`, which only the rebuilt apps' `deviceInfo`
  creates); for a unit only ever seen on the store app it is recorded and let through, as in Monitor. The phone lookup
  is cached (10 minutes when found, 2 when not); a database error counts as "not found". `Mobile:AppTokenKey` must be
  set, as for Enforce (checked at start-up in Production).
- `Enforce`: those calls are refused (always recorded, `Refused = 1`).
- `Off`: no check (logins still answer `appToken`).

The mode is configuration only. The Admin's existing switches (Administration → API Integrations, the partner API
groups behind "switch: Udyami Bharat sign-in") are on/off flags of the main portal's partner APIs, stored in the main
database; a three-way mode per app and per deployment (three databases) does not fit them without a new screen.

### Enforcement plan, per app

| App | Can send the token? | Mode |
|---|---|---|
| ZED MSME app (store build) | **No**: its source was never delivered | `MSME`: **Adaptive** (2026-12-19) in Main and MobileMain: units on the rebuilt app are protected, store-app units still work; Enforce once Server Logs shows no store-app units |
| Remote assessment app (`RA/*`) | **No**: no source. Its two calls the rebuilt ZED MSME app makes (`RA/CheckAssessment`, `RA/SubmitSelfie`) take that app's MSME token too | `RA`: **Adaptive** with MSME (a unit that signed in with the rebuilt MSME app is protected on `RA/*` too), Enforce with MSME. Under Enforce the rebuilt MSME app is not signed out on those two calls (its MSME token for the same ZED ID passes); the old store RA app would be |
| ZED Surveillance (Bronze, `com.qci.zed.bronzesurveillance`) | Yes, from the new build | `SURV` on the Surveillance mobile host: Enforce once the new build is on the Play Store |
| ZED SA (site assessor app) | Yes, from the new build | `SA` on the Main and Surveillance mobile hosts: Enforce once the new build is on the Play Store |
| ZED Consultancy (consultant and DFO / TU verifier) | Yes, from the new build | `SA` on the Consultancy mobile host **and** the Consultancy portal: Enforce once the new build is on the Play Store |

Before switching an app to Enforce: set `Mobile:AppTokenKey` (Common), run the session-stamp migration, publish the new
build, then watch Monitor until `TokenMissing` comes only from old installs:

```sql
SELECT AppKind, Outcome, COUNT(*) n, COUNT(DISTINCT UserKey) users
FROM dbo.MobileDeviceEvents WHERE Outcome LIKE 'Token%' AND At > DATEADD(day, -7, SYSDATETIME())
GROUP BY AppKind, Outcome ORDER BY n DESC;
```

Then also set `Mobile:CheckSaVersion` / `Mobile:SaVersion` (or the app's own version gate) so that old installs are told
to update instead of being signed out on every call. Keep `MSME` and `RA` on Adaptive, not Enforce, while the store
apps are in use: an Enforce there would sign out every user of the store apps.

`Mobile:RefuseMissingDeviceApps:<app>` = true / false (2026-12-19, audit M-03) is `Mobile:RefuseMissingDevice` for one
app: under one-phone Enforce, a call without `deviceInfo.deviceId` is refused too. Set it for `SA` (and `SURV`) once the
device events show no `Missing` for that app for a few weeks; never for `MSME` or `RA` while the store apps are in use.

## Check on the live services before cut-over

- **Production services code is newer than the copy V4 was built from** (`SA/SubmitAttendance` was missing from it).
  Compare a month of IIS log paths of `/mobileapi`, `/consultancymobileapi`, `/surveillancemobileapi` and
  `/Consultancy/FinancialAssistance` with V4's actions, and port anything not covered.
- **App registration** is served by V4 (see "MSME app registration" below). The store MSME app's own source was not
  delivered; the contract comes from its code base in the Bronze surveillance copy. Test it on staging with the store
  app, and set `Recaptcha:AppSecretKey` (the Android reCAPTCHA key's secret).
- **No released app sends `deviceInfo`** (all current apps checked, 2026-10-22): device binding records "Missing" for
  them. Keep `Mobile:RefuseMissingDevice = false` under `Enforce` until a new app release sends it.

- One response each of `Msme/ChangePassword`, `Msme/ResetPassword` and `Msme/FinalSubmit`. As built from
  source, their mail templates were missing, so they answered `status "0"` after doing the work; V4 answers
  `status "1"`. If the live site had the templates, nothing changes; if not, check the app treats `1` as success.
- One login response, for `Mobile:Culture` (date text format).
- `Msme/ResetPassword` now answers `status "1"` with "A Reset link has been sent your Registered Email ID." for every
  ZED ID, also unknown ones (the old "Sorry, no User exists with these details." let anyone find out which ZED IDs
  exist, #128). The link opens the new portal's reset page; check the app shows the message as before.
- The virtual folder (`Mobile:PathBase`) and the folder holding `Photos/`, `SaPhotos/` (`Mobile:StorageRoot`).
- Video calls were removed: `RA/GetToken` and the login replies still carry their Twilio fields, always empty. Check the
  installed remote-assessment, MSME and surveillance apps cope with no token (they did on a server without Twilio keys).

## MSME app registration (on the portal)

The store MSME app's registration (code base seen in the Bronze surveillance copy, `RegistrationWebService`, base
`{site}/Msme/`) calls five actions on the **main portal**, all `POST` with a JSON body, no cookies, no anti-forgery
token, answered with `{status:"1"|"0", errorMessage}` (`MsmeAppRegistrationController`, `MsmeAppRegistrationTests`):

| Action | Body | V4 |
|---|---|---|
| `Msme/ValidateCaptcha` | `{token}` (SafetyNet reCAPTCHA, the app's Android key) | Verified with `Recaptcha:AppSecretKey` ("Invalid Captcha."); a pass is remembered for the client address for 30 minutes |
| `Msme/ValidatePlantAndActivity` | `{UdyogAadharNo, PlantIdNo, TwoDigitActivity}` | `SP_MSME_VALIDATE_UDYAM_DETAILS`, legacy messages ("Selected Plant already registered.", "Currently this scheme is not applicable…") |
| `Msme/SendPledgeEmailOtp` | `{email}` | 4-character OTP (the app's field takes 4 capitals; no look-alike characters), mailed through the web registration's mail; 5 mails per address in 30 minutes |
| `Msme/VerifyPledgeEmailOtp` | `{email, otp}` | Valid 10 minutes, once, 5 wrong attempts, case-insensitive; marks the address verified for 30 minutes |
| `Msme/FinalSubmit` | `RegistrationRequest`: `PledgeEmailId`, `RegistrationType` ("UDYAM"), `RegistrationFrom` ("Android"), `BasicDetails`, `PlantDetails`, `ActivityDetails` (the app's own copy of the Udyam record) | See below |
| `Msme/LookupUdyam` (new, ZED MSME app 2.0) | `{udyamNumber, mobileNo}` | The Udyam record looked up by the server: the fields the app shows (`BasicDetails`: number, name, owner, type, social category, gender, address), `Plants` and `Activities`. Replaces the old app's own Udyam call with a built-in key and its captcha: at most 5 failed lookups per Udyam number in 30 minutes (guessing the mobile), and a success counts as the address's captcha pass for the plant check and the OTP mail |

The ZED MSME app 2.0 (`mobile/apps/zedmsme`) also downloads its documents from the portal: `GET Msme/AppDocument?path=…`
with its sign-in token (`X-Zed-App-Token`, required whatever the MSME token mode). `path` is an address from
`GetMyDocuments` (V4 no longer serves those as public files) or `pledge` for the pledge certificate, drawn now; only what
`SP_MSME_GET_MY_DOCUMENTS` lists for the token's ZED ID is served (`MsmeAppFilesController`, as the web's
`MsmeFilesController`). The portal reads the token with the database-held key (see "App sign-in token"), or the
shared `Mobile:AppTokenKey`.

2026-12-01: a refused token never signs the app out here. The app asks the mobile host once for a new token,
`POST Msme/RenewToken` with the current token in `X-Zed-App-Token` (body `{}`): `{ "status": "1", "appToken" }` while the
current token is valid on the mobile host (a token issued before the database-held key, which the portal cannot read, is
replaced by one it can), else `{ "status": "0", "errorMessage": "Your sign-in could not be renewed." }` (never the
"sign-in has expired" text). With the new token it downloads again; still refused, it shows the Admin text
`app.msme.documents.signInAgain` (reports: `app.msme.report.signInAgain`). "View Report" reads `Msme/AppReportLink` with
`keepSession` (shared `HttpClient.getJson`): a refusal there is `AppTokenRefusedError`, not a sign-out. The ZED SA and
ZED Consultancy apps show `app.assessor.reports.signInAgain` / `app.consultant.reports.signInAgain` on a refused report
instead of signing out.

2026-12-01 (tapping My Incentives signed the user out): the same for every portal call of the ZED MSME app. The portal's
token refusal (`MsmeAppToken.Refused`: 401, the "sign-in has expired" text) carries the reason in the `X-Zed-App-Token`
response header. With `Invalid` (the portal could not read the token at all) the shared `HttpClient` never signs out: it
renews the token once through `Msme/RenewToken` (`HttpClient.useTokenRenewal`, one renewal shared by the calls refused
together, not asked again for a token it failed for) and makes the call again; still refused, the call fails with
`AppTokenRefusedError` and the screen says so (My Incentives and the scheme screens: Admin text
`app.msme.incentives.signInAgain`). `Expired`, `Revoked` and the mobile host's own refusals (no header) still end the
session. A feature's own 401/403 without that text is the call's error ("HTTP 403 Forbidden"), never a sign-out.

2026-11-15: the reports are pages of the portal (built from the live data; Print and Download PDF on the page, nothing
stored). "View Report" calls `GET Msme/AppReportLink?certification={Level}|{Level}Surveillance[&milestone=n]` with the same
token: `{ "status": "1", "url" }`, the page address `{PublicBaseUrl}/report/link?t=…` with a token signed by the portal's
Data Protection keys, valid for 10 minutes and bound to the ZED ID, the report kind, the level and the milestone; the app
opens it in the system browser. `{ "status": "0", "errorMessage" }` while the certification has no report yet. The page reads
`GET api/report-pages/link?t=…` (no cookie, read-only; final reports only) and its photos `GET api/report-pages/photo?t=…`.

The app sends no session or registration id, so the calls are linked only by the client address (captcha) and the
pledge e-mail address (OTP and verification), held server-side in the distributed cache. **FinalSubmit trusts none of
the app's Udyam data** (the legacy action stored whatever it posted, and the app reads Udyam itself with a built-in key,
SECURITY-FINDINGS #132): it needs an OTP-verified pledge e-mail (single use), fetches the Udyam record itself with
the Udyam number and the mobile from `BasicDetails`, finds the chosen plant (`PlantIdNo`) and activity
(`ActivityDetail_Id`, else the 2/4/5-digit codes) in that record ("Invalid Data, please select details again" if not
there), re-checks eligibility, and registers through `MsmeRegistrationService`, the web registration's code
(`SP_MSME_INSERT_UDYAM_DETAILS` with `RegistrationFrom = Android`, initial password through PasswordStore, pledge
certificate and mail). UAM registrations (`RegistrationType` other than UDYAM) are refused. The app shows only the
status and message; it is not signed in (it has no cookies).

Limits: the per-address `Sensitive` rate limit (10 calls a minute) on all five, plus the per-e-mail limits above. Every
outcome goes to the log category `Zed.Audit.MsmeAppRegistration`. Settings: `Recaptcha:AppSecretKey` (required on the
main portal when `Recaptcha:Enabled`, startup check), `MsmeAppRegistration:RequireCaptchaFromSameIp` (default true:
the plant check and the OTP mail need a captcha pass from the same address; set false only if users behind changing
carrier addresses cannot finish). `GET` of these addresses is not affected (the web pages' routes and redirects).

## Mobile payments (on the portal)

`Zed.Main.Api/Features/Payments/Mobile`: `Pay/GetToken`, `Pay/GetTokenRSA`, `Pay/successtransmobile`,
`Pay/failuretransmobile`, `Pay/SubmitZeroPaymentDetails`, `Msme/GetPaymentDetailsByType`, and the same under
`SurveillancePay/` (`GetSurveillancePaymentDetailsByType`) and `ConsultancyPay/` (`GetToken`, `GetTokenRSA`, `successtransmobile`, `failuretransmobile`, `SubmitZeroPaymentDetails`, plus `Msme/GetConsultancyPaymentDetailsByType`). The app uses CCAvenue's mobile SDK with its own access
code and working key (`CcAvenue:MobileAccessCode`, `CcAvenue:MobileWorkingKey`, `CcAvenue:MobileServiceUrl`).
Callbacks go through the same checks as the web flow (`CcAvenueResponseProcessor`). New in V4: the `GetToken` reply
also carries `paymentEnvironment`, the SDK environment that matches `CcAvenue:MobileServiceUrl` (`app_staging` when it
is test.ccavenue.com, else `app_live`), so a test server's app pays on CCAvenue's test gateway without a separate
build; an app that gets no value uses `app_live`.

Open before go-live:
- Confirm on one live app request that `Amount` in `GetToken` is the net payable; V4 refuses a different amount.
- Consultancy (handholding) mobile payment never worked either (no order id → forced error); V4 makes it work. Confirm.
- CCAvenue redirect URLs for `/ConsultancyPay/successtransmobile` and `failuretransmobile` too.
- Surveillance mobile payment never worked on the old site (the procedure forces an error); V4 makes it work.
  Confirm this is wanted.
- CCAvenue merchant settings for the mobile access code: redirect/cancel URLs (must be
  `/Pay/successtransmobile` and `failuretransmobile`, and the `SurveillancePay` ones), which working key encrypts
  mobile responses, the reconciliation URL/key for mobile orders, and whether the SDK accepts 36-character order
  ids (surveillance orders use GUIDs; CCAvenue documents 30).
- Rotate the mobile access code/working key (they were in Web.config) and set them as secrets.
- Set `Mobile:DeviceBinding` and `Mobile:AppTokens:*` on the portal too (they default to Monitor). The fee lists
  (`Msme/GetPaymentDetailsByType`, `SurveillancePay/GetSurveillancePaymentDetailsByType`,
  `Msme/GetConsultancyPaymentDetailsByType`) carry the unit's PAN (finding H5): they are limited to 10 calls a minute per
  address (`Sensitive`; the portal answers HTTP 429 beyond that) and check the MSME app's token (Monitor: the store app
  sends none).

## Configuration

| Key | Meaning |
|---|---|
| `ConnectionStrings:Main` | ZEDCS_V2_LIVE |
| `Mobile:PathBase` | Virtual folder the old services ran under (the portal links to `/mobileapi/...`, so likely `/mobileapi`) |
| `Mobile:StorageRoot` | The old services site's folder (holds `Photos/`, `SaPhotos/`, `Videos/`) |
| `Mobile:Culture` | Regional format for dates sent as text (default `en-US`) |
| `Mobile:DeviceBinding`, `Mobile:DeviceBindingApps:<app>`, `Mobile:SaOnePhone`, `Mobile:RefuseMissingDevice` | See above and "One phone per staff user" |
| `Mobile:AppTokens:Mode`, `Mobile:AppTokens:Apps:<app>` | App sign-in token: Off / Monitor (default) / Adaptive / Enforce, per app `MSME`, `SA`, `RA`, `SURV` (see "App sign-in token") |
| `Mobile:AppTokenDays` | Lifetime of an app token (default 30) |
| `Mobile:AppTokenKey` | Secret, base64 of at least 32 bytes; the same on the mobile hosts and the portals (settings `Common`). The Main and Surveillance mobile hosts **must** hold the same key: the ZED MSME app's surveillance NC replies carry Main's token to the Surveillance host |
| `Mobile:CheckMsmeVersion`, `Mobile:MsmeVersion` | Version gate for the MSME app (old `checkMsmeVersion`/`msmeVersionNo`) |
| `Mobile:CheckSaVersion`, `Mobile:SaVersion` | Site assessor app (old `checkSAVersion`/`SAVersionNo`) |
| `Mobile:CheckRaVersion`, `Mobile:RaVersion` | Remote assessment app |
| `Mobile:MaxRequestBytes`, `Mobile:MaxFileBytes` | 30 MB request / 20 MB file by default |
| `Email:*`, `Portal:PublicBaseUrl` | As for the portal |

Local run: launch configuration `mobile-api` (port 5104). The dev seed user `ZEDMSMEDEV001`
(`database/seed/dev-test-user.sql`) can log in from the app's login call.

## Consultancy (consultant app and TU verifier / DFO app)

The Consultancy deployment of the mobile host (`Mobile:System=Consultancy`, launch profile `consultancy`, port 5105,
database ZED_CONSULTANT, old site `/Consultancymobileapi`, so `Mobile:PathBase=/Consultancymobileapi`) serves the
consultancy `SwachhSurvekshanServices` SAController at `/SA/{action}`:
`Controllers/Consultancy/ConsultancySAController*.cs`, models `Models/ConsultancyModels.cs`
(namespace `Models.Consultancy`), tests `ConsultancyApp*Tests.cs`. The controller carries
`[PortalSystems(PortalSystem.Consultancy)]` and `[Route("SA/[action]/{id?}")]`; Main's `SAController` (Main only) is
removed on this deployment by the controller filter, so `/SA/...` never clashes. Main's `Msme/*` and `RA/*` are not
served here (only `Home`).

| Action | Procedure (ZED_CONSULTANT) | Notes |
|---|---|---|
| `Login` | `SP_APP_SA_CHECK_LOGIN_V2` (→ `SP_APP_SA_CONSULTANCY_CHECK_LOGIN` or `SP_APP_TU_CHECK_LOGIN`) | Consultant branch when `SiteVerification`, DFO branch when `FinancialVerification`. Adds milestone, BDS/HAP dates, unit address/district/state/pincode, the requirement fields and the bullet lists (set 9, by `PrevReqId` and `ReqType`); several co-consultants. The procedure's own failure texts are returned. |
| `SubmitAllocation`, `SubmitSiteTour`, `SubmitOfiComments`, `SubmitStartAssessment`, `SubmitEndAssessment`, `SubmitBasicInfoPhotos` | as on Main | Messages without the "MSME SA" prefix, as in the consultancy code. |
| `SubmitSelfie` | `SP_APP_SA_SAVE_PHOTOS` | Database row only (from `selfie`), no file. |
| `SubmitParameter` | — | No-op success after the stage checks (as the old code). |
| `SubmitEvidences` | `SP_APP_SA_SAVE_PHOTOS` | Files in `SaPhotos/{zed}/{cert}/{sectionName}` (`SiteTour` when empty). |
| `SubmitBasicInformation` | `SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO` | The handholding baseline figures. |
| `CheckParameterSyncStatus` | `SP_SA_APP_CHECK_STATUS` | `AllParametersSynced` for the role sent (`userType`). |
| `SubmitPhotos` | `SP_APP_SA_SAVE_PHOTOS` (PhotoType = section) | Multipart, file part `FormFile`; `SaPhotos/{zed}/{cert}/{section}/{photoId}.jpg` (`.pdf` when `isPdf`). |
| `SubmitZedTrainingInfo`, `SubmitHouseholdingTrainingInfo` | `SP_APP_SA_CONSULTANCY_TRAINING_INFO` | `TrainingType` ZedTraining / HouseholdingTraining; photo rows only. No stage check (as before). |
| `SubmitBaselineDiagnostic`, `SubmitHandholdingActionPlan`, `SubmitTechnologyIntervention`, `SubmitProgressReview` | `SP_APP_SA_SAVE_PARAMETER` | TVPs `DynamicRequirementsList1`, `DynamicPhotoList2`, `DynamicParticipants` (`@BulletList`: requirement id, bullet). Conformance carries conformance / estimatedTimeInDays / "Conformance" / isProposedActivityCompleted; TechnologyIntervention sends the rationale as RequirementCode. |
| `SubmitAttendance` | `SP_APP_SA_INSERT_DAILY_ATTENDANCE` | Multipart, file part `files`, details in the JSON text `selfieMetadata`; saved as `Attendance/{zed}/{cert}/{photoId}.jpg` (the portal reads `.jpg`; the old code kept the client's extension, #91). |

Checks added on every call:
- **Allotment by exact id** (#93: `SP_APP_SA_CHECK_LOGIN_V2` matches co-consultants with `LIKE`): the lead
  (`MsmeCertifications.SiteAssessorId`), a co-consultant (`AllotedCoAssessors`) or a technical expert
  (`AllotedTechExperts`) of the current milestone; allotment and the closing meeting lead-only, final submit (and
  co-consultant evidences) co-consultant-only. The DFO (`FinancialAssistance.FinancialAssessorId`, VerificationStatus 2,
  TechUpgradeStatus 4/5/10) may log in, send attendance, upload files and read the sync status. Login checks the same
  allotment after the procedure. Refusals answer `Handholding Consultant not yet allocated for the ZEDID: …`.
- `[DeviceBound]` on every write (`saId`, or `userName` for `SubmitPhotos` / `SubmitBasicInfoPhotos`); device records
  under app key `SA`. **Run `database/migrations/0001_mobile_devices.sql` on ZED_CONSULTANT** (the consultancy
  deployment's database), else logins and device checks fail.
- Paths only through `MobileStorage`: certification Bronze/Silver/Gold, section names letters/digits/spaces/`_`/`-`,
  fixed extensions. No request bodies are written to disk; no exception texts are returned.
- Version check: the old mobile Web.config had no `checkSAVersion` (the old code failed with a null reference); here
  it is off unless `Mobile:CheckSaVersion` / `Mobile:SaVersion` are set for this deployment.

Not ported (no evidence the apps call them): the hotel leftovers `GetSiteAssessmentDetails`, `UpdateSaDeclaration`,
`SubmitSaReg`, `GetAmounts`, the views `Index`, `List`, `PaymentDetails`; the consultancy `Msme/*` and `RA/*`
controllers. Check IIS logs of `/Consultancymobileapi` before go-live. The DFO app's open meeting posts to the web host
(`/Consultancy/FinancialAssistance/SubmitOpenMeeting`), not here.

### Checked against the app source (2026-10-22)

The consultant app (1.2/74), the site assessor app (1.2/45) and the two Impact Assessment apps were compared call by
call with V4 (docs/mobile/CONSULTANT-SA-IMPACT-APPS.md; `AppSourceContractTests`, `TuAppTests`):
- **Legacy paths.** The consultant app requests `SA//<Action>` for the RestHelper actions. The mobile host collapses
  repeated slashes before routing (`UseLegacyPathNormalization`), as IIS/MVC 5 did.
- **Checkpoints in the site assessor app (V4).** `SA/Login` puts each requirement checkpoint (migration 0039) on its option:
  `checkpoint: { actions, evidences: [{ name, mandatory, uploaded, verified }], desktopAnswer, siteAnswer, siteActions, siteRemarks }`
  (absent when the requirement has none). `SA/SubmitParameter` takes `checkpointAnswers: [{ id, answer, actions, remarks }]`
  per requirement (id = the option id) and checks them with the web's rules (`Zed.Core.Assessment.CheckpointAnswers`, stage
  Site: Yes needs every mandatory evidence uploaded and not refused by the desktop assessor; Partial / No need the actions
  needed ticked, or a remark when there are none). The requirement's conformance and remarks then come from the answers,
  not from the app's Yes / No, and the answers are saved to `MsmeOptions.SaAnswer/SaActions/SaRemarks` after the parameter.
  A requirement with checkpoints sent without answers (an app from before V4) is refused: "Please update the ZED SA app to
  answer this requirement checkpoint by checkpoint."
- **Evidences listed by the Admin (redesigned SA app, migration 0043).** `SA/Login` / `SA/Assessment` put the unit's
  evidences of each requirement (its rows of `MsmeEvidences`, the checkpoint each belongs to when the questionnaire links
  one) on the requirement: `listedEvidences: [{ id, name, mandatory, checkpoint, uploaded, verified, available, photoIds }]`
  (absent when none; `available` / `photoId` the site's earlier answer). The app asks for each whether it is available at
  the site (Yes / No) and, for a Yes, 1 to 3 photos of it, taken or picked from the site tour (sent among the requirement's
  `addedEvidences`, uploaded by `SA/SubmitEvidences`); a requirement with listed evidences shows only them, one without
  keeps the free photos. `SA/SubmitParameter` takes `evidenceChecks: [{ id, available, photoIds }]` per such requirement
  and refuses (before anything is stored): no checks ("Please update the ZED SA app to answer the evidences listed for this
  requirement."), an evidence not answered, a Yes without a photo, with more than 3 or with one not among the
  requirement's, a No with its checkpoint answered Yes ("Checkpoint 1
  cannot be Yes: \"Policy\" is not available at the site."), and a No with the requirement's conformance Yes (an evidence
  of no checkpoint, or a requirement without checkpoints). A Partial or No checkpoint already makes the requirement No (an
  NC). The answers are saved to `MsmeEvidences.SaAvailable/SaPhotoIds/SaAnsweredBy/SaAnsweredOn` after the parameter
  (`Zed.Core.Assessment.SiteEvidenceChecks`; before 0043 nothing is listed and the free photos stay). The requirement's
  comments (`comments` → `SaAssessorRemarks`) are kept by the redesigned app as points, one "• point" line each (500
  characters in all, as before).
- **One phone per staff user (V4, 2026-11-18), every app but the ZED MSME app.** The site assessor app (Main and
  Surveillance, AppKind `SA`), the consultant app (Consultancy, its fork, AppKind `SA` in ZED_CONSULTANT) and the Bronze
  surveillance app (Surveillance, `SURV`) sign a user in on one phone only (`Zed.Core.Mobile.OnePhoneRule`):
  - A sign-in from another phone than the registered one is refused with
    `{"status":"0","errorMessage":"This account is registered on another phone (Samsung SM-A515F). Ask your Master Admin to release it."}`
    (the shape every app already shows for a refused sign-in), recorded in `dbo.MobileDeviceEvents` (Refused 1) and, with
    IP, make, model, OS, API level and app version, in `dbo.V4LoginEvents` (under the assessor / consultant id).
  - Calls from any phone but the registered one are refused ("This device is not registered for your account. Please login again.").
  - The Admin or that portal's Master Admin (never agencies or consultant organisations) releases the phone with a reason
    (portal: assessor / consultant list → row menu → Release mobile, or the details page's Registered mobile card;
    `POST api/staff/assessor-mobile/{userId}/release {reason}`, on all three portals). The release is kept in
    `dbo.MobileDeviceEvents` (Outcome `Released`, old DeviceId and Model, ReleasedBy, Reason, Ip); the next sign-in
    registers the phone it comes from and forgets the others.
  - Recorded per phone (`dbo.MobileDeviceBindings`, migration 0099): Model ("make model"), Make, OsVersion, ApiLevel,
    AppVersion, FirstIp, LastIp, first and last sign-in.
  - The ZED MSME app and the remote assessment app (the unit's own apps) never have the rule: any number of phones; their
    calls keep `Mobile:DeviceBinding` as before.
- **Settings** (per mobile host; defaults in brackets):
  - `Mobile:DeviceBindingApps:SA`, `...:SURV`, `...:RA`, `...:MSME` = Off / Monitor / Enforce [not set]: the emergency
    switch of one app; wins over everything below. E.g. `Mobile__DeviceBindingApps__SA = Monitor` in `MobileConsultancy`
    turns the rule off (recorded only) for the consultant app.
  - `Mobile:DeviceBinding` [Monitor]: Off turns every app off; Enforce enforces every app (MSME and RA too, as before);
    Monitor leaves each app at its default: **SA and SURV Enforce**, MSME and RA Monitor.
  - `Mobile:SaOnePhone` [true]: false keeps SA at Monitor (the earlier switch).
  - `Mobile:RefuseMissingDevice` [false]: also refuse sign-ins and calls without `deviceInfo.deviceId` (the site assessor
    app's sign-in always refuses them under Enforce: the redesigned app always sends it).
- **Phones recorded at Monitor** (before the rule was enforced): the registered phone is the one signed in from last
  (`dbo.MobileDeviceBindings.LastLoginAt`). A user with exactly one recorded phone keeps it; a user with several keeps the
  most recent one, the others are refused (sign-in and calls) and deleted at the next sign-in on the kept phone; a user
  with none registers the first phone that signs in. Nothing needs cleaning up before Enforce. At Monitor a sign-in from
  another phone is recorded (Refused 0) and that phone recorded too, so the latest phone is the one kept later.
- Installed apps that send no `deviceInfo` (the old APKs) cannot be bound: their sign-ins are not refused (except the site
  assessor app's, as before), and their calls are "Missing", allowed unless `Mobile:RefuseMissingDevice` is true.
- **App version (redesigned SA app 2.0, versionCode 47).** `SA/SignIn` and `SA/Login` refuse another version with
  status "2" (the app's "update the app" question) when the host has `Mobile:CheckSaVersion` = true and
  `Mobile:SaVersion` = "2.0" (compared with the app's versionName). Set them in the `MobileMain` and `MobileSurveillance`
  sections of the deploy settings only: the consultant app (Consultancy host, still 1.3) reads the same two settings.
- **The unit's NIC sector name (V4).** `SA/Login` / `SA/Assessment` answer `companyProfile.sectorId` (the NIC 2-digit code
  the procedure gives) and `companyProfile.sectorName` (its name from `dbo.Sectors`); the apps show "25. Name". Without a
  name in the master, `sectorName` stays the code and `sectorId` null, as before.
- **No separate selfie on site (redesigned SA app).** The app no longer asks for the "Selfie on site" before the
  checklist: the punch-in and punch-out of the attendance carry the assessor's selfie. `SA/SubmitSelfie` stays for the
  installed app and for a selfie an older version kept on the phone; no SA call requires it.
- **Action plan merge (consultant app, V4).** `SA/SubmitHandholdingActionPlan` takes `plannedActivitiesBase` per requirement:
  the plan as the app last had it from the server (downloaded, or last sent). The web edits the same plan (milestone page;
  the baseline's checkpoint actions are added there), so the server merges: the app's items, less those the web removed
  since, plus those the web added since (texts compared trimmed, ignoring case). Without it (older apps) the app's plan
  replaces the requirement's plan, as before.
- **Main `SA/SubmitAttendance`** (site assessor app): multipart `saId`, `zedId`, `certificationType`, `attendanceType`
  (≤50), `comments` (≤4000), `selfieMetadata` (JSON with `photoId`), file `files`. Lead or co-assessor allotted to the
  unit. Stored as `Attendance/{zed}/{cert}/{photoId}.jpg`, then `SP_APP_SA_INSERT_DAILY_ATTENDANCE`; the answer is the
  procedure's Status and Message.
- **Technology upgradation (consultant app).** The consultancy portal serves `POST /Consultancy/FinancialAssistance/GetDetails
  | ValidateEvidence | updatetechnology | FinalSubmit` (no anti-forgery token, legacy JSON). The main mobile deployment
  serves `GET /mobileapi/photos/{zedId}/TechnologyUpgradation/{photoId}`. All require the unit's allotted DFO to have
  signed in to the consultant app for that unit within `Consultancy:TuApp:LoginHours` (`dbo.V4AppSessions`, migration
  0010). Reads at VerificationStatus 2–3, writes at 2. FinalSubmit runs as that DFO, role 3. The rebuilt app sends the
  app token: all four calls check it against that DFO and the unit (`Mobile:AppTokens:Apps:SA` on the Consultancy
  portal; while it is Monitor, anyone who knows the ZED ID can still act during a DFO's window). `GetDetails` (the
  unit's PAN and bank details, finding H5) is also limited to 10 calls a minute per address (`Sensitive`).
- **deviceInfo.** None of the consultant, site assessor or Impact apps sends it. Under `Enforce` their calls are "Missing".
- The Impact apps' own APIs (`/impactmobileapi`, `/liamobileapi`) are not V4; they run on the same IIS site and
  `Install-ZedIis.ps1` leaves them alone.

## Surveillance (Bronze surveillance app, site assessor app, surveillance photos)

Deployment: `Mobile:System = Surveillance` (launch profile `surveillance`, port 5106), database ZED_SURVEILLANCE
(`ConnectionStrings:Surveillance`), old site `/surveillancemobileapi` (`Mobile:PathBase`). `Mobile:StorageRoot` is the
old site's folder (it holds `Photos/` and `SaPhotos/`, which the surveillance review pages open). Run
`database/migrations/0001_mobile_devices.sql` on ZED_SURVEILLANCE too: device records live in the deployment's own
database.

| Address | Controller | Notes |
|---|---|---|
| `SA/*` | `SAController` (also Main) | Same procedures and parameters as Main. Login answers `isSurveillance: true` and the unit's `minimumParameters` (from the procedure). Open/closing meeting photos are saved as `SaPhotos/{ZedId}/{level}/{name}.jpg` (Main: `{name}_{photoId}.jpg`). |
| `Surveillance/*` | `Controllers/Surveillance/SurveillanceController.*` | Bronze surveillance app, below. |
| `Msme/SubmitSurveillancePhoto` | `SurveillancePhotoController` | Below. |
| `Msme/GetMsmeStatus`, `GetNcDetailsByType`, `SubmitNcRequirement`, `SubmitNcProduct`, `SubmitSiteExteriorInfo`, `FinalSubmit` | `Controllers/Surveillance/SurveillanceMsmeController.cs` | The ZED MSME app's replies to a Bronze surveillance NC, below. No other `Msme/*` action is served here. |

### Bronze surveillance app (`Surveillance/*`)

A copy of the MSME app's controller: the desktop assessor signs in with `assessorId`, `zedId` and `password`
(`SP_APP_SURVEILLANCE_CHECK_LOGIN`; succeeds only for the unit's desktop assessor at status 1) and then enters the
unit's data, the unit being the request's `userName`.

- **Allotment on every call** (finding #109): the unit's `MsmeCertifications` row for the level must have a
  `DesktopAssessorId`; an assessor named in the request (`saId` or `assessorId`) must be that one, otherwise
  `"Bronze Surveillance Assessment data not yet allocated for the ZEDID: …"`. The calling device must have signed in
  as that assessor (device records app `SURV`, user = assessor id, same `Mobile:DeviceBinding` modes).
- **Stage checks** (from the surveillance procedures; refusal `"Invalid Details."`): basic information, ESG
  checklist and "financial assistance availed" only at status 1 with no NC; evidences and photos then or while the
  current NC is open; NC replies only while the current NC is open; final submit at status 1 or while the NC is open.
- `FinalSubmit` passes `suitableForSilverUpgrade` and `handholdingSupport`. On this database
  `SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT` returns `AllowFinalSubmit = 1` to **refuse** (with the reason).
- Kept failing as before, without database calls: `ChangePassword` ("Invalid Old Password.": there are no MSME
  accounts here), `ResetPassword` ("Sorry, no User exists with these details."), `GetMsmeStatus` (HTTP 500: the
  procedure lacks six columns the old code read). Refused: `SubmitFinancialData`, `SubmitFinancialPhotos` (the MSME's
  own claim, made on main). `SubmitVideo` as on Main.
- 2026-11-21: the ZED Surveillance app is **retired**: Bronze surveillance is done in ZED SA (below). `Surveillance/Login`
  and every `Surveillance/*` call are kept unchanged for the copies still installed; the login's answer, phone
  registration and `SURV` token are now built by `Controllers/Surveillance/SurveillanceLogin.cs`, shared with ZED SA's
  session exchange.

### ZED SA: Bronze surveillance (`SA/BronzeSurveillance`, `SA/BronzeSurveillanceSession`; 2026-11-21)

Bronze surveillance moved into ZED SA (`mobile/apps/assessor`) with **the same steps** as the ZED Surveillance app (its
screens, now `mobile/packages/bronze-surveillance`). No procedure or table change. Served by `SAController`
(`Controllers/SAController.Bronze.cs`, models `Models/BronzeSurveillanceModels.cs`) on the **Surveillance** mobile host
only (elsewhere: `{"status":"0","errorMessage":"Bronze surveillance is served by the surveillance host only."}`); tests
`BronzeSurveillanceSaTests`.

- **Sign-in.** `SP_APP_SA_CHECK_LOGIN` asks for `SiteVerification = 1`, which a Bronze surveillance desktop assessor
  usually lacks (often the assessor exists on ZED_SURVEILLANCE only). On the Surveillance host, `SA/SignIn` (no unit) then
  takes the Users row of `SP_APP_SURVEILLANCE_CHECK_LOGIN` set 0 (RoleId 3, active, the password: `Surveillance/Login`'s own
  user check, with the same PasswordStore and master-password block) **when at least one Bronze surveillance case is
  allotted to the assessor** (the old login also needed one); otherwise "Invalid credetials.". `SA/SignIn` on Surveillance
  also answers `"bronzeSurveillance": [ case, ... ]`. The dashboard reads (`SA/Assessments`, `SA/Notifications`,
  `SA/Reports`) let in such an assessor on Surveillance too (their site lists are empty). ZED SA, refused by Main, signs
  in on the Surveillance host alone.
- **"My Bronze surveillance cases"** (`BronzeSurveillanceData.CasesSql`): the old login's rule for every unit at once —
  `MsmeCertifications.DesktopAssessorId = the assessor AND CertificationStatus = 1` (set 4 of
  `SP_APP_SURVEILLANCE_CHECK_LOGIN`) with the unit's `Msme` row present (set 1), level Bronze, at most 200.
- **`SA/BronzeSurveillance`** `{ "saId", "deviceInfo" }` + `X-Zed-App-Token` (ZED SA's surveillance token, required,
  device-bound `SA`; the Users row must be RoleId 3 and active) →
  `{ status, cases: [ { "zedId", "certificationType": "Bronze", "enterpriseName", "unitName", "address", "district",
  "state", "pincode", "status": 1, "statusDate" } ] }`.
- **`SA/BronzeSurveillanceSession`** `{ "saId", "zedId", "version", "deviceInfo" }` + the same token: runs
  `SP_APP_SURVEILLANCE_CHECK_LOGIN` for the assessor and unit with a password nothing matches (set 0 stays empty; sets 1
  to 4 are the unit's), refuses with "Bronze Surveillance Assessment data not yet allocated for the ZEDID: …" unless set 4
  (desktop assessor, status 1, Bronze) and set 1 have a row, then answers **exactly `Surveillance/Login`'s JSON** for that
  unit, after the `SURV` one-phone rule (a phone other than the one registered for `SURV` is refused until released),
  registers the phone for `SURV` and puts the `SURV` `appToken` (assessor + unit) in it. No password is asked: the ZED SA
  sign-in on this host checked it and its token proves it. Every later `Surveillance/*` / `Msme/SubmitSurveillancePhoto`
  call of the unit is checked exactly as for the old app (allotment, stage, `SURV` token for that unit, `SURV` device).

### The MSME's replies to a surveillance NC (`Msme/*`, ZED MSME app)

When the desktop assessor raises an NC in the surveillance review (ZED_SURVEILLANCE `MsmeCertifications` status 4,
`NcCount = n`, `Nc{n}Status = 1`), the mail tells the MSME to answer it in the mobile application. Main's
`SP_APP_MSME_STATUS` then answers `BronzeSurveillanceStatus = 3` (and the date, today), and the ZED MSME app
(`apps/zedmsme`) shows "Surveillance Assessment" and opens the NC screens against this host, as the old
SurveillanceServices `MsmeController` did. `SurveillanceMsmeController` serves exactly those calls, with the request
and response formats of Main's `Msme/*`, on this database's copies of the MSME app procedures (same parameters as
Main's; checked 2026-11-02):

| Call | What it does |
|---|---|
| `GetMsmeStatus` | `SP_APP_MSME_STATUS` of ZED_SURVEILLANCE (the surveillance round's NC statuses; the app keeps them apart from main's, `msmeSurveillanceStatus`). `"Invalid ZED ID."` for a unit not in this database. |
| `GetNcDetailsByType` | `SP_APP_MSME_GET_NC_DETAILS_BY_TYPE`, for a unit with a surveillance row of that level. |
| `SubmitNcRequirement`, `SubmitNcProduct`, `SubmitSiteExteriorInfo` | As on Main (`Photos/{ZedId}/{level}/...` under this host's `Mobile:StorageRoot`, where the surveillance review opens them), only while the NC is open. |
| `FinalSubmit` | The NC close: the photo check (`SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY`), `SP_APP_MSME_FINAL_SUBMIT` (at `NcCount > 0` it sets `Nc{n}Status = 2`; the status stays 4 and the desktop assessor reviews the reply on the web) and the NC reply mail. Only while the NC is open. |

- **Token**: the MSME signs in on Main, so every call must carry the MSME app's token **issued by Main** for the ZED ID
  of the call (`AppTokens.IssuedByRefusalAsync`). Refused otherwise, in every `Mobile:AppTokens` mode (the calls are new
  in V4 and only the rebuilt app makes them), with the usual refusal and a `Token…` row in this database's
  `MobileDeviceEvents`. Only a token signed with `Mobile:AppTokenKey` can be read here, so the **Main and Surveillance
  mobile hosts must hold the same key**. The session stamp is main's (`dbo.Users.SessionStamp` of the ZED ID), read
  through `ConnectionStrings:Main` (read intent, the connection the assessors' login already uses on this host);
  without that connection the token is still checked but not its stamp (logged once).
- **Device binding**: not checked. The MSME's devices are recorded in main's `MobileDeviceBindings` at login and this
  database has none for it; the token proves the sign-in.
- **Stage**: writes only while the unit's current NC is open (`SurveillanceUnit.NcOpen`, the web rule of
  `MsmeEntry.Stage.NcOpen`: status 4 or 14, NC 1 to 5, that NC's status 1; an `NcCount` above 5 is the rejection),
  else `"Invalid Details."`. The same rule now holds for the Bronze surveillance app's own NC replies, and on Main for
  the MSME app's (`LevelStage.NcOpen`: status 2, or 3 for Silver, Gold and ZED-X).

### `Msme/SubmitSurveillancePhoto`

Photo of a Silver/Gold surveillance meeting (`selfie`, `interior`, `exterior` or `sitetour` = PhotoInformation JSON,
file in `file_data`), stored as `SaPhotos/{ZedId}/{level}/SiteTour/{photoId}.jpg` and recorded with
`SP_APP_SYNC_SUVEILLANCE_PHOTOS` (finding #108). Before anything is written: level Silver or Gold, a site assessment
allotted and not certified, status 9–13 (else the procedure's "Cannot Sync Now…" text), a JPEG or PNG file within
`Mobile:MaxFileBytes`, plain names only. 2026-12-19 (security audit M-05): the caller is ZED SA's Bronze surveillance
screens, signed in on this deployment, so the call is checked against their `SURV` token for the unit, in the `SURV`
mode of the Surveillance mobile host (before, it was checked as an `MSME` call, whose tokens are never valid here).

### Not served on this deployment

Old `Msme/*` (Index, Login, ChangePassword, ResetPassword, GetMyDocuments, GetParametersByType,
SubmitBasicInformation, SubmitEvidenceNotUsed, SubmitEvidenceV2, SubmitPhotos, SubmitVideo, SubmitFinancialData,
SubmitFinancialPhotos; the NC calls above are served) and `RA/*` (Index, Login, CheckAssessment, GetToken, SubmitSelfie, SubmitLocation): no MSME
accounts exist in ZED_SURVEILLANCE and remote surveillance uses meeting links. `SA/SaveCapturedPhoto` is called by the
web page `Remote/Index` and is served by the portal. Check the IIS logs of `/surveillancemobileapi` before go-live.

**Answered by the app source** (docs/mobile/MSME-APP.md): the Bronze surveillance app is a separate build
(`com.qci.zed.bronzesurveillance` 1.8, delivered as `ZED_MSME_Bronze`). It uses `/surveillancemobileapi/surveillance/*`
for the whole assessment and never fills `deviceInfo`, so keep `Mobile:RefuseMissingDevice = false` for it. It sends no
assessor id after login, and calls `SubmitFinancialAssistanceDetails` and `SubmitEsgChecklist` before `FinalSubmit`.
Its `msme/*` and `RA/*` calls are unreachable, since the login status carries no surveillance or remote flags (the
`msme/*` NC calls are served for the ZED MSME app, above).
`SurveillanceAppContractTests` replays its exact requests.

## Site assessor app 2.0 (redesigned app, Main and Surveillance)

The redesigned site assessor app (`mobile/apps/assessor`) signs in with the assessor ID and password only, shows a
dashboard of all the assessor's assessments and opens one unit at a time. Served by `SAController` (partial
`Controllers/SAController.App.cs`, models at the end of `Models/AssessorModels.cs`) on the Main and Surveillance mobile
hosts, and by `Zed.Portal/Features/AssessorApp/AssessorAppController.cs` on the Main and Surveillance portals; tests
`SaAppTests` (mobile) and `AssessorAppTests` (portal). **Nothing changes for the installed app**: `SA/Login` and every
`SA/Submit*` call keep their checks and formats; the writes stay the existing `SA/Submit*` calls. No new table or
column: the data comes from the legacy tables.

All answers are legacy JSON (`status` "1" / "0", `errorMessage`, plus `refId`, `token` always null). Dates are ISO text in
server time (`"2026-05-04T10:00:00"`), null when unknown.

### `SA/SignIn`

Request `{ "assessorId", "password", "version", "deviceInfo": { "deviceId", ... } }`. The checks of `SA/Login`, shared
code (`CheckSignInAsync`): version gate (`Mobile:CheckSaVersion`: `status "2"`, "Download new app from store."), the
per-assessor throttle (5 failures, 15 minutes), PasswordStore, the procedures' master-password block, and the Users row
of `SP_APP_SA_CHECK_LOGIN` (called with `ZedId = NULL`, so only its set 0 is filled) with RoleId 3, site verification,
active. Refusals carry `SA/Login`'s texts ("Invalid credetials.", "Too many failed attempts..."), with the fields below
null. `Sensitive` rate limit, login audit, device remembered. The `appToken` names **no unit**: every `SA/Submit*` call
checks the allotment of the unit it names against `saId` itself and compares only the user with the token, so the
existing calls work unchanged with it (tested under Enforce).

```json
{ "status": "1", "errorMessage": null, "refId": null, "token": null, "appToken": "h1....",
  "profile": { "assessorId", "name", "email", "mobile", "assessorType", "certificateNo", "sectorActivity",
               "agencyId", "agencyName", "agencyEmail", "agencyMobile", "desktopVerification": true, "siteVerification": true,
               "levels": [ { "code": "Silver", "name": "Silver", "mode": "Site" } ] },
  "counts": { "total", "upcoming", "ongoing", "submitted", "certified", "closed" },
  "assessments": [ "as SA/Assessments" ],
  "siteTourSections": [ { "id": "entrance", "no": 1, "title": "Unit Entrance & Signage", "hint", "min": 1, "max": 2, "uploaded": 0 } ] }
```

Profile: from the Users row (`UserName`, `Email`, `MobileNo`, `AssessorType` "Assessor" / "BronzeAssessor",
`CertificateNo`, `SectorActivity` (migration 0028), `CreatedBy` = the agency, whose `UserName` is `agencyName`). On
Surveillance `assessorType`, `certificateNo` and `sectorActivity` are always null (no such columns). `levels`: there is no
per-assessor level data; it lists the enabled site levels of `dbo.SectionTypes` (`AssessmentMode = 'Site'`; ZED-X only
once the Admin enables it), which every assessor who can sign in (site verification) assesses, plus Bronze (`"Desktop"`)
for a Bronze assessor; Silver and Gold when the level settings cannot be read.

### `SA/Assessments`, `SA/Assessment`, `SA/Notifications`, `SA/Reports`

Requests `{ "saId", "deviceInfo" }` (`SA/Assessment` also `"zedId"` and optional `"certificationType"`), with
`X-Zed-App-Token`. These are new calls that only the new app makes, so the token is **required whatever
`Mobile:AppTokens:Apps:SA` says** (`[DeviceBound(..., TokenRequired = true)]`; Monitor stays for the installed app): a
missing, invalid, expired, revoked or other assessor's token, or no `saId`, answers the usual
`{"status":"0","errorMessage":"Your sign-in has expired. Please sign in again."}` and is recorded (`MobileDeviceEvents`,
`Token...`). The device check follows `Mobile:DeviceBinding`. The Users row must still be an active site assessor
(RoleId 3, `SiteVerification`, `IsActive`), else the same refusal.

**`SA/Assessments`** answers `{ status, errorMessage, counts, assessments: [...] }`. The certifications whose
`MsmeCertifications.SiteAssessorId` or `CoAssessorId` is the assessor (two index-friendly look-ups joined by `UNION`;
varchar parameters), levels Silver, Gold, ZEDX, status 8 on, the unit's own rows (not the `_D` / `_R_` copies); open ones
(status up to 15) always, finished ones while their status date (else the SA date) is within 12 months; at most 500,
newest SA date first. (`AllotedCoAssessors` exists only in ZED_CONSULTANT; Main and Surveillance have one co-assessor
column, which the procedures use.)

```json
{ "zedId", "certificationType": "Gold", "levelName": "Gold | ZED-X", "enterpriseName", "unitName", "address",
  "district", "state", "pincode", "assessmentDate", "modeOfAssessment": "Onsite Assessment | Remote Assessment",
  "certificationStatus": 9, "statusDate", "stage", "statusLabel", "ncRound": 0, "ncAnswered": false,
  "openMeetingSubmitted": true, "canOpen": true, "role": "Lead | Co", "userType": 1,
  "team": [ { "assessorId", "name", "email", "mobile", "role": "Lead | Co", "userType": 1 } ],
  "spoc": { "name", "designation", "email", "phone", "source": "representative | owner | null" },
  "latitude", "longitude" }
```

| `certificationStatus` | `stage` / `statusLabel` |
|---|---|
| 8 (allotted; the lead allots the parameters) | `scheduled` / Scheduled |
| 9 to 12 | `inProgress` / In Progress once the open meeting is in (remote mode: the remote assessment joined, `JoinRoomStatus` 1), else `scheduled` |
| 13 (closing meeting done; the lead reviews and final-submits on the web) | `submitted` / Submitted |
| 14 (NC round `ncRound`; `ncAnswered` when `Nc{n}Status` is 2) | `ncRound` / "NC Round 2" or "NC Round 2 - Answered" |
| 15 (NCs closed or none; with the agency) | `underReview` / Under Review |
| 16 | `certified` / Certified |
| 17, 99, 100 | `rejected` / Rejected |
| anything else | `closed` / Closed |

`counts`: `upcoming` = scheduled, `ongoing` = inProgress, `submitted` = submitted + ncRound + underReview, `certified`,
`closed` = rejected + closed. `canOpen`: status 8 to 12, what `SA/Login` and `SA/Assessment` open. Unit fields: `Msme`
(`PAddress`, `PDistrictName`, `PStateName`, `PPin`, `PUnitName`, `OwnerName`, `MobileNo`) and `MsmeBasicInformation`
(`EnterpriseName`, `EmailId`), the columns `SA/Login` reads. **SPOC**: the data has no unit contact person; `name` and
`designation` are the representative the MSME named in the remote assessment app (`MsmeSelfies`), else `name` is the
Udyam owner and `designation` null; `email` / `phone` are the unit's registered ones. **Location**: the MSME's own
geo-location (`MsmeLocations`, remote assessment app), else where the lead held the open meeting (`Meetings`); often null
for onsite units before the open meeting. Not given (no data): a progress percentage, an SA end date.

**`SA/Assessment`** answers exactly what `SA/Login` answers for that unit (same `AssessmentDetails` shape and
checkpoints, shared code `UnitAnswerAsync`), without `appToken`, with its refusals: "Site Assessment data not yet
allocated for the ZEDID: ..." (not the unit's lead or co-assessor) and "SA Closing Meeting Submitted, hence SA is deemed
completed for the ZEDID: ..." (status 13 on). It runs `SP_APP_SA_CHECK_LOGIN` with a password that matches nothing (set 0
stays empty; the unit's sets do not depend on it). The procedure itself picks the unit's open certification
(`SiteAssessorId` set, `SaCertificateNo` empty), as at login; `certificationType`, when sent, must be that one, else "not
yet allocated".

**`SA/Notifications`** answers `{ status, errorMessage, notifications: [ { "id", "type", "title", "text", "zedId",
"certificationType", "enterpriseName", "date" } ] }`, newest first, at most 100, read-only (no table; the app keeps the
read state by `id`, which is stable). From `MsmeHistory` of the last 30 days, the assessor's units only, the newest row of
each kind per unit: `allotted` (`ScheduledOn`, "New assessment assigned"), `ncRaised` (`Nc{n}Raised`), `certified`
(`GetCertified`; or status 16 with a status date in the window), `sentBack` ("Agency Send back to Assessor", "MasterAdmin
Send back to Assessor from Rejection"), `rejected` (the NC rejections). From the units' state: `reminder` (status 8 / 9 not
started, SA date today or tomorrow; dated now) and `ncAnswered` (status 14, `Nc{n}Status` 2: the lead reviews the answers
on the web, Remote / Onsite Assessment; dated by `Nc{n}Submitted`). Ids: `h{MsmeHistory.Id}`,
`r-{zedId}-{level}-{yyyyMMdd}`, `nc-{zedId}-{level}-{n}`, `c-{zedId}-{level}`.

**`SA/Reports`** answers `{ status, errorMessage, reports: [ { "zedId", "baseZedId", "certificationType", "levelName",
"enterpriseName", "district", "state", "assessmentDate", "certificationStatus", "statusDate", "stage", "statusLabel",
"role", "team", "reportAvailable", "reportPath", "reportLinkPath" } ] }`: every record from the closing meeting (status 13) on, including
rejected / reset copies (`zedId` `ZEDMSME000123_D_45`, `baseZedId` the unit), at most 200, newest first.
`reportAvailable` when the portal draws the report (certified 16 or rejected 99, as the staff download); `reportPath` =
`SA/AppReport?zedId=...&certificationType=...`, relative to the portal, else null; `reportLinkPath` (2026-11-15) =
`SA/AppReportLink?zedId=...&certificationType=...` (below), else null. (2026-12-03: assessors are not shown the report,
so `reportAvailable` is always false and both paths null.)

**`SA/Reports` in pages** (2026-12-03, an assessor may have 100+ assessments). Optional request fields:

| Field | Meaning |
|---|---|
| `page` | 1-based page. **Absent: the answer above, unchanged** (every record, at most 200, no counts): the installed apps send none. |
| `pageSize` | Rows per page, 20 when absent, kept between 1 and 50. |
| `search` | Part of the ZED ID (the record's, so `_` of a copy matches as text), the enterprise name (`MsmeBasicInformation` or `Msme`) or the unit name (`Msme.PUnitName`); trimmed, at most 100 characters, LIKE wildcards taken as text. |
| `level` | A level code (`Silver`, `Gold`, `ZEDX`, an Admin level); absent or `"All"`: every level. |
| `period` | `thisMonth` (from the 1st), `last3Months`, `last12Months` (from today 3 / 12 months back), `all` (default). |
| `fromDate` | `yyyy-MM-dd`: from this date on, instead of `period` (anything else is ignored). |

With `page` the filters and paging are done in SQL (`SaAppData.ReportsPageSql`: `OFFSET` / `FETCH`, ordered by the
report's date, i.e. `ISNULL(AssessmentDate, CertificationStatusDate)`, newest first, then ZED ID; the period compares the
same date) and the answer adds:

```json
{ "status": "1", "reports": [ ... at most pageSize ... ],
  "total": 134, "allTotal": 151, "page": 1, "pageSize": 20,
  "levelCounts": [ { "code": "Silver", "name": "Silver", "count": 80 }, { "code": "Gold", "name": "Gold", "count": 54 } ],
  "monthCounts": [ { "month": "2026-12", "count": 12 }, { "month": "2026-11", "count": 17 } ] }
```

`total`: the records matching search, period and level (all pages); `allTotal`: every record of the assessor, whatever
the filters; `levelCounts`: per level of the assessor's records (levels in the registry's order, a level with no match
listed with 0), counted over search and period but **not** the level filter (the app's tiles and chips); `monthCounts`:
per `yyyy-MM` of the report's date (newest first, `null` for a record without a date), over every filter, months
without a match left out. One grouped query gives all the counts (`SaAppData.ReportsCountsSql`), a second the page. Without
`page` these fields are `null`.

The app (ZED SA, Reports tab) asks 20 at a time: summary tiles and level chips from `levelCounts`, a search sent 400 ms
after the last key, period chips, the list in month sections (`monthCounts` for the headings), "Showing n of total" with
"Load 20 more" and loading at the end of the list; pull to refresh asks page 1 again. It keeps the unfiltered first page
and its counts per assessor (`sa.reports.<saId>`) for offline use, where it filters that page on the phone and loads no
more. An answer without `total` (an older server) is taken as the whole list and filtered on the phone.

### Report PDF (portal)

`GET {portal}/SA/AppReport?zedId=ZEDMSME000004&certificationType=Gold` with `X-Zed-App-Token`. `{portal}` is the
deployment's portal address (Main `https://<host>/`, Surveillance the surveillance portal under its `Portal:PathBase`).
The token must be a genuine, unexpired, unrevoked `SA` token of this deployment (else HTTP 401) and its assessor the
record's lead or co-assessor; another assessor's record, Bronze, an unknown level or a record without a report answer 404.
The PDF is the staff download's (`CertificationDownloads.ReportAsync`, `application/pdf`, legacy file name). `Sensitive`
rate limit (HTTP 429 beyond 10 a minute per address). The portal needs the mobile host's `Mobile:AppTokenKey`.

2026-11-15: the report is a page of the portal. `GET {portal}/SA/AppReportLink?zedId=…&certificationType=…` (same token and
rules) answers `{ "status": "1", "url" }`: the page address with a token signed for 10 minutes (bound to the record, the
kind and the level), which the app opens in the browser instead of downloading the PDF; `{ "status": "0" }` before the report.

### Forgot password (portal)

`POST {portal}/SA/AppForgotPassword` with `{ "assessorId": "ZEDAS009" }` or `{ "email": "..." }` always answers
`{"status":"1","errorMessage":"If the Assessor ID or e-mail address belongs to an active assessor account, a link to set a
new password has been sent to its registered e-mail address."}`, before any look-up (background work), so neither the
answer nor its timing tells whether the account exists. `{"status":"0","errorMessage":"Please enter your Assessor ID or
registered e-mail address."}` for empty (or over-long) input; "Password reset is not available on this portal..." when
`StaffPasswordReset:Enabled` is off. It is the web's "Forgot password?" (`StaffPasswordResets.RequestAsync`): the same mail
("ZED Password Reset - {UserId}") and link (`{Portal:PublicBaseUrl}/reset-password#token=...`), the same rules (blocked,
excluded roles, no e-mail address, Surveillance accounts whose password main holds get main's hint), limited to RoleId 3;
by e-mail, each active assessor (up to 5) with that `Users.Email`. No captcha (the app cannot show the web's): the
`Sensitive` limit (10 a minute per address) and `StaffPasswordReset:MaxRequestsPerHour` per account (3) apply.

### Site tour sections

The Admin decides the sections on the main portal (Administration → Site Tour Sections, per system: Main and
Surveillance, and Consultancy for the consultant app, below; `api/staff/settings/site-tour-sections`, GET / PUT the whole list / DELETE back to the standard ten). Each
section has a key (`id`, never changed), a name, what to capture (`hint`), a minimum and a maximum of photos (0–50, max at
least 1), the certification levels and NIC 2-digit sectors it is asked of (none = all) and whether it is in use. Stored as
JSON in `dbo.V4Settings` (key `SiteTour.Sections`, migration 0011; no new table); without a saved list the ten standard
sections of the redesigned app (19 photos at least, 30 at most) — `Zed.Core.Assessment.SiteTourSections`.

- `SA/Login` and `SA/Assessment` answer the unit's sections (in use, its level, its NIC sector as App Forms reads it) as
  `siteTourSections: [{ id, no, title, hint, min, max, uploaded }]`; `uploaded` counts the team's site tour photos stored
  so far (`SaPhotos`, PhotoType `SiteTour`, distinct PhotoId) by the section name in `SaPhotos.Name`. Older apps ignore it.
  `SA/SignIn` (no unit) answers every section in use with `uploaded` 0.
- `SA/SubmitSiteTour` (request otherwise unchanged): each photo may carry `"section"`: its key, its name (any case) or its
  number in the unit's list; `"comment"` stays the plain remark. The name stored (`SaPhotos.Name`, which the web's site
  review and remote assessment pages show under the photo) is `"3. Production / Machine Shop - CNC line"` (no remark:
  `"3. Production / Machine Shop"`), cut to 200 characters (`varchar(200)`). A section the unit does not have refuses the
  call before anything is stored: `{"status":"0","errorMessage":"Unknown site tour section. Please update the ZED SA
  app."}`. A section over its maximum (the team's stored photos and the call's, a photo sent again counted once) refuses
  the call: `Site Tour: "Unit Entrance & Signage" takes at most 2 photos. Please remove the extra photos.` Without
  `section` (the installed app) the comment is stored as before and counts for no section.
- 2026-11-28: `SA/SubmitSiteTour` also takes `"siteTour": [{ "photoId", "section" }]`, the whole tour the phone submits
  (every chunk of three carries it). The lead assessor's site tour is refused before anything is stored unless every
  section reaches its minimum with the team's stored photos (those not in the list) and the list's:
  `Site Tour cannot be submitted yet: every section needs its photos. Please capture: "Production / Machine Shop" (2 of 3
  photos), "Utilities" (0 of 2 photos).` A lead's call without `siteTour` (an older app): `Please update the ZED SA app to
  submit the site tour.` The co-assessor's photos join the team's tour without that rule (the maximum still applies). The
  app stops the Site Tour sync with the same list first (`app.assessor.siteTour.missing` / `missingSection`).
- `SA/SubmitEndAssessment` of the lead (the closing meeting) is refused until every section of the unit has its minimum:
  `Site Tour: "Production / Machine Shop" needs at least 3 photos (2 uploaded). Please capture and sync them before the
  closing meeting.` Photos are counted by section name, so a section the Admin moves keeps its photos; a renamed section
  starts again. The co-assessor's final submit does not check it. When the redesigned app is released, raise
  `Mobile:SaVersion` so the installed app (which cannot file photos under sections) is asked to update.

Long names: a photo name over 200 characters without a section (a comment over 200) makes `SP_APP_SA_SAVE_PHOTOS` fail
with "String or binary data would be truncated" (checked on SQL Server with the `DynamicPhotoList2` type and the app's
SqlClient call): the call answers `status "0"` ("An error has occurred, please try again later."), the photo files are
already on disk and no `SaPhotos` row is written. This is unchanged from before; with a section the server cuts the name.

### Configuration on the test server

- `Mobile:AppTokenKey` (Common) on the Main and Surveillance mobile hosts **and** portals (the report download reads the
  token on the portal). Without it the mobile reads still work (Data Protection), but `SA/AppReport` answers 401.
- Migration 0040 (session stamp) for revocation; 0028 for `sectorActivity` and the level list (optional).
- `Mobile:AppTokens:Apps:SA` may stay Monitor for the installed app; the new reads require the token anyway.

## Consultant app, redesigned (Consultancy)

The redesigned consultant app (`mobile/apps/consultant`, `com.qci.zed.consultancy`) works like the site assessor app 2.0
above: sign-in with the consultant ID and password only, a dashboard of all the consultant's handholding cases, one unit
opened at a time. Served on the Consultancy mobile host (`/consultancymobileapi`, ZED_CONSULTANT) by
`ConsultancySAController` (partial `Controllers/Consultancy/ConsultancySAController.App.cs`, `ConsultancyAppData`; models at
the end of `Models/ConsultancyModels.cs`) and on the Consultancy portal by
`Zed.Portal/Features/Consultancy/ConsultantApp/ConsultantAppController.cs`; tests `ConsultancyAppDashboardTests` (mobile)
and `ConsultantAppTests` (Zed.Consultancy.Api.Tests). **Nothing changes for the installed app**: `SA/Login` and every
`SA/Submit*` call keep their checks and formats (`SA/Login` now also answers `companyProfile.sectorId` and
`siteTourSections`, which older apps ignore). No new table or column. Unlike the site assessor app there is **no one-phone
rule**. Same JSON conventions as the SA app 2.0 (legacy `status` / `errorMessage`, ISO dates in server time).

### `SA/SignIn`

Request `{ "assessorId", "password", "version", "deviceInfo" }` (`assessorId` = the consultant ID). The checks of
`SA/Login`, shared code (`CheckSignInAsync`): version gate (`Mobile:CheckSaVersion` / `Mobile:SaVersion`, status "2"),
the throttle (5 failures, 15 minutes), PasswordStore and the master-password block, `SP_APP_SA_CHECK_LOGIN_V2` with
`ZedId = NULL` and its own refusal texts ("Invalid Credentials. Please check"). Without a unit the procedure ends, for a
valid account, in its "not yet allocated" branch; the Users row it would have answered is then read as it selects it
(`SignInUserSql`: RoleId 3, the password sent, active, site or financial verification) and must pass PasswordStore and
RoleId 3. An account that is a technology upgradation verifier only (DFO, no site verification) is refused: "Technology
upgradation verifiers sign in with the unit's ZED ID." (they keep using `SA/Login`). `Sensitive` rate limit, login audit,
device remembered (app key `SA`), app token without a unit.

```json
{ "status": "1", "errorMessage": null, "appToken": "h1....",
  "profile": { "assessorId", "name", "email", "mobile", "agencyId", "agencyName", "agencyEmail", "agencyMobile" },
  "counts": { "total", "upcoming", "ongoing", "submitted", "completed", "closed" },
  "assessments": [ "as SA/Assessments" ],
  "siteTourSections": [ { "id", "no", "title", "hint", "min", "max", "uploaded": 0 } ] }
```

`agency*` is the consultant's Consultant Organisation: `Users.CreatedBy` (a CO creates its consultants, SP_INSERT_USER from
the CO's sign-in) and that CO's own Users row (`UserName`, `Email`, `MobileNo`).

### `SA/Assessments`, `SA/Assessment`, `SA/Notifications`, `SA/Reports`

Requests `{ "saId", "deviceInfo" }` (`SA/Assessment` also `"zedId"`, optional `"certificationType"`) with `X-Zed-App-Token`,
**required whatever `Mobile:AppTokens:Apps:SA` says**; the Users row must still be an active consultant (RoleId 3,
`SiteVerification`, `IsActive`), else `{"status":"0","errorMessage":"Your sign-in has expired. Please sign in again."}`.

**`SA/Assessments`** answers `{ status, errorMessage, counts, assessments: [...] }`. ZED_CONSULTANT keeps one
`MsmeCertifications` row per milestone (`NcCount` 1 to 3). The rows the consultant is on (lead `SiteAssessorId`, or
co-consultant in `AllotedCoAssessors` of that milestone: two index-friendly look-ups joined by `UNION`), levels
Bronze/Silver/Gold, not the `_` copies, status 8 on; open ones always, finished ones (above 15) while their status date
(else the visit date) is within 12 months. One case per unit and level: the latest milestone the consultant is on.

```json
{ "zedId", "certificationType": "Silver", "levelName", "enterpriseName", "unitName", "address", "district", "state", "pincode",
  "assessmentDate": "the milestone visit date", "certificationStatus": 9, "statusDate", "stage", "statusLabel",
  "openMeetingSubmitted": true, "canOpen": true, "role": "Lead | Co", "userType": 1,
  "team": [ { "assessorId", "name", "email", "mobile", "role": "Lead | Co", "userType": 1 } ],
  "spoc": { "name", "designation", "email", "phone", "source": "representative | owner | null" },
  "latitude", "longitude",
  "milestone": 2,
  "milestones": [ { "no": 1, "status": "done", "label": "Baseline Diagnostic & Action Plan" },
                  { "no": 2, "status": "current", "label": "Progress Review 1" },
                  { "no": 3, "status": "locked", "label": "Progress Review 2" } ] }
```

| `certificationStatus` (the milestone row) | `stage` / `statusLabel` |
|---|---|
| 8 (allotted to the CO) | `scheduled` / Scheduled |
| 9 (consultants allotted) | `inProgress` / In Progress once the milestone's open meeting is in (`Meetings`, NcCount), else `scheduled` |
| 13 (closing meeting done; the lead final-submits on the web) | `submitted` / Submitted; `sentBack` / Sent Back when the CO sent it back (`SendBackStatus` 1) |
| 15 (with the Consultant Organisation) | `underReview` / Under Review |
| 16 (completed by the CO), 100 (accepted by the MSME) | `completed` / Completed, Accepted |
| 99 | `rejected` / Rejected |
| anything else | `closed` / Closed |

`counts`: `upcoming` = scheduled, `ongoing` = inProgress + sentBack, `submitted` = submitted + underReview, `completed`,
`closed` = rejected + closed. `canOpen`: the unit's latest milestone at status 8 or 9 (what `SA/Login` opens).
`milestones`: from the unit's milestone rows, `done` (completed / accepted, or a later milestone exists), `current` (the
latest, not done), `locked` (no row yet: the MSME has not paid for it). The technology upgradation ("milestone 4" of the
installed app) is the DFO's and is not listed. Team: the milestone's lead and co-consultants (`AllotedCoAssessors`, Users).
SPOC and location as in the SA app 2.0 (`MsmeSelfies`, `MsmeLocations`, the open meeting; usually null here).

**`SA/Assessment`** answers exactly what `SA/Login` answers for that unit (same `AssessmentDetails`, shared code
`UnitAnswerAsync`), without `appToken`, with its refusals: `SP_APP_SA_CHECK_LOGIN_V2`'s unit branch (`OpenUnitSql`, the
co-consultant matched exactly as database fix 05): "Handholding Closing Meeting Submitted for the ZEDID: …" when the unit
is past status 9, "Handholding Consultant not yet allocated for the ZEDID: …" otherwise; then
`SP_APP_SA_CONSULTANCY_CHECK_LOGIN` (its sets are the V2 sets 1 to 9; it does not read the password, which is sent as
`V4!REFUSED`) and the exact allotment check. A `certificationType` that is not the unit's open level is "not yet
allocated". Like `SA/Login`, it records the app sign-in (`V4AppSessions`).

**`SA/Notifications`** answers `{ status, errorMessage, notifications: [ { "id", "type", "title", "text", "zedId",
"certificationType", "enterpriseName", "date" } ] }`, newest first, at most 100. From `MsmeHistory` of the last 30 days
(the consultant's units, the newest row of each kind per unit, level and milestone): `allotted` (`ScheduledOn`, "New
handholding case assigned", with the visit date), `completed` (`Completed`, SP_MONITORING_RA_FINAL_SUBMIT: "Milestone 2
completed"), `sentBack` (`CO Send back to Consultant`). From the cases: `reminder` (a milestone visit today or tomorrow not
started; dated now) and `accepted` (status 100 with a status date in the window). Ids `h{MsmeHistory.Id}`,
`r-{zedId}-{level}-{milestone}-{yyyyMMdd}`, `a-{zedId}-{level}-{milestone}`.

**`SA/Reports`** answers `{ status, errorMessage, reports: [ { "zedId", "certificationType", "levelName", "milestone",
"milestoneLabel", "enterpriseName", "district", "state", "assessmentDate", "certificationStatus", "statusDate", "stage",
"statusLabel", "role", "team", "reportAvailable", "reportPath", "reportLinkPath" } ] }`: every milestone of the consultant from the closing
meeting (status 13) on, at most 300, newest first. `reportAvailable` for Silver / Gold milestones completed, accepted or
rejected; `reportPath` = `SA/AppReport?zedId=...&certificationType=...&milestone=n`, relative to the **consultancy portal**.

### Milestone report and forgot password (consultancy portal)

- `GET {consultancy portal}/SA/AppReport?zedId=…&certificationType=Silver|Gold&milestone=1..3` (milestone optional: the
  current one) with `X-Zed-App-Token`: a genuine, unexpired `SA` token of this deployment (else 401), its consultant the
  lead or a co-consultant **of that milestone** (else 404). The PDF is the MSME's download (`MilestoneDownloads`): the
  current milestone drawn from `SP_REPORT_GET_DETAILS` once completed (16), accepted (100) or rejected (99) and stored under
  its legacy name; an earlier milestone from the file stored when it was completed (404 when it was never stored). Bronze,
  milestone 4, a bad id: 404. `Sensitive` rate limit. 2026-11-15: a completed milestone's report is no longer stored (it is a
  page); only the files stored before, and a rejected milestone's `_Reject_Report.pdf`, are files.
- `GET {consultancy portal}/SA/AppReportLink?zedId=…&certificationType=…&milestone=n` (2026-11-15, same token and rules):
  `{ "status": "1", "url" }`, the milestone report page signed for 10 minutes (opened in the browser), or
  `{ "status": "1", "stored": true }` for an earlier milestone stored as a PDF (the app then downloads it with `SA/AppReport`).
- `POST {consultancy portal}/SA/AppForgotPassword` with `{ "assessorId" }` or `{ "email" }`: the Consultancy portal's staff
  "Forgot password?" (`StaffPasswordResets`, mail "ZED Password Reset - {UserId}", link to this portal's
  `/reset-password`) limited to RoleId 3 (the app's accounts), by e-mail each active RoleId 3 account (up to 5) with that
  address. Always `{"status":"1","errorMessage":"If the Consultant ID or e-mail address belongs to an active consultant
  account, a link to set a new password has been sent to its registered e-mail address."}` before any look-up; "Please
  enter your Consultant ID or registered e-mail address." for empty input; `Sensitive` limit and 3 links an hour per account.

### Site tour sections (Consultancy)

Admin → Site Tour Sections now has the Consultancy portal in its switch (main portal; `SITE_TOUR_PORTALS`), stored in
ZED_CONSULTANT's `V4Settings` (`SiteTour.Sections`, migration 0011); the levels offered are Silver and Gold. Only milestone
1 has a site tour:
- `SA/Login` / `SA/Assessment` of milestone 1 answer the unit's sections (level, NIC sector from `Msme.TwoDigitActivity`)
  as `siteTourSections: [{ id, no, title, hint, min, max, uploaded }]`; `uploaded` counts the team's site tour photos of the
  current milestone as `SA/SubmitSiteTour` stores them (`SaPhotos`, PhotoType `SiteTour`, `NcCount` = the current
  milestone, distinct PhotoId, by the section name). Other milestones and the DFO answer `[]`. `SA/SignIn` answers every
  section in use with `uploaded` 0.
- `SA/SubmitSiteTour` takes `"section"` (key, name or number) per photo, stores `"3. Production / Machine Shop - remark"`
  (200 characters) and refuses an unknown section or one over its maximum with the SA app's texts ("Unknown site tour
  section. Please update the ZED SA app.", `Site Tour: "…" takes at most 2 photos. Please remove the extra photos.`).
  2026-11-28: with `siteTour` (the whole tour, as on Main) the lead consultant's site tour of milestone 1 is refused unless
  every section reaches its minimum (`Site Tour cannot be submitted yet: …`); without it: `Please update the ZED Consultant
  app to submit the site tour.` The co-consultant and milestones 2 and 3 are not held to it.
- `SA/SubmitEndAssessment` of the lead (closing meeting) when the current milestone is 1 is refused until every section has
  its minimum (`Site Tour: "…" needs at least 3 photos (2 uploaded). Please capture and sync them before the closing
  meeting.`); the co-consultant's final submit and milestones 2 and 3 are not checked.
- `companyProfile.sectorId` / `sectorName`: the NIC code and its `dbo.Sectors` name, as on the SA app.

### Configuration on the test server

- `Mobile:AppTokenKey` on the Consultancy mobile host **and** the Consultancy portal (the report reads the token there).
- Migration 0011 on ZED_CONSULTANT (V4Settings) for the Admin's sections (without it, the ten standard sections); 0001 and
  0040 as for the installed app. `StaffPasswordReset:Enabled` on the Consultancy portal for forgot password.
- `Mobile:CheckSaVersion` / `Mobile:SaVersion` of the Consultancy mobile host gate both `SA/Login` and `SA/SignIn`: raise
  it when the redesigned app is released (the installed app cannot file photos under sections).

## v2: token-based API (for the next app release)

Design, for the app vendor. Not built yet. The v1 addresses now have the app sign-in token above, which the rebuilt
apps send; v2 remains the design for short-lived access tokens with refresh.

- **Base address** `/v2/`, JSON in camelCase, errors as RFC 7807 problem details. Uploads are
  multipart only (no base64 in JSON), with per-type size and extension limits.
- **Sign-in**: `POST /v2/auth/login {userName, password, deviceInfo}` returns
  `{accessToken, expiresIn, refreshToken, user}`.
  - Access token: random 256-bit value, 15 minutes, sent as `Authorization: Bearer`.
  - Refresh token: 30 days, bound to the device id, single use (each refresh returns a new one;
    reusing an old one revokes the whole session).
  - Both are stored hashed (SHA-256) in a `MobileSessions` table, so sessions can be listed and
    revoked; a password change or reset revokes all of the user's sessions.
  - OTP step-up for assessor apps on a new device (SMS to the registered mobile number).
- **Identity**: every v2 action takes the user from the token. `zedId`, `userName`, `saId` and
  `assessorId` in a request are ignored; an assessor's access to a unit is checked against the
  allotment on every call.
- **Same functions as v1**, under `/v2/msme/...`, `/v2/sa/...`, `/v2/ra/...`, with the same data
  so the app's screens do not change, and server-generated file names.
- **Passwords**: v2 login is where hashed passwords are introduced (SECURITY-FINDINGS #2): verify
  against the plain column once, then store a hash.
- **Retiring v1**: once most installs run the v2 app, set `Mobile:CheckMsmeVersion` so old
  versions are told to update, then switch v1 off.
