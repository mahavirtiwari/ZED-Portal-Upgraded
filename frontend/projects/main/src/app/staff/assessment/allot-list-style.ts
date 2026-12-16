import { Component, ViewEncapsulation } from '@angular/core';

/**
 * 2026-12-14 (the user approved the design): the Allot list's table. Column separators; the ZED ID as a pill and the place
 * with a pin; the SPOC's mobile and e-mail with icons; the mode under the level and Waiting under the date (no Size
 * column); the agency's stage as a chip with an icon on its own line, never broken in the middle of a word. A style-only
 * component without encapsulation keeps these out of the page component's style budget.
 */
@Component({
  selector: 'zed-allot-list-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .al-list > thead > tr > th + th { border-left: 1px solid rgba(255, 255, 255, .22); }
    .al-list > tbody > tr > td + td { border-left: 1px solid #e3ecec; }
    .al-list > tbody > tr > td { vertical-align: top; font-size: 13.5px; }
    .al-list .al-svg { flex: none; width: 13px; height: 13px; margin-top: 3px; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; }
    .al-list .al-id { display: inline-block; margin-top: 5px; padding: 1px 8px; border-radius: 6px; background: var(--zt-tint); color: var(--zt-dark); font-size: 11.5px; font-weight: 700; }
    .al-list .al-addr { display: flex; gap: 5px; max-width: 260px; margin-top: 6px; color: #5f6f70; font-size: 12px; line-height: 1.4; white-space: normal; overflow-wrap: break-word; }
    .al-list .al-addr .al-svg { color: #7d9294; margin-top: 2px; }
    .al-list .al-spoc .al-line { display: flex; gap: 6px; font-size: 12.5px; color: #4d6467; }
    .al-list .al-spoc .al-line .al-svg { color: #7d9294; }
    .al-list .al-mode { display: block; width: fit-content; margin-top: 8px; padding: 2px 9px; border-radius: 6px; background: #eef3f3; color: #3d5559;
      font-size: 12px; font-weight: 600; line-height: 1.4; }
    .al-list .al-date { display: block; font-weight: 600; white-space: nowrap; }
    .al-list .al-wait { display: inline-block; margin-top: 6px; white-space: nowrap; }
    .al-list .al-stage { display: flex; gap: 6px; align-items: flex-start; width: fit-content; max-width: 100%; margin-top: 8px; padding: 5px 9px; border-radius: 9px;
      background: #eef3f3; color: #3d5559; font-size: 12px; font-weight: 600; line-height: 1.4; white-space: normal; word-break: normal; overflow-wrap: normal; }
    .al-list .al-stage .al-svg { width: 14px; height: 14px; margin-top: 1px; }
    .al-list .al-stage[data-tone='warn'] { background: #fdf1dc; color: #7a4f05; }
    .al-list .al-stage[data-tone='info'] { background: #e6f0fb; color: #24508f; }
    .al-list .al-stage[data-tone='good'] { background: #e3f4ea; color: #1f7a45; }
    .al-list .al-stage[data-tone='bad'] { background: #fbe7e5; color: #a8372c; }
  `,
})
export class AllotListStyle {}
