import { formatDate } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import { TatConcern, TatInsights, tatDays, tatModuleName, tatStageId } from './tat-dashboard.api';

/**
 * 2026-12-05 (TAT console views): "Areas of concern" on the TAT dashboard, flagged by the server from the portal's own data and the
 * Admin's TAT (TatDashboardInsights): statuses and relations where many steps finished late, agencies in the "Breaching" band,
 * cases allotted long ago with no site assessment, the slowest states from allotment to certificate, the states with the most
 * pending cases and the quarter-on-quarter direction of the on-time share. Red = act, amber = watch, green = on track. A stage opens
 * the stage review; a state narrows the page to it.
 */
type Tone = TatConcern['tone'];

const ICONS: Record<TatConcern['kind'], string> = {
  'late-stage': 'clock', 'agency-breach': 'building', 'agencies-breach': 'building', 'no-site': 'pin', 'no-site-all': 'pin',
  'slow-state': 'award', 'pending-state': 'file', trend: 'trend', clear: 'checkCircle',
};

@Component({
  selector: 'zed-tat-concerns',
  imports: [TextPipe, DashIcon],
  styleUrls: ['./tat-views.scss', './tat-cards.scss'],
  styles: `
    .tc-chip[data-tone]::before { content: ''; display: inline-block; width: 7px; height: 7px; margin-right: 6px; border-radius: 50%; vertical-align: 1px; }
    .tc-chip[data-tone="red"]::before { background: var(--bad); }
    .tc-chip[data-tone="amber"]::before { background: #c77d00; }
    .tc-chip[data-tone="green"]::before { background: #008f94; }
    .tc-group { display: flex; align-items: center; gap: 8px; margin: 14px 0 8px; font-size: 11px; font-weight: 800; letter-spacing: 1px; text-transform: uppercase; color: var(--mute); }
    .tc-group:first-of-type { margin-top: 2px; }
    .tc-group b { padding: 0 8px; border-radius: 10px; background: #edf3f3; color: var(--ink); letter-spacing: 0; }
    .tc-list { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; list-style: none; margin: 0; padding: 0; }
    .tc-card { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 4px 12px; align-content: start; padding: 12px 14px; border: 1px solid #e3ecec; border-left: 4px solid #008f94; border-radius: 10px; background: #fff; }
    .tc-card[data-tone="red"] { border-left-color: var(--bad); background: #fffafa; }
    .tc-card[data-tone="amber"] { border-left-color: #c77d00; background: #fffcf5; }
    .tc-card > .tv-ico { grid-row: 1 / span 5; align-self: start; width: 34px; height: 34px; }
    .tc-card > :not(.tv-ico) { grid-column: 2; }
    .tc-kind { font-size: 11px; font-weight: 800; letter-spacing: .6px; text-transform: uppercase; color: var(--mute); }
    .tc-text { font-size: 13px; font-weight: 600; line-height: 18px; color: var(--ink); overflow-wrap: anywhere; }
    .tc-sub { font-size: 12px; color: var(--mute); overflow-wrap: anywhere; }
    .tc-meter { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center; gap: 10px; margin-top: 4px; }
    .tc-meter > span { position: relative; height: 8px; border-radius: 4px; background: #edf3f3; }
    .tc-meter i { position: absolute; inset: 0 auto 0 0; border-radius: 4px; background: #008f94; }
    [data-tone="red"] .tc-meter i { background: var(--bad); }
    [data-tone="amber"] .tc-meter i { background: #c77d00; }
    .tc-meter em { position: absolute; top: -4px; bottom: -4px; width: 2px; margin-left: -1px; background: var(--ink); }
    .tc-meter small { font-size: 11.5px; font-weight: 700; color: #3d5559; white-space: nowrap; }
    .tc-card .tv-link { justify-self: start; margin-top: 4px; padding: 3px 12px; border: 1px solid #b9cdcf; border-radius: 14px; background: #fff; font-size: 12px; }
    .tc-card .tv-link:hover { border-color: var(--ok); text-decoration: none; background: #f3f8f8; }
    .tc-up { color: #00747a; } .tc-down { color: var(--bad); }
    @media (max-width: 1199.98px) { .tc-list { grid-template-columns: 1fr; } }
  `,
  template: `
    @let k = counts();
    <div class="tv-kpis" role="group" [attr.aria-label]="'Areas of concern' | t: 'staff.tatDashboard.concerns.heading'" data-concern-kpis>
      <div class="tv-kpi bad" data-kpi="red">
        <span class="tv-ico"><zed-dash-icon name="alert" [size]="16" /></span>
        <span class="tv-kpi-label">{{ 'Act' | t: 'staff.tatDashboard.concerns.tone.red' }}</span>
        <b>{{ k.red }}</b>
        <span class="tv-kpi-note">{{ 'Need action now' | t: 'staff.tatDashboard.concerns.kpi.red' }}</span>
      </div>
      <div class="tv-kpi warn" data-kpi="amber">
        <span class="tv-ico"><zed-dash-icon name="info" [size]="16" /></span>
        <span class="tv-kpi-label">{{ 'Watch' | t: 'staff.tatDashboard.concerns.tone.amber' }}</span>
        <b>{{ k.amber }}</b>
        <span class="tv-kpi-note">{{ 'Slipping; keep an eye on them' | t: 'staff.tatDashboard.concerns.kpi.amber' }}</span>
      </div>
      <div class="tv-kpi ok" data-kpi="green">
        <span class="tv-ico"><zed-dash-icon name="checkCircle" [size]="16" /></span>
        <span class="tv-kpi-label">{{ 'On track' | t: 'staff.tatDashboard.concerns.tone.green' }}</span>
        <b>{{ k.green }}</b>
        <span class="tv-kpi-note">{{ 'Measured and within the TAT' | t: 'staff.tatDashboard.concerns.kpi.green' }}</span>
      </div>
      <div class="tv-kpi" [class.bad]="trendTone() === 'red'" [class.ok]="trendTone() === 'green'" data-kpi="trend">
        <span class="tv-ico"><zed-dash-icon name="trend" [size]="16" /></span>
        <span class="tv-kpi-label">{{ 'On time this quarter' | t: 'staff.tatDashboard.concerns.kpi.trend' }}</span>
        @if (trend(); as tr) {
          <b>{{ pct(tr.percent) }}</b>
          <span class="tv-kpi-note">
            <span [class.tc-up]="(tr.days ?? 0) >= 1" [class.tc-down]="(tr.days ?? 0) <= -1">{{ (tr.days ?? 0) >= 1 ? '▲' : (tr.days ?? 0) <= -1 ? '▼' : '■' }}</span>
            {{ 'Last quarter {previous}%' | t: 'staff.tatDashboard.concerns.kpi.trendNote' : { previous: days(tr.compare) } }}
          </span>
        } @else {
          <b>–</b>
          <span class="tv-kpi-note">{{ 'Not enough finished steps to compare quarters' | t: 'staff.tatDashboard.concerns.kpi.noTrend' }}</span>
        }
      </div>
    </div>

    <section class="tv-box" aria-labelledby="tc-h" data-concerns>
      <div class="tv-head">
        <h3 id="tc-h">{{ 'Areas of concern' | t: 'staff.tatDashboard.concerns.heading' }}</h3>
        <div class="tv-chips" role="group" [attr.aria-label]="'Show' | t: 'staff.tatDashboard.concerns.showAria'">
          <button type="button" class="tv-chip" [class.on]="!tone()" [attr.aria-pressed]="!tone()" (click)="tone.set('')">{{ 'All' | t: 'staff.tatDashboard.filter.all' }} · {{ rows().length }}</button>
          @for (g of tones; track g) {
            @if (k[g]) {
              <button type="button" class="tv-chip tc-chip" [attr.data-tone]="g" [class.on]="tone() === g" [attr.aria-pressed]="tone() === g" (click)="tone.set(g)">{{ toneName(g) }} · {{ k[g] }}</button>
            }
          }
        </div>
      </div>
      @for (g of groups(); track g.tone) {
        <h4 class="tc-group" [attr.data-group]="g.tone">{{ groupName(g.tone) }} <b>{{ g.rows.length }}</b></h4>
        <ul class="tc-list">
          @for (c of g.rows; track $index) {
            <li class="tc-card" [attr.data-concern]="c.concern.kind" [attr.data-tone]="c.concern.tone" [class.bad]="c.concern.tone === 'red'" [class.warn]="c.concern.tone === 'amber'" [class.ok]="c.concern.tone === 'green'">
              <span class="tv-ico"><zed-dash-icon [name]="icon(c.concern)" [size]="17" /></span>
              <span class="tc-kind">{{ kindName(c.concern) }}</span>
              <span class="tc-text">{{ c.text }}</span>
              @if (c.sub) { <span class="tc-sub">{{ c.sub }}</span> }
              @if (meter(c.concern); as m) {
                <span class="tc-meter" role="img" [attr.aria-label]="m.label">
                  <span><i [style.width.%]="m.value"></i>@if (m.mark !== null) { <em [style.left.%]="m.mark"></em> }</span>
                  <small>{{ m.label }}</small>
                </span>
              }
              @if (c.concern.kind === 'late-stage') {
                <button type="button" class="tv-link" (click)="review.emit(stageOf(c.concern))">{{ 'Review stage' | t: 'staff.tatDashboard.concerns.reviewButton' }}</button>
              } @else if ((c.concern.kind === 'pending-state' || c.concern.kind === 'slow-state') && c.concern.subjectId && c.concern.subjectId !== stateFilter()) {
                <button type="button" class="tv-link" (click)="state.emit(c.concern.subjectId)">{{ 'Show this state' | t: 'staff.tatDashboard.concerns.stateButton' }}</button>
              }
            </li>
          }
        </ul>
      } @empty {
        <p class="tv-empty">
          <span class="tv-ico"><zed-dash-icon name="checkCircle" [size]="20" /></span>
          <b>{{ 'Nothing flagged under these filters' | t: 'staff.tatDashboard.concerns.none' }}</b>
        </p>
      }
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

  protected readonly tone = signal<'' | Tone>('');
  protected readonly tones: Tone[] = ['red', 'amber', 'green'];
  protected readonly days = tatDays;

  protected readonly rows = computed(() => this.insights().concerns.map((c) => ({ concern: c, ...concernText(c) })));

  protected readonly counts = computed(() => {
    const n = { red: 0, amber: 0, green: 0 };
    for (const r of this.rows()) n[r.concern.tone]++;
    return n;
  });

  /** 2026-12-10: the concerns by tone (act, watch, on track), in the server's order within each. */
  protected readonly groups = computed(() => this.tones
    .filter((g) => !this.tone() || this.tone() === g)
    .map((g) => ({ tone: g, rows: this.rows().filter((r) => r.concern.tone === g) }))
    .filter((g) => g.rows.length));

  protected readonly trend = computed(() => this.insights().concerns.find((c) => c.kind === 'trend') ?? null);
  protected readonly trendTone = computed(() => this.trend()?.tone ?? '');

  protected toneName(tone: string): string {
    return tone === 'red' ? t('staff.tatDashboard.concerns.tone.red', 'Act')
      : tone === 'amber' ? t('staff.tatDashboard.concerns.tone.amber', 'Watch')
      : t('staff.tatDashboard.concerns.tone.green', 'On track');
  }

  protected groupName(tone: Tone): string {
    return tone === 'red' ? t('staff.tatDashboard.concerns.group.red', 'Act now')
      : tone === 'amber' ? t('staff.tatDashboard.concerns.group.amber', 'Watch')
      : t('staff.tatDashboard.concerns.group.green', 'On track');
  }

  protected icon(c: TatConcern): string {
    return ICONS[c.kind] ?? 'info';
  }

  protected kindName(c: TatConcern): string {
    switch (c.kind) {
      case 'late-stage': return t('staff.tatDashboard.concerns.kind.lateStage', 'Stage finishing late');
      case 'agency-breach': case 'agencies-breach': return t('staff.tatDashboard.concerns.kind.agency', 'Agency past the TAT');
      case 'no-site': case 'no-site-all': return t('staff.tatDashboard.concerns.kind.noSite', 'No site assessment');
      case 'slow-state': return t('staff.tatDashboard.concerns.kind.slowState', 'Slow state');
      case 'pending-state': return t('staff.tatDashboard.concerns.kind.pendingState', 'Pending cases by state');
      case 'trend': return t('staff.tatDashboard.concerns.kind.trend', 'On-time trend');
      default: return t('staff.tatDashboard.concerns.kind.clear', 'All clear');
    }
  }

  /** A bar for the concerns that are a share: the share, with the limit (or last quarter) as a mark. */
  protected meter(c: TatConcern): { value: number; mark: number | null; label: string } | null {
    if (c.percent === null || c.kind === 'clear') return null;
    const clamp = (n: number) => Math.max(0, Math.min(100, n));
    const value = clamp(c.percent);
    switch (c.kind) {
      case 'late-stage':
        return { value, mark: clamp(this.insights().limits.lateShare), label: t('staff.tatDashboard.concerns.meter.late', '{percent}% late · limit {limit}%', { percent: tatDays(c.percent), limit: this.insights().limits.lateShare }) };
      case 'agency-breach':
        return { value, mark: c.compare === null ? null : clamp(c.compare), label: t('staff.tatDashboard.concerns.meter.breach', '{percent}% past the TAT · band {limit}%', { percent: tatDays(c.percent), limit: tatDays(c.compare) }) };
      case 'trend':
        return { value, mark: c.compare === null ? null : clamp(c.compare), label: t('staff.tatDashboard.concerns.meter.trend', '{percent}% on time · last quarter {previous}%', { percent: tatDays(c.percent), previous: tatDays(c.compare) }) };
      default:
        return { value, mark: null, label: t('staff.tatDashboard.concerns.meter.share', '{percent}% past the TAT', { percent: tatDays(c.percent) }) };
    }
  }

  protected pct(n: number | null): string {
    return n === null ? '–' : `${tatDays(n)}%`;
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
