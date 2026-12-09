import { formatDate } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatConcern, TatInsights, tatDays, tatModuleName, tatStageId } from './tat-dashboard.api';

/**
 * 2026-12-05 (TAT console views): "Areas of concern" on the TAT dashboard, flagged by the server from the portal's own data and the
 * Admin's TAT (TatDashboardInsights): statuses and relations where many steps finished late, agencies in the "Breaching" band,
 * cases allotted long ago with no site assessment, the slowest states from allotment to certificate, the states with the most
 * pending cases and the quarter-on-quarter direction of the on-time share. Red = act, amber = watch, green = on track. A stage opens
 * the stage review; a state narrows the page to it.
 */
@Component({
  selector: 'zed-tat-concerns',
  imports: [TextPipe],
  styleUrl: './tat-views.scss',
  styles: `
    .tc-legend { display: flex; flex-wrap: wrap; gap: 8px; }
    .tc-list { list-style: none; margin: 0; padding: 0; }
    .tc-row { display: grid; grid-template-columns: 86px minmax(0, 1fr) auto; align-items: center; gap: 10px; padding: 8px 0; border-top: 1px solid #edf3f3; }
    .tc-row:first-child { border-top: 0; }
    .tc-row[data-tone] { margin-top: 6px; padding: 9px 12px; border: 0; border-left: 4px solid #a3b3b5; border-radius: 8px; background: #f6f9f9; }
    .tc-row[data-tone="red"] { border-left-color: #c0392b; background: #fdf3f1; }
    .tc-row[data-tone="amber"] { border-left-color: #c77d00; background: #fdf7ea; }
    .tc-row[data-tone="green"] { border-left-color: #008f94; background: #eef8f7; }
    .tc-row .tv-tag::before { margin-right: 4px; }
    .tc-row .tv-tag.red::before { content: '▲'; }
    .tc-row .tv-tag.amber::before { content: '●'; }
    .tc-row .tv-tag.green::before { content: '✓'; }
    .tc-text { font-size: 13px; color: var(--ink); overflow-wrap: anywhere; }
    .tc-text small { display: block; margin-top: 2px; font-size: 11.5px; color: var(--mute); }
    .tc-row .tv-tag { justify-self: start; }
    @media (max-width: 575.98px) { .tc-row { grid-template-columns: 1fr; } }
  `,
  template: `
    <section class="tv-box" aria-labelledby="tc-h" data-concerns>
      <div class="tv-head">
        <h3 id="tc-h">{{ 'Areas of concern' | t: 'staff.tatDashboard.concerns.heading' }}</h3>
        <div class="tc-legend">
          <span class="tv-tag red">{{ 'Act' | t: 'staff.tatDashboard.concerns.tone.red' }}</span>
          <span class="tv-tag amber">{{ 'Watch' | t: 'staff.tatDashboard.concerns.tone.amber' }}</span>
          <span class="tv-tag green">{{ 'On track' | t: 'staff.tatDashboard.concerns.tone.green' }}</span>
        </div>
      </div>
      <ul class="tc-list">
        @for (c of rows(); track $index) {
          <li class="tc-row" [attr.data-concern]="c.concern.kind" [attr.data-tone]="c.concern.tone">
            <span class="tv-tag" [class]="c.concern.tone">{{ toneName(c.concern.tone) }}</span>
            <span class="tc-text">{{ c.text }}@if (c.sub) { <small>{{ c.sub }}</small> }</span>
            @if (c.concern.kind === 'late-stage') {
              <button type="button" class="tv-link" (click)="review.emit(stageOf(c.concern))">{{ 'Review stage' | t: 'staff.tatDashboard.concerns.reviewButton' }}</button>
            } @else if ((c.concern.kind === 'pending-state' || c.concern.kind === 'slow-state') && c.concern.subjectId && c.concern.subjectId !== stateFilter()) {
              <button type="button" class="tv-link" (click)="state.emit(c.concern.subjectId)">{{ 'Show this state' | t: 'staff.tatDashboard.concerns.stateButton' }}</button>
            } @else {
              <span></span>
            }
          </li>
        }
      </ul>
      <p class="tv-hint">{{ 'Worked out from the cases and the TAT set in Administration → TAT. Stages with fewer than {min} finished steps are not judged.' | t: 'staff.tatDashboard.concerns.hint' : { min: insights().limits.minSteps } }}</p>
    </section>
  `,
})
export class TatConcerns {
  readonly insights = input.required<TatInsights>();
  /** The state the page is narrowed to ('' = none). */
  readonly stateFilter = input('');
  /** A stage to review ("module|kind|key"). */
  readonly review = output<string>();
  /** A state code to narrow the page to. */
  readonly state = output<string>();

  protected readonly rows = computed(() => this.insights().concerns.map((c) => ({ concern: c, ...concernText(c) })));

  protected toneName(tone: string): string {
    return tone === 'red' ? t('staff.tatDashboard.concerns.tone.red', 'Act')
      : tone === 'amber' ? t('staff.tatDashboard.concerns.tone.amber', 'Watch')
      : t('staff.tatDashboard.concerns.tone.green', 'On track');
  }

  protected stageOf(c: TatConcern): string {
    return tatStageId({ module: c.module ?? '', kind: c.stageKind ?? 'status', key: c.subjectId ?? '' });
  }
}

/** "2026-10" → "Oct–Dec 2026". */
export function quarterLabel(month: string | null): string {
  if (!month) return '';
  const [y, m] = month.split('-').map(Number);
  const first = new Date(y, m - 1, 1);
  const last = new Date(y, m + 1, 1);
  return `${formatDate(first, 'MMM', 'en-US')}–${formatDate(last, 'MMM yyyy', 'en-US')}`;
}

/** The words of one concern (Admin → Texts). */
export function concernText(c: TatConcern): { text: string; sub: string } {
  const module = c.module ? tatModuleName(c.module) : '';
  const pct = tatDays(c.percent);
  switch (c.kind) {
    case 'late-stage':
      return {
        text: t('staff.tatDashboard.concerns.lateStage', '{stage} ({module}): {late} of {total} finished late ({percent}%)', { stage: c.subject ?? '', module, late: c.count, total: c.total, percent: pct }),
        sub: c.compare === null
          ? t('staff.tatDashboard.concerns.lateStageSubNoTat', '{days} days on average', { days: tatDays(c.days) })
          : t('staff.tatDashboard.concerns.lateStageSub', '{days} days on average against a TAT of {tat} days', { days: tatDays(c.days), tat: tatDays(c.compare) }),
      };
    case 'agency-breach':
      return {
        text: t('staff.tatDashboard.concerns.agency', '{agency} ({module}): {breaching} of {checks} stage checks past the TAT ({percent}%)', { agency: c.subject ?? '', module, breaching: c.count, checks: c.total, percent: pct }),
        sub: t('staff.tatDashboard.concerns.agencySub', 'In the Breaching band ({limit}% or more)', { limit: tatDays(c.compare) }),
      };
    case 'agencies-breach':
      return {
        text: t('staff.tatDashboard.concerns.agencies', '{count} agencies breach the TAT in {limit}% or more of their stage checks', { count: c.count, limit: tatDays(c.compare) }),
        sub: t('staff.tatDashboard.concerns.agenciesSub', 'Names are hidden for your login.'),
      };
    case 'no-site':
      return {
        text: t('staff.tatDashboard.concerns.noSite', '{agency} ({module}): {count} open cases allotted over {days} days ago, no site assessment yet', { agency: c.subject ?? '', module, count: c.count, days: c.days ?? 0 }),
        sub: '',
      };
    case 'no-site-all':
      return {
        text: t('staff.tatDashboard.concerns.noSiteAll', '{count} open cases allotted over {days} days ago have no site assessment yet', { count: c.count, days: c.days ?? 0 }),
        sub: t('staff.tatDashboard.concerns.noSiteAllSub', 'With {agencies} agencies; names are hidden for your login.', { agencies: c.total }),
      };
    case 'slow-state':
      return {
        text: t('staff.tatDashboard.concerns.slowState', '{state}: {days} days from allotment to certificate on average', { state: c.subject ?? '', days: tatDays(c.days) }),
        sub: t('staff.tatDashboard.concerns.slowStateSub', 'All India {india} days · {count} certified', { india: tatDays(c.compare), count: c.total }),
      };
    case 'pending-state':
      return {
        text: t('staff.tatDashboard.concerns.pendingState', '{state}: {late} of {total} pending cases past the TAT ({percent}%)', { state: c.subject ?? '', total: c.total, late: c.count, percent: pct }),
        sub: '',
      };
    case 'trend': {
      const up = (c.days ?? 0) >= 1;
      const down = (c.days ?? 0) <= -1;
      return {
        text: up ? t('staff.tatDashboard.concerns.trendUp', 'On-time share rising: {percent}% this quarter against {previous}% last quarter', { percent: pct, previous: tatDays(c.compare) })
          : down ? t('staff.tatDashboard.concerns.trendDown', 'On-time share falling: {percent}% this quarter against {previous}% last quarter', { percent: pct, previous: tatDays(c.compare) })
          : t('staff.tatDashboard.concerns.trendFlat', 'On-time share steady: {percent}% this quarter against {previous}% last quarter', { percent: pct, previous: tatDays(c.compare) }),
        sub: t('staff.tatDashboard.concerns.trendSub', 'Finished steps with a TAT: {quarter} so far against {last}', { quarter: quarterLabel(c.subject), last: quarterLabel(c.subjectId) }),
      };
    }
    default:
      return { text: t('staff.tatDashboard.concerns.clear', 'Nothing needs action now: the measured stages and agencies are on track.'), sub: '' };
  }
}
