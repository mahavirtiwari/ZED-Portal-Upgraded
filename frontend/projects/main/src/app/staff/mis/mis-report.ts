import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, InjectionToken, computed, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ShowAllState } from '../show-all';
import { TextPipe, t } from '../../content/page-text';
import {
  MIS_DASHBOARD_API, MIS_MEETINGS_API, MisCardsResponse, MisDashboardResponse, MisMeetingsResponse, actionStatusText, cardStatusText, dayText, directionText, kindText,
  misAmount, misFilterOf, misPercent, misQuery, monthLabel, ragText,
} from './mis.api';

/** Opens the browser's print dialog (replaced in tests). */
export const MIS_PRINT = new InjectionToken<() => void>('MIS_PRINT', { providedIn: 'root', factory: () => () => window.print() });

/**
 * 2026-12-03 (approved MIS module): the MIS dashboard of the chosen period, state, goal and owner as a printable page (the same answer
 * as the dashboard): the scorecard, the figures by state and the owners' latest notes. Print and Download PDF open the browser's print
 * dialog (Download PDF names the file; the reader chooses "Save as PDF"). Nothing is stored. The toolbar's look is the reports' one
 * (styles/_report.scss, .zed-report). 2026-12-09: ?view=cards prints the programme cards (year, state, category as picked) and
 * ?view=mom the MoM / ATR (meeting month, owner, status as picked): the dashboard's Download PDF on those tabs.
 */
@Component({
  selector: 'zed-mis-report',
  imports: [TextPipe, RouterLink],
  template: `
    <div class="zed-report">
      <header class="rp-toolbar">
        <b class="rp-title">{{ 'MIS Report' | t: 'staff.mis.report.title' }}</b>
        @if (data(); as d) { <span class="rp-zedid">{{ d.period.label }}</span> }
        @if (cards(); as c) { <span class="rp-zedid">{{ c.fyLabel }}</span> }
        <span class="rp-sp"></span>
        <a class="rp-btn rp-btn-o" routerLink="/staff/mis-dashboard">{{ 'Back to the dashboard' | t: 'staff.mis.report.backButton' }}</a>
        @if (data() || cards() || meetings()) {
          <button type="button" class="rp-btn rp-btn-o" (click)="print()">{{ 'Print' | t: 'staff.mis.report.printButton' }}</button>
          <button type="button" class="rp-btn" (click)="downloadPdf()" [title]="pdfTip()">{{ 'Download PDF' | t: 'staff.mis.report.pdfButton' }}</button>
        }
      </header>
      @if (loading()) {
        <p class="mr-state">{{ 'Opening the report…' | t: 'staff.mis.report.loading' }}</p>
      } @else if (error()) {
        <div class="mr-state"><div class="alert alert-danger" role="alert">{{ error() }}</div></div>
      } @else if (cards(); as c) {
        <main class="mr-sheet">
          <div class="mr-head">
            <img src="Images/header/zed-logo.png" alt="ZED" />
            <div>
              <h1>{{ 'Programme cards' | t: 'staff.mis.dashboard.tab.cards' }} · {{ c.fyLabel }}</h1>
              <p>{{ cardsScope() }} · {{ 'Generated {at}' | t: 'staff.mis.report.generated' : { at: now } }}</p>
            </div>
          </div>
          <table class="mr-table">
            <thead><tr>
              <th>{{ 'Card' | t: 'staff.mis.cards.column.card' }}</th><th>{{ 'Indicator' | t: 'staff.mis.column.indicator' }}</th>
              <th class="num">{{ 'Achieved (YTD)' | t: 'staff.mis.cards.ytdAchieved' }}</th>@if (!c.part) { <th class="num">{{ 'Target (YTD)' | t: 'staff.mis.cards.ytdTarget' }}</th>
              <th class="num">{{ 'Annual target' | t: 'staff.mis.cards.annualTarget' }}</th><th class="num">{{ '%' | t: 'staff.mis.column.percent' }}</th>
              <th>{{ 'Status' | t: 'staff.mis.mom.column.status' }}</th> }
            </tr></thead>
            <tbody>
              @for (card of shownCards(); track $index) {
                <tr class="goal"><td colspan="7">{{ card.goalName }} · {{ card.name }}</td></tr>
                @for (i of card.items; track i.indicatorId) {
                  <tr [attr.data-card-item]="i.code">
                    <td>{{ card.name }}</td>
                    <td>{{ i.name }}@if (i.direction === 'Lower') { <small>{{ direction(i.direction) }}</small> }</td>
                    <td class="num">{{ amount(i.ytdAchieved, i.unit) }}</td>@if (!c.part) { <td class="num">{{ amount(i.ytdTarget, i.unit) }}</td>
                    <td class="num">{{ amount(i.annualTarget, i.unit) }}</td><td class="num">{{ percent(i.percent) }}</td>
                    <td><span [class]="'chip ' + (i.rag ?? 'none')">{{ cardStatus(i.rag, i.annualTarget) }}</span></td> }
                  </tr>
                }
              } @empty {
                <tr><td colspan="7">{{ 'No cards in this category' | t: 'staff.mis.cards.none' }}</td></tr>
              }
            </tbody>
          </table>
        </main>
      } @else if (meetings(); as m) {
        <main class="mr-sheet">
          <div class="mr-head">
            <img src="Images/header/zed-logo.png" alt="ZED" />
            <div>
              <h1>{{ 'MoM / ATR' | t: 'staff.mis.dashboard.tab.mom' }}</h1>
              <p>{{ 'Generated {at}' | t: 'staff.mis.report.generated' : { at: now } }}</p>
            </div>
          </div>
          <table class="mr-table">
            <thead><tr>
              <th>{{ 'Agenda' | t: 'staff.mis.mom.column.agenda' }}</th><th>{{ 'Action' | t: 'staff.mis.mom.column.action' }}</th>
              <th>{{ 'Owners' | t: 'staff.mis.mom.column.owners' }}</th><th>{{ 'Deadline' | t: 'staff.mis.mom.column.deadline' }}</th>
              <th>{{ 'ATR' | t: 'staff.mis.mom.column.atr' }}</th><th>{{ 'Status' | t: 'staff.mis.mom.column.status' }}</th>
            </tr></thead>
            <tbody>
              @for (x of shownMeetings(); track x.meeting.meetingId) {
                <tr class="goal"><td colspan="6">{{ day(x.meeting.meetingDate) }} · {{ x.meeting.title }}</td></tr>
                @for (a of x.actions; track a.actionId) {
                  <tr [attr.data-action]="a.actionId">
                    <td>{{ a.agenda }}</td><td>{{ a.action }}</td><td>{{ owners(a.owners) }}</td>
                    <td [class.red]="a.overdue">{{ day(a.deadline) }}</td><td>{{ a.atr || '–' }}</td><td>{{ actionStatus(a.status) }}</td>
                  </tr>
                }
              } @empty {
                <tr><td colspan="6">{{ 'No meetings' | t: 'staff.mis.mom.none' }}</td></tr>
              }
            </tbody>
          </table>
        </main>
      } @else if (data(); as d) {
        <main class="mr-sheet">
          <div class="mr-head">
            <img src="Images/header/zed-logo.png" alt="ZED" />
            <div>
              <h1>{{ 'MIS Report' | t: 'staff.mis.report.title' }} · {{ d.period.label }}</h1>
              <p>{{ scope() }} · {{ 'Generated {at}' | t: 'staff.mis.report.generated' : { at: generated() } }}</p>
            </div>
          </div>
          @if (d.unavailable.length) {
            <p class="mr-warn">{{ 'Not counted now: {measures}.' | t: 'staff.mis.report.unavailable' : { measures: d.unavailable.join(', ') } }}</p>
          }
          <h2>{{ 'Scorecard' | t: 'staff.mis.dashboard.scorecard' }}</h2>
          <table class="mr-table">
            <thead><tr>
              <th>{{ 'Indicator' | t: 'staff.mis.column.indicator' }}</th><th>{{ 'Owner' | t: 'staff.mis.column.owner' }}</th>
              @if (!d.part) { <th class="num">{{ 'Target' | t: 'staff.mis.column.target' }}</th> }<th class="num">{{ 'Achieved' | t: 'staff.mis.column.achieved' }}</th>
              @if (!d.part) { <th class="num">{{ '%' | t: 'staff.mis.column.percent' }}</th><th>{{ 'RAG' | t: 'staff.mis.column.rag' }}</th> }
              <th class="num">{{ 'Projected' | t: 'staff.mis.column.projected' }}</th>@if (!d.part) { <th>{{ 'Projected RAG' | t: 'staff.mis.column.projectedRag' }}</th> }
            </tr></thead>
            <tbody>
              @for (r of d.rows; track r.indicatorId; let i = $index) {
                @if (i === 0 || d.rows[i - 1].goalId !== r.goalId) { <tr class="goal"><td colspan="8">{{ r.goalName }}</td></tr> }
                <tr [attr.data-indicator]="r.code">
                  <td>{{ r.name }}<small>{{ kind(r.kind) }}@if (r.direction === 'Lower') { · {{ direction(r.direction) }} }</small></td><td>{{ r.ownerName || '–' }}</td>
                  @if (!d.part) { <td class="num">{{ amount(r.target, r.unit) }}</td> }<td class="num">{{ amount(r.achieved, r.unit) }}</td>
                  @if (!d.part) { <td class="num">{{ percent(r.percent) }}</td><td><span [class]="'chip ' + (r.rag ?? 'none')">{{ rag(r.rag, r.target) }}</span></td> }
                  <td class="num">{{ amount(r.projected, r.unit) }}</td>@if (!d.part) { <td><span [class]="'chip ' + (r.projectedRag ?? 'none')">{{ rag(r.projectedRag, r.target) }}</span></td> }
                </tr>
              } @empty {
                <tr><td colspan="8">{{ 'No indicators' | t: 'staff.mis.dashboard.noIndicators' }}</td></tr>
              }
            </tbody>
          </table>
          @if (heat().indicators.length) {
            <h2 class="mr-break">{{ 'By state' | t: 'staff.mis.heat.heading' }}</h2>
            <table class="mr-table mr-heat">
              <thead><tr><th>{{ 'State' | t: 'staff.mis.column.state' }}</th>@for (i of heat().indicators; track i.indicatorId) { <th class="num">{{ i.name }}</th> }</tr></thead>
              <tbody>
                @for (row of heat().rows; track row.state) {
                  <tr><td>{{ row.state }}</td>@for (c of row.cells; track $index) { <td [class]="'num ' + c.rag">{{ c.text }}</td> }</tr>
                }
              </tbody>
            </table>
          }
          <h2>{{ "Owners' notes" | t: 'staff.mis.notes.heading' }}</h2>
          @for (n of notes(); track n.name) {
            <p class="mr-note"><b>{{ n.name }}</b> ({{ n.month }}): {{ n.note }}@if (n.action) { · <b>{{ 'Action:' | t: 'staff.mis.notes.actionLabel' }}</b> {{ n.action }} }</p>
          } @empty {
            <p class="mr-note">{{ 'No notes yet' | t: 'staff.mis.notes.none' }}</p>
          }
        </main>
      }
    </div>
  `,
  styles: `
    .mr-state { padding: 40px 16px; text-align: center; }
    .mr-sheet { page: mis; max-width: 1180px; margin: 20px auto; padding: 28px 32px; background: #fff; box-shadow: 0 4px 18px rgba(0, 0, 0, .12); font-size: 12.5px; }
    .mr-head { display: flex; gap: 16px; align-items: center; padding-bottom: 12px; border-bottom: 3px solid #23656b; }
    .mr-head img { height: 48px; }
    .mr-head h1 { margin: 0; font-size: 20px; font-weight: 700; color: #23656b; }
    .mr-head p { margin: 2px 0 0; color: #66737a; }
    h2 { margin: 20px 0 8px; font-size: 15px; font-weight: 700; color: #1f2a30; }
    .mr-warn { margin: 10px 0 0; color: #8a5a00; font-weight: 600; }
    .mr-table { width: 100%; border-collapse: collapse; table-layout: auto; }
    .mr-table th, .mr-table td { padding: 5px 7px; border: 1px solid #dfe5e8; vertical-align: top; overflow-wrap: anywhere; }
    .mr-table .num { text-align: right; }
    .mr-table small { display: block; color: #66737a; font-size: 11px; }
    .mr-table tr.goal td { background: #e6f3f4; font-weight: 700; color: #23656b; }
    .mr-heat { table-layout: fixed; font-size: 11px; }
    .mr-heat th:first-child { width: 150px; }
    .chip { padding: 1px 8px; border-radius: 10px; font-size: 11px; font-weight: 700; white-space: nowrap; background: #edf1f1; }
    .green { background: #e3f3e9; color: #2e7d4f; }
    .amber { background: #fcf1dc; color: #94600f; }
    .red { background: #fbe6e4; color: #c0392b; }
    .mr-note { margin: 0 0 6px; overflow-wrap: anywhere; }
    @page mis { size: A4 landscape; margin: 10mm; }
    @media print { .mr-sheet { max-width: none; margin: 0; padding: 0; box-shadow: none; font-size: 9.5pt; } .mr-break { break-before: page; } }
  `,
})
export class MisReportPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly title = inject(Title);
  private readonly printer = inject(MIS_PRINT);

  protected readonly data = signal<MisDashboardResponse | null>(null);
  /** 2026-12-09: ?view=cards and ?view=mom. */
  protected readonly cards = signal<MisCardsResponse | null>(null);
  protected readonly meetings = signal<MisMeetingsResponse | null>(null);
  protected readonly now = formatDate(new Date(), 'd MMM yyyy, h:mm a', 'en-US');
  protected readonly direction = directionText;
  protected readonly cardStatus = cardStatusText;
  protected readonly actionStatus = actionStatusText;
  protected readonly day = dayText;
  private readonly query = this.route.snapshot.queryParams as Record<string, string | undefined>;

  protected readonly shownCards = computed(() => {
    const goal = Number(this.query['goal']) || 0;
    return (this.cards()?.cards ?? []).filter((c) => !goal || c.goalId === goal);
  });

  protected readonly cardsScope = computed(() => {
    const c = this.cards();
    const state = this.query['state'] ? c?.states.find((s) => s.code === this.query['state'])?.name ?? '' : '';
    return state || (c?.scopeStates ? c.scopeStates.join(', ') || t('staff.mis.dashboard.noStates', 'no state') : c?.part ? t('staff.mis.report.ownPart', 'Your own part') : t('staff.mis.report.allIndia', 'All India'));
  });

  /** The MoM / ATR's items that pass the filters picked on the tab. */
  protected readonly shownMeetings = computed(() => {
    const month = this.query['month'] ?? '', owner = Number(this.query['owner']) || 0, status = this.query['status'] ?? '';
    const itemFilter = !!owner || !!status;
    return (this.meetings()?.meetings ?? [])
      .filter((m) => !month || m.meetingDate.startsWith(month))
      .map((m) => ({
        meeting: m,
        actions: m.actions.filter((a) => (!owner || a.owners.some((o) => o.ownerId === owner)) && (!status || (status === 'Overdue' ? a.overdue : a.status === status))),
      }))
      .filter((x) => x.actions.length > 0 || !itemFilter);
  });
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly amount = misAmount;
  protected readonly percent = misPercent;
  protected readonly rag = ragText;
  protected readonly kind = kindText;
  protected readonly pdfTip = computed(() => t('staff.mis.report.pdfTooltip', "Choose 'Save as PDF'"));

  protected readonly generated = computed(() => (this.data() ? formatDate(this.data()!.generatedAt, 'd MMM yyyy, h:mm a', 'en-US') : ''));
  protected readonly scope = computed(() => {
    const s = this.data()?.scopeStates;
    return s ? (s.length ? s.join(', ') : t('staff.mis.dashboard.noStates', 'no state')) : this.data()?.part ? t('staff.mis.report.ownPart', 'Your own part') : t('staff.mis.report.allIndia', 'All India');
  });

  protected readonly heat = computed(() => {
    const d = this.data();
    if (!d) return { indicators: [], rows: [] };
    const cells = new Map(d.heat.cells.map((c) => [`${c.indicatorId}|${c.stateCode}`, c]));
    const indicators = d.heat.indicators.filter((i) => d.heat.cells.some((c) => c.indicatorId === i.indicatorId && (c.achieved !== null || c.target !== null)));
    return {
      indicators,
      rows: d.heat.states.map((s) => ({
        state: s.name,
        cells: indicators.map((i) => {
          const c = cells.get(`${i.indicatorId}|${s.code}`);
          return { rag: c?.rag ?? '', text: !c ? '–' : c.percent !== null ? misPercent(c.percent) : misAmount(c.achieved, i.unit) };
        }),
      })),
    };
  });

  protected readonly notes = computed(() => {
    const d = this.data();
    if (!d) return [];
    return d.rows.flatMap((r) => {
      const n = d.notes.find((x) => x.indicatorId === r.indicatorId);
      return n ? [{ name: r.name, month: monthLabel(n.monthStart), note: n.note, action: n.action }] : [];
    });
  });

  constructor() {
    if (this.query['all'] === 'true') inject(ShowAllState).set(true);   // the dashboard's "Show all"; the server checks it
    void this.load();
  }

  protected owners(list: { name: string }[]): string {
    return list.map((o) => o.name).join(', ') || '–';
  }

  private async load(): Promise<void> {
    try {
      if (this.query['view'] === 'cards') {
        const params: Record<string, string> = {};
        if (this.query['fy']) params['fy'] = this.query['fy'];
        if (this.query['state']) params['state'] = this.query['state'];
        this.cards.set(await firstValueFrom(this.http.get<MisCardsResponse>(`${MIS_DASHBOARD_API}/cards`, { params })));
        return;
      }
      if (this.query['view'] === 'mom') {
        this.meetings.set(await firstValueFrom(this.http.get<MisMeetingsResponse>(MIS_MEETINGS_API)));
        return;
      }
      const params = misQuery(misFilterOf(this.route.snapshot.queryParams));
      this.data.set(await firstValueFrom(this.http.get<MisDashboardResponse>(MIS_DASHBOARD_API, { params })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected print(): void {
    this.printer();
  }

  /** The print dialog with the report's file name as the suggested name ("Save as PDF"). */
  protected downloadPdf(): void {
    const d = this.data();
    const before = this.title.getTitle();
    if (d) this.title.setTitle(`MIS-${d.period.label.replace(/[^A-Za-z0-9]+/g, '-')}`);
    else if (this.cards()) this.title.setTitle(`MIS-cards-${this.cards()!.fyLabel.replace(/[^A-Za-z0-9]+/g, '-')}`);
    else if (this.meetings()) this.title.setTitle('MIS-MoM-ATR');
    try {
      this.printer();
    } finally {
      this.title.setTitle(before);
    }
  }
}
