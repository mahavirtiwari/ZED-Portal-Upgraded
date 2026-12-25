import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { IndianTimePipe } from '../utc-time';
import { RatingCard } from './rating-card';
import { RatingRange, rangeParams } from './rating-range';
import { RATINGS_ADMIN_API, RATINGS_API, RatingCardData, RatingComments, RatingEntity, ratingMonthLabel, ratingSystemName, ratingTypeName } from './ratings.api';

/**
 * 2026-12-03 (approved Ratings module): a team member's (or, for the Admin, anyone's) rating card in the right-hand side panel. The
 * Admin also sees the comments behind it: the units' feedback comments (no unit named) and the supervisors' monthly comments.
 */
@Component({
  selector: 'zed-rating-drawer',
  imports: [TextPipe, SideDrawer, RatingCard, IndianTimePipe],
  template: `
    <zed-side-drawer id="rating-card" [wide]="true" [title]="entity().name" [subtitle]="subtitle()" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (card(); as c) {
        <zed-rating-card [card]="c" />
      } @else if (!error()) {
        <p class="text-muted">{{ 'Loading…' | t: 'staff.ratings.loading' }}</p>
      }
      @if (comments(); as cm) {
        <h5 class="rd-h">{{ 'Supervisor comments' | t: 'staff.ratings.drawer.supervisorTitle' }}</h5>
        @for (s of cm.supervisor; track s.month + s.ratedOn) {
          <div class="rd-item">
            <div class="rd-head">{{ monthLabel(s.month) }} · {{ '{stars} of 5 stars' | t: 'staff.ratings.drawer.stars' : { stars: s.stars } }}
              @if (s.ratedByName) { · {{ s.ratedByName }} } · {{ s.ratedOn | indianTime }}</div>
            @if (s.comment) { <p class="mb-0">{{ s.comment }}</p> }
          </div>
        } @empty { <p class="text-muted rd-none">{{ 'No supervisor comment in the last 12 months.' | t: 'staff.ratings.drawer.noSupervisor' }}</p> }
        <h5 class="rd-h">{{ 'MSME feedback comments' | t: 'staff.ratings.drawer.feedbackTitle' }}</h5>
        @for (f of cm.feedback; track $index) {
          <div class="rd-item">
            <div class="rd-head">{{ '{stars} of 5 stars' | t: 'staff.ratings.drawer.stars' : { stars: f.stars } }} · {{ f.answeredOn | indianTime }}</div>
            <p class="mb-0">{{ f.comment }}</p>
          </div>
        } @empty { <p class="text-muted rd-none">{{ 'No feedback comment in the last 12 months.' | t: 'staff.ratings.drawer.noFeedback' }}</p> }
      }
      <div drawer-foot class="rd-foot">
        <button type="button" class="btn btn-primary" (click)="closed.emit()">{{ 'Close' | t: 'staff.ratings.drawer.close' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .rd-h { margin: 20px 0 8px; font-size: 15px; font-weight: 700; color: var(--zt-ink); }
    .rd-item { padding: 8px 10px; margin-bottom: 8px; border: 1px solid #dbe6e6; border-radius: 6px; background: #f8fbfb; font-size: 13px; white-space: pre-wrap; overflow-wrap: anywhere; }
    .rd-head { margin-bottom: 4px; font-size: 11.5px; color: #5f6f70; white-space: normal; }
    .rd-none { font-size: 13px; }
    .rd-foot { display: flex; justify-content: flex-end; width: 100%; }
  `,
})
export class RatingDrawer implements OnInit {
  private readonly http = inject(HttpClient);

  readonly entity = input.required<RatingEntity>();
  /** The Admin's view: the comments too. */
  readonly withComments = input(false);
  /** 2026-12-15: the leaderboard's From–To range (none: this month). */
  readonly range = input<RatingRange | null>(null);
  readonly closed = output<void>();

  protected readonly card = signal<RatingCardData | null>(null);
  protected readonly comments = signal<RatingComments | null>(null);
  protected readonly error = signal('');
  protected readonly monthLabel = ratingMonthLabel;

  protected subtitle(): string {
    const e = this.entity();
    return `${ratingTypeName(e.type)} · ${ratingSystemName(e.system)}`;
  }

  async ngOnInit(): Promise<void> {
    const e = this.entity();
    const params = { type: e.type, system: e.system, id: e.id };
    const range = this.range();
    try {
      this.card.set(await firstValueFrom(this.http.get<RatingCardData>(`${RATINGS_API}/card`, { params: { ...params, ...(range ? rangeParams(range) : {}) } })));
      if (this.withComments()) this.comments.set(await firstValueFrom(this.http.get<RatingComments>(`${RATINGS_ADMIN_API}/comments`, { params })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }
}
