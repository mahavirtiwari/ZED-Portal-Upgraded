import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { staffCrumbs } from '../staff-crumbs';
import { StaffRole } from '../staff-menu';
import { TableExport } from '../table-export';
import { RateTeam } from './rate-team';
import { RatingDrawer } from './rating-drawer';
import { RatingRange, RatingRangePicker, rangeParams, thisMonthRange } from './rating-range';
import { FeedbackModuleTabs } from '../feedback/module-tabs';
import {
  ALLOT_KINDS, AllotSetting, LeaderRow, LeaderboardResponse, MeasureSetting, RATINGS_ADMIN_API, RATING_TYPES, RatingEntity, RatingRules, WeightSetting,
  allotKindName, ratingMeasureHint, ratingMeasureName, ratingMonthLabel, ratingRangeLabel, ratingSystemName, ratingTypeName, score,
} from './ratings.api';

type Tab = 'leaderboard' | 'weights' | 'allotment' | 'rate';

/**
 * 2026-12-03 (the product owner approved the Ratings module): Administration → Ratings (main portal). Leaderboard: the month's ratings
 * of one type, ranked, by state, with each card (and its comments) in the side panel, "Recalculate this month" and an Excel export.
 * Weights and measures: per type, the weight of MSME feedback, performance and the supervisor's stars, and which performance measures
 * count and how much. Allotment use: per allotment (assessment, surveillance, handholding CO, incentive agency), off (as before),
 * skip a turn below a rating, or weighted. Rate: the Admin's monthly stars for the agencies, organisations and operation admins.
 */
@Component({
  selector: 'zed-admin-ratings',
  imports: [OwnAgenciesNote, ShowAllTick, PageHead, TextPipe, FormsModule, RateTeam, RatingDrawer, FeedbackModuleTabs, RatingRangePicker],
  templateUrl: './admin-ratings.html',
  styleUrl: './admin-ratings.scss',
})
export class AdminRatingsPage {
  private readonly http = inject(HttpClient);
  private readonly exporter = inject(TableExport);
  private readonly auth = inject(AuthService);

  /** 2026-12-09 (the user: Ratings "view only" for the logins the Admin gives it): weights, allotment, Rate and Recalculate are the Admin's. */
  protected readonly isAdmin = computed(() => this.auth.currentUser()?.roleId === StaffRole.Admin);
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.ratings.admin.crumb', 'Ratings') }));
  protected readonly tab = signal<Tab>('leaderboard');
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly busy = signal(false);

  protected readonly types = RATING_TYPES;
  protected readonly kinds = ALLOT_KINDS;
  protected readonly typeName = ratingTypeName;
  protected readonly systemName = ratingSystemName;
  protected readonly measureName = ratingMeasureName;
  protected readonly measureHint = ratingMeasureHint;
  protected readonly kindName = allotKindName;
  protected readonly monthLabel = ratingMonthLabel;
  protected readonly score = score;

  // ----- leaderboard
  protected readonly type = signal<string>('');
  /** 2026-12-11 (approved mock-up): the module tab shown (the server gives each login only its own module's tab). */
  protected readonly module = signal('');
  protected readonly moduleTabs = computed(() => this.board()?.modules ?? []);
  /** The tab's types the login sees (an agency: itself and its team, no operation admins). */
  protected readonly boardTypes = computed(() => this.board()?.types ?? RATING_TYPES);
  /** 2026-12-15 (the user): From–To months on every module tab; one month is that month's ranking. */
  protected readonly range = signal<RatingRange>(thisMonthRange());
  protected readonly rangeLabel = computed(() => {
    const b = this.board();
    return b ? ratingRangeLabel(b.from, b.month) : '';
  });
  protected readonly isRange = computed(() => !!this.board()?.from && this.board()?.from !== this.board()?.month);
  protected readonly state = signal('');
  protected readonly board = signal<LeaderboardResponse | null>(null);
  protected readonly opened = signal<RatingEntity | null>(null);

  // ----- weights
  protected readonly weights = signal<WeightSetting[]>([]);
  protected readonly weightType = signal<string>(RATING_TYPES[0]);
  protected readonly editing = signal<WeightSetting | null>(null);
  protected readonly sourceSum = computed(() => {
    const w = this.editing();
    return w ? w.feedback + w.performance + w.supervisor : 0;
  });
  protected readonly measureSum = computed(() => (this.editing()?.measures ?? []).filter((m) => m.enabled).reduce((n, m) => n + m.weight, 0));
  /** 2026-12-15 (approved): the days an assessor has to review the unit's NC reply (the "NC replies reviewed on time" measure). */
  protected readonly rules = signal<RatingRules | null>(null);
  private savedRules: RatingRules | null = null;

  // ----- allotment
  protected readonly allot = signal<AllotSetting[]>([]);

  constructor() {
    void this.loadBoard();
  }

  protected show(tab: Tab): void {
    this.tab.set(tab);
    this.error.set('');
    this.success.set('');
    if (tab === 'weights' && !this.weights().length) void this.loadWeights();
    if (tab === 'allotment' && !this.allot().length) void this.loadAllot();
  }

  // ------------------------------------------------------------------ leaderboard

  /** A module tab: its first type, every state. */
  protected pickModule(module: string): void {
    if (module === this.module()) return;
    this.module.set(module);
    this.type.set('');
    this.state.set('');
    void this.loadBoard();
  }

  /** A type's name in the tab (the Surveillance portal's agencies and assessors are its surveillance agencies and assessors). */
  protected boardTypeName(type: string): string {
    if (this.module() === 'Surveillance' && type === 'AssessmentAgency') return t('staff.ratings.type.surveillanceAgency', 'Surveillance agencies');
    if (this.module() === 'Surveillance' && type === 'Assessor') return t('staff.ratings.type.surveillanceAssessor', 'Surveillance assessors');
    return ratingTypeName(type);
  }

  protected setFilter(key: 'type' | 'state', value: string): void {
    if (key === 'type') {
      this.type.set(value);
      this.state.set('');
    } else this.state.set(value ?? '');
    void this.loadBoard();
  }

  protected pickRange(range: RatingRange): void {
    this.range.set(range);
    void this.loadBoard();
  }

  protected async loadBoard(): Promise<void> {
    this.error.set('');
    try {
      const params: Record<string, string> = {
        ...rangeParams(this.range()), ...(this.module() ? { module: this.module() } : {}), ...(this.type() ? { type: this.type() } : {}), ...(this.state() ? { state: this.state() } : {}),
      };
      const b = await firstValueFrom(this.http.get<LeaderboardResponse>(`${RATINGS_ADMIN_API}/leaderboard`, { params }));
      this.board.set(b);
      this.module.set(b.module ?? this.module());
      this.type.set(b.type);
      // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the State list is the type's and
      // month's; a state it no longer lists is cleared and the board read again.
      const state = this.state();
      if (state && b.states && !b.states.some((s) => s.toLowerCase() === state.toLowerCase())) {
        this.state.set('');
        await this.loadBoard();
      }
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected async recalculate(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.post<{ month: string; entities: number }>(`${RATINGS_ADMIN_API}/recalculate`, {}));
      this.success.set(t('staff.ratings.admin.recalculated', '{month} worked out again for {count} logins.', { month: ratingMonthLabel(r.month), count: r.entities }));
      await this.loadBoard();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected open(r: LeaderRow): void {
    this.opened.set({ type: r.type, system: r.system, id: r.id, name: r.name });
  }

  protected rowName(r: LeaderRow): string {
    return r.type === 'OperationAdmin' ? `${r.id} · ${ratingSystemName(r.system)}` : r.id;
  }

  protected async exportBoard(): Promise<void> {
    const b = this.board();
    if (!b) return;
    const columns = [
      t('staff.ratings.col.rank', 'Rank'), t('staff.ratings.col.name', 'Name'), t('staff.ratings.col.login', 'Login'), t('staff.ratings.col.portal', 'Portal'),
      t('staff.ratings.col.state', 'State'), t('staff.ratings.col.overall', 'Overall'), t('staff.ratings.source.feedback', 'MSME feedback'),
      t('staff.ratings.col.answers', 'Answers'), t('staff.ratings.source.performance', 'Performance'), t('staff.ratings.source.supervisor', 'Supervisor rating'),
      t('staff.ratings.col.cases', 'Cases'), t('staff.ratings.col.status', 'Status'),
    ];
    const rows = b.rows.map((r) => [
      r.rank || '', b.hideNames ? t('staff.ratings.admin.nameHidden', 'Name hidden') : r.name, b.hideNames ? '' : r.id, ratingSystemName(r.system), r.stateName ?? '', r.overall, r.feedback, r.feedbackCount, r.performance, r.supervisor,
      r.caseCount ?? '', r.frozen ? t('staff.ratings.card.final', 'Final') : t('staff.ratings.admin.provisional', 'Provisional'),
    ]);
    try {
      await this.exporter.xlsx(`Ratings ${ratingTypeName(b.type)} ${b.from && b.from !== b.month ? `${b.from} to ${b.month}` : b.month}`,
        [{ name: ratingTypeName(b.type), columns, rows }]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  // ------------------------------------------------------------------ weights and measures

  protected async loadWeights(): Promise<void> {
    try {
      this.weights.set(await firstValueFrom(this.http.get<WeightSetting[]>(`${RATINGS_ADMIN_API}/weights`)));
      this.pickWeights(this.weightType());
      const rules = await firstValueFrom(this.http.get<RatingRules>(`${RATINGS_ADMIN_API}/rules`));
      this.rules.set({ ...rules });
      this.savedRules = rules;
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected pickWeights(type: string): void {
    this.weightType.set(type);
    const w = this.weights().find((x) => x.type === type);
    this.editing.set(w ? { ...w, measures: w.measures.map((m) => ({ ...m })) } : null);
  }

  protected setSource(key: 'feedback' | 'performance' | 'supervisor', value: number | string): void {
    const w = this.editing();
    if (w) this.editing.set({ ...w, [key]: clampWeight(value) });
  }

  protected setMeasure(m: MeasureSetting, patch: Partial<MeasureSetting>): void {
    const w = this.editing();
    if (!w) return;
    this.editing.set({ ...w, measures: w.measures.map((x) => (x.key === m.key ? { ...x, ...patch, weight: clampWeight(patch.weight ?? x.weight) } : x)) });
  }

  /** 2026-12-15 (approved): the cases a month needs before its score counts (0-50; 0 = any). */
  protected setMinimum(value: number | string): void {
    const w = this.editing();
    const n = Math.round(Number(value));
    if (w) this.editing.set({ ...w, minimumCases: Number.isFinite(n) ? Math.min(50, Math.max(0, n)) : 0 });
  }

  protected setNcDays(value: number | string): void {
    const n = Math.round(Number(value));
    this.rules.set({ ncReviewDays: Number.isFinite(n) ? Math.min(60, Math.max(1, n)) : 7 });
  }

  protected share(n: number, sum: number): string {
    return sum > 0 ? `${Math.round((100 * n) / sum)}%` : '–';
  }

  protected async saveWeights(): Promise<void> {
    const w = this.editing();
    if (!w) return;
    if (this.sourceSum() <= 0) {
      this.error.set(t('staff.ratings.weights.needSource', 'At least one source must have a weight above 0.'));
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      await firstValueFrom(this.http.put(`${RATINGS_ADMIN_API}/weights`, w));
      const rules = this.rules();
      if (rules && rules.ncReviewDays !== this.savedRules?.ncReviewDays) await firstValueFrom(this.http.put(`${RATINGS_ADMIN_API}/rules`, rules));
      this.success.set(t('staff.ratings.weights.saved', 'Weights saved for {type}. This month is worked out again with them.', { type: ratingTypeName(w.type) }));
      await this.loadWeights();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  // ------------------------------------------------------------------ allotment use

  protected async loadAllot(): Promise<void> {
    try {
      const list = await firstValueFrom(this.http.get<AllotSetting[]>(`${RATINGS_ADMIN_API}/allotment`));
      this.allot.set(list.map((a) => ({ ...a, threshold: a.mode === 'skip' ? a.threshold : a.threshold || 2.5 })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected setAllot(kind: string, patch: Partial<AllotSetting>): void {
    this.allot.update((list) => list.map((a) => (a.kind === kind ? { ...a, ...patch } : a)));
  }

  protected async saveAllot(a: AllotSetting): Promise<void> {
    if (a.mode === 'skip' && !(a.threshold >= 0.5 && a.threshold <= 5)) {
      this.error.set(t('staff.ratings.allot.thresholdError', 'The rating to skip below must be between 0.5 and 5.'));
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      await firstValueFrom(this.http.put(`${RATINGS_ADMIN_API}/allotment`, { kind: a.kind, mode: a.mode, threshold: Number(a.threshold) || 0 }));
      this.success.set(t('staff.ratings.allot.saved', '{kind}: saved.', { kind: allotKindName(a.kind) }));
      await this.loadAllot();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}

function clampWeight(v: number | string): number {
  const n = Math.round(Number(v));
  return Number.isFinite(n) ? Math.min(100, Math.max(0, n)) : 0;
}
