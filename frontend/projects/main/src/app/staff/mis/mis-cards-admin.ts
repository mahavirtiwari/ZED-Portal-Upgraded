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
import { MisUi } from './mis-ui';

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
  hostDirectives: [MisUi],
  template: `
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
    <section class="mx-card">
      <div class="mx-card-h">
        <h3>{{ 'Programme cards' | t: 'staff.mis.dashboard.tab.cards' }}</h3>
        <span class="mx-hint">{{ 'An indicator on no card is shown on the dashboard as a card of its own.' | t: 'staff.mis.cards.admin.hint' }}</span>
        <div class="mx-right"><button type="button" class="btn btn-primary mx-btn" [disabled]="!goals().length" (click)="add()"><svg class="mx-ico" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 5v14M5 12h14" /></svg>{{ 'Add card' | t: 'staff.mis.cards.admin.add' }}</button></div>
      </div>
      <div class="mx-card-b flush">
      <table class="table table-zed mx-table">
        <thead><tr>
          <th style="width: 80px">{{ 'Order' | t: 'staff.mis.targets.column.order' }}</th>
          <th>{{ 'Card' | t: 'staff.mis.cards.admin.card' }}</th>
          <th>{{ 'Category' | t: 'staff.mis.cards.admin.category' }}</th>
          <th style="width: 42%">{{ 'Indicators' | t: 'staff.mis.targets.tab.indicators' }}</th>
          <th>{{ 'Status' | t: 'staff.mis.targets.column.status' }}</th>
          <th style="width: 80px"><span class="visually-hidden">{{ 'Edit' | t: 'staff.mis.targets.editButton' }}</span></th>
        </tr></thead>
        <tbody>
          @for (c of cards(); track c.cardId) {
            <tr [attr.data-card]="c.code" [class.off]="!c.isActive">
              <td>{{ c.sortOrder }}</td>
              <td><b>{{ c.name }}</b><span class="mx-tags"><span class="mx-tag code">{{ c.code }}</span></span></td>
              <td>{{ goalName(c.goalId) }}</td>
              <td><span class="mx-tags">@for (id of ordered(c); track id) { <span class="mx-tag" [class.head]="id === c.headlineIndicatorId">@if (id === c.headlineIndicatorId) { ★ }{{ indicatorName(id) }}</span> }</span></td>
              <td><span class="mx-st" [class.on]="c.isActive">{{ c.isActive ? ('On' | t: 'staff.mis.targets.on') : ('Off' | t: 'staff.mis.targets.off') }}</span></td>
              <td><button type="button" class="btn btn-primary mx-xs ca-link" (click)="edit(c)">{{ 'Edit' | t: 'staff.mis.targets.editButton' }}</button></td>
            </tr>
          } @empty {
            <tr><td colspan="6"><div class="no-data">{{ 'No cards yet' | t: 'staff.mis.cards.admin.none' }}</div></td></tr>
          }
        </tbody>
      </table>
      </div>
      <p class="mx-card-f">{{ '★ the headline: the figure the card shows first.' | t: 'staff.mis.cards.admin.headlineKey' }}</p>
    </section>

    @if (editing(); as f) {
      <zed-side-drawer id="mis-card-form" tone="teal" [title]="f.id === null ? ('Add card' | t: 'staff.mis.cards.admin.add') : ('Edit card' | t: 'staff.mis.cards.admin.edit')"
                       [subtitle]="'Programme card on the dashboard' | t: 'staff.mis.cards.admin.subtitle'" (closed)="editing.set(null)">
        @if (formError()) { <div class="alert alert-danger" role="alert">{{ formError() }}</div> }
        <div class="mx-fs">
          <div class="mx-fst"><span class="n">1</span>{{ 'Card' | t: 'staff.mis.cards.admin.card' }}</div>
          <label class="form-label first" for="ca-goal">{{ 'Category (goal)' | t: 'staff.mis.cards.admin.goal' }}</label>
          <select id="ca-goal" class="form-select" [(ngModel)]="f.goalId">
            @for (g of goals(); track g.goalId) { <option [ngValue]="g.goalId">{{ g.name }}</option> }
          </select>
          <div class="mx-two">
            <div><label class="form-label" for="ca-code">{{ 'Code' | t: 'staff.mis.targets.column.code' }}</label>
              <input id="ca-code" class="form-control" maxlength="40" [(ngModel)]="f.code" /></div>
            <div><label class="form-label" for="ca-order">{{ 'Order' | t: 'staff.mis.targets.column.order' }}</label>
              <input id="ca-order" type="number" class="form-control" min="0" max="9999" [(ngModel)]="f.sortOrder" /></div>
          </div>
          <label class="form-label" for="ca-name">{{ 'Name' | t: 'staff.mis.cards.admin.name' }}</label>
          <input id="ca-name" class="form-control" maxlength="200" [(ngModel)]="f.name" />
        </div>
        <div class="mx-fs">
          <div class="mx-fst"><span class="n">2</span>{{ 'Indicators and headline' | t: 'staff.mis.cards.admin.indicatorsBox' }}</div>
          <label class="visually-hidden" for="ca-search">{{ 'Search indicators' | t: 'staff.mis.cards.admin.search' }}</label>
          <input id="ca-search" type="search" class="form-control" [placeholder]="'Search indicators' | t: 'staff.mis.cards.admin.search'" [ngModel]="search()" (ngModelChange)="search.set($event)" />
          @for (g of grouped(); track g.goalId) {
            <div class="form-label">{{ g.goalName }}</div>
            @for (i of g.items; track i.indicatorId) {
              <div class="ca-line" [class.taken]="!!takenBy(i.indicatorId, f.id)">
                <label class="ca-check">
                  <input type="checkbox" [checked]="f.indicatorIds.includes(i.indicatorId)" [disabled]="!!takenBy(i.indicatorId, f.id)"
                         (change)="toggle(f, i.indicatorId, $any($event.target).checked)" />
                  <span>{{ i.name }}@if (takenBy(i.indicatorId, f.id); as other) { <small class="sub">{{ 'on the card {card}' | t: 'staff.mis.cards.admin.taken' : { card: other } }}</small> }</span>
                </label>
                @if (f.indicatorIds.includes(i.indicatorId)) {
                  <label class="ca-head"><input type="radio" name="ca-headline" [checked]="f.headlineIndicatorId === i.indicatorId" (change)="f.headlineIndicatorId = i.indicatorId" />{{ 'Headline' | t: 'staff.mis.cards.admin.headline' }}</label>
                }
              </div>
            }
          } @empty {
            <p class="mx-help">{{ 'No indicator matches' | t: 'staff.mis.targets.noMatch' }}</p>
          }
        </div>
        <div class="form-check form-switch mx-check"><input id="ca-active" type="checkbox" role="switch" class="form-check-input" [(ngModel)]="f.isActive" />
          <label class="form-check-label" for="ca-active">{{ 'Shown on the dashboard' | t: 'staff.mis.cards.admin.active' }}</label></div>
        <div drawer-foot class="mx-foot">
          @if (f.id !== null) { <button type="button" class="btn mx-btn mx-red mx-left" [disabled]="busy()" (click)="remove(f.id, f.name)">{{ 'Remove' | t: 'staff.mis.mom.removeButton' }}</button> }
          <button type="button" class="btn btn-light mx-btn" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.mis.mom.cancelButton' }}</button>
          <button type="button" class="btn btn-primary mx-btn" [disabled]="busy()" (click)="save(f)">{{ busy() ? ('Saving…' | t: 'staff.mis.mom.saving') : ('Save' | t: 'staff.mis.mom.saveButton') }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .ca-line { display: flex; align-items: center; gap: 10px; padding: 5px 0; border-bottom: 1px solid #f0f4f4; font-size: 13px; }
    .ca-line.taken { color: #6f8487; }
    .ca-check { display: flex; flex: 1; align-items: flex-start; gap: 10px; min-width: 0; margin: 0; overflow-wrap: anywhere; }
    .ca-check input { margin-top: 3px; accent-color: var(--zt-dark); }
    .ca-head { display: inline-flex; flex: none; align-items: center; gap: 6px; margin: 0; padding: 2px 10px; border: 1px solid #c9d8d9; border-radius: 14px; font-size: 12px; font-weight: 600; cursor: pointer; }
    .ca-head:has(input:checked) { border-color: var(--zt-dark); background: var(--zt-tint-2); color: var(--zt-dark); }
    .ca-head input { accent-color: var(--zt-dark); }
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
  /** 2026-12-12 (approved redesign): the card form's indicator search. */
  protected readonly search = signal('');

  /** The indicators in the goals' order. */
  protected readonly indicators = computed(() => {
    const order = new Map(this.goals().map((g) => [g.goalId, g.sortOrder]));
    return [...this.allIndicators()].sort((a, b) => (order.get(a.goalId) ?? 0) - (order.get(b.goalId) ?? 0) || a.sortOrder - b.sortOrder || a.name.localeCompare(b.name));
  });

  /** The indicators of the card form, grouped by goal, as the search leaves them. */
  protected readonly grouped = computed(() => {
    const q = this.search().trim().toLowerCase();
    const groups: { goalId: number; goalName: string; items: MisIndicator[] }[] = [];
    for (const i of this.indicators()) {
      if (q && !i.name.toLowerCase().includes(q) && !i.code.toLowerCase().includes(q)) continue;
      let g = groups.find((x) => x.goalId === i.goalId);
      if (!g) groups.push((g = { goalId: i.goalId, goalName: this.goalName(i.goalId), items: [] }));
      g.items.push(i);
    }
    return groups;
  });

  constructor() {
    void this.load();
  }

  /** A card's indicators with the headline first. */
  protected ordered(c: MisCardRow): number[] {
    return [...c.indicatorIds].sort((a, b) => Number(b === c.headlineIndicatorId) - Number(a === c.headlineIndicatorId));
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
    this.search.set('');
    this.editing.set({ id: null, goalId: this.goals()[0]?.goalId ?? null, code: '', name: '', indicatorIds: [], headlineIndicatorId: null, sortOrder: (this.cards().length + 1) * 10, isActive: true });
  }

  protected edit(c: MisCardRow): void {
    this.formError.set('');
    this.search.set('');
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
