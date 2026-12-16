import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { states as allStates } from '../../msme/shared/states';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { PORTAL_LABELS } from '../../portal-labels';
import { PersonLink } from '../linkage/person-link';
import { LinkTree, LinkageApi, TreeMember, TreeOrganisation, roleWord } from '../linkage/linkage.api';
import { staffCrumbs } from '../staff-crumbs';
import { UsersTabs } from './users-tabs';
import { OrgPeoplePanel } from './org-people-panel';

type ActiveFilter = '' | 'active' | 'disabled';

interface ShownOrganisation { org: TreeOrganisation | null; members: TreeMember[]; open: number }

/**
 * 2026-12-05 (people / organisation linkage): the Organisation tree tab of the Master Admin's Users pages. Each agency (consultant
 * organisation on consultancy) with its assessors (consultants), the counts of people and open cases, and filters for level, state
 * and active. Every name opens the linkage side panel. People not linked to any organisation come last (only for a login with no
 * agency limit: the server leaves them out otherwise).
 */
@Component({
  selector: 'zed-organisation-tree',
  imports: [FormsModule, PageHead, UsersTabs, PersonLink, OrgPeoplePanel, TextPipe],
  template: `
    <zed-page-head [crumbs]="crumbs" [title]="'Organisation tree' | t: 'staff.orgTree.title'"
                   [subtitle]="'Each {agency} with its {people}. Click a name for its links and open cases.' | t: 'staff.orgTree.subtitle' : { agency: labels.agency, people: labels.assessors }" />
    <!-- 2026-12-15 (the user: "numbers can be shown in top section only and card can be removed"): the counts in the tabs bar. -->
    <zed-users-tabs [counts]="totals()" />

    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }

    <div class="ot-bar">
      @if (levels().length) {
        <label class="ot-field"><span>{{ 'Level' | t: 'staff.orgTree.filter.level' }}</span>
          <select class="form-select" [ngModel]="level()" (ngModelChange)="setLevel($event)">
            <option value="">{{ 'All levels' | t: 'staff.orgTree.filter.allLevels' }}</option>
            @for (l of levels(); track l) { <option [value]="l">{{ l }}</option> }
          </select>
        </label>
      }
      <label class="ot-field"><span>{{ 'State' | t: 'staff.orgTree.filter.state' }}</span>
        <select class="form-select" [ngModel]="state()" (ngModelChange)="state.set($event)">
          <option value="">{{ 'All states' | t: 'staff.orgTree.filter.allStates' }}</option>
          @for (s of states(); track s) { <option [value]="s">{{ s }}</option> }
        </select>
      </label>
      <label class="ot-field"><span>{{ 'Status' | t: 'staff.orgTree.filter.status' }}</span>
        <select class="form-select" [ngModel]="active()" (ngModelChange)="active.set($event)">
          <option value="">{{ 'Active and disabled' | t: 'staff.orgTree.filter.all' }}</option>
          <option value="active">{{ 'Active' | t: 'staff.orgTree.filter.active' }}</option>
          <option value="disabled">{{ 'Disabled' | t: 'staff.orgTree.filter.disabled' }}</option>
        </select>
      </label>
      <label class="ot-field ot-grow"><span>{{ 'Name or ID' | t: 'staff.orgTree.filter.text' }}</span>
        <input class="form-control" type="search" [ngModel]="text()" (ngModelChange)="text.set($event)" />
      </label>
    </div>


    @if (loading()) {
      <p class="text-muted">{{ 'Loading…' | t: 'staff.orgTree.loading' }}</p>
    } @else if (!shown().length) {
      <p class="text-muted">{{ 'Nothing matches these filters.' | t: 'staff.orgTree.empty' }}</p>
    } @else {
      <ul class="ot-list">
        @for (g of shown(); track g.org?.id ?? '-') {
          <li class="ot-org" [class.sel]="isOpen(g)" [attr.data-org]="g.org?.id ?? 'unlinked'">
            <div class="ot-head">
              <span class="ot-av" aria-hidden="true">{{ (g.org?.name || g.org?.id || '–').charAt(0).toUpperCase() }}</span>
              <div class="ot-who">
                @if (g.org; as o) {
                  <span class="ot-name"><zed-person-link [id]="o.id" [name]="o.name" /></span>
                  <small>{{ o.id }}@if (o.states.length) { · {{ stateList(o.states) }} }</small>
                } @else {
                  <span class="ot-name"><b>{{ 'Not linked to any organisation' | t: 'staff.orgTree.unlinked' }}</b></span>
                }
              </div>
              <div class="ot-chips">
                @if (g.org && !g.org.active) { <span class="ot-chip bad">{{ 'Disabled' | t: 'staff.orgTree.disabledChip' }}</span> }
                @for (l of g.org?.levels ?? []; track l) { <span class="ot-chip">{{ l }}</span> }
                <span class="ot-chip info">{{ '{n} people' | t: 'staff.orgTree.peopleCount' : { n: g.members.length } }}</span>
                <span class="ot-chip" [class.warn]="g.open > 0">{{ '{n} open' | t: 'staff.orgTree.openCount' : { n: g.open } }}</span>
              </div>
              <!-- 2026-12-15 (the user: "Side panel can be used to show the consultants list"). -->
              <button type="button" class="btn btn-primary btn-sm ot-people" (click)="toggle(g)" [attr.aria-label]="toggleLabel(g)">{{ labels.assessors }} ›</button>
            </div>
          </li>
        }
      </ul>
    }
    @if (openGroup(); as g) {
      <zed-org-people-panel [orgId]="g.org?.id ?? ''" [name]="groupName(g)" [members]="g.members"
        [subtitle]="(g.org ? g.org.id + ' · ' : '') + ('{n} people' | t: 'staff.orgTree.peopleCount' : { n: g.members.length }) + ' · ' + ('{n} open' | t: 'staff.orgTree.openCount' : { n: g.open })"
        (closed)="selected.set(null)" />
    }
  `,
  styles: `
    .ot-bar { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px; margin: 0 0 14px; padding: 14px 16px; border-radius: 14px; background: #fff; box-shadow: 0 2px 10px rgba(23, 55, 59, .06); }
    .ot-field { display: flex; flex-direction: column; gap: 4px; min-width: 160px; margin: 0; font-size: 12px; font-weight: 600; color: #3d5559; }
    .ot-grow { flex: 1; min-width: 200px; }
    .ot-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
    .ot-org { border: 1px solid #d7e3e4; border-radius: 12px; background: #fff; }
    .ot-head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; padding: 12px 16px; }
    .ot-av { flex: none; width: 38px; height: 38px; border-radius: 50%; display: grid; place-items: center; background: var(--zt-tint); color: var(--zt-dark); font-weight: 800; }
    .ot-org.sel { border: 2px solid var(--zt-dark); background: var(--zt-tint-2); }
    .ot-people { white-space: nowrap; }
    .ot-who { flex: 1; min-width: 200px; display: flex; flex-direction: column; gap: 2px; overflow-wrap: anywhere; }
    .ot-name { font-size: 14px; }
    .ot-who small, .ot-sub { font-size: 11.5px; color: #6f8487; }
    .ot-sub { display: block; }
    .ot-chips { display: flex; flex-wrap: wrap; gap: 6px; }
    .ot-chip { display: inline-block; padding: 2px 9px; border-radius: 999px; background: #eef3f3; color: #3d5559; font-size: 11.5px; font-weight: 600; }
    .ot-chip.good { background: #e3f4ea; color: #1f7a45; }
    .ot-chip.bad { background: #fbe7e5; color: #a8372c; }
    .ot-chip.warn { background: #fdf1dc; color: #8a5a07; }
    .ot-chip.info { background: var(--zt-tint); color: var(--zt-dark); }
  `,
})
export class OrganisationTreePage {
  private readonly api = inject(LinkageApi);
  protected readonly labels = PORTAL_LABELS;
  protected readonly roleWord = roleWord;
  protected readonly crumbs = staffCrumbs({ label: t('staff.orgTree.title', 'Organisation tree') });

  protected readonly tree = signal<LinkTree | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly level = signal('');
  protected readonly state = signal('');
  protected readonly active = signal<ActiveFilter>('');
  protected readonly text = signal('');
  /** The organisation whose people the side panel shows (by ID; '-' the unlinked group). */
  protected readonly selected = signal<string | null>(null);

  protected readonly levels = computed(() => this.tree()?.levels ?? []);
  /**
   * 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): with a level chosen, the states of the
   * organisations and people of that level.
   */
  protected readonly states = computed(() => {
    const tree = this.tree();
    const level = this.level();
    if (!tree || !level) return tree?.states ?? [];
    const seen = new Set<string>();
    const add = (x: { states: string[]; levels: string[] }) => { if (x.levels.includes(level)) x.states.forEach((st) => seen.add(st)); };
    for (const org of tree.organisations) { add(org); org.members.forEach(add); }
    tree.unlinked.forEach(add);
    return tree.states.filter((st) => seen.has(st));
  });

  /** Another level: a state none of its organisations or people covers is cleared. */
  protected setLevel(value: string): void {
    this.level.set(value ?? '');
    if (this.state() && !this.states().includes(this.state())) this.state.set('');
  }

  /**
   * 2026-12-11 (Consultancy Master Admin audit): an organisation or person covering every state and UT showed all 36 names in
   * capitals under its name; "All states and UTs (36)" instead, the names only when some are covered.
   */
  protected stateList(list: readonly string[]): string {
    const all = allStates().length;
    return all && list.length >= all ? t('staff.orgTree.allStates', 'All states and UTs ({count})', { count: list.length }) : list.join(', ');
  }

  protected readonly shown = computed<ShownOrganisation[]>(() => {
    const tree = this.tree();
    if (!tree) return [];
    const level = this.level(), state = this.state(), active = this.active(), q = this.text().trim().toLowerCase();
    const filtered = !!(level || state || active || q);
    const matches = (x: { id: string; name: string; active: boolean; states: string[]; levels: string[] }) =>
      (!level || x.levels.includes(level)) && (!state || x.states.includes(state))
      && (!active || (active === 'active') === x.active)
      && (!q || x.id.toLowerCase().includes(q) || (x.name ?? '').toLowerCase().includes(q));
    const groups: ShownOrganisation[] = [];
    for (const org of tree.organisations) {
      const members = org.members.filter(matches);
      if (filtered && !members.length && !matches(org)) continue;
      groups.push({ org, members: filtered ? members : org.members, open: org.openCases });
    }
    const loose = tree.unlinked.filter(matches);
    if (loose.length) groups.push({ org: null, members: loose, open: loose.reduce((n, m) => n + m.openCases, 0) });
    return groups;
  });

  protected readonly totals = computed(() => {
    const groups = this.shown();
    return {
      organisations: groups.filter((g) => g.org).length,
      people: groups.reduce((n, g) => n + g.members.length, 0),
      open: groups.reduce((n, g) => n + g.open, 0),
    };
  });

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.tree.set(await this.api.tree());
    } catch {
      this.error.set(t('staff.orgTree.loadError', 'Could not load the organisation tree. Please try again.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected isOpen(g: ShownOrganisation): boolean {
    return this.selected() === (g.org?.id ?? '-');
  }

  /** The group in the side panel, as the filters show it now. */
  protected readonly openGroup = computed(() => this.shown().find((g) => this.isOpen(g)) ?? null);

  protected groupName(g: ShownOrganisation): string {
    return g.org?.name || g.org?.id || t('staff.orgTree.unlinked', 'Not linked to any organisation');
  }

  protected toggleLabel(g: ShownOrganisation): string {
    return t('staff.orgTree.showPeople', 'Show the {people} of {name}', { people: this.labels.assessors, name: this.groupName(g) });
  }

  protected toggle(g: ShownOrganisation): void {
    const key = g.org?.id ?? '-';
    this.selected.set(this.selected() === key ? null : key);
  }
}
