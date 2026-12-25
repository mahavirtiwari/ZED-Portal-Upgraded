import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, HostListener, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { firstValueFrom, filter } from 'rxjs';
import { TextPipe, t } from '../content/page-text';
import { PORTAL_SYSTEM } from '../portal-system';

/** One kind of work waiting for the login (api/staff/attention, AttentionController). */
export interface AttentionItem {
  /** Stable name: allot, reallot, nc-overdue, quality-open, da-allot, sa-allot, review, nc-replies, quality-agency, da-accept, da-assess,
   *  nc-review, site-due, site-review, milestone-review. */
  key: string;
  label: string;
  count: number;
  /** The page that lists it, with its query parameters (e.g. the monitoring tab). */
  link: string;
  query: Record<string, string> | null;
  tone: 'warn' | 'bad' | 'info' | 'good';
  /** A hint for the tile's icon. */
  icon: 'people' | 'clock' | 'chat' | 'refresh' | 'check' | 'calendar' | string;
  /** 2026-12-17: partial-review: the last day of the first case's review window (yyyy-MM-dd), or reviewPassed once one is over. */
  reviewBy?: string | null;
  reviewPassed?: boolean | null;
}

/**
 * 2026-12-17 (the user: the tiles' wording editable in Admin → Texts): each item's label by its key (the dashboard's "Needs your
 * attention" row and the header bell show the same words); an item the page does not know keeps the server's English.
 */
export function attentionLabel(item: AttentionItem): string {
  const consultancy = PORTAL_SYSTEM === 'consultancy';
  switch (item.key) {
    case 'allot': return t('staff.attention.item.allot', 'Units awaiting allotment');
    case 'reallot': return t('staff.attention.item.reallot', 'Rejected, to re-allot');
    case 'nc-overdue': return t('staff.attention.item.ncOverdue', 'NC closures overdue');
    case 'acceptance-overdue': return t('staff.attention.item.acceptanceOverdue', 'Not accepted by the agency in time');
    case 'partial-review': return partialReviewLabel(item);
    case 'quality-open': return t('staff.attention.item.qualityOpen', 'Quality observations open');
    case 'quality-replied': return t('staff.attention.item.qualityReplied', 'Quality observations replied: close or follow up');
    case 'scheme-allot': return t('staff.attention.item.schemeAllot', 'Scheme applications awaiting allotment');
    case 'scheme-onsite-allot': return t('staff.attention.item.schemeOnsiteAllot', 'Onsite verifications to allot');
    case 'scheme-hold': return t('staff.attention.item.schemeHold', 'Scheme applications on hold');
    case 'fa-allot': return t('staff.attention.item.faAllot', 'Financial Assistance awaiting an agency');
    case 'da-allot': return t('staff.attention.item.daAllot', 'Desktop assessments awaiting an assessor');
    case 'sa-allot': return consultancy
      ? t('staff.attention.item.coAllot', 'Milestones awaiting a consultant')
      : t('staff.attention.item.saAllot', 'Site assessments awaiting an assessor');
    case 'review': return consultancy
      ? t('staff.attention.item.milestoneAgencyReview', 'Milestones awaiting your review')
      : t('staff.attention.item.review', 'Assessments awaiting your review');
    case 'nc-replies': return t('staff.attention.item.ncReplies', 'NC replies awaiting review');
    case 'quality-agency': return t('staff.attention.item.qualityAgency', 'Quality observations to answer');
    case 'scheme-accept': return t('staff.attention.item.schemeAccept', 'Applications to accept');
    case 'scheme-qc': return t('staff.attention.item.schemeQc', 'Applications awaiting your QC');
    case 'da-accept': return t('staff.attention.item.daAccept', 'Desktop assessments to accept');
    case 'da-assess': return t('staff.attention.item.daAssess', 'Desktop assessments to assess');
    case 'nc-review': return t('staff.attention.item.ncReview', 'NC replies to review');
    case 'site-due': return t('staff.attention.item.siteDue', 'Site assessments due today or overdue');
    case 'site-review': return t('staff.attention.item.siteReview', 'Site assessments to review');
    case 'milestone-review': return t('staff.attention.item.milestoneReview', 'Milestones to review');
    default: return item.label;
  }
}

/** "Partial rejections to review", with the first review date or a note that a window is over. */
function partialReviewLabel(item: AttentionItem): string {
  const label = t('staff.attention.item.partialReview', 'Partial rejections to review');
  if (item.reviewPassed) return t('staff.attention.item.partialReviewPassed', '{label} (review date passed)', { label });
  if (item.reviewBy) {
    const day = new Date(item.reviewBy + 'T00:00:00');
    if (!Number.isNaN(day.getTime())) {
      const date = day.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
      return t('staff.attention.item.partialReviewBy', '{label} (first by {date})', { label, date });
    }
  }
  return label;
}

export interface AttentionResponse {
  total: number;
  items: AttentionItem[];
}

export const ATTENTION_API = '/api/staff/attention';

/** The roles whose work the server counts (Master Admin, agency / consultant organisation, assessor / consultant). */
export const ATTENTION_ROLES: readonly number[] = [7, 2, 3];

/**
 * 2026-11-17 (approved staff redesign): the work waiting for the signed-in login, shared by the header's bell and the
 * dashboard's "Needs your attention" row. <code>data()</code> is null until loaded; <code>load()</code> asks again when the
 * last answer is older than 30 seconds (the server keeps it as long), <code>refresh()</code> at once (after a change).
 */
@Injectable({ providedIn: 'root' })
export class AttentionService {
  private readonly http = inject(HttpClient);
  readonly data = signal<AttentionResponse | null>(null);
  private loadedAt = 0;
  private pending: Promise<AttentionResponse | null> | null = null;

  load(): Promise<AttentionResponse | null> {
    if (this.data() && Date.now() - this.loadedAt < 30_000) return Promise.resolve(this.data());
    return this.fetch(false);
  }

  refresh(): Promise<AttentionResponse | null> {
    return this.fetch(true);
  }

  private fetch(fresh: boolean): Promise<AttentionResponse | null> {
    if (this.pending && !fresh) return this.pending;
    const call = firstValueFrom(this.http.get<AttentionResponse>(ATTENTION_API, fresh ? { params: { fresh: 'true' } } : {}))
      .then((r) => {
        this.data.set({ total: r.total ?? 0, items: r.items ?? [] });
        this.loadedAt = Date.now();
        return this.data();
      })
      // Optional: without an answer the bell shows no count.
      .catch(() => this.data())
      .finally(() => (this.pending = null));
    this.pending = call;
    return call;
  }
}

/**
 * The header's bell: the badge is the number of items waiting, the panel lists each count with a link to its page (counts of
 * 0 are greyed). Refreshed when the page changes (at most every 30 seconds).
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the designs' 20px bell with a 16px red count ringed in the strip's teal.
 */
@Component({
  selector: 'zed-attention-bell',
  imports: [RouterLink, TextPipe],
  host: { class: 'ab' },
  template: `
    @let d = service.data();
    <button type="button" class="ab-btn" aria-haspopup="true" [attr.aria-expanded]="open()"
            [attr.aria-label]="d?.total ? ('Needs your attention, {count} waiting' | t: 'staff.attention.bellCountAria' : { count: d!.total }) : ('Needs your attention' | t: 'staff.attention.title')" (click)="toggle()">
      <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9M10.3 21a1.94 1.94 0 0 0 3.4 0" /></svg>
      @if (d?.total) { <span class="ab-count" data-total>{{ d!.total > 99 ? '99+' : d!.total }}</span> }
    </button>
    @if (open()) {
      <div class="ab-panel" role="dialog" [attr.aria-label]="'Needs your attention' | t: 'staff.attention.title'">
        <div class="ab-head">{{ 'Needs your attention' | t: 'staff.attention.title' }}</div>
        @if (d === null) {
          <p class="ab-empty">{{ 'Loading…' | t: 'staff.attention.loadingText' }}</p>
        } @else if (!d.total) {
          <p class="ab-empty" data-nothing>{{ 'Nothing is waiting for you.' | t: 'staff.attention.empty' }}</p>
        }
        @if (d?.items?.length) {
          <ul class="ab-list">
            @for (i of d!.items; track i.key) {
              <li>
                <a [routerLink]="i.link" [queryParams]="i.query" [class.ab-zero]="!i.count" (click)="open.set(false)">
                  <b [class]="'ab-n is-' + i.tone">{{ i.count }}</b>&ngsp;<span>{{ label(i) }}</span>
                  <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 6l6 6-6 6" /></svg>
                </a>
              </li>
            }
          </ul>
        }
      </div>
    }
  `,
  styles: `
    :host { position: relative; display: inline-flex; align-items: center; }
    .ab-btn { position: relative; width: 32px; height: 32px; padding: 0; border: 0; border-radius: 8px; background: transparent; display: grid; place-items: center; color: #fff; }
    .ab-btn:hover, .ab-btn:focus-visible { background: rgba(255, 255, 255, 0.12); outline: none; }
    .ab-btn svg { width: 20px; height: 20px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .ab-count { position: absolute; top: 0; right: 1px; min-width: 16px; height: 16px; padding: 0 3px; border: 2px solid var(--zt-dark, #24666b); border-radius: 8px;
      background: #e5654b; color: #fff; font-size: 11px; font-weight: 800; line-height: 12px; text-align: center; }
    .ab-panel { position: absolute; top: calc(100% + 8px); right: -8px; z-index: 1050; width: min(340px, 92vw); max-height: 70vh; overflow: auto;
      background: #fff; border: 1px solid #dfe9ea; border-radius: 10px; box-shadow: 0 12px 32px rgba(16, 61, 64, 0.18); color: #24393b; text-align: left; }
    .ab-head { padding: 12px 14px; font-size: 14.5px; font-weight: 800; border-bottom: 1px solid #edf2f2; }
    .ab-empty { margin: 0; padding: 14px; font-size: 13.5px; color: #5f6f70; }
    .ab-list { list-style: none; margin: 0; padding: 6px; }
    .ab-list a { display: flex; align-items: center; gap: 12px; padding: 9px 10px; border-radius: 8px; color: #24393b; text-decoration: none; font-size: 13.5px; }
    .ab-list a:hover, .ab-list a:focus-visible { background: var(--zt-tint); outline: none; }
    .ab-list a span { flex: 1; }
    .ab-list a svg { width: 16px; height: 16px; fill: none; stroke: #8a9899; stroke-width: 2; }
    .ab-n { min-width: 34px; padding: 3px 6px; border-radius: 8px; text-align: center; font-size: 13px; font-weight: 800; background: var(--zt-tint); color: var(--zt-ink, #173f44); }
    .ab-n.is-warn { background: #fdf1dc; color: #a05f00; }
    .ab-n.is-bad { background: #fbe4e1; color: #b03a2e; }
    .ab-n.is-good { background: #e3f4e8; color: #1e7a3c; }
    .ab-zero { color: #7a8a8b !important; }
    .ab-zero .ab-n { background: #f1f4f4; color: #7a8a8b; }
  `,
})
export class AttentionBell {
  protected readonly service = inject(AttentionService);
  private readonly host = inject(ElementRef<HTMLElement>);
  protected readonly open = signal(false);
  protected readonly label = attentionLabel;

  constructor() {
    void this.service.load();
    // 2026-12-25 (assessor audit): heard on the way down, so a click on a menu tab (which stops the event) closes the list too.
    const outside = (e: Event) => this.outside(e);
    document.addEventListener('click', outside, true);
    inject(DestroyRef).onDestroy(() => document.removeEventListener('click', outside, true));
    inject(Router).events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => void this.service.load());
  }

  /** The click goes on to the page, which closes an open menu (staff-layout closeMenus). */
  protected toggle(): void {
    this.open.update((v) => !v);
    if (this.open()) void this.service.load();
  }

  private outside(event: Event): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) this.open.set(false);
  }

  @HostListener('document:keydown.escape')
  protected escape(): void {
    this.open.set(false);
  }
}
