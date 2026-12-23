import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe } from '../../content/page-text';
import { InrPipe } from '../../inr-number';
import { HandholdingCost } from './handholding.api';
import { LevelCardVm } from './handholding-level-card';

/**
 * 2026-12-23 (the user's approved design): the information pop-up of the Handholding support page, opened by the "i" of a
 * level card (its badge, status, the Admin's points, the unit's own subsidy and payment, Apply when the card offers it) and
 * of the milestones box (no card: the general points and My Documents). The points are the Admin's text as saved
 * (Texts → msme.handholding.info.*), any number of them; the figures are the page's cost data, never the text's.
 */
@Component({
  selector: 'zed-hh-info',
  imports: [RouterLink, ContentTextComponent, TextPipe, InrPipe],
  template: `
    @let v = card();
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="infoTitle">
      <div class="modal-dialog modal-popup modal-dialog-centered hi-pop">
        <div class="modal-content">
          <div class="modal-header">
            @if (v) { <img class="hi-badge" [src]="v.logo" alt="" /> }
            @else { <span class="hi-badge hi-doc" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" /><path d="M14 3v5h5M9 13h6M9 17h6" /></svg></span> }
            <div class="hi-head">
              <h3 class="modal-title" id="infoTitle">{{ v ? ('Handholding for {level} Level' | t: 'msme.handholding.infoPopup.levelTitle' : { level: v.name }) : ('Handholding Support' | t: 'msme.handholding.infoPopup.title') }}</h3>
              @if (v?.lockedNote) { <span class="hi-chip"><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>{{ 'Locked' | t: 'msme.handholding.levelCard.chip.locked' }}</span> }
              @else if (v) { <span class="hi-chip is-{{ v.chip.tone }}">{{ v.chip.label }}</span> }
            </div>
            <button type="button" class="btn btn-link p-0" [attr.aria-label]="'Close' | t: 'msme.handholding.closeAria'" (click)="closed.emit()"><img src="/Images/svgicons/close.svg" alt="" /></button>
          </div>
          <div class="modal-body">
            @if (v?.lockedNote; as why) {
              <p class="hi-lock" data-info-locked><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg><span>{{ why }}</span></p>
            }
            <div class="hi-text"><zed-text [key]="v ? 'msme.handholding.info.level' : 'msme.handholding.info.general'" /></div>
            @if (figures(); as f) {
              <dl class="hi-cost" data-info-cost>
                @if (f.rate) {
                  <div><dt>{{ size() ? ('Your subsidy ({size})' | t: 'msme.handholding.infoPopup.subsidySizeLabel' : { size: size() }) : ('Your subsidy' | t: 'msme.handholding.infoPopup.subsidyLabel') }}</dt><dd class="hi-green">{{ f.rate }}</dd></div>
                }
                <div>
                  <dt>{{ f.once ? ('You pay for milestones 1, 2 and 3' | t: 'msme.handholding.infoPopup.payAllLabel') : ('You pay for milestone {number}' | t: 'msme.handholding.infoPopup.payLabel' : { number: f.milestone }) }}</dt>
                  <dd>₹ {{ f.payable | inr: '1.0-2' }} <small>{{ 'incl. GST' | t: 'msme.handholding.cost.gstNote' }}</small></dd>
                </div>
              </dl>
            }
          </div>
          <div class="modal-footer">
            <button type="button" class="btn btn-primary" (click)="closed.emit()">{{ 'Close' | t: 'msme.handholding.infoPopup.closeButton' }}</button>
            @if (!v) {
              <a class="btn btn-primary" routerLink="/msme/documents">{{ 'My Documents' | t: 'msme.handholding.infoPopup.documentsButton' }}</a>
            } @else if (v.canApply && !v.lockedNote) {
              <button type="button" class="btn btn-primary" data-info-apply (click)="apply.emit()">{{ 'Apply' | t: 'msme.handholding.levelCard.applyButton' }}
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12h14M13 6l6 6-6 6" /></svg></button>
            }
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
  // The selectors start at .modal .hi-pop .modal-content to win over the applicant pop-ups' skin (_msme-skin.scss).
  styles: `
    svg { fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .modal .hi-pop { max-width: 540px; }
    .modal .hi-pop .modal-content > .modal-header { gap: 14px; padding: 18px 20px; box-shadow: none; }
    .modal .hi-pop .modal-content > .modal-header > .btn-link { align-self: flex-start; }
    .hi-badge { flex: none; width: 52px; height: 52px; object-fit: contain; }
    .hi-doc { display: grid; place-items: center; border-radius: 14px; background: var(--zt-tint); color: var(--zt-dark); }
    .hi-doc svg { width: 26px; height: 26px; }
    .hi-head { flex: 1 1 auto; min-width: 0; }
    .hi-chip svg { width: 12px; height: 12px; margin: -2px 5px 0 0; vertical-align: middle; }
    .hi-chip { display: inline-block; margin-top: 5px; padding: 2px 11px; border-radius: 11px; background: #ecf0f0; color: #566b6e; font-size: 11.5px; font-weight: 700; line-height: 18px; }
    .hi-chip.is-prog { background: #fdf2dc; color: #8a5505; }
    .hi-chip.is-done { background: #e3f4e8; color: #1e7a3c; }
    .modal .hi-pop .modal-content .modal-body { padding: 8px 20px 20px; }
    .hi-lock { display: flex; align-items: center; gap: 10px; margin: 12px 0 0; padding: 11px 14px; border-radius: 10px; background: #ecf0f0; font-weight: 600; color: #3f5356; }
    .hi-lock svg { flex: none; width: 18px; height: 18px; }
    /* The Admin's text: each bullet a row with a teal dot; numbered lists keep their numbers; anything else is plain text. */
    .modal .hi-pop .modal-content .hi-text ::ng-deep .zed-text {
      > * { margin: 0; padding: 12px 0; font-size: 14.5px; line-height: 1.55; }
      > ul { list-style: none; padding: 0; }
      > ol { padding: 0 0 0 28px; }
      > :is(ul, ol) > li { position: relative; margin: 0; padding: 14px 0; }
      > ul > li { display: block; padding-left: 28px; }
      > :is(ul, ol) > li + li { border-top: 1px solid #e8eeee; }
      > ul > li::before { content: ''; position: absolute; left: 4px; top: 21px; width: 9px; height: 9px; border-radius: 50%; background: var(--zt-dark); box-shadow: 0 0 0 4px var(--zt-tint); }
      li p { margin: 0; font-size: inherit; line-height: inherit; }
      li p + p { margin-top: 6px; }
    }
    .hi-cost { display: flex; margin: 6px 0 0; border-radius: 12px; background: var(--zt-tint-2); }
    .hi-cost > div { flex: 1 1 0; min-width: 0; padding: 13px 16px; }
    .hi-cost > div + div { border-left: 1px solid #d3e4e5; }
    .hi-cost dt { font-size: 12.5px; font-weight: 400; line-height: 18px; color: #4d6164; }
    .hi-cost dd { margin: 0; font-size: 20px; font-weight: 700; line-height: 1.35; color: var(--zt-ink); }
    .hi-cost dd.hi-green { color: #1e7a3c; }
    .hi-cost small { font-size: 12px; font-weight: 400; color: #4d6164; }
    .modal .hi-pop .modal-footer { gap: 10px; }
    .modal .hi-pop .modal-footer .btn { display: inline-flex; align-items: center; justify-content: center; gap: 8px; min-width: 104px; min-height: 38px; padding: 0 18px; }
    .modal .hi-pop .modal-footer svg { width: 16px; height: 16px; }
    @media (max-width: 575.98px) {
      .modal .hi-pop .modal-content > .modal-header { padding: 14px 16px; }
      .modal .hi-pop .modal-content .modal-body { padding: 6px 16px 16px; }
      .modal .hi-pop .modal-footer .btn { flex: 1 1 0; }
      .hi-cost > div { padding: 12px; }
    }
  `,
})
export class HandholdingInfo {
  /** The level the pop-up is about; null: the general information (the milestones box's "i"). */
  readonly card = input<LevelCardVm | null>(null);
  /** The unit's own fee for the level's next payment (null: not known, the strip is left out). */
  readonly cost = input<HandholdingCost | null>(null);
  /** The unit's size (Micro / Small / Medium), "" when not known. */
  readonly size = input('');
  readonly closed = output<void>();
  readonly apply = output<void>();

  /** Subsidy and payment of the next milestone; none for a locked level, or when nothing is left to pay for the level. */
  protected readonly figures = computed(() => {
    const c = this.cost();
    const card = this.card();
    if (!card || card.lockedNote || !c || c.payable === null || c.schedule === 'PaidAtMilestone1') return null;
    return { rate: (c.subsidyRate ?? '').replace(/[()]/g, '').trim(), once: c.schedule === 'Once', milestone: c.milestone, payable: c.payable };
  });
}
