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
  styleUrls: ['./tat-ui.scss'],
  styles: `
    .concern { display: grid; grid-template-columns: auto minmax(0, 1fr) minmax(140px, 220px) auto; gap: 14px; align-items: center; margin-bottom: 10px;
      padding: 12px 14px; border-radius: 12px; background: var(--t, var(--grey-l)); }
    .concern[data-tone="red"] { --t: var(--bad-l); --c: var(--bad); } .concern[data-tone="amber"] { --t: var(--warn-l); --c: var(--warn); }
    .concern[data-tone="green"] { --t: var(--good-l); --c: var(--good); }
    .concern .ic { display: grid; place-items: center; width: 36px; height: 36px; border-radius: 10px; background: var(--c, var(--teal)); color: #fff; }
    .concern b { display: block; font-size: 13.5px; overflow-wrap: anywhere; }
    .concern small { display: block; font-size: 12px; color: var(--mute); overflow-wrap: anywhere; }
    .cmeter { display: grid; gap: 4px; font-size: 11.5px; font-weight: 700; color: #33504f; }
    .cmeter .mbar { background: #fff; } .cmeter .mbar > span { background: var(--c); }
    .cbtn { padding: 7px 12px; border: 1px solid #cfdcdc; border-radius: 10px; background: #fff; font-size: 13px; font-weight: 700; color: var(--teal); white-space: nowrap; }
    .cbtn:hover { border-color: var(--teal); }
    .up { color: var(--good); } .down { color: var(--bad); }
    @media (max-width: 991.98px) { .concern { grid-template-columns: auto minmax(0, 1fr); } .cmeter, .concern > .cbtn { grid-column: 2; justify-self: start; } }
  `,
  template: `
    @let k = counts();
    <div class="tf-strip" data-concern-kpis>
      <div class="tf k-bad" [class.hot]="k.red > 0" data-kpi="red">
        <span class="ic"><zed-dash-icon name="alert" [size]="22" /></span><b>{{ k.red }}</b>
        <span class="lb">{{ 'Act now' | t: 'staff.tatDashboard.concerns.group.red' }}</span>
        <small>{{ 'Need action now' | t: 'staff.tatDashboard.concerns.kpi.red' }}</small>
      </div>
      <div class="tf k-warn" data-kpi="amber">
        <span class="ic"><zed-dash-icon name="info" [size]="22" /></span><b>{{ k.amber }}</b>
        <span class="lb">{{ 'Watch' | t: 'staff.tatDashboard.concerns.tone.amber' }}</span>
        <small>{{ 'Slipping; keep an eye on them' | t: 'staff.tatDashboard.concerns.kpi.amber' }}</small>
      </div>
      <div class="tf k-good" data-kpi="green">
        <span class="ic"><zed-dash-icon name="checkCircle" [size]="22" /></span><b>{{ k.green }}</b>
        <span class="lb">{{ 'On track' | t: 'staff.tatDashboard.concerns.tone.green' }}</span>
        <small>{{ 'Measured and within the TAT' | t: 'staff.tatDashboard.concerns.kpi.green' }}</small>
      </div>
      <div class="tf k-mid" data-kpi="trend">
        <span class="ic"><zed-dash-icon name="trend" [size]="22" /></span>
        @if (trend(); as tr) {
          <b>{{ pct(tr.percent) }}</b>
          <span class="lb">{{ 'On time this quarter' | t: 'staff.tatDashboard.concerns.kpi.trend' }}</span>
          <small><span [class.up]="(tr.days ?? 0) >= 1" [class.down]="(tr.days ?? 0) <= -1">{{ (tr.days ?? 0) >= 1 ? '▲' : (tr.days ?? 0) <= -1 ? '▼' : '■' }}</span>
            {{ 'Last quarter {previous}%' | t: 'staff.tatDashboard.concerns.kpi.trendNote' : { previous: days(tr.compare) } }}</small>
        } @else {
          <b>–</b>
          <span class="lb">{{ 'On time this quarter' | t: 'staff.tatDashboard.concerns.kpi.trend' }}</span>
          <small>{{ 'Not enough finished steps to compare quarters' | t: 'staff.tatDashboard.concerns.kpi.noTrend' }}</small>
        }
      </div>
    </div>

    <section class="tb" aria-labelledby="tc-h" data-concerns>
      <div class="tb-h">
        <div><h3 id="tc-h">{{ 'Areas of concern' | t: 'staff.tatDashboard.concerns.heading' }}</h3>
          <div class="sub">{{ 'Worked out from the cases and the TAT set in Administration → TAT' | t: 'staff.tatDashboard.concerns.sub' }}</div></div>
        <div class="seg" role="group" [attr.aria-label]="'Show' | t: 'staff.tatDashboard.concerns.showAria'">
          <button type="button" [class.on]="!tone()" [attr.aria-pressed]="!tone()" (click)="tone.set('')">{{ 'All' | t: 'staff.tatDashboard.filter.all' }} {{ rows().length }}</button>
          @for (g of tones; track g) {
            @if (k[g]) { <button type="button" [attr.data-tone]="g" [class.on]="tone() === g" [attr.aria-pressed]="tone() === g" (click)="tone.set(g)">{{ toneName(g) }} {{ k[g] }}</button> }
          }
        </div>
      </div>
      <div class="tb-b">
        @for (g of groups(); track g.tone) {
          <h4 class="cg" [attr.data-group]="g.tone">{{ groupName(g.tone) }} · {{ g.rows.length }}</h4>
          @for (c of g.rows; track $index) {
            <div class="concern" [attr.data-concern]="c.concern.kind" [attr.data-tone]="c.concern.tone">
              <span class="ic"><zed-dash-icon [name]="icon(c.concern)" [size]="18" /></span>
              <span><b>{{ c.text }}</b><small>{{ kindName(c.concern) }}@if (c.sub) { · {{ c.sub }} }</small></span>
              @if (meter(c.concern); as m) {
                <span class="cmeter" role="img" [attr.aria-label]="m.label">
                  <span class="mbar"><span [style.width.%]="m.value"></span>@if (m.mark !== null) { <em [style.left.%]="m.mark"></em> }</span>{{ m.label }}
                </span>
              } @else { <span></span> }
              @if (c.concern.kind === 'late-stage') {
                <button type="button" class="cbtn" (click)="review.emit(stageOf(c.concern))">{{ 'Review stage' | t: 'staff.tatDashboard.concerns.reviewButton' }} ›</button>
              } @else if ((c.concern.kind === 'pending-state' || c.concern.kind === 'slow-state') && c.concern.subjectId && c.concern.subjectId !== stateFilter()) {
                <button type="button" class="cbtn" (click)="state.emit(c.concern.subjectId)">{{ 'Show this state' | t: 'staff.tatDashboard.concerns.stateButton' }} ›</button>
              } @else { <span></span> }
            </div>
          }
        } @empty {
          <p class="empty">{{ 'Nothing flagged under these filters' | t: 'staff.tatDashboard.concerns.none' }}</p>
        }
      </div>
      <p class="hint">{{ 'Worked out from the cases and the TAT set in Administration → TAT. Stages with fewer than {min} finished steps are not judged.' | t: 'staff.tatDashboard.concerns.hint' : { min: insights().limits.minSteps } }}</p>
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
