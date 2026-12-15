/**
 * 2026-12-15 (the user: "Please check overfloating"): a long unbroken word typed in a free-text box (e.g. "okayyyy…" in the site
 * assessor's final remarks) ran past the card and gave the details page a sideways scrollbar. On the details pages (site,
 * desktop, remote, handholding milestone, and the surveillance tabs inside the site page) every text wraps a word that does not
 * fit, and the free-text boxes (remarks, OFI comments, action items, NC messages, meeting remarks, notes, checkpoint texts,
 * confirmation items, table cells) may break it anywhere, so they never widen their card.
 */
export const FREE_TEXT_STYLES = `
  :host { overflow-wrap: break-word; }
  :host ::ng-deep :is(p, dd, li, td, .alert, .zm-remarks, .zm-ofi-text, .zb-text, .zp-msg-text, .cpk-kvv, .cpk-text, .sa-final-remarks-text, .final-remarks) { overflow-wrap: anywhere; }
`;
