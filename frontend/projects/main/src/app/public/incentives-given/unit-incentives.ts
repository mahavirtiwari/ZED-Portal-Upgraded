import { Component, computed, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { GivenIncentive, UnitIncentives, count, dayOf, incentiveName, rupees } from './incentives-given.model';

interface Cell { code: string; name: string; text: string; none: boolean }

/** Everything one unit got (rule 101): the amount of each incentive at each level, then date by date. In the pop-up and under "Check one unit". */
@Component({
  selector: 'zed-unit-incentives',
  imports: [TextPipe],
  template: `
    @let u = unit();
    <dl class="facts">@for (f of facts(); track f.key) { <div [attr.data-k]="f.key" [class.n]="f.key === 'udyam'"><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }</dl>
    @if (u.levels) {
      <h3>{{ shows('amount') ? ('Amount at each level' | t: 'public.incentivesGiven.unit.byLevel') : ('Number of incentives at each level' | t: 'public.incentivesGiven.unit.byLevelCount') }}</h3>
      <div class="tw"><table data-levels>
        <thead><tr><th>{{ 'Incentive' | t: 'public.incentivesGiven.unit.column.incentive' }}</th>@for (c of total(); track c.code) { <th class="n" [class.tt]="!c.code">{{ c.name }}</th> }</tr></thead>
        <tbody>@for (r of rows(); track r.name) { <tr><td><b>{{ r.name }}</b></td>@for (c of r.cells; track c.code) { <td class="n" [class.tt]="!c.code" [class.z]="c.none" [attr.data-t]="c.name">{{ c.text }}</td> }</tr> }</tbody>
        @if (rows().length > 1) { <tfoot><tr><td>{{ 'Total' | t: 'public.incentivesGiven.unit.column.total' }}</td>@for (c of total(); track c.code) { <td class="n" [class.tt]="!c.code" [attr.data-t]="c.name">{{ c.text }}</td> }</tr></tfoot> }
      </table></div>
    }
    <h3>{{ shows('date') ? ('Date by date' | t: 'public.incentivesGiven.unit.byDate') : ('Each incentive' | t: 'public.incentivesGiven.unit.each') }}</h3>
    <div class="tw"><table data-dates>
      <thead><tr>
        @if (shows('date')) { <th class="d">{{ 'Date given' | t: 'public.incentivesGiven.unit.column.date' }}</th> }<th>{{ 'Incentive' | t: 'public.incentivesGiven.unit.column.incentive' }}</th>
        @if (shows('level')) { <th class="lv">{{ 'Level' | t: 'public.incentivesGiven.unit.column.level' }}</th> }@if (shows('amount')) { <th class="n tt">{{ 'Amount' | t: 'public.incentivesGiven.unit.column.amount' }}</th> }
      </tr></thead>
      <tbody>
        @for (i of u.items; track $index) {
          <tr>
            @if (shows('date')) { <td class="d">{{ day(i.date) }}</td> }
            <td><b>{{ nameOf(i) }}</b>@for (x of under(i); track x) { <span>{{ x }}</span> }</td>
            @if (shows('level')) { <td class="lv" [attr.data-t]="'Level' | t: 'public.incentivesGiven.unit.column.level'">{{ level(i) }}</td> }
            @if (shows('amount')) { <td class="n tt" [attr.data-t]="'Amount' | t: 'public.incentivesGiven.unit.column.amount'">{{ rupees(i.amount) }}</td> }
          </tr>
        }
      </tbody>
    </table></div>
  `,
  styles: `
    :host { display: block; --ink: var(--zt-ink, #174a4e); --line: #d5e0e1; color: #2b3a3c; }
    dl { margin: 0; } dt { font-size: 13px; font-weight: 400; color: #56676a; } dd { margin: 2px 0 0; font-size: 15px; font-weight: 600; line-height: 1.4; color: var(--ink); overflow-wrap: anywhere; }
    .facts { display: flex; flex-wrap: wrap; gap: 1px; border: 1px solid var(--line); border-radius: 8px; background: var(--line); overflow: hidden; } .facts > div { flex: 1 1 130px; padding: 13px 18px; background: #f4f9f9; } .facts > .n { flex-basis: 215px; }
    h3 { margin: 26px 0 0; font-size: 17px; font-weight: 700; color: var(--ink); }
    .tw { margin-top: 10px; border: 1px solid var(--line); border-radius: 8px; overflow: hidden; }
    table { width: 100%; border-collapse: collapse; font-size: 14px; } th, td { padding: 12px 14px; text-align: left; line-height: 1.45; vertical-align: top; } th { font-size: 13.5px; font-weight: 600; } td { border-bottom: 1px solid #dfe7e8; overflow-wrap: anywhere; }
    tbody tr:last-child td { border-bottom: 0; } td b { font-weight: 600; color: var(--ink); } /* Over the old site skin (16px, black). */ table :is(tbody, tfoot) tr td { font-size: 14px; } table tbody tr td { color: #2b3a3c; } .lv { width: 90px; white-space: nowrap; }
    td span { display: block; font-size: 13px; color: #56676a; }
    .n { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; } table tbody tr td.tt { font-weight: 700; color: var(--ink); } table tbody tr td.z { color: #56676a; } .d { width: 124px; white-space: nowrap; }
    tfoot td { border-top: 1px solid var(--line); border-bottom: 0; background: var(--zt-tint, #e6f2f3); font-weight: 700; color: var(--ink); }
    @media (max-width: 767.98px) {
      .facts > div { flex-basis: 45%; padding: 11px 14px; } .facts > .n { flex-basis: 100%; }
      table, tbody, tfoot { display: block; } thead { display: none; } tr { display: block; padding: 12px 14px; border-bottom: 1px solid #dfe7e8; } tbody tr:last-child { border-bottom: 0; } tfoot tr { border-top: 1px solid var(--line); border-bottom: 0; background: var(--zt-tint, #e6f2f3); }
      tbody td, tfoot td { display: block; width: auto; padding: 0 0 4px; border: 0; background: none; text-align: left; } :is(tbody, tfoot) td[data-t] { display: grid; grid-template-columns: 110px minmax(0, 1fr); gap: 10px; white-space: normal; } td[data-t]::before { content: attr(data-t); font-size: 13px; font-weight: 400; color: #56676a; } tbody td.z { display: none; } tbody :is(.lv, .d) { width: auto; }
    }
  `,
})
export class UnitIncentivesView {
  readonly unit = input.required<UnitIncentives>();
  /** The details the Admin shows. */
  readonly show = input.required<string[]>();

  protected readonly rupees = rupees;
  protected readonly day = dayOf;

  protected shows(key: string): boolean {
    return this.show().includes(key);
  }
  protected nameOf(i: GivenIncentive): string {
    return incentiveName(i.name ?? i.source);
  }
  private readonly noLevel = computed(() => t('public.incentivesGiven.unit.noLevel', 'No level'));
  protected level(i: GivenIncentive): string {
    return this.unit().levels?.find((l) => l.code === i.level)?.name ?? this.noLevel();
  }

  protected readonly facts = computed(() => {
    const u = this.unit();
    return [
      { key: 'size', name: t('public.incentivesGiven.unit.size', 'Size'), value: u.size },
      { key: 'gender', name: t('public.incentivesGiven.unit.gender', 'Gender of the owner'), value: u.gender },
      { key: 'udyam', name: t('public.incentivesGiven.unit.udyam', 'Udyam number'), value: u.udyam },
      { key: 'incentives', name: t('public.incentivesGiven.unit.incentives', 'Incentives given'), value: count(u.items.length) },
      { key: 'amount', name: t('public.incentivesGiven.unit.amount', 'Total reimbursed amount'), value: this.shows('amount') ? rupees(u.amount) : null },
    ].filter((f) => f.value);
  });

  /** The levels of the table, one for the incentives of no level when there are any, and the total (code ""). */
  private cells(items: GivenIncentive[]): Cell[] {
    const u = this.unit();
    const levels = [...(u.levels ?? []), ...(u.items.some((i) => !i.level) ? [{ code: '-', name: this.noLevel() }] : [])];
    const cell = (code: string, name: string, of: GivenIncentive[]): Cell => {
      const known = of.filter((i) => i.amount !== null);
      return { code, name, none: !of.length, text: !of.length ? '-' : this.shows('amount') ? rupees(known.length ? known.reduce((a, i) => a + i.amount!, 0) : null) : count(of.length) };
    };
    return [...levels.map((l) => cell(l.code, l.name, items.filter((i) => (i.level ?? '-') === l.code))), cell('', t('public.incentivesGiven.unit.column.total', 'Total'), items)];
  }
  protected readonly total = computed(() => this.cells(this.unit().items));
  protected readonly rows = computed(() => {
    const byName = new Map<string, GivenIncentive[]>();
    // The oldest first, as the unit got them.
    for (const i of [...this.unit().items].reverse()) byName.set(this.nameOf(i), [...(byName.get(this.nameOf(i)) ?? []), i]);
    return [...byName].map(([name, items]) => ({ name, cells: this.cells(items) }));
  });

  /** The lines under an incentive's name: its service, and the numbers the Admin shows. */
  protected under(i: GivenIncentive): string[] {
    const service = !this.shows('service') ? null : i.source === 'dep' ? i.service : t('public.incentivesGiven.unit.zedScheme', 'Paid under the ZED scheme');
    return [
      service,
      i.certificate && t('public.incentivesGiven.unit.certificate', 'Certificate number: {no}', { no: i.certificate }),
      i.application && t('public.incentivesGiven.unit.application', 'Application number: {no}', { no: i.application }),
      i.approval && t('public.incentivesGiven.unit.approval', 'Approval number: {no}', { no: i.approval }),
    ].filter((x): x is string => !!x);
  }
}
