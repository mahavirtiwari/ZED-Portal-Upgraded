import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { TatDrill } from './tat-open';
import { TatOrgScore } from './tat-org-card';
import { TatOrgTable } from './tat-org-table';
import { TatPersonTable } from './tat-person-table';
import { TatInsights, TatOrgCard, tatDays } from './tat-dashboard.api';

/**
 * 2026-12-15 (approved TAT dashboard v3, "Organisations and consultants"; "Agencies and assessors" on the other portals), 2026-12-25
 * (approved role dashboards): the figures, every organisation in a table (search, sort, pages of 25; a row opens its scorecard) and every
 * person in one. An agency's own page shows its own scorecard and its people.
 */
@Component({
  selector: 'zed-tat-people',
  imports: [TextPipe, NgTemplateOutlet, TatOrgScore, TatOrgTable, TatPersonTable],
  templateUrl: './tat-people.html',
  styleUrls: ['./tat-ui.scss'],
  styles: `@media (min-width: 1200px) { .tf-strip.three { grid-template-columns: repeat(3, minmax(0, 1fr)); } }`,
})
export class TatPeople {
  readonly insights = input.required<TatInsights>();
  readonly hideNames = input(false);
  /** The handholding's words (organisations and consultants) rather than agencies and assessors. */
  readonly orgWord = input(false);
  /** An agency's own page. */
  readonly own = input(false);
  readonly drill = output<TatDrill>();

  protected readonly days = tatDays;

  protected readonly bandHint = computed(() => {
    const b = this.insights().bands;
    return t('staff.tatDashboard.people.bandNote', 'Band: Within = under {within}% of stage checks past the TAT, Average = {within}% to {breaching}%, Breaching = {breaching}% or more, Low volume = fewer than {min} checks.',
      { within: b.withinBelow, breaching: b.breachingFrom, min: b.minChecks });
  });

  /** The figures: organisations, people working, stage checks on time, and those needing attention. */
  protected readonly figures = computed(() => {
    const orgs = this.insights().organisations ?? [];
    const people = this.insights().people ?? [];
    const working = people.filter((p) => p.open > 0);
    const open = working.reduce((n, p) => n + p.open, 0);
    const checks = orgs.reduce((n, o) => n + o.checks, 0);
    const within = orgs.reduce((n, o) => n + o.within, 0);
    return {
      orgs: orgs.length, working: working.length, each: working.length ? open / working.length : null, checks, within,
      percent: checks ? Math.round((100 * within) / checks) : null,
      lateOrgs: orgs.filter((o) => o.lateNow > 0 || o.band === 'breaching').length, latePeople: people.filter((p) => p.lateNow > 0).length,
    };
  });

  protected openOwn(o: TatOrgCard): void {
    this.drill.emit({ title: o.name ?? o.id ?? '', pick: { kind: 'open', pickModule: o.module, agency: o.id ?? undefined }, count: o.open });
  }
}
