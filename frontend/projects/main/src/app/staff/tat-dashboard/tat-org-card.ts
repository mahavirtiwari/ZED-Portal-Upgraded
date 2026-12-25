import { Component, computed, input, output } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { TAT_HOLDER_COLOURS, TatOrgCard, tatBandName, tatBandTone, tatDays, tatHolderName, tatMeter } from './tat-dashboard.api';

/** 2026-12-15 (approved v3), 2026-12-25 restyled: one organisation's scorecard: its figures, who has its cases, its stages against the TAT and its people. */
@Component({
  selector: 'zed-tat-org-card',
  imports: [TextPipe],
  styleUrls: ['./tat-ui.scss'],
  styles: `
    .oc { display: grid; gap: 20px; }
    .figs { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
    .figs div { padding: 12px 14px; border-radius: 12px; background: #eef5f5; } .figs b { display: block; font-size: 23px; line-height: 28px; } .figs .bad { background: #fde3de; } .figs .bad b { color: var(--bad); }
    .figs span { font-size: 12.5px; color: var(--mute); }
    h4 { margin: 0 0 8px; font-size: 14px; font-weight: 700; }
    .sr { display: grid; grid-template-columns: minmax(120px, 1fr) minmax(70px, 1.1fr) 108px; gap: 12px; align-items: center; margin-top: 8px; font-size: 13px; } .sr > span:first-child { overflow-wrap: anywhere; }
    .sr .v { text-align: right; } .sr .v.over { color: var(--bad); }
    .ft { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 10px; padding-top: 14px; border-top: 1px solid var(--line); font-size: 13px; color: var(--mute); }
    .who { margin-top: 10px; }
    @media (max-width: 767.98px) { .figs { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  `,
  template: `
    @let o = org();
    <div class="oc" [attr.data-org]="o.id">
      <div class="figs">
        <div><b>{{ o.open }}</b><span>{{ 'open' | t: 'staff.tatDashboard.tile.openWord' }}</span></div>
        <div [class.bad]="o.lateNow > 0"><b>{{ o.lateNow }}</b><span>{{ 'late now' | t: 'staff.tatDashboard.people.lateNow' }}</span></div>
        <div><b>{{ o.onTimePercent === null ? '–' : days(o.onTimePercent) + '%' }}</b><span>{{ 'on time' | t: 'staff.tatDashboard.tile.onTime' }}</span></div>
        <div><b>{{ days(o.averageDays) }}</b><span>{{ 'average days per stage' | t: 'staff.tatDashboard.people.avgStageLong' }}</span></div>
      </div>
      <div><span class="pill" [class]="'pill p-' + bandTone(o.band)">{{ '{band} · {count} checks' | t: 'staff.tatDashboard.people.bandChecks' : { band: bandName(o.band), count: o.checks } }}</span></div>
      @if (holders().length) {
        <div>
          <h4>{{ 'Who has them' | t: 'staff.tatDashboard.orgs.column.who' }}</h4>
          <span class="hold">@for (h of holders(); track h.holder) { <i [style.flex-grow]="h.cases" [style.background]="h.colour"></i> }</span>
          <ul class="lg who">@for (h of holders(); track h.holder) { <li><i [style.background]="h.colour"></i>{{ h.name }} {{ h.cases }}</li> }</ul>
        </div>
      }
      @if (o.stages.length) {
        <div>
          <h4>{{ 'By stage (average days against the TAT)' | t: 'staff.tatDashboard.people.byStage' }}</h4>
          @for (s of o.stages; track s.key) {
            @let m = meter(s.averageDays, s.tatDays);
            <div class="sr" [attr.data-org-stage]="s.key"><span>{{ s.name }}</span>
              <span class="mbar"><span [class.over]="m.over" [style.width.%]="m.fill"></span>@if (m.mark !== null) { <em [style.left.%]="m.mark"></em> }</span>
              <span class="v" [class.over]="m.over"><b>{{ days(s.averageDays) }}</b> {{ s.tatDays === null ? ('days' | t: 'staff.tatDashboard.bars.days') : ('of {tat} days' | t: 'staff.tatDashboard.bars.of' : { tat: days(s.tatDays) }) }}</span></div>
          }
        </div>
      }
      <div class="ft">
        <span>{{ hideNames() ? ('Names are hidden for your login' | t: 'staff.tatDashboard.people.hidden')
          : o.peopleCount === 1 ? ('1 person: {names}' | t: 'staff.tatDashboard.people.personOne' : { names: names() })
          : o.peopleCount ? ('{count} people: {names}' | t: 'staff.tatDashboard.people.peopleList' : { count: o.peopleCount, names: names() }) : ('Nobody named yet' | t: 'staff.tatDashboard.people.nobody') }}</span>
        @if (o.id && o.open) { <button type="button" class="link" data-org-cases (click)="cases.emit(o)">{{ 'Open its cases' | t: 'staff.tatDashboard.people.openCasesLink' }}</button> }
      </div>
    </div>
  `,
})
export class TatOrgScore {
  readonly org = input.required<TatOrgCard>();
  readonly hideNames = input(false);
  readonly own = input(false);
  readonly cases = output<TatOrgCard>();
  protected readonly days = tatDays;
  protected readonly meter = tatMeter;
  protected readonly bandName = tatBandName;
  protected readonly bandTone = tatBandTone;
  protected readonly names = computed(() => { const o = this.org(); return o.people.join(', ') + (o.peopleCount > o.people.length ? ', …' : ''); });
  protected readonly holders = computed(() => (this.org().holders ?? []).map((h) => ({ ...h, colour: TAT_HOLDER_COLOURS[h.holder], name: tatHolderName(h.holder, this.org().module, this.own()) })));
}
