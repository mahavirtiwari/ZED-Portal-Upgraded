import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { TatOpenCase, tatMonth } from '../tat-dashboard/tat-dashboard.api';
import { TatColumns } from '../tat-dashboard/tat-columns';
import { TatMyCases } from '../tat-dashboard/tat-my-cases';

export const MY_WORK_API = '/api/staff/dashboard/my-work';

/** GET api/staff/dashboard/my-work (MyWorkController); no answer (204) for a login without work of its own. */
export interface MyWork {
  kind: 'person' | 'agency';
  /** The login has the TAT dashboard: only then the late and due figures are given. */
  times: boolean;
  open: number;
  dueSoon: number | null;
  late: number | null;
  steps: { status: string; name: string; ownerType: string; cases: number; late: number | null }[];
  months: { key: string; finished: number; late: number | null }[];
  cases: { zedId: string; unit: string | null; levelName: string; statusName: string; holderName: string | null; days: number; tatDays: number | null; left: number | null }[];
}

/**
 * 2026-12-25 (the user: "respective users can see their respective analytics in dashboard"): the home page of an agency and of an
 * assessor, consultant or officer opens with its own work, as the TAT dashboard counts it: the cases waiting now by step, the steps
 * finished each month and the most urgent cases.
 */
@Component({
  selector: 'zed-my-work',
  imports: [TextPipe, RouterLink, TatColumns, TatMyCases],
  styleUrls: ['../tat-dashboard/tat-ui.scss'],
  styles: `
    .mw-h { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 16px; margin: 4px 0 14px; } .mw-h h2 { margin: 0; font-size: 19px; font-weight: 700; }
    .mw-h a { font-weight: 700; color: var(--teal); }
    .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 18px; }
    .tile { padding: 16px 20px; border-radius: 16px; background: #dff3ee; } .tile b { display: block; font-size: 32px; line-height: 38px; font-weight: 800; } .tile span { display: block; font-size: 14px; font-weight: 700; }
    .tile small { display: block; margin-top: 3px; font-size: 12.5px; color: #40585b; }
    .tile[data-tone="soon"] { background: #fdefd3; } .tile[data-tone="late"] { background: #fde3de; } .tile[data-tone="late"] b { color: #a3271c; } .tile[data-tone="plain"] { background: #e6eef0; }
    .two { display: grid; grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr); gap: 18px; }
    .two .tb { display: flex; flex-direction: column; }
    .ws { display: grid; grid-template-columns: minmax(130px, .8fr) minmax(0, 1fr) 96px; gap: 16px; align-items: center; padding: 8px 0; font-size: 14px; } .ws > span:first-child { overflow-wrap: anywhere; }
    .ws .n { text-align: right; } .ws .n small { display: block; font-size: 12px; font-weight: 700; color: var(--bad); }
    .mw-f { margin: 6px 0 12px; font-size: 15px; font-weight: 700; color: #40585b; }
    @media (max-width: 991.98px) { .two { grid-template-columns: 1fr; gap: 0; } }
    @media (max-width: 575.98px) { .ws { grid-template-columns: minmax(0, 1fr) auto; gap: 6px 10px; } .ws .hold { grid-column: 1 / -1; grid-row: 2; } }
  `,
  template: `
    @if (work(); as w) {
      <section class="no-export" data-my-work>
        <div class="mw-h">
          <h2>{{ w.kind === 'person' ? ('My work' | t: 'staff.dashboard.myWork.heading') : ('Our work' | t: 'staff.dashboard.myWork.headingAgency') }}</h2>
          @if (w.times) { <a routerLink="/staff/tat-dashboard">{{ w.kind === 'person' ? ('Open my TAT' | t: 'staff.dashboard.myWork.openMyTat') : ('Open the TAT dashboard' | t: 'staff.dashboard.myWork.openTat') }}</a> }
        </div>
        <div class="tiles">
          @for (x of tiles(); track x.key) { <div class="tile" [attr.data-work]="x.key" [attr.data-tone]="x.tone"><b>{{ x.value }}</b><span>{{ x.label }}</span><small>{{ x.note }}</small></div> }
        </div>
        <div class="two">
          <section class="tb">
            <div class="tb-h"><div><h3>{{ 'Waiting now, by step' | t: 'staff.dashboard.myWork.steps' }}</h3></div>
              @if (w.times) { <ul class="lg"><li><i></i>{{ 'On time' | t: 'staff.tatDashboard.kpi.onTime' }}</li><li><i class="r"></i>{{ 'Late' | t: 'staff.tatDashboard.fig.late' }}</li></ul> }</div>
            <div class="tb-b">
              @for (s of steps(); track s.status) {
                <div class="ws" [attr.data-step]="s.status"><span>{{ s.name }}</span>
                  <span class="hold" [style.width.%]="s.width">@if (s.cases > (s.late ?? 0)) { <i [style.flex-grow]="s.cases - (s.late ?? 0)"></i> }@if (s.late) { <i class="r" [style.flex-grow]="s.late"></i> }</span>
                  <span class="n"><b>{{ s.cases }}</b>@if (s.late) { <small>{{ '{count} late' | t: 'staff.dashboard.myWork.stepLate' : { count: s.late } }}</small> }</span></div>
              } @empty { <p class="empty">{{ nothing() }}</p> }
            </div>
          </section>
          <zed-tat-columns [heading]="w.kind === 'person' ? ('Steps I finished' | t: 'staff.dashboard.myWork.finished') : ('Steps we finished' | t: 'staff.dashboard.myWork.finishedAgency')"
                           [sub]="'By month' | t: 'staff.dashboard.myWork.byMonth'" [data]="months()" />
        </div>
        @if (w.cases.length) { <zed-tat-my-cases [cases]="cases()" [heading]="w.kind === 'person' ? '' : ('Most urgent cases' | t: 'staff.dashboard.myWork.urgent')" /> }
      </section>
    }
  `,
})
export class MyWorkSection {
  private readonly http = inject(HttpClient);
  protected readonly work = signal<MyWork | null>(null);
  /** Whether the login has a work section (the registration charts are folded then). */
  readonly loaded = output<boolean>();

  protected readonly nothing = computed(() => this.work()?.kind === 'person' ? t('staff.tatDashboard.hero.nothing', 'No case is waiting for you') : t('staff.dashboard.myWork.none', 'No case is waiting for you or your team'));

  protected readonly tiles = computed(() => {
    const w = this.work();
    if (!w) return [];
    const person = w.kind === 'person';
    const month = w.months[w.months.length - 1];
    const finished = month?.finished ?? 0;
    return [
      { key: 'open', tone: 'ok', value: w.open, label: person ? t('staff.tatDashboard.hero.withMe', 'With me now') : t('staff.dashboard.myWork.withUs', 'With us now'),
        note: person ? t('staff.dashboard.myWork.openNote', 'Cases waiting for my step') : t('staff.dashboard.myWork.openNoteAgency', 'With the agency or its people') },
      ...(w.dueSoon === null ? [] : [{ key: 'due', tone: w.dueSoon ? 'soon' : 'ok', value: w.dueSoon, label: t('staff.tatDashboard.hero.due', 'Due by tomorrow'),
        note: w.dueSoon ? t('staff.tatDashboard.hero.dueNote', 'Finish these first') : t('staff.tatDashboard.hero.noDue', 'Nothing due by tomorrow') }]),
      ...(w.late === null ? [] : [{ key: 'late', tone: w.late ? 'late' : 'ok', value: w.late, label: t('staff.tatDashboard.fig.late', 'Late'),
        note: w.late ? t('staff.dashboard.myWork.lateNote', 'Past the allowed days') : t('staff.tatDashboard.hero.noLate', 'Everything is inside its TAT') }]),
      { key: 'finished', tone: 'plain', value: finished, label: t('staff.dashboard.myWork.finishedMonth', 'Finished this month'),
        note: month?.late ? t('staff.dashboard.myWork.finishedLate', '{count} of them late', { count: month.late }) : t('staff.dashboard.myWork.finishedNote', 'Steps completed') },
    ];
  });

  protected readonly steps = computed(() => {
    const list = this.work()?.steps ?? [];
    const max = Math.max(1, ...list.map((s) => s.cases));
    return list.map((s) => ({ ...s, width: (100 * s.cases) / max }));
  });

  protected readonly months = computed(() => (this.work()?.months ?? []).map((m) => {
    const late = m.late ?? 0;
    return { key: m.key, label: tatMonth(m.key, true), within: Math.max(0, m.finished - late), late,
      aria: t('staff.dashboard.myWork.monthAria', '{month}: {count} finished, {late} late', { month: tatMonth(m.key), count: m.finished, late }) };
  }));

  protected readonly cases = computed<TatOpenCase[]>(() => (this.work()?.cases ?? []).map((c) => ({
    ...c, module: '', status: c.statusName, ownerName: c.holderName,
    statusName: c.holderName ? t('staff.dashboard.myWork.caseWith', '{step}, with {name}', { step: c.statusName, name: c.holderName }) : c.statusName,
  })));

  constructor() {
    void this.load();
  }

  async load(fresh = false): Promise<void> {
    try {
      this.work.set((await firstValueFrom(this.http.get<MyWork | null>(MY_WORK_API, { params: fresh ? { fresh: 'true' } : {} }))) ?? null);
    } catch {
      this.work.set(null);   // the rest of the page has its own errors; the charts below open instead
    }
    this.loaded.emit(!!this.work());
  }
}
