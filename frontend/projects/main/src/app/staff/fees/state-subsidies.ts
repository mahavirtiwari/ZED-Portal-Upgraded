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

/** A level's row on the page: the setting as saved and the shares as typed. */
interface Row {
  scheme: StateScheme;
  rule: StateLevelRule;
  shares: Record<UnitType, number | null>;
  /** Switched on with no share entered yet: saved as on with the row's Save button. */
  pending: boolean;
}

interface StateCard {
  code: string;
  name: string;
  groups: { scheme: StateScheme; rows: Row[] }[];
}

/**
 * 2026-12-24 (the user: "add switch on switch off button for Andhra Pradesh subsidy ... similar type of provision for other states ...
 * only for bronze I can switch off, switch on, only for silver, only for gold, only for ZED-X, handholding, set everything"): Admin →
 * Fees & Finance → State Subsidies. One card per state; each certification and handholding level has its own switch and the state's
 * share per enterprise type (percent of what is left of the fee after the central subsidy). The fee is the one of the Payments page.
 * The switch saves at once (off after a confirmation); a changed share has a Save button in its row. 2026-12-25 (the user: an error
 * on switching handholding on): a level without a share is not refused, the row asks for the share and is saved with its button.
 */
@Component({
  selector: 'zed-staff-state-subsidies',
  imports: [FormsModule, PageHead, TextPipe],
  styles: `
    .ss-add { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; }
    .ss-add .form-select { width: auto; min-width: 240px; max-width: 100%; }
    .ss-note { margin: 0; font-size: 13px; color: #3d5559; }
    .ss-card { padding: 0; overflow: hidden; }
    .ss-head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; padding: 14px 16px; }
    .ss-head h3 { margin: 0; font-size: 16px; font-weight: 700; color: var(--zt-ink); }
    .ss-chip { padding: 1px 10px; border-radius: 10px; background: #dff3e4; color: #1d6b34; font-size: 12px; font-weight: 700; }
    .ss-chip.is-off { background: #eef1f1; color: #4d5f61; }
    .ss-card table { margin: 0; min-width: 860px; table-layout: fixed; }
    .ss-c-level { width: 150px; } .ss-c-switch { width: 120px; } .ss-c-share { width: 120px; } .ss-c-save { width: 90px; }
    .ss-card th, .ss-card td { white-space: normal; overflow-wrap: break-word; vertical-align: middle; }
    .ss-group td { background: #eaf3f3; font-weight: 700; color: var(--zt-ink); }
    .ss-card input.form-control { width: 90px; height: 34px; margin-left: auto; text-align: right; }
    .ss-switch { display: flex; align-items: center; gap: 8px; margin: 0; padding: 0; min-height: 0; font-weight: 600; cursor: pointer; }
    .ss-switch .form-check-input { float: none; margin: 0; flex: 0 0 auto; }
    .ss-by { font-size: 12px; color: #5f6f70; }
    .ss-ask { margin: 0; font-size: 13px; font-weight: 600; color: #8a4b00; }
  `,
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'State subsidies' | t: 'staff.stateSubsidies.title'"
                   [subtitle]="'States that pay a share of the fee, level by level.' | t: 'staff.stateSubsidies.subtitle'" />
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    @if (data(); as d) {
      @if (!d.ready) {
        <div class="alert alert-warning" role="alert" data-not-ready>{{ 'State subsidies cannot be shown yet: the database update for them is not applied.' | t: 'staff.stateSubsidies.notReady' }}</div>
      } @else {
        <div class="zed-card">
          <p class="ss-note">{{ 'The share is a percent of what is left of the fee after the central subsidy; the unit pays the rest. The fee is the one set on the Payments page. The state is the state of the plant.' | t: 'staff.stateSubsidies.note.share' }}</p>
          <p class="ss-note mt-1">{{ 'A change applies to payments not made yet. A unit whose first handholding milestone the state paid keeps the state subsidy for its next milestones.' | t: 'staff.stateSubsidies.note.change' }}</p>
          @if (d.others.length) {
            <div class="ss-add mt-3">
              <select class="form-select" [attr.aria-label]="'State to add' | t: 'staff.stateSubsidies.add.aria'" [(ngModel)]="picked" data-add-state>
                <option value="">{{ 'Select a state' | t: 'staff.stateSubsidies.add.placeholder' }}</option>
                @for (o of others(); track o.code) { <option [value]="o.code">{{ o.name }}</option> }
              </select>
              <button type="button" class="btn btn-primary" [disabled]="!picked" (click)="addState()" data-add>{{ 'Add state' | t: 'staff.stateSubsidies.add.button' }}</button>
            </div>
          }
        </div>

        @for (s of cards(); track s.code) {
          <section class="zed-card ss-card" [attr.data-state]="s.code" [attr.aria-labelledby]="'ss-' + s.code">
            <div class="ss-head">
              <h3 [id]="'ss-' + s.code">{{ s.name }}</h3>
              @let n = onCount(s);
              <span class="ss-chip" [class.is-off]="!n" data-on-count>{{ n ? ('On for {count}' | t: 'staff.stateSubsidies.onCount' : { count: n }) : ('Off for every level' | t: 'staff.stateSubsidies.allOff') }}</span>
            </div>
            <div class="table-responsive">
              <table class="table table-zed">
                <colgroup><col class="ss-c-level" /><col class="ss-c-switch" /><col class="ss-c-share" /><col class="ss-c-share" /><col class="ss-c-share" /><col class="ss-c-save" /><col /></colgroup>
                <thead><tr>
                  <th>{{ 'Level' | t: 'staff.stateSubsidies.column.level' }}</th>
                  <th>{{ 'State subsidy' | t: 'staff.stateSubsidies.column.switch' }}</th>
                  <th class="num">{{ 'Micro %' | t: 'staff.stateSubsidies.column.micro' }}</th>
                  <th class="num">{{ 'Small %' | t: 'staff.stateSubsidies.column.small' }}</th>
                  <th class="num">{{ 'Medium %' | t: 'staff.stateSubsidies.column.medium' }}</th>
                  <th></th>
                  <th>{{ 'Last changed' | t: 'staff.stateSubsidies.column.changed' }}</th>
                </tr></thead>
                <tbody>
                  @for (g of s.groups; track g.scheme) {
                    <tr class="ss-group"><td colspan="7">{{ schemeName(g.scheme) }}</td></tr>
                    @for (r of g.rows; track r.rule.level) {
                      @let label = rowLabel(s, r);
                      <tr [attr.data-row]="g.scheme + '-' + r.rule.level">
                        <td>{{ r.rule.name }}</td>
                        <td>
                          <label class="ss-switch form-switch">
                            <input type="checkbox" class="form-check-input" role="switch" [attr.aria-label]="label" [checked]="r.rule.on || r.pending" [disabled]="busy()" (change)="toggle(s, r, $any($event.target))" />
                            {{ r.pending ? ('Not saved' | t: 'staff.stateSubsidies.pending') : r.rule.on ? ('On' | t: 'staff.stateSubsidies.on') : ('Off' | t: 'staff.stateSubsidies.off') }}
                          </label>
                        </td>
                        @for (type of types; track type) {
                          <td class="num"><input type="number" min="0" max="100" step="0.01" class="form-control" [disabled]="busy()" [attr.aria-label]="label + ': ' + typeName(type) + ' %'" [attr.data-share]="type" [(ngModel)]="r.shares[type]" /></td>
                        }
                        <td>@if (changed(r) || r.pending) { <button type="button" class="btn btn-sm btn-primary" [disabled]="busy() || ((r.rule.on || r.pending) && noShare(r))" (click)="save(s, r, r.rule.on || r.pending)" data-save>{{ 'Save' | t: 'staff.stateSubsidies.saveButton' }}</button> }</td>
                        <td class="ss-by">
                          @if (r.pending) { <p class="ss-ask" role="status" data-ask>{{ 'Enter the state share (%), then press Save to switch it on.' | t: 'staff.stateSubsidies.ask.share' }}</p> }
                          @else if (r.rule.on && noShare(r)) { <p class="ss-ask" data-ask>{{ 'The share is 0%, so the state pays nothing. Enter the share and press Save, or switch it off.' | t: 'staff.stateSubsidies.ask.zero' }}</p> }
                          @if (r.rule.updatedBy) { {{ '{user}, {date}' | t: 'staff.stateSubsidies.changedBy' : { user: r.rule.updatedBy, date: when(r.rule.updatedOn) } }} } @else { — }
                        </td>
                      </tr>
                    }
                  }
                </tbody>
              </table>
            </div>
          </section>
        } @empty {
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
  protected readonly cards = signal<StateCard[]>([]);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected picked = '';

  /** The states that can still be added (one added on the page and not saved yet is a card already). */
  protected readonly others = computed(() => (this.data()?.others ?? []).filter((o) => !this.cards().some((c) => c.code === o.code)));

  constructor() {
    void this.load();
  }

  protected schemeName(scheme: StateScheme): string {
    return scheme === 'certification' ? t('staff.stateSubsidies.scheme.certification', 'Certification fee') : t('staff.stateSubsidies.scheme.handholding', 'Handholding fee (every milestone)');
  }

  protected typeName(type: UnitType): string {
    return type === 'micro' ? t('staff.stateSubsidies.type.micro', 'Micro') : type === 'small' ? t('staff.stateSubsidies.type.small', 'Small') : t('staff.stateSubsidies.type.medium', 'Medium');
  }

  protected rowLabel(s: StateCard, r: Row): string {
    return r.scheme === 'certification'
      ? t('staff.stateSubsidies.row.certification', '{state} subsidy for {level} certification', { state: s.name, level: r.rule.name })
      : t('staff.stateSubsidies.row.handholding', '{state} subsidy for {level} handholding', { state: s.name, level: r.rule.name });
  }

  protected onCount(s: StateCard): number {
    return s.groups.flatMap((g) => g.rows).filter((r) => r.rule.on).length;
  }

  protected changed(r: Row): boolean {
    return TYPES.some((k) => r.shares[k] !== r.rule[k]);
  }

  protected noShare(r: Row): boolean {
    return TYPES.every((k) => !r.shares[k]);
  }

  protected when(utc: string | null): string {
    return indianTime(utc);
  }

  /** A new state's card, every level off; it is kept once a level is saved. */
  protected addState(): void {
    const o = this.others().find((x) => x.code === this.picked);
    const levels = this.data()?.levels;
    if (!o || !levels) return;
    const empty = (l: { level: string; name: string }): StateLevelRule => ({ ...l, on: false, micro: 0, small: 0, medium: 0, updatedBy: null, updatedOn: null });
    this.cards.update((c) => [this.card({ ...o, certification: levels.certification.map(empty), handholding: levels.handholding.map(empty) }), ...c]);
    this.picked = '';
  }

  protected async toggle(s: StateCard, r: Row, box: HTMLInputElement): Promise<void> {
    const on = box.checked;
    if (r.pending) {
      r.pending = false;
      return;
    }
    if (on && this.noShare(r)) {
      r.pending = true;
      const micro = box.closest('tr')?.querySelector<HTMLInputElement>('[data-share="micro"]');
      micro?.focus();
      micro?.select();
      return;
    }
    if (!on) {
      const ok = await this.confirms.ask({
        title: t('staff.stateSubsidies.confirmOff.title', 'Switch This State Subsidy Off?'),
        message: t('staff.stateSubsidies.confirmOff.message', '{subsidy} will be off: units that have not paid yet pay the state\'s share themselves. Payments already made do not change. You can switch it on again at any time.', { subsidy: this.rowLabel(s, r) }),
        confirmLabel: t('staff.stateSubsidies.confirmOff.button', 'Switch Off'),
        danger: true,
      });
      if (!ok) {
        box.checked = true;
        return;
      }
    }
    if (!(await this.save(s, r, on))) box.checked = r.rule.on;
  }

  protected async save(s: StateCard, r: Row, on: boolean): Promise<boolean> {
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.api.saveStateSubsidy(s.code, r.scheme, r.rule.level, { on, ...r.shares }));
      r.pending = false;
      this.toast.success(res.message);
      await this.load();
      return true;
    } catch (err) {
      this.toast.error(t('staff.stateSubsidies.toast.notSaved', 'State subsidy not saved'), apiErrorMessage(err));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  /** Reads the settings again; shares typed in other rows and cards not saved yet stay. */
  private async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.api.stateSubsidies());
      const before = this.cards();
      const fresh = d.states.map((s) => this.card(s));
      for (const r of fresh.flatMap((c) => c.groups.flatMap((g) => g.rows.map((row) => ({ code: c.code, row }))))) {
        const old = before.find((c) => c.code === r.code)?.groups.flatMap((g) => g.rows).find((x) => x.scheme === r.row.scheme && x.rule.level === r.row.rule.level);
        if (old && (this.changed(old) || old.pending)) r.row.shares = old.shares;
        if (old?.pending && !r.row.rule.on) r.row.pending = true;
      }
      this.data.set(d);
      this.cards.set([...before.filter((c) => !fresh.some((f) => f.code === c.code)), ...fresh]);
      this.error.set('');
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  private card(s: StateRules): StateCard {
    const rows = (scheme: StateScheme, rules: StateLevelRule[]) =>
      ({ scheme, rows: rules.map((rule) => ({ scheme, rule, shares: { micro: rule.micro, small: rule.small, medium: rule.medium }, pending: false })) });
    return { code: s.code, name: s.name, groups: [rows('certification', s.certification), rows('handholding', s.handholding)] };
  }
}
