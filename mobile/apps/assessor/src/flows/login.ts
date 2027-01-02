import { isNetworkError, plainId, takeAppToken } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { textsOf } from '../content/texts';
import { PREFS } from '../db/stores';
import { applyServerAllocation, isAnotherCase, isResetSince, mergeRequirementVideos, normalizeDetails, setAllParametersToCompleted, Status, type AssessmentDetails, type RequirementDetails } from '../models';
import type { BronzeCase } from '../bronze/cases';
import type { AssessmentSummary, SignInResponse } from '../portfolio';

/** The messages of signing in and opening a unit: Admin texts (login.flow.*), read with the app's texts. */
const texts = (app: SaApp) => textsOf(app.texts);

export type LoginInput = { assessorId: string; password: string; zedId: string };

/** LoginActivity.initialize: assessor and ZED ID trimmed and upper-cased, the password trimmed. */
export function normalizeLoginInput(assessorId: string, password: string, zedId: string): LoginInput | null {
  if (assessorId.trim() === '' || password.trim() === '' || zedId.trim() === '') return null;
  return { assessorId: plainId(assessorId).trim().toUpperCase(), password: password.trim(), zedId: plainId(zedId).trim().toUpperCase() };
}

export type LoginOutcome =
  | { kind: 'proceed'; userType: number | null; allottedParamsAvailable: boolean; toast?: string }
  | { kind: 'update' }
  | { kind: 'alert'; message: string }
  | { kind: 'toast'; message: string };

/** SiteTourStatusHelper.useLocalStatus (not a hook): the ids are empty strings, so only an empty ZED ID matches (dead in practice). */
const localStatusApplies = (zedId: string | null | undefined) => zedId === '';

/**
 * LoginActivity.processLogin + handleResponse + getLoginRespose. Online: the answer of SA/Login is stored the first
 * time (or when the stored one has no allotted parameters), later sign-ins keep the local work and take the server's
 * flags. Offline: the stored credential and the stored assessment.
 */
export async function login(app: SaApp, input: LoginInput, online: boolean): Promise<LoginOutcome> {
  if (!online) {
    if (!app.compareCredentials(input.assessorId, input.password, input.zedId)) return { kind: 'toast', message: texts(app)('login.flow.networkUnavailable') };
    return offlineSignIn(app, input);
  }
  let resp: AssessmentDetails | null = null;
  try {
    resp = await app.api.login({ assessorId: input.assessorId, password: input.password, zedId: input.zedId });
  } catch (e) {
    // RestHelper threw; the legacy then showed "Invalid Username or Password". New: no answer -> offline sign-in.
    if (isNetworkError(e) && app.compareCredentials(input.assessorId, input.password, input.zedId)) return offlineSignIn(app, input);
    resp = null;
  }
  const status = resp ? String(resp.status ?? '') : '';
  if (resp && status === '1') {
    // New (audit C1): the token is kept apart from the stored assessment and sent with every later call.
    const token = takeAppToken(resp);
    const out = await proceedWith(app, resp, input);
    if (out.kind !== 'proceed') return out;
    await app.session.signedIn(app.tokenKey(input.assessorId + input.zedId), token);
    return { ...out, toast: texts(app)('login.flow.success') };
  }
  if (resp && status === '2') return { kind: 'update' };
  return { kind: 'toast', message: resp?.errorMessage ? resp.errorMessage : texts(app)('login.flow.invalidUser') };
}

const hasParams = (d: AssessmentDetails | null) => !!d?.allottedParameters?.length;

/** Offline sign-in; new (audit C1): the token of this user's last online login is sent again. */
async function offlineSignIn(app: SaApp, input: LoginInput): Promise<LoginOutcome> {
  const out = await proceedWith(app, null, input);
  if (out.kind === 'proceed') await app.session.resumed(app.tokenKey(input.assessorId + input.zedId));
  return out;
}

async function proceedWith(app: SaApp, loginResp: AssessmentDetails | null, input: LoginInput): Promise<LoginOutcome> {
  if (loginResp) {
    normalizeDetails(loginResp);
    loginResp.system = app.currentSystem;
    let current = await app.loadDetails(input.assessorId, input.zedId);
    // 2026-12-25: the row of another assessment of the unit (level, system or application) is not taken for this one: replaced
    // when all of it is sent, else kept and the assessor told.
    if (current && isAnotherCase(current, loginResp)) {
      // 2026-12-29: work left from a visit the Master Admin has reset is not sent any more.
      if (!(await app.removeOtherCase(input.assessorId, input.zedId, isResetSince(current, loginResp)))) {
        app.closeAssessment();
        return { kind: 'alert', message: texts(app)('login.flow.otherCaseUnsent', { Level: current.certificationType }) };
      }
      current = null;
    }
    if (current == null || !hasParams(current)) {
      // getAssessmentDetailsByUserId reads the same row, so the "already in progress" alert never shows.
      const byUser = await app.store.load(input.assessorId + input.zedId);
      if (byUser == null || !hasParams(byUser)) {
        await app.saveDetails(loginResp, input.assessorId, input.zedId);
      } else {
        return {
          kind: 'alert',
          message: texts(app)('login.flow.inProgress', { AssessorId: input.assessorId }),
        };
      }
    }
    const d = app.details!;
    d.system = loginResp.system;
    delete d.otherCaseWaiting;
    // 2026-12-02: a re-allocation by the lead before the opening meeting reaches a phone that holds the earlier one.
    applyServerAllocation(d, loginResp);
    let available = false;
    if (hasParams(d)) {
      available = true;
      if (input.password) app.saveCredentials(input.assessorId, input.password, input.zedId);
    }
    if (loginResp.isOpenMeetingSubmitted) d.isOpenMeetingSubmitted = true;
    // 2026-12-02: the opening meeting's participants from the server when the phone has none (the closing meeting starts from them).
    if (loginResp.openMeetingParticipants?.length && !d.openMeetingParticipants?.length) d.openMeetingParticipants = loginResp.openMeetingParticipants;
    if (loginResp.isSelfieSubmitted) d.isSelfieSubmitted = true;
    if (loginResp.isSiteTourSubmitted) d.isSiteTourSubmitted = true;
    if (localStatusApplies(loginResp.companyProfile?.zedId)) {
      const flag = (k: string) => app.prefs.get(PREFS.siteTourStatus, k) === 'true';
      d.isSiteTourSubmitted = flag(loginResp.companyProfile?.zedId ?? '');
      if (!flag('BasicInfo') && d.saBasicInformation) d.saBasicInformation.status = Status.COMPLETED;
      if (!flag('Params')) setAllParametersToCompleted(d);
    }
    if (loginResp.isBasicInfoSubmitted) d.isBasicInfoSubmitted = true;
    if (loginResp.allowFinalSubmit) d.allowFinalSubmit = true;
    // V4: the unit's site tour sections (the Admin may change them) and the team's photos uploaded so far.
    if (loginResp.siteTourSections) d.siteTourSections = loginResp.siteTourSections;
    if (loginResp.evidencePhotoLimits) d.evidencePhotoLimits = loginResp.evidencePhotoLimits;
    // V4 (2026-11-17): the Admin's final submit checklist as the server has it now.
    if (loginResp.submitChecklist) d.submitChecklist = loginResp.submitChecklist;
    // V4: the evidences listed for each requirement as the server has them now (the answers on the phone stay).
    const listed = new Map<string, RequirementDetails['listedEvidences']>();
    for (const p of loginResp.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r?.listedEvidences) listed.set(String(r.id), r.listedEvidences);
    for (const p of d.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r && listed.has(String(r.id))) r.listedEvidences = listed.get(String(r.id));
    const remark = new Set((loginResp.allottedParameters ?? []).flatMap(p => (p?.requirements ?? []).filter(r => r?.remarkForYes).map(r => String(r!.id))));
    for (const p of d.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r && remark.has(String(r.id))) r.remarkForYes = true;
    // 2026-11-08: the Admin's requirement videos as the server has them now (also for an assessment already on the phone).
    mergeRequirementVideos(d, loginResp);
    await app.update();
    return { kind: 'proceed', userType: Number(loginResp.userType ?? 0), allottedParamsAvailable: available };
  }
  // Offline (compareCredentials passed).
  const d = await app.loadDetails(input.assessorId, input.zedId);
  return { kind: 'proceed', userType: null, allottedParamsAvailable: hasParams(d) };
}

// ------------------------------------------------------------------ redesign: one sign-in, several assessments

export type SignInOutcome = { kind: 'proceed'; toast?: string } | { kind: 'update' } | { kind: 'toast'; message: string };

/** The sign-in page: assessor ID and password, trimmed (the ID upper-cased) as before. */
export function normalizeSignIn(assessorId: string, password: string): { assessorId: string; password: string } | null {
  if (assessorId.trim() === '' || password.trim() === '') return null;
  return { assessorId: plainId(assessorId).trim().toUpperCase(), password: password.trim() };
}

/**
 * SA/SignIn: the same checks as SA/Login on the server, without a ZED ID. Online the token is kept for the assessor and
 * the profile and list for the offline sign-in; offline (or no answer) the credential kept by the last online sign-in.
 */
export async function signIn(app: SaApp, input: { assessorId: string; password: string }, online: boolean): Promise<SignInOutcome> {
  const offline = async (): Promise<SignInOutcome> => {
    if (!app.compareCredentials(input.assessorId, input.password, '')) return { kind: 'toast', message: texts(app)('login.flow.networkUnavailable') };
    await app.resumeAssessor(input.assessorId);
    app.useSystem('main');
    await app.session.resumed(input.assessorId);
    await app.surveillanceSession.resumed('SURV:' + input.assessorId);
    // 2026-11-21: an assessor signed in on the surveillance host only (see below) stays on that host.
    if (!app.session.appToken && app.surveillanceSession.appToken) app.useSystem('surveillance');
    return { kind: 'proceed' };
  };
  if (!online) return offline();
  let resp;
  app.useSystem('main');
  try {
    resp = await app.api.signIn(input);
  } catch (e) {
    if (isNetworkError(e)) return offline();
    resp = null;
  }
  const status = resp ? String(resp.status ?? '') : '';
  if (resp && status === '1') {
    const token = takeAppToken(resp);
    await app.session.signedIn(input.assessorId, token);
    app.saveCredentials(input.assessorId, input.password, '');
    // 2026-11-14 (Onsite surveillance): the same sign-in on the surveillance host; its units join the list.
    // 2026-11-21: with the Bronze surveillance cases of the assessor (bronze/cases.ts).
    const surveillance = await surveillanceSignIn(app, input);
    await app.signedInAs({ ...(resp.profile ?? {}), assessorId: resp.profile?.assessorId || input.assessorId },
      [...(resp.assessments ?? []).map(x => ({ ...x, system: 'main' as const })), ...surveillance.assessments], surveillance.bronzeCases);
    return { kind: 'proceed', toast: texts(app)('login.flow.success') };
  }
  if (resp && status === '2') return { kind: 'update' };
  // 2026-11-21: refused by the main host: a Bronze surveillance desktop assessor may be known on the surveillance host only
  // (no site assessments on main). Signed in there, the app works with that host alone (no main token).
  const only = await surveillanceSignIn(app, input);
  if (only.signedIn) {
    // Its notices and reports come from the surveillance host; nothing is asked of the main host (no token there).
    app.useSystem('surveillance');
    app.saveCredentials(input.assessorId, input.password, '');
    await app.signedInAs({ ...(only.profile ?? {}), assessorId: only.profile?.assessorId || input.assessorId }, only.assessments, only.bronzeCases);
    return { kind: 'proceed', toast: texts(app)('login.flow.success') };
  }
  return { kind: 'toast', message: resp?.errorMessage ? resp.errorMessage : texts(app)('login.flow.invalidUser') };
}

type SurveillanceSignIn = { signedIn: boolean; profile?: SignInResponse['profile']; assessments: AssessmentSummary[]; bronzeCases: BronzeCase[] | null };

/**
 * The surveillance host's sign-in (2026-11-14); its units (and, 2026-11-21, the Bronze surveillance cases), or none when it
 * refuses or cannot be reached.
 */
async function surveillanceSignIn(app: SaApp, input: { assessorId: string; password: string }): Promise<SurveillanceSignIn> {
  const none: SurveillanceSignIn = { signedIn: false, assessments: [], bronzeCases: null };
  try {
    const r = await app.surveillanceApi.signIn(input);
    if (!r || String(r.status ?? '') !== '1') return none;
    await app.surveillanceSession.signedIn('SURV:' + input.assessorId, takeAppToken(r));
    return {
      signedIn: true,
      profile: r.profile,
      assessments: (r.assessments ?? []).map(x => ({ ...x, system: 'surveillance' as const })),
      bronzeCases: Array.isArray(r.bronzeSurveillance) ? r.bronzeSurveillance : [],
    };
  } catch {
    return none;
  }
}

export type OpenOutcome = { kind: 'open'; userType: number; allottedParamsAvailable: boolean } | { kind: 'update' } | { kind: 'alert'; message: string } | { kind: 'toast'; message: string };

/**
 * Opens one unit. Online: SA/Assessment (the Login answer for the unit, same refusals), applied to the stored row as a
 * sign-in did (the local work is kept, the server's flags taken). Offline: the stored row of this assessor and unit.
 */
export async function openAssessment(app: SaApp, a: AssessmentSummary, online: boolean): Promise<OpenOutcome> {
  const assessorId = app.assessor?.assessorId ?? '';
  const input = { assessorId, password: '', zedId: a.zedId };
  const offline = async (): Promise<OpenOutcome> => {
    const d = await app.loadDetails(assessorId, a.zedId);
    // 2026-12-25: a row of the unit's other assessment (level or system) is not opened for this one.
    const wanted = { certificationType: a.certificationType, system: a.system ?? 'main', isSurveillance: a.system === 'surveillance' } as AssessmentDetails;
    if (!d || isAnotherCase(d, wanted)) {
      if (d) app.closeAssessment();
      return { kind: 'toast', message: texts(app)('login.flow.openOffline') };
    }
    return { kind: 'open', userType: d.userType || 1, allottedParamsAvailable: hasParams(d) };
  };
  // 2026-11-14: the unit's own host (a surveillance visit on the surveillance host).
  app.useSystem(a.system);
  if (!online) return offline();
  let resp: AssessmentDetails | null = null;
  try {
    resp = await app.api.assessment({ saId: assessorId, zedId: a.zedId, certificationType: a.certificationType });
  } catch (e) {
    if (isNetworkError(e)) return offline();
    resp = null;
  }
  const status = resp ? String(resp.status ?? '') : '';
  if (resp && status === '1') {
    const token = takeAppToken(resp);
    if (token) await app.session.signedIn(app.tokenKey(assessorId), token);
    const out = await proceedWith(app, resp, input);
    if (out.kind !== 'proceed') return out;
    return { kind: 'open', userType: out.userType ?? 1, allottedParamsAvailable: out.allottedParamsAvailable };
  }
  if (resp && status === '2') return { kind: 'update' };
  return { kind: 'toast', message: resp?.errorMessage ? resp.errorMessage : texts(app)('login.flow.openFailed') };
}
