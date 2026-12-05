import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { MIS_TARGETS_API } from './mis.api';
import type { MisGoal, MisIndicator } from './mis-targets';

/** GET api/staff/mis-targets/cards (MisCardsController.CardView). */
export interface MisCardRow { cardId: number; goalId: number; code: string; name: string; headlineIndicatorId: number | null; sortOrder: number; isActive: boolean; indicatorIds: number[] }

interface CardForm { id: number | null; goalId: number | null; code: string; name: string; indicatorIds: number[]; headlineIndicatorId: number | null; sortOrder: number; isActive: boolean }

/**
 * 2026-12-05 (programme cards, migration 0141): MIS Targets → Programme cards. A card groups several indicators under a goal (its
 * category chip on the dashboard) and names the headline indicator it shows first; an indicator is on one card at most, and one on
 * no card is shown as a card of its own. The form opens in the right panel.
 */
@Component({
  selector: 'zed-mis-cards-admin',
  imports: [TextPipe, FormsModule, SideDrawer],
  template: `
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
    <section class="ca-box">
      <div class="ca-head">
        <h3>{{ 'Programme cards' | t: 'staff.mis.dashboard.tab.cards' }}</h3>
        <button type="button" class="btn btn-primary" [disabled]="!goals().length" (click)="add()">{{ 'Add card' | t: 'staff.mis.cards.admin.add' }}</button>
      </div>
      <p class="ca-muted">{{ 'An indicator on no card is shown on the dashboard as a card of its own.' | t: 'staff.mis.cards.admin.hint' }}</p>
      <table class="table table-zed ca-table">
        <thead><tr>
          <th>{{ 'Order' | t: 'staff.mis.targets.column.order' }}</th>
          <th>{{ 'Card' | t: 'staff.mis.cards.admin.card' }}</th>
          <th>{{ 'Category' | t: 'staff.mis.cards.admin.category' }}</th>
          <th>{{ 'Headline' | t: 'staff.mis.cards.admin.headline' }}</th>
          <th>{{ 'Indicators' | t: 'staff.mis.targets.tab.indicators' }}</th>
          <th>{{ 'Status' | t: 'staff.mis.targets.column.status' }}</th>
          <th></th>
        </tr></thead>
        <tbody>
          @for (c of cards(); track c.cardId) {
            <tr [attr.data-card]="c.code">
              <td>{{ c.sortOrder }}</td>
              <td>{{ c.name }}<small class="sub">{{ c.code }}</small></td>
              <td>{{ goalName(c.goalId) }}</td>
              <td>{{ indicatorName(c.headlineIndicatorId) }}</td>
              <td>{{ names(c.indicatorIds) }}</td>
              <td>{{ c.isActive ? ('On' | t: 'staff.mis.targets.on') : ('Off' | t: 'staff.mis.targets.off') }}</td>
              <td><button type="button" class="ca-link" (click)="edit(c)">{{ 'Edit' | t: 'staff.mis.targets.editButton' }}</button></td>
            </tr>
          } @empty {
            <tr><td colspan="7"><div class="no-data">{{ 'No cards yet' | t: 'staff.mis.cards.admin.none' }}</div></td></tr>
          }
        </tbody>
      </table>
    </section>

    @if (editing(); as f) {
      <zed-side-drawer id="mis-card-form" [title]="f.id === null ? ('Add card' | t: 'staff.mis.cards.admin.add') : ('Edit card' | t: 'staff.mis.cards.admin.edit')" (closed)="editing.set(null)">
        @if (formError()) { <div class="alert alert-danger" role="alert">{{ formError() }}</div> }
        <label class="form-label" for="ca-goal">{{ 'Category (goal)' | t: 'staff.mis.cards.admin.goal' }}</label>
        <select id="ca-goal" class="form-select" [(ngModel)]="f.goalId">
          @for (g of goals(); track g.goalId) { <option [ngValue]="g.goalId">{{ g.name }}</option> }
        </select>
        <div class="ca-pair">
          <div>
            <label class="form-label" for="ca-code">{{ 'Code' | t: 'staff.mis.targets.column.code' }}</label>
            <input id="ca-code" class="form-control" maxlength="40" [(ngModel)]="f.code" />
          </div>
          <div>
            <label class="form-label" for="ca-order">{{ 'Order' | t: 'staff.mis.targets.column.order' }}</label>
            <input id="ca-order" type="number" class="form-control" min="0" max="9999" [(ngModel)]="f.sortOrder" />
          </div>
        </div>
        <label class="form-label" for="ca-name">{{ 'Name' | t: 'staff.mis.cards.admin.name' }}</label>
        <input id="ca-name" class="form-control" maxlength="200" [(ngModel)]="f.name" />
        <fieldset>
          <legend class="form-label">{{ 'Indicators' | t: 'staff.mis.targets.tab.indicators' }}</legend>
          @for (i of indicators(); track i.indicatorId) {
            <label class="ca-check" [class.taken]="!!takenBy(i.indicatorId, f.id)">
              <input type="checkbox" [checked]="f.indicatorIds.includes(i.indicatorId)" [disabled]="!!takenBy(i.indicatorId, f.id)"
                     (change)="toggle(f, i.indicatorId, $any($event.target).checked)" />
              <span>{{ i.name }}<small class="sub">{{ goalName(i.goalId) }}@if (takenBy(i.indicatorId, f.id); as other) { · {{ 'on the card {card}' | t: 'staff.mis.cards.admin.taken' : { card: other } }} }</small></span>
            </label>
          }
        </fieldset>
        <label class="form-label" for="ca-headline">{{ 'Headline indicator' | t: 'staff.mis.cards.admin.headlineLabel' }}</label>
        <select id="ca-headline" class="form-select" [(ngModel)]="f.headlineIndicatorId">
          @for (id of f.indicatorIds; track id) { <option [ngValue]="id">{{ indicatorName(id) }}</option> }
        </select>
        <label class="ca-check ca-gap"><input type="checkbox" [(ngModel)]="f.isActive" /> <span>{{ 'Shown on the dashboard' | t: 'staff.mis.cards.admin.active' }}</span></label>
        <div drawer-foot class="ca-foot">
          @if (f.id !== null) { <button type="button" class="btn btn-outline-danger" [disabled]="busy()" (click)="remove(f.id, f.name)">{{ 'Remove' | t: 'staff.mis.mom.removeButton' }}</button> }
          <button type="button" class="btn btn-outline-secondary" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.mis.mom.cancelButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save(f)">{{ busy() ? ('Saving…' | t: 'staff.mis.mom.saving') : ('Save' | t: 'staff.mis.mom.saveButton') }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .ca-box { display: block; background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .06); padding: 12px 18px 16px; margin-bottom: 18px; }
    .ca-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; }
    .ca-head h3 { margin: 0; font-size: 15.5px; font-weight: 700; color: #17373b; }
    .ca-muted { margin: 6px 0 10px; font-size: 12.5px; color: #6f8487; }
    .ca-table { margin: 0; font-size: 12.5px; width: 100%; }
    .ca-table td, .ca-table th { padding: 6px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .sub { display: block; font-size: 11px; color: #6f8487; }
    .ca-link { border: 0; background: none; padding: 0; font-weight: 700; color: #24666b; }
    .form-label { display: block; margin: 10px 0 4px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .form-select, .form-control { font-size: 13px; }
    fieldset { border: 0; margin: 0; padding: 0; }
    .ca-check { display: flex; gap: 8px; align-items: flex-start; margin: 4px 0; font-size: 13px; color: #17373b; overflow-wrap: anywhere; }
    .ca-check input { margin-top: 3px; }
    .ca-check.taken { color: #8a9a9c; }
    .ca-gap { margin-top: 12px; }
    .ca-pair { display: grid; grid-template-columns: 1fr 1fr; gap: 0 12px; }
    .ca-foot { width: 100%; display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 10px; }
  `,
})
export class MisCardsAdmin {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  readonly goals = input.required<MisGoal[]>();
  readonly allIndicators = input.required<MisIndicator[]>({ alias: 'indicators' });

  protected readonly cards = signal<MisCardRow[]>([]);
  protected readonly editing = signal<CardForm | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly formError = signal('');

  /** The indicators in the goals' order. */
  protected readonly indicators = computed(() => {
    const order = new Map(this.goals().map((g) => [g.goalId, g.sortOrder]));
    return [...this.allIndicators()].sort((a, b) => (order.get(a.goalId) ?? 0) - (order.get(b.goalId) ?? 0) || a.sortOrder - b.sortOrder || a.name.localeCompare(b.name));
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.cards.set(await firstValueFrom(this.http.get<MisCardRow[]>(`${MIS_TARGETS_API}/cards`)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected goalName(id: number | null): string {
    return this.goals().find((g) => g.goalId === id)?.name ?? '–';
  }

  protected indicatorName(id: number | null): string {
    return this.allIndicators().find((i) => i.indicatorId === id)?.name ?? '–';
  }

  protected names(ids: number[]): string {
    return ids.map((id) => this.indicatorName(id)).join(', ');
  }

  /** The other card an indicator is on, else ''. */
  protected takenBy(indicatorId: number, cardId: number | null): string {
    return this.cards().find((c) => c.cardId !== cardId && c.indicatorIds.includes(indicatorId))?.name ?? '';
  }

  protected add(): void {
    this.formError.set('');
    this.editing.set({ id: null, goalId: this.goals()[0]?.goalId ?? null, code: '', name: '', indicatorIds: [], headlineIndicatorId: null, sortOrder: (this.cards().length + 1) * 10, isActive: true });
  }

  protected edit(c: MisCardRow): void {
    this.formError.set('');
    this.editing.set({ id: c.cardId, goalId: c.goalId, code: c.code, name: c.name, indicatorIds: [...c.indicatorIds], headlineIndicatorId: c.headlineIndicatorId, sortOrder: c.sortOrder, isActive: c.isActive });
  }

  protected toggle(f: CardForm, id: number, on: boolean): void {
    f.indicatorIds = on ? [...new Set([...f.indicatorIds, id])] : f.indicatorIds.filter((x) => x !== id);
    if (f.headlineIndicatorId === null || !f.indicatorIds.includes(f.headlineIndicatorId)) f.headlineIndicatorId = f.indicatorIds[0] ?? null;
  }

  protected async save(f: CardForm): Promise<void> {
    this.busy.set(true);
    this.formError.set('');
    try {
      const body = { goalId: f.goalId, code: f.code, name: f.name, headlineIndicatorId: f.headlineIndicatorId, indicatorIds: f.indicatorIds, sortOrder: f.sortOrder, isActive: f.isActive };
      const r = await firstValueFrom(f.id === null
        ? this.http.post<MessageResponse>(`${MIS_TARGETS_API}/cards`, body)
        : this.http.put<MessageResponse>(`${MIS_TARGETS_API}/cards/${f.id}`, body));
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(id: number, name: string): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.mis.cards.admin.removeTitle', 'Remove the card {name}?', { name }),
      message: t('staff.mis.cards.admin.removeMessage', 'Its indicators are shown as cards of their own.'),
      confirmLabel: t('staff.mis.mom.removeButton', 'Remove'),
      danger: true,
    }))) return;
    this.busy.set(true);
    try {
      this.success.set((await firstValueFrom(this.http.delete<MessageResponse>(`${MIS_TARGETS_API}/cards/${id}`))).message);
      this.editing.set(null);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
