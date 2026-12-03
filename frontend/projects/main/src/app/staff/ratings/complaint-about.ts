import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ComplaintAbout, RATINGS_ADMIN_API, ratingSystemName, ratingTypeName } from './ratings.api';

/**
 * 2026-12-03 (approved Ratings module): in a complaint's side panel (Administration → Feedback → Tickets), who the complaint is about:
 * the agencies, organisations and people who worked on the unit first, then the others. A linked complaint lowers that login's
 * "Complaints" measure for the month; choosing nobody unlinks it.
 */
@Component({
  selector: 'zed-complaint-about',
  imports: [TextPipe, FormsModule],
  template: `
    <label class="ca-label" for="caAbout">{{ 'Complaint about (counts in the ratings)' | t: 'staff.ratings.complaint.label' }}</label>
    <div class="ca-row">
      <select id="caAbout" class="form-select" [ngModel]="pick()" (ngModelChange)="pick.set($event)" [disabled]="!data()">
        <option value="">{{ 'Nobody' | t: 'staff.ratings.complaint.nobody' }}</option>
        @if (data(); as d) {
          @if (unitOptions().length) {
            <optgroup [label]="'Worked on this unit' | t: 'staff.ratings.complaint.unitGroup'">
              @for (o of unitOptions(); track value(o)) { <option [value]="value(o)">{{ label(o) }}</option> }
            </optgroup>
          }
          @if (otherOptions().length) {
            <optgroup [label]="'Others' | t: 'staff.ratings.complaint.otherGroup'">
              @for (o of otherOptions(); track value(o)) { <option [value]="value(o)">{{ label(o) }}</option> }
            </optgroup>
          }
        }
      </select>
      <button type="button" class="btn btn-primary ca-btn" [disabled]="busy() || !data() || pick() === saved()" (click)="save()">{{ 'Link' | t: 'staff.ratings.complaint.save' }}</button>
    </div>
    @if (message()) { <div class="ca-ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ error() }}</div> }
  `,
  styles: `
    :host { display: block; }
    .ca-label { display: block; font-size: 12px; font-weight: 600; margin-bottom: 4px; color: #3d5559; }
    .ca-row { display: flex; gap: 8px; }
    .ca-row .form-select { min-width: 0; }
    .ca-btn { flex: none; background: #24666b; border-color: #24666b; color: #fff; font-weight: 700; text-transform: none; }
    .ca-ok { margin-top: 6px; font-size: 12.5px; font-weight: 600; color: #24666b; }
  `,
})
export class ComplaintAboutPicker implements OnInit {
  private readonly http = inject(HttpClient);

  readonly ticketId = input.required<number>();

  protected readonly data = signal<ComplaintAbout | null>(null);
  protected readonly pick = signal('');
  protected readonly saved = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');

  protected unitOptions(): ComplaintAbout['options'] {
    return (this.data()?.options ?? []).filter((o) => o.fromUnit);
  }

  protected otherOptions(): ComplaintAbout['options'] {
    return (this.data()?.options ?? []).filter((o) => !o.fromUnit);
  }

  protected value(o: { type: string; system: string; id: string }): string {
    return `${o.type}|${o.system}|${o.id}`;
  }

  protected label(o: ComplaintAbout['options'][number]): string {
    return `${o.name} (${o.id}) · ${ratingTypeName(o.type)} · ${ratingSystemName(o.system)}`;
  }

  async ngOnInit(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<ComplaintAbout>(`${RATINGS_ADMIN_API}/complaints/${this.ticketId()}`));
      const current = d.type && d.system && d.id ? `${d.type}|${d.system}|${d.id}` : '';
      this.data.set(d);
      this.pick.set(current);
      this.saved.set(current);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected async save(): Promise<void> {
    const [type, system, id] = this.pick() ? this.pick().split('|') : [null, null, null];
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      await firstValueFrom(this.http.put(`${RATINGS_ADMIN_API}/complaints/${this.ticketId()}`, { type, system, id }));
      this.saved.set(this.pick());
      this.message.set(this.pick() ? t('staff.ratings.complaint.linked', 'Linked. It counts in the ratings.')
        : t('staff.ratings.complaint.unlinked', 'Unlinked. It no longer counts in the ratings.'));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
