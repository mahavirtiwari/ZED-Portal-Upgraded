import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService, MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { FeedbackField, FeedbackFieldType, PendingFeedback, StoredFeedbackAnswer } from '../../msme/feedback/feedback-api';
import { FeedbackCard } from '../../msme/feedback/feedback-card';
import { levelName } from '../../msme/shared/levels';
import { PageHead } from '../../msme/shared/page-head';
import { OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { SideDrawer } from '../side-drawer';
import { staffCrumbs } from '../staff-crumbs';
import { StaffRole } from '../staff-menu';
import { TableExport } from '../table-export';
import { IndianTimePipe, indianTime } from '../utc-time';
import { FeedbackModuleTabs, feedbackModuleLabel } from './module-tabs';

export interface ResponseRow {
  id: number;
  zedId: string;
  unitName: string | null;
  stateName: string | null;
  stepKey: string;
  sourceSystem: string;
  level: string | null;
  milestone: number | null;
  schemeCode: string | null;
  topic: string | null;
  status: string;
  createdOn: string;
  mailedOn: string | null;
  closedOn: string | null;
  stars: number | null;
  reasons: string | null;
  comment: string | null;
  channel: string | null;
  answeredOn: string | null;
  /** 2026-12-09: the form's answers as asked (JSON of StoredFeedbackAnswer); null for an answer from before the forms. */
  answers: string | null;
  /** "kind|system|userId|name" per line. */
  subjects: string | null;
}

interface EntityRow {
  subjectKind: string;
  subjectSystem: string;
  userId: string;
  userName: string | null;
}

/** 2026-12-09 (migration 0153): a form for the lists (an added form's name; deleted added forms too, for their answers). */
interface FormName {
  stepKey: string;
  name: string | null;
  module: string;
  custom: boolean;
  deleted: boolean;
}

interface OptionsResponse {
  states: string[];
  levels: string[];
  entities: EntityRow[];
  forms?: FormName[];
  /** 2026-12-11: the login's module tabs, the tab these lists are of, and whether the unit is hidden (agencies and their people). */
  modules?: string[];
  module?: string | null;
  anonymous?: boolean;
}

/**
 * A form (the Admin's settings). 2026-12-09 (migration 0153): its module and the status that asks it (the standard five: their own),
 * an added form's name and level (null = every level), its request e-mail on or off.
 */
export interface StepForm {
  stepKey: string;
  enabled: boolean;
  fields: FeedbackField[];
  updatedBy: string | null;
  updatedOn: string | null;
  name?: string | null;
  module?: string | null;
  level?: string | null;
  triggerStatus?: string | null;
  triggerName?: string | null;
  custom?: boolean;
  sendMail?: boolean;
}

/** A status an added form can be asked at. */
interface TriggerStatus {
  code: string;
  name: string;
}

/** A module with its statuses; Certification also each level with the statuses of its flow. */
interface TriggerModule {
  key: string;
  statuses: TriggerStatus[];
  levels: { code: string; name: string; statuses: TriggerStatus[] }[] | null;
}

interface FormLimits {
  fields: number;
  label: number;
  options: number;
  option: number;
  minOptions: number;
  name?: number;
}

interface SettingsResponse {
  steps: StepForm[];
  linkDays: number;
  maxLinkDays: number;
  limits: FormLimits;
  modules?: TriggerModule[];
  stats?: StepStats[];
}

/** 2026-12-09 (page redesign): a form's answers, how many gave stars, this month's, the cards still waiting and its average stars. */
export interface StepStats {
  stepKey: string;
  answered: number;
  rated: number;
  answeredThisMonth: number;
  pending: number;
  average: number | null;
}

/** The forms of one module (a group of the Feedback forms list). */
interface FormGroup {
  module: string;
  forms: StepForm[];
}

/** A question type of a form with how many of its questions have it (the list's chips). */
interface TypeChip {
  type: FeedbackFieldType;
  label: string;
  count: number;
}

/** A field in the side panel's form builder (choices edited one per line). */
interface DraftField {
  uid: number;
  key: string;
  label: string;
  type: FeedbackFieldType;
  choices: string;
  required: boolean;
  enabled: boolean;
}

/** One shown answer of a response: the question and the answer as text. */
interface ShownAnswer {
  label: string;
  text: string;
  stars: number | null;
}

type Tab = 'responses' | 'forms';
const STEPS = ['assessment', 'certificate', 'milestone', 'surveillance', 'incentive'];
const MODULES = ['Certification', 'Handholding', 'Surveillance', 'Incentives'];
const FIELD_TYPES: FeedbackFieldType[] = ['rating', 'yesno', 'choice', 'multichoice', 'comment'];

/** One bar of the trends: a label, the average stars and the number of answers. */
interface Trend {
  label: string;
  average: number;
  count: number;
}

/**
 * 2026-12-03 (the product owner approved the Feedback module): Administration → Feedback (main portal; the Admin of all three
 * portals). Responses: every step item with the unit's answers and who it was about, filtered by step, stars, date, state, level or
 * scheme and entity, the satisfaction trends (average stars by month and by step) and the Excel download.
 * 2026-12-09 (the user: feedback on the processes, "not a ticketing system"; "create a section for feedback form where we can
 * customize the fields. It can be rating, it can be yes, no, it can be multiple options"): no tickets; Forms: one form per step, on
 * or off, built in the side panel (star rating, Yes / No, one choice, several choices, comment; required or optional; on or off;
 * in order), and how long a mail's link works. A Master Admin or Dashboard Admin the Admin gave Feedback sees the responses only.
 * 2026-12-09 (the user: "I want to add one new feedback form ... During creation I can decide the feedback form is for which status
 * with other option"; migration 0153): "Add feedback form": a name, the module (Certification, Handholding, Surveillance,
 * Incentives), for Certification the level, the status that asks it (the TAT statuses), on or off, its request e-mail and the
 * questions; an added form can be changed and deleted (its answers stay). Each form shows the status that asks it.
 * 2026-12-09 (the user: "Enhance the UI also"): the forms tab is a summary strip (forms on, answers this month, average stars,
 * waiting) and one compact list grouped by module: each form's status, its question types, answers and average, the switch, Edit,
 * Preview (the card as the unit sees it, in the side panel) and Delete for an added form; the e-mail link is a settings card.
 */
@Component({
  selector: 'zed-admin-feedback',
  imports: [OwnAgenciesNote, ShowAllTick, PageHead, FormsModule, SideDrawer, TextPipe, IndianTimePipe, FeedbackCard, FeedbackModuleTabs],
  templateUrl: './admin-feedback.html',
  styleUrl: './admin-feedback.scss',
})
export class AdminFeedbackPage implements OnInit {
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.feedback.crumb', 'Feedback') }));
  private readonly http = inject(HttpClient);
  private readonly exporter = inject(TableExport);
  private readonly auth = inject(AuthService);

  /** Every form of the module tab for the step filter: its standard and added ones (deleted ones too, for their answers). */
  protected readonly steps = computed(() => {
    const forms = this.options().forms;
    if (!forms) return STEPS;
    return [...STEPS.filter((s) => forms.some((f) => f.stepKey === s)), ...forms.filter((f) => f.custom).map((f) => f.stepKey)];
  });
  /** 2026-12-11 (approved mock-up): the login's module tabs (the Admin all four, every other login its own) and the one shown. */
  protected readonly moduleTabs = computed(() => this.options().modules ?? []);
  protected readonly module = signal('');
  /** Agencies and their people: the unit's name, ZED ID and state are not shown (feedback stays anonymous to the rated). */
  protected readonly anonymous = computed(() => !!this.options().anonymous);
  protected readonly modules = MODULES;
  protected readonly fieldTypes = FIELD_TYPES;
  /** The forms and settings are the Admin's; a login given the Feedback tick sees the responses only. */
  protected readonly isAdmin = computed(() => this.auth.currentUser()?.roleId === StaffRole.Admin);
  protected readonly tab = signal<Tab>('responses');
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly busy = signal(false);

  // ----- responses
  protected readonly rows = signal<ResponseRow[]>([]);
  protected readonly capped = signal(false);
  protected readonly options = signal<OptionsResponse>({ states: [], levels: [], entities: [] });
  protected readonly loadingRows = signal(false);
  protected fStep = '';
  protected fStars = '';
  protected fStatus = '';
  protected fFrom = '';
  protected fTo = '';
  protected fState = '';
  protected fLevel = '';
  protected fEntity = '';

  protected readonly answered = computed(() => this.rows().filter((r) => r.stars !== null));
  protected readonly average = computed(() => avg(this.answered()));
  protected readonly byStep = computed<Trend[]>(() =>
    this.steps().map((s) => {
      const list = this.answered().filter((r) => r.stepKey === s);
      return { label: this.stepLabel(s), average: avg(list), count: list.length };
    }).filter((x) => x.count > 0));
  protected readonly byMonth = computed<Trend[]>(() => {
    const groups = new Map<string, ResponseRow[]>();
    for (const r of this.answered()) {
      const m = indianTime(r.answeredOn ?? r.createdOn, 'yyyy-MM');
      groups.set(m, [...(groups.get(m) ?? []), r]);
    }
    return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b)).slice(-12)
      .map(([m, list]) => ({ label: indianTime(list[0].answeredOn ?? list[0].createdOn, 'MMM yyyy'), average: avg(list), count: list.length }));
  });

  // ----- forms
  protected readonly settings = signal<SettingsResponse | null>(null);
  protected readonly editStep = signal<StepForm | null>(null);
  protected stepEnabled = true;
  protected readonly draft = signal<DraftField[]>([]);
  private nextUid = 1;
  protected linkDays = 30;
  protected readonly drawerError = signal('');
  /** The side panel adds a form (no key yet). */
  protected readonly isNew = signal(false);
  protected formName = '';
  protected readonly formModule = signal('Certification');
  protected readonly formLevel = signal('');
  protected formStatus = '';
  protected sendMail = true;
  protected readonly confirmDelete = signal(false);
  /** The statuses of the module (and level) chosen in the side panel. */
  protected readonly statusChoices = computed<TriggerStatus[]>(() => {
    const m = this.settings()?.modules?.find((x) => x.key === this.formModule());
    if (!m) return [];
    const level = this.formLevel();
    return level ? (m.levels?.find((l) => l.code === level)?.statuses ?? []) : m.statuses;
  });
  /** The forms grouped by module (the standard and added ones, in the order of the modules). */
  protected readonly groups = computed<FormGroup[]>(() => {
    const steps = this.settings()?.steps ?? [];
    return MODULES.map((module) => ({ module, forms: steps.filter((x) => (x.module ?? 'Certification') === module) })).filter((g) => g.forms.length);
  });
  /** The summary strip: forms on, answers this month, the average stars of every answer with stars, the cards waiting. */
  protected readonly summary = computed(() => {
    const s = this.settings();
    const steps = s?.steps ?? [];
    const stats = s?.stats ?? [];
    const rated = stats.reduce((n, x) => n + x.rated, 0);
    const stars = stats.reduce((n, x) => n + (x.average ?? 0) * x.rated, 0);
    return {
      on: steps.filter((x) => x.enabled).length,
      total: steps.length,
      thisMonth: stats.reduce((n, x) => n + x.answeredThisMonth, 0),
      answered: stats.reduce((n, x) => n + x.answered, 0),
      waiting: stats.reduce((n, x) => n + x.pending, 0),
      average: rated ? Math.round((stars / rated) * 10) / 10 : null,
    };
  });
  /** Preview: the form as the unit sees it on its dashboard (answers are not saved). */
  protected readonly previewStep = signal<StepForm | null>(null);
  protected readonly previewSent = signal(false);
  protected readonly previewItem = computed<PendingFeedback | null>(() => {
    const s = this.previewStep();
    if (!s) return null;
    const fields = this.onFields(s);
    const module = s.module ?? 'Certification';
    return {
      id: 0, step: s.stepKey, name: s.custom ? s.name : null, module,
      level: module === 'Certification' || module === 'Handholding' ? (s.level ?? 'BRONZE') : null,
      milestone: module === 'Handholding' ? 1 : null, schemeCode: null, topic: null,
      question: fields.find((f) => f.type === 'rating')?.label ?? fields[0]?.label ?? '', reasons: [],
      createdOn: new Date().toISOString(), status: 'Pending', fields,
    };
  });

  protected readonly levelChoices = computed(() => this.settings()?.modules?.find((x) => x.key === 'Certification')?.levels ?? []);

  ngOnInit(): void {
    void this.loadModule('');
  }

  /** A module tab: its filter lists, then its answers (the filters start again). */
  protected async pickModule(module: string): Promise<void> {
    if (module === this.module()) return;
    this.fStep = this.fStars = this.fStatus = this.fFrom = this.fTo = this.fState = this.fLevel = this.fEntity = '';
    await this.loadModule(module);
  }

  protected async loadModule(module: string): Promise<void> {
    this.rows.set([]);
    try {
      const params = module ? new HttpParams().set('module', module) : new HttpParams();
      const o = await firstValueFrom(this.http.get<OptionsResponse>('/api/staff/feedback/responses/options', { params }));
      this.options.set(o);
      this.module.set(o.module ?? module);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
      return;
    }
    await this.loadResponses();
  }

  protected show(tab: Tab): void {
    this.tab.set(tab);
    this.error.set('');
    this.success.set('');
    if (tab === 'forms' && !this.settings()) void this.loadSettings();
  }

  // ------------------------------------------------------------------ responses

  protected async loadResponses(): Promise<void> {
    let params = new HttpParams();
    const set = (k: string, v: string) => { if (v) params = params.set(k, v); };
    set('module', this.module()); set('step', this.fStep); set('stars', this.fStars); set('status', this.fStatus); set('from', this.fFrom); set('to', this.fTo);
    set('state', this.fState); set('level', this.fLevel); set('entity', this.fEntity);
    this.loadingRows.set(true);
    try {
      const r = await firstValueFrom(this.http.get<{ rows: ResponseRow[]; capped: boolean }>('/api/staff/feedback/responses', { params }));
      this.rows.set(r.rows);
      this.capped.set(r.capped);
      this.error.set('');
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.loadingRows.set(false);
    }
  }

  protected clearFilters(): void {
    this.fStep = this.fStars = this.fStatus = this.fFrom = this.fTo = this.fState = this.fLevel = this.fEntity = '';
    void this.loadResponses();
  }

  protected stepLabel(step: string): string {
    const added = this.options().forms?.find((f) => f.stepKey === step && f.custom)?.name
      ?? this.settings()?.steps.find((f) => f.stepKey === step && f.custom)?.name;
    if (added) return added;
    switch (step) {
      case 'assessment': return t('staff.feedback.step.assessment', 'Assessment completed');
      case 'certificate': return t('staff.feedback.step.certificate', 'Certificate issued');
      case 'milestone': return t('staff.feedback.step.milestone', 'Handholding milestone');
      case 'surveillance': return t('staff.feedback.step.surveillance', 'Surveillance done');
      case 'incentive': return t('staff.feedback.step.incentive', 'Incentive paid');
      default: return step;
    }
  }

  protected about(r: ResponseRow): string {
    const level = levelName(r.level);
    const module = this.options().forms?.find((f) => f.stepKey === r.stepKey)?.module;
    if (r.stepKey === 'milestone' || (module === 'Handholding' && r.milestone !== null)) return t('staff.feedback.about.milestone', 'Milestone {n} {level}', { n: r.milestone ?? '', level });
    if (r.stepKey === 'incentive' || module === 'Incentives') return r.topic ?? r.schemeCode ?? level;
    return level;
  }

  /** A deleted added form, in the step filter. */
  protected isDeletedForm(step: string): boolean {
    return !!this.options().forms?.some((f) => f.stepKey === step && f.deleted);
  }

  protected moduleLabel(module: string | null | undefined): string {
    return feedbackModuleLabel(module);
  }

  /** What asks a form: its module, level and status. */
  protected triggerText(s: StepForm): string {
    const parts = [this.moduleLabel(s.module)];
    if (s.custom && s.module === 'Certification') parts.push(s.level ? levelName(s.level) || s.level : t('staff.feedback.addForm.allLevels', 'Every level'));
    const status = s.triggerName ?? s.triggerStatus;
    if (status) parts.push(t('staff.feedback.forms.askedAt', 'when the case reaches "{status}"', { status }));
    return parts.join(' · ');
  }

  protected statusLabel(status: string): string {
    switch (status) {
      case 'Pending': return t('staff.feedback.status.pending', 'Waiting');
      case 'Answered': return t('staff.feedback.status.answered', 'Answered');
      case 'Skipped': return t('staff.feedback.status.skipped', 'Skipped');
      default: return status;
    }
  }

  protected channelLabel(channel: string | null): string {
    switch (channel) {
      case 'Web': return t('staff.feedback.channel.web', 'Web');
      case 'App': return t('staff.feedback.channel.app', 'App');
      case 'Email': return t('staff.feedback.channel.email', 'E-mail link');
      default: return '';
    }
  }

  protected kindLabel(kind: string): string {
    switch (kind) {
      case 'AssessmentAgency': return t('staff.feedback.kind.assessmentAgency', 'Agency');
      case 'Assessor': return t('staff.feedback.kind.assessor', 'Assessor');
      case 'ConsultantOrganisation': return t('staff.feedback.kind.consultantOrganisation', 'Consultant organisation');
      case 'Consultant': return t('staff.feedback.kind.consultant', 'Consultant');
      case 'SurveillanceAgency': return t('staff.feedback.kind.surveillanceAgency', 'Surveillance agency');
      case 'SurveillanceAssessor': return t('staff.feedback.kind.surveillanceAssessor', 'Surveillance assessor');
      case 'IncentiveAgency': return t('staff.feedback.kind.incentiveAgency', 'Incentive agency');
      case 'VerificationOfficer': return t('staff.feedback.kind.verificationOfficer', 'Verification officer');
      default: return kind;
    }
  }

  protected typeLabel(type: string): string {
    switch (type) {
      case 'rating': return t('staff.feedback.type.rating', 'Star rating (1 to 5)');
      case 'yesno': return t('staff.feedback.type.yesno', 'Yes / No');
      case 'choice': return t('staff.feedback.type.choice', 'One choice from a list');
      case 'multichoice': return t('staff.feedback.type.multichoice', 'Several choices from a list');
      case 'comment': return t('staff.feedback.type.comment', 'Written comment');
      default: return type;
    }
  }

  protected subjectsOf(r: ResponseRow): { kind: string; name: string }[] {
    return (r.subjects ?? '').split('\n').filter((x) => x).map((line) => {
      const [kind, , id, name] = line.split('|');
      // 2026-12-16: blank for a login set to hide agency and assessor names.
      return { kind: this.kindLabel(kind), name: name || id || t('staff.feedback.nameHidden', 'Name hidden') };
    });
  }

  /** The answers as asked (an answer from before the forms: its stars, reasons and comment). */
  protected answersOf(r: ResponseRow): ShownAnswer[] {
    const stored = parseAnswers(r.answers);
    if (stored.length) {
      return stored.map((a) => {
        const stars = a.type === 'rating' ? Number(a.value) || null : null;
        const text = a.values?.length ? a.values.join(', ')
          : a.type === 'yesno' ? (a.value === 'Yes' ? t('staff.feedback.answer.yes', 'Yes') : a.value === 'No' ? t('staff.feedback.answer.no', 'No') : a.value ?? '')
          : stars ? `${stars} / 5` : a.value ?? '';
        return { label: a.label, text, stars };
      });
    }
    const out: ShownAnswer[] = [];
    if (r.stars) out.push({ label: t('staff.feedback.answer.stars', 'Stars'), text: `${r.stars} / 5`, stars: r.stars });
    const reasons = (r.reasons ?? '').split('\n').filter((x) => x);
    if (reasons.length) out.push({ label: t('staff.feedback.answer.reasons', 'Reasons'), text: reasons.join(', '), stars: null });
    if (r.comment) out.push({ label: t('staff.feedback.answer.comment', 'Comment'), text: r.comment, stars: null });
    return out;
  }

  protected entityLabel(e: EntityRow): string {
    return `${this.kindLabel(e.subjectKind)}: ${e.userName || e.userId}`;
  }

  protected levelLabel(code: string): string {
    return levelName(code) || code;
  }

  protected barWidth(average: number): string {
    return `${Math.round((average / 5) * 100)}%`;
  }

  protected async exportResponses(): Promise<void> {
    // 2026-12-11: no unit columns for agencies and their people (anonymous); the file is named after the module tab.
    const unit = !this.anonymous();
    const columns = [
      t('staff.feedback.export.date', 'Date'),
      ...(unit ? [t('staff.feedback.export.zedId', 'ZED ID'), t('staff.feedback.export.unit', 'Unit'), t('staff.feedback.export.state', 'State')] : []),
      t('staff.feedback.export.step', 'Step'), t('staff.feedback.export.about', 'About'),
      t('staff.feedback.export.status', 'Status'), t('staff.feedback.export.stars', 'Stars'), t('staff.feedback.export.answers', 'Answers'),
      t('staff.feedback.export.channel', 'Channel'), t('staff.feedback.export.answeredOn', 'Answered on'), t('staff.feedback.export.subjects', 'About whom'),
    ];
    const rows = this.rows().map((r) => [
      indianTime(r.createdOn, 'dd-MM-yyyy HH:mm'), ...(unit ? [r.zedId, r.unitName, r.stateName] : []), this.stepLabel(r.stepKey), this.about(r), this.statusLabel(r.status),
      r.stars, this.answersOf(r).map((a) => `${a.label}: ${a.text}`).join('; '), this.channelLabel(r.channel), indianTime(r.answeredOn, 'dd-MM-yyyy HH:mm'),
      this.subjectsOf(r).map((s) => `${s.kind}: ${s.name}`).join('; '),
    ]);
    try {
      await this.exporter.xlsx(`Feedback responses ${this.module()}`.trim(), [{ name: t('staff.feedback.export.sheet', 'Responses'), columns, rows }]);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  // ------------------------------------------------------------------ forms (the Admin's)

  protected async loadSettings(): Promise<void> {
    try {
      const s = await firstValueFrom(this.http.get<SettingsResponse>('/api/staff/feedback/settings'));
      this.settings.set(s);
      this.linkDays = s.linkDays;
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  protected onFields(s: StepForm): FeedbackField[] {
    return s.fields.filter((f) => f.enabled !== false);
  }

  protected statsOf(s: StepForm): StepStats | null {
    return this.settings()?.stats?.find((x) => x.stepKey === s.stepKey) ?? null;
  }

  /** The question types of a form's questions that are on, in the order of the types, with their counts. */
  protected chipsOf(s: StepForm): TypeChip[] {
    const on = this.onFields(s);
    return FIELD_TYPES.map((type) => ({ type, label: this.typeShort(type), count: on.filter((f) => f.type === type).length })).filter((c) => c.count);
  }

  protected typeShort(type: FeedbackFieldType): string {
    switch (type) {
      case 'rating': return t('staff.feedback.chip.rating', 'Stars');
      case 'yesno': return t('staff.feedback.chip.yesno', 'Yes / No');
      case 'choice': return t('staff.feedback.chip.choice', 'One choice');
      case 'multichoice': return t('staff.feedback.chip.multichoice', 'Several choices');
      case 'comment': return t('staff.feedback.chip.comment', 'Comment');
    }
  }

  /** The status that asks a form, with an added Certification form's level. */
  protected whenText(s: StepForm): string {
    const status = s.triggerName ?? s.triggerStatus ?? '';
    if (!(s.custom && (s.module ?? 'Certification') === 'Certification')) return status;
    const level = s.level ? levelName(s.level) || s.level : t('staff.feedback.addForm.allLevels', 'Every level');
    return `${level} · ${status}`;
  }

  protected startPreview(s: StepForm): void {
    this.previewSent.set(false);
    this.editStep.set(null);
    this.previewStep.set(s);
  }

  /** Delete from the list: the form's side panel with the question to confirm. */
  protected startDelete(s: StepForm): void {
    this.startStep(s);
    this.confirmDelete.set(true);
  }

  protected startStep(s: StepForm): void {
    this.drawerError.set('');
    this.isNew.set(false);
    this.confirmDelete.set(false);
    this.formName = s.name ?? '';
    this.formModule.set(s.module ?? 'Certification');
    this.formLevel.set(s.level ?? '');
    this.formStatus = s.triggerStatus ?? '';
    this.sendMail = s.sendMail !== false;
    this.stepEnabled = s.enabled;
    this.draft.set(s.fields.map((f) => ({
      uid: this.nextUid++, key: f.key, label: f.label, type: f.type, choices: f.options.join('\n'), required: f.required, enabled: f.enabled !== false,
    })));
    this.previewStep.set(null);
    this.editStep.set(s);
  }

  /** "Add feedback form": the side panel with a name, the trigger and a star rating and a comment to start from. */
  protected startNew(): void {
    this.drawerError.set('');
    this.isNew.set(true);
    this.confirmDelete.set(false);
    this.formName = '';
    this.formModule.set('Certification');
    this.formLevel.set('');
    this.formStatus = '';
    this.sendMail = true;
    this.stepEnabled = true;
    this.draft.set([
      { uid: this.nextUid++, key: '', label: t('staff.feedback.addForm.defaultRating', 'How satisfied are you?'), type: 'rating', choices: '', required: true, enabled: true },
      { uid: this.nextUid++, key: '', label: t('staff.feedback.addForm.defaultComment', 'Anything else you would like to tell us?'), type: 'comment', choices: '', required: false, enabled: true },
    ]);
    this.previewStep.set(null);
    this.editStep.set({ stepKey: '', enabled: true, fields: [], updatedBy: null, updatedOn: null, custom: true, module: 'Certification', sendMail: true });
  }

  protected setModule(module: string): void {
    this.formModule.set(module);
    if (module !== 'Certification') this.formLevel.set('');
    this.keepStatus();
  }

  protected setLevel(level: string): void {
    this.formLevel.set(level);
    this.keepStatus();
  }

  /** A status the new module or level does not have is cleared. */
  private keepStatus(): void {
    if (!this.statusChoices().some((x) => x.code === this.formStatus)) this.formStatus = '';
  }

  protected hasChoices(type: FeedbackFieldType): boolean {
    return type === 'choice' || type === 'multichoice';
  }

  protected addField(): void {
    this.draft.update((d) => [...d, { uid: this.nextUid++, key: '', label: '', type: 'rating', choices: '', required: false, enabled: true }]);
  }

  protected removeField(uid: number): void {
    this.draft.update((d) => d.filter((f) => f.uid !== uid));
  }

  protected moveField(index: number, by: -1 | 1): void {
    this.draft.update((d) => {
      const to = index + by;
      if (to < 0 || to >= d.length) return d;
      const next = [...d];
      [next[index], next[to]] = [next[to], next[index]];
      return next;
    });
  }

  /** A change of one field in the side panel (the list is kept as a new array so the panel redraws). */
  protected patchField(uid: number, change: Partial<DraftField>): void {
    this.draft.update((d) => d.map((f) => (f.uid === uid ? { ...f, ...change } : f)));
  }

  protected async saveStep(): Promise<void> {
    const s = this.editStep();
    if (!s) return;
    const fields = this.draft().map((f) => ({
      key: f.key, label: f.label.trim(), type: f.type, required: f.required, enabled: f.enabled,
      options: this.hasChoices(f.type) ? f.choices.split('\n').map((x) => x.trim()).filter((x) => x) : [],
    }));
    const body: Record<string, unknown> = { enabled: this.stepEnabled, fields, sendMail: this.sendMail };
    if (s.custom) Object.assign(body, { name: this.formName.trim(), module: this.formModule(), level: this.formLevel() || null, status: this.formStatus });
    const url = this.isNew() ? '/api/staff/feedback/settings/forms' : `/api/staff/feedback/settings/steps/${s.stepKey}`;
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>(url, body)), () => this.editStep.set(null));
  }

  protected async toggleStep(s: StepForm): Promise<void> {
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>(`/api/staff/feedback/settings/steps/${s.stepKey}`,
      { enabled: !s.enabled, fields: s.fields, sendMail: s.sendMail !== false })));
  }

  /** Deletes the added form open in the side panel (its answers stay). */
  protected async deleteForm(): Promise<void> {
    const s = this.editStep();
    if (!s?.custom || !s.stepKey) return;
    await this.settingsAction(() => firstValueFrom(this.http.delete<MessageResponse>(`/api/staff/feedback/settings/forms/${s.stepKey}`)),
      () => this.editStep.set(null));
    this.http.get<OptionsResponse>('/api/staff/feedback/responses/options').subscribe({ next: (o) => this.options.set(o), error: () => undefined });
  }

  protected async saveLinkDays(): Promise<void> {
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>('/api/staff/feedback/settings/link-days', { days: Number(this.linkDays) })));
  }

  private async settingsAction(call: () => Promise<MessageResponse>, done?: () => void): Promise<void> {
    this.busy.set(true);
    this.drawerError.set('');
    this.error.set('');
    try {
      const r = await call();
      this.success.set(r.message);
      done?.();
      await this.loadSettings();
      if (this.isNew()) {
        this.isNew.set(false);
        this.http.get<OptionsResponse>('/api/staff/feedback/responses/options').subscribe({ next: (o) => this.options.set(o), error: () => undefined });
      }
    } catch (e) {
      if (this.editStep()) this.drawerError.set(apiErrorMessage(e));
      else this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}

function parseAnswers(json: string | null): StoredFeedbackAnswer[] {
  if (!json) return [];
  try {
    const list = JSON.parse(json) as StoredFeedbackAnswer[];
    return Array.isArray(list) ? list : [];
  } catch {
    return [];
  }
}

function avg(list: { stars: number | null }[]): number {
  const s = list.filter((r) => r.stars !== null);
  return s.length ? Math.round((s.reduce((a, r) => a + (r.stars ?? 0), 0) / s.length) * 10) / 10 : 0;
}
