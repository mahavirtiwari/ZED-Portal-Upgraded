import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmService } from '../confirm-dialog';
import { staffCrumbs } from '../staff-crumbs';
import { ToastService } from '../toast';
import { indianTime } from '../utc-time';
import { FeesApi, StateLevelRule, StateRules, StateScheme, StateSubsidies } from './fees.api';

const TYPES = ['micro', 'small', 'medium'] as const;
type UnitType = (typeof TYPES)[number];

/** A level's row of the open state: the setting as saved, and the switch and shares as set on the page. */
interface Row {
  scheme: StateScheme;
  rule: StateLevelRule;
  on: boolean;
  shares: Record<UnitType, number | null>;
}

/**
 * 2026-12-24 (the user: "add switch on switch off button for Andhra Pradesh subsidy ... similar type of provision for other states ...
 * only for bronze I can switch off, switch on, only for silver, only for gold, only for ZED-X, handholding, set everything"): Admin →
 * Fees & Finance → State Subsidies. Each certification and handholding level of a state has its own switch and the state's share per
 * enterprise type: a percent of the full fee, on top of the central subsidy (2026-12-25). The fee is the one of the Payments page.
 * 2026-12-25 (approved design, "If there is multiple states listed ... too much scroll"): the states in a list on the left, the chosen
 * one on the right, its changes saved together (levels switched off after a confirmation).
 */
@Component({
  selector: 'zed-staff-state-subsidies',
  imports: [FormsModule, PageHead, TextPipe],
  styles: `
    .ss-top { display: flex; flex-wrap: wrap; align-items: flex-start; gap: 12px 24px; }
    .ss-notes { flex: 1 1 420px; font-size: 13px; color: #3d5559; }
    .ss-notes p { margin: 0 0 4px; }
    .ss-add { display: flex; flex-wrap: wrap; gap: 10px; }
    .ss-add .form-select { width: auto; min-width: 220px; max-width: 100%; }
    .ss-grid { display: grid; grid-template-columns: 250px minmax(0, 1fr); gap: 16px; align-items: start; }
    .ss-side, .ss-card { padding: 0; overflow: hidden; margin: 0; }
    .ss-find { display: grid; gap: 8px; padding: 12px; border-bottom: 1px solid #dfe9ea; }
    .ss-list { max-height: 500px; overflow-y: auto; }
    .ss-state { display: block; width: 100%; padding: 9px 14px; border: 0; border-bottom: 1px solid #edf2f2; background: #fff; color: var(--zt-ink);
      font-size: 14px; text-align: left; overflow-wrap: anywhere; }
    .ss-state:hover { background: var(--zt-tint-2); }
    .ss-state.is-open { background: var(--zt-soft); font-weight: 700; }
    .ss-none { padding: 14px; font-size: 13px; color: #4d5f61; }
    .ss-card h3 { margin: 0; padding: 12px 16px; font-size: 16px; font-weight: 700; color: var(--zt-ink); }
    .ss-card table { margin: 0; min-width: 700px; table-layout: fixed; }
    .ss-c-level { width: 150px; } .ss-c-switch { width: 110px; } .ss-c-share { width: 104px; }
    .ss-card th, .ss-card td { white-space: normal; overflow-wrap: break-word; vertical-align: middle; }
    .ss-card tbody td { padding-top: 6px !important; padding-bottom: 6px !important; } /* over the lists' tall rows: seven levels at a glance */
    .ss-card th.num { text-align: right !important; }
    .ss-group td { background: #eaf3f3; font-weight: 700; color: var(--zt-ink); }
    .ss-card input.form-control { width: 100%; min-height: 34px; padding: 4px 8px; text-align: right; }
    .ss-card input.is-wrong { border-color: #b3261e; background: #fdf3f2; }
    .ss-switch { display: flex; align-items: center; gap: 8px; margin: 0; padding: 0; min-height: 0; font-weight: 600; cursor: pointer; }
    .ss-switch .form-check-input { float: none; margin: 0; flex: 0 0 auto; }
    .ss-by { font-size: 12px; color: #5f6f70; }
    .ss-foot { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 12px 16px; border-top: 1px solid #dfe9ea; background: var(--zt-pale); }
    .ss-msg { flex: 1 1 240px; margin: 0; font-size: 13px; color: #3d5559; }
    .ss-msg.is-wrong { color: #b3261e; font-weight: 600; }
    @media (max-width: 1199.98px) { .ss-grid { grid-template-columns: minmax(0, 1fr); } .ss-list { max-height: 220px; } }
  `,
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'State subsidies' | t: 'staff.stateSubsidies.title'"
                   [subtitle]="'States that pay a share of the fee, level by level.' | t: 'staff.stateSubsidies.subtitle'" />
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    @if (data(); as d) {
      @if (!d.ready) {
        <div class="alert alert-warning" role="alert" data-not-ready>{{ 'State subsidies cannot be shown yet: the database update for them is not applied.' | t: 'staff.stateSubsidies.notReady' }}</div>
      } @else {
        <div class="zed-card ss-top">
          <div class="ss-notes">
            <p>{{ 'The share is a percent of the full fee, added to the central subsidy. The two never go above 100%: with a central subsidy of 90%, a state share of 20% pays the remaining 10%.' | t: 'staff.stateSubsidies.note.onTop' }}</p>
            <p>{{ 'The fee is the one set on the Payments page. The state is the state of the plant.' | t: 'staff.stateSubsidies.note.fee' }}</p>
            <p>{{ 'A change applies to payments not made yet. A unit whose first handholding milestone the state paid keeps the state subsidy for its next milestones.' | t: 'staff.stateSubsidies.note.change' }}</p>
          </div>
          @if (others().length) {
            <div class="ss-add">
              <select class="form-select" [attr.aria-label]="'State to add' | t: 'staff.stateSubsidies.add.aria'" [(ngModel)]="picked" data-add-state>
                <option value="">{{ 'Select a state' | t: 'staff.stateSubsidies.add.placeholder' }}</option>
                @for (o of others(); track o.code) { <option [value]="o.code">{{ o.name }}</option> }
              </select>
              <button type="button" class="btn btn-primary" [disabled]="!picked || busy()" (click)="addState()" data-add>{{ 'Add state' | t: 'staff.stateSubsidies.add.button' }}</button>
            </div>
          }
        </div>

        @if (states().length) {
          <div class="ss-grid">
            <div class="zed-card ss-side">
              <div class="ss-find">
                <input type="search" class="form-control" [attr.aria-label]="'Search state' | t: 'staff.stateSubsidies.search'" [placeholder]="'Search state' | t: 'staff.stateSubsidies.search'"
                       [ngModel]="search()" (ngModelChange)="search.set($event)" data-search />
                <select class="form-select" [attr.aria-label]="'States to show' | t: 'staff.stateSubsidies.filter.aria'" [ngModel]="show()" (ngModelChange)="show.set($event)" data-show>
                  <option value="all">{{ 'All states' | t: 'staff.stateSubsidies.filter.all' }}</option>
                  <option value="on">{{ 'Subsidy on' | t: 'staff.stateSubsidies.filter.on' }}</option>
                  <option value="off">{{ 'All levels off' | t: 'staff.stateSubsidies.filter.off' }}</option>
                </select>
              </div>
              <div class="ss-list">
                @for (s of shown(); track s.code) {
                  <button type="button" class="ss-state" [class.is-open]="s.code === open()?.code" [attr.aria-pressed]="s.code === open()?.code" [disabled]="busy()" (click)="choose(s)" [attr.data-state]="s.code">{{ s.name }}</button>
                } @empty {
                  <div class="ss-none">{{ 'No state found.' | t: 'staff.stateSubsidies.search.none' }}</div>
                }
              </div>
            </div>

            @if (open(); as s) {
              <section class="zed-card ss-card" aria-labelledby="ss-open" [attr.data-open]="s.code">
                <h3 id="ss-open">{{ s.name }}</h3>
                <div class="table-responsive">
                  <table class="table table-zed">
                    <colgroup><col class="ss-c-level" /><col class="ss-c-switch" /><col class="ss-c-share" /><col class="ss-c-share" /><col class="ss-c-share" /><col /></colgroup>
                    <thead><tr>
                      <th>{{ 'Level' | t: 'staff.stateSubsidies.column.level' }}</th>
                      <th>{{ 'Subsidy' | t: 'staff.stateSubsidies.column.onOff' }}</th>
                      <th class="num">{{ 'Micro %' | t: 'staff.stateSubsidies.column.micro' }}</th>
                      <th class="num">{{ 'Small %' | t: 'staff.stateSubsidies.column.small' }}</th>
                      <th class="num">{{ 'Medium %' | t: 'staff.stateSubsidies.column.medium' }}</th>
                      <th>{{ 'Last changed' | t: 'staff.stateSubsidies.column.changed' }}</th>
                    </tr></thead>
                    <tbody>
                      @for (r of rows(); track r.scheme + r.rule.level; let first = $first; let i = $index) {
                        @if (first || rows()[i - 1].scheme !== r.scheme) { <tr class="ss-group"><td colspan="6">{{ schemeName(r.scheme) }}</td></tr> }
                        @let label = rowLabel(s, r);
                        <tr [attr.data-row]="r.scheme + '-' + r.rule.level">
                          <td>{{ r.rule.name }}</td>
                          <td>
                            <label class="ss-switch form-switch">
                              <input type="checkbox" class="form-check-input" role="switch" [attr.aria-label]="label" [checked]="r.on" [disabled]="busy()" (change)="toggle(r, $any($event.target))" />
                              {{ r.on ? ('On' | t: 'staff.stateSubsidies.on') : ('Off' | t: 'staff.stateSubsidies.off') }}
                            </label>
                          </td>
                          @for (type of types; track type) {
                            <td class="num"><input type="number" min="0" max="100" step="0.01" class="form-control" [class.is-wrong]="wrong() === r" [disabled]="busy()" [attr.aria-label]="label + ': ' + typeName(type) + ' %'" [attr.data-share]="type" [ngModel]="r.shares[type]" (ngModelChange)="setShare(r, type, $event)" /></td>
                          }
                          <td class="ss-by">@if (r.rule.updatedBy) { {{ '{user}, {date}' | t: 'staff.stateSubsidies.changedBy' : { user: r.rule.updatedBy, date: when(r.rule.updatedOn) } }} } @else { — }</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
                <div class="ss-foot">
                  <p class="ss-msg" [class.is-wrong]="problem()" aria-live="polite" data-message>{{ message() }}</p>
                  <button type="button" class="btn btn-outline-secondary" [disabled]="busy() || !changes().length" (click)="cancel()" data-cancel>{{ 'Cancel' | t: 'staff.stateSubsidies.cancel' }}</button>
                  <button type="button" class="btn btn-primary" [disabled]="busy() || !changes().length" (click)="save()" data-save>{{ 'Save changes' | t: 'staff.stateSubsidies.saveAll' }}</button>
                </div>
              </section>
            }
          </div>
        } @else {
          <div class="zed-card"><div class="no-data">{{ 'No state pays a share yet. Add a state above.' | t: 'staff.stateSubsidies.empty' }}</div></div>
        }
      }
    } @else if (!error()) {
      <p role="status">{{ 'Loading…' | t: 'staff.stateSubsidies.loading' }}</p>
    }
  `,
})
export class StateSubsidiesPage {
  private readonly api = inject(FeesApi);
  private readonly confirms = inject(ConfirmService);
  private readonly toast = inject(ToastService);

  protected readonly types = TYPES;
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.stateSubsidies.crumb.fees', 'Fees'), link: '/staff/fees' },
    { label: t('staff.stateSubsidies.crumb.page', 'State subsidies') }));
  protected readonly data = signal<StateSubsidies | null>(null);
  /** A state added on the page: kept once a level is saved. */
  private readonly added = signal<StateRules[]>([]);
  protected readonly open = signal<StateRules | null>(null);
  protected readonly rows = signal<Row[]>([]);
  protected readonly search = signal('');
  protected readonly show = signal<'all' | 'on' | 'off'>('all');
  protected readonly error = signal('');
  protected readonly problem = signal('');
  protected readonly wrong = signal<Row | null>(null);
  protected readonly busy = signal(false);
  protected picked = '';

  protected readonly states = computed(() => [...(this.data()?.states ?? []), ...this.added()].sort((a, b) => a.name.localeCompare(b.name)));
  protected readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    const show = this.show();
    return this.states().filter((s) => s.name.toLowerCase().includes(q) && (show === 'all' || [...s.certification, ...s.handholding].some((l) => l.on) === (show === 'on')));
  });
  /** The states that can still be added. */
  protected readonly others = computed(() => (this.data()?.others ?? []).filter((o) => !this.states().some((s) => s.code === o.code)));
  protected readonly changes = computed(() => this.rows().filter((r) => r.on !== r.rule.on || TYPES.some((k) => r.shares[k] !== r.rule[k])));
  protected readonly message = computed(() => {
    const n = this.changes().length;
    if (this.problem()) return this.problem();
    if (n) return n === 1 ? t('staff.stateSubsidies.changed.one', '1 level changed, not saved yet.') : t('staff.stateSubsidies.changed.many', '{count} levels changed, not saved yet.', { count: n });
    const zero = this.rows().filter((r) => r.on && this.noShare(r)).map((r) => this.levelLabel(r));
    return zero.length ? t('staff.stateSubsidies.onWithoutShare', 'On with a share of 0%, so the state pays nothing: {levels}.', { levels: zero.join(', ') }) : '';
  });

  constructor() {
    void this.load();
  }

  protected schemeName(scheme: StateScheme): string {
    return scheme === 'certification' ? t('staff.stateSubsidies.scheme.certification', 'Certification fee') : t('staff.stateSubsidies.scheme.handholding', 'Handholding fee (every milestone)');
  }

  protected typeName(type: UnitType): string {
    return type === 'micro' ? t('staff.stateSubsidies.type.micro', 'Micro') : type === 'small' ? t('staff.stateSubsidies.type.small', 'Small') : t('staff.stateSubsidies.type.medium', 'Medium');
  }

  protected rowLabel(s: StateRules, r: Row): string {
    return r.scheme === 'certification'
      ? t('staff.stateSubsidies.row.certification', '{state} subsidy for {level} certification', { state: s.name, level: r.rule.name })
      : t('staff.stateSubsidies.row.handholding', '{state} subsidy for {level} handholding', { state: s.name, level: r.rule.name });
  }

  private levelLabel(r: Row): string {
    return r.scheme === 'certification'
      ? t('staff.stateSubsidies.level.certification', '{level} certification', { level: r.rule.name })
      : t('staff.stateSubsidies.level.handholding', '{level} handholding', { level: r.rule.name });
  }

  private noShare(r: Row): boolean {
    return TYPES.every((k) => !r.shares[k]);
  }

  protected when(utc: string | null): string {
    return indianTime(utc);
  }

  protected choose(s: StateRules): void {
    if (s.code !== this.open()?.code && !this.unsaved()) this.showState(s);
  }

  /** A new state, every level off, opened at once. */
  protected addState(): void {
    const o = this.others().find((x) => x.code === this.picked);
    const levels = this.data()?.levels;
    if (!o || !levels || this.unsaved()) return;
    const empty = (l: { level: string; name: string }): StateLevelRule => ({ ...l, on: false, micro: 0, small: 0, medium: 0, updatedBy: null, updatedOn: null });
    const state = { ...o, certification: levels.certification.map(empty), handholding: levels.handholding.map(empty) };
    this.added.update((a) => [...a, state]);
    this.search.set('');
    this.show.set('all');
    this.picked = '';
    this.showState(state);
  }

  protected toggle(r: Row, box: HTMLInputElement): void {
    const on = box.checked;
    this.change(r, () => ({ on }));
    if (!box.checked || !this.noShare(r)) return;
    // A level without a share: straight to the first box.
    const micro = box.closest('tr')?.querySelector<HTMLInputElement>('[data-share="micro"]');
    micro?.focus();
    micro?.select();
  }

  protected setShare(r: Row, type: UnitType, value: number | null): void {
    this.change(r, (now) => ({ shares: { ...now.shares, [type]: value } }));
  }

  protected cancel(): void {
    const s = this.open();
    if (s) this.showState(s);
  }

  protected async save(): Promise<void> {
    const s = this.open();
    const changes = this.changes();
    if (!s || !changes.length) return;
    const range = changes.find((r) => TYPES.some((k) => { const v = r.shares[k]; return v === null || v < 0 || v > 100 || Math.abs(v * 100 - Math.round(v * 100)) > 1e-6; }));
    const none = changes.find((r) => r.on && this.noShare(r));
    if (range || none) {
      const r = (range ?? none)!;
      this.wrong.set(r);
      this.problem.set(range
        ? t('staff.stateSubsidies.error.range', 'Enter a share from 0 to 100 (up to two decimals) for {level}.', { level: this.levelLabel(r) })
        : t('staff.stateSubsidies.error.noShare', 'Enter the share for {level}, or switch it off.', { level: this.levelLabel(r) }));
      return;
    }
    const off = changes.filter((r) => !r.on && r.rule.on).map((r) => this.levelLabel(r));
    if (off.length && !(await this.confirms.ask({
      title: t('staff.stateSubsidies.confirmSaveOff.title', 'Switch This State Subsidy Off?'),
      message: t('staff.stateSubsidies.confirmSaveOff.message', '{state} will not pay a share any more for: {levels}. Units that have not paid yet pay it themselves. Payments already made do not change. You can switch it on again at any time.', { state: s.name, levels: off.join(', ') }),
      confirmLabel: t('staff.stateSubsidies.confirmSaveOff.button', 'Switch Off and Save'),
      danger: true,
    }))) return;

    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.api.saveStateSubsidies(s.code, changes.map((r) => ({ scheme: r.scheme, level: r.rule.level, on: r.on, ...r.shares }))));
      this.toast.success(res.message);
      this.rows.set([]);
      await this.load();
    } catch (err) {
      this.toast.error(t('staff.stateSubsidies.toast.notSaved', 'State subsidy not saved'), apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  /** On the level's row as it is now: a second change can come before the page has drawn the first. */
  private change(r: Row, to: (now: Row) => Partial<Row>): void {
    this.problem.set('');
    this.wrong.set(null);
    this.rows.update((rows) => rows.map((x) => (x.scheme === r.scheme && x.rule.level === r.rule.level ? { ...x, ...to(x) } : x)));
  }

  /** Another state is not opened over changes that would be lost. */
  private unsaved(): boolean {
    if (!this.changes().length) return false;
    this.problem.set(t('staff.stateSubsidies.error.unsaved', 'Please save or cancel your changes to {state} first.', { state: this.open()?.name ?? '' }));
    return true;
  }

  private showState(s: StateRules): void {
    const row = (scheme: StateScheme) => (rule: StateLevelRule): Row => ({ scheme, rule, on: rule.on, shares: { micro: rule.micro, small: rule.small, medium: rule.medium } });
    this.problem.set('');
    this.wrong.set(null);
    this.open.set(s);
    this.rows.set([...s.certification.map(row('certification')), ...s.handholding.map(row('handholding'))]);
  }

  private async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.api.stateSubsidies());
      this.data.set(d);
      this.added.update((a) => a.filter((x) => !d.states.some((s) => s.code === x.code)));
      const s = this.states().find((x) => x.code === this.open()?.code) ?? this.states()[0];
      if (s) this.showState(s);
      this.error.set('');
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }
}
