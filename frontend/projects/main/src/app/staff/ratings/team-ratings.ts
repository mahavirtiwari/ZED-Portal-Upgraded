import { Component, computed } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { staffCrumbs } from '../staff-crumbs';
import { RateTeam } from './rate-team';

/**
 * 2026-12-03 (approved Ratings module): "Rate my team": an agency rates its assessors, a consultant organisation its consultants and an
 * incentive agency its verification officers, 1 to 5 stars and a comment each month, and sees their cards.
 */
@Component({
  selector: 'zed-team-ratings',
  imports: [PageHead, TextPipe, RateTeam],
  template: `
    <zed-page-head [crumbs]="crumbs()" [title]="'Rate my team' | t: 'staff.ratings.team.title'"
                   [subtitle]="'Your stars count towards the monthly rating of each member, with the feedback of the units and their performance.' | t: 'staff.ratings.team.sub'" [level]="1" />
    <zed-rate-team />
  `,
  styles: `:host { display: block; padding: 4px 2px 10px; }`,
})
export class TeamRatingsPage {
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.ratings.team.crumb', 'Rate my team') }));
}
