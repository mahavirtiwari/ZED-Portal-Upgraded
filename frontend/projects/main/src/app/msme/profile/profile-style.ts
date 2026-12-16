import { Component, ViewEncapsulation } from '@angular/core';

/**
 * 2026-12-14 (the user approved the Enterprise profile redesign, without the completeness ring): the header in a teal
 * band, each section heading in its colour band with a filled icon box (Enterprise teal, Contact blue, Units / plants
 * amber), the details as a grid with separators, the selected unit in amber and the NIC levels as coloured code chips.
 * A style-only component without encapsulation keeps profile.scss within its budget; every rule starts at .pp so it stays
 * on this page.
 */
@Component({
  selector: 'zed-profile-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .pp .pc.hero { border: 0; background: linear-gradient(120deg, var(--zt-dark), var(--zt-mid2) 60%, var(--zt-mid)); color: #fff; }
    .pp .pc.hero .hero-text h3 { color: #fff; font-size: 21px; }
    .pp .pc.hero .hero-ent { color: var(--zt-soft); }
    .pp .pc.hero .chip { background: rgba(255, 255, 255, .16); color: #fff; }
    .pp .pc.hero .chip-size { background: #fdf1d9; color: #875300; }
    .pp .pc.hero .chip-cert { background: #e3f4e8; color: #1f7a41; }
    .pp .pc.hero .btn.dl, .pp .pc.hero .btn.dl:hover { background: #fff; border-color: #fff; color: var(--zt-dark); font-weight: 700; }
    .pp .pc .pc-head { --ph-bg: var(--zt-tint); --ph-ink: var(--zt-ink); --ph-fill: var(--zt-dark); --ph-line: var(--zt-soft-2);
      background: var(--ph-bg); border-bottom-color: var(--ph-line); border-radius: 14px 14px 0 0; }
    .pp .pc .pc-head[data-tone='blue'] { --ph-bg: #e8f1fb; --ph-ink: var(--zt-dark); --ph-fill: #2f6fb0; --ph-line: #d3e3f4; }
    .pp .pc .pc-head[data-tone='amber'] { --ph-bg: #fdf3e1; --ph-ink: #6b4a10; --ph-fill: #c08a2b; --ph-line: #f1dfbb; }
    .pp .pc .pc-head h3 { color: var(--ph-ink); font-size: 17px; }
    .pp .pc .pc-head .pc-ic { width: 34px; height: 34px; border-radius: 10px; background: var(--ph-fill); }
    .pp .pc .pc-head .pc-ic svg { color: #fff; }
    .pp .pc .pc-head .ro { background: #fff; color: var(--ph-ink); border: 1px solid var(--ph-line); }
    .pp .pc .pc-head .lnk { padding: 6px 12px; border-radius: 8px; background: #fff; border: 1px solid var(--ph-line); color: var(--ph-ink); }
    .pp .pc .fields { gap: 0; padding: 0; }
    .pp .pc .fields > div { padding: 14px 24px; border-top: 1px solid #edf2f2; min-width: 0; }
    .pp .pc .fields > div:nth-child(-n+2) { border-top: 0; }
    .pp .pc .fields > div:nth-child(odd) { border-right: 1px solid #edf2f2; }
    .pp .pc .fields dd { font-size: 14.5px; }
    .pp .pc .ok { padding: 1px 9px; border-radius: 999px; background: #e3f4e8; color: #1f7a41; }
    .pp .pc .unit { border: 2px solid #c08a2b; background: #fffaf0; }
    .pp .pc .unit .tag { background: #c08a2b; color: #fff; }
    .pp .pc .tree li { align-items: flex-start; margin-top: 6px; padding: 7px 10px; border-radius: 9px; background: var(--zt-tint); }
    .pp .pc .tree li::before { display: none; }
    .pp .pc .tree .lv1 { background: #f1f6fb; }
    .pp .pc .tree .lv2 { background: #f6f2fb; }
    .pp .pc .tree .lv3 { background: #fdf6ea; }
    .pp .pc .tree li b { padding: 0 8px; border-radius: 6px; background: var(--zt-dark); color: #fff; font-size: 12.5px; line-height: 20px; }
    .pp .pc .tree .lv1 b { background: #2f6fb0; }
    .pp .pc .tree .lv2 b { background: #7a56b8; }
    .pp .pc .tree .lv3 b { background: #c08a2b; }
    @media (max-width: 767.98px) {
      .pp .pc .fields > div { padding: 12px 16px; border-right: 0 !important; }
      .pp .pc .fields > div:nth-child(2) { border-top: 1px solid #edf2f2; }
    }
  `,
})
export class ProfileStyle {}
