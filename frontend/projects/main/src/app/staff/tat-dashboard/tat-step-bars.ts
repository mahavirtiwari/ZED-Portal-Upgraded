import { Component, computed, input, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { TatJourneyStage, TatStepRow, tatDays, tatModuleName, tatStageId } from './tat-dashboard.api';

/** Bars on the page; every step is in "Completed steps". */
export const STEP_BARS = 8;

/** 2026-12-25 (approved design): the average days of each finished step with a line at its allowed days; a step opens its review. */
@Component({
  selector: 'zed-tat-step-bars',
  imports: [TextPipe],
  styleUrls: ['./tat-ui.scss'],
  styles: `
    :host { display: grid; } .tb { display: flex; flex-direction: column; }
    .sb { display: grid; grid-template-columns: minmax(110px, .62fr) minmax(0, 1fr) 118px; gap: 16px; align-items: center; width: 100%; padding: 7px 8px; border: 0; border-radius: 9px; background: none; color: var(--ink); text-align: left; font-size: 14px; }
    .sb:hover { background: var(--zt-pale); } .sb > span:first-child { overflow-wrap: anywhere; } .sb small { display: block; font-size: 12px; color: var(--mute); }
    .tr { position: relative; height: 14px; border-radius: 5px; background: #ebf1f1; }
    .tr span { position: absolute; inset: 0 auto 0 0; border-radius: 0 5px 5px 0; background: var(--on); } .tr span.over { background: var(--off); }
    .tr em { position: absolute; top: -5px; bottom: -5px; width: 2px; margin-left: -1px; background: var(--ink); }
    .v { text-align: right; white-space: nowrap; }
    @media (max-width: 575.98px) { .sb { grid-template-columns: minmax(0, 1fr) auto; gap: 6px 10px; } .tr { grid-column: 1 / -1; grid-row: 2; } }
  `,
  template: `
    <section class="tb" data-step-bars>
      <div class="tb-h"><div><h3>{{ heading() }}</h3><div class="sub">{{ 'Average days, with a line at the allowed days' | t: 'staff.tatDashboard.bars.sub' }}</div></div>
        <ul class="lg"><li><i></i>{{ 'Within the allowed days' | t: 'staff.tatDashboard.bars.within' }}</li><li><i class="r"></i>{{ 'Over' | t: 'staff.tatDashboard.bars.over' }}</li></ul></div>
      <div class="tb-b">
        @for (r of rows(); track r.id) {
          <button type="button" class="sb" [attr.data-step-bar]="r.id" (click)="review.emit(r.id)">
            <span>{{ r.name }}@if (many()) { <small>{{ moduleName(r.module) }}</small> }</span>
            <span class="tr"><span [class.over]="r.over" [style.width.%]="r.fill"></span>@if (r.mark !== null) { <em [style.left.%]="r.mark"></em> }</span>
            <span class="v"><b>{{ days(r.averageDays) }}</b> {{ r.tatDays === null ? ('days' | t: 'staff.tatDashboard.bars.days') : ('of {tat} days' | t: 'staff.tatDashboard.bars.of' : { tat: days(r.tatDays) }) }}</span>
          </button>
        } @empty { <p class="empty">{{ 'No finished steps yet' | t: 'staff.tatDashboard.stage.noFinished' }}</p> }
      </div>
      @if (all().length > rows().length) {
        <div class="tb-f"><button type="button" class="link" (click)="more.emit()">{{ 'See all {count} steps' | t: 'staff.tatDashboard.bars.all' : { count: all().length } }}</button></div>
      }
    </section>
  `,
})
export class TatStepBars {
  readonly heading = input.required<string>();
  readonly steps = input.required<TatStepRow[]>();
  readonly journey = input<TatJourneyStage[]>([]);
  readonly review = output<string>();
  readonly more = output<void>();

  protected readonly days = tatDays;
  protected readonly moduleName = tatModuleName;

  /** The statuses' steps (the unit's own time and the end-to-end times are in "Completed steps"). */
  protected readonly all = computed(() => {
    const unit = new Set(this.journey().filter((s) => s.unitHeld && !s.part).map((s) => `${s.module}|${s.status}`));
    return this.steps().filter((s) => s.kind === 'status' && s.steps > 0 && !unit.has(`${s.module}|${s.key}`));
  });
  protected readonly many = computed(() => new Set(this.all().map((s) => s.module)).size > 1);
  /** More steps than fit: the ones furthest past their allowed days, in working order. */
  protected readonly rows = computed(() => {
    const all = this.all();
    const ratio = (s: TatStepRow) => (s.tatDays ? s.averageDays / s.tatDays : 0);
    const kept = all.length <= STEP_BARS ? all : (() => { const top = new Set([...all].sort((a, b) => ratio(b) - ratio(a)).slice(0, STEP_BARS)); return all.filter((s) => top.has(s)); })();
    const max = Math.max(1, ...kept.map((s) => Math.max(s.averageDays, s.tatDays ?? 0))) * 1.04;
    return kept.map((s) => ({ ...s, id: tatStageId(s), over: s.tatDays !== null && s.averageDays > s.tatDays, fill: (100 * s.averageDays) / max, mark: s.tatDays === null ? null : (100 * s.tatDays) / max }));
  });
}
