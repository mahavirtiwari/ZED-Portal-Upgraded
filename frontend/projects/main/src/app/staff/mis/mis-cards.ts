import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ExportSheet } from '../table-export';
import { MIS_DASHBOARD_API, MisCardItem, MisCardView, MisCardsResponse, cardStatusText, directionText, fyLabel, kindText, misAmount, misMonths, misPercent } from './mis.api';
import { MisUi } from './mis-ui';

/**
 * 2026-12-05 (programme cards, migration 0141): the dashboard's "Programme cards" tab. A card groups several indicators of a goal
 * (its category chip), e.g. "ZED Silver Assessment"; it shows its headline indicator's year-to-date achieved against the year-to-date
 * and the annual target with the status chip (On track / Behind / At risk from the indicator's RAG limits), and its pick list
 * switches to another of its indicators. An indicator on no card is a card of its own. The Admin sets the cards on MIS Targets.
 */
@Component({
  selector: 'zed-mis-cards',
  imports: [TextPipe, FormsModule, RouterLink],
  templateUrl: './mis-cards.html',
  hostDirectives: [MisUi],
})
export class MisCards {
  private readonly http = inject(HttpClient);

  /** 2026-12-12: an editor gets "Set target" on a card without a target. */
  readonly canEdit = input(false);
  readonly data = signal<MisCardsResponse | null>(null);
  readonly loading = signal(false);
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
  protected readonly directionText = directionText;
  protected readonly kindText = kindText;

  /** 2026-12-12: every card of the year (the dashboard's tab count). */
  readonly allCards = computed(() => this.data()?.cards ?? []);

  /** 2026-12-09: the year and state picked, as the printable page's query (the dashboard's Download PDF). */
  readonly query = computed<Record<string, string>>(() => {
    const q: Record<string, string> = {};
    if (this.fy()) q['fy'] = String(this.fy());
    if (this.state()) q['state'] = this.state();
    if (this.goal()) q['goal'] = String(this.goal());
    return q;
  });

  /** 2026-12-09: the cards shown, one row per indicator, as an Excel sheet (the dashboard's Export to Excel). */
  sheet(): ExportSheet | null {
    const d = this.data();
    if (!d) return null;
    return {
      name: t('staff.mis.cards.exportSheet', 'Programme cards'),
      columns: [
        t('staff.mis.column.goal', 'Goal'), t('staff.mis.cards.column.card', 'Card'), t('staff.mis.column.indicator', 'Indicator'), t('staff.mis.column.owner', 'Owner'),
        t('staff.mis.cards.ytdAchieved', 'Achieved (YTD)'), t('staff.mis.cards.ytdTarget', 'Target (YTD)'), t('staff.mis.cards.annualTarget', 'Annual target'),
        t('staff.mis.column.percent', '%'), t('staff.mis.column.rag', 'RAG'), t('staff.mis.column.direction', 'Better when'),
      ],
      rows: this.cards().flatMap((c) => c.items.map((i) => [c.goalName, c.name, i.name, i.ownerName, i.ytdAchieved, i.ytdTarget, i.annualTarget, i.percent,
        cardStatusText(i.rag, i.annualTarget), directionText(i.direction)])),
    };
  }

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

  async load(): Promise<void> {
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

  /** The cards of a goal (its chip's count). */
  protected countOf(code: string): number {
    const id = Number(code);
    return this.allCards().filter((c) => c.goalId === id).length;
  }

  /** 2026-12-12 (approved redesign): the month bars, April to March: the current month dark, the months to come flat. */
  protected bars(i: MisCardItem): { height: number; current: boolean; future: boolean; label: string; short: string }[] | null {
    const values = i.months;
    const fy = this.data()?.fyStart;
    if (!values?.length || !fy) return null;
    const months = misMonths(fy);
    const known = values.filter((v): v is number => v !== null);
    const top = Math.max(0, ...known.map((v) => Math.abs(v)));
    const last = values.reduce((at, v, n) => (v !== null ? n : at), -1);
    return values.map((v, n) => ({
      height: v === null ? 0 : top ? Math.max(4, Math.round((Math.abs(v) / top) * 100)) : 4,
      current: n === last,
      future: v === null,
      label: `${months[n]?.label ?? ''}: ${misAmount(v, i.unit)}`,
      short: (months[n]?.label ?? '').slice(0, 3),
    }));
  }

  protected goalId(code: string): number {
    return Number(code);
  }
}
