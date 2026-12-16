import { Component, ElementRef, afterNextRender, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { SideDrawer } from '../side-drawer';
import { TableExport } from '../table-export';
import { TextPipe, t } from '../../content/page-text';

/** Indian digit grouping (charts.ts formatCount; not imported, charts.ts imports this panel). */
const formatCount = (n: number) => n.toLocaleString('en-IN');

/** One row of a ranking: its rank by count (1 = most), the name shown, the full name (export) and the count. */
export interface RankRow {
  rank: number;
  label: string;
  value: number;
  /** The name in full for the export ("10-Manufacture of food products" for "10 Food products"). */
  full?: string;
}

/** How a ranking's side panel is worded: its title, the search box, the export's sheet and columns. */
export interface RankPanelInfo {
  /** "All districts". */
  title: string;
  /** "Search a district". */
  search: string;
  /** The export's name column ("District"). */
  column: string;
  /** The export's sheet and file name ("Districts"). */
  sheet: string;
  /** The export's count column ("Registered units"). */
  units: string;
}

export type RankPanelSort = 'high' | 'low' | 'name';

/**
 * 2026-12-11 (the user, staff dashboard: Top states / districts / sectors "Please make this scrollable in place of showing entire
 * list ... It will be too long"; option B of the three designs approved): every row of a ranking in the History-style right side
 * panel (zed-side-drawer), with a search box, the sort (highest or lowest first, A to Z), how many rows match and their total, and
 * an Excel export of the rows shown. The card keeps its top five. Esc closes it.
 */
@Component({
  selector: 'zed-rank-panel',
  imports: [SideDrawer, TextPipe],
  host: { '(document:keydown.escape)': 'closed.emit()' },
  template: `
    <zed-side-drawer [id]="id()" [title]="info().title" [subtitle]="subtitle()" (closed)="closed.emit()">
      <div class="rp-tools">
        <label class="rp-search">
          <span class="visually-hidden">{{ info().search }}</span>
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14M21 21l-4.35-4.35" /></svg>
          <input #search type="search" class="form-control" [placeholder]="info().search" [value]="query()" (input)="query.set($any($event.target).value)" />
        </label>
        <label class="rp-sort">
          <span class="visually-hidden">{{ 'Sort {list}' | t: 'staff.dashboard.chart.rank.sortLabel' : { list: info().title } }}</span>
          <select class="form-select" [value]="sort()" (change)="sort.set($any($event.target).value)">
            <option value="high">{{ 'Highest first' | t: 'staff.dashboard.chart.rank.sortHigh' }}</option>
            <option value="low">{{ 'Lowest first' | t: 'staff.dashboard.chart.rank.sortLow' }}</option>
            <option value="name">{{ 'A to Z' | t: 'staff.dashboard.chart.rank.sortName' }}</option>
          </select>
        </label>
      </div>
      <p class="rp-count" aria-live="polite">{{ countText() }}</p>
      <ol class="rp-list">
        @for (it of rows(); track it.label) {
          <li [title]="'{label}: {value} {units}' | t: 'staff.dashboard.chart.rank.rowTooltip' : { label: it.label, value: format(it.value), units: unitWord() }">
            <span class="rp-rank">{{ it.rank }}</span>
            <span class="rp-label">{{ it.label }}</span>
            <span class="rp-value">{{ format(it.value) }}</span>
            <span class="rp-track"><span class="rp-bar" [style.width.%]="width(it.value)"></span></span>
          </li>
        } @empty {
          <li class="rp-empty">{{ query() ? ('Nothing matches "{text}".' | t: 'staff.dashboard.chart.rank.panel.noMatch' : { text: query() }) : ('No data' | t: 'staff.dashboard.chart.empty') }}</li>
        }
      </ol>
      <div drawer-foot class="rp-foot">
        @if (error()) { <span class="rp-error" role="alert">{{ error() }}</span> }
        <button type="button" class="btn btn-primary rp-export" [disabled]="busy() || !rows().length" (click)="export()">
          {{ busy() ? ('Exporting…' | t: 'staff.dashboard.chart.rank.panel.exporting') : ('Export to Excel' | t: 'staff.dashboard.chart.rank.panel.export') }}
        </button>
        <button type="button" class="btn btn-outline-secondary" (click)="closed.emit()">{{ 'Close' | t: 'staff.dashboard.chart.rank.panel.close' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .rp-tools { display: flex; gap: 10px; margin-bottom: 10px; }
    .rp-search { position: relative; flex: 1; min-width: 0; margin: 0; }
    .rp-search svg { position: absolute; left: 11px; top: 50%; width: 16px; height: 16px; transform: translateY(-50%); color: #6f8487; fill: none; stroke: currentColor;
      stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; pointer-events: none; }
    .rp-search input { height: 38px; padding-left: 34px; font-size: 13px; border-color: #b9cdcf; }
    .rp-sort { flex: none; margin: 0; }
    .rp-sort select { height: 38px; font-size: 13px; border-color: #b9cdcf; }
    .rp-count { margin: 0 0 4px; font-size: 12px; font-weight: 600; color: #6f8487; }
    .rp-list { list-style: none; margin: 0; padding: 0; }
    .rp-list li { display: grid; grid-template-columns: 36px minmax(0, 1fr) auto; align-items: center; padding: 10px 0 0; line-height: 16px; }
    .rp-rank { font-size: 12px; font-weight: 700; color: #6f8487; font-variant-numeric: tabular-nums; }
    .rp-label { font-size: 13px; font-weight: 600; color: var(--zt-ink); white-space: normal; overflow-wrap: break-word; }
    .rp-value { padding-left: 8px; font-size: 13px; font-weight: 700; color: var(--zt-ink); font-variant-numeric: tabular-nums; }
    .rp-track { grid-column: 2 / 4; display: block; height: 5px; margin-top: 4px; border-radius: 3px; background: #e9efef; }
    .rp-bar { display: block; height: 100%; border-radius: 3px; background: var(--zt-mid); min-width: 2px; }
    .rp-list li.rp-empty { display: block; text-align: center; color: #6b7f80; padding: 24px 0; }
    .rp-foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: flex-end; gap: 10px; width: 100%; }
    .rp-error { margin-right: auto; font-size: 12.5px; color: #c8473c; }
    @media (max-width: 479.98px) { .rp-tools { flex-wrap: wrap; } .rp-sort, .rp-sort select { width: 100%; } }
  `,
})
export class RankPanel {
  private readonly tables = inject(TableExport);
  readonly id = input('rank-panel');
  /** Every row, with its rank by count. */
  readonly items = input.required<RankRow[]>();
  readonly info = input.required<RankPanelInfo>();
  /** What the counts are ("Registered", "Certified"). */
  readonly valueHeading = input('');
  readonly closed = output<void>();

  protected readonly query = signal('');
  protected readonly sort = signal<RankPanelSort>('high');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  private readonly search = viewChild<ElementRef<HTMLInputElement>>('search');

  protected readonly unitWord = computed(() => (this.valueHeading() || t('staff.dashboard.chart.rank.unitsLabel', 'Units')).toLowerCase());
  protected readonly subtitle = computed(() =>
    t('staff.dashboard.chart.rank.panel.subtitle', '{units} units, with the filters set on the dashboard', { units: this.valueHeading() || t('staff.dashboard.chart.rank.unitsLabel', 'Units') }),
  );
  private readonly max = computed(() => Math.max(1, ...this.items().map((i) => i.value)));

  /** The rows matching the search (by the name shown or in full), in the chosen order; the rank stays the rank by count. */
  protected readonly rows = computed(() => {
    const q = this.query().trim().toLowerCase();
    const found = q ? this.items().filter((i) => i.label.toLowerCase().includes(q) || (i.full ?? '').toLowerCase().includes(q)) : [...this.items()];
    switch (this.sort()) {
      case 'low': return found.sort((a, b) => b.rank - a.rank);
      case 'name': return found.sort((a, b) => a.label.localeCompare(b.label));
      default: return found.sort((a, b) => a.rank - b.rank);
    }
  });

  /** "42 in the list · 54 registered", or "3 of 42 match · 5 registered" while searching. */
  protected readonly countText = computed(() => {
    const rows = this.rows();
    const sum = formatCount(rows.reduce((n, r) => n + r.value, 0));
    const total = formatCount(this.items().length);
    return this.query().trim()
      ? t('staff.dashboard.chart.rank.panel.countMatch', '{shown} of {total} match · {sum} {units}', { shown: formatCount(rows.length), total, sum, units: this.unitWord() })
      : t('staff.dashboard.chart.rank.panel.countAll', '{total} in the list · {sum} {units}', { total, sum, units: this.unitWord() });
  });

  constructor() {
    afterNextRender(() => this.search()?.nativeElement.focus());
  }

  protected width(v: number): number {
    return (v / this.max()) * 100;
  }

  protected format(v: number): string {
    return formatCount(v);
  }

  /** The rows shown (search and order as on screen) as one Excel sheet, with the names in full. */
  protected async export(): Promise<void> {
    if (this.busy()) return;
    const info = this.info();
    this.busy.set(true);
    this.error.set('');
    try {
      await this.tables.xlsx(`zed-${info.sheet.toLowerCase().replace(/[^a-z0-9]+/g, '-')}`, [{
        name: info.sheet,
        columns: [t('staff.dashboard.analytics.export.column.rank', 'Rank'), info.column, info.units],
        rows: this.rows().map((r) => [r.rank, r.full ?? r.label, r.value]),
      }]);
    } catch {
      this.error.set(t('staff.dashboard.chart.rank.panel.exportError', 'The list could not be exported. Please try again.'));
    } finally {
      this.busy.set(false);
    }
  }
}
