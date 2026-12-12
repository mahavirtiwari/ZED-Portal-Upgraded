import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { ExportSheet, TableExport } from '../table-export';
import {
  MIS_MEETINGS_API, MisActionItem, MisActionStatus, MisIndicatorFigure, MisMeeting, MisMeetingsResponse, actionStatusText, dayText, misAmount, misPercent, ragText,
} from './mis.api';
import { MisUi } from './mis-ui';

type StatusFilter = '' | MisActionStatus | 'Overdue';

interface MeetingForm { kind: 'meeting'; id: number | null; meetingDate: string; title: string; attendees: string; notes: string }
interface ActionForm {
  kind: 'action'; id: number | null; meetingId: number; meetingTitle: string; agenda: string; action: string; ownerIds: number[]; deadline: string;
  status: MisActionStatus; atr: string; sortOrder: number; indicatorId: number | null;
}

/**
 * 2026-12-05 (MoM / ATR, migration 0141): the dashboard's "MoM / ATR" tab. The review meetings of each month (date, attendees,
 * notes) and their action items (agenda, action, owners from the MIS owners, deadline, Action Taken Report, status Open / In
 * progress / Closed); an open item past its deadline is overdue (red). Counts on top; filters by meeting month, owner and status;
 * Excel export of what is shown. The Admin and anyone with "Edit targets" add and change everything in the right panel; the owners
 * write their own items' ATR on My Targets or through the monthly e-mail link. 2026-12-09: an item may name the indicator it is about;
 * the item then shows that indicator's latest figure (the current financial year to date) and the scorecard counts it as an open
 * action. The dashboard's header has the tab's Excel, PDF and Refresh.
 */
@Component({
  selector: 'zed-mis-meetings',
  imports: [TextPipe, FormsModule, SideDrawer],
  templateUrl: './mis-meetings.html',
  hostDirectives: [MisUi],
})
export class MisMeetings {
  private readonly http = inject(HttpClient);
  private readonly tables = inject(TableExport);
  private readonly confirms = inject(ConfirmService);

  protected readonly data = signal<MisMeetingsResponse | null>(null);
  readonly loading = signal(false);
  protected readonly busy = signal(false);
  readonly exporting = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly formError = signal('');
  protected readonly editing = signal<MeetingForm | ActionForm | null>(null);
  protected readonly month = signal('');
  protected readonly owner = signal(0);
  protected readonly status = signal<StatusFilter>('');

  protected readonly day = dayText;
  protected readonly ragText = ragText;
  protected readonly statusText = actionStatusText;
  protected readonly statuses: MisActionStatus[] = ['Open', 'InProgress', 'Closed'];

  protected readonly months = computed(() =>
    [...new Set((this.data()?.meetings ?? []).map((m) => m.meetingDate.slice(0, 7)))].sort().reverse()
      .map((value) => ({ value, label: formatDate(value + '-01T00:00:00', 'MMM yyyy', 'en-US') })));

  /** The items that pass the filters, meeting by meeting (a meeting without one is shown only while no item filter is set). */
  protected readonly shown = computed(() => {
    const month = this.month(), owner = this.owner(), status = this.status();
    const itemFilter = !!owner || !!status;
    return (this.data()?.meetings ?? [])
      .filter((m) => !month || m.meetingDate.startsWith(month))
      .map((m) => ({ meeting: m, actions: m.actions.filter((a) => this.passes(a, owner, status)) }))
      .filter((x) => x.actions.length > 0 || !itemFilter);
  });

  readonly counts = computed(() => {
    const items = this.shown().flatMap((x) => x.actions);
    return {
      total: items.length,
      open: items.filter((a) => a.status === 'Open').length,
      inProgress: items.filter((a) => a.status === 'InProgress').length,
      closed: items.filter((a) => a.status === 'Closed').length,
      overdue: items.filter((a) => a.overdue).length,
    };
  });

  protected readonly filtering = computed(() => !!this.month() || !!this.owner() || !!this.status());

  /** The filters as the printable page's query (the dashboard's Download PDF). */
  readonly query = computed<Record<string, string>>(() => {
    const q: Record<string, string> = {};
    if (this.month()) q['month'] = this.month();
    if (this.owner()) q['owner'] = String(this.owner());
    if (this.status()) q['status'] = this.status();
    return q;
  });

  /** The latest figure of the indicator an item is about. */
  protected figure(a: MisActionItem): MisIndicatorFigure | null {
    return a.indicatorId ? this.data()?.figures?.find((f) => f.indicatorId === a.indicatorId) ?? null : null;
  }

  protected indicatorName(a: MisActionItem): string {
    return a.indicatorId ? this.data()?.indicators?.find((i) => i.indicatorId === a.indicatorId)?.name ?? '' : '';
  }

  /** "12 of 40 (30%) · FY 2026-27 to date". */
  protected figureText(f: MisIndicatorFigure): string {
    if (f.unavailable) return t('staff.mis.dashboard.notCounted', 'not counted now');
    const achieved = misAmount(f.achieved, f.unit);
    return f.target === null
      ? t('staff.mis.mom.figureNoTarget', '{achieved} · {period}', { achieved, period: f.period })
      : t('staff.mis.mom.figure', '{achieved} of {target} ({percent}) · {period}', { achieved, target: misAmount(f.target, f.unit), percent: misPercent(f.percent), period: f.period });
  }

  /** The indicators the item's form offers: the active ones, and one switched off that is already on it. */
  protected indicatorOptions(f: ActionForm): { indicatorId: number; name: string; goalName: string }[] {
    return (this.data()?.indicators ?? []).filter((i) => i.isActive || i.indicatorId === f.indicatorId);
  }

  constructor() {
    void this.load();
  }

  private passes(a: MisActionItem, owner: number, status: StatusFilter): boolean {
    if (owner && !a.owners.some((o) => o.ownerId === owner)) return false;
    if (status === 'Overdue') return a.overdue;
    return !status || a.status === status;
  }

  async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.data.set(await firstValueFrom(this.http.get<MisMeetingsResponse>(MIS_MEETINGS_API)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected clear(): void {
    this.month.set('');
    this.owner.set(0);
    this.status.set('');
  }

  /** 2026-12-12 (approved redesign): a meeting's open and overdue items (its head's chips). */
  protected openOf(items: readonly MisActionItem[]): number {
    return items.filter((a) => a.status !== 'Closed').length;
  }

  protected lateOf(items: readonly MisActionItem[]): number {
    return items.filter((a) => a.overdue).length;
  }

  /** "Overdue by 6 days" from the deadline to today. */
  protected lateText(deadline: string | null): string {
    if (!deadline) return t('staff.mis.mom.status.overdue', 'Overdue');
    const start = new Date(`${deadline.slice(0, 10)}T00:00:00`).getTime();
    const today = new Date();
    const days = Math.max(1, Math.round((new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime() - start) / 86_400_000));
    return days === 1 ? t('staff.mis.mom.lateOne', 'Overdue by 1 day') : t('staff.mis.mom.lateMany', 'Overdue by {n} days', { n: days });
  }

  /** "Dec" of the meeting's date (the date block). */
  protected monthShort(date: string): string {
    return formatDate(`${date.slice(0, 10)}T00:00:00`, 'MMM', 'en-US');
  }

  protected owners(a: MisActionItem): string {
    return a.owners.map((o) => o.name).join(', ') || '–';
  }

  protected atrBy(a: MisActionItem): string {
    if (!a.atrOn) return '';
    return t('staff.mis.mom.atrBy', '{who}, {date}', { who: a.atrByName || a.atrBy || '', date: dayText(a.atrOn) });
  }

  // ------------------------------------------------------------------ forms (right panel)

  protected addMeeting(): void {
    this.formError.set('');
    this.editing.set({ kind: 'meeting', id: null, meetingDate: formatDate(new Date(), 'yyyy-MM-dd', 'en-US'), title: '', attendees: '', notes: '' });
  }

  protected editMeeting(m: MisMeeting): void {
    this.formError.set('');
    this.editing.set({ kind: 'meeting', id: m.meetingId, meetingDate: m.meetingDate.slice(0, 10), title: m.title, attendees: m.attendees ?? '', notes: m.notes ?? '' });
  }

  protected addAction(m: MisMeeting): void {
    this.formError.set('');
    this.editing.set({ kind: 'action', id: null, meetingId: m.meetingId, meetingTitle: m.title, agenda: '', action: '', ownerIds: [], deadline: '', status: 'Open', atr: '', sortOrder: 0, indicatorId: null });
  }

  protected editAction(m: MisMeeting, a: MisActionItem): void {
    this.formError.set('');
    this.editing.set({
      kind: 'action', id: a.actionId, meetingId: m.meetingId, meetingTitle: m.title, agenda: a.agenda, action: a.action, ownerIds: a.owners.map((o) => o.ownerId),
      deadline: a.deadline?.slice(0, 10) ?? '', status: a.status, atr: a.atr ?? '', sortOrder: a.sortOrder, indicatorId: a.indicatorId ?? null,
    });
  }

  /** The owners the item's form offers: the active ones, and any switched off that is already on it. */
  protected ownerOptions(f: ActionForm): { ownerId: number; name: string; designation: string | null }[] {
    return (this.data()?.owners ?? []).filter((o) => o.isActive || f.ownerIds.includes(o.ownerId));
  }

  protected toggleOwner(f: ActionForm, id: number, on: boolean): void {
    f.ownerIds = on ? [...new Set([...f.ownerIds, id])] : f.ownerIds.filter((x) => x !== id);
  }

  protected async save(): Promise<void> {
    const f = this.editing();
    if (!f) return;
    this.busy.set(true);
    this.formError.set('');
    try {
      let r: MessageResponse;
      if (f.kind === 'meeting') {
        const body = { meetingDate: f.meetingDate || null, title: f.title, attendees: f.attendees, notes: f.notes };
        r = await firstValueFrom(f.id === null
          ? this.http.post<MessageResponse>(MIS_MEETINGS_API, body)
          : this.http.put<MessageResponse>(`${MIS_MEETINGS_API}/${f.id}`, body));
      } else {
        const body = { agenda: f.agenda, action: f.action, ownerIds: f.ownerIds, deadline: f.deadline || null, status: f.status, atr: f.atr, sortOrder: f.sortOrder, indicatorId: f.indicatorId };
        r = await firstValueFrom(f.id === null
          ? this.http.post<MessageResponse>(`${MIS_MEETINGS_API}/${f.meetingId}/actions`, body)
          : this.http.put<MessageResponse>(`${MIS_MEETINGS_API}/actions/${f.id}`, body));
      }
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async removeMeeting(m: MisMeeting): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.mis.mom.removeMeetingTitle', 'Remove the meeting of {date}?', { date: dayText(m.meetingDate) }),
      message: t('staff.mis.mom.removeMeetingMessage', '"{title}" and its {count} action item(s) are removed.', { title: m.title, count: m.actions.length }),
      confirmLabel: t('staff.mis.mom.removeButton', 'Remove'),
      danger: true,
    }))) return;
    await this.remove(`${MIS_MEETINGS_API}/${m.meetingId}`);
  }

  protected async removeAction(a: { actionId: number; agenda: string }): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.mis.mom.removeActionTitle', 'Remove this action item?'),
      message: a.agenda,
      confirmLabel: t('staff.mis.mom.removeButton', 'Remove'),
      danger: true,
    }))) return;
    this.editing.set(null);
    await this.remove(`${MIS_MEETINGS_API}/actions/${a.actionId}`);
  }

  private async remove(url: string): Promise<void> {
    this.error.set('');
    try {
      this.success.set((await firstValueFrom(this.http.delete<MessageResponse>(url))).message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  /** What is shown, one row per action item, as an Excel workbook. */
  async export(): Promise<void> {
    const sheet: ExportSheet = {
      name: t('staff.mis.mom.exportSheet', 'MoM ATR'),
      columns: [
        t('staff.mis.mom.column.meetingDate', 'Meeting date'), t('staff.mis.mom.column.meeting', 'Meeting'), t('staff.mis.mom.column.agenda', 'Agenda'),
        t('staff.mis.mom.column.action', 'Action'), t('staff.mis.mom.column.owners', 'Owners'), t('staff.mis.mom.column.deadline', 'Deadline'),
        t('staff.mis.mom.column.atr', 'ATR'), t('staff.mis.mom.column.status', 'Status'), t('staff.mis.mom.column.overdue', 'Overdue'),
        t('staff.mis.mom.column.indicator', 'Indicator'),
      ],
      rows: this.shown().flatMap(({ meeting, actions }) => actions.map((a) => [
        dayText(meeting.meetingDate), meeting.title, a.agenda, a.action, this.owners(a), a.deadline ? dayText(a.deadline) : '', a.atr ?? '', actionStatusText(a.status),
        a.overdue ? t('staff.mis.mom.yes', 'Yes') : '', this.indicatorName(a),
      ])),
    };
    this.exporting.set(true);
    try {
      await this.tables.xlsx('mis-mom-atr', [sheet]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}
