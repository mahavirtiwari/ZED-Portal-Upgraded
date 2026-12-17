import { Component, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import type { SubmitSummary } from './edit-guard';

// The final submit's summary, apart from edit-guard.ts (which the start-up bundle loads for its interceptor), so it loads
// only with the pages that submit (2026-12-14: keeps each portal's start-up bundle under 1 MB).

/**
 * The final submit button's words for the summary (2026-12-14, the user's approved design, main + surveillance):
 * "Submit and raise {n} NC(s)" when NCs go to the unit, "Submit to quality check" when the case goes to the agency.
 */
export function submitButtonLabel(s: SubmitSummary | null, standard: string): string {
  if (s?.outcome === 'NC') return t('staff.editGuard.summary.button.raise', 'Submit and raise {count} NC(s)', { count: s.nonConformities });
  if (s?.outcome === 'QC') return t('staff.editGuard.summary.button.qc', 'Submit to quality check');
  // 2026-12-17 (certification test, NC 5): the last NC round with items still not conforming.
  if (s?.outcome === 'Partial') return t('staff.editGuard.summary.button.partial', 'Submit (partial rejection)');
  return standard;
}

/**
 * The confirm step's summary: Yes / Partial / No, the requirements, the NC count and what the submit does.
 * 2026-12-14 (the user, approved design; main + surveillance, not consultancy): <code>cards</code> puts what happens first in
 * plain words (an NC count with a QC outcome is explained: the next stage checks them), then three count tiles.
 * Consultancy keeps <code>classic</code>.
 */
@Component({
  selector: 'zed-submit-summary',
  imports: [TextPipe],
  template: `
    @if (summary(); as s) {
      @if (design() === 'cards') {
        <!-- 2026-12-15 (the user, approved design): tinted outcome with the case's path, a Basic information tile for the photos and
             products not accepted, and "Still to do" only for what is unanswered. -->
        @let basic = photosNotAccepted() + s.productsNotVerified + s.evidencesNotVerified;
        @let open = s.pending + s.checkpointsOpen;
        <div class="ss-cards" data-summary-cards>
          <div class="ss-outcome" [attr.data-outcome]="s.outcome" role="status">
            <span class="ss-outcome-ic" aria-hidden="true">i</span>
            <div>
              <div class="ss-outcome-head">{{ 'What happens when you submit' | t: 'staff.editGuard.summary.cards.title' }}</div>
              <div class="ss-outcome-text">
                @switch (s.outcome) {
                  @case ('NC') { {{ '{count} non-conformity(ies) will be raised to the unit.' | t: 'staff.editGuard.summary.cards.nc' : { count: s.nonConformities } }} }
                  @case ('QC') {
                    @if (s.notConforming > 0 && basic > 0) {
                      {{ '{count} requirement(s) and {basic} basic information item(s) are not accepted. They are not raised to the unit at this stage: the next assessment stage checks them.' | t: 'staff.editGuard.summary.cards.qcWithGapsBasic' : { count: s.notConforming, basic: basic } }}
                    } @else if (s.notConforming > 0) {
                      {{ '{count} requirement(s) do not conform. They are not raised to the unit at this stage: the next assessment stage checks them.' | t: 'staff.editGuard.summary.cards.qcGaps' : { count: s.notConforming } }}
                    } @else if (basic > 0) {
                      {{ '{basic} basic information item(s) are not accepted. They are not raised to the unit at this stage: the next assessment stage checks them.' | t: 'staff.editGuard.summary.cards.qcBasic' : { basic: basic } }}
                    } @else {
                      {{ 'Every requirement conforms.' | t: 'staff.editGuard.summary.cards.qcAll' }}
                    }
                    @if (!path().length) { {{ 'The case goes to the agency\\'s quality check.' | t: 'staff.editGuard.summary.cards.qcNext' }} }
                  }
                  @case ('Rejected') { {{ 'The case is rejected.' | t: 'staff.editGuard.summary.cards.rejected' }} }
                  <!-- 2026-12-17 (certification test, NC 5 of Bronze ZEDMSME998371): the last NC round raises no NC; the case goes to
                       partial rejection and the agency reviews it within the level's days (Admin → Certification Levels). -->
                  @case ('Partial') {
                    {{ '{count} item(s) still do not conform after NC {round}, the last NC round.' | t: 'staff.editGuard.summary.cards.partialGaps' : { count: s.notConforming + basic, round: s.round } }}
                    @if (s.reviewDays) {
                      {{ 'The case goes to partial rejection: the agency reviews it within {days} day(s); if it does not, the case is rejected automatically.' | t: 'staff.editGuard.summary.cards.partialDays' : { days: s.reviewDays } }}
                    } @else {
                      {{ 'The case goes to partial rejection and the agency reviews it.' | t: 'staff.editGuard.summary.cards.partial' }}
                    }
                  }
                  @default { {{ 'Your answers are submitted.' | t: 'staff.editGuard.summary.cards.other' }} }
                }
              </div>
              @if (path().length) {
                <div class="ss-path" data-path>
                  @for (p of path(); track $index) {
                    @if (!$first) { <span class="ss-arrow" aria-hidden="true">→</span> }
                    <span class="ss-step" [class.now]="$first">{{ p }}</span>
                  }
                </div>
              }
            </div>
          </div>
          <div class="ss-tiles">
            <div class="ss-tile">
              <div class="ss-tile-label">{{ 'Requirements' | t: 'staff.editGuard.summary.requirementsLabel' }}</div>
              <div class="ss-tile-value">{{ s.requirements }}</div>
              <div class="ss-chips">
                <span class="ss-chip good">{{ '{count} conform' | t: 'staff.editGuard.summary.cards.conform' : { count: s.conforming } }}</span>
                @if (s.notConforming > 0) { <span class="ss-chip bad">{{ '{count} do not conform' | t: 'staff.editGuard.summary.cards.notConform' : { count: s.notConforming } }}</span> }
              </div>
            </div>
            <div class="ss-tile">
              <div class="ss-tile-label">{{ 'Checkpoints' | t: 'staff.editGuard.summary.checkpointsLabel' }}</div>
              <div class="ss-tile-value">{{ s.checkpointsYes + s.checkpointsPartial + s.checkpointsNo + s.checkpointsOpen }}</div>
              <div class="ss-chips">
                <span class="ss-chip good">{{ 'Yes' | t: 'staff.editGuard.summary.yesText' }} {{ s.checkpointsYes }}</span>
                @if (s.checkpointsPartial > 0) { <span class="ss-chip warn">{{ 'Partial' | t: 'staff.editGuard.summary.partialText' }} {{ s.checkpointsPartial }}</span> }
                @if (s.checkpointsNo > 0) { <span class="ss-chip bad">{{ 'No' | t: 'staff.editGuard.summary.noText' }} {{ s.checkpointsNo }}</span> }
              </div>
            </div>
            <div class="ss-tile" data-basic-tile>
              <div class="ss-tile-label">{{ 'Basic information' | t: 'staff.editGuard.summary.cards.basicLabel' }}</div>
              <div class="ss-tile-value">{{ basic }}</div>
              <div class="ss-chips">
                @if (basic === 0) { <span class="ss-chip good">{{ 'All accepted' | t: 'staff.editGuard.summary.cards.basicAll' }}</span> }
                @if (photosNotAccepted() > 0) { <span class="ss-chip bad">{{ 'site photos not accepted' | t: 'staff.editGuard.summary.cards.photosNo' }}</span> }
                @if (s.productsNotVerified > 0) { <span class="ss-chip bad">{{ '{count} product(s) not accepted' | t: 'staff.editGuard.summary.cards.productsNo' : { count: s.productsNotVerified } }}</span> }
                @if (s.evidencesNotVerified > 0) { <span class="ss-chip bad">{{ '{count} evidence(s) not accepted' | t: 'staff.editGuard.summary.cards.evidencesNo' : { count: s.evidencesNotVerified } }}</span> }
              </div>
            </div>
            <div class="ss-tile" [class.ok]="open === 0">
              <div class="ss-tile-label">{{ 'Still to do' | t: 'staff.editGuard.summary.cards.todoLabel' }}</div>
              <div class="ss-tile-value">{{ open }}</div>
              <div class="ss-chips">
                @if (open === 0) { <span class="ss-chip good">{{ 'Nothing pending' | t: 'staff.editGuard.summary.cards.nothingPending' }}</span> }
                @if (s.pending > 0) { <span class="ss-chip warn">{{ 'pending' | t: 'staff.editGuard.summary.pendingText' }} {{ s.pending }}</span> }
                @if (s.checkpointsOpen > 0) { <span class="ss-chip warn">{{ 'not answered' | t: 'staff.editGuard.summary.openText' }} {{ s.checkpointsOpen }}</span> }
              </div>
            </div>
          </div>
          <div class="summary-note">{{ 'If an answer changes before you submit, the submit is stopped and the new summary is shown.' | t: 'staff.editGuard.summary.note' }}</div>
        </div>
      } @else if (review()) {
      <!-- 2026-12-17: a handholding progress review answers each requirement once (its proposed activity completed); the ones
           done at an earlier stage are not asked again and are counted apart. -->
      <div class="submit-summary" data-review-summary>
        <div class="summary-title">{{ 'Summary of what you submit' | t: 'staff.editGuard.summary.title' }}</div>
        <dl>
          <dt>{{ 'Requirements reviewed' | t: 'staff.editGuard.summary.review.requirementsLabel' }}</dt>
          <dd>{{ '{count} (activity completed {done}, partly or not completed {notDone}, not answered {open})' | t: 'staff.editGuard.summary.review.requirementsText' : { count: s.requirements, done: s.conforming, notDone: s.notConforming, open: s.pending } }}</dd>
          @if (s.carried) {
            <dt>{{ 'Done at an earlier stage' | t: 'staff.editGuard.summary.review.carriedLabel' }}</dt>
            <dd>{{ '{count} requirement(s), not asked again' | t: 'staff.editGuard.summary.review.carriedText' : { count: s.carried } }}</dd>
          }
        </dl>
        <div class="summary-outcome">
          @switch (s.outcome) {
            @case ('CO') { {{ 'Result: the milestone goes to the CO for review.' | t: 'staff.editGuard.summary.outcomeCo' }} }
            @case ('Lead') { {{ 'Result: your sections go to the lead consultant.' | t: 'staff.editGuard.summary.outcomeLead' }} }
            @case ('Approved') { {{ 'Result: the milestone is approved.' | t: 'staff.editGuard.summary.outcomeApproved' }} }
          }
        </div>
        <div class="summary-note">{{ 'If an answer changes before you submit, the submit is stopped and the new summary is shown.' | t: 'staff.editGuard.summary.note' }}</div>
      </div>
      } @else {
      <div class="submit-summary" [class.nc]="s.outcome === 'NC'">
        <div class="summary-title">{{ 'Summary of what you submit' | t: 'staff.editGuard.summary.title' }}</div>
        <dl>
          <dt>{{ 'Requirements' | t: 'staff.editGuard.summary.requirementsLabel' }}</dt>
          <dd>{{ s.requirements }} ({{ 'conforming' | t: 'staff.editGuard.summary.conformingText' }} {{ s.conforming }}, {{ 'not conforming' | t: 'staff.editGuard.summary.notConformingText' }} {{ s.notConforming }}, {{ 'pending' | t: 'staff.editGuard.summary.pendingText' }} {{ s.pending }})</dd>
          <dt>{{ 'Checkpoints' | t: 'staff.editGuard.summary.checkpointsLabel' }}</dt>
          <dd>{{ 'Yes' | t: 'staff.editGuard.summary.yesText' }} {{ s.checkpointsYes }}, {{ 'Partial' | t: 'staff.editGuard.summary.partialText' }} {{ s.checkpointsPartial }}, {{ 'No' | t: 'staff.editGuard.summary.noText' }} {{ s.checkpointsNo }}, {{ 'not answered' | t: 'staff.editGuard.summary.openText' }} {{ s.checkpointsOpen }}</dd>
          @if (s.productsNotVerified > 0 || s.evidencesNotVerified > 0) {
            <dt>{{ 'Not verified' | t: 'staff.editGuard.summary.notVerifiedLabel' }}</dt>
            <dd>{{ 'products' | t: 'staff.editGuard.summary.productsText' }} {{ s.productsNotVerified }}, {{ 'evidences' | t: 'staff.editGuard.summary.evidencesText' }} {{ s.evidencesNotVerified }}</dd>
          }
          <dt>{{ 'Non-conformities' | t: 'staff.editGuard.summary.ncLabel' }}</dt>
          <dd>{{ s.nonConformities }}</dd>
        </dl>
        <div class="summary-outcome">
          @switch (s.outcome) {
            @case ('NC') { {{ 'Result: non-conformities will be raised to the MSME.' | t: 'staff.editGuard.summary.outcomeNc' }} }
            @case ('QC') { {{ 'Result: no non-conformity; the case goes to the quality check.' | t: 'staff.editGuard.summary.outcomeQc' }} }
            @case ('Partial') { {{ 'Result: the last NC round is not closed; the case goes to partial rejection and the agency reviews it.' | t: 'staff.editGuard.summary.outcomePartial' }} }
            @case ('CO') { {{ 'Result: the milestone goes to the CO for review.' | t: 'staff.editGuard.summary.outcomeCo' }} }
            @case ('Lead') { {{ 'Result: your sections go to the lead consultant.' | t: 'staff.editGuard.summary.outcomeLead' }} }
            @case ('Approved') { {{ 'Result: the milestone is approved.' | t: 'staff.editGuard.summary.outcomeApproved' }} }
          }
        </div>
        <div class="summary-note">{{ 'If an answer changes before you submit, the submit is stopped and the new summary is shown.' | t: 'staff.editGuard.summary.note' }}</div>
      </div>
      }
    }
  `,
  styles: `
    .submit-summary { border: 1px solid #b7d7d4; border-radius: 6px; padding: .75rem 1rem; margin: 0 0 1rem; font-size: 14px; background: var(--zt-tint-2); }
    .submit-summary.nc { border-color: #e7a6a6; background: #fdf3f3; }
    .summary-title { font-weight: 600; margin-bottom: .5rem; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: .25rem 1rem; margin: 0 0 .5rem; }
    dt { font-weight: 600; }
    dd { margin: 0; overflow-wrap: anywhere; }
    .summary-outcome { font-weight: 600; }
    .summary-note { font-size: 12px; color: #555; margin-top: .25rem; }
    .ss-cards { margin: 0 0 1rem; font-size: 14px; }
    .ss-outcome { display: grid; grid-template-columns: 32px minmax(0, 1fr); gap: 12px; align-items: start; background: #fff7e6; border: 1px solid #f0d9a6; border-radius: 12px; padding: .75rem 1rem; margin-bottom: .75rem; }
    .ss-outcome[data-outcome='NC'], .ss-outcome[data-outcome='Rejected'], .ss-outcome[data-outcome='Partial'] { border-color: #efc2bd; background: #fdf0ef; }
    .ss-outcome-ic { width: 32px; height: 32px; border-radius: 50%; background: #f6e2b3; color: #7a4f00; display: grid; place-items: center; font-weight: 800; }
    .ss-outcome[data-outcome='NC'] .ss-outcome-ic, .ss-outcome[data-outcome='Rejected'] .ss-outcome-ic, .ss-outcome[data-outcome='Partial'] .ss-outcome-ic { background: #f6d4d0; color: #8a1f15; }
    .ss-path { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 8px; font-size: 12.5px; color: #5f5130; }
    .ss-step { background: #fff; border: 1px solid #ecd9ad; border-radius: 10px; padding: 1px 9px; }
    .ss-step.now { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; font-weight: 600; }
    .ss-outcome-head { font-weight: 600; color: #5d4300; }
    .ss-outcome[data-outcome='NC'] .ss-outcome-head, .ss-outcome[data-outcome='Rejected'] .ss-outcome-head, .ss-outcome[data-outcome='Partial'] .ss-outcome-head { color: #8a1f15; }
    .ss-outcome-text { margin-top: .2rem; overflow-wrap: anywhere; }
    .ss-tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr)); gap: .6rem; margin-bottom: .25rem; }
    .ss-tile { background: var(--zt-pale); border: 1px solid #e1eaea; border-radius: 12px; padding: .6rem .75rem; }
    .ss-tile.ok { background: #f1faf4; border-color: #cfe9d8; }
    .ss-tile.ok .ss-tile-value { color: #1e6b3a; }
    .ss-tile-label { font-size: 12px; font-weight: 600; color: #5f7375; }
    .ss-tile-value { font-size: 22px; font-weight: 700; line-height: 1.25; color: var(--zt-ink); }
    .ss-chips { display: flex; flex-wrap: wrap; gap: .25rem; margin-top: .25rem; }
    .ss-chip { font-size: 12px; font-weight: 600; padding: 1px 8px; border-radius: 10px; background: #e9ecef; color: #333; }
    .ss-chip.good { background: #e3f4ea; color: #1e6b3a; }
    .ss-chip.warn { background: #fff1cc; color: #7a5300; }
    .ss-chip.bad { background: #fbe4e2; color: #9b2318; }
  `,
})
export class SubmitSummaryPanel {
  readonly summary = input<SubmitSummary | null>(null);
  /** 'cards' (desktop, remote and onsite assessments: main and surveillance) or 'classic' (consultancy). */
  readonly design = input<'cards' | 'classic'>('classic');
  /** 2026-12-17: a handholding progress review (milestones 2 and 3): requirements by their review answer, no checkpoint counts. */
  readonly review = input(false);
  /** 2026-12-15: the site exterior photos not accepted (one item: the page's photos of the round), in the Basic information tile. */
  readonly photosNotAccepted = input(0);
  /** 2026-12-15: where the case goes, the current stage first (e.g. Desktop verification → Agency quality check → Site assessment). */
  readonly path = input<readonly string[]>([]);
}
