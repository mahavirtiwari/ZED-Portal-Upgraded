import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatStepRow, tatDays, tatModuleName, tatStageId, tatStageKindName, tatVerdictName } from './tat-dashboard.api';

type SortKey = 'name' | 'steps' | 'within' | 'late' | 'latePercent' | 'averageDays' | 'tatDays';

/**
 * 2026-12-05 (TAT console views): completed-step performance — for each timed status and each TAT relation, the steps finished
 * (whatever the case's status now): average days against the TAT days, finished in time against late, % late and a verdict chip
 * (Mostly on time / Some delays / Mostly late), as a sortable table with a bar per row (average days, the TAT as a mark). A stage's
 * name opens its stage review. The historical side of the dashboard, whose other cards count the open cases.
 */
@Component({
  selector: 'zed-tat-steps',
  imports: [TextPipe],
  styleUrl: './tat-views.scss',
  styles: `
    .ts-tools { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; margin-bottom: 10px; }
    .ts-sort { border: 0; background: none; padding: 0; font: inherit; font-weight: inherit; color: inherit; text-align: inherit; }
    .ts-sort:hover { text-decoration: underline; }
    .ts-sort .arrow { margin-left: 3px; font-size: 11px; }
    .ts-bar { width: 22%; min-width: 110px; }
    .ts-group td { padding-top: 12px; font-size: 11px; font-weight: 800; letter-spacing: 1px; text-transform: uppercase; color: var(--mute); background: #f7fbfb; }
  `,
  template: `
    <section class="tv-box" aria-labelledby="ts-h" data-steps>
      <div class="tv-head">
        <h3 id="ts-h">{{ 'Completed-step performance' | t: 'staff.tatDashboard.steps.heading' }}</h3>
        <div class="tv-chips" role="group" [attr.aria-label]="'Show' | t: 'staff.tatDashboard.steps.showAria'">
          @for (k of kinds; track k.key) {
            <button type="button" class="tv-chip" [class.on]="kind() === k.key" [attr.aria-pressed]="kind() === k.key" (click)="kind.set(k.key)">{{ k.label() }}</button>
          }
        </div>
      </div>
      @if (shown().length) {
        <div class="table-responsive">
          <table class="table table-zed tv-table">
            <thead><tr>
              @for (c of columns; track c.key) {
                <th [class.num]="c.key !== 'name'" [attr.aria-sort]="sortKey() === c.key ? (desc() ? 'descending' : 'ascending') : 'none'">
                  <button type="button" class="ts-sort" (click)="sort(c.key)">{{ c.label() }}@if (sortKey() === c.key) { <span class="arrow" aria-hidden="true">{{ desc() ? '▼' : '▲' }}</span> }</button>
                </th>
                @if (c.key === 'tatDays') { <th class="ts-bar">{{ 'Average against TAT' | t: 'staff.tatDashboard.steps.column.bar' }}</th> }
              }
              <th>{{ 'Verdict' | t: 'staff.tatDashboard.steps.column.verdict' }}</th>
            </tr></thead>
            <tbody>
              @for (g of groups(); track g.module) {
                @if (groups().length > 1) { <tr class="ts-group"><td colspan="10">{{ moduleName(g.module) }}</td></tr> }
                @for (r of g.rows; track r.kind + r.key) {
                  <tr [attr.data-step]="r.module + ':' + r.kind + ':' + r.key">
                    <td>
                      <button type="button" class="tv-link" (click)="review.emit(stageId(r))">{{ r.name }}</button>
                      <small class="sub">{{ kindName(r.kind) }}</small>
                    </td>
                    <td class="num">{{ r.steps }}</td>
                    <td class="num">{{ r.within }}</td>
                    <td class="num" [class.late]="r.late > 0">{{ r.late }}</td>
                    <td class="num">{{ r.latePercent === null ? '–' : days(r.latePercent) + '%' }}</td>
                    <td class="num">{{ days(r.averageDays) }}</td>
                    <td class="num">{{ days(r.tatDays) }}</td>
                    <td class="ts-bar">
                      <span class="tv-track" role="img" [attr.aria-label]="barText(r)" [title]="barText(r)">
                        <span class="tv-fill" [class.over]="r.tatDays !== null && r.averageDays > r.tatDays" [style.width.%]="width(r.averageDays)"></span>
                        @if (r.tatDays !== null) { <span class="tv-mark" [style.left.%]="width(r.tatDays)"></span> }
                      </span>
                    </td>
                    <td><span class="tv-tag" [class]="r.verdict">{{ verdictName(r.verdict) }}</span></td>
                  </tr>
                }
              }
            </tbody>
          </table>
        </div>
      } @else {
        <p class="tv-none">{{ 'No finished steps under these filters' | t: 'staff.tatDashboard.steps.none' }}</p>
      }
      <p class="tv-hint">{{ 'Steps finished by any case read (open ones and those closed in the last 13 months). A status is measured only when its start and end dates are recorded; a status that keeps no date of its own (for example desktop assessment in progress) shows through the TAT relations. Mostly on time: up to 20% late; mostly late: half or more.' | t: 'staff.tatDashboard.steps.hint' }}</p>
    </section>
  `,
})
export class TatSteps {
  readonly steps = input.required<TatStepRow[]>();
  /** A stage to review ("module|kind|key"). */
  readonly review = output<string>();

  protected readonly kind = signal<'' | 'status' | 'relation'>('');
  protected readonly sortKey = signal<SortKey>('latePercent');
  protected readonly desc = signal(true);

  protected readonly moduleName = tatModuleName;
  protected readonly days = tatDays;
  protected readonly kindName = tatStageKindName;
  protected readonly verdictName = tatVerdictName;
  protected readonly stageId = tatStageId;

  protected readonly kinds: { key: '' | 'status' | 'relation'; label: () => string }[] = [
    { key: '', label: () => t('staff.tatDashboard.steps.kind.all', 'All') },
    { key: 'status', label: () => t('staff.tatDashboard.steps.kind.status', 'Statuses') },
    { key: 'relation', label: () => t('staff.tatDashboard.steps.kind.relation', 'Relations') },
  ];

  protected readonly columns: { key: SortKey; label: () => string }[] = [
    { key: 'name', label: () => t('staff.tatDashboard.steps.column.stage', 'Status or relation') },
    { key: 'steps', label: () => t('staff.tatDashboard.steps.column.finished', 'Finished') },
    { key: 'within', label: () => t('staff.tatDashboard.steps.column.within', 'In time') },
    { key: 'late', label: () => t('staff.tatDashboard.steps.column.late', 'Late') },
    { key: 'latePercent', label: () => t('staff.tatDashboard.steps.column.latePercent', '% late') },
    { key: 'averageDays', label: () => t('staff.tatDashboard.steps.column.average', 'Average days') },
    { key: 'tatDays', label: () => t('staff.tatDashboard.steps.column.tat', 'TAT days') },
  ];

  protected readonly shown = computed(() => this.steps().filter((r) => !this.kind() || r.kind === this.kind()));

  /** The longest of the averages and TATs: the bars' scale. */
  private readonly max = computed(() => Math.max(1, ...this.shown().map((r) => Math.max(r.averageDays, r.tatDays ?? 0))));

  /** The rows by module (the server's module order), sorted within. */
  protected readonly groups = computed(() => {
    const key = this.sortKey();
    const dir = this.desc() ? -1 : 1;
    const groups: { module: string; rows: TatStepRow[] }[] = [];
    for (const r of this.shown()) {
      let g = groups.find((x) => x.module === r.module);
      if (!g) groups.push((g = { module: r.module, rows: [] }));
      g.rows.push(r);
    }
    for (const g of groups) {
      g.rows.sort((a, b) => {
        if (key === 'name') return dir * a.name.localeCompare(b.name);
        const x = a[key] ?? -1;
        const y = b[key] ?? -1;
        return x === y ? a.name.localeCompare(b.name) : dir * (x - y);
      });
    }
    return groups;
  });

  protected sort(key: SortKey): void {
    if (this.sortKey() === key) this.desc.update((d) => !d);
    else {
      this.sortKey.set(key);
      this.desc.set(key !== 'name');
    }
  }

  protected width(days: number): number {
    return Math.min(100, (100 * days) / this.max());
  }

  protected barText(r: TatStepRow): string {
    return r.tatDays === null
      ? t('staff.tatDashboard.stuck.barNoTat', '{days} days on average · no TAT', { days: tatDays(r.averageDays) })
      : t('staff.tatDashboard.stuck.bar', '{days} days on average · TAT {tat} days', { days: tatDays(r.averageDays), tat: tatDays(r.tatDays) });
  }
}
