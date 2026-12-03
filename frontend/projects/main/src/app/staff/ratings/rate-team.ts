import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { IndianTimePipe } from '../utc-time';
import { RatingDrawer } from './rating-drawer';
import { RATINGS_API, RatingEntity, TeamMember, TeamResponse, ratingMonthLabel, ratingSystemName, ratingTypeName, score } from './ratings.api';

/** What the supervisor is typing for one member. */
interface Draft { stars: number; comment: string }

/**
 * 2026-12-03 (approved Ratings module): the supervisor's monthly rating of its team: 1 to 5 stars and a comment per member for the
 * current month (it can be changed until the month ends). The Admin rates the agencies, consultant organisations, incentive agencies
 * and operation admins (Admin → Ratings → Rate); an agency its assessors, a consultant organisation its consultants and an incentive
 * agency its verification officers (Rate my team). A member's card opens in the side panel.
 */
@Component({
  selector: 'zed-rate-team',
  imports: [TextPipe, FormsModule, IndianTimePipe, RatingDrawer],
  templateUrl: './rate-team.html',
  styleUrl: './rate-team.scss',
})
export class RateTeam implements OnInit {
  private readonly http = inject(HttpClient);

  /** The Admin's tab: the card panel shows the comments too. */
  readonly admin = input(false);

  protected readonly data = signal<TeamResponse | null>(null);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly busy = signal('');
  protected readonly typeFilter = signal('');
  protected readonly search = signal('');
  protected readonly drafts = signal<Record<string, Draft>>({});
  protected readonly opened = signal<RatingEntity | null>(null);

  protected readonly score = score;
  protected readonly typeName = ratingTypeName;
  protected readonly systemName = ratingSystemName;
  protected readonly stars = [1, 2, 3, 4, 5];

  protected readonly monthLabel = computed(() => (this.data() ? ratingMonthLabel(this.data()!.month) : ''));
  protected readonly types = computed(() => [...new Set((this.data()?.members ?? []).map((m) => m.type))]);
  protected readonly shown = computed(() => {
    const type = this.typeFilter();
    const q = this.search().trim().toLowerCase();
    return (this.data()?.members ?? []).filter((m) => (!type || m.type === type)
      && (!q || [m.name, m.id, m.stateName].some((v) => (v ?? '').toLowerCase().includes(q))));
  });

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<TeamResponse>(`${RATINGS_API}/team`));
      this.data.set(d);
      this.drafts.set(Object.fromEntries(d.members.map((m) => [keyOf(m), { stars: m.stars ?? 0, comment: m.comment ?? '' }])));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected key(m: TeamMember): string {
    return keyOf(m);
  }

  protected draft(m: TeamMember): Draft {
    return this.drafts()[keyOf(m)] ?? { stars: 0, comment: '' };
  }

  protected setStars(m: TeamMember, stars: number): void {
    this.drafts.update((d) => ({ ...d, [keyOf(m)]: { ...this.draft(m), stars } }));
  }

  protected setComment(m: TeamMember, comment: string): void {
    this.drafts.update((d) => ({ ...d, [keyOf(m)]: { ...this.draft(m), comment } }));
  }

  protected changed(m: TeamMember): boolean {
    const d = this.draft(m);
    return d.stars > 0 && (d.stars !== (m.stars ?? 0) || d.comment.trim() !== (m.comment ?? '').trim());
  }

  protected starAria(n: number): string {
    return t('staff.ratings.rate.starAria', '{stars} of 5 stars', { stars: n });
  }

  protected async save(m: TeamMember): Promise<void> {
    const d = this.draft(m);
    if (!d.stars) return;
    this.busy.set(keyOf(m));
    this.error.set('');
    this.success.set('');
    try {
      await firstValueFrom(this.http.post(`${RATINGS_API}/team`, { type: m.type, system: m.system, id: m.id, stars: d.stars, comment: d.comment.trim() || null }));
      this.success.set(t('staff.ratings.rate.saved', 'Rating saved for {name}.', { name: m.name }));
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set('');
    }
  }

  protected open(m: TeamMember): void {
    this.opened.set({ type: m.type, system: m.system, id: m.id, name: m.name });
  }
}

function keyOf(m: { type: string; system: string; id: string }): string {
  return `${m.type}|${m.system}|${m.id}`;
}
