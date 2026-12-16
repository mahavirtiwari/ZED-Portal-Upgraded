import { Component, ViewEncapsulation } from '@angular/core';

/**
 * 2026-12-14 (the user approved design v2): the styles of the MSME "Basic information and documents" page and its pop-ups
 * (answer cards titled with their own labels, photo tiles, ESG question cards, document rows, the photo viewer). A style-only
 * component without encapsulation keeps them lazy with the page and out of the page component's style budget.
 */
@Component({
  selector: 'zed-basic-info-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .report-v2 .nav-tabs .nav-link { display: inline-flex; align-items: center; gap: 8px; }
    .report-v2 .nav-tabs .bi-svg { width: 16px; height: 16px; }
    /* 2026-12-14 (the user approved option A): segmented tabs on a light strip, every tab at full strength, the chosen one dark
       teal. The legacy ".zed-tabs" strip (teal bar, tabs faded to 40%) is outweighed by an id. */
    .nav.nav-tabs.bi-seg:not(#zed-y) { display: flex; flex-wrap: wrap; gap: 6px; width: fit-content; max-width: 100%; margin: 0 0 16px; padding: 6px;
      background: var(--zt-tint-2); border: 1px solid #d6e6e7; border-radius: 14px; }
    .bi-seg .nav-item { margin: 0; }
    .bi-seg .nav-link:not(#zed-y) { display: inline-flex; align-items: center; gap: 8px; margin: 0; padding: 10px 18px; border: 0; border-radius: 10px;
      background: transparent; color: var(--zt-dark); font-size: 14px; font-weight: 700; opacity: 1; box-shadow: none; text-transform: none; }
    .bi-seg .nav-link:not(#zed-y):hover { background: #fff; color: var(--zt-dark); }
    .bi-seg .nav-link.active:not(#zed-y) { background: var(--zt-dark); color: #fff; box-shadow: 0 2px 6px rgba(31, 92, 97, .25); }
    .bi-seg .nav-link:not(#zed-y):focus-visible { outline: 2px solid var(--zt-mid2); outline-offset: 2px; }
    .bi-seg .nav-link .bi-svg { width: 17px; height: 17px; }
    .bi-seg .nav-link:not(#zed-y)::after, .bi-seg .nav-link:not(#zed-y)::before { content: none; display: none; }
    .bi-svg { width: 100%; height: 100%; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; }
    .bi-pane { padding: 0; }
    .zp-cp.bi-cpn { grid-template-columns: 22px minmax(0, 1fr) auto; }
    .zp-cp.bi-cpn > .zp-cp-no { margin-top: 1px; }
    .bi-grid { display: grid; gap: 12px; margin-bottom: 12px; }
    .bi-g2 { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .bi-g3 { grid-template-columns: repeat(3, minmax(0, 1fr)); }
    .bi-g4 { grid-template-columns: repeat(4, minmax(0, 1fr)); }
    .bi-card { border: 1px solid #dbe6e7; border-radius: 14px; background: #fff; overflow: hidden; min-width: 0; }
    .bi-head { display: flex; align-items: center; gap: 10px; margin: 0; padding: 10px 14px; background: var(--zt-tint-2); border-bottom: 1px solid #e2eced;
      font-size: 14px; font-weight: 600; line-height: 20px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .bi-ic { flex: none; display: grid; place-items: center; width: 28px; height: 28px; padding: 6px; border-radius: 8px; color: #fff; }
    .bi-teal { background: var(--zt-dark); } .bi-blue { background: #2f6fb0; } .bi-amber { background: #c08a2b; }
    .bi-purple { background: #7a56b8; } .bi-green { background: #2f8a4f; }
    .bi-body { padding: 12px 14px; }
    .bi-val { font-size: 15px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .bi-dash { color: #6f8487; font-weight: 700; }
    .bi-empty { border: 1px dashed #cfdcdd; border-radius: 10px; padding: 22px; text-align: center; color: #6f8487; font-weight: 700; }
    .bi-chip { display: inline-flex; align-items: center; border-radius: 999px; padding: 2px 12px; font-size: 12.5px; font-weight: 700;
      white-space: nowrap; background: #eef3f3; color: #3d5559; }
    .bi-yes { background: #e3f4e8; color: #1f7a41; } .bi-no { background: #fde4e1; color: #a3271b; }
    .bi-tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 10px; }
    .bi-tile { margin: 0; border: 1px solid #dbe6e7; border-radius: 10px; overflow: hidden; }
    /* 2026-12-14 (the user, zedv3 product pop-up: a tall phone photo stretched its box and the View button): the picture is laid
       over its 4:3 box (absolute), so a large photo can no longer grow the box; View keeps its own size in the corner. */
    .bi-tile-im { position: relative; aspect-ratio: 4 / 3; overflow: hidden; background: #eef3f3; }
    .bi-tile-im img, .bi-shot img { position: absolute; inset: 0; display: block; width: 100%; height: 100%; object-fit: cover; }
    /* The legacy ".zed-legacy .btn { top: 0 }" pinned its top (zedv3): an id's weight wins over it. */
    .bi-tile-im .btn:not(#zed-y), .bi-shot .btn:not(#zed-y) { position: absolute; inset: auto 8px 8px auto; width: auto; height: auto; place-self: end; z-index: 1;
      padding: 3px 12px; font-size: 12px; line-height: 1.5; }
    .bi-tile figcaption { padding: 7px 9px; font-size: 12px; line-height: 17px; color: #4d6467; overflow-wrap: anywhere; }
    .bi-list { display: flex; flex-direction: column; gap: 8px; }
    .bi-item { display: flex; align-items: center; gap: 12px; border: 1px solid #e2eaeb; border-radius: 10px; padding: 8px 10px; }
    .bi-item b { flex: 1; min-width: 0; font-size: 14.5px; overflow-wrap: anywhere; }
    .bi-thumb { flex: none; width: 48px; height: 48px; border-radius: 8px; object-fit: cover; }
    .bi-thumb-ic { display: grid; place-items: center; padding: 12px; background: #fdf3e1; color: #c08a2b; }
    .bi-sub { margin: 12px 0 6px; font-size: 11.5px; font-weight: 700; letter-spacing: .5px; text-transform: uppercase; color: #4d6467; }
    @media (max-width: 991.98px) { .bi-g3, .bi-g4 { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @media (max-width: 575.98px) {
      .bi-g2, .bi-g3, .bi-g4 { grid-template-columns: minmax(0, 1fr); }
    }
  `,
})
export class BasicInfoStyle {}

/** The pop-ups of the page (product, raw material, image preview), as their own style-only component for the same reason. */
@Component({
  selector: 'zed-basic-info-popup-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .bi-modal { border: 0; border-radius: 16px; overflow: hidden; }
    .bi-mh { display: flex; align-items: center; gap: 10px; padding: 12px 16px; background: linear-gradient(90deg, var(--zt-dark), var(--zt-mid2)); color: #fff; }
    .bi-mh-amber { background: linear-gradient(90deg, #8a6216, #c08a2b); }
    .bi-mh-ic { flex: none; display: grid; place-items: center; width: 30px; height: 30px; padding: 7px; border-radius: 9px; background: rgba(255, 255, 255, .16); }
    .bi-mh-title { flex: 1; min-width: 0; margin: 0; font-size: 16px; font-weight: 700; color: #fff; overflow-wrap: anywhere; }
    .bi-modal .bi-x { flex: none; display: grid; place-items: center; width: 32px; height: 32px; padding: 8px; border-radius: 8px;
      background: rgba(255, 255, 255, .16); color: #fff; }
    .bi-modal .modal-body > .bi-card { margin-bottom: 12px; }
    .bi-modal .bi-grid { margin-bottom: 0; }
    .bi-shot { position: relative; aspect-ratio: 4 / 3; overflow: hidden; display: grid; place-items: center; background: #eef3f3; }
    .bi-shot-pdf { background: #fdecea; color: #b8392f; }
    .bi-shot-pdf > .bi-svg { width: 44px; height: 44px; }
    .bi-facts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; }
    .bi-fact { border: 1px solid #e2eaeb; border-radius: 12px; padding: 10px 12px; background: #f7fafa; overflow-wrap: anywhere; }
    .bi-fact small { display: block; margin-bottom: 3px; font-size: 12px; color: #5c7072; } .bi-fact b { font-size: 15px; }
    .bi-viewer { position: relative; display: grid; place-items: center; min-height: 320px; padding: 16px 64px; background: #101c1d; }
    .bi-viewer > img { max-width: 100%; max-height: 62vh; border-radius: 6px; }
    .bi-nav { position: absolute; top: 50%; transform: translateY(-50%); display: grid; place-items: center; width: 40px; height: 40px;
      padding: 10px; border: 0; border-radius: 50%; background: rgba(255, 255, 255, .92); color: var(--zt-ink); }
    .bi-prev { left: 12px; } .bi-next { right: 12px; }
    .bi-count { position: absolute; top: 10px; right: 14px; padding: 2px 10px; border-radius: 99px; background: rgba(0, 0, 0, .6); color: #fff; font-size: 12px; }
    .bi-mf { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 16px; padding: 10px 16px; border-top: 1px solid #e6eeee; font-size: 13px; color: #3d5559; }
    .bi-strip { display: flex; flex-wrap: wrap; gap: 6px; margin-left: auto; }
    .bi-strip button { padding: 0; border: 0; border-radius: 6px; background: none; opacity: .55; }
    .bi-strip button.on { opacity: 1; outline: 2px solid var(--zt-dark); outline-offset: 1px; }
    .bi-strip img { display: block; width: 58px; height: 44px; border-radius: 6px; object-fit: cover; }
    @media (max-width: 575.98px) { .bi-facts { grid-template-columns: minmax(0, 1fr); } .bi-viewer { padding: 12px 52px; } }
  `,
})
export class BasicInfoPopupStyle {}

/** The ESG / Social question cards and the document rows of the page, as their own style-only component for the same reason. */
@Component({
  selector: 'zed-basic-info-list-style',
  template: '',
  encapsulation: ViewEncapsulation.None,
  styles: `
    .bi-esg { background: #fff; border: 1px solid #dbe6e7; border-radius: 14px; padding: 14px; margin-bottom: 12px; }
    .bi-esg-head { display: flex; align-items: center; gap: 10px; margin: 0 0 10px; font-size: 15px; font-weight: 700; color: var(--zt-dark); }
    .bi-q { display: grid; grid-template-columns: 34px minmax(0, 1fr) auto; gap: 12px; align-items: start; border: 1px solid #e2eaeb;
      border-radius: 12px; padding: 10px 12px; margin-bottom: 8px; font-size: 13.5px; }
    .bi-qn { display: grid; place-items: center; width: 30px; height: 30px; border-radius: 8px; background: var(--zt-tint-2); color: var(--zt-dark); font-weight: 700; font-size: 12.5px; }
    .bi-dot::after { content: ''; width: 8px; height: 8px; border-radius: 50%; background: var(--zt-dark); }
    .bi-qt { padding-top: 5px; overflow-wrap: anywhere; }
    .bi-fu { display: flex; justify-content: space-between; align-items: center; gap: 12px; margin-top: 8px; padding: 7px 10px;
      border-left: 3px solid #9cc9c3; border-radius: 0 8px 8px 0; background: #f5f9f9; color: #3d5559; }
    .bi-fu .bi-val { font-size: 13.5px; }
    .bi-docs { display: flex; flex-direction: column; gap: 8px; }
    .bi-doc { display: flex; align-items: center; gap: 10px; padding: 9px 12px; border: 1px solid #e2eaeb; border-radius: 10px; background: #fff; }
    .bi-doc-ic { flex: none; display: grid; place-items: center; width: 34px; height: 34px; padding: 8px; border-radius: 9px; background: #fdecea; color: #b8392f; }
    .bi-doc-ok .bi-doc-ic { background: var(--zt-tint); color: var(--zt-dark); }
    .bi-doc-text { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .bi-doc-text b { font-weight: 600; } .bi-doc-text small { display: block; font-size: 12px; color: #6b8184; }
    @media (max-width: 575.98px) { .bi-q { grid-template-columns: minmax(0, 1fr) auto; } .bi-qn { display: none; } }
  `,
})
export class BasicInfoListStyle {}
