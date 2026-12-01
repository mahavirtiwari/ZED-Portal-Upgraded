import { LocationStrategy } from '@angular/common';
import { inject } from '@angular/core';
import { NavigationError } from '@angular/router';

/** The browsers' messages for a lazy screen's script file that could not be fetched (Chrome / Edge, Firefox, Safari, webpack). */
const STALE_BUILD = /Failed to fetch dynamically imported module|error loading dynamically imported module|Importing a module script failed|ChunkLoadError|Loading chunk [\w-]+ failed/i;

/** The last address reloaded and when, so a script file that is really missing is reloaded once, not for ever. */
const LAST_RELOAD_KEY = 'zed.staleBuildReload';
const RETRY_AFTER_MS = 60_000;

export function isStaleBuildError(error: unknown): boolean {
  const message = error instanceof Error ? `${error.name} ${error.message}` : String(error ?? '');
  return STALE_BUILD.test(message);
}

/**
 * 2026-12-01 (zedv3, assessor: "View MSME profile option in assessor login is not working"): a tab opened before a deployment
 * still knows the old build's script file names; opening a screen that was not loaded yet (a row menu's "View MSME profile")
 * asked for a file the new build no longer has, the navigation failed and nothing happened. Such a failure now loads the
 * address in full, which brings the new build (index.html is served "no-cache"); once a minute per address at most.
 * Any other navigation error is left to the router (returns false).
 */
export function reloadOnStaleBuild(
  event: NavigationError,
  location: LocationStrategy = inject(LocationStrategy),
  storage: Pick<Storage, 'getItem' | 'setItem'> = sessionStorage,
  go: (href: string) => void = (href) => window.location.assign(href),
  now: number = Date.now(),
): boolean {
  if (!isStaleBuildError(event.error)) return false;
  const href = location.prepareExternalUrl(event.url);
  try {
    const last = JSON.parse(storage.getItem(LAST_RELOAD_KEY) ?? 'null') as { href?: string; at?: number } | null;
    if (last?.href === href && now - (last.at ?? 0) < RETRY_AFTER_MS) return false;
    storage.setItem(LAST_RELOAD_KEY, JSON.stringify({ href, at: now }));
  } catch {
    // Storage blocked: no reload, which could not be limited.
    return false;
  }
  go(href);
  return true;
}
