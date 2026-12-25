import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';

export interface TatColumn { key: string; label: string; within: number; late: number; aria: string }

/** 2026-12-25 (approved design): a column per month, on time below and late on top, the total above it. */
@Component({
  selector: 'zed-tat-columns',
  imports: [TextPipe],
  styleUrls: ['./tat-ui.scss'],
  styles: `
    :host { display: grid; } .tb { display: flex; flex-direction: column; } .tb-b { flex: 1; display: flex; flex-direction: column; justify-content: flex-end; }
    .cols { position: relative; display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); min-height: 170px; }
    .col { display: flex; flex-direction: column; align-items: center; justify-content: flex-end; padding: 0; border: 0; background: none; color: var(--ink); }
    .col b { margin-bottom: 4px; font-size: 13px; }
    .area { display: flex; align-items: flex-end; justify-content: center; width: 100%; height: 124px; border-bottom: 1px solid #cddada; }
    .stk { display: flex; flex-direction: column; gap: 2px; width: min(26px, 62%); }
    .stk i { display: block; min-height: 3px; background: var(--on); } .stk i.r { background: var(--off); } .stk i:first-child { border-radius: 5px 5px 0 0; }
    .col > span:last-child { margin-top: 7px; font-size: 12.5px; color: var(--mute); }
    .col:not(:disabled):hover .stk { filter: brightness(.92); }
    .none { position: absolute; left: 12%; right: 12%; top: 44px; }
  `,
  template: `
    <section class="tb">
      <div class="tb-h"><div><h3>{{ heading() }}</h3><div class="sub">{{ sub() }}</div></div>
        <ul class="lg"><li><i></i>{{ 'On time' | t: 'staff.tatDashboard.kpi.onTime' }}</li><li><i class="r"></i>{{ 'Late' | t: 'staff.tatDashboard.fig.late' }}</li></ul></div>
      <div class="tb-b"><div class="cols">
        @for (c of cols(); track c.key) {
          <button type="button" class="col" [attr.data-month]="c.key" [disabled]="!opens() || !c.total" [title]="c.aria" [attr.aria-label]="c.aria" (click)="pick.emit(c.key)">
            <span class="area"><span><b>{{ c.total || '' }}</b><span class="stk" [style.margin]="'0 auto'">@if (c.late) { <i class="r" [style.height.px]="c.lateH"></i> }@if (c.within) { <i [style.height.px]="c.withinH"></i> }</span></span></span>
            <span>{{ c.label }}</span>
          </button>
        }
        @if (!sum()) { <p class="empty none" data-columns-empty>{{ empty() }}</p> }
      </div></div>
    </section>
  `,
})
export class TatColumns {
  readonly heading = input.required<string>();
  readonly sub = input('');
  readonly empty = input(t('staff.tatDashboard.months.none', 'No steps finished in these months'));
  readonly data = input.required<TatColumn[]>();
  /** A column opens its cases. */
  readonly opens = input(false);
  readonly pick = output<string>();

  protected readonly sum = computed(() => this.data().reduce((n, c) => n + c.within + c.late, 0));
  protected readonly cols = computed(() => {
    const max = Math.max(1, ...this.data().map((c) => c.within + c.late));
    return this.data().map((c) => ({ ...c, total: c.within + c.late, lateH: (96 * c.late) / max, withinH: (96 * c.within) / max }));
  });
}
