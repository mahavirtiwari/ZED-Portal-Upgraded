import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, model, signal, untracked } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import { TAT_DASHBOARD_API, TatStageOption, TatStageDetail, TatStageResponse, tatAgencyLabel, tatDays, tatModuleName, tatStageId } from './tat-dashboard.api';

/**
 * 2026-12-05 (TAT console views): the stage review — pick a status or a relation and see its defined TAT, average and longest days,
 * finished within against breaching (and those still running), the spread of the finished durations with the TAT line, and the worst
 * 12 agencies at that stage. 2026-12-15 (approved TAT dashboard v3): stage buttons in journey order instead of the list, four figures;
 * the agency ranking moved to the "Organisations and consultants" view (TatPeople).
 */
@Component({
  selector: 'zed-tat-stage-review',
  imports: [TextPipe, DashIcon],
  styleUrls: ['./tat-ui.scss'],
  styles: `
    .chooser { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; padding: 14px 20px; border-bottom: 1px solid var(--line); }
    .chooser .mod { width: 100%; font-size: 12px; font-weight: 800; letter-spacing: .5px; text-transform: uppercase; color: var(--mute); }
    .chooser button { padding: 7px 12px; border: 1px solid var(--line); border-radius: 10px; background: #fff; font-size: 12.5px; font-weight: 700; color: #33504f; text-align: left; }
    .chooser button em { margin-right: 6px; font-style: normal; font-weight: 600; color: var(--grey); }
    .chooser button.on { background: var(--teal); border-color: var(--teal); color: #fff; } .chooser button.on em { color: #cfe3e4; }
    .sr-strip { padding: 16px 20px 0; margin: 0; }
    .sr-cols { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 18px; padding: 18px 20px 20px; }
    .sr-hist { position: relative; display: flex; align-items: stretch; gap: 6px; height: 170px; margin-top: 22px; }
    .sr-bin { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; align-items: center; gap: 4px; }
    .sr-bin-val { font-size: 12px; font-weight: 700; }
    .sr-bin-bar { flex: 1; width: 100%; display: flex; align-items: flex-end; border-bottom: 1px solid var(--line); }
    .sr-bin-bar span { width: 100%; border-radius: 5px 5px 0 0; background: var(--zt-mid); }
    .sr-bin-bar span.some { min-height: 3px; } .sr-bin-bar span.over { background: var(--bad); }
    .sr-bin-label { font-size: 11px; color: var(--mute); text-align: center; line-height: 13px; }
    .sr-tat { position: absolute; top: -8px; bottom: 30px; width: 0; border-left: 2px dashed var(--bad); }
    .sr-tat span { position: absolute; top: -16px; left: 4px; font-size: 11.5px; font-weight: 700; color: var(--bad); white-space: nowrap; }
    @media (max-width: 1199.98px) { .sr-cols { grid-template-columns: 1fr; } }
  `,
  template: `
    <section class="tb" aria-labelledby="sr-h" data-stage-review>
      <h3 id="sr-h" class="visually-hidden">{{ 'Stage review' | t: 'staff.tatDashboard.stage.heading' }}</h3>
      @if (error()) { <div class="alert alert-danger m-3" role="alert">{{ error() }}</div> }
      @if (!stages().length) {
        <p class="empty" style="margin: 16px 20px">{{ 'No stage measured under these filters' | t: 'staff.tatDashboard.stage.none' }}</p>
      } @else {
        <div class="chooser" role="group" [attr.aria-label]="'Status or relation' | t: 'staff.tatDashboard.stage.pickAria'">
          @for (g of groups(); track g.module) {
            @if (groups().length > 1) { <span class="mod">{{ moduleName(g.module) }}</span> }
            @for (s of g.stages; track s.id; let i = $index) {
              <button type="button" [class.on]="current() === s.id" [attr.aria-pressed]="current() === s.id" [attr.data-stage]="s.id" (click)="selected.set(s.id)">
                <em>{{ s.kind === 'relation' ? ('Relation' | t: 'staff.tatDashboard.stageKind.relation') : i + 1 }}</em>{{ s.name }}</button>
            }
          }
        </div>
        @if (review(); as r) {
          <div class="tf-strip sr-strip" [style.opacity]="loading() ? .55 : 1">
            <div class="tf k-mid" data-kpi="average">
              <span class="ic"><zed-dash-icon name="clock" [size]="22" /></span>
              <b>{{ r.tatDays === null ? days(r.averageDays) : ('{days} / {tat} d' | t: 'staff.tatDashboard.stage.kpi.against' : { days: days(r.averageDays), tat: tatText(r) }) }}</b>
              <span class="lb">{{ 'Average against the TAT' | t: 'staff.tatDashboard.stage.kpi.averageTat' }}</span>
              <small>{{ 'Longest {days} days' | t: 'staff.tatDashboard.stage.kpi.longestNote' : { days: days(r.longestDays) } }}</small>
            </div>
            <div class="tf k-good" data-kpi="within">
              <span class="ic"><zed-dash-icon name="checkCircle" [size]="22" /></span><b>{{ r.within }}</b>
              <span class="lb">{{ 'Finished within TAT' | t: 'staff.tatDashboard.stage.kpi.within' }}</span>
              <small>{{ r.completed ? ('{percent} of finished steps' | t: 'staff.tatDashboard.stage.kpi.withinNote' : { percent: percent(r.within, r.completed) }) : ('No finished steps yet' | t: 'staff.tatDashboard.stage.noFinished') }}</small>
            </div>
            <div class="tf k-bad" [class.hot]="r.breaching > 0" data-kpi="breaching">
              <span class="ic"><zed-dash-icon name="alert" [size]="22" /></span><b>{{ r.breaching }}</b>
              <span class="lb">{{ 'Breaching' | t: 'staff.tatDashboard.stage.kpi.breaching' }}</span>
              <small>{{ 'Finished late or still past the TAT' | t: 'staff.tatDashboard.stage.kpi.breachingNote' }}</small>
            </div>
            <div class="tf" data-kpi="running">
              <span class="ic"><zed-dash-icon name="refresh" [size]="22" /></span><b>{{ r.running }}</b>
              <span class="lb">{{ 'Still running' | t: 'staff.tatDashboard.stage.kpi.runningShort' }}</span>
              <small>{{ 'At this stage, inside the TAT' | t: 'staff.tatDashboard.stage.kpi.runningNote' }}</small>
            </div>
          </div>
          <div class="sr-cols">
            <div>
              <div class="cg">{{ 'Days taken, finished steps' | t: 'staff.tatDashboard.stage.histogram' }}</div>
              @if (r.histogram.length) {
                <div class="sr-hist" role="img" [attr.aria-label]="histAria(r)">
                  @for (b of bins(); track b.from) {
                    <div class="sr-bin" [attr.data-bin]="b.from">
                      <span class="sr-bin-val">{{ b.count || '' }}</span>
                      <span class="sr-bin-bar"><span [class.over]="b.over" [class.some]="b.count > 0" [style.height.%]="b.height"></span></span>
                      <span class="sr-bin-label">{{ b.label }}</span>
                    </div>
                  }
                  @if (tatLine() !== null) {
                    <span class="sr-tat" [style.left.%]="tatLine()"><span>{{ 'TAT {days}' | t: 'staff.tatDashboard.stage.tatLine' : { days: days(r.tatDays) } }}</span></span>
                  }
                </div>
              } @else {
                <p class="empty" data-no-finished>{{ 'No finished steps yet' | t: 'staff.tatDashboard.stage.noFinished' }}</p>
              }
            </div>
            <div>
              <div class="cg">{{ orgWord() ? ('Slowest organisations at this stage' | t: 'staff.tatDashboard.stage.orgs') : ('Slowest agencies at this stage' | t: 'staff.tatDashboard.stage.agencies2') }}</div>
              @if (r.agencies.length) {
                <div class="table-responsive">
                  <table class="table table-zed tt">
                    <thead><tr>
                      <th>{{ orgWord() ? ('Organisation' | t: 'staff.tatDashboard.people.column.org') : ('Agency' | t: 'staff.tatDashboard.agencies.column.agency') }}</th>
                      <th class="rt">{{ 'Checks' | t: 'staff.tatDashboard.agencies.column.checks' }}</th>
                      <th class="rt">{{ 'Breaching' | t: 'staff.tatDashboard.agencies.column.breaching' }}</th>
                      <th class="rt">{{ 'Breach share' | t: 'staff.tatDashboard.agencies.column.share' }}</th>
                    </tr></thead>
                    <tbody>
                      @for (a of r.agencies; track $index) {
                        <tr [attr.data-stage-agency]="a.id">
                          <td>{{ agencyLabel(a, $index) }}@if (a.name && a.id) { <span class="k">{{ a.id }}</span> }</td>
                          <td class="rt">{{ a.checks }}</td>
                          <td class="rt" [class.text-danger]="a.breaching > 0">{{ a.breaching }}</td>
                          <td class="rt">{{ a.breachPercent === null ? '–' : days(a.breachPercent) + '%' }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              } @else {
                <p class="empty">{{ orgWord() ? ('No organisation has breached this stage' | t: 'staff.tatDashboard.stage.noOrgs') : ('No agency has breached this stage' | t: 'staff.tatDashboard.stage.noAgencies') }}</p>
              }
            </div>
          </div>
          <p class="hint">{{ 'Breaching counts the steps finished late and the cases still at this stage past the TAT.' | t: 'staff.tatDashboard.stage.hint' }}</p>
        } @else if (loading()) {
          <p class="hint">{{ 'Loading…' | t: 'staff.tatDashboard.loading' }}</p>
        }
      }
    </section>
  `,
})
export class TatStageReview {
  private readonly http = inject(HttpClient);

  readonly stages = input.required<TatStageOption[]>();
  /** Say "organisations" (the handholding) rather than "agencies". */
  readonly orgWord = input(false);
  /** The page's filters as the API's query. */
  readonly query = input<Record<string, string>>({});
  /** The stage under review ("module|kind|key"; '' = the first). */
  readonly selected = model('');
  /** Changes when the page's figures are read again (its Refresh). */
  readonly version = input('');

  protected readonly review = signal<TatStageDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  protected readonly moduleName = tatModuleName;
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

  protected percent(part: number, whole: number): string {
    return whole ? `${Math.round((100 * part) / whole)}%` : '–';
  }

  protected histAria(r: TatStageDetail): string {
    return r.tatDays === null
      ? t('staff.tatDashboard.stage.histogramAriaNoTat', '{count} finished steps of {stage}; no TAT set', { count: r.completed, stage: r.name })
      : t('staff.tatDashboard.stage.histogramAria', '{count} finished steps of {stage}; TAT {tat} days', { count: r.completed, stage: r.name, tat: this.tatText(r) });
  }
}
