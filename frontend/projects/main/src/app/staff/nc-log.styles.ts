/**
 * 2026-12-15 (the user: "follow the original section's design"): an NC round's entries (what raised it, the unit's reply, the
 * verdict) as the section's remarks blocks: one under the other, a thin full border, no chat bubbles, no coloured stripe.
 */
export const NC_LOG_STYLES = `
  .zp-nc-log { margin-top: 12px; }
  .zp-nc-log > div { display: grid; gap: 10px; }
  .zp-nc-entry { border: 1px solid #dfe7e8; border-radius: 10px; padding: 10px 12px; background: #fff; }
  .zp-nc-entry[data-from='msme'] { background: #f7f9f9; }
  .zp-nc-entry .zp-msg-body { display: grid; gap: 6px; }
`;
