import { DatePipe, DecimalPipe, NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { NavigationStart, Router, RouterLink } from '@angular/router';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { blockHistoryItems } from '../users/history-panel';
import { PORTAL_SYSTEM } from '../../portal-system';
import { PersonLink } from './person-link';
import { LinkCase, LinkMsme, LinkSearch, LinkUser, LinkageApi, LinkageService, MIN_SEARCH, caseLink, partWord, roleWord, userPageLink } from './linkage.api';

type Loaded = { kind: 'user'; data: LinkUser } | { kind: 'msme'; data: LinkMsme } | { kind: 'search'; data: LinkSearch | null };

/**
 * 2026-12-05 (the product owner: Master Admin and Operation Admin "have to search in new tabs for assessor/consultant etc, linkages
 * with their respective organisation"): the people / organisation linkage panel, the History-style right drawer (zed-side-drawer),
 * drawn once by the staff frame and opened by every clickable name (zed-person-link), "Find anyone" in the header and the
 * Organisation tree.
 * <ul>
 * <li>A person: ID, e-mail and mobile in full, PAN, organisation (clickable), levels, sectors, states, active or blocked, the open
 * cases with their status (each opens its details page), the onsite days ahead (one onsite assessment at a time), the rating, and
 * the linkage history (creation, blocks, link edits).</li>
 * <li>An organisation: contact, purchase orders, its people (clickable, with their open cases), open cases by status, states and
 * sectors.</li>
 * <li>A unit (from Find anyone): contact, PAN and its cases with their organisation and people.</li>
 * </ul>
 * A name clicked inside replaces the content; the Back arrow returns along the chain. The search box at the top searches every
 * login and unit the signed-in role may see (the server checks role, screen and scope). Esc and the × close it (the frame's Esc
 * closes the drawer on top); following a link closes it too.
 */
@Component({
  selector: 'zed-linkage-panel',
  imports: [SideDrawer, TextPipe, PersonLink, RouterLink, DatePipe, DecimalPipe, NgTemplateOutlet],
  templateUrl: './linkage-panel.html',
  styleUrl: './linkage-panel.scss',
})
export class LinkagePanel {
  protected readonly linkage = inject(LinkageService);
  private readonly api = inject(LinkageApi);
  protected readonly consultancy = PORTAL_SYSTEM === 'consultancy';
  protected readonly surveillance = PORTAL_SYSTEM === 'surveillance';

  protected readonly loaded = signal<Loaded | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly text = signal('');
  private readonly box = viewChild<ElementRef<HTMLInputElement>>('box');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  private requestNo = 0;

  protected readonly caseLink = caseLink;
  protected readonly roleWord = roleWord;
  protected readonly partWord = partWord;
  protected readonly minSearch = MIN_SEARCH;
  /** 2026-12-10 (agency panel redesign): states and sectors shown before "+N more". */
  protected readonly shortList = SHORT_LIST;
  /** The lists opened with "+N more" ('states', 'sectors'); closed again for the next person. */
  protected readonly expanded = signal<ReadonlySet<string>>(new Set());
  protected readonly levelTone = levelTone;
  protected readonly niceName = niceName;

  protected readonly user = computed(() => { const l = this.loaded(); return l?.kind === 'user' ? l.data : null; });
  protected readonly msme = computed(() => { const l = this.loaded(); return l?.kind === 'msme' ? l.data : null; });
  protected readonly search = computed(() => { const l = this.loaded(); return l?.kind === 'search' ? l.data : null; });
  protected readonly history = computed(() => blockHistoryItems(this.user()?.history ?? [], this.consultancy ? t('staff.linkage.history.coWord', 'consultant organisation') : undefined));
  protected readonly pageLink = computed(() => { const u = this.user(); return u ? userPageLink(u.kind, u.id) : null; });

  protected readonly title = computed(() => {
    const c = this.linkage.current();
    if (!c || c.kind === 'search') return t('staff.linkage.search.title', 'Find anyone');
    return this.user()?.name ?? this.msme()?.unitName ?? c.name ?? c.id;
  });

  /** 2026-12-10: the header's round initials (none in Find anyone). */
  protected readonly initials = computed(() => {
    const c = this.linkage.current();
    if (!c || c.kind === 'search' || this.loading()) return '';
    const name = this.user()?.name ?? this.msme()?.unitName ?? this.msme()?.enterpriseName ?? '';
    return initialsOf(name);
  });

  protected readonly subtitle = computed(() => {
    const c = this.linkage.current();
    if (!c || c.kind === 'search') return t('staff.linkage.search.subtitle', 'Assessors, consultants, agencies, consultant organisations and MSMEs');
    const u = this.user();
    if (u) return `${roleWord(u.roleId)} · ${u.id}`;
    return `${t('staff.linkage.msme.word', 'MSME')} · ${c.id}`;
  });

  constructor() {
    effect(() => {
      const target = this.linkage.current();
      untracked(() => { this.expanded.set(new Set()); void this.load(target); });
    });
    // Following a link (a case's details page, a full profile) closes the panel.
    inject(Router).events.pipe(takeUntilDestroyed()).subscribe((e) => { if (e instanceof NavigationStart) this.linkage.close(); });
  }

  private async load(target: ReturnType<LinkageService['current']>): Promise<void> {
    const no = ++this.requestNo;
    this.error.set('');
    if (!target) { this.loaded.set(null); return; }
    if (target.kind === 'search') {
      this.text.set(target.text);
      if (target.text.trim().length < MIN_SEARCH) { this.loaded.set({ kind: 'search', data: null }); this.loading.set(false); this.focusBox(); return; }
    }
    this.loading.set(true);
    try {
      const next: Loaded = target.kind === 'search' ? { kind: 'search', data: await this.api.search(target.text.trim()) }
        : target.kind === 'msme' ? { kind: 'msme', data: await this.api.msme(target.id) }
        : { kind: 'user', data: await this.api.user(target.id) };
      if (no !== this.requestNo) return;
      this.loaded.set(next);
      if (target.kind !== 'search') this.text.set('');
    } catch (e) {
      if (no !== this.requestNo) return;
      this.loaded.set(null);
      this.error.set(e instanceof HttpErrorResponse && e.status === 404
        ? t('staff.linkage.notFound', 'Not found, or outside what your login may see.')
        : t('staff.linkage.loadError', 'Could not load the details. Please try again.'));
    } finally {
      if (no === this.requestNo) this.loading.set(false);
    }
  }

  private focusBox(): void {
    setTimeout(() => this.box()?.nativeElement.focus());
  }

  /** Typing searches after a short pause (one search step, replaced as the text changes). */
  protected typed(value: string): void {
    this.text.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.linkage.setSearch(value), 300);
  }

  protected submit(): void {
    clearTimeout(this.searchTimer);
    this.linkage.setSearch(this.text());
  }

  /** The case's people other than the person shown (the panel's own person is not listed again). */
  protected others(c: LinkCase): LinkCase['people'] {
    const me = this.user()?.id.toUpperCase();
    return c.people.filter((p) => p.id.toUpperCase() !== me);
  }

  protected myParts(c: LinkCase): string {
    const me = this.user()?.id.toUpperCase();
    return c.people.filter((p) => p.id.toUpperCase() === me).map((p) => partWord(p.part)).join(', ');
  }

  protected shown<T>(list: readonly T[], name: string): readonly T[] {
    return this.expanded().has(name) || list.length <= SHORT_LIST ? list : list.slice(0, SHORT_LIST);
  }

  protected toggle(name: string): void {
    const next = new Set(this.expanded());
    if (!next.delete(name)) next.add(name);
    this.expanded.set(next);
  }

  protected poWord(state: string): string {
    switch (state) {
      case 'Stopped': return t('staff.linkage.po.stopped', 'Stopped: PO cases used up');
      case 'Low': return t('staff.linkage.po.low', 'Running low');
      case 'Open': return t('staff.linkage.po.open', 'Open');
      default: return t('staff.linkage.po.none', 'No PO');
    }
  }

  protected hitWord(type: string, roleId: number): string {
    return type === 'msme' ? t('staff.linkage.msme.word', 'MSME') : roleWord(roleId);
  }
}

/** 2026-12-10 (agency panel redesign): states and sectors listed before "+N more". */
export const SHORT_LIST = 8;

/** Up to two initials of a name ("WTC Agency" → "WA"; "M/S Paras Engineers" → "PE"). */
export function initialsOf(name: string): string {
  const words = name.replace(/^M\/S\.?\s*/gi, '').split(/[^A-Za-z0-9]+/).filter((w) => w.length > 0);
  return words.slice(0, 2).map((w) => w[0].toUpperCase()).join('');
}

/** The level colour of a level chip (Bronze, Silver, Gold, ZED-X); '' for the other levels. */
export function levelTone(code: string, name = ''): string {
  const key = `${code} ${name}`.toLowerCase();
  if (key.includes('bronze')) return 'bronze';
  if (key.includes('silver')) return 'silver';
  if (key.includes('gold')) return 'gold';
  if (key.includes('zedx') || key.includes('zed-x')) return 'zedx';
  return '';
}

const SMALL_WORDS = new Set(['and', 'of', 'the']);

/** A state as written in the masters (often capitals) in normal case: "ANDAMAN AND NICOBAR ISLANDS" → "Andaman and Nicobar Islands". */
export function niceName(value: string): string {
  if (value !== value.toUpperCase()) return value;
  return value.toLowerCase().split(/(\s+)/)
    .map((w, i) => (i > 0 && SMALL_WORDS.has(w)) || !w.trim() ? w : w[0].toUpperCase() + w.slice(1)).join('');
}
