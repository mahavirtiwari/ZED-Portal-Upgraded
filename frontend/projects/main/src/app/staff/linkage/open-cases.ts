import { Component, OnDestroy, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '@zed/shared';
import { TextPipe } from '../../content/page-text';
import { LinkCaseCard } from './case-card';
import {
  LinkCase, LinkCaseSearch, LinkStatus, LinkUser, LinkageApi, MIN_SEARCH, MONITORING_ROUTE, REST_COLOUR, StatusColour, canOpenMonitoring,
  monitoringParams, statusColours, statusKey,
} from './linkage.api';

/** A status row: its key, colour and newest cases. */
export interface StatusRow extends LinkStatus { key: string; colour: StatusColour; latest: LinkCase[] }

/** Statuses listed before "+ N more statuses". */
export const STATUSES_SHOWN = 6;
/** "Find a case" shows from this many open cases on (more than 10). */
export const SEARCH_FROM = 11;

/**
 * 2026-12-22 (approved "Open cases by status" redesign; the user: "in future there will be lot of such cases. How will you be
 * integrating all the cases in a side panel? There will be too much scrolling."): an organisation's open cases in its panel, one
 * block instead of the status list and the hidden case list. The total, a thin bar of the status mix (each status in its fixed
 * colour, the same on its dot and count), one closed row per status sorted by count, past six behind "+ N more statuses (M
 * cases)". A row opens (closing any other) to its 5 newest cases as cards, then "View all N cases in the list →" (Monitoring with
 * the agency and the status's stage) for a login that may open Monitoring, else "Showing 5 of N". Above 10 open cases, "Find a
 * case" searches the organisation's open cases on the server (3 characters or more, up to 10 cards); clearing it returns here.
 */
@Component({
  selector: 'zed-link-open-cases',
  imports: [RouterLink, TextPipe, LinkCaseCard],
  templateUrl: './open-cases.html',
  styleUrl: './open-cases.scss',
})
export class LinkOpenCases implements OnDestroy {
  readonly user = input.required<LinkUser>();

  private readonly api = inject(LinkageApi);
  private readonly auth = inject(AuthService);
  protected readonly monitoringRoute = MONITORING_ROUTE;
  protected readonly minSearch = MIN_SEARCH;
  /** The status open (its key), none at first. */
  protected readonly openKey = signal<string | null>(null);
  protected readonly allStatuses = signal(false);
  protected readonly query = signal('');
  protected readonly found = signal<LinkCaseSearch | null>(null);
  protected readonly searching = signal(false);
  protected readonly searchFailed = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;
  private requestNo = 0;

  protected readonly canViewAll = computed(() => canOpenMonitoring(this.auth.currentUser()));

  /** Sorted by count, highest first (ties keep the server's status order). */
  protected readonly rows = computed<StatusRow[]>(() => {
    const list = this.user().byStatus;
    const colours = statusColours(list);
    return list.map((s) => ({ ...s, key: statusKey(s), colour: colours.get(statusKey(s))!, latest: s.latest ?? [] }))
      .map((s, i) => ({ s, i })).sort((a, b) => b.s.cases - a.s.cases || a.i - b.i).map((x) => x.s);
  });
  protected readonly shown = computed(() => this.allStatuses() ? this.rows() : this.rows().slice(0, STATUSES_SHOWN));
  protected readonly rest = computed(() => this.rows().slice(STATUSES_SHOWN));
  protected readonly restCases = computed(() => this.rest().reduce((n, s) => n + s.cases, 0));
  protected readonly total = computed(() => this.rows().reduce((n, s) => n + s.cases, 0));
  /** The bar: each shown status in its colour; the ones behind "+ N more" as one grey part. */
  protected readonly bar = computed(() => {
    const total = this.total() || 1;
    const parts = this.shown().map((s) => ({ key: s.key, colour: s.colour.solid, width: (s.cases * 100) / total }));
    if (!this.allStatuses() && this.restCases()) parts.push({ key: 'rest', colour: REST_COLOUR.solid, width: (this.restCases() * 100) / total });
    return parts;
  });
  protected readonly showSearch = computed(() => this.user().openCases >= SEARCH_FROM);
  protected readonly searchActive = computed(() => this.query().trim().length >= MIN_SEARCH);

  constructor() {
    // Another organisation: everything closed again.
    effect(() => {
      this.user();
      untracked(() => {
        clearTimeout(this.timer);
        this.requestNo++;
        this.openKey.set(null);
        this.allStatuses.set(false);
        this.query.set('');
        this.found.set(null);
        this.searching.set(false);
        this.searchFailed.set(false);
      });
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.timer);
  }

  /** One status open at a time: opening one closes the other; a second click closes it. */
  protected toggle(key: string): void {
    this.openKey.set(this.openKey() === key ? null : key);
  }

  protected viewAllParams(row: StatusRow): Record<string, string | number> {
    return monitoringParams(this.user().id, row.status);
  }

  /** Typing searches after a short pause; under 3 characters (or cleared) the statuses come back. */
  protected typed(value: string): void {
    this.query.set(value);
    clearTimeout(this.timer);
    const no = ++this.requestNo;
    const text = value.trim();
    if (text.length < MIN_SEARCH) {
      this.found.set(null);
      this.searching.set(false);
      this.searchFailed.set(false);
      return;
    }
    this.searching.set(true);
    this.timer = setTimeout(() => void this.search(text, no), 300);
  }

  private async search(text: string, no: number): Promise<void> {
    try {
      const result = await this.api.organisationCases(this.user().id, text);
      if (no !== this.requestNo) return;
      this.found.set(result);
      this.searchFailed.set(false);
    } catch {
      if (no !== this.requestNo) return;
      this.found.set(null);
      this.searchFailed.set(true);
    } finally {
      if (no === this.requestNo) this.searching.set(false);
    }
  }
}
