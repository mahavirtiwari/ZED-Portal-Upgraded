import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatDrill } from './tat-open';
import { TatOpenCase, tatDaysLeft } from './tat-dashboard.api';

/** Cases listed on the page; the rest open in the side panel. */
export const MY_CASES = 10;
/** A TAT up to this many days is drawn day by day, a longer one as one bar. */
const BOXES = 14;

/** 2026-12-25 (approved design, "My cases, most urgent first"): a person's open cases with one box per day of the TAT. */
@Component({
  selector: 'zed-tat-my-cases',
  imports: [TextPipe],
  styleUrls: ['./tat-ui.scss'],
  styles: `
    .mrow { display: grid; grid-template-columns: minmax(170px, 1.1fr) minmax(150px, .95fr) minmax(0, 2.6fr) 110px; gap: 16px; align-items: center; margin: 0 24px; padding: 12px 0; border-top: 1px solid var(--line); }
    .mrow:first-of-type { border-top: 0; }
    .u { min-width: 0; font-size: 14px; font-weight: 700; overflow-wrap: anywhere; } .u small { display: block; margin-top: 3px; font-size: 12.5px; font-weight: 500; color: var(--mute); }
    .lv { display: inline-block; margin-left: 4px; padding: 2px 9px; border-radius: 7px; background: #e6eaed; color: #3f5054; font-size: 12px; font-weight: 700; }
    .lv[data-lv="Bronze"] { background: #f8e0d5; color: #7c3d1c; } .lv[data-lv="Gold"] { background: #fbeac0; color: #6b4e00; }
    .st { font-size: 14px; overflow-wrap: anywhere; }
    .days { display: flex; gap: 4px; align-items: center; min-width: 0; }
    .days i { flex: 0 1 44px; height: 24px; border-radius: 5px; background: #e6eeed; }
    .days i.use { background: var(--on); } .days i.over { background: var(--off); }
    .days i.last { position: relative; } .days i.last::after { content: ''; position: absolute; top: -4px; bottom: -4px; right: -4px; width: 3px; border-radius: 2px; background: var(--ink); }
    .run { position: relative; height: 24px; border-radius: 5px; background: #e6eeed; } .run span { position: absolute; inset: 0 auto 0 0; border-radius: 5px; background: var(--on); }
    .run .over { background: var(--off); } .run em { position: absolute; top: -3px; bottom: -3px; width: 3px; border-radius: 2px; background: var(--ink); }
    .left { font-size: 14px; font-weight: 700; text-align: right; color: #1b6b58; } .left[data-tone="late"] { color: var(--bad); } .left[data-tone="soon"] { color: #855800; } .left[data-tone="none"] { color: var(--mute); }
    @media (max-width: 991.98px) { .mrow { grid-template-columns: minmax(0, 1fr) auto; gap: 8px 14px; margin: 0 16px; } .st { grid-row: 2; grid-column: 1 / -1; } .left { grid-row: 1; grid-column: 2; } .days, .run { grid-column: 1 / -1; } }
  `,
  template: `
    <section class="tb" data-my-cases>
      <div class="tb-h">
        <div><h3>{{ heading() || ('My cases, most urgent first' | t: 'staff.tatDashboard.mine.heading') }}</h3>
          @if (timed()) { <div class="sub">{{ 'One box is one day. The dark line is the last allowed day.' | t: 'staff.tatDashboard.mine.sub' }}</div> }</div>
        @if (timed()) { <ul class="lg"><li><i></i>{{ 'Days used' | t: 'staff.tatDashboard.mine.used' }}</li><li><i class="r"></i>{{ 'Days over' | t: 'staff.tatDashboard.mine.over' }}</li><li><i class="e"></i>{{ 'Days left' | t: 'staff.tatDashboard.mine.leftLegend' }}</li></ul> }
      </div>
      @for (c of rows(); track c.zedId + c.status) {
        <div class="mrow" [attr.data-case]="c.zedId">
          <div class="u">{{ c.unit ?? c.zedId }}<small>{{ c.zedId }} <span class="lv" [attr.data-lv]="c.levelName">{{ c.levelName }}</span></small></div>
          <div class="st">{{ c.statusName }}</div>
          @if (c.boxes) {
            <div class="days" role="img" [attr.aria-label]="c.aria">@for (b of c.boxes; track $index) { <i [class.use]="b === 'use'" [class.over]="b === 'over'" [class.last]="$index === c.tatDays! - 1"></i> }</div>
          } @else if (c.tatDays) {
            <div class="run" role="img" [attr.aria-label]="c.aria"><span class="over" [style.width.%]="c.overAt"></span><span [style.width.%]="c.useAt"></span><em [style.left]="'calc(' + c.tatAt + '% - 3px)'"></em></div>
          } @else { <div class="st">{{ c.aria }}</div> }
          <div class="left" [attr.data-tone]="c.d.tone">{{ c.d.text }}</div>
        </div>
      } @empty { <div class="tb-b"><p class="empty">{{ 'No case is waiting for you' | t: 'staff.tatDashboard.hero.nothing' }}</p></div> }
      @if (total() > rows().length) {
        <div class="tb-f"><button type="button" class="link" data-all-cases (click)="all()">{{ 'See all {count} cases' | t: 'staff.tatDashboard.mine.all' : { count: total() } }}</button></div>
      }
    </section>
  `,
})
export class TatMyCases {
  readonly cases = input.required<TatOpenCase[]>();
  /** Another heading (the home dashboard of an agency). */
  readonly heading = input('');
  /** All open cases (the list holds the most urgent). */
  readonly total = input(0);
  readonly drill = output<TatDrill>();

  protected readonly rows = computed(() => this.cases().slice(0, MY_CASES).map((c) => {
    const d = tatDaysLeft(c);
    const tat = c.tatDays ?? 0;
    const all = Math.max(tat, d.used + d.over);
    const boxes = tat && tat <= BOXES && all <= BOXES * 2 - 8
      ? Array.from({ length: all }, (_, i) => (i < Math.min(d.used, tat) ? 'use' : i >= tat ? 'over' : 'left')) : null;
    const at = (n: number) => (all ? (100 * n) / all : 0);
    const aria = tat ? t('staff.tatDashboard.mine.aria', '{days} of {tat} days used', { days: d.used + d.over, tat }) : t('staff.tatDashboard.mine.ariaNoTat', '{days} days so far', { days: d.used });
    return { ...c, d, boxes, aria, useAt: at(Math.min(d.used, tat)), overAt: at(d.used + d.over), tatAt: at(tat) };
  }));

  protected readonly timed = computed(() => this.cases().some((c) => c.tatDays !== null));

  protected all(): void {
    this.drill.emit({ title: t('staff.tatDashboard.mine.drill', 'My cases'), pick: { kind: 'open' }, count: this.total() });
  }
}
