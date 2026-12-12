import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { TableExport } from '../table-export';
import { MisEntry, MisHistory, MisNote, MisOption, fyLabel, misAmount, misMonths, monthLabel, monthValue } from './mis.api';
import { MisUi } from './mis-ui';

/** The indicator the panel is for. */
export interface MisEntriesTarget { indicatorId: number; name: string; kind: string; unit: string; targetScope: string; ownerName?: string | null }

/** The proof's allowed types and size (MisWrites.ProofTypes, ProofMaxBytes). */
const PROOF_TYPES = /\.(pdf|jpe?g|png)$/i;
const PROOF_MAX = 5 * 1024 * 1024;

/**
 * 2026-12-03 (approved MIS module): the year's values and notes of one indicator in the right panel. An owner-entered indicator gets
 * the achieved number per month (and per state for a state target), with a remark and an optional proof (PDF, JPG or PNG up to 5 MB);
 * every indicator gets the month's note and action. A frozen month's value cannot be changed. Used by My Targets (the owner, api
 * mis-my) and by MIS Targets (an editor for an owner, api mis-targets: the record shows who entered it).
 */
@Component({
  selector: 'zed-mis-entries-drawer',
  imports: [SideDrawer, TextPipe, FormsModule, DatePipe],
  templateUrl: './mis-entries-drawer.html',
  styleUrl: './mis-entries-drawer.scss',
  hostDirectives: [MisUi],
})
export class MisEntriesDrawer {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private readonly tables = inject(TableExport);

  /** api/staff/mis-my or api/staff/mis-targets. */
  readonly api = input.required<string>();
  readonly indicator = input.required<MisEntriesTarget>();
  readonly fy = input.required<number>();
  /** The financial years that can be picked (none: only {@link fy}). */
  readonly fys = input<number[]>([]);
  readonly states = input<MisOption[]>([]);
  /** Entered by an editor for the owner (the panel says so). */
  readonly onBehalf = input(false);
  readonly closed = output<void>();
  /** A value or a note was saved or removed (the page reloads its figures). */
  readonly changed = output<void>();

  /** The financial year shown. */
  protected readonly year = signal(0);
  protected readonly fyText = fyLabel;
  protected readonly history = signal<MisHistory | null>(null);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  protected readonly amount = misAmount;
  protected readonly month = monthLabel;

  protected entry = { month: '', state: '', achieved: null as number | null, remark: '' };
  protected proof: File | null = null;
  protected note = { month: '', note: '', action: '' };

  protected readonly owner = computed(() => this.indicator().kind === 'Owner');
  protected readonly perState = computed(() => this.indicator().targetScope === 'State');
  /** The year's months up to the current one (a later month cannot be entered yet). */
  protected readonly months = computed(() => {
    const now = new Date();
    const current = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`;
    return misMonths(this.year()).filter((m) => m.value <= current);
  });
  protected readonly frozen = computed(() => new Set((this.history()?.frozenMonths ?? []).map(monthValue)));
  protected readonly subtitle = computed(() => {
    const parts: string[] = [];
    if (this.indicator().ownerName) parts.push(t('staff.mis.entries.ownerSubtitle', 'Owner: {name}', { name: this.indicator().ownerName }));
    return parts.join(' · ');
  });

  constructor() {
    effect(() => this.year.set(this.fy()));
    effect(() => {
      const year = this.year();
      if (year) void this.load(this.api(), this.indicator().indicatorId, year);
    });
  }

  private async load(api: string, id: number, fy: number): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.history.set(await firstValueFrom(this.http.get<MisHistory>(`${api}/entries/${id}`, { params: { fy: String(fy) } })));
      // The latest month of the year shown (kept while it is one of its months).
      const months = this.months().map((m) => m.value);
      const last = months.at(-1) ?? '';
      if (!months.includes(this.entry.month)) this.entry.month = last;
      if (!months.includes(this.note.month)) this.note.month = last;
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected stateName(code: string): string {
    return code ? (this.states().find((s) => s.code === code)?.name ?? code) : t('staff.mis.entries.allIndia', 'All India');
  }

  protected by(e: MisEntry | MisNote): string {
    const who = e.enteredByName || e.enteredBy;
    return e.onBehalf ? t('staff.mis.notes.byOnBehalf', 'by {who}, for the owner', { who }) : t('staff.mis.notes.by', 'by {who}', { who });
  }

  protected pickProof(input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    this.error.set('');
    if (file && (!PROOF_TYPES.test(file.name) || file.size > PROOF_MAX)) {
      this.error.set(t('staff.mis.entries.proofInvalid', 'The proof must be a PDF, JPG or PNG file of at most 5 MB.'));
      input.value = '';
      this.proof = null;
      return;
    }
    this.proof = file;
  }

  /** Fills the value form with a saved value (to change it). */
  protected editEntry(e: MisEntry): void {
    this.entry = { month: monthValue(e.monthStart), state: e.stateCode, achieved: e.achieved, remark: e.remark ?? '' };
    this.proof = null;
  }

  protected editNote(n: MisNote): void {
    this.note = { month: monthValue(n.monthStart), note: n.note, action: n.action ?? '' };
  }

  protected async saveEntry(): Promise<void> {
    const e = this.entry;
    if (e.achieved === null || e.achieved === undefined || (e.achieved as unknown) === '') {
      this.error.set(t('staff.mis.entries.achievedRequired', 'Please enter the achieved number.'));
      return;
    }
    const form = new FormData();
    form.append('month', e.month);
    form.append('stateCode', this.perState() ? e.state : '');
    form.append('achieved', String(e.achieved));
    form.append('remark', e.remark.trim());
    if (this.proof) form.append('proof', this.proof, this.proof.name);
    await this.run(() => this.http.put<MessageResponse>(`${this.api()}/entries/${this.indicator().indicatorId}`, form), () => {
      this.entry = { ...this.entry, achieved: null, remark: '' };
      this.proof = null;
    });
  }

  protected async removeEntry(e: MisEntry): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.mis.entries.removeTitle', 'Remove This Value?'),
      message: t('staff.mis.entries.removeMessage', 'The value of {month} is removed (its proof too).', { month: monthLabel(e.monthStart) }),
      confirmLabel: t('staff.mis.entries.removeButton', 'Remove'), danger: true,
    }))) return;
    await this.run(() => this.http.delete<MessageResponse>(`${this.api()}/entries/${this.indicator().indicatorId}`,
      { params: { month: monthValue(e.monthStart), state: e.stateCode } }));
  }

  protected async saveNote(): Promise<void> {
    const n = this.note;
    await this.run(() => this.http.put<MessageResponse>(`${this.api()}/notes/${this.indicator().indicatorId}`,
      { month: n.month, note: n.note.trim(), action: n.action.trim() || null }), () => (this.note = { ...this.note, note: '', action: '' }));
  }

  protected async openProof(e: MisEntry): Promise<void> {
    try {
      await this.tables.file(`${this.api()}/proof/${e.entryId}`, e.proofName ?? 'proof');
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  private async run(call: () => Observable<MessageResponse>, after?: () => void): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(call());
      this.success.set(r?.message ?? '');
      after?.();
      this.changed.emit();
      await this.load(this.api(), this.indicator().indicatorId, this.year());
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
