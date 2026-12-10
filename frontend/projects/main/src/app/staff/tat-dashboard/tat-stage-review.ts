import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, model, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import {
  TAT_DASHBOARD_API, TatAgencyRow, TatBand, TatBands, TatStageOption, TatStageDetail, TatStageResponse, tatAgencyLabel, tatBandName, tatDays, tatModuleName,
  tatStageId, tatStageKindName,
} from './tat-dashboard.api';

/** Rows of the agency ranking shown before "Show all". */
const RANKING_ROWS = 15;

/**
 * 2026-12-05 (TAT console views): the stage review — pick a status or a relation and see its defined TAT, average and longest days,
 * finished within against breaching (and those still running), the spread of the finished durations with the TAT line, and the worst
 * 12 agencies at that stage — and the agency risk ranking: every agency's stage checks within the TAT against breaching, its breach
 * share and its band (Within / Average / Breaching / Low volume), with the band limits the Admin sets in Administration → TAT.
 */
@Component({
  selector: 'zed-tat-stage-review',
  imports: [FormsModule, TextPipe, DashIcon],
  styleUrls: ['./tat-views.scss', './tat-cards.scss'],
  styles: `
    .sr-pick { flex: 0 1 420px; min-width: 220px; height: 38px; font-size: 13px; color: var(--ink); border-color: #b9cdcf; }
    .sr-kpis { --cols: 6; }
    .sr-stand { display: grid; grid-template-columns: auto minmax(0, 1fr); align-items: center; gap: 4px 14px; margin: -4px 0 16px; padding: 10px 14px; border-radius: 10px; background: #f7fbfb; }
    .sr-stand > b { font-size: 12px; color: #3d5559; }
    .sr-stand .tv-split { height: 12px; }
    .sr-stand .tv-keys { grid-column: 2; margin: 0; }
    .sr-cols { display: grid; grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr); gap: 18px; }
    .sr-sub { margin: 4px 0 8px; font-size: 11px; font-weight: 800; letter-spacing: 1px; text-transform: uppercase; color: var(--mute); }
    .sr-hist { position: relative; display: flex; align-items: stretch; gap: 4px; height: 180px; }
    .sr-bin { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; align-items: center; gap: 3px; }
    .sr-bin-val { font-size: 11.5px; font-weight: 700; color: var(--ink); }
    .sr-bin-bar { flex: 1; width: 80%; display: flex; align-items: flex-end; border-bottom: 1px solid #c2cfd0; background: linear-gradient(to bottom, #e9efef 1px, transparent 1px) 0 0 / 100% 25%; }
    .sr-bin-bar span { width: 100%; border-radius: 4px 4px 0 0; background: #008f94; }
    .sr-bin-bar span.some { min-height: 3px; }
    .sr-bin-bar span.over { background: var(--bad); }
    .sr-bin-label { font-size: 11px; color: var(--mute); text-align: center; line-height: 13px; }
    .sr-tat { position: absolute; top: 16px; bottom: 30px; width: 0; border-left: 2px dashed var(--ink); }
    .sr-tat span { position: absolute; top: 4px; left: 4px; padding: 1px 5px; border-radius: 4px; background: #fff; box-shadow: 0 0 0 1px #d5e3e3; font-size: 11px; font-weight: 700; color: var(--ink); white-space: nowrap; }
    .sr-more { margin-top: 8px; }
    .sr-legend { margin: 0 0 12px; padding: 8px 12px; border-left: 3px solid #b9cdcf; background: #f7fbfb; font-size: 12px; color: #3d5559; }
    .sr-rank { display: inline-flex; align-items: center; justify-content: center; min-width: 24px; height: 24px; border-radius: 12px; background: #edf3f3; font-size: 11.5px; font-weight: 800; color: var(--ink); }
    tr[data-band="breaching"] .sr-rank { background: #fbe4e1; color: #a1281b; }
    @media (max-width: 1199.98px) { .sr-kpis { --cols: 3; } .sr-cols { grid-template-columns: 1fr; } }
  `,
  template: `
    <section class="tv-box" aria-labelledby="sr-h" data-stage-review>
      <div class="tv-head">
        <h3 id="sr-h">{{ 'Stage review' | t: 'staff.tatDashboard.stage.heading' }}</h3>
        <select class="form-select sr-pick" [attr.aria-label]="'Status or relation' | t: 'staff.tatDashboard.stage.pickAria'" [ngModel]="current()" (ngModelChange)="selected.set($event)">
          @for (g of groups(); track g.module) {
            <optgroup [label]="moduleName(g.module)">
              @for (s of g.stages; track s.id) { <option [value]="s.id">{{ kindName(s.kind) }}: {{ s.name }}</option> }
            </optgroup>
          }
        </select>
      </div>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (!stages().length) {
        <p class="tv-none">{{ 'No stage measured under these filters' | t: 'staff.tatDashboard.stage.none' }}</p>
      } @else if (review(); as r) {
        <div class="tv-kpis sr-kpis" [style.opacity]="loading() ? .55 : 1">
          @for (c of cards(r); track c.key) {
            <div class="tv-kpi" [class]="c.tone" [attr.data-kpi]="c.key">
              <span class="tv-ico"><zed-dash-icon [name]="c.icon" [size]="16" /></span>
              <span class="tv-kpi-label">{{ c.label() }}</span>
              <b>{{ c.value }}</b>
            </div>
          }
        </div>
        @if (r.within + r.breaching + r.running) {
          <div class="sr-stand" data-stand>
            <b>{{ 'Where the steps stand' | t: 'staff.tatDashboard.stage.stand' }}</b>
            <span class="tv-split" role="img" [attr.aria-label]="standAria(r)">
              @if (r.within) { <span [style.flex-grow]="r.within"></span> }
              @if (r.breaching) { <span class="bad" [style.flex-grow]="r.breaching"></span> }
              @if (r.running) { <span class="none" [style.flex-grow]="r.running"></span> }
            </span>
            <ul class="tv-keys">
              <li><i></i>{{ 'Finished within TAT' | t: 'staff.tatDashboard.stage.kpi.within' }} · {{ r.within }}</li>
              <li><i class="bad"></i>{{ 'Breaching' | t: 'staff.tatDashboard.stage.kpi.breaching' }} · {{ r.breaching }}</li>
              <li><i class="none"></i>{{ 'Still running within TAT' | t: 'staff.tatDashboard.stage.kpi.running' }} · {{ r.running }}</li>
            </ul>
          </div>
        }
        <div class="sr-cols">
          <div>
            <p class="sr-sub">{{ 'Days taken, finished steps' | t: 'staff.tatDashboard.stage.histogram' }}</p>
            @if (r.histogram.length) {
              <div class="sr-hist" role="img" [attr.aria-label]="histAria(r)">
                @for (b of bins(); track b.from) {
                  <div class="sr-bin" [attr.data-bin]="b.from">
                    <span class="sr-bin-val">{{ b.count }}</span>
                    <span class="sr-bin-bar"><span [class.over]="b.over" [class.some]="b.count > 0" [style.height.%]="b.height"></span></span>
                    <span class="sr-bin-label">{{ b.label }}</span>
                  </div>
                }
                @if (tatLine() !== null) {
                  <span class="sr-tat" [style.left.%]="tatLine()"><span>{{ 'TAT {days}' | t: 'staff.tatDashboard.stage.tatLine' : { days: days(r.tatDays) } }}</span></span>
                }
              </div>
            } @else {
              <p class="tv-empty" data-no-finished>
                <span class="tv-ico"><zed-dash-icon name="clock" [size]="20" /></span>
                <b>{{ 'No finished steps yet' | t: 'staff.tatDashboard.stage.noFinished' }}</b>
                <span>{{ 'The spread of days taken shows here once cases finish this stage.' | t: 'staff.tatDashboard.stage.noFinishedNote' }}</span>
              </p>
            }
            <p class="tv-hint">{{ 'Breaching counts the steps finished late and the cases still at this stage past the TAT.' | t: 'staff.tatDashboard.stage.hint' }}</p>
          </div>
          <div>
            <p class="sr-sub">{{ 'Worst agencies at this stage' | t: 'staff.tatDashboard.stage.agencies' }}</p>
            @if (r.agencies.length) {
              <div class="table-responsive">
                <table class="table table-zed tv-table">
                  <thead><tr>
                    <th>{{ 'Agency' | t: 'staff.tatDashboard.agencies.column.agency' }}</th>
                    <th class="num">{{ 'Checks' | t: 'staff.tatDashboard.agencies.column.checks' }}</th>
                    <th class="num">{{ 'Breaching' | t: 'staff.tatDashboard.agencies.column.breaching' }}</th>
                    <th class="num">{{ 'Breach share' | t: 'staff.tatDashboard.agencies.column.share' }}</th>
                  </tr></thead>
                  <tbody>
                    @for (a of r.agencies; track $index) {
                      <tr [attr.data-stage-agency]="a.id">
                        <td>{{ agencyLabel(a, $index) }}@if (a.name && a.id) { <small class="sub">{{ a.id }}</small> }</td>
                        <td class="num">{{ a.checks }}</td>
                        <td class="num late">{{ a.breaching }}</td>
                        <td class="num"><span class="tv-share"><span><i [style.width.%]="a.breachPercent ?? 0"></i></span>{{ percent(a.breachPercent) }}</span></td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            } @else {
              <p class="tv-empty ok">
                <span class="tv-ico"><zed-dash-icon name="checkCircle" [size]="20" /></span>
                <b>{{ 'No agency has breached this stage' | t: 'staff.tatDashboard.stage.noAgencies' }}</b>
              </p>
            }
          </div>
        </div>
      } @else if (loading()) {
        <p class="tv-none">{{ 'Loading…' | t: 'staff.tatDashboard.loading' }}</p>
      }
    </section>

    <section class="tv-box" aria-labelledby="sr-rank-h" data-agency-ranking>
      <div class="tv-head">
        <h3 id="sr-rank-h">{{ 'Agency risk ranking' | t: 'staff.tatDashboard.agencies.heading' }}</h3>
        <div class="tv-chips" role="group" [attr.aria-label]="'Band' | t: 'staff.tatDashboard.agencies.bandAria'">
          <button type="button" class="tv-chip" [class.on]="!band()" [attr.aria-pressed]="!band()" (click)="band.set('')">{{ 'All' | t: 'staff.tatDashboard.filter.all' }} · {{ agencies().length }}</button>
          @for (b of bandCounts(); track b.band) {
            <button type="button" class="tv-chip" [class.on]="band() === b.band" [attr.aria-pressed]="band() === b.band" [attr.data-band]="b.band" (click)="band.set(b.band)">{{ bandName(b.band) }} · {{ b.count }}</button>
          }
        </div>
      </div>
      <p class="sr-legend">{{ 'Within: under {within}% of stage checks past the TAT · Average: {within}% to under {breaching}% · Breaching: {breaching}% or more · Low volume: fewer than {min} checks. The Admin sets these in Administration → TAT.' | t: 'staff.tatDashboard.agencies.legend' : { within: bands().withinBelow, breaching: bands().breachingFrom, min: bands().minChecks } }}</p>
      @if (ranked().length) {
        <div class="table-responsive">
          <table class="table table-zed tv-table">
            <thead><tr>
              <th class="num">#</th>
              <th>{{ 'Agency' | t: 'staff.tatDashboard.agencies.column.agency' }}</th>
              <th>{{ 'Module' | t: 'staff.tatDashboard.agencies.column.module' }}</th>
              <th class="num">{{ 'Stage checks' | t: 'staff.tatDashboard.agencies.column.stageChecks' }}</th>
              <th class="num">{{ 'Within TAT' | t: 'staff.tatDashboard.agencies.column.within' }}</th>
              <th class="num">{{ 'Breaching' | t: 'staff.tatDashboard.agencies.column.breaching' }}</th>
              <th class="num">{{ 'Breach share' | t: 'staff.tatDashboard.agencies.column.share' }}</th>
              <th class="num">{{ 'Average days' | t: 'staff.tatDashboard.agencies.column.average' }}</th>
              <th>{{ 'Band' | t: 'staff.tatDashboard.agencies.column.band' }}</th>
            </tr></thead>
            <tbody>
              @for (a of ranked(); track a.rank) {
                <tr [attr.data-rank]="a.rank" [attr.data-agency]="a.row.id" [attr.data-band]="a.row.band">
                  <td class="num"><span class="sr-rank">{{ a.rank }}</span></td>
                  <td>{{ agencyLabel(a.row, a.rank - 1) }}@if (a.row.name && a.row.id) { <small class="sub">{{ a.row.id }}</small> }</td>
                  <td>{{ moduleName(a.row.module) }}</td>
                  <td class="num">{{ a.row.checks }}</td>
                  <td class="num">{{ a.row.within }}</td>
                  <td class="num" [class.late]="a.row.breaching > 0">{{ a.row.breaching }}</td>
                  <td class="num"><span class="tv-share"><span><i [style.width.%]="a.row.breachPercent ?? 0"></i></span>{{ percent(a.row.breachPercent) }}</span></td>
                  <td class="num">{{ days(a.row.averageDays) }}</td>
                  <td><span class="tv-tag" [class]="a.row.band">{{ bandName(a.row.band) }}</span></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (filtered().length > ranked().length) {
          <button type="button" class="btn btn-link sr-more" (click)="all.set(true)">{{ 'Show all {count}' | t: 'staff.tatDashboard.agencies.showAll' : { count: filtered().length } }}</button>
        }
      } @else {
        <p class="tv-empty">
          <span class="tv-ico"><zed-dash-icon name="building" [size]="20" /></span>
          <b>{{ 'No agency stage checks under these filters' | t: 'staff.tatDashboard.agencies.none' }}</b>
        </p>
      }
      <p class="tv-hint">{{ 'A stage check is a status or relation with a TAT that the agency finished, or is still at past the TAT. Time the unit takes to reply to a non-conformance or a correction is not counted.' | t: 'staff.tatDashboard.agencies.hint' }}</p>
    </section>
  `,
})
export class TatStageReview {
  private readonly http = inject(HttpClient);

  readonly stages = input.required<TatStageOption[]>();
  readonly agencies = input.required<TatAgencyRow[]>();
  readonly bands = input.required<TatBands>();
  /** The page's filters as the API's query. */
  readonly query = input<Record<string, string>>({});
  /** The stage under review ("module|kind|key"; '' = the first). */
  readonly selected = model('');
  /** Changes when the page's figures are read again (its Refresh). */
  readonly version = input('');

  protected readonly review = signal<TatStageDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly band = signal<'' | TatBand>('');
  protected readonly all = signal(false);

  protected readonly moduleName = tatModuleName;
  protected readonly kindName = tatStageKindName;
  protected readonly bandName = tatBandName;
  protected readonly days = tatDays;
  protected readonly agencyLabel = tatAgencyLabel;

  protected readonly groups = computed(() => {
    const groups: { module: string; stages: (TatStageOption & { id: string })[] }[] = [];
    for (const s of this.stages()) {
      let g = groups.find((x) => x.module === s.module);
      if (!g) groups.push((g = { module: s.module, stages: [] }));
      g.stages.push({ ...s, id: tatStageId(s) });
    }
    return groups;
  });

  /** The stage shown: the one picked when it is still listed, else the first. */
  protected readonly current = computed(() => {
    const ids = this.stages().map(tatStageId);
    return ids.includes(this.selected()) ? this.selected() : (ids[0] ?? '');
  });

  protected readonly bandCounts = computed(() =>
    (['breaching', 'average', 'within', 'low-volume'] as TatBand[]).map((b) => ({ band: b, count: this.agencies().filter((a) => a.band === b).length })).filter((b) => b.count > 0));

  protected readonly filtered = computed(() => this.agencies().filter((a) => !this.band() || a.band === this.band()));
  protected readonly ranked = computed(() => (this.all() ? this.filtered() : this.filtered().slice(0, RANKING_ROWS)).map((row, i) => ({ rank: i + 1, row })));

  protected readonly bins = computed(() => {
    const r = this.review();
    if (!r) return [];
    const max = Math.max(1, ...r.histogram.map((b) => b.count));
    return r.histogram.map((b) => ({
      ...b,
      height: (100 * b.count) / max,
      label: b.to === null ? `${tatDays(b.from)}+` : `${tatDays(b.from)}–${tatDays(b.to)}`,
    }));
  });

  /** Where the TAT falls across the bins (%), null without a TAT. */
  protected readonly tatLine = computed(() => {
    const r = this.review();
    if (!r || r.tatDays === null || !r.histogram.length) return null;
    return Math.min(100, (100 * r.tatDays) / (r.binWidth * r.histogram.length));
  });

  constructor() {
    effect(() => {
      const id = this.current();
      const query = this.query();
      this.version();
      untracked(() => void this.load(id, query));
    });
  }

  private async load(id: string, query: Record<string, string>): Promise<void> {
    if (!id) {
      this.review.set(null);
      return;
    }
    const [stageModule, stageKind, ...rest] = id.split('|');
    this.loading.set(true);
    this.error.set('');
    try {
      const res = await firstValueFrom(this.http.get<TatStageResponse>(`${TAT_DASHBOARD_API}/stage`,
        { params: { ...query, stageModule, stageKind, stage: rest.join('|') } }));
      if (this.current() === id) this.review.set(res.stage);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected tatText(r: TatStageDetail): string {
    if (r.tatDays === null) return t('staff.tatDashboard.stage.noTat', 'Not set');
    return r.tatMin !== null && r.tatMax !== null && r.tatMin !== r.tatMax ? `${r.tatMin}–${r.tatMax}` : tatDays(r.tatDays);
  }

  /** The six headline cards of the stage under review. */
  protected cards(r: TatStageDetail): { key: string; icon: string; tone: string; label: () => string; value: string | number }[] {
    return [
      { key: 'tat', icon: 'clock', tone: '', label: () => t('staff.tatDashboard.stage.kpi.tat', 'Defined TAT (days)'), value: this.tatText(r) },
      { key: 'average', icon: 'trend', tone: '', label: () => t('staff.tatDashboard.stage.kpi.average', 'Average days'), value: tatDays(r.averageDays) },
      { key: 'longest', icon: 'zap', tone: r.longestDays !== null && r.tatDays !== null && r.longestDays > r.tatDays ? 'bad' : '', label: () => t('staff.tatDashboard.stage.kpi.longest', 'Longest days'), value: tatDays(r.longestDays) },
      { key: 'within', icon: 'checkCircle', tone: 'ok', label: () => t('staff.tatDashboard.stage.kpi.within', 'Finished within TAT'), value: r.within },
      { key: 'breaching', icon: 'alert', tone: 'bad', label: () => t('staff.tatDashboard.stage.kpi.breaching', 'Breaching'), value: r.breaching },
      { key: 'running', icon: 'refresh', tone: 'none', label: () => t('staff.tatDashboard.stage.kpi.running', 'Still running within TAT'), value: r.running },
    ];
  }

  protected standAria(r: TatStageDetail): string {
    return t('staff.tatDashboard.stage.standAria', '{within} finished within TAT, {breaching} breaching, {running} still running', { within: r.within, breaching: r.breaching, running: r.running });
  }

  protected percent(n: number | null): string {
    return n === null ? '–' : `${tatDays(n)}%`;
  }

  protected histAria(r: TatStageDetail): string {
    return r.tatDays === null
      ? t('staff.tatDashboard.stage.histogramAriaNoTat', '{count} finished steps of {stage}; no TAT set', { count: r.completed, stage: r.name })
      : t('staff.tatDashboard.stage.histogramAria', '{count} finished steps of {stage}; TAT {tat} days', { count: r.completed, stage: r.name, tat: this.tatText(r) });
  }
}
