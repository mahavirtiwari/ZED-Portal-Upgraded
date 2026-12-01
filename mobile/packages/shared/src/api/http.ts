/**
 * HTTP client for the V4 mobile API, with the legacy apps' conventions (Retrofit + Gson + OkHttp):
 * JSON bodies, multipart uploads, 60 s timeouts.
 *
 * New in V4 (audit C1): after sign-in every call, JSON and multipart alike, carries the app sign-in token in the
 * `X-Zed-App-Token` header ({@link HttpClient.useSession}); none is sent while there is no token (before sign-in, or
 * an older server that answered none). A refusal with the "sign-in has expired" text ends the session.
 *
 * Errors keep what the legacy screens showed: an HTTP error status becomes "HTTP <code> <message>"
 * (Retrofit's HttpException text), a failed connection is a {@link NetworkError} (the sync queue retries
 * those later instead of treating them as a refusal).
 */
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
  constructor(message: string = SESSION_EXPIRED_MESSAGE) {
    super(message, 401);
    this.name = 'AppTokenRefusedError';
  }
}

export function isAppTokenRefused(e: unknown): e is AppTokenRefusedError {
  return e instanceof AppTokenRefusedError || (e instanceof Error && e.name === 'AppTokenRefusedError');
}

/** HTTP header of the app sign-in token. */
export const APP_TOKEN_HEADER = 'X-Zed-App-Token';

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

  constructor(options: HttpClientOptions = {}) {
    this.timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS;
    this.fetchImpl = options.fetchImpl ?? ((input, init) => fetch(input, init));
    this.onRequest = options.onRequest;
  }

  /** Sends the session's token with every call and reports the server's refusal of it to the session. */
  useSession(session: AppTokenSource | null): void {
    this.session = session;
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

  /** JSON body as Gson wrote it: null fields left out. */
  async postJson<T>(url: string, body: unknown): Promise<T> {
    // 2026-12-01: text saved on the device before the boxes dropped emoji leaves without them (the API refuses them).
    const json = JSON.stringify(body, (_k, v) => (v === null ? undefined : typeof v === 'string' ? stripEmoji(v) : v));
    return this.parse<T>(await this.send('POST', url, json, { 'Content-Type': 'application/json; charset=UTF-8' }));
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
  ) {
    this.onRequest?.(method, url);
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    const token = this.session?.appToken;
    const all: Record<string, string> = { Accept: 'application/json', ...headers };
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
    if (!res.ok) {
      // The token refusal may come with an error status; its body decides.
      const text = await res.text().catch(() => '');
      this.checkSession(text.trim() === '' ? null : tryParse(text), keepSession);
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
    this.checkSession(body, keepSession);
    return body as T;
  }

  /**
   * The "sign-in has expired" refusal: the session ends (sign-out, login page) and the call fails as unsent; with
   * `keepSession` the call fails with {@link AppTokenRefusedError} and the session goes on.
   */
  private checkSession(body: unknown, keepSession = false) {
    if (!isSessionExpiredResponse(body)) return;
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
