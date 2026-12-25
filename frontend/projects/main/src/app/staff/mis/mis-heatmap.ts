import { TitleCasePipe } from '@angular/common';
import { Component, computed, input, linkedSignal, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { MisDashboardResponse, MisHeatCell, misAmount, misPercent, ragText } from './mis.api';

type Heat = MisDashboardResponse['heat'];
type HeatIndicator = Heat['indicators'][number];

/** A cell as drawn: its text, its colour class and its hover text. */
interface HeatDot { text: string; css: string; title: string }

/** Indicators shown first, and at most. */
export const HEAT_FIRST = 6;
export const HEAT_MAX = 8;

/**
 * 2026-12-09 (MIS improvements): the dashboard's "By state" as a heat map. Rows are states, columns the indicators picked (the first
 * six with a figure; at most eight). A cell with a target is coloured by its status (the indicator's RAG limits and direction, as on
 * the scorecard: green / amber / red, the figure and the status words in its hover text); a cell without a target shows the achieved
 * figure on one teal ramp, light (little) to dark (the most of that indicator's states). "Hide states with no activity" (on at first)
 * leaves out the states with nothing in the indicators picked. The Excel export keeps the full table (the dashboard's).
 */
@Component({
  selector: 'zed-mis-heatmap',
  imports: [TextPipe, TitleCasePipe],
  template: `
    <div class="hm-bar">
      <details class="hm-pick" data-heat-picker>
        <summary>{{ 'Indicators: {n} of {max}' | t: 'staff.mis.heat.pickButton' : { n: picked().length, max: max } }}</summary>
        <div class="hm-list">
          @for (i of candidates(); track i.indicatorId) {
            <label [class.off]="!isPicked(i) && picked().length >= max">
              <input type="checkbox" [checked]="isPicked(i)" [disabled]="!isPicked(i) && picked().length >= max" (change)="toggle(i, $any($event.target).checked)" />
              {{ i.name }}
            </label>
          }
        </div>
      </details>
      <label class="hm-switch form-check form-switch"><input type="checkbox" class="form-check-input" role="switch" [checked]="hideQuiet()" (change)="hideQuiet.set($any($event.target).checked)" data-heat-hide />
        {{ 'Hide states with no activity' | t: 'staff.mis.heat.hideQuiet' }}</label>
      <ul class="hm-legend" [attr.aria-label]="'Legend' | t: 'staff.mis.heat.legendAria'">
        @if (!part()) {
        <li><span class="sw green"></span>{{ 'On track' | t: 'staff.mis.rag.green' }}</li>
        <li><span class="sw amber"></span>{{ 'Watch' | t: 'staff.mis.rag.amber' }}</li>
        <li><span class="sw red"></span>{{ 'Behind' | t: 'staff.mis.rag.red' }}</li>
        }
        <li><span class="sw ramp"></span>@if (part()) { {{ 'Achieved, light (less) to dark (more)' | t: 'staff.mis.heat.rampPart' }} } @else { {{ 'No target: achieved, light (less) to dark (more)' | t: 'staff.mis.heat.rampKey' }} }</li>
      </ul>
    </div>
    @if (columns().length) {
      <div class="hm-scroll">
      <table class="table table-zed hm-table" [style.min-width.px]="150 + columns().length * 128">
        <thead><tr>
          <th class="hm-state">{{ 'State' | t: 'staff.mis.column.state' }}</th>
          @for (i of columns(); track i.indicatorId) { <th class="num">{{ i.name }}</th> }
        </tr></thead>
        <tbody>
          @for (row of rows(); track row.code) {
            <tr [attr.data-state]="row.code">
              <td class="hm-state">{{ row.name | titlecase }}</td>
              @for (c of row.dots; track $index) { <td [class]="'num ' + c.css" [title]="c.title">{{ c.text }}</td> }
            </tr>
          } @empty {
            <tr><td [attr.colspan]="columns().length + 1"><p class="hm-none">{{ 'No state has activity in the indicators picked' | t: 'staff.mis.heat.noneActive' }}</p></td></tr>
          }
        </tbody>
      </table>
      </div>
      @if (hidden()) { <p class="hm-hint">{{ '{n} states with no activity are hidden.' | t: 'staff.mis.heat.hiddenCount' : { n: hidden() } }}</p> }
    } @else {
      <p class="hm-none">{{ 'No figures by state' | t: 'staff.mis.heat.none' }}</p>
    }
  `,
  styles: `
    :host { display: block; }
    .hm-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 18px; margin-bottom: 10px; font-size: 12.5px; color: var(--zt-ink); }
    .hm-pick { position: relative; }
    .hm-pick summary { cursor: pointer; display: inline-flex; align-items: center; gap: 6px; height: 30px; padding: 0 12px; border: 1px solid #9fbcbf; border-radius: 7px; background: #fff; font-size: 12px; font-weight: 700; color: var(--zt-dark); list-style: none; }
    .hm-pick summary::-webkit-details-marker { display: none; }
    .hm-pick summary::after { content: ''; width: 6px; height: 6px; margin: -3px 0 0 2px; border: solid currentColor; border-width: 0 2px 2px 0; transform: rotate(45deg); }
    .hm-list { position: absolute; z-index: 5; top: calc(100% + 4px); left: 0; width: min(340px, 78vw); max-height: 320px; overflow-y: auto; padding: 8px 12px;
      background: #fff; border: 1px solid #dde7e8; border-radius: 10px; box-shadow: 0 6px 18px rgba(16, 61, 64, .14); }
    .hm-list label { display: flex; gap: 8px; align-items: flex-start; padding: 3px 0; overflow-wrap: anywhere; }
    .hm-list label.off { color: #6f8487; }
    .hm-switch { display: inline-flex; gap: 8px; align-items: center; min-height: 0; margin: 0; padding: 0; font-weight: 600; }
    .hm-switch .form-check-input { float: none; margin: 0; }
    .hm-legend { display: flex; flex-wrap: wrap; gap: 4px 14px; margin: 0 0 0 auto; padding: 0; list-style: none; font-size: 11.5px; font-weight: 600; color: #3d5559; }
    .hm-legend li { display: inline-flex; align-items: center; gap: 6px; }
    .sw { width: 14px; height: 10px; border-radius: 2px; }
    .sw.green { background: #cfead9; } .sw.amber { background: #f8e2b4; } .sw.red { background: #f6cdc8; }
    .sw.ramp { width: 40px; background: linear-gradient(90deg, var(--zt-tint-2), var(--zt-soft-2), var(--zt-dark)); }
    /* 2026-12-24: on a phone the table scrolls in its card, not the page. */
    .hm-scroll { position: relative; overflow-x: auto; }
    .hm-table { table-layout: fixed; width: 100%; margin: 0; font-size: 12.5px; border-collapse: separate; border-spacing: 2px; }
    .hm-table th { font-size: 11.5px; line-height: 14px; vertical-align: bottom; overflow-wrap: anywhere; }
    .hm-table td { padding: 6px 8px; border-radius: 4px; overflow-wrap: anywhere; font-variant-numeric: tabular-nums; }
    .hm-table .num { text-align: right; }
    .hm-state { width: 150px; text-align: left; }
    .hm-table td.hm-state { font-weight: 600; }
    td.green { background: #cfead9; color: #1e5a37; font-weight: 700; }
    td.amber { background: #f8e2b4; color: #6b4708; font-weight: 700; }
    td.red { background: #f6cdc8; color: #8f2318; font-weight: 700; }
    td.s0 { background: #f6fafa; color: #6f8487; }
    td.s1 { background: var(--zt-tint-2); color: var(--zt-ink); } td.s2 { background: color-mix(in srgb, var(--zt-mid) 22%, #fff); color: var(--zt-ink); }
    td.s3 { background: color-mix(in srgb, var(--zt-mid) 42%, #fff); color: var(--zt-ink); }
    td.s4 { background: color-mix(in srgb, var(--zt-mid) 75%, #fff); color: var(--zt-ink); } td.s5 { background: var(--zt-dark); color: #fff; font-weight: 700; }
    /* 2026-12-16: the table skin paints each cell white over its own background (an inset shadow of --bs-table-bg); the shades
       showed white and the darkest cell's white number was hidden. */
    td:is(.green, .amber, .red, .s0, .s1, .s2, .s3, .s4, .s5) { --bs-table-bg: transparent; --bs-table-bg-state: transparent; }
    .hm-none { padding: 18px; margin: 0; text-align: center; color: #6b7f80; font-size: 13px; }
    .hm-hint { margin: 8px 0 0; font-size: 11.5px; color: #6f8487; }
  `,
})
export class MisHeatmap {
  readonly heat = input.required<Heat>();
  /** 2026-12-25: a Master Admin's own part has no targets, so no traffic lights. */
  readonly part = input(false);
  protected readonly max = HEAT_MAX;

  /** The indicators with a figure or a target in some state. */
  protected readonly candidates = computed(() => {
    const h = this.heat();
    return h.indicators.filter((i) => h.cells.some((c) => c.indicatorId === i.indicatorId && (c.achieved !== null || c.target !== null)));
  });

  /** The indicators picked: the first six with a figure until the user picks (kept while still offered). */
  protected readonly picked = linkedSignal<HeatIndicator[], number[]>({
    source: this.candidates,
    computation: (list, previous) => {
      const kept = previous?.value.filter((id) => list.some((i) => i.indicatorId === id)) ?? [];
      return kept.length ? kept : list.slice(0, HEAT_FIRST).map((i) => i.indicatorId);
    },
  });
  protected readonly hideQuiet = signal(true);

  protected readonly columns = computed(() => {
    const ids = this.picked();
    return this.candidates().filter((i) => ids.includes(i.indicatorId));
  });

  private readonly all = computed(() => {
    const h = this.heat();
    const cells = new Map(h.cells.map((c) => [`${c.indicatorId}|${c.stateCode}`, c]));
    const columns = this.columns();
    // The ramp's top: each indicator's highest achieved among its states without a target.
    const top = new Map(columns.map((i) => [i.indicatorId, Math.max(0, ...h.states.map((s) => {
      const c = cells.get(`${i.indicatorId}|${s.code}`);
      return c && c.target === null && c.achieved !== null ? c.achieved : 0;
    }))]));
    return h.states.map((s) => {
      const row = columns.map((i) => cells.get(`${i.indicatorId}|${s.code}`) ?? null);
      return {
        code: s.code,
        name: s.name,
        active: row.some((c) => !!c && ((c.achieved ?? 0) !== 0 || c.target !== null)),
        dots: row.map((c, n) => this.dot(c, columns[n], s.name, top.get(columns[n].indicatorId) ?? 0)),
      };
    });
  });

  protected readonly rows = computed(() => (this.hideQuiet() ? this.all().filter((r) => r.active) : this.all()));
  protected readonly hidden = computed(() => (this.hideQuiet() ? this.all().length - this.rows().length : 0));

  protected isPicked(i: HeatIndicator): boolean {
    return this.picked().includes(i.indicatorId);
  }

  protected toggle(i: HeatIndicator, on: boolean): void {
    const ids = this.picked().filter((id) => id !== i.indicatorId);
    this.picked.set(on && ids.length < HEAT_MAX ? [...ids, i.indicatorId] : ids);
  }

  private dot(c: MisHeatCell | null, i: HeatIndicator, state: string, top: number): HeatDot {
    if (!c || (c.achieved === null && c.target === null)) return { text: '–', css: 's0', title: `${state} · ${i.name}` };
    const achieved = misAmount(c.achieved, i.unit);
    if (c.target !== null) {
      return {
        text: c.percent !== null ? misPercent(c.percent) : achieved,
        css: c.rag ?? 's0',
        title: t('staff.mis.heat.cellTitleRag', '{state} · {name}: {achieved} of {target} ({status})', {
          state, name: i.name, achieved, target: misAmount(c.target, i.unit), status: ragText(c.rag, c.target),
        }),
      };
    }
    const share = top > 0 && c.achieved !== null ? c.achieved / top : 0;
    const step = c.achieved === null || c.achieved === 0 ? 0 : Math.min(5, 1 + Math.floor(share * 4.999));
    return { text: achieved, css: `s${step}`, title: t('staff.mis.heat.cellTitle', '{state} · {name}: {achieved} of {target}', { state, name: i.name, achieved, target: t('staff.mis.heat.noTarget', 'no target') }) };
  }
}
