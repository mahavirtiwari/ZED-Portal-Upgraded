import { Component, ElementRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe } from '../../content/page-text';
import { CounterView, StateRow, shareOf, shown } from './counters.model';

/** The chosen counter state by state; on a phone the first eight, the rest on "Show all states". */
@Component({
  selector: 'zed-counter-states',
  imports: [FormsModule, TextPipe],
  template: `
    @let v = view();
    <div class="sh">
      <h2>{{ '{counter}, state by state' | t: 'public.counters.states.title' : { counter: v.name } }}</h2>
      <label>{{ 'Sort by' | t: 'public.counters.states.sort' }}
        <select [ngModel]="sort()" (ngModelChange)="sort.set($event)">
          <option value="n">{{ 'Highest first' | t: 'public.counters.states.sortHighest' }}</option>
          <option value="a">{{ 'State, A to Z' | t: 'public.counters.states.sortName' }}</option>
        </select>
      </label>
    </div>
    <div class="lw"><div class="ls" [class.full]="full()" tabindex="0" role="region" [attr.aria-label]="'State-wise table' | t: 'public.counters.states.aria'">
      <table>
        <thead><tr>
          <th>{{ 'State or union territory' | t: 'public.counters.states.state' }}</th>
          @if (split()) { <th class="n mv">{{ 'Manufacturing' | t: 'public.counters.manufacturing' }}</th><th class="n mv">{{ 'Services' | t: 'public.counters.services' }}</th> }
          <th class="n">{{ 'Total' | t: 'public.counters.states.total' }}</th><th class="n">{{ 'Share' | t: 'public.counters.states.share' }}</th>
        </tr></thead>
        <tbody>
          @for (r of rows(); track r.code) {
            <tr [class.on]="r.code && r.code === state()" [class.un]="!r.code" [attr.data-row]="r.code">
              <td class="s">
                @if (r.code) { <button type="button" [attr.aria-pressed]="r.code === state()" (click)="picked.emit(r.code)">{{ r.name }}</button> } @else { {{ r.name }} }
                @if (split()) { <small><span>{{ 'Manufacturing {n}' | t: 'public.counters.states.manufacturingLine' : { n: text(r.manufacturing) } }}</span> <span>{{ 'Services {n}' | t: 'public.counters.states.servicesLine' : { n: text(r.services) } }}</span></small> }
              </td>
              @if (split()) { <td class="n mv">{{ text(r.manufacturing) }}</td><td class="n mv">{{ text(r.services) }}</td> }
              <td class="n t">{{ text(r.total) }}</td><td class="n">{{ share(r.total) }}</td>
            </tr>
          }
        </tbody>
        <tfoot><tr>
          <td class="s">{{ 'All of India' | t: 'public.counters.states.allIndia' }}
            @if (split()) { <small><span>{{ 'Manufacturing {n}' | t: 'public.counters.states.manufacturingLine' : { n: text(v.manufacturing!) } }}</span> <span>{{ 'Services {n}' | t: 'public.counters.states.servicesLine' : { n: text(v.services!) } }}</span></small> }
          </td>
          @if (split()) { <td class="n mv">{{ text(v.manufacturing!) }}</td><td class="n mv">{{ text(v.services!) }}</td> }
          <td class="n t">{{ text(v.total) }}</td><td class="n">{{ v.total ? '100%' : '0%' }}</td>
        </tr></tfoot>
      </table>
    </div></div>
    <button type="button" class="btn btn-primary allb" (click)="full.set(!full())">{{ full() ? ('Show fewer states' | t: 'public.counters.states.fewerButton') : ('Show all states' | t: 'public.counters.states.allButton') }}</button>
  `,
  styles: `
    :host { display: flex; flex-direction: column; min-width: 0; overflow: hidden; background: #fff; border: 1px solid #d5e0e1; border-radius: 16px; }
    .sh { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px 20px; padding: 18px 22px 16px; }
    h2 { margin: 0; font-size: 20px; line-height: 1.3; font-weight: 700; color: var(--zt-ink, #174a4e); }
    label { display: flex; align-items: center; gap: 8px; margin: 0; font-size: 13px; font-weight: 600; color: var(--zt-ink, #174a4e); white-space: nowrap; }
    select { height: 38px; padding: 0 10px; border: 1px solid #a9bfc1; border-radius: 8px; background: #fff; font-weight: 400; color: #2b3a3c; }
    .lw { position: relative; flex: 1; min-height: 520px; } .ls { position: absolute; inset: 0; overflow: auto; }
    .ls:focus-visible { outline: 3px solid #f0a92e; outline-offset: -3px; }
    table { width: 100%; border-collapse: separate; border-spacing: 0; font-size: 14px; }
    th { position: sticky; top: 0; z-index: 1; padding: 11px 14px; background: var(--zt-mid2, #2f7c83); color: #fff; font-size: 13px; font-weight: 700; text-align: left; vertical-align: bottom; }
    td { padding: 8px 14px; border-bottom: 1px solid #e3eaeb; background: #fff; color: #2b3a3c; }
    th:first-child, td:first-child { padding-left: 22px; } th:last-child, td:last-child { padding-right: 22px; }
    .n { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; } td.t { font-weight: 700; color: var(--zt-ink, #174a4e); } .s { font-weight: 600; }
    .s button { padding: 0; border: 0; background: none; text-align: left; font-weight: 600; color: #2b3a3c; } .s button:hover { text-decoration: underline; }
    tr.on td { background: #d9eef0; } .un td { background: #f7fbfb; color: #56676a; }
    tfoot td { position: sticky; bottom: 0; border: 0; box-shadow: 0 2px #d9eef0; background: #d9eef0; color: var(--zt-ink, #174a4e); font-weight: 700; }
    small { display: none; } small span { display: inline-block; margin-right: 8px; }
    .allb { display: none; }
    @media (max-width: 1199.98px) { .lw { min-height: 0; } .ls { position: static; max-height: 520px; } }
    @media (max-width: 767.98px) {
      .sh { padding: 16px; } label { width: 100%; justify-content: space-between; } select { flex: 1; }
      .ls { max-height: none; overflow: visible; } .mv { display: none; } small { display: block; font-size: 12.5px; font-weight: 400; color: #56676a; }
      th, tfoot td { position: static; } tfoot small { color: inherit; } td { padding-right: 0; } th:first-child, td:first-child { padding-left: 16px; } th:last-child, td:last-child { padding-right: 16px; }
      .ls:not(.full) tbody tr:nth-child(n + 9) { display: none; } .allb { display: block; margin: 14px 16px; }
    }
  `,
})
export class CounterStates {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly view = input.required<CounterView>();
  readonly state = input('');
  readonly picked = output<string>();

  protected readonly sort = signal<'n' | 'a'>('n');
  protected readonly full = signal(false);
  protected readonly split = computed(() => this.view().manufacturing !== null);
  protected readonly rows = computed<StateRow[]>(() => {
    const v = this.view();
    const rows = this.sort() === 'a' ? [...v.rows].sort((a, b) => a.name.localeCompare(b.name)) : v.rows;
    return v.missing ? [...rows, v.missing] : rows;
  });

  constructor() {
    // Another counter: the short list again. A state chosen on the map: its row comes into view inside the list.
    effect(() => { this.view().key; untracked(() => this.full.set(false)); });
    effect(() => {
      const code = this.state();
      if (!code) return;
      const box = this.host.nativeElement.querySelector<HTMLElement>('.ls');
      const row = box?.querySelector<HTMLElement>(`[data-row="${code}"]`);
      if (!box || !row || box.scrollHeight <= box.clientHeight) return;
      if (row.offsetTop < box.scrollTop + 40 || row.offsetTop > box.scrollTop + box.clientHeight - 90) box.scrollTop = row.offsetTop - box.clientHeight / 2;
    });
  }

  protected text(n: number): string {
    return shown(this.view(), n);
  }
  protected share(n: number): string {
    return shareOf(this.view(), n);
  }
}
