import { NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ADMIN_COUNTERS_API, counterName, shown } from '../../public/counters/counters.model';

/** GET api/staff/public-website/counters (PublicCountersAdminController). */
export interface CounterItem { key: string; name: string | null; on: boolean; total: number }
export interface CounterSettings { on: boolean; split: boolean; states: boolean; at: string | null; counters: CounterItem[]; benefits: CounterItem[] }

const PAGE = 'page';
const SPLIT = 'split';
const STATES = 'states';
const BENEFITS = 'benefits';

/** The switches of the public counters page; nothing is saved (or shown to anybody) before Save. */
@Component({
  selector: 'zed-public-counters-settings',
  imports: [TextPipe, NgTemplateOutlet],
  template: `
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
    @if (settings(); as s) {
      <section class="zed-card pc-main">
        <div>
          <h5>{{ 'Public counters' | t: 'staff.publicCounters.title' }}</h5>
          <p>{{ on(page) ? ('Everybody can see the counters, without login.' | t: 'staff.publicCounters.onNote')
            : ('Nobody outside can see the counters. Only the Admin can preview them. Keep this off until the ZED website is connected.' | t: 'staff.publicCounters.offNote') }}</p>
        </div>
        <div class="pc-acts">
          <a class="btn btn-primary" [href]="s.on ? '/zed-in-numbers' : '/staff/public-website/counters-preview'" target="_blank" rel="noopener">{{ s.on ? ('Open the public page' | t: 'staff.publicCounters.openButton') : ('Preview the page' | t: 'staff.publicCounters.previewButton') }}</a>
          <ng-container [ngTemplateOutlet]="sw" [ngTemplateOutletContext]="{ key: page, name: ('Public counters' | t: 'staff.publicCounters.title'), yes: ('On' | t: 'staff.publicCounters.on'), no: ('Off' | t: 'staff.publicCounters.off') }" />
        </div>
      </section>

      <section class="zed-card pc-card">
        <h5>{{ 'Counters' | t: 'staff.publicCounters.counters.title' }}</h5>
        <p>{{ 'A counter that is switched off is not sent out at all.' | t: 'staff.publicCounters.counters.note' }}</p>
        <table class="table table-zed pc-table">
          <thead><tr>
            <th>{{ 'Counter' | t: 'staff.publicCounters.column.counter' }}</th><th>{{ 'How it is counted' | t: 'staff.publicCounters.column.how' }}</th>
            <th>{{ 'Number now' | t: 'staff.publicCounters.column.number' }}</th><th>{{ 'On the public page' | t: 'staff.publicCounters.column.shown' }}</th>
          </tr></thead>
          <tbody>
            @for (c of s.counters; track c.key) {
              <tr [attr.data-item]="c.key">
                <td>{{ name(c) }}</td><td class="how">{{ how(c.key) }}</td><td class="now">{{ amount(c) }}</td>
                <td class="tog"><ng-container [ngTemplateOutlet]="sw" [ngTemplateOutletContext]="{ key: c.key, name: name(c), yes: words().shown, no: words().hidden }" /></td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="zed-card pc-card">
        <h5>{{ 'Inside the subsidy and benefits counter' | t: 'staff.publicCounters.benefits.title' }}</h5>
        <p>{{ 'The total adds only the benefits that are shown. A new incentive scheme gets its own line here, hidden until you show it.' | t: 'staff.publicCounters.benefits.note' }}</p>
        <table class="table table-zed pc-table">
          <thead><tr>
            <th>{{ 'Benefit' | t: 'staff.publicCounters.column.benefit' }}</th><th>{{ 'How it is counted' | t: 'staff.publicCounters.column.how' }}</th>
            <th>{{ 'Amount now' | t: 'staff.publicCounters.column.amount' }}</th><th>{{ 'On the public page' | t: 'staff.publicCounters.column.shown' }}</th>
          </tr></thead>
          <tbody>
            @for (b of s.benefits; track b.key) {
              <tr [attr.data-item]="b.key">
                <td>{{ name(b) }}@if (!on(benefitsKey)) { <small>{{ 'Hidden because the whole counter is hidden' | t: 'staff.publicCounters.benefits.allHidden' }}</small> }</td>
                <td class="how">{{ how(b.key) }}</td><td class="now">{{ amount(b) }}</td>
                <td class="tog"><ng-container [ngTemplateOutlet]="sw" [ngTemplateOutletContext]="{ key: b.key, name: name(b), yes: words().shown, no: words().hidden, off: !on(benefitsKey) }" /></td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="zed-card pc-card">
        <h5>{{ 'Details of the counters' | t: 'staff.publicCounters.details.title' }}</h5>
        <p>{{ 'These apply to every counter that is switched on.' | t: 'staff.publicCounters.details.note' }}</p>
        <table class="table table-zed pc-table">
          <thead><tr>
            <th>{{ 'Detail' | t: 'staff.publicCounters.column.detail' }}</th><th colspan="2">{{ 'What people see' | t: 'staff.publicCounters.column.people' }}</th><th>{{ 'On the public page' | t: 'staff.publicCounters.column.shown' }}</th>
          </tr></thead>
          <tbody>
            <tr data-item="split">
              <td>{{ 'Manufacturing and Services' | t: 'staff.publicCounters.details.split' }}</td>
              <td class="how" colspan="2">{{ 'Each number is also shown separately for Manufacturing and for Services.' | t: 'staff.publicCounters.details.splitHow' }}</td>
              <td class="tog"><ng-container [ngTemplateOutlet]="sw" [ngTemplateOutletContext]="{ key: split, name: ('Manufacturing and Services' | t: 'staff.publicCounters.details.split'), yes: words().shown, no: words().hidden }" /></td>
            </tr>
            <tr data-item="states">
              <td>{{ 'State-wise numbers' | t: 'staff.publicCounters.details.states' }}</td>
              <td class="how" colspan="2">{{ 'A click on a counter or a benefit shows its numbers on the map of India and in the table.' | t: 'staff.publicCounters.details.statesHow' }}</td>
              <td class="tog"><ng-container [ngTemplateOutlet]="sw" [ngTemplateOutletContext]="{ key: states, name: ('State-wise numbers' | t: 'staff.publicCounters.details.states'), yes: words().shown, no: words().hidden }" /></td>
            </tr>
          </tbody>
        </table>
      </section>

      <p class="pc-note"><b>{{ counted() }}</b> {{ 'The numbers are counted again every hour, from 6:00 AM to 10:00 PM.' | t: 'staff.publicCounters.everyHour' }}</p>
      <div class="zed-card pc-save">
        <p role="status">{{ status() }}</p>
        <div>
          <button type="button" class="btn btn-secondary" [disabled]="busy() || !changes()" (click)="undo()">{{ 'Undo changes' | t: 'staff.publicCounters.undoButton' }}</button>
          <button type="button" class="btn btn-primary" data-save [disabled]="busy() || !changes()" (click)="save()">{{ 'Save' | t: 'staff.publicCounters.saveButton' }}</button>
        </div>
      </div>
    } @else if (busy()) {
      <p class="pc-note">{{ 'Loading…' | t: 'staff.publicCounters.loading' }}</p>
    }

    <ng-template #sw let-key="key" let-name="name" let-yes="yes" let-no="no" let-off="off">
      <label class="pc-sw form-switch">
        <input type="checkbox" role="switch" class="form-check-input" [attr.data-sw]="key" [attr.aria-label]="name" [checked]="on(key) && !off" [disabled]="!!off || busy()" (change)="set(key, $any($event.target).checked)" />
        <span>{{ on(key) && !off ? yes : no }}</span>
      </label>
    </ng-template>
  `,
  styles: `
    h5 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink, #174a4e); }
    p { margin: 2px 0 0; color: #56676a; }
    .pc-main { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; margin: 0 0 20px; padding: 16px 20px; > div:first-child { flex: 1 1 300px; } }
    .pc-acts { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 24px; }
    .pc-card { margin: 0 0 20px; padding: 0; overflow: hidden; > h5 { padding: 16px 20px 0; } > p { padding: 0 20px 14px; } }
    .pc-table { width: 100%; margin: 0; }
    .pc-table td { padding: 11px 14px; vertical-align: middle; overflow-wrap: anywhere; } .pc-table th { padding: 11px 14px; }
    .pc-table td:first-child { width: 24%; font-weight: 700; color: var(--zt-ink, #174a4e); } .pc-table :is(td, th):first-child { padding-left: 20px; }
    .pc-table small { display: block; font-size: 12.5px; font-weight: 400; color: #8a5a00; }
    .now { width: 150px; font-weight: 600; font-variant-numeric: tabular-nums; } .tog { width: 170px; }
    .pc-sw { display: inline-flex; align-items: center; gap: 10px; min-height: 32px; margin: 0; padding: 0; font-weight: 600; cursor: pointer; }
    .pc-sw .form-check-input { float: none; width: 2.8em; height: 1.5em; margin: 0; cursor: pointer; } .pc-sw .form-check-input:checked { background-color: #2c4f54; border-color: #2c4f54; }
    .pc-sw span { min-width: 52px; }
    .pc-note { margin: 0 0 20px; padding: 14px 18px; border: 1px solid #c9dfe1; border-radius: 10px; background: #f7fbfb; } .pc-note b { display: block; color: var(--zt-ink, #174a4e); }
    .pc-save { position: sticky; bottom: 0; z-index: 4; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; margin: 0; padding: 14px 20px; box-shadow: 0 -6px 20px rgb(16 44 48 / 10%); p { margin: 0; } > div { display: flex; gap: 8px; } }
    @media (max-width: 767.98px) {
      .pc-acts { width: 100%; justify-content: space-between; }
      .pc-table, .pc-table tbody { display: block; } .pc-table thead { display: none; }
      .pc-table tr { display: grid; grid-template-columns: 1fr auto; gap: 4px 14px; padding: 14px 16px; border-top: 1px solid #e3eaeb; }
      .pc-table tbody td, .pc-table tbody td:first-child { display: block; width: auto; padding: 0 !important; border: 0 !important; }
      .pc-table .how, .pc-table .now { grid-column: 1 / -1; font-size: 13px; color: #56676a; } .pc-table .tog { grid-row: 1; grid-column: 2; }
      .pc-card > h5 { padding: 14px 16px 0; } .pc-card > p { padding: 0 16px 14px; } .pc-save > div { width: 100%; } .pc-save .btn { flex: 1; }
    }
  `,
})
export class PublicCountersSettings {
  private readonly http = inject(HttpClient);

  protected readonly page = PAGE;
  protected readonly split = SPLIT;
  protected readonly states = STATES;
  protected readonly benefitsKey = BENEFITS;
  protected readonly settings = signal<CounterSettings | null>(null);
  /** The switches as saved and as changed here, by key. */
  private readonly saved = signal<Record<string, boolean>>({});
  private readonly draft = signal<Record<string, boolean>>({});
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly changes = computed(() => Object.keys(this.draft()).filter((k) => this.draft()[k] !== this.saved()[k]).length);
  protected readonly words = computed(() => ({ shown: t('staff.publicCounters.shown', 'Shown'), hidden: t('staff.publicCounters.hidden', 'Hidden') }));

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    try {
      const s = await firstValueFrom(this.http.get<CounterSettings>(ADMIN_COUNTERS_API));
      const now: Record<string, boolean> = { [PAGE]: s.on, [SPLIT]: s.split, [STATES]: s.states };
      for (const i of [...s.counters, ...s.benefits]) now[i.key] = i.on;
      this.settings.set(s);
      this.saved.set(now);
      this.draft.set({ ...now });
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected on(key: string): boolean {
    return !!this.draft()[key];
  }
  protected set(key: string, on: boolean): void {
    this.draft.update((d) => ({ ...d, [key]: on }));
    this.success.set('');
    this.error.set('');
  }
  protected undo(): void {
    this.draft.set({ ...this.saved() });
  }

  protected async save(): Promise<void> {
    const s = this.settings();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(ADMIN_COUNTERS_API, {
        on: this.on(PAGE), split: this.on(SPLIT), states: this.on(STATES), items: [...s.counters, ...s.benefits].map((i) => ({ key: i.key, on: this.on(i.key) })),
      }));
      await this.load();
      this.success.set(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected name(i: CounterItem): string {
    return counterName(i.key, i.name);
  }

  /** The number now; the money counter's is the sum of the benefits switched on here. */
  protected amount(i: CounterItem): string {
    const s = this.settings()!;
    const benefits = i.key === BENEFITS;
    const total = benefits ? s.benefits.filter((b) => this.on(b.key)).reduce((a, b) => a + b.total, 0) : i.total;
    return shown({ money: benefits || s.benefits.includes(i), total }, total);
  }

  protected how(key: string): string {
    switch (key) {
      case 'registered': return t('staff.publicCounters.how.registered', 'Every unit registered on the portal, without the three test units. Each takes the ZED pledge when it registers.');
      case 'benefits': return t('staff.publicCounters.how.benefits', 'All the benefits shown in the next table together.');
      case 'bronze': return t('staff.publicCounters.how.bronze', 'Units that got a Bronze certificate. Each unit is counted once, also while its renewal is running.');
      case 'silver': return t('staff.publicCounters.how.silver', 'Units that got a Silver certificate. Each unit is counted once, also while its renewal is running.');
      case 'gold': return t('staff.publicCounters.how.gold', 'Units that got a Gold certificate. Each unit is counted once, also while its renewal is running.');
      case 'zedx': return t('staff.publicCounters.how.zedx', 'Units that got a ZED-X (export) certificate. Each unit is counted once, also while its renewal is running.');
      case 'fee-certification': return t('staff.publicCounters.how.feeCertification', 'The real fee of each payment, less what the unit paid. Central and state share together.');
      case 'fee-handholding': return t('staff.publicCounters.how.feeHandholding', 'The real fee of each milestone payment, less what the unit paid. Central and state share together.');
      case 'fee-surveillance': return t('staff.publicCounters.how.feeSurveillance', 'The real fee of each payment, less what the unit paid.');
      case 'joining-reward': return t('staff.publicCounters.how.joiningReward', 'The reward taken off a fee.');
      case 'fa':
      case 'tu': return t('staff.publicCounters.how.paid', 'The amounts paid to the units.');
      default: return t('staff.publicCounters.how.scheme', 'The amounts paid to the units. This is a scheme defined by the Admin.');
    }
  }

  protected counted(): string {
    const at = this.settings()?.at;
    if (!at) return t('staff.publicCounters.notCounted', 'Not counted yet.');
    const d = new Date(at);
    const time = d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) + ', ' + d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
    return t('staff.publicCounters.lastCounted', 'Last counted on {time}.', { time });
  }

  protected status(): string {
    const n = this.changes();
    if (n === 1) return t('staff.publicCounters.status.one', '1 change is not saved yet.');
    if (n) return t('staff.publicCounters.status.many', '{n} changes are not saved yet.', { n });
    return this.saved()[PAGE] ? t('staff.publicCounters.status.savedOn', 'All changes are saved. They show on the public page within a minute.')
      : t('staff.publicCounters.status.savedOff', 'All changes are saved. The public counters are off.');
  }
}
