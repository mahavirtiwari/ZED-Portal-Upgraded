import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ALL_PORTALS, AdminPortal, PortalSwitchComponent } from '../admin-portal';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmAsk, ConfirmDialog } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';
import { TatAcceptanceCard } from './tat-acceptance';
import { TatBandsCard } from './tat-bands';
import { TatOverdueMailCard } from './tat-overdue-mail';
import { caseStatusName } from '../case-status';

export const TAT_API = '/api/staff/settings/tat';
/** 2026-12-03 (approved TAT dashboard): the incentive statuses' TAT per scheme, set by the Admin (IncentiveTatController). */
export const INCENTIVE_TAT_API = '/api/staff/incentives-tat';

export interface TatStatus { code: string; name: string; track: string | null; final: boolean; systemText: string | null }
export interface TatPoint { code: string; name: string; kind: 'status' | 'milestone'; track: string | null }
export interface TatRelation { id: number; name: string; certification: string | null; fromStatus: string; toStatus: string; days: number; isActive: boolean; sortOrder: number }
export interface TatSuggestion { name: string; fromStatus: string; toStatus: string; days: number; added: boolean }

/** GET api/staff/settings/tat (Zed.Portal TatController). */
export interface TatResponse {
  module: string;
  /** flow: main's level flow (2026-12-08, STATUS-NAMESv2), by which its statuses are named. */
  levels: { code: string; name: string; flow?: string | null }[];
  statuses: TatStatus[];
  points: TatPoint[];
  /** level → status → days. */
  days: Record<string, Record<string, number>>;
  relations: TatRelation[];
  suggestions: TatSuggestion[];
}

/** The switch's names for the modules each portal's TAT is for. */
export function tatModules(): Partial<Record<AdminPortal, string>> {
  return {
    main: t('staff.tat.module.main', 'Certification'),
    consultancy: t('staff.tat.module.consultancy', 'Handholding'),
    surveillance: t('staff.tat.module.surveillance', 'Surveillance'),
  };
}

interface Editing { id: number | null; name: string; certification: string; fromStatus: string; toStatus: string; days: number | null; isActive: boolean }

type Ask = { kind: 'delete'; relation: TatRelation } | { kind: 'suggested' } | { kind: 'discard'; level: string };

/**
 * Administration → TAT (Turnaround Time), 2026-11-18 (the user's decisions "TAT and monitoring"): for the module of the
 * portal chosen on the switch (Certification, Handholding, Surveillance), the days a case may stay in each status, per
 * certification level (blank = no TAT), and the relations "from → to in N days" the Admin names (per level or all levels).
 * The monitoring pages decide from these which case is delayed. "Add suggested relations" adds the examples on a click only.
 * 2026-12-09 redesign: the levels as a list on the left (statuses with a TAT and their days), the statuses as a numbered flow with a
 * bar per status, the level's totals on top, the days checked as typed, one save bar with the unsaved changes (switching level asks
 * first), the relations as "from → N days → to" and the relation's form in the side panel.
 */
@Component({
  selector: 'zed-staff-tat',
  imports: [FormsModule, RouterLink, PortalSwitchComponent, PageHead, ConfirmDialog, SideDrawer, TextPipe, TatAcceptanceCard, TatBandsCard, TatOverdueMailCard],
  templateUrl: './tat.html',
  styleUrl: './tat.scss',
})
export class TatPage {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  /** 2026-12-03: the Admin's Incentive TAT (route data `tat: 'incentives'`): schemes for levels, no portal switch. */
  protected readonly incentives = inject(ActivatedRoute, { optional: true })?.snapshot?.data?.['tat'] === 'incentives';
  private readonly api = this.incentives ? INCENTIVE_TAT_API : TAT_API;
  protected readonly portals = ALL_PORTALS;
  protected readonly modules = computed(() => tatModules());

  protected readonly data = signal<TatResponse | null>(null);
  protected readonly level = signal('');
  /** The chosen level's days as edited (status → days). */
  protected readonly draft = signal<Record<string, number | null>>({});
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly modalError = signal('');
  protected readonly editing = signal<Editing | null>(null);
  protected readonly ask = signal<Ask | null>(null);

  /** The levels (schemes) with how many statuses have days and their sum (the level shown: as edited). */
  protected readonly levelList = computed(() => {
    const d = this.data();
    return (d?.levels ?? []).map((l) => {
      const days = l.code === this.level() ? this.draft() : (d?.days[l.code] ?? {});
      const values = Object.values(days).filter((n): n is number => typeof n === 'number' && n > 0);
      return { code: l.code, name: l.name, set: values.length, days: values.reduce((a, b) => a + b, 0) };
    });
  });

  /** The level shown, as edited: statuses with a TAT, the sum of their days (and per stage), the active relations, the longest status. */
  protected readonly summary = computed(() => {
    const d = this.data();
    const draft = this.draft();
    const open = (d?.statuses ?? []).filter((s) => !s.final);
    const valid = (code: string) => { const n = draft[code]; return typeof n === 'number' && Number.isInteger(n) && n >= 1 && n <= 365 ? n : 0; };
    const timed = open.filter((s) => valid(s.code) > 0);
    const byTrack = (track: string) => timed.filter((s) => s.track === track).reduce((n, s) => n + valid(s.code), 0);
    const tracks = [
      { key: 'desktop', label: t('staff.tat.days.chip.desktop', 'Desktop'), days: byTrack('desktop') },
      { key: 'site', label: t('staff.tat.days.chip.site', 'Site'), days: byTrack('site') },
    ].filter((g) => g.days > 0);
    const longest = timed.reduce<TatStatus | null>((m, s) => (!m || valid(s.code) > valid(m.code) ? s : m), null);
    return {
      open: open.length, set: timed.length, total: timed.reduce((n, s) => n + valid(s.code), 0), tracks,
      relations: (d?.relations ?? []).filter((r) => r.isActive && (!r.certification || r.certification === this.level())).length,
      longest: longest ? { name: this.statusName(longest), days: valid(longest.code) } : null,
    };
  });

  /** How many statuses differ from the saved days. */
  protected readonly changes = computed(() => {
    const saved = this.data()?.days[this.level()] ?? {};
    const draft = this.draft();
    return (this.data()?.statuses ?? []).filter((s) => !s.final && (saved[s.code] ?? null) !== (draft[s.code] ?? null)).length;
  });

  protected readonly anyInvalid = computed(() => (this.data()?.statuses ?? []).some((s) => !s.final && this.invalid(s.code)));
  private readonly maxDays = computed(() => Math.max(1, ...Object.values(this.draft()).filter((n): n is number => typeof n === 'number' && Number.isFinite(n) && n <= 365)));
  protected readonly missing = computed(() => (this.data()?.suggestions ?? []).filter((s) => !s.added));
  /** A relation cannot start from a final status. */
  protected readonly startPoints = computed(() => {
    const finals = new Set((this.data()?.statuses ?? []).filter((s) => s.final).map((s) => s.code));
    return (this.data()?.points ?? []).filter((p) => !finals.has(p.code));
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<TatResponse>(this.api));
      this.data.set(d);
      if (!d.levels.some((l) => l.code === this.level())) this.level.set(d.levels[0]?.code ?? '');
      this.resetDraft();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected resetDraft(): void {
    this.draft.set({ ...(this.data()?.days[this.level()] ?? {}) });
    this.dirty.set(false);
  }

  protected pickLevel(code: string): void {
    if (code === this.level()) return;
    if (this.dirty() && this.changes()) {
      this.ask.set({ kind: 'discard', level: code });
      return;
    }
    this.level.set(code);
    this.resetDraft();
  }

  /** A typed value that is not a whole number of 1 to 365 days (blank is fine: no TAT). */
  protected invalid(code: string): boolean {
    const n = this.draft()[code];
    return n !== null && n !== undefined && !(Number.isInteger(n) && n >= 1 && n <= 365);
  }

  protected barWidth(code: string): number {
    const n = this.draft()[code];
    return typeof n === 'number' && !this.invalid(code) ? (100 * n) / this.maxDays() : 0;
  }

  protected levelWord(): string {
    return this.incentives ? t('staff.tat.incentives.scheme', 'Scheme') : t('staff.tat.filter.level', 'Level');
  }

  protected setDays(code: string, value: unknown): void {
    const n = value === null || value === '' || value === undefined ? null : Number(value);
    this.draft.update((d) => ({ ...d, [code]: n }));
    this.dirty.set(true);
  }

  protected async saveDays(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const draft = this.draft();
    const bad = d.statuses.find((s) => !s.final && draft[s.code] !== null && draft[s.code] !== undefined && !(Number.isInteger(draft[s.code]) && draft[s.code]! >= 1 && draft[s.code]! <= 365));
    if (bad) {
      this.toast.error(t('staff.tat.toast.daysTitle', 'Days allowed'), t('staff.tat.toast.daysRange', '{status}: enter 1 to 365 days, or leave it blank.', { status: bad.name }));
      return;
    }
    const days = d.statuses.filter((s) => !s.final).map((s) => ({ status: s.code, days: draft[s.code] ?? null }));
    await this.run(this.http.put<MessageResponse>(`${this.api}/days/${encodeURIComponent(this.level())}`, { days }), t('staff.tat.toast.tat', 'TAT'));
  }

  protected add(): void {
    this.modalError.set('');
    this.editing.set({ id: null, name: '', certification: '', fromStatus: '', toStatus: '', days: null, isActive: true });
  }

  protected edit(r: TatRelation): void {
    this.modalError.set('');
    this.editing.set({ id: r.id, name: r.name, certification: r.certification ?? '', fromStatus: r.fromStatus, toStatus: r.toStatus, days: r.days, isActive: r.isActive });
  }

  /** Null when the relation can be sent; else what to fix (the API checks again). */
  static problem(e: Editing): string | null {
    if (!e.name.trim()) return t('staff.tat.dialog.error.name', "Please enter the relation's name.");
    if (!e.fromStatus) return t('staff.tat.dialog.error.from', 'Please choose the status the relation starts from.');
    if (!e.toStatus) return t('staff.tat.dialog.error.to', 'Please choose the status the relation ends at.');
    if (e.fromStatus === e.toStatus) return t('staff.tat.dialog.error.same', 'The relation must end at another status.');
    if (!(Number.isInteger(Number(e.days)) && Number(e.days) >= 1 && Number(e.days) <= 999)) return t('staff.tat.dialog.error.days', 'Days must be 1 to 999.');
    return null;
  }

  protected async save(e: Editing): Promise<void> {
    const p = TatPage.problem(e);
    if (p) {
      this.modalError.set(p);
      return;
    }
    const body = { name: e.name.trim(), certification: e.certification || null, fromStatus: e.fromStatus, toStatus: e.toStatus, days: Number(e.days), isActive: e.isActive };
    const call = e.id ? this.http.put<MessageResponse>(`${this.api}/relations/${e.id}`, body) : this.http.post<MessageResponse>(`${this.api}/relations`, body);
    if (await this.run(call, t('staff.tat.toast.relation', 'Relation'), true)) this.editing.set(null);
  }

  protected async toggle(r: TatRelation): Promise<void> {
    const body = { name: r.name, certification: r.certification, fromStatus: r.fromStatus, toStatus: r.toStatus, days: r.days, isActive: !r.isActive };
    await this.run(this.http.put<MessageResponse>(`${this.api}/relations/${r.id}`, body), t('staff.tat.toast.relation', 'Relation'));
  }

  protected confirmAsk(a: Ask): ConfirmAsk {
    if (a.kind === 'discard') {
      return {
        title: t('staff.tat.discardDialog.title', 'Discard unsaved changes?'),
        message: t('staff.tat.discardDialog.message', 'The days you changed for {level} are not saved yet. Show {next} without saving them?', { level: this.levelLabel(this.level()), next: this.levelLabel(a.level) }),
        confirmLabel: t('staff.tat.discardDialog.confirmButton', 'Discard'), danger: true,
      };
    }
    if (a.kind === 'delete') {
      return {
        title: t('staff.tat.deleteDialog.title', 'Delete Relation'),
        message: t('staff.tat.deleteDialog.message', 'Delete "{name}"? The monitoring pages stop using it.', { name: a.relation.name }),
        confirmLabel: t('staff.tat.deleteDialog.confirmButton', 'Delete'), danger: true,
      };
    }
    return {
      title: t('staff.tat.suggestedDialog.title', 'Add Suggested Relations'), confirmLabel: t('staff.tat.suggestedDialog.confirmButton', 'Add'), icon: 'info',
      message: t('staff.tat.suggestedDialog.message', 'These relations will be added for all levels (you can change or delete them afterwards):'),
      points: this.missing().map((s) => {
        const values = { name: s.name, from: this.pointName(s.fromStatus), to: this.pointName(s.toStatus), days: s.days };
        return s.days === 1 ? t('staff.tat.suggestedDialog.pointDay', '{name}: {from} → {to}, {days} day', values)
          : t('staff.tat.suggestedDialog.pointDays', '{name}: {from} → {to}, {days} days', values);
      }),
    };
  }

  protected closeAsk(): void {
    this.ask.set(null);
    this.modalError.set('');
  }

  protected async confirm(a: Ask): Promise<void> {
    if (a.kind === 'discard') {
      this.ask.set(null);
      this.level.set(a.level);
      this.resetDraft();
      return;
    }
    const call = a.kind === 'delete'
      ? this.http.delete<MessageResponse>(`${this.api}/relations/${a.relation.id}`)
      : this.http.post<MessageResponse>(`${this.api}/relations/suggested`, null);
    if (await this.run(call, t('staff.tat.toast.relations', 'Relations'), true)) this.ask.set(null);
  }

  private async run(call: Observable<MessageResponse>, title: string, inModal = false): Promise<boolean> {
    this.busy.set(true);
    this.modalError.set('');
    try {
      const res = await firstValueFrom(call);
      this.toast.success(title, res?.message);
    } catch (err) {
      if (inModal) this.modalError.set(apiErrorMessage(err));
      else this.toast.error(title, apiErrorMessage(err));
      this.busy.set(false);
      return false;
    }
    this.busy.set(false);
    await this.load();
    return true;
  }

  /** A status's name for the level shown: main names it by the level's flow (case-status.ts), else as the API sends it. */
  protected statusName(s: TatStatus): string {
    const flow = this.data()?.levels.find((l) => l.code === this.level())?.flow;
    return flow && /^\d+$/.test(s.code) ? caseStatusName(Number(s.code), flow) : s.name;
  }

  protected pointName(code: string): string {
    return this.data()?.points.find((p) => p.code === code)?.name ?? code;
  }

  protected levelLabel(code: string | null): string {
    return code ? (this.data()?.levels.find((l) => l.code === code)?.name ?? code) : this.allLevelsText();
  }

  protected allLevelsText(): string {
    return this.incentives ? t('staff.tat.incentives.allSchemes', 'All schemes') : t('staff.tat.allLevels.label', 'All levels');
  }
}
