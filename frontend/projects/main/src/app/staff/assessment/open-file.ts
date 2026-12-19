/**
 * 2026-12-15 (the user: "whenever I am clicking on view, it is showing some script, not the picture"): a file link opened a tab with
 * the server's error text when the file is not on the server. The file is asked for first (one byte): 'missing' when it is not there
 * (no tab stays open), else it is opened in a new tab ('opened'). A Ctrl / middle click opens the link as before ('default').
 */
/**
 * 2026-12-19 (security audit I-10): only web (http/https, relative to the page) and blob: addresses are opened; anything else
 * (javascript:, data:, …) would run in a tab of the portal's origin. Null when the address is not one of those.
 */
export function safeFileUrl(url: string | null | undefined): string | null {
  if (!url || typeof url !== 'string') return null;
  try {
    const u = new URL(url.trim(), location.href);
    return u.protocol === 'https:' || u.protocol === 'http:' || u.protocol === 'blob:' ? u.href : null;
  } catch {
    return null;
  }
}

export async function openFileChecked(ev: MouseEvent, raw: string | null | undefined): Promise<'opened' | 'missing' | 'default'> {
  const url = safeFileUrl(raw);
  if (raw && !url) {
    ev.preventDefault();
    return 'missing';
  }
  if (!url || ev.button !== 0 || ev.ctrlKey || ev.metaKey || ev.shiftKey || typeof fetch !== 'function') return 'default';
  ev.preventDefault();
  // Opened at once (still the click), filled in once the file is known to be there.
  const tab = window.open('', '_blank');
  if (tab) tab.opener = null;
  let found = true;
  try {
    found = (await fetch(url, { headers: { Range: 'bytes=0-0' }, credentials: 'same-origin' })).ok;
  } catch {
    found = true; // No answer: let the tab try.
  }
  if (!found) {
    tab?.close();
    return 'missing';
  }
  if (tab) tab.location.href = url;
  else window.open(url, '_blank', 'noopener');
  return 'opened';
}
