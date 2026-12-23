import { Component, input, output } from '@angular/core';
import { HandholdingLevel } from './handholding.api';
import { TextPipe } from '../../content/page-text';

/** One point of a level card's milestone tracker (Baseline, Review 1, Review 2, Complete). */
export interface TrackPoint {
  label: string;
  done: boolean;
  now: boolean;
}

/** What one level card shows; the page works it out from the unit's handholding status. */
export interface LevelCardVm {
  code: HandholdingLevel;
  name: string;
  logo: string;
  chip: { label: string; tone: 'prog' | 'new' | 'done' };
  points: TrackPoint[];
  /** Not started and the server says it can be paid now: Apply leads to the payment. */
  canApply: boolean;
  /** Its milestones are open below (the card is outlined). */
  selected: boolean;
  /** 2026-12-16: shown but not open to the unit yet (ZED-X before Gold): why, in place of the tracker; no Apply. */
  lockedNote: string | null;
}

/**
 * 2026-11-17 (the user's Handholding support design): one handholding level open to the unit: its colour bar, badge,
 * "HANDHOLDING FOR <Level>", the status chip, the four-point milestone tracker, and Apply for a level not started yet.
 * The level whose milestones are shown below is outlined.
 */
@Component({
  selector: 'zed-hh-level-card',
  imports: [TextPipe],
  host: { class: 'd-block h-100' },
  template: `
    @let v = vm();
    <article class="hh-card hh-{{ v.code.toLowerCase() }}" [class.is-active]="v.selected" [class.is-locked]="!!v.lockedNote" [attr.data-level]="v.code" (click)="cardClick($event)">
      <div class="hh-top">
        <div class="hh-lead">
          <button type="button" class="hh-pick" [disabled]="!!v.lockedNote" [attr.aria-pressed]="v.selected" [attr.aria-label]="'Show {level} handholding milestones' | t: 'msme.handholding.levelCard.showAria' : { level: v.name }" (click)="pick.emit()">
            <span class="hh-badge"><img [src]="v.logo" alt="" /></span>
            <span class="hh-id"><small>{{ 'Handholding for' | t: 'msme.handholding.levelCard.eyebrowLabel' }}</small><strong class="hh-name">{{ v.name }}</strong></span>
          </button>
          <button type="button" class="hh-info" [attr.aria-label]="'About Handholding for {level} Level' | t: 'msme.handholding.levelCard.infoAria' : { level: v.name }" (click)="info.emit()"><img src="/Images/svgicons/infoIcon.svg" alt="" /></button>
        </div>
        <div class="hh-side">
          @if (v.lockedNote) {
          } @else if (v.canApply) {
            <button type="button" class="btn hh-apply" (click)="apply.emit()">{{ 'Apply' | t: 'msme.handholding.levelCard.applyButton' }}
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12h14M13 6l6 6-6 6" /></svg>
            </button>
          } @else if (v.selected) {
            <span class="hh-viewing">{{ 'Viewing below' | t: 'msme.handholding.levelCard.viewingLabel' }}</span>
          } @else {
            <button type="button" class="hh-link" (click)="pick.emit()">{{ 'View milestones' | t: 'msme.handholding.levelCard.viewButton' }}</button>
          }
        </div>
      </div>
      @if (v.lockedNote) {
        <p class="hh-chip is-lock"><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>{{ 'Locked' | t: 'msme.handholding.levelCard.chip.locked' }}</p>
        <p class="hh-lock-note" data-locked>{{ v.lockedNote }}</p>
      } @else {
      <p class="hh-chip is-{{ v.chip.tone }}">{{ v.chip.label }}</p>
      <ol class="hh-track" [attr.aria-label]="'{level} milestones' | t: 'msme.handholding.levelCard.trackAria' : { level: v.name }">
        @for (p of v.points; track p.label) {
          <li [class.done]="p.done" [class.now]="p.now" [attr.aria-current]="p.now ? 'step' : null"><span class="dot"></span><span class="lbl">{{ p.label }}</span></li>
        }
      </ol>
      }
    </article>
  `,
  // 2026-11-18 (the user's applicant designs): sizes and colours of zed-msme-04 (416 × 176 card, 14px corners, the 6px
  // level colour bar, the active card outlined in dark teal, dots centred over their labels).
  styles: `
    .hh-card { position: relative; height: 100%; min-height: 176px; background: #fff; border: 1px solid #a5abb0; border-radius: 14px;
      padding: 18px 24px 16px; box-shadow: 0 3px 10px rgba(23, 55, 59, .08); display: flex; flex-direction: column; gap: 0; }
    .hh-card.hh-gold { border-color: #c9a23f; }
    .hh-card.hh-zedx { border-color: var(--zt-mid2); }
    .hh-card.is-active { border: 2px solid var(--zt-dark); padding: 17px 23px 15px; }
    /* 2026-12-16: the whole card (tracker, chip, empty space) shows the level's milestones, not only the badge. */
    .hh-card:not(.is-locked) { cursor: pointer; }
    .hh-card:not(.is-locked):not(.is-active):hover { background: var(--zt-tint, #eef6f6); }
    .hh-top { display: flex; align-items: flex-start; justify-content: space-between; gap: 8px; }
    /* 2026-12-23 (the user): the "i" stands right after the level's name. */
    .hh-lead { display: flex; align-items: flex-end; gap: 4px; min-width: 0; }
    .hh-pick { display: flex; align-items: center; gap: 16px; min-width: 0; padding: 0; background: none; border: 0; text-align: left; cursor: pointer; }
    .hh-badge img { width: 48px; height: 48px; object-fit: contain; }
    .hh-id { display: flex; flex-direction: column; gap: 4px; min-width: 0; padding-top: 6px; }
    .hh-id small { font-size: 11px; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; color: #6f8487; line-height: 1.2; }
    .hh-name { font-size: 17px; font-weight: 700; color: var(--zt-ink); line-height: 1.25; overflow-wrap: anywhere; }
    .hh-side { display: flex; align-items: center; gap: 6px; flex: none; padding-top: 6px; }
    .hh-apply { display: inline-flex; align-items: center; gap: 6px; height: 34px; padding: 0 14px; font-size: 13px; font-weight: 700; border-radius: 9px; background: #fff;
      color: var(--zt-dark); border: 1.5px solid var(--zt-dark); text-transform: none; }
    .hh-apply:hover { background: var(--zt-tint); color: var(--zt-dark); border-color: var(--zt-dark); }
    .hh-apply svg { width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .hh-viewing { font-size: 11.5px; font-weight: 600; color: var(--zt-dark); }
    .hh-link { background: none; border: 0; padding: 0; font-size: 11.5px; font-weight: 600; color: var(--zt-dark); cursor: pointer; }
    .hh-info { flex: none; display: grid; place-items: center; width: 24px; height: 24px; margin-bottom: 1px; padding: 0; background: none; border: 0; border-radius: 50%; cursor: pointer; }
    .hh-info:hover { background: var(--zt-soft); }
    .hh-info img { width: 16px; filter: brightness(0) opacity(.45); } /* 2026-12-16: the icon is white; it was invisible on the card */
    .hh-chip { align-self: flex-start; margin: 4px 0 0 64px; font-size: 11px; font-weight: 700; letter-spacing: .04em; text-transform: uppercase; line-height: 22px;
      border-radius: 11px; padding: 0 14px; color: #6f8487; background: #ecf0f0; }
    .hh-chip.is-prog { color: #9a5f06; background: #fdf2dc; }
    .hh-chip.is-done { color: #1e7a3c; background: #e3f4e8; }
    /* 2026-12-16: a locked card (ZED-X before Gold): greyed, a lock chip and the reason where the tracker would be. */
    .hh-card.is-locked { background: #f7f9f9; border-style: dashed; box-shadow: none; }
    .hh-card.is-locked .hh-badge img { filter: grayscale(1); opacity: .6; }
    .hh-card.is-locked .hh-name { color: #5a6d70; }
    .hh-pick:disabled { cursor: default; }
    .hh-chip.is-lock { display: inline-flex; align-items: center; gap: 5px; }
    .hh-chip.is-lock svg { width: 12px; height: 12px; fill: none; stroke: currentColor; stroke-width: 2.4; stroke-linecap: round; stroke-linejoin: round; }
    .hh-lock-note { margin: auto 0 0; padding: 10px 12px; border-radius: 9px; background: #ecf0f0; font-size: 13px; font-weight: 600; color: #4d6164; line-height: 1.4; }
    /* Four dots at fixed points (20px in from each side), each label centred under its dot. */
    .hh-track { position: relative; display: flex; justify-content: space-between; list-style: none; margin: auto 0 0; padding: 22px 20px 0; }
    .hh-track::before { content: ''; position: absolute; left: 20px; right: 20px; top: 29.5px; height: 3px; border-radius: 2px; background: #d5dfe0; }
    .hh-track li { position: relative; flex: 0 0 0; width: 0; display: flex; flex-direction: column; align-items: center; gap: 9px; }
    .dot { box-sizing: border-box; width: 16px; height: 16px; flex: none; border-radius: 50%; background: #fff; border: 2px solid #c3d0d2; }
    .lbl { font-size: 11px; font-weight: 600; color: #6f8487; white-space: nowrap; }
    li.done .dot { background: #2e9e5b; border-color: #2e9e5b; }
    li.done .lbl { color: #1e7a3c; }
    li.now .dot { width: 18px; height: 18px; margin: -1px 0; border: 3px solid #d98a12; }
    li.now .lbl { color: #9a5f06; }
    @media (max-width: 400px) { .hh-card { padding-left: 16px; padding-right: 16px; } .hh-top { flex-wrap: wrap; } .hh-chip { margin-left: 0; } }
  `,
})
export class HandholdingLevelCard {
  readonly vm = input.required<LevelCardVm>();
  /** Show this level's milestones below. */
  readonly pick = output<void>();
  /** Apply: the disclaimer, instructions and payment of the level's first milestone. */
  readonly apply = output<void>();
  /** The level's information pop-up. */
  readonly info = output<void>();

  /** 2026-12-16: a click anywhere on an open card picks it; its own buttons (badge, Apply, info) keep their action. */
  cardClick(e: MouseEvent): void {
    if (this.vm().lockedNote || (e.target as HTMLElement).closest('button, a')) return;
    this.pick.emit();
  }
}
