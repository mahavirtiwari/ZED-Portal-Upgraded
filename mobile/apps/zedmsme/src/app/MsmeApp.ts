import {
  AppBranding,
  isAppTokenRefused,
  AppForms,
  AppSession,
  AppTexts,
  AppTokenStore,
  KeyValueStore,
  LegacyLoginStore,
  MSME_LOGIN_TABLE,
  PhotoStore,
  SyncQueue,
  credentialToStore,
  fetchAppBranding,
  getAppInfo,
  requestContext,
  takeAppToken,
  verifyCredential,
  type Environment,
  type SqlDb,
} from '@zed/shared';
import { MsmeApi, type PublicIncentiveCards, type PublicLevel, type TextValues } from '../api';
import { BUILT_IN_TEXTS } from '../content/builtInTexts';

/** Shown before the values arrive (offline, first start) or when the portal has none: plain words instead of a gap. */
export const TEXT_VALUE_DEFAULTS: Readonly<Record<string, string>> = {
  Parameters: 'the listed',
  Fee: 'as shown at payment',
  RewardAmount: 'as shown at payment',
};
import type { SchemesDashboard } from '../incentiveSchemes';
import { BUILT_IN_BASIC_INFO, BUILT_IN_REMOTE_ASSESSMENT, MSME_BASIC_INFO, MSME_REMOTE_ASSESSMENT } from '../forms';
import { associatedIdOf, normalizeLoginResponse, type LoginResponse } from '../models';

/** Legacy database names (database/DBHelper.java, database/AppDatabase.java). */
export const LOGIN_DB_NAME = 'QCI_MSME_DB';
export const MEDIA_DB_NAME = 'ZED_MSME_Media_DB';
/** KeyValueStore key of the enabled levels (api/public/levels). */
const LEVELS_KEY = 'publicLevels';
/** KeyValueStore key of the Admin's incentive cards (api/public/incentive-cards). */
const INCENTIVE_CARDS_KEY = 'publicIncentiveCards';
/** The incentive cards are asked again when My Incentives opens, at most this often. */
const INCENTIVE_CARDS_REFRESH_MS = 5 * 60 * 1000;

/** The answer when it has the two lists and at least one card; otherwise null (the portal could not answer). */
function usableIncentiveCards(value: unknown): PublicIncentiveCards | null {
  const v = value as Partial<PublicIncentiveCards> | null | undefined;
  if (!v || typeof v !== 'object') return null;
  const builtIn = Array.isArray(v.builtIn) ? v.builtIn.filter(c => c && typeof c.card === 'string') : [];
  const incentives = Array.isArray(v.incentives) ? v.incentives.filter(i => i && typeof i === 'object') : [];
  return builtIn.length || incentives.length ? { builtIn, incentives } : null;
}

export type MsmeAppDeps = {
  loginDb: SqlDb;
  mediaDb: SqlDb;
  environment: Environment;
  versionName: string;
  api?: MsmeApi;
};

/**
 * MApplication of the legacy app: the signed-in user (MApplication.loginId / getUserData) and the local stores.
 *
 * The whole sign-in response, offline work included, lives in memory as one object; screens change it and call
 * {@link persist} (startUserDataUpdate), which rewrites the JSON in QCI_MSME_DB.LoginData.
 */
export class MsmeApp {
  readonly loginStore: LegacyLoginStore<LoginResponse>;
  readonly photos: PhotoStore;
  readonly queue: SyncQueue;
  /** New in V4: the last server answers kept for offline use (Admin texts, the Basic Information form). */
  readonly cache: KeyValueStore;
  readonly texts: AppTexts;
  readonly forms: AppForms;
  /** 2026-11-15: the Admin's logo and colours for this app (Admin → Settings → Branding), the last answer kept. */
  readonly branding: AppBranding;
  readonly api: MsmeApi;
  /** New in V4 (audit C1): the app sign-in token, sent with every call; kept per user in QCI_MSME_DB.ZedAppToken. */
  readonly session: AppSession;
  readonly tokens: AppTokenStore;
  readonly environment: Environment;
  readonly versionName: string;

  /**
   * New in V4: the levels the Admin has enabled (api/public/levels), kept for offline use; null until the server has
   * answered once on this phone.
   */
  private _levels: PublicLevel[] | null = null;
  /**
   * New in V4: the incentive cards the Admin manages (api/public/incentive-cards), kept for offline use; null until the
   * server has answered once on this phone (My Incentives then shows its built-in cards).
   */
  private _incentiveCards: PublicIncentiveCards | null = null;
  private incentiveCardsAt = 0;
  /**
   * 2026-11-25: the incentive schemes' tiles of the signed-in unit (Msme/AppIncentiveSchemes): the Admin's schemes and the
   * Financial Assistance / Technology Upgradation cards' schemes. Not kept on the phone (the states change with each
   * application); null until the portal has answered since the sign-in (My Incentives then shows the cards as before).
   */
  private _incentiveSchemes: SchemesDashboard | null = null;
  private _textValues: TextValues | null = null;
  /**
   * 2026-12-01: the portal refused the sign-in token for the scheme tiles even after renewing it once (My Incentives then says
   * so and keeps the cards; the user is not signed out). Cleared by the next answer and at sign-out.
   */
  private _incentiveSchemesRefused = false;
  private _user: LoginResponse | null = null;
  private _loginId: string | null = null;
  private listeners = new Set<() => void>();
  private revision = 0;
  private persisting: Promise<unknown> = Promise.resolve();

  constructor(deps: MsmeAppDeps) {
    this.loginStore = new LegacyLoginStore<LoginResponse>(deps.loginDb, MSME_LOGIN_TABLE);
    this.photos = new PhotoStore(deps.mediaDb);
    // The queue table lives next to the login data (same database file, kept across updates).
    this.queue = new SyncQueue(deps.loginDb);
    this.cache = new KeyValueStore(deps.loginDb);
    this.texts = new AppTexts(this.cache, BUILT_IN_TEXTS);
    this.forms = new AppForms(this.cache, { [MSME_BASIC_INFO]: BUILT_IN_BASIC_INFO, [MSME_REMOTE_ASSESSMENT]: BUILT_IN_REMOTE_ASSESSMENT });
    this.branding = new AppBranding(this.cache, 'msme');
    this.environment = deps.environment;
    this.versionName = deps.versionName;
    this.api = deps.api ?? new MsmeApi(deps.environment, () => requestContext());
    this.tokens = new AppTokenStore(deps.loginDb);
    this.session = new AppSession(this.tokens);
    this.api.http.useSession(this.session);
    // 2026-12-01 ("tapping My Incentives signs me out"): a portal call whose token the portal could not read renews it here
    // once and is made again, instead of ending the session.
    this.api.http.useTokenRenewal(() => this.renewTokenFromServer());
  }

  /**
   * New 2026-12-01: a new sign-in token from the mobile host (Msme/RenewToken) for the current one, kept in the session. The
   * HTTP client asks once per token when the portal could not read it (shared by the calls refused together); a refused
   * download asks through {@link HttpClient.renewSessionToken} too. Never signs out: the mobile host answers a token it does
   * not renew with its own text, not "sign-in has expired".
   */
  private async renewTokenFromServer(): Promise<boolean> {
    const before = this.session.appToken;
    if (!before) return false;
    try {
      const r = await this.api.renewToken();
      const token = String(r.status) === '1' ? r.appToken?.trim() : null;
      if (!token || token === before) return false;
      await this.session.renewed(token);
      return this.session.appToken === token;
    } catch {
      return false;
    }
  }

  static async open(openDatabase: (name: string) => SqlDb): Promise<MsmeApp> {
    const info = getAppInfo();
    const app = new MsmeApp({
      loginDb: openDatabase(LOGIN_DB_NAME),
      mediaDb: openDatabase(MEDIA_DB_NAME),
      environment: info.environment,
      versionName: info.versionName,
    });
    await app.init();
    return app;
  }

  async init(): Promise<void> {
    await this.loginStore.ensureSchema();
    await this.photos.ensureSchema();
    await this.queue.ensureSchema();
    await this.cache.ensureSchema();
    await this.tokens.ensureSchema();
    await this.texts.load();
    await this.forms.load([MSME_BASIC_INFO, MSME_REMOTE_ASSESSMENT]);
    // Before the first screen: an offline start shows the Admin's last logo and colours at once.
    await this.branding.load();
    this._levels = await this.cache.get<PublicLevel[]>(LEVELS_KEY).catch(() => null);
    this._incentiveCards = usableIncentiveCards(await this.cache.get<PublicIncentiveCards>(INCENTIVE_CARDS_KEY).catch(() => null));
  }

  get incentiveCards(): PublicIncentiveCards | null {
    return this._incentiveCards;
  }

  /**
   * The Admin's incentive cards from the server (when My Incentives opens; not again within a few minutes of an answer).
   * A failure or an empty answer keeps the last answer without a message.
   */
  async refreshIncentiveCards(force = false): Promise<void> {
    if (!force && this.incentiveCardsAt && Date.now() - this.incentiveCardsAt < INCENTIVE_CARDS_REFRESH_MS) return;
    try {
      const cards = usableIncentiveCards(await this.api.getPublicIncentiveCards());
      if (!cards) return;
      this.incentiveCardsAt = Date.now();
      this._incentiveCards = cards;
      this.touch();
      await this.cache.set(INCENTIVE_CARDS_KEY, cards);
    } catch {
      // offline or an older server: the last answer stays
    }
  }

  get incentiveSchemes(): SchemesDashboard | null {
    return this._incentiveSchemes;
  }

  /**
   * The unit's scheme tiles from the portal (each time My Incentives opens, and after an application changes). A failure keeps
   * the last answer of this sign-in without a message; an older portal without the endpoint leaves it null.
   */
  async refreshIncentiveSchemes(): Promise<void> {
    try {
      const r = await this.api.getIncentiveSchemes();
      const d = r && String(r.status) === '1' ? r.dashboard : null;
      if (this._incentiveSchemesRefused) {
        this._incentiveSchemesRefused = false;
        this.touch();
      }
      if (!d || !Array.isArray(d.schemes) || !d.tu || !d.fa) return;
      this._incentiveSchemes = d;
      this.touch();
    } catch (e) {
      // 2026-12-01: a refused sign-in token (renewed once already by the HTTP client) is said on My Incentives, never a sign-out.
      if (isAppTokenRefused(e) && !this._incentiveSchemesRefused) {
        this._incentiveSchemesRefused = true;
        this.touch();
      }
      // offline or an older portal: the last answer stays
    }
  }

  /** 2026-12-01: true when the portal refused the sign-in token for the scheme tiles (see {@link refreshIncentiveSchemes}). */
  get incentiveSchemesRefused(): boolean {
    return this._incentiveSchemesRefused;
  }

  get levels(): PublicLevel[] | null {
    return this._levels;
  }

  /** 2026-12-18: the values of the texts' {{placeholders}} (the unit's after sign-in, else the general ones); null until known. */
  get textValues(): TextValues | null {
    return this._textValues;
  }

  /** The values for every text. */
  commonTextValues(): Record<string, string> {
    return { ...TEXT_VALUE_DEFAULTS, ...(this._textValues?.common ?? {}) };
  }

  /** The values of a level's texts (Parameters, Fee), with the common ones. */
  levelTextValues(code: string): Record<string, string> {
    const v = this._textValues;
    const own = Object.entries(v?.levels ?? {}).find(([k]) => k.toLowerCase() === code.toLowerCase())?.[1] ?? {};
    return { ...TEXT_VALUE_DEFAULTS, ...(v?.common ?? {}), ...own };
  }

  /** The signed-in unit's values, else the general ones; a failure keeps the last answer without a message. */
  async refreshTextValues(): Promise<void> {
    try {
      const unit = this.user ? await this.api.getTextValues().catch(() => null) : null;
      const values = unit && String(unit.status) === '1' ? unit : await this.api.getPublicTextValues();
      if (!values || typeof values !== 'object') return;
      this._textValues = { common: values.common ?? {}, levels: values.levels ?? {} };
      this.touch();
    } catch {
      // offline or an older portal: the texts show their placeholders empty
    }
  }

  /** The enabled levels from the server; a failure keeps the last answer without a message. */
  async refreshLevels(): Promise<void> {
    try {
      const levels = await this.api.getPublicLevels();
      if (!Array.isArray(levels)) return;
      this._levels = levels;
      await this.cache.set(LEVELS_KEY, levels);
      this.touch();
    } catch {
      // offline or an older server: the last answer stays
    }
  }

  /**
   * Admin texts and the Basic Information form (docs/mobile/APP-TEXTS.md, APP-FORMS.md): asked at start and after
   * login; a failure keeps the last answer (or the built-in wording) without a message.
   */
  async refreshServerContent(): Promise<void> {
    await Promise.all([
      this.texts.refresh(() => this.api.getTexts()),
      this.forms.refresh(MSME_BASIC_INFO, () => this.api.getFormDefinition(MSME_BASIC_INFO)),
      this.forms.refresh(MSME_REMOTE_ASSESSMENT, () => this.api.getFormDefinition(MSME_REMOTE_ASSESSMENT)),
      this.refreshLevels(),
      this.refreshTextValues(),
    ]);
  }

  /**
   * 2026-11-15: the Admin's logo and colours from the main portal (api/public/branding/app/msme, 5 s at most). Asked at
   * start and when the app comes back to the front, never awaited by the start; a failure keeps the last answer (or
   * today's look) without a message.
   */
  async refreshBranding(): Promise<void> {
    await this.branding.refresh(() => fetchAppBranding(this.api.http, this.environment.baseUrl, 'msme'));
  }

  // ----- state -----

  get user(): LoginResponse | null {
    return this._user;
  }

  /** MApplication.loginId(): the ZED ID the user signed in with. */
  get loginId(): string | null {
    return this._loginId;
  }

  get associatedId(): string | null {
    return associatedIdOf(this._user);
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  getRevision(): number {
    return this.revision;
  }

  /** Re-render the screens after an in-memory change. */
  touch(): void {
    this.revision++;
    for (const l of this.listeners) l();
  }

  /** startUserDataUpdate: saves the in-memory data (serialized, so saves never overtake each other). */
  persist(): Promise<void> {
    this.touch();
    const id = this._loginId;
    const data = this._user;
    if (!id || !data) return Promise.resolve();
    const snapshot = JSON.parse(JSON.stringify(data)) as LoginResponse;
    const p = this.persisting.then(() => this.loginStore.saveData(id, snapshot));
    this.persisting = p.catch(() => undefined);
    return p.then(() => undefined);
  }

  /** resetUser; the sign-in token is no longer sent (the stored one stays for an offline sign-in). */
  resetUser(): void {
    this._user = null;
    this._incentiveSchemes = null;
    this._incentiveSchemesRefused = false;
    this._loginId = null;
    this.session.clear();
    this.touch();
  }

  // ----- sign in -----

  /**
   * LoginFragment's success branch: the first sign-in on this phone stores the response; later sign-ins keep the
   * local data (offline work) and only take the server's certification statuses (updateCertificationDetails).
   * The offline credential is refreshed with the password that just worked (stored as a hash).
   * New: the answer's `appToken` is kept apart (ZedAppToken), not in the stored sign-in response.
   */
  async onlineLoginSucceeded(username: string, password: string, response: LoginResponse, update: (local: LoginResponse, server: LoginResponse) => void) {
    const token = takeAppToken(response);
    normalizeLoginResponse(response);
    const existing = await this.loginStore.load(username);
    if (existing == null) {
      await this.loginStore.save(username, credentialToStore(password), response);
    } else {
      await this.loginStore.updateCredential(username, credentialToStore(password));
    }
    const local = normalizeLoginResponse((await this.loginStore.load(username))!);
    this._user = local;
    this._loginId = username;
    update(local, response);
    await this.session.signedIn(username, token);
    await this.persist();
  }

  /** LauncherActivity.handleOfflineLogin: stored credential (equals ignoring case) and stored data. */
  async offlineLogin(username: string, password: string): Promise<boolean> {
    const stored = await this.loginStore.credential(username);
    const data = await this.loginStore.load(username);
    const verdict = verifyCredential(stored, password);
    if (!verdict.ok || data == null) return false;
    if (verdict.upgrade) await this.loginStore.updateCredential(username, verdict.upgrade);
    // New: the token of this user's last online login, so that work sent when the connection returns carries it.
    await this.session.resumed(username);
    this._user = normalizeLoginResponse(data);
    this._loginId = username;
    this.touch();
    return true;
  }
}
