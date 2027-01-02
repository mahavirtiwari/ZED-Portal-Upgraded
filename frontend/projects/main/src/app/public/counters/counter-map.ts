import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { MAP_BOX, STATE_SHAPES, StateShape } from './india-map';
import { CounterView, MapScale, StateRow, shareOf, shown } from './counters.model';

interface Shape { s: StateShape; row: StateRow }

/** The map of India of the chosen counter: a state's shade is its number, a click opens it in the box beside the map. */
@Component({
  selector: 'zed-counter-map',
  imports: [TextPipe],
  template: `
    @let v = view();
    <h2>{{ v.name }}</h2>
    <p class="tot"><b>{{ text(v.total) }}</b> {{ 'in all of India' | t: 'public.counters.map.allIndia' }}</p>
    <div class="mw">
      <svg [attr.viewBox]="box" role="img" (mousemove)="hover($event)" (mouseleave)="tip.set(null)" (click)="click($event)"
           [attr.aria-label]="'Map of India. {counter}, state by state. The same numbers are in the table below.' | t: 'public.counters.map.aria' : { counter: v.name }">
        @for (x of shapes(); track x.s.code) {
          <path [attr.d]="x.s.d" [attr.fill]="scale().colour(x.row.total)" [attr.data-st]="x.s.code" [class.on]="x.s.code === state()" [class.h]="tip()?.row?.code === x.s.code" />
        }
        @for (x of dots; track x.code) {
          <circle [attr.cx]="x.dot![0]" [attr.cy]="x.dot![1]" r="5" [attr.fill]="scale().colour(rowOf(x.code).total)" [attr.data-st]="x.code" [class.on]="x.code === state()" [class.h]="tip()?.row?.code === x.code" />
          <circle [attr.cx]="x.dot![0]" [attr.cy]="x.dot![1]" r="10" class="hit" [attr.data-st]="x.code" />
        }
        @for (x of labelled; track x.code) {
          @for (line of x.label!; track line; let i = $index) {
            <text [attr.x]="x.at![0]" [attr.y]="x.at![1] + (i - (x.label!.length - 1) / 2) * 13" [attr.fill]="scale().ink(rowOf(x.code).total)">{{ line }}</text>
          }
        }
      </svg>
    </div>
    <div class="key">
      @for (k of scale().key(); track k.text) { <span><i [style.background]="k.colour"></i>{{ k.text }}</span> }
    </div>
    <div class="inf" aria-live="polite">
      @if (one(); as r) {
        <b class="t">{{ r.name }}</b><span class="n">{{ text(r.total) }}</span>
        <dl>
          @if (v.manufacturing !== null) {
            <dt>{{ 'Manufacturing' | t: 'public.counters.manufacturing' }}</dt><dd>{{ text(r.manufacturing) }}</dd>
            <dt>{{ 'Services' | t: 'public.counters.services' }}</dt><dd>{{ text(r.services) }}</dd>
          }
          <dt>{{ 'Share of India' | t: 'public.counters.map.share' }}</dt><dd>{{ share(r.total) }}</dd>
          <dt>{{ 'Position' | t: 'public.counters.map.position' }}</dt>
          <dd>{{ r.total ? ('{n} of {all}' | t: 'public.counters.map.positionValue' : { n: r.rank, all: v.rows.length }) : ('None yet' | t: 'public.counters.map.keyNone') }}</dd>
        </dl>
      } @else {
        <b class="t top">{{ 'Highest states' | t: 'public.counters.map.highest' }}</b>
        <dl>
          @for (r of highest(); track r.code) { <dt>{{ r.name }}</dt><dd>{{ text(r.total) }}</dd> }
          @empty { <dt>{{ 'None yet' | t: 'public.counters.map.keyNone' }}</dt> }
        </dl>
      }
    </div>
    @if (tip(); as x) { <div class="tip" aria-hidden="true" [style.left.px]="x.left" [style.top.px]="x.top"><b>{{ x.row.name }}</b>{{ text(x.row.total) }}</div> }
  `,
  styles: `
    :host { position: relative; display: flex; flex-direction: column; min-width: 0; padding: 20px 22px 16px; background: #fff; border: 1px solid #d5e0e1; border-radius: 16px; scroll-margin-top: 60px; }
    h2 { margin: 0; font-size: 20px; line-height: 1.3; font-weight: 700; color: var(--zt-ink, #174a4e); }
    h2, .tot { padding-right: 250px; }
    .tot { margin: 2px 0 0; font-size: 15px; color: #56676a; } .tot b { color: var(--zt-ink, #174a4e); font-variant-numeric: tabular-nums; }
    .mw { position: relative; flex: 1; display: flex; align-items: center; margin-top: -6px; }
    svg { display: block; width: 100%; height: auto; overflow: visible; }
    path { stroke: #fff; stroke-width: 1; stroke-linejoin: round; cursor: pointer; transition: fill .35s; }
    circle { stroke: #fff; stroke-width: 1.2; cursor: pointer; transition: fill .35s; }
    .hit { fill: transparent; stroke: none; }
    .h { stroke: #174a4e; stroke-width: 1.6; } .on { stroke: #101f21; stroke-width: 2.6; }
    text { font-size: 11.5px; font-weight: 600; text-anchor: middle; pointer-events: none; transition: fill .35s; }
    .inf { position: absolute; top: 20px; right: 22px; width: 236px; padding: 14px 16px; border: 1px solid #d5e0e1; border-radius: 12px; background: #fff; font-size: 13.5px; }
    .inf .t { display: block; font-size: 15px; color: var(--zt-ink, #174a4e); } .inf .top { margin-bottom: 6px; }
    .inf .n { display: block; margin-bottom: 6px; font-size: 24px; font-weight: 700; color: var(--zt-dark, #24666b); font-variant-numeric: tabular-nums; }
    dl { display: grid; grid-template-columns: 1fr auto; gap: 3px 12px; margin: 0; }
    dt { font-weight: 400; color: #56676a; } dd { margin: 0; font-weight: 600; text-align: right; font-variant-numeric: tabular-nums; }
    .key { position: absolute; left: 55%; bottom: 4%; display: grid; gap: 5px; font-size: 12.5px; color: #2b3a3c; }
    .key span { display: flex; align-items: center; gap: 8px; white-space: nowrap; } .key i { flex: none; width: 22px; height: 14px; border-radius: 3px; }
    .tip { position: fixed; z-index: 120; pointer-events: none; max-width: 220px; padding: 7px 11px; border-radius: 8px; background: #174a4e; color: #fff; font-size: 13px; line-height: 1.35; } .tip b { display: block; }
    @media (hover: none) { .tip { display: none; } }
    @media (max-width: 767.98px) {
      :host { padding: 16px 14px; } h2, .tot { padding-right: 0; } .mw { margin-top: 8px; } text { display: none; }
      .inf { position: static; width: auto; margin-top: 12px; }
      .key { position: static; grid-template-columns: 1fr 1fr; gap: 6px 12px; margin-top: 14px; }
    }
    @media (prefers-reduced-motion: reduce) { path, circle, text { transition: none; } }
  `,
})
export class CounterMap {
  readonly view = input.required<CounterView>();
  /** The chosen state's code, or ''. */
  readonly state = input('');
  readonly picked = output<string>();

  protected readonly box = MAP_BOX;
  protected readonly dots = STATE_SHAPES.filter((s) => s.dot);
  protected readonly labelled = STATE_SHAPES.filter((s) => s.label);
  protected readonly tip = signal<{ row: StateRow; left: number; top: number } | null>(null);
  protected readonly scale = computed(() => new MapScale(this.view()));
  private readonly byCode = computed(() => new Map(this.view().rows.map((r) => [r.code, r])));
  /** The chosen state last, so that its outline is on top of its neighbours'. */
  protected readonly shapes = computed<Shape[]>(() =>
    STATE_SHAPES.map((s) => ({ s, row: this.rowOf(s.code) })).sort((a, b) => +(a.s.code === this.state()) - +(b.s.code === this.state())));
  protected readonly one = computed(() => (this.state() ? this.byCode().get(this.state()) : undefined));
  protected readonly highest = computed(() => this.view().rows.filter((r) => r.total > 0).slice(0, 5));

  protected rowOf(code: string): StateRow {
    return this.byCode().get(code)!;
  }
  protected text(n: number): string {
    return shown(this.view(), n);
  }
  protected share(n: number): string {
    return shareOf(this.view(), n);
  }

  private stateAt(e: Event): string | undefined {
    return (e.target as Element).closest<SVGElement>('[data-st]')?.dataset['st'];
  }
  protected click(e: Event): void {
    const code = this.stateAt(e);
    if (code) this.picked.emit(code);
  }
  protected hover(e: MouseEvent): void {
    const code = this.stateAt(e);
    this.tip.set(code ? { row: this.rowOf(code), left: Math.max(8, Math.min(e.clientX + 14, window.innerWidth - 234)), top: Math.max(8, e.clientY - 66) } : null);
  }
}
