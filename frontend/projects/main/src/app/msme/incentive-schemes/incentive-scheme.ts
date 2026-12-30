import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { BenefitsView } from '../benefits/benefits';
import { Benefits, BenefitsApi } from '../benefits/benefits.api';
import { AlertDialog, AlertMessage, errorAlert } from '../shared/alert-dialog';
import { FitTable } from '../shared/fit-table';
import { Crumb, PageHead } from '../shared/page-head';
import { StepTracker, TrackerStep } from '../shared/step-tracker';
import { SchemeAccount, inr } from '../schemes/schemes.api';
import {
  ACCOUNT_FIELD, BANK_SECTION, CHEQUE_FIELD, FormAnswers, FormField, FormItem, FormSection, IncentiveSchemesApi, PickEntry, SchemePage,
  claimOf, dateBound, eligibleOf, filesOf, holdText, isFromRegistration, lockedNote,
} from './incentive-schemes.api';
import { SchemeFieldComponent } from './scheme-field';
import { levelName } from '../shared/levels';
import { clausesOf, dayText, itemHeading, keepAmounts, showValue } from './scheme-text';

type StepKind = 'disclaimer' | 'instructions' | 'unit' | 'section' | 'bank' | 'summary';

interface Step {
  kind: StepKind;
  label: string;
  section?: FormSection;
}

/** An item being edited: a plain section (index 0) or an "Add more" item (index = count: a new one). */
interface Editor {
  section: string;
  index: number;
  pick: string | null;
  values: Record<string, string | null>;
}

/** The application's progress (the status tracker after submission). */
const STATUS_STEPS: { key: string; label: () => string }[] = [
  { key: 'Submitted', label: () => t('msme.incentiveScheme.status.submitted', 'Submitted') },
  { key: 'Desktop', label: () => t('msme.incentiveScheme.status.desktop', 'Desktop verification') },
  { key: 'Correction', label: () => t('msme.incentiveScheme.status.correction', 'Correction') },
  { key: 'Qc', label: () => t('msme.incentiveScheme.status.qc', 'Agency QC') },
  { key: 'Approved', label: () => t('msme.incentiveScheme.status.approved', 'Approved') },
  { key: 'Paid', label: () => t('msme.incentiveScheme.status.paid', 'Paid') },
];

/** The first copy field of a section reading another section (its value names the entry copied). */
function linkField(sec: FormSection, key: string): FormField | undefined {
  return sec.fields.find((f) => f.type === 'copy' && (f.copyOf ?? '').startsWith(`${key}.`));
}

/** The current step of the tracker for a status (past the last once paid). */
const STATUS_INDEX: Record<string, number> = {
  Submitted: 1, WithAgency: 1, WithAssessor: 1, Verifying: 1, OnHold: 1, Correction: 2, Qc: 3, Approved: 5, Paid: 6,
};

/**
 * 2026-11-20 (incentive schemes, approved design): the applicant's page of one scheme the Admin defined, in the look of the
 * Financial Assistance page. Steps: the standard blocks the scheme has on (disclaimer, instructions, unit confirmation), the
 * sections (a plain section as one form; an "Add more" section as its saved items and the item being edited), the bank
 * account, then the summary with the declaration. After submission: the status tracker and the history; during a correction
 * round only the answers found not valid are edited ("Submit corrections" by the due date); after a rejection, the reason and
 * "Apply again".
 */
@Component({
  selector: 'zed-msme-incentive-scheme',
  imports: [NgTemplateOutlet, RouterLink, PageHead, StepTracker, AlertDialog, ContentTextComponent, TextPipe, SchemeFieldComponent, BenefitsView, FitTable],
  templateUrl: './incentive-scheme.html',
  // 2026-12-16 (FA flow review): own styles (the old FA page's files no longer shared).
  styleUrls: ['./incentive-scheme.scss', './incentive-scheme-form.scss', './incentive-scheme-review.scss'],
})
export class IncentiveSchemePage {
  private readonly api = inject(IncentiveSchemesApi);

  protected readonly code = inject(ActivatedRoute).snapshot.paramMap.get('code') ?? '';
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly alert = signal<AlertMessage | null>(null);
  protected readonly page = signal<SchemePage | null>(null);
  protected readonly stepIndex = signal(0);
  protected readonly consent = signal(false);
  protected readonly unitConfirmed = signal(false);
  protected readonly declaration = signal(false);
  /** 2026-12-29 (the user, rule 19): the unit's registration day in a sentence ("05 Jan 2026"), '' when unknown or not a limit. */
  protected readonly registeredOn = computed(() => dayText(this.page()?.registeredOn));
  protected readonly editor = signal<Editor | null>(null);
  /** 2026-12-16 (one screen with a side pane): the sections opened once (instructions / unit count as done then). */
  protected readonly seen = signal<ReadonlySet<number>>(new Set([0]));
  /** The bank block passed its checks (it is sent with the submission). */
  protected readonly bankDone = signal(false);
  /** 2026-12-18 (FA end-to-end check): the page was placed on the draft's first open section once (a Refresh keeps the step). */
  private placed = false;
  /** Phones: the side pane's list shown. */
  protected readonly navOpen = signal(false);
  /** The editor's values when opened (unsaved changes are saved before another section opens). */
  private editorStart = '';
  protected readonly cheque = signal<string[]>([]);
  /** Correction round: the items being corrected ("section/index" → values). */
  protected readonly fixes = signal<Record<string, Editor>>({});
  /** 2026-12-13 (code review): the correction items changed here and not saved yet ("section/index"). */
  private readonly unsaved = new Set<string>();
  protected account: SchemeAccount = { accountNo: '', confirmAccountNo: '', ifscCode: '', branchAddress: '', bankName: '' };
  protected readonly chequeField = computed<FormField>(() => ({
    key: CHEQUE_FIELD, label: t('msme.incentiveScheme.bank.chequeLabel', 'Cancelled cheque copy'), type: 'document', required: true, maxFiles: 3,
  }));
  protected readonly bankSection = BANK_SECTION;
  protected readonly inr = inr;
  protected readonly keep = keepAmounts;

  protected readonly scheme = computed(() => this.page()?.scheme ?? null);
  protected readonly app = computed(() => this.page()?.application ?? null);
  protected readonly unit = computed(() => this.page()?.unit ?? {});
  protected readonly title = computed(() => this.scheme()?.card.title || this.scheme()?.name || t('msme.incentiveScheme.title', 'Incentive scheme'));
  /** 2026-12-16 (FA flow review: "75% of the cost" said little): the card's details line, else its highlight. */
  protected readonly subtitle = computed(() => this.scheme()?.card.details || this.scheme()?.card.highlight || '');
  /** 2026-12-16 (FA flow review): the scheme's own disclaimer / instructions as numbered clauses (null: shown as written). */
  protected readonly disclaimerClauses = computed(() => clausesOf(this.scheme()?.disclaimer));
  protected readonly instructionsClauses = computed(() => clausesOf(this.scheme()?.instructions));
  protected readonly heading = itemHeading;

  /** What the page shows: the form, the submitted application, a correction round, a rejection, or why it cannot be applied for. */
  protected readonly mode = computed<'form' | 'status' | 'correction' | 'rejected' | 'closed'>(() => {
    const p = this.page();
    const a = p?.application;
    if (!p) return 'closed';
    if (!a || a.status === 'Draft') return p.canApply ? 'form' : 'closed';
    if (a.status === 'Correction') return 'correction';
    if (a.status === 'Rejected') return 'rejected';
    return 'status';
  });

  protected get crumbs(): Crumb[] {
    return [{ label: t('msme.incentiveScheme.crumb.home', 'Home'), link: '/msme/dashboard' },
      { label: t('msme.incentiveScheme.crumb.incentives', 'Incentives'), link: '/msme/dashboard', fragment: 'incentives' },
      { label: this.title() }];
  }

  protected readonly steps = computed<Step[]>(() => {
    const s = this.scheme();
    if (!s) return [];
    const out: Step[] = [];
    if (s.blocks.disclaimer) out.push({ kind: 'disclaimer', label: t('msme.incentiveScheme.step.disclaimer', 'Disclaimer') });
    if (s.blocks.instructions) out.push({ kind: 'instructions', label: t('msme.incentiveScheme.step.instructions', 'Instructions') });
    out.push({ kind: 'unit', label: t('msme.incentiveScheme.step.unit', 'Your unit') });
    for (const section of s.sections) out.push({ kind: 'section', label: section.title, section });
    if (s.blocks.bankAccount) out.push({ kind: 'bank', label: t('msme.incentiveScheme.step.bank', 'Bank account') });
    out.push({ kind: 'summary', label: t('msme.incentiveScheme.step.summary', 'Review & submit') });
    return out;
  });
  protected readonly step = computed<Step | null>(() => this.steps()[this.stepIndex()] ?? null);
  protected readonly trackerSteps = computed<TrackerStep[]>(() => this.steps().map((s) => ({ label: s.label })));
  protected readonly statusSteps = computed<TrackerStep[]>(() => STATUS_STEPS.map((s) => ({ label: s.label() })));
  protected readonly statusIndex = computed(() => STATUS_INDEX[this.app()?.status ?? ''] ?? 1);

  /** The grade the eligible amount is worked out with: the open window's, or the one stored at submission. */
  protected readonly grade = computed(() => {
    const a = this.app();
    if (a && a.status !== 'Draft' && a.sharePercent !== null) return { sharePercent: a.sharePercent, maxAmount: a.maxAmount ?? 0 };
    return this.page()?.window?.grade ?? null;
  });

  /** The answers with the item being edited as it would be saved (the live claim). */
  private readonly liveAnswers = computed<FormAnswers>(() => {
    const base = this.app()?.answers ?? { sections: {} };
    const e = this.editor();
    if (!e) return base;
    const items = [...(base.sections[e.section] ?? [])];
    items[e.index] = { pick: e.pick, values: e.values, saved: true };
    return { sections: { ...base.sections, [e.section]: items } };
  });
  protected readonly claim = computed(() => claimOf(this.scheme()?.sections ?? [], this.liveAnswers()));
  protected readonly eligible = computed(() => eligibleOf(this.claim(), this.grade()));

  /**
   * 2026-12-16 (FA flow review: "Claimed ₹ 0.00 → eligible ₹ 0.00" before anything was entered): the claim card's figures: the
   * amount paid, the share of it, what the unit gets and whether the maximum limits it (the form: live; after submission: stored).
   */
  protected readonly claimView = computed(() => {
    const live = this.mode() === 'form';
    const claimed = live ? this.claim() : (this.app()?.claimAmount ?? 0);
    const eligible = live ? this.eligible() : (this.app()?.eligibleAmount ?? 0);
    const grade = this.grade();
    const share = grade ? Math.round(Math.trunc(claimed) * grade.sharePercent) / 100 : 0;
    return { claimed, eligible, grade, share, capped: !!grade && share > grade.maxAmount };
  });

  /**
   * 2026-12-16 (FA flow review: "only the unit name, its address, the certification level and the contact person"): the unit
   * step's details (an empty one shows "Not given").
   */
  protected readonly unitRows = computed(() => {
    const u = this.unit();
    const v = (...keys: string[]) => keys.map((k) => String(u[k] ?? '').trim()).filter((x) => x).join(', ');
    const level = this.page()?.window?.level;
    return [
      { key: 'unit', label: t('msme.incentiveScheme.unit.unit', 'Unit'), value: v('PUnitName') || v('EnterpriseName'), wide: false },
      { key: 'level', label: t('msme.incentiveScheme.unit.level', 'Certification level'), value: level ? levelName(level) : '', wide: false },
      { key: 'address', label: t('msme.incentiveScheme.unit.address', 'Address'), value: v('PAddress', 'PDistrictName', 'PStateName', 'PPin'), wide: true },
      { key: 'contact', label: t('msme.incentiveScheme.unit.contact', 'Contact person'), value: v('ContactPersonName', 'ContactPersonDesignation'), wide: false },
      { key: 'mobile', label: t('msme.incentiveScheme.unit.mobile', 'Mobile'), value: v('ContactPersonMobile'), wide: false },
      { key: 'email', label: t('msme.incentiveScheme.unit.email', 'E-mail'), value: v('PledgeEmailId'), wide: false },
    ];
  });

  /** An amount without the paise when it has none ("50,000"). */
  protected inr0(v: number): string {
    return inr(v).replace(/\.00$/, '');
  }

  constructor() {
    // 2026-11-27 (UI review): the tab names the scheme ("ZED | Technology Upgradation"), not "Incentive Scheme".
    const tab = inject(Title);
    effect(() => { if (this.scheme()) tab.setTitle(`ZED | ${this.title()}`); });
    void this.load();
  }

  /** 2026-12-29: the payments of this scheme, at every level (null: none, or not read). */
  protected readonly paid = signal<Benefits | null>(null);
  private readonly benefits = inject(BenefitsApi);

  private async loadPaid(): Promise<void> {
    try {
      const all = await firstValueFrom(this.benefits.all());
      const payments = all.payments.filter((p) => p.code.toLowerCase() === this.code.toLowerCase());
      this.paid.set(payments.length ? { payments, running: [], rewards: [] } : null);
    } catch {
      this.paid.set(null);
    }
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    void this.loadPaid();
    try {
      this.apply(await firstValueFrom(this.api.page(this.code)));
      if (!this.placed) {
        this.placed = true;
        await this.resume();
      }
    } catch (err) {
      this.alert.set(errorAlert(apiErrorMessage(err)));
    } finally {
      this.loading.set(false);
    }
  }

  /**
   * 2026-12-18 (user: "it is still showing disclaimer instruction every time"): a draft was started after the disclaimer was
   * accepted, so a later visit opens on its first section still to fill (the review when all are filled), with the disclaimer,
   * the instructions and the unit counted as read.
   */
  private async resume(): Promise<void> {
    if (this.app()?.status !== 'Draft') return;
    const intro = this.steps().map((st, i) => ({ st, i })).filter((x) => ['disclaimer', 'instructions', 'unit'].includes(x.st.kind)).map((x) => x.i);
    this.seen.update((x) => new Set([...x, ...intro]));
    const open = this.missing()[0]?.i ?? this.steps().length - 1;
    await this.go(open);
  }

  /** A new answer of the API: the page, and the local copies of the bank block and the correction items. */
  private apply(p: SchemePage): void {
    this.page.set(p);
    const a = p.application;
    // A draft is made only after the disclaimer was accepted.
    if (a?.status === 'Draft') this.consent.set(true);
    const bank = a?.answers.sections[BANK_SECTION]?.[0];
    if (bank) this.cheque.set(filesOf(bank.values[CHEQUE_FIELD]));
    // 2026-12-18: the draft's saved account (PUT …/bank) counts as filled.
    if (a?.status === 'Draft' && a.account?.accountNo && this.cheque().length) this.bankDone.set(true);
    if (a?.account && !this.account.accountNo) {
      this.account = { accountNo: a.account.accountNo ?? '', confirmAccountNo: a.account.accountNo ?? '', ifscCode: a.account.ifscCode ?? '',
        branchAddress: a.account.branchAddress ?? '', bankName: a.account.bankName ?? '' };
    }
    if (a?.status === 'Correction') {
      const fixes: Record<string, Editor> = {};
      const local = this.fixes();
      for (const key of this.flaggedItems()) {
        const [section, index] = key.split('/');
        const item = a.answers.sections[section]?.[Number(index)];
        // An item changed here and not saved keeps its edits (saving another item answers the whole application).
        if (this.unsaved.has(key) && local[key]) fixes[key] = local[key];
        else if (item) fixes[key] = { section, index: Number(index), pick: item.pick ?? null, values: { ...item.values } };
      }
      this.fixes.set(fixes);
    } else {
      this.unsaved.clear();
    }
  }

  protected run<T>(work: () => Promise<T>): Promise<T | undefined> {
    this.busy.set(true);
    return work()
      .catch((err) => {
        this.alert.set(errorAlert(apiErrorMessage(err)));
        return undefined;
      })
      .finally(() => this.busy.set(false));
  }

  protected fail(message: string): void {
    this.alert.set(errorAlert(message));
  }

  // ----- steps -----

  /** 2026-12-16: whether a section is filled (the side pane's tick; the review lists the others). */
  protected done(i: number): boolean {
    const st = this.steps()[i];
    if (!st) return false;
    switch (st.kind) {
      case 'disclaimer': return this.consent();
      case 'instructions': case 'unit': return this.seen().has(i);
      case 'bank': return this.bankDone();
      case 'section': return this.items(st.section!).length >= Math.max(st.section!.repeating ? st.section!.minItems : 1, 1);
      default: return false;
    }
  }

  /** The sections not filled yet (all but the review). */
  protected readonly missing = computed(() =>
    this.steps().map((st, i) => ({ st, i })).filter((x) => x.st.kind !== 'summary' && !this.done(x.i)));

  /** Every section stays shut until the disclaimer is accepted. */
  protected locked(i: number): boolean {
    return i > 0 && !!this.scheme()?.blocks.disclaimer && !this.consent();
  }

  protected async go(index: number): Promise<void> {
    const target = this.steps()[index];
    if (!target || this.locked(index)) return;
    // Changes not saved yet are saved first (a new item nothing was typed in is let go).
    if (this.editor() && this.dirty() && !(await this.saveEditor())) return;
    if ((target.kind === 'section' || target.kind === 'bank') && !this.app()) {
      const p = await this.run(() => firstValueFrom(this.api.draft(this.code)));
      if (!p) return;
      this.apply(p);
    }
    this.editor.set(null);
    if (target.kind === 'section' && target.section && !target.section.repeating) this.openPlain(target.section);
    if (target.kind === 'section' && target.section?.repeating && !this.items(target.section).length) this.openItem(target.section, 0);
    this.stepIndex.set(index);
    this.seen.update((x) => new Set([...x, index]));
    this.navOpen.set(false);
  }

  protected back(): void {
    void this.go(this.stepIndex() - 1);
  }

  /** "Next" of the open section: its own check (or save), then the next section. */
  protected async next(): Promise<void> {
    const s = this.step();
    if (!s) return;
    if (s.kind === 'disclaimer' && !this.consent()) return this.fail(t('msme.incentiveScheme.error.consent', 'Please accept the disclaimer.'));
    if (s.kind === 'section' && s.section) {
      if (!s.section.repeating) {
        if (!(await this.saveEditor())) return;
      } else {
        if (this.editor() && !(await this.saveEditor())) return;
        if (this.items(s.section).length < s.section.minItems)
          return this.fail(t('msme.incentiveScheme.error.minItems', 'Please add at least {n}.', { n: s.section.minItems }));
      }
    }
    if (s.kind === 'bank') {
      if (!this.bankValid()) return;
      // 2026-12-18 (FA end-to-end check): kept with the draft, not only on the page until the submission.
      const p = await this.run(() => firstValueFrom(this.api.saveBank(this.code, {
        account: { ...this.account, ifscCode: this.account.ifscCode.trim().toUpperCase() }, cheque: this.cheque() })));
      if (!p) return;
      this.apply(p);
      this.bankDone.set(true);
    }
    await this.go(this.stepIndex() + 1);
  }

  private dirty(): boolean {
    const e = this.editor();
    if (!e) return false;
    const now = JSON.stringify({ p: e.pick, v: e.values });
    if (now === this.editorStart) return false;
    // A new item with nothing typed in.
    return Object.values(e.values).some((v) => v) || !!e.pick;
  }

  // ----- sections and items -----

  protected items(s: FormSection): FormItem[] {
    return (this.app()?.answers.sections[s.key] ?? []).filter((i) => i.saved || !s.repeating);
  }

  private openPlain(s: FormSection): void {
    const item = this.app()?.answers.sections[s.key]?.[0];
    this.editor.set({ section: s.key, index: 0, pick: null, values: { ...(item?.values ?? {}) } });
    this.editorStart = JSON.stringify({ p: null, v: item?.values ?? {} });
  }

  protected openItem(s: FormSection, index: number): void {
    const item = this.app()?.answers.sections[s.key]?.[index];
    this.editor.set({ section: s.key, index, pick: item?.pick ?? null, values: { ...(item?.values ?? {}) } });
    this.editorStart = JSON.stringify({ p: item?.pick ?? null, v: item?.values ?? {} });
  }

  protected cancelItem(): void {
    this.editor.set(null);
  }

  protected setValue(key: string, value: string | null): void {
    this.editor.update((e) => (e ? { ...e, values: { ...e.values, [key]: value } } : e));
  }

  protected setPick(value: string): void {
    this.editor.update((e) => (e ? { ...e, pick: value || null } : e));
  }

  /** The entries an item may pick: the section's list, without those other items picked (NoRepeat). */
  protected picks(s: FormSection, index: number): PickEntry[] {
    const all = this.page()?.picks[s.key] ?? [];
    if (!s.pick?.noRepeat) return all;
    const taken = new Set((this.app()?.answers.sections[s.key] ?? []).filter((_, i) => i !== index).map((i) => i.pick));
    return all.filter((p) => !taken.has(p.code));
  }

  /**
   * The value a copy field shows: the field of the same item, or "section.field" of another section's entry. 2026-12-16 (FA flow
   * review): with several saved entries in the source (certificates), the item's first copy field chooses one (linkChoices).
   */
  protected copyOf(sec: FormSection, f: FormField, values: Record<string, string | null>): string | null {
    const source = f.copyOf ?? '';
    const dot = source.indexOf('.');
    if (dot < 0) return values[source] ?? null;
    return this.sourceItem(sec, source.slice(0, dot), values)?.values[source.slice(dot + 1)] ?? null;
  }

  private sourceItem(sec: FormSection, key: string, values: Record<string, string | null>): FormItem | null {
    const src = this.scheme()?.sections.find((x) => x.key === key);
    const items = src ? this.items(src) : (this.app()?.answers.sections[key] ?? []);
    if (items.length <= 1) return items[0] ?? null;
    const link = linkField(sec, key);
    const chosen = (link ? values[link.key] ?? '' : '').trim().toLowerCase();
    const field = link?.copyOf?.slice(key.length + 1) ?? '';
    return items.find((i) => (i.values[field] ?? '').trim().toLowerCase() === chosen && chosen) ?? null;
  }

  /** The entries a link copy field chooses from (null: not a choice: one entry or a plain section), each with its other copied values. */
  protected linkChoices(sec: FormSection, f: FormField): { value: string; label: string; sub: string }[] | null {
    const source = f.copyOf ?? '';
    const dot = source.indexOf('.');
    const key = source.slice(0, dot);
    if (dot < 0 || this.mode() !== 'form' || linkField(sec, key) !== f) return null;
    const src = this.scheme()?.sections.find((x) => x.key === key);
    const items = src?.repeating ? this.items(src) : [];
    if (items.length <= 1) return null;
    const field = source.slice(dot + 1);
    const others = sec.fields.filter((x) => x !== f && x.type === 'copy' && (x.copyOf ?? '').startsWith(`${key}.`));
    return items.map((i, n) => ({ value: i.values[field] ?? '', label: `${n + 1}. ${i.values[field] ?? ''}`,
      sub: others.map((o) => i.values[(o.copyOf ?? '').slice(key.length + 1)] ?? '').filter((v) => v).join(' · ') })).filter((o) => o.value);
  }

  /** A copied value shown on the chosen entry instead (its section's link field offers a choice). */
  protected linkedCopy(sec: FormSection, f: FormField): boolean {
    const source = f.copyOf ?? '';
    const dot = source.indexOf('.');
    if (dot < 0) return false;
    const link = linkField(sec, source.slice(0, dot));
    return !!link && link !== f && !!this.linkChoices(sec, link);
  }

  protected min(f: FormField): string {
    return dateBound(f.dateMin, this.page()?.window?.openedOn, false, undefined, this.page()?.registeredOn);
  }

  /** The registration day shown at a date that starts on it. */
  protected registeredFor(f: FormField): string {
    return isFromRegistration(f) ? this.registeredOn() : '';
  }

  protected max(f: FormField): string {
    return dateBound(f.dateMax, this.page()?.window?.openedOn, true);
  }

  /** Saves the item being edited (a plain section or an "Add more" item); true when saved. */
  protected async saveEditor(): Promise<boolean> {
    const e = this.editor();
    const s = this.scheme()?.sections.find((x) => x.key === e?.section);
    if (!e || !s) return false;
    const missing = s.fields.find((f) => f.required && f.type !== 'copy' && !e.values[f.key])
      ?? s.fields.find((f) => this.linkChoices(s, f) && !this.copyOf(s, f, e.values));
    if (s.pick && !e.pick) {
      this.fail(t('msme.incentiveScheme.error.pick', 'Please choose {label}.', { label: s.pick.label || t('msme.incentiveScheme.pickFallback', 'an entry') }));
      return false;
    }
    if (missing) {
      this.fail(t('msme.incentiveScheme.error.required', 'Please fill in "{label}".', { label: missing.label }));
      return false;
    }
    const p = await this.run(() => firstValueFrom(s.repeating
      ? this.api.saveItem(this.code, s.key, e.index, e.pick, e.values)
      : this.api.saveSection(this.code, s.key, e.values)));
    if (!p) return false;
    this.apply(p);
    if (s.repeating) this.editor.set(null);
    return true;
  }

  protected async removeItem(s: FormSection, index: number): Promise<void> {
    const p = await this.run(() => firstValueFrom(this.api.removeItem(this.code, s.key, index)));
    if (p) {
      this.apply(p);
      this.editor.set(null);
    }
  }

  /** Whether a section has a claim field (its item cards show the amount). */
  protected hasClaim(s: FormSection): boolean {
    return s.fields.some((f) => f.isClaim);
  }

  /** 2026-12-16 (FA flow review: the rule was only told on saving): the document rules of a section, shown above its fields. */
  protected ruleNotes(s: FormSection): string[] {
    const keys = new Set(s.fields.map((f) => f.key));
    return (this.scheme()?.rules ?? []).filter((r) => r.message && r.fields.length && keys.has(r.fields[0])).map((r) => r.message!);
  }

  /** "Edit" on the review: back to the step of a section (or of the bank account). */
  protected editSection(key: string): void {
    const i = this.steps().findIndex((x) => (key === BANK_SECTION ? x.kind === 'bank' : x.section?.key === key));
    if (i >= 0) void this.go(i);
  }

  /** An item card's claim (its claim fields) and number of documents. */
  protected itemClaim(s: FormSection, item: FormItem): number {
    return claimOf([s], { sections: { [s.key]: [{ ...item, saved: true }] } });
  }

  protected itemDocs(s: FormSection, item: FormItem): number {
    return s.fields.filter((f) => f.type === 'document' || f.type === 'photo').reduce((n, f) => n + filesOf(item.values[f.key]).length, 0);
  }

  // ----- the review -----

  /** 2026-12-16 (review as tables): a section's columns: its answers (documents in one column of their own). */
  protected reviewCols(s: FormSection): FormField[] {
    return s.fields.filter((f) => !['document', 'photo', 'longtext'].includes(f.type));
  }

  /** Long answers: a line of their own under the entry's row. */
  protected longFields(s: FormSection, item: FormItem): FormField[] {
    return s.fields.filter((f) => f.type === 'longtext' && item.values[f.key]);
  }

  protected docFields(s: FormSection): FormField[] {
    return s.fields.filter((f) => f.type === 'document' || f.type === 'photo');
  }

  protected cell(item: FormItem, f: FormField): string {
    const v = item.values[f.key];
    if (!v) return '—';
    if (f.type === 'amount') return `₹ ${inr(v)}`;
    if (f.type === 'multichoice') return filesOf(v).join(', ');
    return showValue(f, v);
  }

  protected files(item: FormItem, f: FormField): string[] {
    return filesOf(item.values[f.key]);
  }

  protected fileUrl(name: string): string {
    return this.api.fileUrl(this.code, name);
  }

  // ----- bank and submission -----

  protected bankValid(): boolean {
    const a = this.account;
    if (![a.accountNo, a.confirmAccountNo, a.ifscCode, a.branchAddress, a.bankName].every((v) => v.trim())) {
      this.fail(t('msme.incentiveScheme.error.bankRequired', 'Please enter the account details.'));
      return false;
    }
    if (!/^[0-9]{9,18}$/.test(a.accountNo.trim())) {
      this.fail(t('msme.incentiveScheme.error.accountNo', 'Please enter a valid account number (9 to 18 digits).'));
      return false;
    }
    if (a.accountNo.trim() !== a.confirmAccountNo.trim()) {
      this.fail(t('msme.incentiveScheme.error.accountMismatch', 'Account Number and Re-Enter Account Number must match.'));
      return false;
    }
    if (!/^[A-Za-z]{4}0[A-Za-z0-9]{6}$/.test(a.ifscCode.trim())) {
      this.fail(t('msme.incentiveScheme.error.ifsc', 'Invalid IFSC Code format. Please enter the correct 11-digit code.'));
      return false;
    }
    if (!this.cheque().length) {
      this.fail(t('msme.incentiveScheme.error.cheque', 'Please upload the cancelled cheque.'));
      return false;
    }
    return true;
  }

  protected setCheque(value: string | null): void {
    this.cheque.set(filesOf(value));
  }

  protected chequeValue(): string | null {
    return this.cheque().length ? JSON.stringify(this.cheque()) : null;
  }

  protected setAccount(key: keyof SchemeAccount, value: string): void {
    this.account = { ...this.account, [key]: value };
  }

  protected async submit(): Promise<void> {
    const blocks = this.scheme()!.blocks;
    const gap = this.missing()[0];
    if (gap) return this.fail(t('msme.incentiveScheme.error.missing', 'Please complete "{section}" first.', { section: gap.st.label }));
    if (blocks.unitConfirm && !this.unitConfirmed()) return this.fail(t('msme.incentiveScheme.error.unit', 'Please confirm the unit details.'));
    if (blocks.declaration && !this.declaration()) return this.fail(t('msme.incentiveScheme.error.declaration', 'Please accept the declaration.'));
    const p = await this.run(() => firstValueFrom(this.api.submit(this.code, {
      account: blocks.bankAccount ? { ...this.account, ifscCode: this.account.ifscCode.trim().toUpperCase() } : null,
      cheque: this.cheque(),
      unitConfirmed: this.unitConfirmed() || !blocks.unitConfirm,
      declaration: this.declaration() || !blocks.declaration,
    })));
    if (p) {
      this.apply(p);
      window.scrollTo?.(0, 0);
    }
  }

  /** "Apply again" after a rejection: a new draft, then the form from its first step. */
  protected async applyAgain(): Promise<void> {
    const p = await this.run(() => firstValueFrom(this.api.draft(this.code)));
    if (!p) return;
    this.apply(p);
    this.consent.set(false);
    this.unitConfirmed.set(false);
    this.declaration.set(false);
    this.bankDone.set(false);
    this.seen.set(new Set([0]));
    this.stepIndex.set(0);
  }

  // ----- correction round -----

  /** The paths found not valid in the open correction round. */
  protected readonly flagged = computed(() => new Set((this.app()?.checks ?? []).map((c) => c.path)));

  /** The items with an answer found not valid ("section/index"). */
  protected flaggedItems(): string[] {
    const keys = (this.app()?.checks ?? []).map((c) => c.path.split('/')).filter((p) => p[0] !== BANK_SECTION).map((p) => `${p[0]}/${p[1]}`);
    return [...new Set(keys)];
  }

  protected readonly bankFlagged = computed(() => this.flagged().has(`${BANK_SECTION}/0/${ACCOUNT_FIELD}`));
  protected readonly chequeFlagged = computed(() => this.flagged().has(`${BANK_SECTION}/0/${CHEQUE_FIELD}`));

  protected sectionOf(key: string): FormSection | undefined {
    return this.scheme()?.sections.find((s) => s.key === key.split('/')[0]);
  }

  protected remark(path: string): string | null {
    const c = this.app()?.checks.find((x) => x.path === path);
    return c ? c.remarks ?? '' : null;
  }

  protected setFix(key: string, field: string, value: string | null): void {
    this.fixes.update((all) => ({ ...all, [key]: { ...all[key], values: { ...all[key].values, [field]: value } } }));
    this.unsaved.add(key);
  }

  /** 2026-12-30 (rule 53): the technology of this item may be changed in this round. */
  protected pickOpen(key: string): boolean {
    return !!this.app()?.pickChanges?.some((x) => x.item === key);
  }

  /** Another technology than the submitted one is chosen: every answer and document of the item may be changed. */
  protected pickChanged(key: string): boolean {
    const c = this.app()?.pickChanges?.find((x) => x.item === key);
    return !!c && !!this.fixes()[key]?.pick && this.fixes()[key].pick !== c.submitted;
  }

  /** The entries the item may take; its present one stays in the list when the Admin has since switched it off. */
  protected fixPicks(s: FormSection, e: Editor): PickEntry[] {
    const list = this.picks(s, e.index);
    const item = this.app()?.answers.sections[s.key]?.[e.index];
    return !item?.pick || list.some((o) => o.code === item.pick) ? list : [{ code: item.pick, name: item.pickName || item.pick, description: null }, ...list];
  }

  protected setFixPick(key: string, pick: string): void {
    this.fixes.update((all) => ({ ...all, [key]: { ...all[key], pick } }));
    this.unsaved.add(key);
  }

  protected async saveFix(key: string): Promise<boolean> {
    const e = this.fixes()[key];
    const s = this.sectionOf(key);
    if (!e || !s) return true;
    const p = await this.run(() => firstValueFrom(s.repeating
      ? this.api.saveItem(this.code, s.key, e.index, e.pick, e.values)
      : this.api.saveSection(this.code, s.key, e.values)));
    if (!p) return false;
    this.unsaved.delete(key);
    this.apply(p);
    return true;
  }

  protected async submitCorrections(): Promise<void> {
    if (this.bankFlagged() && !this.bankValid()) return;
    // 2026-12-13 (code review): the corrected items not saved with their own Save first, so the round sends the new answers.
    for (const key of [...this.unsaved]) {
      if (!(await this.saveFix(key))) return;
    }
    const p = await this.run(() => firstValueFrom(this.api.correction(this.code, {
      account: this.bankFlagged() ? { ...this.account, ifscCode: this.account.ifscCode.trim().toUpperCase() } : null,
      cheque: this.chequeFlagged() ? this.cheque() : null,
    })));
    if (p) {
      this.apply(p);
      window.scrollTo?.(0, 0);
    }
  }

  /** The status as the applicant reads it. */
  protected statusLabel(status: string): string {
    switch (status) {
      case 'Draft': return t('msme.incentiveScheme.status.draft', 'Draft');
      case 'Submitted': case 'WithAgency': return t('msme.incentiveScheme.status.submitted', 'Submitted');
      case 'WithAssessor': case 'Verifying': return t('msme.incentiveScheme.status.desktop', 'Desktop verification');
      case 'Correction': return t('msme.incentiveScheme.status.correction', 'Correction');
      case 'Qc': return t('msme.incentiveScheme.status.qc', 'Agency QC');
      case 'Approved': return t('msme.incentiveScheme.status.approved', 'Approved');
      case 'Paid': return t('msme.incentiveScheme.status.paid', 'Paid');
      case 'Rejected': return t('msme.incentiveScheme.status.rejected', 'Rejected');
      case 'OnHold': return t('msme.incentiveScheme.status.onHold', 'On hold');
      default: return status;
    }
  }

  /** Why the application is on hold, in the applicant's words (2026-11-20). */
  protected holdText(): string {
    return holdText(this.app()?.holdKind);
  }

  protected lockedText(): string {
    const p = this.page();
    if (!p) return '';
    if (p.state === 'availed') return t('msme.incentiveScheme.availed', 'You have availed this scheme for your current certification.');
    return lockedNote(p.note, p.scheme.activationLevels, p.certificateLevel) ?? p.message ?? '';
  }

  protected date(iso: string | null | undefined): string {
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso ?? '');
    return m ? `${m[3]}-${m[2]}-${m[1]}` : '';
  }
}
