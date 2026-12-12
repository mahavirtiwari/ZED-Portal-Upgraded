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
  imports: [FormsModule, PageHead, UsersTabs, PersonLink, TextPipe],
  template: `
    <zed-page-head [crumbs]="crumbs" [title]="'Organisation tree' | t: 'staff.orgTree.title'"
                   [subtitle]="'Each {agency} with its {people}. Click a name for its links and open cases.' | t: 'staff.orgTree.subtitle' : { agency: labels.agency, people: labels.assessors }" />
    <zed-users-tabs />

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
      <div class="ot-actions">
        <button type="button" class="btn btn-default" (click)="expandAll(true)">{{ 'Expand all' | t: 'staff.orgTree.expandAll' }}</button>
        <button type="button" class="btn btn-default" (click)="expandAll(false)">{{ 'Collapse all' | t: 'staff.orgTree.collapseAll' }}</button>
      </div>
    </div>

    <div class="ot-counts" data-counts>
      <span>{{ labels.agencies }}: <b>{{ totals().organisations }}</b></span>
      <span>{{ labels.assessors }}: <b>{{ totals().people }}</b></span>
      <span>{{ 'Open cases of the organisations' | t: 'staff.orgTree.openCases' }}: <b>{{ totals().open }}</b></span>
    </div>

    @if (loading()) {
      <p class="text-muted">{{ 'Loading…' | t: 'staff.orgTree.loading' }}</p>
    } @else if (!shown().length) {
      <p class="text-muted">{{ 'Nothing matches these filters.' | t: 'staff.orgTree.empty' }}</p>
    } @else {
      <ul class="ot-list">
        @for (g of shown(); track g.org?.id ?? '-') {
          <li class="ot-org" [attr.data-org]="g.org?.id ?? 'unlinked'">
            <div class="ot-head">
              <button type="button" class="ot-toggle" [attr.aria-expanded]="isOpen(g)" (click)="toggle(g)"
                      [attr.aria-label]="toggleLabel(g)">
                <svg viewBox="0 0 24 24" aria-hidden="true" [class.open]="isOpen(g)"><path d="m9 6 6 6-6 6" /></svg>
              </button>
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
            </div>
            @if (isOpen(g)) {
              @if (g.members.length) {
                <table class="table ot-table">
                  <thead>
                    <tr>
                      <th>{{ 'Name' | t: 'staff.orgTree.column.name' }}</th>
                      <th>{{ 'Role' | t: 'staff.orgTree.column.role' }}</th>
                      <th>{{ 'Levels' | t: 'staff.orgTree.column.levels' }}</th>
                      <th>{{ 'States' | t: 'staff.orgTree.column.states' }}</th>
                      <th class="text-center">{{ 'Open cases' | t: 'staff.orgTree.column.open' }}</th>
                      <th class="text-center">{{ 'Status' | t: 'staff.orgTree.column.status' }}</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (m of g.members; track m.id) {
                      <tr [attr.data-member]="m.id">
                        <td><zed-person-link [id]="m.id" [name]="m.name" /><small class="ot-sub">{{ m.id }}</small></td>
                        <td>{{ roleWord(m.roleId) }}</td>
                        <td>{{ m.levels.join(', ') || '—' }}</td>
                        <td>{{ stateList(m.states) || '—' }}</td>
                        <td class="text-center">{{ m.openCases }}</td>
                        <td class="text-center">
                          @if (m.active) { <span class="ot-chip good">{{ 'Active' | t: 'staff.orgTree.activeChip' }}</span> }
                          @else { <span class="ot-chip bad">{{ 'Disabled' | t: 'staff.orgTree.disabledChip' }}</span> }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              } @else {
                <p class="ot-none">{{ 'No {people} match these filters.' | t: 'staff.orgTree.noMembers' : { people: labels.assessors } }}</p>
              }
            }
          </li>
        }
      </ul>
    }
  `,
  styles: `
    .ot-bar { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px; margin: 0 0 14px; }
    .ot-field { display: flex; flex-direction: column; gap: 4px; min-width: 160px; margin: 0; font-size: 12px; font-weight: 600; color: #3d5559; }
    .ot-grow { flex: 1; min-width: 200px; }
    .ot-actions { display: flex; flex-wrap: wrap; gap: 8px; }
    .ot-counts { display: flex; flex-wrap: wrap; gap: 8px 22px; margin: 0 0 12px; font-size: 13px; color: #3d5559; }
    .ot-counts b { color: #17373b; font-size: 15px; }
    .ot-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
    .ot-org { border: 1px solid #d7e3e4; border-radius: 10px; background: #fff; }
    .ot-head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; padding: 10px 14px; }
    .ot-toggle { flex: none; display: inline-flex; width: 30px; height: 30px; align-items: center; justify-content: center; border: 1px solid #cfdcdd;
      border-radius: 8px; background: #f6f9f9; color: #17373b; }
    .ot-toggle svg { width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 2.2; transition: transform 0.15s; }
    .ot-toggle svg.open { transform: rotate(90deg); }
    .ot-who { flex: 1; min-width: 200px; display: flex; flex-direction: column; gap: 2px; overflow-wrap: anywhere; }
    .ot-name { font-size: 14px; }
    .ot-who small, .ot-sub { font-size: 11.5px; color: #6f8487; }
    .ot-sub { display: block; }
    .ot-chips { display: flex; flex-wrap: wrap; gap: 6px; }
    .ot-chip { display: inline-block; padding: 2px 9px; border-radius: 999px; background: #eef3f3; color: #3d5559; font-size: 11.5px; font-weight: 600; }
    .ot-chip.good { background: #e3f4ea; color: #1f7a45; }
    .ot-chip.bad { background: #fbe7e5; color: #a8372c; }
    .ot-chip.warn { background: #fdf1dc; color: #8a5a07; }
    .ot-chip.info { background: #e3f1f3; color: #1f6f78; }
    .ot-table { margin: 0; border-top: 1px solid #e6eeef; font-size: 12.5px; }
    .ot-table td { vertical-align: top; overflow-wrap: anywhere; }
    .ot-none { margin: 0; padding: 10px 14px 12px 56px; font-size: 12.5px; color: #6f8487; }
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
  /** Expanded organisations (by ID; '-' the unlinked group). */
  private readonly expanded = signal<ReadonlySet<string>>(new Set());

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
    return this.expanded().has(g.org?.id ?? '-');
  }

  protected toggleLabel(g: ShownOrganisation): string {
    const name = g.org?.name || g.org?.id || t('staff.orgTree.unlinked', 'Not linked to any organisation');
    return this.isOpen(g) ? t('staff.orgTree.collapse', 'Collapse {name}', { name }) : t('staff.orgTree.expand', 'Expand {name}', { name });
  }

  protected toggle(g: ShownOrganisation): void {
    const key = g.org?.id ?? '-';
    const next = new Set(this.expanded());
    if (next.has(key)) next.delete(key); else next.add(key);
    this.expanded.set(next);
  }

  protected expandAll(open: boolean): void {
    this.expanded.set(open ? new Set(this.shown().map((g) => g.org?.id ?? '-')) : new Set());
  }
}
