/**
 * 2026-12-15 (the user, approved NC design "step by step"): the message over an NC round on the Assessment Details page: what
 * the round waits for and what Final Submit will do. A thin full border and tint, no stripe.
 */
export const NC_BANNER_STYLES = `
  .zc-nc-banner { margin: 10px 0 14px; padding: 10px 14px; border: 1px solid #e9cf9c; border-radius: 10px; background: #fff; color: #5b3b00; font-size: 13.5px; overflow-wrap: anywhere; }
  .zc-nc-banner[data-kind='review'] { border-color: #b9cbe8; color: #1f3c66; }
  .zc-nc-banner[data-kind='next'] { border-color: #9fd3b0; color: #17502c; }
  .zc-nc-banner[data-kind='last'] { border-color: #f0b9b2; color: #7c2219; }
  .zc-nc-banner[data-kind='rejected'] { border-color: #f0b9b2; background: #fdecea; color: #7c2219; }
  .zc-nc-banner[data-kind='done'] { border-color: #9fd3b0; background: #e8f6ec; color: #17502c; }
`;
