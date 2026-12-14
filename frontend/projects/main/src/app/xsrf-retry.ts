import { HttpErrorResponse, HttpHeaders, HttpInterceptorFn, HttpRequest, HttpResponse, HttpXsrfTokenExtractor } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { catchError, last, switchMap, tap, throwError } from 'rxjs';
import { apiBasePath } from './api-base';

/** The start of the API's answer when the anti-forgery check fails (ValidateAntiforgeryFilter on the server). */
export const XSRF_EXPIRED_TITLE = 'Your session token has expired';
const XSRF_HEADER = 'X-XSRF-TOKEN';

/** The token this portal's API issued last, from its X-XSRF-TOKEN answer header (ZedAuthentication.IssueXsrfCookie). */
let issued: string | null = null;
const note = (h: HttpHeaders): void => {
  issued = h.get(XSRF_HEADER) ?? issued;
};
/** Specs only: forget the token. */
export const resetIssuedXsrfToken = (): void => {
  issued = null;
};

/**
 * 2026-12-15 (the user: "Your session token has expired" on the first Consultancy sign-in, again after the retry below):
 * the browser holds a token cookie of the same name for each portal on the domain (main's at "/", Consultancy's at
 * /Consultancy), plus any left by an earlier session, and reading the cookie could give the wrong one. The token sent is
 * now the one this portal's API itself issued last (its answer header); the cookie only until the first answer.
 */
@Injectable()
export class IssuedXsrfTokenExtractor extends HttpXsrfTokenExtractor {
  getToken(): string | null {
    const m = /(?:^|;\s*)XSRF-TOKEN=([^;]*)/.exec(document.cookie);
    return issued ?? (m ? decodeURIComponent(m[1]) : null);
  }
}

/**
 * 2026-12-10 (the user: "Your session token has expired" on the Consultancy login right after entering the ID and password):
 * the page's anti-forgery token was out of date. It was bound to an earlier session that had ended, or main's logout in
 * another tab had removed this portal's token cookies. When the API refuses a change for that reason, this fetches a fresh
 * token (any GET of this portal's API issues one) and sends the request once more with it, instead of asking the user to
 * refresh. Only this portal's own API (the Admin's switched calls to the other portals sign in there on their own), and
 * only once: a second refusal reaches the page as before. Every answer of this portal's API notes the token it issued.
 */
export const xsrfRetryInterceptor: HttpInterceptorFn = (req, next) => {
  const own = apiBasePath() + '/api/';
  if (!req.url.startsWith(own)) return next(req);
  const send = (r: HttpRequest<unknown>) =>
    next(r).pipe(tap({ next: (e) => e instanceof HttpResponse && note(e.headers), error: (e) => e instanceof HttpErrorResponse && note(e.headers) }));
  if (req.method === 'GET' || req.method === 'HEAD') return send(req);
  const tokens = inject(HttpXsrfTokenExtractor);
  return send(req).pipe(
    catchError((err: unknown) => {
      if (!isXsrfRefusal(err)) return throwError(() => err);
      return send(new HttpRequest('GET', own + 'auth/me')).pipe(
        last(),   // the response (the stream starts with the "sent" event)
        catchError(() => throwError(() => err)),
        // The GET's answer carries the new token; the original request goes again with it.
        switchMap(() => {
          const token = tokens.getToken();
          return send(token ? req.clone({ setHeaders: { [XSRF_HEADER]: token } }) : req);
        }),
      );
    }),
  );
};

/** A 400 of the anti-forgery check (not any other "bad request"). */
export function isXsrfRefusal(err: unknown): boolean {
  if (!(err instanceof HttpErrorResponse) || err.status !== 400) return false;
  const title = (err.error as { title?: unknown } | null)?.title;
  return typeof title === 'string' && title.startsWith(XSRF_EXPIRED_TITLE);
}
