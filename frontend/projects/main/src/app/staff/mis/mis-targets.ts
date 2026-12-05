import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { staffCrumbs } from '../staff-crumbs';
import { MisCardsAdmin } from './mis-cards-admin';
import { MisEntriesDrawer, MisEntriesTarget } from './mis-entries-drawer';
import { MisOwnerLinks } from './mis-owner-links';
import { MisTargetsDrawer } from './mis-targets-drawer';
import { MisUploadDrawer } from './mis-upload-drawer';
import { MIS_TARGETS_API, MisOption, kindText, monthLabel, scopeText, unitText } from './mis.api';

export interface MisGoal { goalId: number; code: string; name: string; sortOrder: number; isActive: boolean }
export interface MisIndicator {
  indicatorId: number; goalId: number; code: string; name: string; kind: string; measure: string | null; unit: string; targetScope: string;
  ownerId: number | null; ownerName: string | null; greenAt: number; amberAt: number; sortOrder: number; isActive: boolean;
}
export interface MisOwner { ownerId: number; userId: string | null; name: string; designation: string | null; email: string | null; mobileNo: string | null; isActive: boolean; indicators: number }

/** GET api/staff/mis-targets (MisTargetsController.PageResponse). */
export interface MisTargetsResponse {
  goals: MisGoal[];
  indicators: MisIndicator[];
  owners: MisOwner[];
  measures: { code: string; name: string; unit: string; counts: string }[];
  users: { userId: string; userName: string | null; roleId: number; email: string | null; mobileNo: string | null }[];
  states: MisOption[];
  settings: { monthlyMail: boolean; freezeDay: number };
  snapshots: { monthStart: string; frozenOn: string; frozenBy: string; mailedOn: string | null }[];
  freezableMonths: string[];
  fys: number[];
  currentFy: number;
  isAdmin: boolean;
}

type Tab = 'indicators' | 'cards' | 'goals' | 'owners' | 'snapshots';

interface GoalForm { kind: 'goal'; id: number | null; code: string; name: string; sortOrder: number; isActive: boolean }
interface IndicatorForm {
  kind: 'indicator'; id: number | null; goalId: number | null; code: string; name: string; indicatorKind: string; measure: string; unit: string;
  targetScope: string; ownerId: number | null; greenAt: number; amberAt: number; sortOrder: number; isActive: boolean;
}
interface OwnerForm { kind: 'owner'; id: number | null; hasLogin: boolean; userId: string; name: string; designation: string; email: string; mobileNo: string; isActive: boolean }
type EditForm = GoalForm | IndicatorForm | OwnerForm;

/**
 * 2026-12-03 (approved MIS module): Admin → MIS Targets (and a login given "Edit targets"). The goals and their indicators, each
 * counted by the portal (a named measure across the main, consultancy and surveillance databases) or entered by its owner; per
 * indicator its target per financial year (national or per state, for the year or by quarter or month), its owner and its RAG
 * limits. The owners: a portal login (it gets My Targets) or a person without one (name, designation, e-mail, mobile: the monthly
 * mail; an editor enters its values here, the record shows who). 2026-12-05 (migration 0140): the programme cards, the monthly
 * Excel upload of the owners' values and the owners' monthly e-mail links (in the snapshot tab). The Admin also switches the monthly mail on or off, sets the day the
 * job freezes the previous month and can freeze a past month that has no snapshot. Every form opens in the right panel.
 */
@Component({
  selector: 'zed-mis-targets',
  imports: [PageHead, TextPipe, FormsModule, RouterLink, DatePipe, SideDrawer, MisTargetsDrawer, MisEntriesDrawer, MisCardsAdmin, MisOwnerLinks, MisUploadDrawer],
  templateUrl: './mis-targets.html',
  styleUrl: './mis-targets.scss',
})
export class MisTargetsPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.mis.targets.crumb', 'MIS Targets') }));
  protected readonly data = signal<MisTargetsResponse | null>(null);
  protected readonly tab = signal<Tab>('indicators');
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly formError = signal('');
  protected readonly editing = signal<EditForm | null>(null);
  protected readonly targetsOf = signal<MisIndicator | null>(null);
  protected readonly entriesOf = signal<MisEntriesTarget | null>(null);
  /** 2026-12-05 (0140): the monthly Excel upload's panel. */
  protected readonly uploading = signal(false);
  protected settings = { monthlyMail: false, freezeDay: 1 };
  protected freezeMonth = '';

  protected readonly api = MIS_TARGETS_API;
  protected readonly kindText = kindText;
  protected readonly scopeText = scopeText;
  protected readonly unitText = unitText;
  protected readonly monthLabel = monthLabel;

  protected readonly tabs = computed(() => [
    { key: 'indicators' as Tab, label: t('staff.mis.targets.tab.indicators', 'Indicators') },
    { key: 'cards' as Tab, label: t('staff.mis.dashboard.tab.cards', 'Programme cards') },
    { key: 'goals' as Tab, label: t('staff.mis.targets.tab.goals', 'Goals') },
    { key: 'owners' as Tab, label: t('staff.mis.targets.tab.owners', 'Owners') },
    { key: 'snapshots' as Tab, label: t('staff.mis.targets.tab.snapshots', 'Monthly snapshot and mail') },
  ]);

  /** The indicators under their goals (the goals' order). */
  protected readonly byGoal = computed(() => {
    const d = this.data();
    if (!d) return [];
    return [...d.goals].sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)).map((g) => ({
      goal: g,
      indicators: d.indicators.filter((i) => i.goalId === g.goalId).sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
    }));
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<MisTargetsResponse>(MIS_TARGETS_API));
      this.data.set(d);
      this.settings = { ...d.settings };
      this.freezeMonth = d.freezableMonths[0] ?? '';
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected measureName(code: string | null): string {
    return this.data()?.measures.find((m) => m.code === code)?.name ?? code ?? '';
  }

  protected measureCounts(code: string): string {
    return this.data()?.measures.find((m) => m.code === code)?.counts ?? '';
  }

  protected userLabel(u: { userId: string; userName: string | null }): string {
    return u.userName ? `${u.userName} (${u.userId})` : u.userId;
  }

  // ------------------------------------------------------------------ the forms

  protected addGoal(): void {
    this.open({ kind: 'goal', id: null, code: '', name: '', sortOrder: (this.data()?.goals.length ?? 0) + 1, isActive: true });
  }

  protected editGoal(g: MisGoal): void {
    this.open({ kind: 'goal', id: g.goalId, code: g.code, name: g.name, sortOrder: g.sortOrder, isActive: g.isActive });
  }

  protected addIndicator(goalId: number | null = null): void {
    this.open({
      kind: 'indicator', id: null, goalId: goalId ?? this.data()?.goals[0]?.goalId ?? null, code: '', name: '', indicatorKind: 'System', measure: '', unit: 'Count',
      targetScope: 'National', ownerId: null, greenAt: 100, amberAt: 80, sortOrder: 1, isActive: true,
    });
  }

  protected editIndicator(i: MisIndicator): void {
    this.open({
      kind: 'indicator', id: i.indicatorId, goalId: i.goalId, code: i.code, name: i.name, indicatorKind: i.kind, measure: i.measure ?? '', unit: i.unit,
      targetScope: i.targetScope, ownerId: i.ownerId, greenAt: i.greenAt, amberAt: i.amberAt, sortOrder: i.sortOrder, isActive: i.isActive,
    });
  }

  protected addOwner(): void {
    this.open({ kind: 'owner', id: null, hasLogin: false, userId: '', name: '', designation: '', email: '', mobileNo: '', isActive: true });
  }

  protected editOwner(o: MisOwner): void {
    this.open({
      kind: 'owner', id: o.ownerId, hasLogin: !!o.userId, userId: o.userId ?? '', name: o.name, designation: o.designation ?? '', email: o.email ?? '',
      mobileNo: o.mobileNo ?? '', isActive: o.isActive,
    });
  }

  /** A login picked for an owner: its name, e-mail and mobile as the starting values. */
  protected pickUser(f: OwnerForm, userId: string): void {
    f.userId = userId;
    const u = this.data()?.users.find((x) => x.userId === userId);
    if (u) {
      f.name = f.name || u.userName || u.userId;
      f.email = f.email || u.email || '';
      f.mobileNo = f.mobileNo || u.mobileNo || '';
    }
  }

  private open(form: EditForm): void {
    this.formError.set('');
    this.success.set('');
    this.editing.set(form);
  }

  protected editTitle(f: EditForm): string {
    if (f.kind === 'goal') return f.id ? t('staff.mis.targets.form.editGoal', 'Edit goal') : t('staff.mis.targets.form.addGoal', 'Add goal');
    if (f.kind === 'indicator') return f.id ? t('staff.mis.targets.form.editIndicator', 'Edit indicator') : t('staff.mis.targets.form.addIndicator', 'Add indicator');
    return f.id ? t('staff.mis.targets.form.editOwner', 'Edit owner') : t('staff.mis.targets.form.addOwner', 'Add owner');
  }

  protected async saveForm(f: EditForm): Promise<void> {
    let call: () => Observable<MessageResponse>;
    if (f.kind === 'goal') {
      const body = { code: f.code.trim(), name: f.name.trim(), sortOrder: Number(f.sortOrder) || 0, isActive: f.isActive };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/goals/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/goals`, body));
    } else if (f.kind === 'indicator') {
      const system = f.indicatorKind === 'System';
      const body = {
        goalId: f.goalId, code: f.code.trim(), name: f.name.trim(), kind: f.indicatorKind, measure: system ? f.measure : null, unit: system ? null : f.unit,
        targetScope: f.targetScope, ownerId: f.ownerId || null, greenAt: Number(f.greenAt), amberAt: Number(f.amberAt), sortOrder: Number(f.sortOrder) || 0, isActive: f.isActive,
      };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/indicators/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/indicators`, body));
    } else {
      const body = {
        userId: f.hasLogin ? f.userId || null : null, name: f.name.trim(), designation: f.designation.trim() || null, email: f.email.trim() || null,
        mobileNo: f.mobileNo.trim() || null, isActive: f.isActive,
      };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/owners/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/owners`, body));
    }
    this.busy.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(call());
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected openEntries(i: MisIndicator): void {
    this.entriesOf.set({ indicatorId: i.indicatorId, name: i.name, kind: i.kind, unit: i.unit, targetScope: i.targetScope, ownerName: i.ownerName });
  }

  // ------------------------------------------------------------------ the Admin's settings and "Freeze now"

  protected async saveSettings(): Promise<void> {
    const day = Number(this.settings.freezeDay);
    await this.act(() => this.http.put<MessageResponse>(`${MIS_TARGETS_API}/settings`, { monthlyMail: this.settings.monthlyMail, freezeDay: day }));
  }

  protected async freeze(): Promise<void> {
    if (!this.freezeMonth) return;
    const month = monthLabel(this.freezeMonth);
    if (!(await this.confirms.ask({
      title: t('staff.mis.targets.freeze.confirmTitle', 'Freeze {month}?', { month }),
      message: t('staff.mis.targets.freeze.confirmMessage', "{month}'s figures are kept as they are now and its values can no longer be changed. No mail is sent.", { month }),
      confirmLabel: t('staff.mis.targets.freeze.confirmButton', 'Freeze'),
    }))) return;
    await this.act(() => this.http.post<MessageResponse>(`${MIS_TARGETS_API}/freeze`, { month: this.freezeMonth }));
  }

  private async act(call: () => Observable<MessageResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(call());
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
