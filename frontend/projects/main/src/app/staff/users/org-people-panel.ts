import { Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TextPipe, t } from '../../content/page-text';
import { PORTAL_LABELS } from '../../portal-labels';
import { PersonLink } from '../linkage/person-link';
import { TreeMember, roleWord } from '../linkage/linkage.api';
import { SideDrawer } from '../side-drawer';

type PeopleFilter = 'all' | 'open' | 'disabled' | `role:${string}`;

/** People shown at a time; "Show 25 more" adds the next ones. */
export const ORG_PEOPLE_PAGE = 25;

/**
 * 2026-12-15 (the user: "Side panel can be used to show the consultants list"; "the organisation have 100+ consultants. How you
 * are going to show them?"): an organisation's people in the right side panel of the Organisation tree. A search (name or ID),
 * chips with counts (all, each role, with open cases, disabled), 25 people at a time with "Show 25 more", and a link to the full
 * people list filtered to this organisation.
 */
@Component({
  selector: 'zed-org-people-panel',
  imports: [SideDrawer, PersonLink, RouterLink, TextPipe],
  template: `
    <zed-side-drawer id="org-people" tone="teal" [avatar]="initial(name())" [title]="name()" [subtitle]="subtitle()" (closed)="closed.emit()">
      <div class="op-tools">
        <input class="form-control" type="search" [value]="query()" (input)="setQuery($any($event.target).value)"
               [placeholder]="'Search name or ID' | t: 'staff.orgTree.panel.search'" [attr.aria-label]="'Search name or ID' | t: 'staff.orgTree.panel.search'" />
        <div class="op-chips" role="group" [attr.aria-label]="'Show' | t: 'staff.orgTree.panel.filterAria'">
          @for (c of chips(); track c.key) {
            <button type="button" class="op-chip" [class.on]="filter() === c.key" [attr.aria-pressed]="filter() === c.key" [attr.data-chip]="c.key" (click)="setFilter(c.key)">{{ c.label }} <b>{{ c.count }}</b></button>
          }
        </div>
      </div>
      @if (page().length) {
        <ul class="op-list">
          @for (m of page(); track m.id) {
            <li class="op-row" [attr.data-member]="m.id">
              <span class="op-av" [class.off]="!m.active" aria-hidden="true">{{ initial(m.name || m.id) }}</span>
              <div class="op-who">
                <zed-person-link [id]="m.id" [name]="m.name" />
                <small>{{ m.id }} <span class="op-role" [class.alt]="m.roleId === 33">{{ role(m.roleId) }}</span>@if (m.levels.length) { · {{ m.levels.join(', ') }} }</small>
              </div>
              <div class="op-end">
                <span class="op-st" [class.off]="!m.active">{{ m.active ? ('Active' | t: 'staff.orgTree.activeChip') : ('Disabled' | t: 'staff.orgTree.disabledChip') }}</span>
                <small [class.warn]="m.openCases > 0">{{ '{n} open' | t: 'staff.orgTree.openCount' : { n: m.openCases } }}</small>
              </div>
            </li>
          }
        </ul>
        <div class="op-more" data-more>
          <span>{{ 'Showing {shown} of {total}' | t: 'staff.orgTree.panel.showing' : { shown: page().length, total: matching().length } }}</span>
          @if (page().length < matching().length) {
            <button type="button" class="btn btn-primary btn-sm" (click)="more()">{{ 'Show {n} more' | t: 'staff.orgTree.panel.more' : { n: nextCount() } }}</button>
          }
        </div>
      } @else {
        <p class="op-none">{{ 'Nobody matches.' | t: 'staff.orgTree.panel.none' }}</p>
      }
      @if (orgId()) {
        <a drawer-foot class="op-all" routerLink="/staff/users/assessors" [queryParams]="{ agencyId: orgId() }">{{ 'Open all {n} in the {people} list ›' | t: 'staff.orgTree.panel.openAll' : { n: members().length, people: labels.assessors } }}</a>
      }
    </zed-side-drawer>
  `,
  styles: `
    .op-tools { position: sticky; top: -20px; z-index: 1; margin: -20px -28px 0; padding: 14px 28px 12px; background: #f6fafa; border-bottom: 1px solid #e3eaea; }
    .op-chips { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 10px; }
    .op-chip { border: 1px solid #cfdcdd; border-radius: 999px; padding: 3px 11px; background: #fff; color: var(--zt-ink); font-size: 12px; font-weight: 600; }
    .op-chip b { margin-left: 3px; font-weight: 800; }
    .op-chip.on { background: var(--zt-dark); border-color: var(--zt-dark); color: #fff; }
    .op-list { list-style: none; margin: 0; padding: 0; }
    .op-row { display: flex; align-items: flex-start; gap: 12px; padding: 10px 2px; border-bottom: 1px solid #e6eeef; }
    .op-av { flex: none; width: 34px; height: 34px; border-radius: 50%; display: grid; place-items: center; background: var(--zt-tint); color: var(--zt-dark); font-size: 12px; font-weight: 800; }
    .op-av.off { background: #fbe9e7; color: #b23a2f; }
    .op-who { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; overflow-wrap: anywhere; font-size: 13.5px; }
    .op-who small, .op-end small { font-size: 12px; color: #6f8487; }
    .op-role { display: inline-block; margin-left: 2px; padding: 1px 8px; border-radius: 999px; background: var(--zt-tint); color: var(--zt-dark); font-size: 11px; font-weight: 700; }
    .op-role.alt { background: #f1ecfa; color: #5b3f99; }
    .op-end { flex: none; display: flex; flex-direction: column; align-items: flex-end; gap: 4px; }
    .op-end small.warn { color: #8a5a07; font-weight: 700; }
    .op-st { padding: 2px 10px; border-radius: 999px; background: #e2f4e7; color: #1e6b34; font-size: 11.5px; font-weight: 700; }
    .op-st.off { background: #fbe9e7; color: #b23a2f; }
    .op-more { display: flex; justify-content: space-between; align-items: center; gap: 10px; padding: 12px 2px 0; font-size: 12.5px; color: #5c7072; }
    .op-none { margin: 14px 0 0; font-size: 13px; color: #6f8487; }
    .op-all { color: var(--zt-dark); font-weight: 700; font-size: 13px; }
  `,
})
export class OrgPeoplePanel {
  /** The organisation's ID ('' for people not linked to any organisation: no link to the full list). */
  readonly orgId = input('');
  readonly name = input.required<string>();
  readonly subtitle = input('');
  /** The organisation's people (after the page's filters). */
  readonly members = input.required<TreeMember[]>();
  readonly closed = output<void>();

  protected readonly labels = PORTAL_LABELS;
  protected readonly role = roleWord;
  protected readonly query = signal('');
  protected readonly filter = signal<PeopleFilter>('all');
  private readonly limit = signal(ORG_PEOPLE_PAGE);

  protected readonly chips = computed(() => {
    const list = this.members();
    const roles = new Map<string, number>();
    for (const m of list) roles.set(roleWord(m.roleId), (roles.get(roleWord(m.roleId)) ?? 0) + 1);
    const chips: { key: PeopleFilter; label: string; count: number }[] = [{ key: 'all', label: t('staff.orgTree.panel.all', 'All'), count: list.length }];
    // Each role only when there are two (one role is the "All" chip again).
    if (roles.size > 1) for (const [r, n] of roles) chips.push({ key: `role:${r}`, label: r, count: n });
    const open = list.filter((m) => m.openCases > 0).length;
    if (open) chips.push({ key: 'open', label: t('staff.orgTree.panel.withOpen', 'With open cases'), count: open });
    const off = list.filter((m) => !m.active).length;
    if (off) chips.push({ key: 'disabled', label: t('staff.orgTree.disabledChip', 'Disabled'), count: off });
    return chips;
  });

  protected readonly matching = computed(() => {
    const q = this.query().trim().toLowerCase();
    const f = this.filter();
    return this.members().filter((m) =>
      (f === 'all' || (f === 'open' ? m.openCases > 0 : f === 'disabled' ? !m.active : `role:${roleWord(m.roleId)}` === f))
      && (!q || m.id.toLowerCase().includes(q) || (m.name ?? '').toLowerCase().includes(q)));
  });

  protected readonly page = computed(() => this.matching().slice(0, this.limit()));
  protected readonly nextCount = computed(() => Math.min(ORG_PEOPLE_PAGE, this.matching().length - this.page().length));

  protected initial(text: string): string {
    return (text ?? '').trim().charAt(0).toUpperCase();
  }

  protected setQuery(value: string): void {
    this.query.set(value);
    this.limit.set(ORG_PEOPLE_PAGE);
  }

  protected setFilter(key: PeopleFilter): void {
    this.filter.set(key);
    this.limit.set(ORG_PEOPLE_PAGE);
  }

  protected more(): void {
    this.limit.update((n) => n + ORG_PEOPLE_PAGE);
  }
}
