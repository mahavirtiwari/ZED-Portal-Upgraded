/**
 * HTTP client for the V4 mobile API, with the legacy apps' conventions (Retrofit + Gson + OkHttp):
 * JSON bodies, multipart uploads, 60 s timeouts.
 *
 * New in V4 (audit C1): after sign-in every call, JSON and multipart alike, carries the app sign-in token in the
 * `X-Zed-App-Token` header ({@link HttpClient.useSession}); none is sent while there is no token (before sign-in, or
 * an older server that answered none). A refusal with the "sign-in has expired" text ends the session, except when the
 * server says it could not read the token (reason header {@link APP_TOKEN_HEADER}: `Invalid`, 2026-12-01): that is not the
 * user's sign-in ending, so the token is renewed once ({@link HttpClient.useTokenRenewal}) and the call made again; still
 * refused, the call fails with {@link AppTokenRefusedError} and the user stays signed in. Any other 401/403 is the
 * feature's own answer ("HTTP 403 Forbidden"), never a sign-out.
 *
 * Errors keep what the legacy screens showed: an HTTP error status becomes "HTTP <code> <message>"
 * (Retrofit's HttpException text), a failed connection is a {@link NetworkError} (the sync queue retries
 * those later instead of treating them as a refusal).
 */
import { noteServerTime } from '../device/phoneClock';
import { stripEmoji } from '../forms/noEmoji';
import { isSessionExpiredResponse, SESSION_EXPIRED_MESSAGE } from './legacy';

export const DEFAULT_TIMEOUT_MS = 60_000;

export class ApiError extends Error {
  readonly status: number | null;
  constructor(message: string, status: number | null = null) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

/** The request never got an HTTP answer (no network, DNS, timeout, TLS). */
export class NetworkError extends ApiError {
  constructor(message: string) {
    super(message, null);
    this.name = 'NetworkError';
  }
}

export function isNetworkError(e: unknown): e is NetworkError {
  return e instanceof NetworkError || (e instanceof Error && (e.name === 'NetworkError' || e.name === 'SessionExpiredError'));
}

/**
 * The server no longer accepts the app sign-in token (`errorMessage` {@link SESSION_EXPIRED_MESSAGE}). It is a
 * {@link NetworkError} on purpose: the call did not go through, so every screen and the sync queue keep the work on
 * the phone exactly as without a connection, and it is sent after the next sign-in.
 */
export class SessionExpiredError extends NetworkError {
  constructor(message: string = SESSION_EXPIRED_MESSAGE) {
    super(message);
    this.name = 'SessionExpiredError';
  }
}

export function isSessionExpired(e: unknown): e is SessionExpiredError {
  return e instanceof SessionExpiredError || (e instanceof Error && e.name === 'SessionExpiredError');
}

/**
 * New 2026-12-01: the "sign-in has expired" refusal of a call made with `keepSession` (opening a certificate or report):
 * the session goes on, the screen says the document could not be opened (and may renew the token and ask again).
 */
export class AppTokenRefusedError extends ApiError {
  /** 2026-12-01: the server could not read the token (reason `Invalid`), rather than finding the sign-in ended. */
  readonly unreadable: boolean;
  constructor(message: string = SESSION_EXPIRED_MESSAGE, unreadable = false) {
    super(message, 401);
    this.name = 'AppTokenRefusedError';
    this.unreadable = unreadable;
  }
}

export function isAppTokenRefused(e: unknown): e is AppTokenRefusedError {
  return e instanceof AppTokenRefusedError || (e instanceof Error && e.name === 'AppTokenRefusedError');
}

/** HTTP header of the app sign-in token. */
export const APP_TOKEN_HEADER = 'X-Zed-App-Token';

/**
 * New 2026-12-01: the reason the portal gives with a token refusal (header {@link APP_TOKEN_HEADER}, MsmeAppToken on the
 * server) when it could not read the token at all: a token issued before the portal could read the mobile host's tokens, or
 * two hosts without a common key. A new sign-in does not cure that by itself (the same host issues the same kind of
 * token), so it never signs the user out; the token is renewed instead.
 */
export const UNREADABLE_TOKEN_REASON = 'Invalid';

/** True when a refusal's reason header says the server could not read the token (not that the sign-in ended). */
export function isUnreadableTokenRefusal(reason: string | null | undefined): boolean {
  return (reason ?? '').trim().toLowerCase() === UNREADABLE_TOKEN_REASON.toLowerCase();
}

/**
 * New 2026-12-01: asks the server for a new token for the session's current one (the ZED MSME app's Msme/RenewToken on the
 * mobile host) and keeps it in the session; true when the session now holds a new token. Must not throw.
 */
export type TokenRenewer = () => Promise<boolean>;

/** Where the client reads the token and reports its refusal (the app's AppSession). */
export interface AppTokenSource {
  readonly appToken: string | null;
  expire(message: string): void;
}

/** A file part: a local file (file:// or content://) sent like OkHttp's asRequestBody. */
export type FilePart = { uri: string; name: string; type: string };

export type MultipartField = { name: string; value: string } | { name: string; file: FilePart };

export type FetchLike = (input: string, init?: RequestInit) => Promise<Response>;

export type HttpClientOptions = {
  timeoutMs?: number;
  fetchImpl?: FetchLike;
  /** Called for each request (for logs without bodies). */
  onRequest?: (method: string, url: string) => void;
};

const STATUS_TEXT: Record<number, string> = {
  400: 'Bad Request',
  401: 'Unauthorized',
  403: 'Forbidden',
  404: 'Not Found',
  405: 'Method Not Allowed',
  413: 'Request Entity Too Large',
  429: 'Too Many Requests',
  500: 'Internal Server Error',
  502: 'Bad Gateway',
  503: 'Service Unavailable',
  504: 'Gateway Timeout',
};

export class HttpClient {
  private readonly timeoutMs: number;
  private readonly fetchImpl: FetchLike;
  private readonly onRequest?: (method: string, url: string) => void;
  private session: AppTokenSource | null = null;
  private renewer: TokenRenewer | null = null;
  private extraHeaders: (() => Record<string, string>) | null = null;
  /** The renewal asked for one token (shared by the calls refused together; a failed one is not asked again for it). */
  private renewal: { token: string; result: Promise<boolean> } | null = null;

  constructor(options: HttpClientOptions = {}) {
    this.timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS;
    this.fetchImpl = options.fetchImpl ?? ((input, init) => fetch(input, init));
    this.onRequest = options.onRequest;
  }

  /** Sends the session's token with every call and reports the server's refusal of it to the session. */
  useSession(session: AppTokenSource | null): void {
    this.session = session;
  }

  /** 2026-12-29: headers the app adds to every call (ZED SA: the open unit's visit). */
  useHeaders(headers: (() => Record<string, string>) | null): void {
    this.extraHeaders = headers;
  }

  /**
   * New 2026-12-01: how the session's token is renewed when the server could not read it ({@link isUnreadableTokenRefusal}):
   * the refused call is then made once more with the new token. Without a renewer such a refusal fails the call
   * ({@link AppTokenRefusedError}) and the user stays signed in.
   */
  useTokenRenewal(renewer: TokenRenewer | null): void {
    this.renewer = renewer;
    this.renewal = null;
  }

  /**
   * New 2026-12-01: renews the session's current token once (shared by every caller that asks for the same token, a failed
   * renewal is not asked again for that token). True when the session holds a new token to try again with. Also for the
   * native downloads, which send the token without this client.
   */
  async renewSessionToken(refused: string | null = this.session?.appToken ?? null): Promise<boolean> {
    if (!refused || !this.renewer) return false;
    const current = this.session?.appToken ?? null;
    if (current && current !== refused) return true; // another call already renewed it
    if (this.renewal?.token !== refused) {
      const renewer = this.renewer;
      this.renewal = { token: refused, result: renewer().catch(() => false) };
    }
    const renewed = await this.renewal.result;
    return renewed && (this.session?.appToken ?? null) !== refused;
  }

  /**
   * `options.timeoutMs`: this call only (2026-11-15: the branding call waits 5 s, not the client's 60 s).
   * `options.keepSession` (2026-12-01): a refusal of the token throws {@link AppTokenRefusedError} and does not end the
   * session (a document or report that cannot be opened never signs the user out).
   */
  async getJson<T>(url: string, options?: { timeoutMs?: number; keepSession?: boolean }): Promise<T> {
    const keep = options?.keepSession === true;
    return this.parse<T>(await this.send('GET', url, undefined, {}, options?.timeoutMs, keep), keep);
  }

  /**
   * JSON body as Gson wrote it: null fields left out. `options.noTokenRenewal` (2026-12-01): the call that renews the token
   * itself, which never waits for a renewal. `options.keepSession` (2026-12-15): as getJson's (My Documents' file check).
   */
  async postJson<T>(url: string, body: unknown, options?: { noTokenRenewal?: boolean; keepSession?: boolean }): Promise<T> {
    // 2026-12-01: text saved on the device before the boxes dropped emoji leaves without them (the API refuses them).
    const json = JSON.stringify(body, (_k, v) => (v === null ? undefined : typeof v === 'string' ? stripEmoji(v) : v));
    const keep = options?.keepSession === true;
    return this.parse<T>(
      await this.send('POST', url, json, { 'Content-Type': 'application/json; charset=UTF-8' }, undefined, keep, options?.noTokenRenewal === true),
      keep,
    );
  }

  /** `options.timeoutMs`: this call only (2026-12-01: a video upload waits longer than the client's 60 s). */
  async postMultipart<T>(url: string, fields: MultipartField[], options?: { timeoutMs?: number }): Promise<T> {
    const form = new FormData();
    for (const f of fields) {
      if ('file' in f) {
        // React Native's FormData takes {uri, name, type} for file parts.
        form.append(f.name, f.file as unknown as Blob);
      } else {
        form.append(f.name, stripEmoji(f.value));
      }
    }
    return this.parse<T>(await this.send('POST', url, form, {}, options?.timeoutMs));
  }

  /** Downloads raw text (used for checks); throws like the JSON calls. */
  async getText(url: string): Promise<string> {
    const res = await this.send('GET', url, undefined, {});
    return res.text();
  }

  private async send(
    method: string,
    url: string,
    body: string | FormData | undefined,
    headers: Record<string, string>,
    timeoutMs = this.timeoutMs,
    keepSession = false,
    noTokenRenewal = false,
  ): Promise<Response> {
    const token = this.session?.appToken ?? null;
    try {
      return await this.sendOnce(method, url, body, headers, timeoutMs, keepSession, token);
    } catch (e) {
      // 2026-12-01: the server could not read the token: renew it once and make the call again with the new one.
      if (!isAppTokenRefused(e) || noTokenRenewal || !(e as AppTokenRefusedError).unreadable || !(await this.renewSessionToken(token))) throw e;
      return this.sendOnce(method, url, body, headers, timeoutMs, keepSession, this.session?.appToken ?? null);
    }
  }

  private async sendOnce(
    method: string,
    url: string,
    body: string | FormData | undefined,
    headers: Record<string, string>,
    timeoutMs: number,
    keepSession: boolean,
    token: string | null,
  ): Promise<Response> {
    this.onRequest?.(method, url);
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    const all: Record<string, string> = { Accept: 'application/json', ...this.extraHeaders?.(), ...headers };
    if (token) all[APP_TOKEN_HEADER] = token;
    let res: Response;
    try {
      res = await this.fetchImpl(url, { method, body, headers: all, signal: controller.signal });
    } catch (e) {
      const aborted = controller.signal.aborted;
      throw new NetworkError(aborted ? 'timeout' : e instanceof Error ? e.message : String(e));
    } finally {
      clearTimeout(timer);
    }
    noteServerTime(res.headers?.get?.('Date'));
    if (!res.ok) {
      // The token refusal may come with an error status; its body decides.
      const text = await res.text().catch(() => '');
      this.checkSession(text.trim() === '' ? null : tryParse(text), keepSession, res.headers?.get?.(APP_TOKEN_HEADER) ?? null);
      // V4 answers unhandled errors with a legacy JSON body ({status:"0", errorMessage}); Retrofit still threw on
      // the status code, so the screens showed "HTTP 500 ...". Keep that.
      throw new ApiError(`HTTP ${res.status} ${res.statusText || STATUS_TEXT[res.status] || ''}`.trim(), res.status);
    }
    return res;
  }

  private async parse<T>(res: Response, keepSession = false): Promise<T> {
    const text = await res.text();
    if (text.trim() === '') throw new ApiError('Empty response', res.status);
    let body: unknown;
    try {
      body = JSON.parse(text);
    } catch {
      throw new ApiError('Invalid response from server', res.status);
    }
    this.checkSession(body, keepSession, res.headers?.get?.(APP_TOKEN_HEADER) ?? null);
    return body as T;
  }

  /**
   * The "sign-in has expired" refusal: the session ends (sign-out, login page) and the call fails as unsent; with
   * `keepSession`, or when the server says it could not read the token (`reason`, 2026-12-01), the call fails with
   * {@link AppTokenRefusedError} and the session goes on.
   */
  private checkSession(body: unknown, keepSession = false, reason: string | null = null) {
    if (!isSessionExpiredResponse(body)) return;
    if (isUnreadableTokenRefusal(reason)) throw new AppTokenRefusedError(SESSION_EXPIRED_MESSAGE, true);
    if (keepSession) throw new AppTokenRefusedError();
    this.session?.expire(SESSION_EXPIRED_MESSAGE);
    throw new SessionExpiredError();
  }
}

function tryParse(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}
