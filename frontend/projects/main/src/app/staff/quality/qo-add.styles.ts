/**
 * 2026-12-15 (the user: "Please make it like a button"): the Master Admin's "Observation" on a requirement row of the Parameters
 * tabs (site and desktop details): a full dark button with a plus icon, never squeezed or cut. The row wraps it under the name
 * when there is no room, and a long word in the name wraps instead of widening the row. With the pages, not the global styles
 * (the initial bundle is at its 1 MB budget).
 */
export const QO_ADD_STYLES = `
  .zp-req-title { min-width: 0; }
  .zp-req-text { overflow-wrap: anywhere; }
  .zp-req .qo-add { display: inline-flex; align-items: center; gap: 6px; flex: none; max-width: 100%; min-height: 32px; border: 0; border-radius: 8px;
    background: var(--zt-ink); color: #fff; font-size: 13px; font-weight: 700; line-height: 1.2; padding: 6px 14px; white-space: nowrap; text-decoration: none; }
  .zp-req .qo-add:hover, .zp-req .qo-add:focus { background: var(--zt-ink); color: #fff; }
  .zp-req .qo-add svg { width: 14px; height: 14px; fill: none; stroke: currentColor; stroke-width: 2.6; stroke-linecap: round; }
`;
