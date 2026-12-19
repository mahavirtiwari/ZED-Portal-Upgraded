/**
 * 2026-12-19 (security audit L-10): the token of an e-mailed or app-handed link (feedback, MIS, report). New links carry it in the
 * address's fragment (#t=…), which browsers never send to the server or in a Referer; links already sent carry it as ?t=… and keep
 * working. Once read it leaves the address bar and history (history.replaceState) and goes to the API in a header, never in the
 * API address (server logs). It is kept in this tab's sessionStorage so that reloading the page still works.
 */
export const LINK_TOKEN_HEADER = 'X-Zed-Link-Token';

const STORE_PREFIX = 'zed.linkToken:';

/**
 * The link's token: from #t=, else ?t= (the router's <code>fromQuery</code> / <code>fragment</code> when it already read them),
 * else the one this tab kept for this page.
 */
export function takeLinkToken(fromQuery?: string | null, fragment?: string | null): string {
  const key = STORE_PREFIX + location.pathname;
  const url = new URL(location.href);
  const hash = new URLSearchParams(url.hash.replace(/^#/, ''));
  const routed = new URLSearchParams(fragment ?? '');
  const token = (hash.get('t') || routed.get('t') || fromQuery || url.searchParams.get('t') || '').trim();
  if (token) {
    if (hash.has('t')) url.hash = '';
    url.searchParams.delete('t');
    try {
      history.replaceState(history.state, '', url.pathname + url.search + url.hash);
    } catch {
      // Not allowed here: the address keeps the token, as before.
    }
    try {
      sessionStorage.setItem(key, token);
    } catch {
      // Storage blocked: a reload asks for the link again.
    }
    return token;
  }
  try {
    return sessionStorage.getItem(key) ?? '';
  } catch {
    return '';
  }
}

/** The header that carries a link token to the API. */
export function linkTokenHeaders(token: string): Record<string, string> {
  return { [LINK_TOKEN_HEADER]: token };
}
