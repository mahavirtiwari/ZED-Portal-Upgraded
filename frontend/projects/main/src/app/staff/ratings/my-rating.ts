import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { RatingCard } from './rating-card';
import { MyRatingResponse, RATINGS_API, lastMonths, ratingMonthLabel, ratingSystemName, ratingTypeName } from './ratings.api';

/**
 * 2026-12-03 (approved Ratings module): the login's own rating card (an agency, a consultant organisation, an incentive agency, an
 * assessor, a consultant, a verification officer or an operation admin), month by month. Feedback is shown as averages only.
 */
@Component({
  selector: 'zed-my-rating',
  imports: [PageHead, TextPipe, FormsModule, RatingCard],
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'My rating' | t: 'staff.ratings.my.title'" [subtitle]="subtitle()" [level]="1" />
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (data(); as d) {
      @if (d.rated && d.card) {
        <div class="mr-bar">
          <label class="mr-label" for="mr-month">{{ 'Month' | t: 'staff.ratings.filter.month' }}</label>
          <select id="mr-month" class="form-select mr-month" [ngModel]="month()" (ngModelChange)="pick($event)">
            @for (m of months; track m) { <option [value]="m">{{ monthLabel(m) }}</option> }
          </select>
        </div>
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
    .mr-bar { display: flex; align-items: center; gap: 10px; margin-bottom: 14px; }
    .mr-label { margin: 0; font-size: 12.5px; font-weight: 600; color: #6f8487; }
    .mr-month { width: auto; min-width: 160px; height: 38px; font-size: 13px; }
    .mr-none { padding: 18px; font-size: 13.5px; color: #3d5559; }
  `,
})
export class MyRatingPage {
  private readonly http = inject(HttpClient);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.ratings.my.crumb', 'My rating') }));
  protected readonly data = signal<MyRatingResponse | null>(null);
  protected readonly error = signal('');
  protected readonly months = lastMonths();
  protected readonly month = signal(this.months[0]);
  protected readonly monthLabel = ratingMonthLabel;

  protected readonly subtitle = computed(() => {
    const e = this.data()?.card?.entity;
    return e ? `${e.name} · ${ratingTypeName(e.type)} · ${ratingSystemName(e.system)}` : '';
  });

  constructor() {
    void this.load();
  }

  protected pick(month: string): void {
    this.month.set(month);
    void this.load();
  }

  private async load(): Promise<void> {
    this.error.set('');
    try {
      this.data.set(await firstValueFrom(this.http.get<MyRatingResponse>(`${RATINGS_API}/me`, { params: { month: this.month() } })));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }
}
