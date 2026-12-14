/**
 * 2026-12-15 (the user: "The list is for consultant. but the url is showing assessor ... in handholding module, please replace
 * assessment agency with Consultant organization and Assessors with Consultants"): on the Consultancy portal these screens
 * open at /staff/users/consultant-organisations, /consultants and /my-consultants; an old address (links, e-mails, bookmarks)
 * forwards to the new one. Only lazy code imports this file, so the start-up bundle does not grow.
 */
export const CONSULTANCY_PATHS: Readonly<Record<string, string>> = { agencies: 'consultant-organisations', assessors: 'consultants', 'my-assessors': 'my-consultants' };

/** The consultancy address of a screen path (menu links, tabs): "/staff/users/assessors/X" → "/staff/users/consultants/X"; other paths unchanged. */
export function consultancyAddress(url: string): string {
  return url.replace(/^(\/staff\/users\/)([^/?#;]+)/, (all, base: string, seg: string) => (CONSULTANCY_PATHS[seg] ? base + CONSULTANCY_PATHS[seg] : all));
}

/** The screen path of a consultancy address (the menus and sub-user screen ticks name the shared screens). */
export function consultancyScreen(url: string): string {
  const back = Object.fromEntries(Object.entries(CONSULTANCY_PATHS).map(([k, v]) => [v, k]));
  return url.replace(/^(\/staff\/users\/)([^/?#;]+)/, (all, base: string, seg: string) => (back[seg] ? base + back[seg] : all));
}
