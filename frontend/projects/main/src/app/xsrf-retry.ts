import { HttpErrorResponse, HttpInterceptorFn, HttpRequest, HttpXsrfTokenExtractor } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, last, switchMap, throwError } from 'rxjs';
import { apiBasePath } from './api-base';

/** The start of the API's answer when the anti-forgery check fails (ValidateAntiforgeryFilter on the server). */
export const XSRF_EXPIRED_TITLE = 'Your session token has expired';

/**
 * 2026-12-10 (the user: "Your session token has expired" on the Consultancy login right after entering the ID and password):
 * the page's anti-forgery token was out of date. It was bound to an earlier session that had ended, or main's logout in
 * another tab had removed this portal's token cookies. When the API refuses a change for that reason, this fetches a fresh
 * token (any GET of this portal's API issues one) and sends the request once more with it, instead of asking the user to
 * refresh. Only this portal's own API (the Admin's switched calls to the other portals sign in there on their own), and
 * only once: a second refusal reaches the page as before.
 */
export const xsrfRetryInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method === 'GET' || req.method === 'HEAD') return next(req);
  const own = apiBasePath() + '/api/';
  if (!req.url.startsWith(own)) return next(req);
  const tokens = inject(HttpXsrfTokenExtractor);
  return next(req).pipe(
    catchError((err: unknown) => {
      if (!isXsrfRefusal(err)) return throwError(() => err);
      return next(new HttpRequest('GET', own + 'auth/me')).pipe(
        last(),   // the response (the stream starts with the "sent" event)
        // The token's cookie is set by the GET's response; the original request goes again with the new token.
        catchError(() => throwError(() => err)),
        switchMap(() => {
          const token = tokens.getToken();
          return next(token ? req.clone({ setHeaders: { 'X-XSRF-TOKEN': token } }) : req);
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
