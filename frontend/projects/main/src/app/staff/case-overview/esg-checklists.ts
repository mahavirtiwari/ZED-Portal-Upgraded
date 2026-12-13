import { Component, computed, input, signal } from '@angular/core';
import { TextPipe } from '../../content/page-text';

/** A row of the ESG / Social-OHS check lists as the record gives it (Question, Answer, IfYes…, IfNo…). */
export type EsgRow = Record<string, unknown>;

/** One check list: its name (today's wording) and its questions. */
export interface EsgList {
  key: string;
  title: string;
  rows: EsgRow[];
}

export type EsgAnswer = 'yes' | 'no' | 'na' | 'other';
export type EsgFilter = 'all' | 'yes' | 'no' | 'na';

const str = (r: EsgRow, c: string) => String(r[c] ?? '').trim();

/** "Yes", "No", "Not Applicable" (also NA, N/A); anything else is shown as given, in grey. */
export function esgAnswer(value: string): EsgAnswer {
  const v = value.trim().toLowerCase().replace(/[\s/.-]+/g, '');
  if (v === 'yes' || v === 'y') return 'yes';
  if (v === 'no' || v === 'n') return 'no';
  if (v === 'na' || v === 'notapplicable') return 'na';
  return 'other';
}

/** The answered follow-up of a question: "If yes" (green) or "If no" (red), or null. */
export function esgFollowUp(r: EsgRow): { kind: 'yes' | 'no'; question: string; answer: string } | null {
  if (str(r, 'IfYesAnswer')) return { kind: 'yes', question: str(r, 'IfYesQuestion'), answer: str(r, 'IfYesAnswer') };
  if (str(r, 'IfNoAnswer')) return { kind: 'no', question: str(r, 'IfNoQuestion'), answer: str(r, 'IfNoAnswer') };
  return null;
}

/**
 * 2026-12-02 (the user approved the ESG compliance redesign): four count tiles (Questions, Yes, No, Not applicable) with the
 * matching filter chips over both lists; one card per check list (today's names), one row per question: its number, the
 * question wrapping, the answer as a chip that never wraps; an answered "If yes" / "If no" follow-up under the question as an
 * indented line with a green or red left border. The old If yes / If no columns are gone.
 */
@Component({
  selector: 'zed-esg-checklists',
  imports: [TextPipe],
  host: { class: 'd-block ze' },
  template: `
    @if (summary()) {
    <div class="ze-tiles">
      <div class="ze-tile" data-tile="all"><b>{{ counts().all }}</b><span>{{ 'Questions' | t: 'staff.esg.tile.questions' }}</span></div>
      <div class="ze-tile ze-yes" data-tile="yes"><b>{{ counts().yes }}</b><span>{{ 'Yes' | t: 'staff.esg.tile.yes' }}</span></div>
      <div class="ze-tile ze-no" data-tile="no"><b>{{ counts().no }}</b><span>{{ 'No' | t: 'staff.esg.tile.no' }}</span></div>
      <div class="ze-tile ze-na" data-tile="na"><b>{{ counts().na }}</b><span>{{ 'Not applicable' | t: 'staff.esg.tile.na' }}</span></div>
    </div>
    <div class="ze-chips" role="group" [attr.aria-label]="'Show' | t: 'staff.esg.filterAria'">
      @for (f of filters; track f) {
        <button type="button" class="ze-chip" [class.on]="filter() === f" [attr.aria-pressed]="filter() === f" [attr.data-filter]="f" (click)="filter.set(f)">
          {{ f === 'all' ? ('All' | t: 'staff.esg.chip.all') : f === 'yes' ? ('Yes' | t: 'staff.esg.chip.yes') : f === 'no' ? ('No' | t: 'staff.esg.chip.no') : ('Not applicable' | t: 'staff.esg.chip.na') }}
          <span>{{ counts()[f] }}</span>
        </button>
      }
    </div>
    }
    @for (l of shown(); track l.key) {
      <section class="ze-card" [attr.data-list]="l.key" [attr.aria-label]="l.title">
        <div class="ze-head">
          <span class="zc-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10zM9 12l2 2 4-4" /></svg></span>
          <h3 class="ze-title">{{ l.title }}</h3>
          <span class="ze-count">{{ l.total === 1 ? ('1 question' | t: 'staff.esg.countOne') : ('{count} questions' | t: 'staff.esg.countMany' : { count: l.total }) }}</span>
        </div>
        @for (q of l.items; track q.no) {
          <div class="ze-row" [attr.data-answer]="q.kind">
            <span class="ze-no">{{ q.no }}</span>
            <div class="ze-q">
              <span class="ze-text">{{ q.question }}</span>
              @if (q.follow; as f) {
                <span class="ze-follow" [class.ze-follow-no]="f.kind === 'no'" [attr.data-follow]="f.kind">
                  <span class="ze-follow-kind">{{ f.kind === 'yes' ? ('If yes' | t: 'staff.esg.ifYes') : ('If no' | t: 'staff.esg.ifNo') }}</span> · {{ f.question }}@if (f.question) {&ngsp;}<b>{{ f.answer }}</b>
                </span>
              }
            </div>
            <span class="ze-ans">
              @if (q.answer) {
                <span class="ze-a" [class]="'ze-a ze-a-' + q.kind">{{ q.kind === 'yes' ? ('Yes' | t: 'staff.esg.answer.yes') : q.kind === 'no' ? ('No' | t: 'staff.esg.answer.no') : q.kind === 'na' ? ('Not applicable' | t: 'staff.esg.answer.na') : q.answer }}</span>
              } @else { <span class="ze-a ze-a-other">—</span> }
            </span>
          </div>
        } @empty {
          <p class="ze-empty">{{ 'No question matches this filter.' | t: 'staff.esg.empty' }}</p>
        }
      </section>
    }
  `,
})
export class EsgChecklists {
  readonly lists = input.required<EsgList[]>();
  /** 2026-12-14 (the user, assessor screen): false hides the count tiles and the filter chips (every question is listed). */
  readonly summary = input(true);
  protected readonly filters: EsgFilter[] = ['all', 'yes', 'no', 'na'];
  protected readonly filter = signal<EsgFilter>('all');

  /** Each list's questions numbered by position (the stored codes skip numbers). */
  private readonly all = computed(() => this.lists().map((l) => ({
    key: l.key,
    title: l.title,
    total: l.rows.length,
    items: l.rows.map((r, i) => {
      const answer = str(r, 'Answer');
      return { no: i + 1, question: str(r, 'Question'), answer, kind: esgAnswer(answer), follow: esgFollowUp(r) };
    }),
  })));

  protected readonly counts = computed(() => {
    const items = this.all().flatMap((l) => l.items);
    return { all: items.length, yes: items.filter((q) => q.kind === 'yes').length, no: items.filter((q) => q.kind === 'no').length, na: items.filter((q) => q.kind === 'na').length };
  });

  protected readonly shown = computed(() => {
    const f = this.filter();
    return this.all().map((l) => ({ ...l, items: f === 'all' ? l.items : l.items.filter((q) => q.kind === f) }));
  });
}
