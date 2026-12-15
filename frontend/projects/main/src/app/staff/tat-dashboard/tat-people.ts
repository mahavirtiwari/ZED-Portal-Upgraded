import { Component, computed, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { TatDrill } from './tat-open';
import { TatInsights, TatOrgCard, TatPersonRow, tatBandName, tatBandTone, tatDays, tatMeter, tatModuleName } from './tat-dashboard.api';

/** Cards shown before "See all", and people rows per page. */
export const ORG_CARDS = 6;
export const PEOPLE_PAGE = 25;

/**
 * 2026-12-15 (approved TAT dashboard v3, "Organisations and consultants"; "Agencies and assessors" on the other portals): four figures,
 * a scorecard per organisation (open, late now, on-time share of its stage checks, average days per stage, band; average days against the
 * TAT at each stage it or its people hold; its people; its cases) — the first six, then "See all" in the side panel — and a row per
 * person (organisation, open, late now, finished, on-time share, open milestones, average days late, band), filtered by late or on time,
 * searchable, 25 a page; a row opens the person's open cases.
 */
@Component({
  selector: 'zed-tat-people',
  imports: [TextPipe, DashIcon, FormsModule, SideDrawer, NgTemplateOutlet],
  templateUrl: './tat-people.html',
  styleUrls: ['./tat-ui.scss', './tat-people.scss'],
})
export class TatPeople {
  readonly insights = input.required<TatInsights>();
  readonly hideNames = input(false);
  /** The handholding's words (organisations and consultants) rather than agencies and assessors. */
  readonly orgWord = input(false);
  readonly drill = output<TatDrill>();

  protected readonly sort = signal<'late' | 'open' | 'name'>('late');
  protected readonly allOrgs = signal(false);
  protected readonly who = signal<'' | 'late' | 'ok'>('');
  /** 2026-12-15 (approved Assessment mock-up): desktop or site assessors ('' = all). */
  protected readonly role = signal<'' | 'desktop' | 'site'>('');
  protected readonly query = signal('');
  protected readonly page = signal(0);

  protected readonly days = tatDays;
  protected readonly meter = tatMeter;
  protected readonly bandName = tatBandName;
  protected readonly bandTone = tatBandTone;
  protected readonly moduleName = tatModuleName;

  protected readonly orgs = computed(() => {
    const list = [...(this.insights().organisations ?? [])];
    const name = (o: TatOrgCard) => (o.name ?? o.id ?? '').toLowerCase();
    // Server order: band, then late now; "most late first" puts those late now on top (a stable sort keeps the rest).
    if (this.sort() === 'late') list.sort((a, b) => b.lateNow - a.lateNow);
    else if (this.sort() === 'open') list.sort((a, b) => b.open - a.open || name(a).localeCompare(name(b)));
    else if (this.sort() === 'name') list.sort((a, b) => name(a).localeCompare(name(b)));
    return list;
  });
  protected readonly shownOrgs = computed(() => this.orgs().slice(0, ORG_CARDS));
  protected readonly multiModule = computed(() => new Set((this.insights().organisations ?? []).map((o) => o.module)).size > 1);

  protected readonly people = computed(() => this.insights().people ?? []);
  /** The open milestones column, where the handholding's consultants are listed. */
  protected readonly hasMilestones = computed(() => this.people().some((p) => p.milestones.length > 0));
  /** The role column and switch, where assessors are listed (Assessment, Surveillance). */
  protected readonly hasRoles = computed(() => this.people().some((p) => !!p.role));
  protected readonly roleCounts = computed(() => ({
    desktop: this.people().filter((p) => p.role === 'desktop' || p.role === 'both').length,
    site: this.people().filter((p) => p.role === 'site' || p.role === 'both').length,
  }));
  protected readonly counts = computed(() => ({
    all: this.people().length,
    late: this.people().filter((p) => p.lateNow > 0).length,
    ok: this.people().filter((p) => p.lateNow === 0).length,
  }));
  protected readonly matching = computed(() => {
    const q = this.query().trim().toLowerCase();
    const r = this.role();
    return this.people().filter((p) => (this.who() === '' || (this.who() === 'late') === p.lateNow > 0)
      && (!r || p.role === r || p.role === 'both')
      && (!q || `${p.name ?? ''} ${p.id} ${p.agencyName ?? ''}`.toLowerCase().includes(q)));
  });
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.matching().length / PEOPLE_PAGE)));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pages() - 1);
    return this.matching().slice(p * PEOPLE_PAGE, (p + 1) * PEOPLE_PAGE);
  });

  /** The figures: organisations, people working, stage checks on time, and those needing attention. */
  protected readonly figures = computed(() => {
    const orgs = this.insights().organisations ?? [];
    const working = this.people().filter((p) => p.open > 0);
    const open = working.reduce((n, p) => n + p.open, 0);
    const checks = orgs.reduce((n, o) => n + o.checks, 0);
    const within = orgs.reduce((n, o) => n + o.within, 0);
    const lateOrgs = orgs.filter((o) => o.lateNow > 0 || o.band === 'breaching').length;
    const latePeople = this.people().filter((p) => p.lateNow > 0).length;
    return {
      orgs: orgs.length, working: working.length, each: working.length ? open / working.length : null, checks, within,
      percent: checks ? Math.round((100 * within) / checks) : null, lateOrgs, latePeople,
    };
  });

  protected orgLabel(o: TatOrgCard, i: number): string {
    return o.name ?? o.id ?? (this.orgWord()
      ? t('staff.tatDashboard.people.hiddenOrg', 'Organisation {n}', { n: i + 1 })
      : t('staff.tatDashboard.agencies.hiddenName', 'Agency {n}', { n: i + 1 }));
  }

  protected initial(s: string | null): string {
    return (s ?? '?').trim().charAt(0).toUpperCase() || '?';
  }

  protected setWho(w: '' | 'late' | 'ok'): void {
    this.who.set(w);
    this.page.set(0);
  }

  protected setRole(r: '' | 'desktop' | 'site'): void {
    this.role.set(r);
    this.page.set(0);
  }

  protected roleName(p: TatPersonRow): string {
    return p.role === 'both' ? t('staff.tatDashboard.people.roleBoth', 'Desktop + site')
      : p.role === 'desktop' ? t('staff.tatDashboard.people.roleDesktop', 'Desktop') : t('staff.tatDashboard.people.roleSite', 'Site');
  }

  protected search(q: string): void {
    this.query.set(q);
    this.page.set(0);
  }

  protected openOrg(o: TatOrgCard, i: number): void {
    if (!o.id) return;
    this.drill.emit({ title: this.orgLabel(o, i), pick: { kind: 'open', pickModule: o.module, agency: o.id }, count: o.open });
  }

  protected openPerson(p: TatPersonRow): void {
    this.drill.emit({ title: p.name ?? p.id, pick: { kind: 'open', pickModule: p.module, person: p.id }, count: p.open });
  }

  /** "M1 3 · M2 1" (the open milestones), '–' when none. */
  protected milestones(p: TatPersonRow): string {
    const parts = p.milestones.map((n, i) => (n ? `M${i + 1} ${n}` : '')).filter((x) => !!x);
    return parts.length ? parts.join(' · ') : '–';
  }

  protected personType(p: TatPersonRow): string {
    switch (p.type) {
      case 'consultant': return t('staff.tatDashboard.owner.consultant', 'Consultant');
      case 'verification-officer': return t('staff.tatDashboard.owner.officer', 'Verification officer');
      default: return t('staff.tatDashboard.owner.assessor', 'Assessor');
    }
  }
}
