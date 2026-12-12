import { HttpClient } from '@angular/common/http';
import { Component, effect, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { MIS_DASHBOARD_API, MisNote, MisNotesResponse, monthLabel } from './mis.api';
import { MisUi } from './mis-ui';

/**
 * 2026-12-03 (approved MIS module): an indicator's owner's notes and actions of the dashboard's period, month by month (latest first),
 * in the History-style right panel (side-drawer.ts).
 */
@Component({
  selector: 'zed-mis-notes-drawer',
  imports: [SideDrawer, TextPipe],
  hostDirectives: [MisUi],
  template: `
    <zed-side-drawer id="mis-notes" tone="teal" [title]="title()" [subtitle]="'Notes and actions' | t: 'staff.mis.notes.drawerSubtitle'" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (loading()) {
        <p class="mx-empty">{{ 'Loading the notes…' | t: 'staff.mis.notes.loading' }}</p>
      } @else {
        <div class="mx-tl">
          @for (n of notes(); track n.noteId) {
            <article class="mx-tli" [attr.data-month]="n.monthStart.slice(0, 7)">
              <b>{{ month(n.monthStart) }}</b> <span class="mx-pill">{{ by(n) }}</span>
              <p>{{ n.note }}</p>
              @if (n.action) { <div class="mx-act"><b>{{ 'Action:' | t: 'staff.mis.notes.actionLabel' }}</b> {{ n.action }}</div> }
            </article>
          } @empty {
            <p class="mx-empty">{{ 'No notes in this period' | t: 'staff.mis.notes.emptyPeriod' }}</p>
          }
        </div>
      }
      <div drawer-foot class="mx-foot"><button type="button" class="btn btn-light mx-btn" (click)="closed.emit()">{{ 'Close' | t: 'staff.mis.notes.closeButton' }}</button></div>
    </zed-side-drawer>
  `,
})
export class MisNotesDrawer {
  private readonly http = inject(HttpClient);

  readonly indicatorId = input.required<number>();
  readonly title = input.required<string>();
  /** The dashboard's period (type, fy, no). */
  readonly query = input<Record<string, string>>({});
  readonly closed = output<void>();

  protected readonly notes = signal<MisNote[]>([]);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly month = monthLabel;

  constructor() {
    effect(() => void this.load(this.indicatorId(), this.query()));
  }

  private async load(id: number, query: Record<string, string>): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const params: Record<string, string> = {};
      for (const k of ['type', 'fy', 'no']) if (query[k]) params[k] = query[k];
      const r = await firstValueFrom(this.http.get<MisNotesResponse>(`${MIS_DASHBOARD_API}/notes/${id}`, { params }));
      this.notes.set(r.notes);
    } catch (err) {
      this.notes.set([]);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected by(n: MisNote): string {
    const who = n.enteredByName || n.enteredBy;
    return n.onBehalf ? t('staff.mis.notes.byOnBehalf', 'by {who}, for the owner', { who }) : t('staff.mis.notes.by', 'by {who}', { who });
  }
}
