# App texts (Admin → Texts)

New in V4: the disclaimers, instructions, undertakings, pledges and confirmation texts of the mobile apps can be
changed by the Admin under **Admin → Texts** on the portal of the same system (tab "Mobile app"). The standard wording
is the legacy app's own (`backend/src/Zed.Core/Content/ContentCatalogue.Apps.cs`); keys never change.

## Endpoint

`Content/Texts` on the mobile host (GET or POST, no body, anonymous), for example `/mobileapi/Content/Texts` (Main),
`/surveillancemobileapi/Content/Texts` (Surveillance), the consultancy mobile API for the Consultant app.

```json
{ "status": "1", "texts": [ { "key": "app.msme.registration.pledge", "enabled": true, "html": "<p>We undertake …</p>" } ] }
```

- Only the App texts of the host's system are returned (the web texts are served by the portal's `api/content`).
- `enabled: false`: the Admin switched the text off; the app does not show it (for a checkbox: no label text, the app
  decides whether the checkbox stays).
- `html` is the Admin's text, or the standard one. It is simple HTML (`<p>`, `<br>`, `<ol>`/`<ul>`/`<li>`, `<b>`,
  `<a href>`); render it with `Html.fromHtml` (or the React Native equivalent). A short text (checkbox label, alert) is
  plain text without a paragraph.
- `{{Field}}` placeholders are filled in by the app, HTML-encoded (`&`, `<`, `>`, `"`, `'`); an unknown field becomes
  empty. The Admin can only use the fields listed below.
- The apps load the texts at start (and after login), **keep the last answer for offline use**, and fall back to their
  built-in wording when there is no answer yet, a key is missing, or the call fails.

## MSME app (`ZED_MSME_Bronze`, package `com.qci.zedmsme`)

Paths: `DNT` = `app/src/main/res/values/donottranslate.xml`, `strings.xml` = `app/src/main/res/values/strings.xml`,
Kotlin files under `app/src/main/java/com/qci/zedmsme/`. Systems: Main = the store MSME app on the main mobile host;
Surveillance = the Bronze surveillance build (`com.qci.zed.bronzesurveillance`) on the surveillance host, for the
screens that build shows (registration, My Documents and the Incentives menu are hidden there, the compliance step is
switched off; docs/mobile/MSME-APP.md).

| Key | Name | Legacy app | Fields | Systems |
|---|---|---|---|---|
| `app.msme.certification.payment.disclaimer` | Certification payment: disclaimer | DNT:265–272 `disclaimer_paragraph` + `disclaimer_points`; `PaymentDisclaimerFragment` | | Main, Surveillance |
| `app.msme.certification.payment.instructions` | Certification payment: instructions | DNT:274–280 `payment_instructions`; `PaymentInstructionsFragment` | | Main, Surveillance |
| `app.msme.payment.joiningReward.note` | Payment: joining reward note | DNT:168 `applicable_only_on_one_certification…`; `fragment_payment_details.xml` | | Main, Surveillance |
| `app.msme.payment.joiningReward.bronzeNote` | Payment: joining reward note (Bronze; until 2026-12-29 the balance of Rs. 2000) | DNT:169–171 `reward_additional_hint`; shown for a Bronze payment only (`PaymentDetailsFragment.kt:254`) | | Main, Surveillance |
| `app.msme.payment.success` | Payment: success message | DNT:288 `payment_success_message` (the app replaced `__`); `PaymentResultFragment.kt:73` | `{{Certification}}` (Bronze, Silver, Gold) | Main, Surveillance |
| `app.msme.payment.failure` | Payment: failure message | DNT:289 `payment_failure_message`; `PaymentResultFragment.kt:87` | | Main, Surveillance |
| `app.msme.schemes.fa.disclaimer` | Financial Assistance: disclaimer | DNT:300–316 `fin_disclaimer_points`; `FinAssistanceDisclaimerFragment` | | Main |
| `app.msme.schemes.fa.instructions` | Financial Assistance: instructions | DNT:318–326 `fin_instructions`; `FinAssistanceInstructionsFragment` | | Main |
| `app.msme.schemes.fa.accountDeclaration.checkbox` | Financial Assistance: account details declaration (checkbox) | DNT:351 `account_details_confirmation`; `fragment_finassistance_details.xml` | | Main |
| `app.msme.login.newUserEligibility` | Login: new user eligibility | DNT:119 `registration_text`; `fragment_login.xml` | | Main |
| `app.msme.registration.welcome` | Registration: before you start | DNT:123–129 `to_proceed`, `point_one`…`point_four`, `registration_link`; `MsmeRegistrationFragment` | | Main |
| `app.msme.registration.validatedNote` | Registration: details validated note | DNT:132 `details_validated`; `fragment_unit_activity.xml` | | Main |
| `app.msme.registration.confirm.checkbox` | Registration: confirm the details (checkbox) | DNT:196 `registration_info_confirmation_text`; `fragment_registration_summary.xml` | | Main |
| `app.msme.registration.pledge` | Registration: ZED pledge | DNT:142 `pledge_text`; `PledgeFragment` (the legacy "our plant" is "our planet", as on the web and the certificate) | | Main |
| `app.msme.registration.emailNote` | Registration: e-mail note | DNT:149 `your_zed_id_password_and_other_details…`; `fragment_registration_email.xml` | | Main |
| `app.msme.registration.otpSent` | Registration: e-mail OTP sent | `fragments/registration/VerifyEmailOtpDialogFragment.kt:48` (built in code) | `{{Email}}` | Main |
| `app.msme.registration.contact.title` | Registration: contact person: heading | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.nameLabel` | Registration: contact person: name label | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.designationLabel` | Registration: contact person: designation label | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.mobileLabel` | Registration: contact person: mobile label | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.emailLabel` | Registration: contact person: e-mail label | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.confirmEmailLabel` | Registration: contact person: confirm e-mail label | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.nameRequired` | Registration: contact person: name missing | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.designationRequired` | Registration: contact person: designation missing | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.contact.summaryTitle` | Registration: contact person: summary heading | V4 2026-12-03 (Contact person details on the e-mail screen; `RegistrationScreen` ContactDialog / Summary) | | Main |
| `app.msme.registration.success` | Registration: success | DNT:150–156 `congrats_now_you_can_avail`, `registration_success_point_one`…`five`, `what_next`; `RegistrationSuccessFragment` | | Main |
| `app.msme.dashboard.certificationSteps` | Dashboard: ZED certification steps | DNT:202–212 `step_1_label`…`step_5_value`; `DashboardActivity.kt:219` | | Main, Surveillance |
| `app.msme.dashboard.levelInfo.bronze` | My Certifications: Bronze level information | DNT:217–218; `MyCertificationsFragment.kt:196` | | Main, Surveillance |
| `app.msme.dashboard.levelInfo.silver` | My Certifications: Silver level information | DNT:219–220; `MyCertificationsFragment.kt:201` | | Main, Surveillance |
| `app.msme.dashboard.levelInfo.gold` | My Certifications: Gold level information | DNT:221–222; `MyCertificationsFragment.kt:206` | | Main, Surveillance |
| `app.msme.dashboard.info.myCertifications` | Dashboard: My Certifications information | DNT:364 `my_certifications_info`; `DashboardActivity.kt:75` | | Main |
| `app.msme.dashboard.info.myIncentives` | Dashboard: My Incentives information | DNT:365 `my_incentives_info`; `DashboardActivity.kt:84` | | Main |
| `app.msme.incentives.joiningReward.availInfo` | My Incentives: how to avail the joining reward | DNT:245 `joining_reward_avail_info`; `MyIncentivesFragment.kt:245` | | Main |
| `app.msme.assessment.complianceUndertaking` | Assessment: undertaking of compliances | strings.xml:2–3 `compliance_text` (the heading strings.xml:14 `undertaking_of_compliances` stays in the app); `fragment_compliance.xml` | | Main |
| `app.msme.assessment.requirementsAccepted.checkbox` | Assessment: certification requirements read (checkbox) | DNT:21 `certification_req_check_text`; `fragment_certification_requirements.xml` | | Main, Surveillance |
| `app.msme.evidences.finalSubmit.confirm` | Evidences: final submit confirmation | DNT:89 `final_submit_confirmation_text`; `activity_evidences.xml` | | Main, Surveillance |
| `app.msme.evidences.facilitator.question` | Evidences: ZED Facilitator question | V4 2026-11-08 (Documents Upload, before Final Submit; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.facilitator.title` | Evidences: final submit card heading | V4 2026-12-20 ("Before you submit" card; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.facilitator.help` | Evidences: ZED Facilitator question help | V4 2026-12-20 ("Before you submit" card; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.facilitator.yes` | Evidences: ZED Facilitator answer Yes | V4 2026-12-20 ("Before you submit" card; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.facilitator.no` | Evidences: ZED Facilitator answer No | V4 2026-12-20 ("Before you submit" card; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.facilitator.autoAllotNote` | Evidences: agency allotted automatically (answer No) | V4 2026-12-20 ("Before you submit" card; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.agency.label` | Evidences: assessment agency label | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.count` | Evidences: number of agencies | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | `{{Count}}` | Main |
| `app.msme.evidences.agency.countOne` | Evidences: number of agencies (one) | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.search` | Evidences: agency search box hint | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.chosen` | Evidences: chosen agency line | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`; the name is shown bold) | `{{Name}}`, `{{Code}}` | Main |
| `app.msme.evidences.agency.loading` | Evidences: agencies loading | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.retry` | Evidences: agencies try again | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.none` | Evidences: no agency can take the application | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.noMatch` | Evidences: no agency matches the search | V4 2026-12-20 (agency list for Yes; `src/components/AgencyPicker.tsx`) | | Main |
| `app.msme.evidences.agency.offline` | Evidences: agencies need the internet | V4 2026-12-20 (agency list for Yes; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.evidences.agency.loadFailed` | Evidences: agencies could not be loaded | V4 2026-12-20 (agency list for Yes; `src/screens/EvidencesScreen.tsx`) | | Main |
| `app.msme.certification.readOnly` | Certification: read-only message | DNT:374 `certification_read_only_message`; `CertificationOptionsFragment.kt:79, :82` | | Main, Surveillance |
| `app.msme.nc.whatIsNc` | Non-conformances: what is a non-conformance | DNT:231 `nc_text`; `NonConformancesActivity.kt:138` | | Main, Surveillance |
| `app.msme.nc.help.heading` | NC help: heading | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.purposeLabel` | NC help: purpose label | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.videoButton` | NC help: watch requirement video button | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.answerNo` | NC help: answer No | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.answerPartial` | NC help: answer Partial | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.remarkLabel` | NC help: assessor's remark label | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.whatToDoLabel` | NC help: what to do label | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.templateLabel` | NC help: suggested template label (one) | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.templatesLabel` | NC help: suggested templates label (several) | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.downloadButton` | NC help: template download button | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.downloadOffline` | NC help: template download needs the internet | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.downloadFailed` | NC help: template could not be downloaded | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.openFailed` | NC help: template downloaded but not opened | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.videoOffline` | NC help: video needs the internet | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.nc.help.updateApp` | NC help: video needs a newer app | V4 2026-12-04 (NC help on the requirement screen; `src/components/NcHelp.tsx`, `NcRequirementScreen`) | | Main |
| `app.msme.requirements.checkpointsLabel` | Requirements: checkpoints heading inside a requirement | V4 2026-12-20 (requirement cards with their checkpoints; `CertificationRequirementsScreen`, `src/components/RequirementCard.tsx`, `NcDetailsScreen`, `NcRequirementScreen`) | `{{Count}}` | Main, Surveillance |
| `app.msme.nc.viewNc` | Non-conformances: View NC (opens a requirement's NC) | V4 2026-12-20 (requirement cards with their checkpoints; `CertificationRequirementsScreen`, `src/components/RequirementCard.tsx`, `NcDetailsScreen`, `NcRequirementScreen`) |  | Main, Surveillance |
| `app.msme.nc.statusOpen` | Non-conformances: requirement still open | V4 2026-12-20 (requirement cards with their checkpoints; `CertificationRequirementsScreen`, `src/components/RequirementCard.tsx`, `NcDetailsScreen`, `NcRequirementScreen`) |  | Main, Surveillance |
| `app.msme.nc.statusSubmitted` | Non-conformances: requirement answered | V4 2026-12-20 (requirement cards with their checkpoints; `CertificationRequirementsScreen`, `src/components/RequirementCard.tsx`, `NcDetailsScreen`, `NcRequirementScreen`) |  | Main, Surveillance |
| `app.msme.offline.note` | Offline: banner | DNT:225 `offline_note`; `activity_base.xml` | | Main, Surveillance |
| `app.msme.offline.evidenceNote` | Offline: evidence not synced | DNT:226 `offline_note_2`; `utils/EvidenceListAdapter.kt:91` | | Main, Surveillance |

### ZED MSME app: incentive schemes (2026-11-25)

My Incentives and the scheme screens of the ZED MSME app (`mobile/apps/zedmsme`: `src/screens/IncentivesScreen.tsx`,
`src/screens/IncentiveSchemeScreen.tsx`, `src/incentiveSchemes.ts`) read every wording from `app.msme.incentiveSchemes.*`
(Main; about 140 short texts, grouped in Admin → Texts as "Incentive schemes: …": the list's states and notes, why a scheme is
locked, the statuses, the steps, the unit, the buttons, "Add more", the fields and documents, the bank account, the errors, the
claim, the correction round and the history; `{{…}}` fields as named in `ContentCatalogue.Apps.cs`). They mirror the web page's
`msme.incentiveScheme.*`. A scheme's own disclaimer, instructions and declaration come with the scheme (Admin → Incentive
Schemes); without them the app shows `app.msme.schemes.fa.disclaimer`, `.instructions` and `.accountDeclaration.checkbox`.

## Assessor app (`ZED_SA_Studio`, package `com.geostat.assessment`)

Files under `app/src/main/java/com/geostat/assessment/activities/`.

| Key | Name | Legacy app | Fields | Systems |
|---|---|---|---|---|
| `app.assessor.siteTour.pickInstruction` | Site tour: pick a photo | `SiteTourActivity.java:71` (alert, built in code) | | Main |
| `app.assessor.siteTour.tourInstruction` | Site tour: capture photos | `SiteTourActivity.java:85` (alert) | | Main |
| `app.assessor.siteTour.missing` | Site tour: sync stopped, sections without their photos | new (2026-11-28, Sync Assessment → Site Tour, the lead) | Sections | Main |
| `app.assessor.siteTour.missingSection` | Site tour: one section without its photos (in the list above) | new | Section, Captured, Required | Main |
| `app.assessor.login.windowNote` | Login: two days before the site assessment | `LoginActivity.java:109` (alert) | | Main |
| `app.assessor.bronze.home.title` | Bronze surveillance: Home and list: section heading | new (2026-11-21, `src/bronze/BronzeSurveillance.tsx`) | | Main |
| `app.assessor.bronze.home.subtitle` | Bronze surveillance: Home and list: section note | new | | Main |
| `app.assessor.bronze.case.label` | Bronze surveillance: case card: label | new | | Main |
| `app.assessor.bronze.case.status` | Bronze surveillance: case card: status (with the desktop assessor) | new | | Main |
| `app.assessor.bronze.case.allotted` | Bronze surveillance: case card: since | new | `Date` | Main |
| `app.assessor.bronze.case.open` | Bronze surveillance: case card: open button | new | | Main |
| `app.assessor.bronze.open.offline` | Bronze surveillance: opening offline a case never opened on the phone | new | | Main |
| `app.assessor.bronze.open.notSignedIn` | Bronze surveillance: not signed in to the surveillance server | new | | Main |

2026-11-21: the Bronze surveillance steps opened from ZED SA are the retired ZED Surveillance app's screens
(`@zed/bronze-surveillance`): they keep showing their `app.msme.*` texts (built-ins `packages/bronze-surveillance/src/content/builtInTexts.ts`,
the server's from the surveillance host), through their own `AppTextsProvider app="app.msme"`; ZED SA's case list uses the
`app.assessor.bronze.*` texts above.

## Consultant app (`ZEDConsultant`, package `com.geostat.assessment`)

Files under `app/src/main/java/com/geostat/assessment/activities/`.

| Key | Name | Legacy app | Fields | Systems |
|---|---|---|---|---|
| `app.consultant.siteTour.pickInstruction` | Site tour: pick a photo | `SiteTourActivity.java:76` (alert) | | Consultancy |
| `app.consultant.siteTour.tourInstruction` | Site tour: capture photos | `SiteTourActivity.java:90` (alert) | | Consultancy |
| `app.consultant.siteTour.missing` | Site tour: sync stopped, sections without their photos | new (2026-11-28, Sync → Site Tour, the lead at milestone 1) | Sections | Consultancy |
| `app.consultant.siteTour.missingSection` | Site tour: one section without its photos (in the list above) | new | Section, Captured, Required | Consultancy |
| `app.consultant.login.windowNote` | Login: two days before the site assessment | `LoginActivity.java:111` (alert) | | Consultancy |
| `app.consultant.tu.dataCorrect.checkbox` | Technology Upgradation: data is correct (checkbox) | `technologyupgradation/RejectCommentFragment.kt:65` ("Confirm Final Submit" dialog) | | Consultancy |

## ZED SA and ZED Consultant: every screen wording (2026-12-02)

The user: "Hope all these can be configured in admin login". Every wording of the two apps' screens (titles, section
labels, rows, buttons, placeholders, toasts, alerts, confirmations, empty states, lock notes, the About, Help & support,
My profile and Notifications pages) is an Admin text: `app.assessor.<page>.<item>` (Main) and `app.consultant.<page>.<item>`
(Consultancy), listed in Admin → Texts → Mobile app as "Assessor app" / "Consultant app" and named "<Page>: <item>", e.g.
"About: your role (lead assessor)". Their standard wording is the app's own text (the block "every screen wording" in
`ContentCatalogue.Apps.cs`); `{{…}}` fields as named there.

- Code: `src/content/texts.ts` of each app: `const t = useT(); t('about.title')` (the key without the app prefix),
  `textsOf(app.texts)` / `appText(app.texts, key)` outside a component. Plain text (the Admin's HTML is read as text),
  trimmed; empty when the Admin switched the text off. Parts drawn outside SaAppProvider (ui.custom dialogs) read the
  started app's texts. New screen wording is added to the catalogue, then `python mobile/tools/gen-app-texts.py app.assessor`
  (or `app.consultant`) rewrites `src/content/builtInTexts.ts`; never a hard-coded string.
- `common.*` (OK, Yes, No, Cancel, Retry, Save, Close, Remove, Delete, Submit, Back, Next, Done) are the buttons shared by
  many screens.
- Help & support (2026-12-02, the user: no e-mail, "Connect ZED Team", link configurable in admin): the agency/organisation
  e-mail row and the FAQ are gone; `help.connect` / `help.connectSubtitle` open `help.connectLink` (standard
  `{{Portal}}/contact`, the portal's Contact ZED query page; `Portal` = the app's portal address). A link switched off or
  not an http(s) address hides the row. About's "Web login" line (`about.webLogin`, `{{Host}}`) uses the same portal address.
- Not texts: server data (names, the Admin's form labels, site tour sections), IDs, the typed confirmation word CLEAR
  (compared), number and date formats, accessibility-only labels.

## Voice typing (all apps, 2026-11-21)

Every comment box (multi-line, editable) has a mic: a tap listens in English (India), a long press in Hindi, through
the phone's own speech service (`RecognizerIntent`, `ZedDeviceModule.recognizeSpeech`; no microphone permission in the
app). The words heard are added to the box, cut to its limit. The mic is hidden on phones without a speech service.
`<app>` is `app.msme` (MSME and ZED MSME apps; Main, Surveillance), `app.assessor` (Main) or `app.consultant`
(Consultancy); shared components read them through `AppTextsProvider app=…` / `useSharedAppText`.

| Key | Name | Fields |
|---|---|---|
| `<app>.voice.button` | Voice typing: mic button (spoken label) | |
| `<app>.voice.prompt` | Voice typing: listening prompt | |
| `<app>.voice.unavailable` | Voice typing: not available on the phone | |
| `<app>.voice.failed` | Voice typing: could not start | |
| `<app>.voice.cut` | Voice typing: text cut to the box's limit | `Max` |
