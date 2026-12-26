import { Component, ViewEncapsulation } from '@angular/core';

/**
 * 2026-12-14 (the user approved the Parameters design): the handholding Parameters tab's milestone panels, styled as the
 * assessment's checkpoint cards (_cp-card.scss) but one full-width panel per milestone section, one below the other.
 * Its own lazy sheet (not encapsulated, scoped by .mp-*), so the milestone page's sheet stays under its size budget and the
 * global styles under the 1 MB initial bundle.
 */
@Component({
  selector: 'zed-ms-param-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    zed-ms-param-style { display: none; }
    .mp-trail { display: inline-flex; align-items: center; gap: 4px; flex: none; margin-left: auto; }
    .mp-trail i { font-style: normal; color: #6f8487; font-size: 12px; }
    .mp-trail .zp-chip { white-space: nowrap; }
    /* 2026-12-26: on a phone the three results took the title's room and broke its words; they go on a line of their own. */
    @media (max-width: 575.98px) { .mp-trail { flex: 0 0 100%; margin-left: 0; } }
    .mp-body { display: flex; flex-direction: column; gap: 12px; padding: 12px 14px 14px; }
    .mp-body .mp-panel { display: block; grid-row: auto; border: 1px solid #dfe9ea; border-radius: 10px; overflow: hidden; background: #fff; }
    .mp-panel .cpk-st-h { background: #e8f5ec; color: #1f6a3b; border-bottom: 2px solid #2f8a4f; }
    .mp-panel .cpk-st-h small { margin-left: auto; font-weight: 400; font-size: 12px; color: #4d6467; }
    .mp-plan .cpk-st-h { background: var(--zt-tint); color: var(--zt-dark); border-bottom-color: var(--zt-mid); }
    .mp-tech .cpk-st-h { background: #fbf4e6; color: #6b4a10; border-bottom-color: #c08a2b; }
    .mp-review .cpk-st-h { background: #f3eefa; color: #4b2f7a; border-bottom-color: #7a56b8; }
    .mp-panel .cpk-kvr { grid-template-columns: 170px minmax(0, 1fr); }
    .mp-panel .cpk-kvr:last-child { border-bottom: 0; }
    .mp-cps > .cpk-card:first-of-type { margin-top: 6px; }
    .mp-cps .cpk-card .cpk-kvr { grid-template-columns: 150px minmax(0, 1fr); }
    .mp-cps .cpk-card .cpk-kvr:last-child { border-bottom: 0; }
    .mp-sub { margin-top: 10px; border: 1px solid #dfe9ea; border-radius: 10px; overflow: hidden; }
    .mp-sub .cpk-blk { border-bottom: 0; }
    .mp-panel .cpk-evn small.mp-miss { color: #a3271b; font-weight: 600; }
    .mp-panel .cpk-list li + li { margin-top: 2px; }
    .mp-ano { margin-right: 8px; }
    .mp-wait { border: 1px dashed #c9d8d9; border-radius: 10px; padding: 9px 12px; color: #5c7072; font-size: 13px; }
    @media (max-width: 700px) { .mp-panel .cpk-kvr, .mp-cps .cpk-card .cpk-kvr { grid-template-columns: minmax(0, 1fr); row-gap: 4px; } }
  `,
})
export class MilestoneParamStyle {}
