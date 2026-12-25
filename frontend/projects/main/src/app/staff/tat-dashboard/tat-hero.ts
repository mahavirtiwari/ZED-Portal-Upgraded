import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatDrill } from './tat-open';
import { TAT_HOLDER_COLOURS, TatDashboardResponse, TatHolderBar, tatDays, tatHolderName, tatMonth } from './tat-dashboard.api';

/**
 * 2026-12-25 (approved role dashboards, dashboards-design2): the band on top of every view of the TAT dashboard: the share of steps
 * finished in time this month against last month; for a person its cases now, due by tomorrow and late; for an agency or an admin login
 * who has the open cases and how many are late. Every number opens its cases.
 */
@Component({
  selector: 'zed-tat-hero',
  imports: [TextPipe],
  template: `
    @let d = done();
    <section class="hero" [class.person]="person()" [attr.aria-label]="'This month' | t: 'staff.tatDashboard.hero.aria'" data-hero>
      <div class="share">
        <span class="gauge" role="img" [attr.aria-label]="d.sentence">
          <svg viewBox="0 0 132 132" aria-hidden="true"><circle cx="66" cy="66" r="58" class="gt" /><circle cx="66" cy="66" r="58" class="go" pathLength="100" [attr.stroke-dasharray]="(d.percent ?? 0) + ' 100'" [class.zero]="!d.percent" /></svg>
          <b>{{ d.percent === null ? '–' : d.percent + '%' }}</b>
        </span>
        <div class="say"><h2 data-hero-sentence>{{ d.sentence }}</h2>@if (d.chip) { <span class="chip" data-hero-chip>{{ d.chip }}</span> }</div>
      </div>
      @if (person()) {
        <button type="button" class="tile now" data-fig="open" [disabled]="!open()" (click)="pick('open')">
          <b>{{ open() }}</b><span>{{ 'With me now' | t: 'staff.tatDashboard.hero.withMe' }}</span><small>{{ nowNote() }}</small>
        </button>
        <button type="button" class="tile soon" data-fig="due" [disabled]="!due()" (click)="pick('due')">
          <b>{{ due() }}</b><span>{{ 'Due by tomorrow' | t: 'staff.tatDashboard.hero.due' }}</span>
          <small>{{ due() ? ('Finish these first' | t: 'staff.tatDashboard.hero.dueNote') : ('Nothing due by tomorrow' | t: 'staff.tatDashboard.hero.noDue') }}</small>
        </button>
      } @else {
        <div class="who">
          <h3>{{ 'Who has the {count} open cases' | t: 'staff.tatDashboard.hero.who' : { count: open() } }}</h3>
          @if (open()) {
            <div class="bar">
              @for (h of holders(); track h.holder) {
                <button type="button" [style.flex-grow]="h.cases" [style.background]="h.colour" [title]="h.name + ': ' + h.cases" [attr.aria-label]="h.name + ': ' + h.cases" [attr.data-holder]="h.holder" (click)="pickHolder(h)">{{ h.cases }}</button>
              }
            </div>
            <ul>@for (h of holders(); track h.holder) { <li><i [style.background]="h.colour"></i>{{ h.name }} <b>{{ h.cases }}</b></li> }</ul>
          } @else { <p>{{ 'No open cases under these filters' | t: 'staff.tatDashboard.hero.noOpen' }}</p> }
        </div>
      }
      <button type="button" class="tile late" [class.none]="!late()" data-fig="late" [disabled]="!late()" (click)="pick('delayed')">
        <b>{{ late() }}</b><span>{{ 'Late' | t: 'staff.tatDashboard.fig.late' }}</span><small>{{ lateNote() }}</small>
      </button>
    </section>
  `,
  styles: `
    :host { display: block; }
    .hero { display: grid; grid-template-columns: minmax(330px, 1.15fr) minmax(0, 1.75fr) minmax(150px, .45fr); gap: 34px; align-items: center; margin-bottom: 18px; padding: 26px 30px;
      border-radius: 20px; background: color-mix(in srgb, var(--zt-dark) 68%, #000814); color: #fff; }
    .hero.person { grid-template-columns: minmax(330px, 1.8fr) repeat(3, minmax(150px, 1fr)); gap: 12px; }
    button { font: inherit; border: 0; } button:disabled { cursor: default; }
    .share { display: flex; align-items: center; gap: 22px; min-width: 0; }
    .gauge { position: relative; flex: none; display: grid; place-items: center; width: 132px; height: 132px; }
    .gauge svg { position: absolute; inset: 0; transform: rotate(-90deg); }
    .gauge circle { fill: none; stroke-width: 12; stroke: rgba(255, 255, 255, .14); }
    .gauge .go { stroke: #5fd3b4; stroke-linecap: round; } .gauge .zero { stroke: none; }
    .gauge b { font-size: 31px; font-weight: 800; }
    .say { min-width: 0; } h2 { margin: 0; font-size: 19px; font-weight: 700; line-height: 1.35; color: #fff; }
    .chip { display: inline-block; margin-top: 10px; padding: 5px 11px; border-radius: 9px; background: rgba(255, 255, 255, .14); color: #d6efec; font-size: 13px; font-weight: 700; }
    .tile { display: flex; flex-direction: column; align-self: stretch; justify-content: center; min-height: 116px; padding: 14px 18px; border-radius: 14px; text-align: left; color: #173f43; background: #dff3ee; }
    .tile b { font-size: 33px; line-height: 40px; font-weight: 800; } .tile span { font-size: 14px; font-weight: 700; } .tile small { margin-top: 3px; font-size: 12.5px; line-height: 1.45; color: #40585b; }
    .tile.soon { background: #fdefd3; } .tile.late { background: #fde3de; } .tile.late b { color: #a3271c; }
    .tile.late.none { background: #dff3ee; } .tile.late.none b { color: #17604f; }
    .tile:not(:disabled):hover { filter: brightness(.97); }
    button:focus-visible { outline: 3px solid #fff; outline-offset: 2px; }
    .who h3 { margin: 0 0 12px; font-size: 17px; font-weight: 700; color: #fff; } .who p { margin: 0; color: #cfe3e4; }
    .bar { display: flex; gap: 2px; height: 30px; }
    .bar button { flex: 1 1 0; min-width: 34px; padding: 0 10px; border-radius: 5px; color: #fff; font-size: 13px; font-weight: 800; text-align: left; }
    .bar button:hover { filter: brightness(1.12); }
    ul { display: flex; flex-wrap: wrap; gap: 6px 18px; margin: 12px 0 0; padding: 0; list-style: none; font-size: 13px; color: #e4f1f1; }
    li i { display: inline-block; width: 11px; height: 11px; margin-right: 6px; border-radius: 3px; vertical-align: -1px; }
    @media (max-width: 1199.98px) { .hero { grid-template-columns: minmax(0, 1fr) minmax(150px, 210px); gap: 22px; } .who { grid-column: 1 / -1; grid-row: 2; }
      .hero.person { grid-template-columns: repeat(3, minmax(0, 1fr)); } .hero.person .share { grid-column: 1 / -1; margin-bottom: 8px; } }
    @media (max-width: 767.98px) { .hero, .hero.person { grid-template-columns: 1fr; padding: 20px 16px; gap: 14px; border-radius: 16px; } .who { grid-row: auto; }
      .gauge { width: 100px; height: 100px; } .gauge b { font-size: 24px; } .share { gap: 16px; } h2 { font-size: 17px; } .tile { min-height: 0; } }
  `,
})
export class TatHero {
  readonly data = input.required<TatDashboardResponse>();
  /** The one module shown ('' = several). */
  readonly module = input('');
  readonly drill = output<TatDrill>();

  protected readonly person = computed(() => this.data().view === 'person');
  private readonly own = computed(() => this.data().view === 'agency');

  protected readonly holders = computed(() => (this.data().summary.holders ?? []).map((h) => ({
    ...h, colour: TAT_HOLDER_COLOURS[h.holder], name: tatHolderName(h.holder, this.module(), this.own()),
  })));
  protected readonly open = computed(() => this.holders().reduce((n, h) => n + h.cases, 0));
  protected readonly late = computed(() => this.holders().reduce((n, h) => n + h.late, 0));
  protected readonly due = computed(() => this.data().summary.dueSoon ?? 0);

  /** The steps finished in time this month, and against last month. */
  protected readonly done = computed(() => {
    const months = this.data().summary.stepMonths ?? [];
    const share = (m?: { finished: number; within: number }) => (m?.finished ? Math.round((100 * m.within) / m.finished) : null);
    const now = months[months.length - 1];
    const last = months[months.length - 2];
    const percent = share(now);
    const before = share(last);
    const month = last ? tatMonth(last.month) : '';
    const sentence = percent === null ? t('staff.tatDashboard.hero.noneFinished', 'No steps finished this month yet')
      : t('staff.tatDashboard.hero.finished', '{within} of {count} steps finished in time this month', { within: now.within, count: now.finished });
    if (before === null) return { percent, sentence, chip: '' };
    if (percent === null) return { percent, sentence, chip: t('staff.tatDashboard.hero.before', '{percent}% in {month}', { percent: before, month }) };
    const diff = percent - before;
    const chip = diff === 0 ? t('staff.tatDashboard.hero.same', 'Same as {month}', { month })
      : Math.abs(diff) === 1 ? (diff > 0 ? t('staff.tatDashboard.hero.betterOne', '1 point better than {month}', { month }) : t('staff.tatDashboard.hero.worseOne', '1 point lower than {month}', { month }))
      : diff > 0 ? t('staff.tatDashboard.hero.better', '{points} points better than {month}', { points: diff, month })
      : t('staff.tatDashboard.hero.worse', '{points} points lower than {month}', { points: -diff, month });
    return { percent, sentence, chip };
  });

  /** "2 Desktop assessment, 1 NC reply": the person's cases by stage. */
  protected readonly nowNote = computed(() => {
    const parts = (this.data().summary.journey ?? []).map((s) => ({ name: s.name, cases: s.counts[0]?.cases ?? 0 })).filter((s) => s.cases);
    if (!parts.length) return t('staff.tatDashboard.hero.nothing', 'No case is waiting for you');
    if (parts.length === 1) return parts[0].name;
    return parts.map((s) => t('staff.tatDashboard.hero.part', '{count} {stage}', { count: s.cases, stage: s.name })).join(', ');
  });

  protected readonly lateNote = computed(() => {
    if (!this.late()) return t('staff.tatDashboard.hero.noLate', 'Everything is inside its TAT');
    if (this.person()) {
      const most = Math.max(...(this.data().summary.lateCases ?? []).map((c) => c.lateDays), 0);
      return t('staff.tatDashboard.hero.most', 'Up to {days} days over', { days: tatDays(Math.max(1, Math.ceil(most))) });
    }
    return this.holders().filter((h) => h.late).map((h) => t('staff.tatDashboard.hero.lateWith', '{count} with {holder}', { count: h.late, holder: h.name.charAt(0).toLowerCase() + h.name.slice(1) })).join(', ');
  });

  protected pick(kind: 'open' | 'due' | 'delayed'): void {
    const title = kind === 'open' ? t('staff.tatDashboard.tile.open', 'Open cases') : kind === 'due' ? t('staff.tatDashboard.hero.due', 'Due by tomorrow') : t('staff.tatDashboard.tile.lateCases', 'Late cases');
    this.drill.emit({ title, pick: { kind }, count: kind === 'open' ? this.open() : kind === 'due' ? this.due() : this.late() });
  }

  protected pickHolder(h: TatHolderBar & { name: string }): void {
    this.drill.emit({ title: h.name, pick: { kind: 'open', holder: h.holder }, count: h.cases });
  }
}
