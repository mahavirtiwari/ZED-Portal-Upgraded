import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ShowAllState } from '../show-all';
import { DashboardReachStore, OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { staffCrumbs } from '../staff-crumbs';
import { TatCasesDrawer } from './tat-cases-drawer';
import { TatConcerns } from './tat-concerns';
import { TatHero } from './tat-hero';
import { TatDrill, TatOpen } from './tat-open';
import { TatPeople } from './tat-people';
import { TatStageReview } from './tat-stage-review';
import { TatSteps } from './tat-steps';
import { NO_TAT_FILTER, TAT_DASHBOARD_API, TatDashboardResponse, TatFilter, tatModuleName, tatOwnerName, tatQuery } from './tat-dashboard.api';

/** The drill-down open now: its title and query. */
interface Drill { title: string; subtitle: string; query: Record<string, string> }

/** The page's views (2026-12-15, approved v3: the organisations and their people in a view of their own). */
export type TatView = 'open' | 'steps' | 'stage' | 'people' | 'concerns';

/**
 * 2026-12-03 (approved TAT dashboard), redesigned 2026-12-15 (approved TAT dashboard v3, tat-dashboard-design.html): the turnaround
 * times of the portal's modules in five views — the open cases (figures, each module's journey, the handholding's milestone-wise TAT,
 * the late cases, the 12-month trend), the completed steps, the stage review, the organisations (agencies) and their people, and the
 * areas of concern; the late counts on the views' names. Every number opens its cases in the right panel, with an Excel export. The
 * Admin always sees it; others when given it; the API keeps each to its states and hides names where the login's "Hide names" is ticked.
 */
@Component({
  selector: 'zed-tat-dashboard',
  imports: [PageHead, TextPipe, FormsModule, TatCasesDrawer, TatConcerns, TatSteps, TatStageReview, TatOpen, TatPeople, TatHero, ShowAllTick, OwnAgenciesNote],
  templateUrl: './tat-dashboard.html',
  styleUrls: ['./tat-dashboard.scss'],
})
export class TatDashboardPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  protected readonly data = signal<TatDashboardResponse | null>(null);
  /** 2026-12-25 (approved role dashboards): "Show all" ticked (show-all.ts; the Admin allows it, the API checks it). */
  protected readonly all = inject(ShowAllState).all;
  private readonly reach = inject(DashboardReachStore);
  /** An assessor, consultant or officer: the login's own steps only. */
  protected readonly person = computed(() => this.data()?.view === 'person');
  protected readonly title = computed(() => this.person() ? t('staff.tatDashboard.titleMine', 'My TAT') : t('staff.tatDashboard.title', 'TAT Dashboard'));
  protected readonly oneModule = computed(() => this.filter().module || (this.data()?.options.modules.length === 1 ? this.data()!.options.modules[0] : ''));
  protected readonly filter = signal<TatFilter>({ ...NO_TAT_FILTER });
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly drill = signal<Drill | null>(null);
  protected readonly today = formatDate(new Date(), 'yyyy-MM-dd', 'en-US');
  /** The view shown, and the stage under review ("module|kind|key"). */
  protected readonly view = signal<TatView>('open');
  protected readonly stage = signal('');
  /** The page's filters as the API's query (the stage review reads it). */
  protected readonly query = computed(() => ({ ...tatQuery(this.filter()), ...this.allParam() }));

  protected readonly moduleName = tatModuleName;
  protected readonly ownerName = tatOwnerName;

  /** The handholding's words ("organisations and consultants") when it is the only module shown. */
  protected readonly orgWord = computed(() => {
    const modules = this.data()?.options.modules ?? [];
    return this.filter().module === 'Handholding' || (modules.length === 1 && modules[0] === 'Handholding');
  });

  /** Late open cases (the unit's own time left out) and the concerns to act on: on the views' names. */
  protected readonly lateCount = computed(() => (this.data()?.summary.journey ?? []).filter((s) => !s.unitHeld).reduce((n, s) => n + (s.counts[0]?.delayed ?? 0), 0));
  protected readonly actCount = computed(() => (this.data()?.insights?.concerns ?? []).filter((c) => c.tone === 'red').length);

  protected readonly views = computed<{ key: TatView; label: string; badge: string }[]>(() => ([
    { key: 'open', label: t('staff.tatDashboard.view.open', 'Open cases'), badge: this.lateCount() ? t('staff.tatDashboard.view.lateBadge', '{count} late', { count: this.lateCount() }) : '' },
    { key: 'steps', label: t('staff.tatDashboard.view.steps', 'Completed steps'), badge: '' },
    { key: 'stage', label: t('staff.tatDashboard.view.stageOnly', 'Stage review'), badge: '' },
    { key: 'people', label: this.data()?.view === 'agency' ? (this.orgWord() ? t('staff.tatDashboard.view.ourConsultants', 'Our consultants') : t('staff.tatDashboard.view.ourAssessors', 'Our assessors')) : this.orgWord() ? t('staff.tatDashboard.view.orgs', 'Organisations and consultants') : t('staff.tatDashboard.view.agencies', 'Agencies and assessors'), badge: '' },
    { key: 'concerns', label: t('staff.tatDashboard.view.concerns', 'Areas of concern'), badge: this.actCount() ? String(this.actCount()) : '' },
  ] as { key: TatView; label: string; badge: string }[]).filter((v) => v.key !== 'people' || !this.person()));

  protected readonly filtering = computed(() => Object.values(this.filter()).some((v) => !!v));
  protected readonly rangeInverted = computed(() => !!this.filter().from && !!this.filter().to && this.filter().from > this.filter().to);
  /** The levels / schemes of the chosen module (all, by module, otherwise). */
  protected readonly levelOptions = computed(() => (this.data()?.options.levels ?? []).filter((l) => !this.filter().module || l.module === this.filter().module));
  /** 2026-12-15: the Milestone filter, where the handholding is among the modules shown. */
  protected readonly showMilestone = computed(() => (this.data()?.options.modules ?? []).includes('Handholding') && (!this.filter().module || this.filter().module === 'Handholding'));
  /**
   * 2026-12-12 (the user: "Filters ... correspond to their parent"): the states that have cases of the chosen module and level, and
   * the owner types of the chosen module (all the shown modules' when none is chosen).
   */
  protected readonly stateOptions = computed(() => {
    const o = this.data()?.options;
    if (!o) return [];
    if (!o.combos) return o.states;
    const f = this.filter();
    const fits = new Set(o.combos.filter((c) => (!f.module || c.module === f.module) && (!f.level || c.level.toUpperCase() === f.level.toUpperCase())).map((c) => c.state));
    return o.states.filter((s) => fits.has(s.code));
  });
  protected readonly ownerOptions = computed(() => {
    const o = this.data()?.options;
    if (!o) return [];
    const m = this.filter().module;
    if (!o.ownersByModule || !m || !o.ownersByModule[m]) return o.owners;
    return o.owners.filter((x) => o.ownersByModule![m].includes(x));
  });

  protected readonly updated = computed(() => {
    const d = this.data();
    if (!d) return '';
    const at = formatDate(d.generatedAt, 'd MMM yyyy, h:mm a', 'en-US');
    const states = d.scopeStates ? (d.scopeStates.length ? d.scopeStates.join(', ') : t('staff.tatDashboard.noStates', 'no state')) : '';
    const what = d.view === 'person' ? t('staff.tatDashboard.scope.person', 'Your own steps on your own cases')
      : d.view === 'agency' ? (d.showingAll ? t('staff.tatDashboard.scope.agencyAll', 'Every step of your own cases')
        : this.orgWord() ? t('staff.tatDashboard.scope.org', "Your own steps and your consultants' steps") : t('staff.tatDashboard.scope.agency', "Your own steps and your assessors' steps"))
      : d.showingAll ? t('staff.tatDashboard.scope.all', 'Every agency within your sector, states and levels')
      : this.reach.reach()?.kind === 'agencies' 
        ? (this.orgWord() ? t('staff.tatDashboard.scope.ownOrgs', 'The consultant organisations you created') : t('staff.tatDashboard.scope.own', 'The agencies you created')) : '';
    const at2 = t('staff.tatDashboard.updatedAt', 'Updated {at}', { at });
    return [what, states, at2].filter((x) => !!x).join('. ');
  });

  protected readonly unavailable = computed(() => (this.data()?.unavailable ?? []).map(tatModuleName).join(', '));

  constructor() {
    void this.load();
  }

  private allParam(): Record<string, string> {
    return this.all() ? { all: 'true' } : {};
  }

  protected async load(fresh = false): Promise<void> {
    if (this.rangeInverted()) return;
    this.loading.set(true);
    this.error.set('');
    try {
      const params = { ...tatQuery(this.filter()), ...this.allParam(), ...(fresh ? { fresh: 'true' } : {}) };
      this.data.set(await firstValueFrom(this.http.get<TatDashboardResponse>(TAT_DASHBOARD_API, { params })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected set(key: keyof TatFilter, value: string): void {
    const next = { ...this.filter(), [key]: value ?? '' };
    const o = this.data()?.options;
    // A level or scheme belongs to one module.
    if (key === 'module' && next.level && !(o?.levels ?? []).some((l) => l.code === next.level && (!value || l.module === value))) next.level = '';
    // 2026-12-12: a state or owner that does not go with the new module / level is cleared.
    if ((key === 'module' || key === 'level') && next.state && o?.combos
      && !o.combos.some((c) => (!next.module || c.module === next.module) && (!next.level || c.level.toUpperCase() === next.level.toUpperCase()) && c.state === next.state)) next.state = '';
    if (key === 'module' && next.owner && next.module && o?.ownersByModule?.[next.module] && !o.ownersByModule[next.module].includes(next.owner)) next.owner = '';
    // 2026-12-15: a milestone is the handholding's.
    if (key === 'module' && next.module && next.module !== 'Handholding') next.milestone = '';
    if (key === 'milestone' && next.milestone && !next.module && (o?.modules.length ?? 0) > 1) next.module = 'Handholding';
    this.filter.set(next);
    void this.load();
  }

  /** Opens the stage review at a stage (from a concern or a completed step). */
  protected reviewStage(id: string): void {
    this.stage.set(id);
    this.view.set('stage');
  }

  protected clear(): void {
    this.filter.set({ ...NO_TAT_FILTER });
    void this.load();
  }

  protected levelLabel(l: { name: string; module: string | null }): string {
    return this.filter().module || !l.module ? l.name : `${l.name} (${tatModuleName(l.module)})`;
  }

  protected stateName(code: string): string {
    return this.data()?.options.states.find((s) => s.code === code)?.name ?? code;
  }

  /** Opens the cases behind a number. */
  protected open(d: TatDrill): void {
    if (!d.count) return;
    this.drill.set({ title: d.title, subtitle: this.drillSubtitle(), query: { ...tatQuery(this.filter(), d.pick), ...this.allParam() } });
  }

  private drillSubtitle(): string {
    const f = this.filter();
    const parts = [
      f.module ? tatModuleName(f.module) : '',
      f.level ? (this.levelOptions().find((l) => l.code === f.level)?.name ?? f.level) : '',
      f.milestone ? t('staff.tatDashboard.milestones.name', 'Milestone {n}', { n: f.milestone }) : '',
      f.state ? this.stateName(f.state) : '',
      f.owner ? tatOwnerName(f.owner) : '',
      f.from && f.to ? t('staff.tatDashboard.drill.started', 'Started {from} to {to}', { from: f.from, to: f.to })
        : f.from ? t('staff.tatDashboard.drill.startedFrom', 'Started from {from}', { from: f.from })
        : f.to ? t('staff.tatDashboard.drill.startedTo', 'Started until {to}', { to: f.to }) : '',
    ].filter((p) => !!p);
    return parts.join(', ');
  }
}
