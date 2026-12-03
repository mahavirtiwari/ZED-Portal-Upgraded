import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { levelName } from '../../msme/shared/levels';
import { ComplaintAboutPicker } from '../ratings/complaint-about';
import { SideDrawer } from '../side-drawer';
import { TableExport } from '../table-export';
import { IndianTimePipe, indianTime } from '../utc-time';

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
  /** "kind|system|userId|name" per line. */
  subjects: string | null;
}

interface EntityRow {
  subjectKind: string;
  subjectSystem: string;
  userId: string;
  userName: string | null;
}

interface OptionsResponse {
  states: string[];
  levels: string[];
  entities: EntityRow[];
}

export interface TicketListRow {
  id: number;
  ticketNo: string | null;
  zedId: string;
  unitName: string | null;
  stateName: string | null;
  category: string;
  categoryName: string | null;
  subject: string;
  channel: string;
  status: string;
  ownerUserId: string | null;
  ownerName: string | null;
  openedOn: string;
  assignedOn: string | null;
  firstReplyOn: string | null;
  resolvedOn: string | null;
  updatedOn: string | null;
  replies: number;
}

interface TicketDetail {
  ticket: {
    id: number; ticketNo: string | null; zedId: string; category: string; categoryName: string | null; subject: string; message: string;
    attachmentName: string | null; channel: string; status: string; ownerUserId: string | null; openedOn: string; assignedOn: string | null;
    firstReplyOn: string | null; resolvedOn: string | null;
  };
  unit: { enterpriseName: string | null; emailId: string | null; mobileNo: string | null; stateName: string | null } | null;
  ownerName: string | null;
  replies: { id: number; reply: string; repliedBy: string; repliedByName: string | null; repliedOn: string; statusAfter: string }[];
}

interface OwnerRow {
  userId: string;
  userName: string | null;
  roleId: number;
}

export interface StepRow {
  stepKey: string;
  enabled: boolean;
  question: string;
  reasons: string | null;
  sortOrder: number;
  updatedBy: string | null;
  updatedOn: string | null;
}

export interface CategoryRow {
  id: number;
  category: string;
  name: string;
  enabled: boolean;
  sortOrder: number;
}

interface SettingsResponse {
  steps: StepRow[];
  categories: CategoryRow[];
  linkDays: number;
  maxLinkDays: number;
}

type Tab = 'responses' | 'tickets' | 'settings';
const STEPS = ['assessment', 'certificate', 'milestone', 'surveillance', 'incentive'];
const CATEGORIES = ['Feedback', 'Suggestion', 'Complaint'];

/** One bar of the trends: a label, the average stars and the number of answers. */
interface Trend {
  label: string;
  average: number;
  count: number;
}

/**
 * 2026-12-03 (the product owner approved the Feedback module): Administration → Feedback (main portal; the Admin of all three
 * portals). Responses: every step item with the unit's rating, reasons and comment and who it was about, filtered by step,
 * stars, date, state, level or scheme and entity, the satisfaction trends (average stars by month and by step) and the Excel
 * download. Tickets: the units' feedback, suggestions and complaints; open one in the side panel to assign it, reply and
 * resolve it (the reply is e-mailed to the unit). Settings: each step's question, reason ticks and on / off, the
 * sub-categories of the ticket form and how long a mail's link works.
 */
@Component({
  selector: 'zed-admin-feedback',
  imports: [FormsModule, SideDrawer, TextPipe, IndianTimePipe, ComplaintAboutPicker],
  templateUrl: './admin-feedback.html',
  styleUrl: './admin-feedback.scss',
})
export class AdminFeedbackPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly exporter = inject(TableExport);

  protected readonly steps = STEPS;
  protected readonly categories = CATEGORIES;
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
    STEPS.map((s) => {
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

  // ----- tickets
  protected readonly tickets = signal<TicketListRow[]>([]);
  protected readonly owners = signal<OwnerRow[]>([]);
  protected readonly ticketStatus = signal('');
  protected readonly tCategory = signal('');
  protected readonly ticketSearch = signal('');
  protected readonly shownTickets = computed(() => {
    const status = this.ticketStatus();
    const category = this.tCategory();
    const q = this.ticketSearch().trim().toLowerCase();
    return this.tickets().filter((k) => (!status || k.status === status) && (!category || k.category === category)
      && (!q || [k.ticketNo, k.zedId, k.unitName, k.subject, k.ownerName].some((v) => (v ?? '').toLowerCase().includes(q))));
  });
  protected readonly openTicket = signal<TicketDetail | null>(null);
  protected readonly ticketError = signal('');
  protected ownerPick = '';
  protected replyText = '';
  protected replyStatus = 'InProgress';

  // ----- settings
  protected readonly settings = signal<SettingsResponse | null>(null);
  protected readonly editStep = signal<StepRow | null>(null);
  protected stepEnabled = true;
  protected stepQuestion = '';
  protected stepReasons = '';
  protected readonly editCategory = signal<CategoryRow | 'new' | null>(null);
  protected catCategory = 'Feedback';
  protected catName = '';
  protected catEnabled = true;
  protected catOrder = 0;
  protected linkDays = 30;
  protected readonly drawerError = signal('');

  ngOnInit(): void {
    void this.loadResponses();
    this.http.get<OptionsResponse>('/api/staff/feedback/responses/options').subscribe({ next: (o) => this.options.set(o), error: () => undefined });
  }

  protected show(tab: Tab): void {
    this.tab.set(tab);
    this.error.set('');
    this.success.set('');
    if (tab === 'tickets' && !this.tickets().length) void this.loadTickets();
    if (tab === 'settings' && !this.settings()) void this.loadSettings();
  }

  // ------------------------------------------------------------------ responses

  protected async loadResponses(): Promise<void> {
    let params = new HttpParams();
    const set = (k: string, v: string) => { if (v) params = params.set(k, v); };
    set('step', this.fStep); set('stars', this.fStars); set('status', this.fStatus); set('from', this.fFrom); set('to', this.fTo);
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
    if (r.stepKey === 'milestone') return t('staff.feedback.about.milestone', 'Milestone {n} {level}', { n: r.milestone ?? '', level });
    if (r.stepKey === 'incentive') return r.topic ?? r.schemeCode ?? level;
    return level;
  }

  protected statusLabel(status: string): string {
    switch (status) {
      case 'Pending': return t('staff.feedback.status.pending', 'Waiting');
      case 'Answered': return t('staff.feedback.status.answered', 'Answered');
      case 'Skipped': return t('staff.feedback.status.skipped', 'Skipped');
      case 'Open': return t('staff.feedback.status.open', 'Open');
      case 'InProgress': return t('staff.feedback.status.inProgress', 'In progress');
      case 'Resolved': return t('staff.feedback.status.resolved', 'Resolved');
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

  protected subjectsOf(r: ResponseRow): { kind: string; name: string }[] {
    return (r.subjects ?? '').split('\n').filter((x) => x).map((line) => {
      const [kind, , id, name] = line.split('|');
      return { kind: this.kindLabel(kind), name: name || id };
    });
  }

  protected reasonsOf(r: ResponseRow): string[] {
    return (r.reasons ?? '').split('\n').filter((x) => x);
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
    const columns = [
      t('staff.feedback.export.date', 'Date'), t('staff.feedback.export.zedId', 'ZED ID'), t('staff.feedback.export.unit', 'Unit'),
      t('staff.feedback.export.state', 'State'), t('staff.feedback.export.step', 'Step'), t('staff.feedback.export.about', 'About'),
      t('staff.feedback.export.status', 'Status'), t('staff.feedback.export.stars', 'Stars'), t('staff.feedback.export.reasons', 'Reasons'),
      t('staff.feedback.export.comment', 'Comment'), t('staff.feedback.export.channel', 'Channel'), t('staff.feedback.export.answeredOn', 'Answered on'),
      t('staff.feedback.export.subjects', 'About whom'),
    ];
    const rows = this.rows().map((r) => [
      indianTime(r.createdOn, 'dd-MM-yyyy HH:mm'), r.zedId, r.unitName, r.stateName, this.stepLabel(r.stepKey), this.about(r), this.statusLabel(r.status),
      r.stars, this.reasonsOf(r).join('; '), r.comment, this.channelLabel(r.channel), indianTime(r.answeredOn, 'dd-MM-yyyy HH:mm'),
      this.subjectsOf(r).map((s) => `${s.kind}: ${s.name}`).join('; '),
    ]);
    try {
      await this.exporter.xlsx('Feedback responses', [{ name: t('staff.feedback.export.sheet', 'Responses'), columns, rows }]);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  // ------------------------------------------------------------------ tickets

  protected async loadTickets(): Promise<void> {
    try {
      this.tickets.set(await firstValueFrom(this.http.get<TicketListRow[]>('/api/staff/feedback/tickets')));
      if (!this.owners().length) this.owners.set(await firstValueFrom(this.http.get<OwnerRow[]>('/api/staff/feedback/owners')));
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  protected categoryLabel(category: string): string {
    switch (category) {
      case 'Feedback': return t('staff.feedback.category.feedback', 'Feedback');
      case 'Suggestion': return t('staff.feedback.category.suggestion', 'Suggestion');
      case 'Complaint': return t('staff.feedback.category.complaint', 'Complaint');
      default: return category;
    }
  }

  protected async open(k: TicketListRow): Promise<void> {
    this.ticketError.set('');
    try {
      const d = await firstValueFrom(this.http.get<TicketDetail>(`/api/staff/feedback/tickets/${k.id}`));
      this.ownerPick = d.ticket.ownerUserId ?? '';
      this.replyText = '';
      this.replyStatus = d.ticket.status === 'Resolved' ? 'Resolved' : 'InProgress';
      this.openTicket.set(d);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  protected async assign(): Promise<void> {
    const d = this.openTicket();
    if (!d) return;
    await this.ticketAction(() => firstValueFrom(this.http.post<MessageResponse>(`/api/staff/feedback/tickets/${d.ticket.id}/owner`, { ownerUserId: this.ownerPick })));
  }

  protected async update(): Promise<void> {
    const d = this.openTicket();
    if (!d) return;
    await this.ticketAction(() => firstValueFrom(this.http.post<MessageResponse>(`/api/staff/feedback/tickets/${d.ticket.id}/update`, { status: this.replyStatus, reply: this.replyText })));
  }

  private async ticketAction(call: () => Promise<MessageResponse>): Promise<void> {
    const d = this.openTicket();
    if (!d) return;
    this.busy.set(true);
    this.ticketError.set('');
    try {
      const r = await call();
      this.success.set(r.message);
      await this.loadTickets();
      const row = this.tickets().find((x) => x.id === d.ticket.id);
      if (row) await this.open(row);
    } catch (e) {
      this.ticketError.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  protected async attachment(d: TicketDetail): Promise<void> {
    try {
      await this.exporter.file(`/api/staff/feedback/tickets/${d.ticket.id}/attachment`, d.ticket.attachmentName ?? 'attachment');
    } catch (e) {
      this.ticketError.set(apiErrorMessage(e));
    }
  }

  protected ownerLabel(o: OwnerRow): string {
    return o.userName ? `${o.userName} (${o.userId})` : o.userId;
  }

  // ------------------------------------------------------------------ settings

  protected async loadSettings(): Promise<void> {
    try {
      const s = await firstValueFrom(this.http.get<SettingsResponse>('/api/staff/feedback/settings'));
      this.settings.set(s);
      this.linkDays = s.linkDays;
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  protected reasonCount(s: StepRow): number {
    return (s.reasons ?? '').split('\n').filter((x) => x.trim()).length;
  }

  protected startStep(s: StepRow): void {
    this.drawerError.set('');
    this.stepEnabled = s.enabled;
    this.stepQuestion = s.question;
    this.stepReasons = s.reasons ?? '';
    this.editStep.set(s);
  }

  protected async saveStep(): Promise<void> {
    const s = this.editStep();
    if (!s) return;
    const reasons = this.stepReasons.split('\n').map((x) => x.trim()).filter((x) => x);
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>(`/api/staff/feedback/settings/steps/${s.stepKey}`,
      { enabled: this.stepEnabled, question: this.stepQuestion, reasons })), () => this.editStep.set(null));
  }

  protected async toggleStep(s: StepRow): Promise<void> {
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>(`/api/staff/feedback/settings/steps/${s.stepKey}`,
      { enabled: !s.enabled, question: s.question, reasons: (s.reasons ?? '').split('\n').filter((x) => x.trim()) })));
  }

  protected categoriesOf(category: string): CategoryRow[] {
    return (this.settings()?.categories ?? []).filter((c) => c.category === category);
  }

  protected startCategory(c: CategoryRow | null, category = 'Feedback'): void {
    this.drawerError.set('');
    this.catCategory = c?.category ?? category;
    this.catName = c?.name ?? '';
    this.catEnabled = c?.enabled ?? true;
    this.catOrder = c?.sortOrder ?? (this.categoriesOf(category).length + 1);
    this.editCategory.set(c ?? 'new');
  }

  protected async saveCategory(): Promise<void> {
    const c = this.editCategory();
    if (!c) return;
    const body = { category: this.catCategory, name: this.catName, enabled: this.catEnabled, sortOrder: Number(this.catOrder) || 0 };
    const url = c === 'new' ? '/api/staff/feedback/settings/categories' : `/api/staff/feedback/settings/categories/${c.id}`;
    await this.settingsAction(() => firstValueFrom(this.http.post<MessageResponse>(url, body)), () => this.editCategory.set(null));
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
    } catch (e) {
      if (this.editStep() || this.editCategory()) this.drawerError.set(apiErrorMessage(e));
      else this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}

function avg(list: { stars: number | null }[]): number {
  const s = list.filter((r) => r.stars !== null);
  return s.length ? Math.round((s.reduce((a, r) => a + (r.stars ?? 0), 0) / s.length) * 10) / 10 : 0;
}
