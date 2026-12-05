import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { MIS_DASHBOARD_API, MisCardItem, MisCardView, MisCardsResponse, cardStatusText, fyLabel, misAmount, misPercent } from './mis.api';

/**
 * 2026-12-05 (programme cards, migration 0140): the dashboard's "Programme cards" tab. A card groups several indicators of a goal
 * (its category chip), e.g. "ZED Silver Assessment"; it shows its headline indicator's year-to-date achieved against the year-to-date
 * and the annual target with the status chip (On track / Behind / At risk from the indicator's RAG limits), and its pick list
 * switches to another of its indicators. An indicator on no card is a card of its own. The Admin sets the cards on MIS Targets.
 */
@Component({
  selector: 'zed-mis-cards',
  imports: [TextPipe, FormsModule],
  templateUrl: './mis-cards.html',
  styleUrl: './mis-cards.scss',
})
export class MisCards {
  private readonly http = inject(HttpClient);

  protected readonly data = signal<MisCardsResponse | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly fy = signal<number | null>(null);
  protected readonly state = signal('');
  /** The category chip picked (a goal's id; 0 = all). */
  protected readonly goal = signal(0);
  /** The indicator each card shows (by the card's key); none = its headline. */
  protected readonly picked = signal<Record<string, number>>({});

  protected readonly amount = misAmount;
  protected readonly percent = misPercent;
  protected readonly status = cardStatusText;
  protected readonly fyLabel = fyLabel;

  protected readonly cards = computed(() => {
    const g = this.goal();
    return (this.data()?.cards ?? []).filter((c) => !g || c.goalId === g);
  });

  protected readonly asOf = computed(() => {
    const d = this.data();
    return d?.asOf ? t('staff.mis.cards.asOf', '{fy} · year to date on {date}', { fy: d.fyLabel, date: formatDate(d.asOf, 'd MMM yyyy', 'en-US') }) : '';
  });

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const params: Record<string, string> = {};
      if (this.fy()) params['fy'] = String(this.fy());
      if (this.state()) params['state'] = this.state();
      const d = await firstValueFrom(this.http.get<MisCardsResponse>(`${MIS_DASHBOARD_API}/cards`, { params }));
      this.data.set(d);
      this.fy.set(d.fyStart);
      if (this.goal() && !d.goals.some((g) => Number(g.code) === this.goal())) this.goal.set(0);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected setFy(value: number): void {
    this.fy.set(Number(value) || null);
    void this.load();
  }

  protected setState(value: string): void {
    this.state.set(value ?? '');
    void this.load();
  }

  protected key(c: MisCardView): string {
    return c.cardId !== null ? `c${c.cardId}` : `i${c.headlineIndicatorId}`;
  }

  /** The indicator the card shows. */
  protected shown(c: MisCardView): MisCardItem {
    const id = this.picked()[this.key(c)];
    return c.items.find((i) => i.indicatorId === id) ?? c.items[0];
  }

  protected pick(c: MisCardView, id: number): void {
    this.picked.set({ ...this.picked(), [this.key(c)]: Number(id) });
  }

  /** The progress bar's width: the year-to-date percentage, at most 100. */
  protected width(i: MisCardItem): number {
    return i.percent === null ? 0 : Math.max(0, Math.min(100, i.percent));
  }

  protected goalId(code: string): number {
    return Number(code);
  }
}
