import { Component, ViewEncapsulation } from '@angular/core';

/**
 * 2026-12-14 (the user approved the design, v2): the Allot DA Assessments page. The count tiles with an icon in a tinted box
 * and no side line (the chosen one bordered and tinted in its colour); the actions as one block of equal width, the main
 * action (Accept / Re-allot) on top and View details and the row menu outlined under it. The table itself takes the Allot
 * list's look (allot-list-style.ts). A style-only component without encapsulation keeps these out of the page's style budget;
 * the ":not(#zed-y)" gives the outlined buttons an id's weight over the staff skin's dark buttons (_admin-skin.scss).
 */
@Component({
  selector: 'zed-da-allot-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .da-tiles .lc-item[data-tone] { --dc: var(--zt-dark); --dbg: var(--zt-tint); min-height: 80px; padding-left: 80px; }
    .da-tiles .lc-item[data-tone='warn'] { --dc: #b7791f; --dbg: #fdf3e1; --di: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='none' stroke='black' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round'%3E%3Ccircle cx='12' cy='12' r='9'/%3E%3Cpath d='M12 7v5l3 2'/%3E%3C/svg%3E"); }
    .da-tiles .lc-item[data-tone='good'] { --dc: #2a8a4d; --dbg: #e3f4e8; --di: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='none' stroke='black' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round'%3E%3Ccircle cx='12' cy='8' r='4'/%3E%3Cpath d='M4 21a8 8 0 0 1 16 0M16 4l2 2 3-3'/%3E%3C/svg%3E"); }
    .da-tiles .lc-item[data-tone='bad'] { --dc: #b8392f; --dbg: #fbe7e5; --di: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='none' stroke='black' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round'%3E%3Ccircle cx='12' cy='12' r='9'/%3E%3Cpath d='M15 9l-6 6M9 9l6 6'/%3E%3C/svg%3E"); }
    .da-tiles .lc-item[data-tone]::before { content: ''; position: absolute; left: 18px; top: 50%; width: 44px; height: 44px; margin-top: -22px;
      border-radius: 12px; background: var(--dbg); }
    .da-tiles .lc-item[data-tone]::after { content: ''; position: absolute; left: 29px; top: 50%; width: 22px; height: 22px; margin-top: -11px;
      background: var(--dc); -webkit-mask: var(--di) center / contain no-repeat; mask: var(--di) center / contain no-repeat; }
    .da-tiles .lc-item[data-tone] b { color: var(--dc); }
    .da-tiles .lc-item[data-tone] .lc-label { font-size: 13px; font-weight: 600; color: #4d6467; }
    .da-tiles .lc-btn.on[data-tone]:not(#zed-y) { border: 2px solid var(--dc); padding: 13px 17px 13px 79px; background: var(--dbg); }
    .da-tiles .lc-btn.on[data-tone]::before { background: #fff; }

    .da-list > tbody > tr > td { padding: 14px; }
    .da-list .unit-cell > b { display: block; font-size: 14.5px; }
    .da-list .al-stage { margin-top: 0; }
    .da-list .al-spoc > b { display: block; margin-bottom: 4px; }
    .da-list .al-spoc .al-line { margin-top: 3px; }
    .da-list .da-mail { overflow-wrap: anywhere; }
    .da-list .da-more { font-size: 12px; font-weight: 700; vertical-align: baseline; }
    .da-list .da-none { color: #9aabad; }
    .da-list .sub { display: block; color: #6f8487; font-size: 12px; }

    .da-acts { display: grid; grid-template-columns: minmax(0, 1fr) 38px; gap: 8px; width: 176px; margin-left: auto; }
    .da-acts .da-act { display: inline-flex; align-items: center; justify-content: center; height: 38px; padding: 6px 10px; font-size: 13px;
      font-weight: 700; white-space: nowrap; }
    .da-acts .da-main { grid-column: 1 / -1; }
    .da-acts .btn.da-view:not(#zed-y) { background: #fff !important; border: 1px solid #b9d3d4 !important; color: var(--zt-dark) !important; }
    .da-acts .btn.da-view:not(#zed-y):hover { background: var(--zt-tint-2) !important; border-color: var(--zt-dark) !important; }
    .da-acts .rm-btn:not(#zed-y) { width: 38px; height: 38px; border: 1px solid #b9d3d4; border-radius: 9px; background: #fff; color: var(--zt-dark); }
    .da-acts .rm-btn:not(#zed-y):hover, .da-acts .rm-btn[aria-expanded='true']:not(#zed-y) { border-color: var(--zt-dark); background: var(--zt-tint-2); color: var(--zt-dark); }
  `,
})
export class DaAllotStyle {}
