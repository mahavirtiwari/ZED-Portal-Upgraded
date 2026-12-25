import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { IndianTimePipe } from '../utc-time';
import { RatingDrawer } from './rating-drawer';
import { RATINGS_API, RatingEntity, RatingMeasure, TeamMember, TeamResponse, ratingMonthLabel, ratingSystemName, ratingTypeName, score } from './ratings.api';

/** What the supervisor is typing for one member. */
interface Draft { stars: number; comment: string }

/** A signal under "Rating so far": one of the month's measures in a few words, coloured by how it went. */
interface Signal { text: string; tone: 'ok' | 'warn' | 'bad' | '' }

/** 2026-12-15 (approved design): long teams page at 25. */
const PAGE_SIZE = 25;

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
  /** 2026-12-15 (approved design): All / Not rated yet / Rated. */
  protected readonly view = signal<'all' | 'open' | 'rated'>('all');
  protected readonly page = signal(0);
  protected readonly focused = signal('');
  protected readonly pageSize = PAGE_SIZE;
  protected readonly drafts = signal<Record<string, Draft>>({});
  protected readonly opened = signal<RatingEntity | null>(null);

  protected readonly score = score;
  protected readonly typeName = ratingTypeName;
  protected readonly systemName = ratingSystemName;
  protected readonly stars = [1, 2, 3, 4, 5];

  protected readonly monthLabel = computed(() => (this.data() ? ratingMonthLabel(this.data()!.month) : ''));
  protected readonly members = computed(() => this.data()?.members ?? []);
  protected readonly types = computed(() => [...new Set(this.members().map((m) => m.type))]);
  protected readonly ratedCount = computed(() => this.members().filter((m) => m.stars).length);
  protected readonly ratedShare = computed(() => (this.members().length ? (100 * this.ratedCount()) / this.members().length : 0));
  /** The team's average of the scores so far, of the members with enough data. */
  protected readonly average = computed(() => {
    const scored = this.members().filter((m) => m.overall !== null);
    return { value: scored.length ? scored.reduce((n, m) => n + (m.overall ?? 0), 0) / scored.length : null, count: scored.length };
  });
  protected readonly teamLabel = computed(() => {
    const types = this.types();
    return types.length === 1
      ? t('staff.ratings.rate.figTeamOf', '{type} in your team', { type: ratingTypeName(types[0]) })
      : t('staff.ratings.rate.figTeam', 'To rate this month');
  });
  /** The month's last day and the days left to rate. */
  protected readonly lastDay = computed(() => {
    const [y, m] = (this.data()?.month ?? '').split('-').map(Number);
    return y && m ? new Date(y, m, 0).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }) : '';
  });
  protected readonly daysLeft = computed(() => {
    const [y, m] = (this.data()?.month ?? '').split('-').map(Number);
    if (!y || !m) return 0;
    const now = new Date();
    return Math.max(0, new Date(y, m, 0).getDate() - now.getDate());
  });
  protected readonly shown = computed(() => {
    const type = this.typeFilter();
    const view = this.view();
    const q = this.search().trim().toLowerCase();
    return this.members().filter((m) => (!type || m.type === type)
      && (view === 'all' || (view === 'rated') === !!m.stars)
      && (!q || [m.name, m.id, m.stateName].some((v) => (v ?? '').toLowerCase().includes(q))));
  });
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.shown().length / PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    const page = Math.min(this.page(), this.pages() - 1);
    return this.shown().slice(page * PAGE_SIZE, (page + 1) * PAGE_SIZE);
  });
  protected readonly lastShown = computed(() => Math.min(this.shown().length, (this.page() + 1) * PAGE_SIZE));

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

  protected setView(view: 'all' | 'open' | 'rated'): void {
    this.view.set(view);
    this.page.set(0);
  }

  protected initials(name: string): string {
    const words = name.trim().split(/\s+/).filter(Boolean);
    return ((words[0]?.[0] ?? '') + (words.length > 1 ? words[words.length - 1][0] : (words[0]?.[1] ?? ''))).toUpperCase();
  }

  /** 2026-12-15 (approved): what the score so far is based on. */
  protected basis(m: TeamMember): string {
    const parts: string[] = [];
    if (m.caseCount !== null && m.caseCount !== undefined) parts.push(t('staff.ratings.card.basedOnCases', 'Based on {count} cases', { count: m.caseCount }));
    if (m.feedbackCount) parts.push(m.feedbackCount === 1
      ? t('staff.ratings.card.unitAnswerOne', '1 unit answer') : t('staff.ratings.card.unitAnswers', '{count} unit answers', { count: m.feedbackCount }));
    return parts.join(' · ');
  }

  /** 2026-12-15 (approved): no score below the Admin's minimum cases: "Not enough data · 1 case of 3 needed". */
  protected thin(m: TeamMember): string {
    const min = this.data()?.minimumCases?.[m.type] ?? 0;
    const cases = m.caseCount ?? 0;
    return min > 0 && cases < min
      ? t('staff.ratings.rate.thin', 'Not enough data · {count} of {minimum} cases needed', { count: cases, minimum: min })
      : t('staff.ratings.card.sourceNoData', 'Not enough data');
  }

  /** 2026-12-15 (approved): the month's signals for the person (TAT, NC reviews, send-backs, punch flags). */
  protected signals(m: TeamMember): Signal[] {
    const out: Signal[] = [];
    const share = (x: RatingMeasure): Signal['tone'] => (x.score === null ? '' : x.score >= 4 ? 'ok' : x.score >= 2.5 ? 'warn' : 'bad');
    for (const x of m.measures ?? []) {
      if (!x.enabled) continue;
      const v = { count: x.count, of: x.of };
      switch (x.key) {
        case 'tat':
          if (x.of) out.push({ text: t('staff.ratings.signal.tat', 'TAT {count} of {of} on time', v), tone: share(x) });
          break;
        case 'ncreview':
          out.push(x.of ? { text: t('staff.ratings.signal.nc', 'NC reviews {count} of {of} on time', v), tone: share(x) }
            : { text: t('staff.ratings.signal.noNc', 'No NC reviews'), tone: '' });
          break;
        case 'sentback':
          if (x.of) out.push({ text: t('staff.ratings.signal.sentBack', 'Sent back {count}', v), tone: x.count ? 'warn' : '' });
          break;
        case 'rejection':
          if (x.of) out.push({ text: t('staff.ratings.signal.rejected', 'Rejected {count} of {of}', v), tone: x.count ? 'warn' : '' });
          break;
        case 'punch':
          if (x.of) out.push(x.count ? { text: t('staff.ratings.signal.punchFlags', 'Punch flags {count}', v), tone: 'bad' }
            : { text: t('staff.ratings.signal.punchOk', 'Punch OK'), tone: 'ok' });
          break;
      }
    }
    return out;
  }

  /** The word under the stars. */
  protected starWord(stars: number): string {
    switch (stars) {
      case 1: return t('staff.ratings.rate.word1', 'Poor');
      case 2: return t('staff.ratings.rate.word2', 'Fair');
      case 3: return t('staff.ratings.rate.word3', 'Good');
      case 4: return t('staff.ratings.rate.word4', 'Very good');
      case 5: return t('staff.ratings.rate.word5', 'Excellent');
      default: return t('staff.ratings.rate.pick', 'Pick 1 to 5 stars');
    }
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
