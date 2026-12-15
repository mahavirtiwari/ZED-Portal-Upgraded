import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { RatingCard } from './rating-card';
import { RatingRange, RatingRangePicker, rangeParams, thisMonthRange } from './rating-range';
import { MyRatingResponse, RATINGS_API, ratingSystemName, ratingTypeName } from './ratings.api';

/**
 * 2026-12-03 (approved Ratings module): the login's own rating card (an agency, a consultant organisation, an incentive agency, an
 * assessor, a consultant, a verification officer or an operation admin), month by month. Feedback is shown as averages only.
 */
@Component({
  selector: 'zed-my-rating',
  imports: [PageHead, TextPipe, RatingCard, RatingRangePicker],
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'My rating' | t: 'staff.ratings.my.title'" [subtitle]="subtitle()" [level]="1" />
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (data(); as d) {
      @if (d.rated && d.card) {
        <!-- 2026-12-15 (the user): a From–To range of months on every rating page. -->
        <div class="mr-bar"><zed-rating-range [range]="range()" (changed)="pick($event)" /></div>
        <zed-rating-card [card]="d.card" />
      } @else {
        <div class="zed-card mr-none" data-not-rated>{{ 'Your login is not rated. Ratings are for agencies, consultant organisations, incentive agencies, assessors, consultants, verification officers and operation admins.' | t: 'staff.ratings.my.notRated' }}</div>
      }
    } @else if (!error()) {
      <p class="text-muted">{{ 'Loading…' | t: 'staff.ratings.loading' }}</p>
    }
  `,
  styles: `
    :host { display: block; padding: 4px 2px 10px; }
    .mr-bar { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px 12px; margin-bottom: 14px; }
    .mr-none { padding: 18px; font-size: 13.5px; color: #3d5559; }
  `,
})
export class MyRatingPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.ratings.my.crumb', 'My rating') }));
  protected readonly data = signal<MyRatingResponse | null>(null);
  protected readonly error = signal('');
  protected readonly range = signal<RatingRange>(thisMonthRange());

  protected readonly subtitle = computed(() => {
    const e = this.data()?.card?.entity;
    return e ? `${e.name} · ${ratingTypeName(e.type)} · ${ratingSystemName(e.system)}` : '';
  });

  constructor() {
    void this.load();
  }

  protected pick(range: RatingRange): void {
    this.range.set(range);
    void this.load();
  }

  private async load(): Promise<void> {
    this.error.set('');
    try {
      this.data.set(await firstValueFrom(this.http.get<MyRatingResponse>(`${RATINGS_API}/me`, { params: rangeParams(this.range()) })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }
}
