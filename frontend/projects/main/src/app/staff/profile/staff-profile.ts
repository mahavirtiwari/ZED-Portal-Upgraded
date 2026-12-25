import { Component, computed, inject, signal } from '@angular/core';
import { photoTime } from '../date-text';
import { RouterLink } from '@angular/router';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { TextPipe, t } from '../../content/page-text';
import { LABELS } from '../../portal-labels';
import { PORTAL_SYSTEM } from '../../portal-system';
import { CaseCell, CaseChip, CaseHeader, placeCells } from '../case-overview/case-overview';
import { staffCrumbs } from '../staff-crumbs';
import { staffRoleName } from '../staff-menu';
import { ASSESSOR_ROLE_IDS, ProfileNicSector, StaffProfile, StaffProfileData, subRoleNames } from './staff-profile-data';
import { DashIcon } from '../../msme/dashboard/dash-icon';

interface ProfileCard {
  key: string;
  title: string;
  icon: 'person' | 'org' | 'scope';
  cells: CaseCell[];
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** "02 Dec 2026" (with ", 10:15 AM" when asked); '' when not a date. The server's times are India time without a zone. */
export function profileDate(value: string | null | undefined, withTime = false): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2}))?/.exec(value ?? '');
  if (!m) return '';
  const day = `${m[3]} ${MONTHS[Number(m[2]) - 1] ?? ''} ${m[1]}`;
  return withTime ? photoTime(value) : day;
}

/**
 * 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): My profile, for every staff login on
 * the three portals. Read-only, in the case pages' style (the header card, then cards of label / value cells two to a row with
 * lines between them): the account (user ID, role, contacts in full), the organisation of an assessor / consultant, and the
 * scope (an assessor's levels, modes, states, NIC sectors and sector activity; an agency's verification types, levels, states
 * and purchase orders). Changes stay where they are made today (the agency, the Master Admin, the Admin); the page says who,
 * and links Change Password.
 */
@Component({
  selector: 'zed-staff-profile',
  imports: [RouterLink, TextPipe, CaseHeader, DashIcon],
  template: `
    <zed-case-header [crumbs]="crumbs()" [title]="title()" [chips]="chips()">
      <button type="button" class="btn btn-primary refresh-link" [disabled]="loading()" (click)="load(true)"><zed-dash-icon name="refresh" [size]="16" /> {{ 'Refresh' | t: 'staff.profile.refreshButton' }}</button>
      <a class="btn btn-primary" routerLink="/staff/change-password">{{ 'Change Password' | t: 'staff.profile.changePasswordLink' }}</a>
    </zed-case-header>
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    @if (loading() && !profile()) {
      <p class="text-muted" role="status">{{ 'Loading your profile…' | t: 'staff.profile.loading' }}</p>
    }
    @if (profile()) {
      <p class="zc-note" data-who-edits>{{ whoEdits() }}</p>
      <div class="zc-summary">
        @for (card of cards(); track card.key) {
          <section class="zc-card" [class.sp-wide]="card.key === 'scope' || !profile()?.organisation" [attr.aria-label]="card.title" [attr.data-card]="card.key">
            <div class="zc-card-head">
              <span class="zc-ico" aria-hidden="true">
                @switch (card.icon) {
                  @case ('person') { <svg viewBox="0 0 24 24"><circle cx="12" cy="8" r="4" /><path d="M4 21c1-4 4-6 8-6s7 2 8 6" /></svg> }
                  @case ('org') { <svg viewBox="0 0 24 24"><path d="M3 21h18M5 21V8l7-4 7 4v13M9 21v-6h6v6M9 11h.01M15 11h.01" /></svg> }
                  @default { <svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><circle cx="12" cy="12" r="5" /><circle cx="12" cy="12" r="1" /></svg> }
                }
              </span>
              <h3 class="zc-card-title">{{ card.title }}</h3>
            </div>
            <dl class="zc-grid">
              @for (c of card.cells; track $index) {
                @if (c.filler) { <div class="zc-cell zc-filler" aria-hidden="true"></div> } @else {
                <div class="zc-cell" [class.zc-wide]="c.wide" [attr.data-cell]="c.key || null">
                  <dt>{{ c.label }}</dt>
                  <dd>
                    @if (c.chip) { <span [class]="'zc-chip ' + c.chip">{{ c.value || '—' }}</span> }
                    @else { <span [class.zc-strong]="c.strong">{{ c.value || '—' }}</span> }
                    @if (c.sub) {&ngsp;<small class="zc-sub">{{ c.sub }}</small> }
                  </dd>
                </div>
                }
              }
            </dl>
          </section>
        }
      </div>
    }
  `,
  styles: `
    :host { display: block; }
    /* 2026-12-02: the shared summary now stacks the case pages' cards with four cells to a row; this page keeps its cards side
       by side (the scope card across) with two cells to a row (one on a phone). */
    .zc-summary { grid-template-columns: repeat(2, minmax(0, 1fr)); align-items: start; }
    .zc-summary .sp-wide { grid-column: 1 / -1; }
    .zc-summary .zc-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    @media (max-width: 767.98px) { .zc-summary { grid-template-columns: minmax(0, 1fr); } }
    @media (max-width: 575.98px) { .zc-summary .zc-grid { grid-template-columns: minmax(0, 1fr); } }
  `,
})
export class StaffProfilePage {
  private readonly data = inject(StaffProfileData);
  private readonly user = inject(AuthService).currentUser;

  protected readonly profile = signal<StaffProfile | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.profile.crumb', 'My profile') }));
  protected readonly title = computed(() => this.profile()?.userName || this.user()?.actingUserName || this.user()?.userName || t('staff.profile.title', 'My profile'));

  protected readonly chips = computed<CaseChip[]>(() => {
    const p = this.profile();
    const u = this.user();
    if (!u) return [];
    return [
      { label: t('staff.profile.chip.userId', 'User ID: {id}', { id: p?.userId ?? u.userId }), tone: 'info', key: 'user-id' },
      { label: staffRoleName(u), key: 'role' },
      ...(p ? [{ label: p.isActive ? t('staff.profile.status.active', 'Active') : t('staff.profile.status.blocked', 'Blocked'), tone: p.isActive ? 'good' : 'bad', key: 'status' } as CaseChip] : []),
    ];
  });

  /** Who changes these details: the assessor's agency, the Master Admin (agencies), the Admin (everyone else). */
  protected readonly whoEdits = computed(() => {
    const p = this.profile();
    const org = p?.organisation;
    if (p && ASSESSOR_ROLE_IDS.includes(p.roleId))
      return org?.name
        ? t('staff.profile.whoEdits.assessor', 'Your details are kept by {agency} ({id}): ask them to change them. You can change your password here.', { agency: org.name, id: org.userId })
        : t('staff.profile.whoEdits.assessorNoAgency', 'Your details are kept by your {agency}: ask them to change them. You can change your password here.', { agency: LABELS[PORTAL_SYSTEM].agency });
    if (p?.ownerUserId)
      return !p.ownerUserName || p.ownerUserName.trim().toLowerCase() === p.ownerUserId.trim().toLowerCase()
        ? t('staff.profile.whoEdits.subUserId', 'Your details are kept by {id}: ask them to change them. You can change your password here.', { id: p.ownerUserId })
        : t('staff.profile.whoEdits.subUser', 'Your details are kept by {owner} ({id}): ask them to change them. You can change your password here.', { owner: p.ownerUserName, id: p.ownerUserId });
    if (p?.roleId === 2)
      return t('staff.profile.whoEdits.agency', 'Your details are kept by the Master Admin: ask them to change them. You can change your password here.');
    return t('staff.profile.whoEdits.other', 'Your details are kept by the Admin: ask them to change them. You can change your password here.');
  });

  protected readonly cards = computed<(Omit<ProfileCard, 'cells'> & { cells: ReturnType<typeof placeCells> })[]>(() => {
    const p = this.profile();
    if (!p) return [];
    return this.build(p).map((c) => ({ ...c, cells: placeCells(c.cells, 2) }));
  });

  constructor() {
    void this.load();
  }

  protected async load(force = false): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.profile.set(await this.data.load(force));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  private build(p: StaffProfile): ProfileCard[] {
    const u = this.user();
    const subRoles = subRoleNames(u);
    const account: CaseCell[] = [
      { label: t('staff.profile.userIdLabel', 'User ID'), value: p.userId, strong: true, key: 'userId' },
      { label: t('staff.profile.nameLabel', 'Name'), value: p.userName, key: 'name' },
      { label: t('staff.profile.roleLabel', 'Role'), value: staffRoleName(u), key: 'role' },
      // 2026-12-06 (Consultant audit): a consultant has no desktop/site sub-role of its own (it showed "Desktop verification, Site verification").
      ...(u?.roleId === 2 || (ASSESSOR_ROLE_IDS.includes(u?.roleId ?? 0) && PORTAL_SYSTEM !== 'consultancy')
        ? [{ label: t('staff.profile.subRoleLabel', 'Sub-role'), value: subRoles.join(', ') || t('staff.profile.none', 'None'), key: 'subRole' }]
        : []),
      { label: t('staff.profile.emailLabel', 'E-mail'), value: p.email, key: 'email' },
      { label: t('staff.profile.mobileLabel', 'Mobile'), value: p.mobileNo, key: 'mobile' },
      { label: t('staff.profile.panLabel', 'PAN'), value: p.panNo, key: 'pan' },
      {
        label: t('staff.profile.statusLabel', 'Account status'), key: 'status', chip: p.isActive ? 'good' : 'bad',
        value: p.isActive ? t('staff.profile.status.active', 'Active') : t('staff.profile.status.blocked', 'Blocked'),
      },
      { label: t('staff.profile.createdLabel', 'Created on'), value: profileDate(p.createdOn), key: 'created' },
      { label: t('staff.profile.lastSignInLabel', 'Last sign-in'), value: profileDate(p.previousSignIn, true) || t('staff.profile.firstSignIn', 'This is your first sign-in'), key: 'lastSignIn' },
    ];
    if (p.spocName) account.push({ label: t('staff.profile.spocLabel', 'SPOC name'), value: p.spocName, key: 'spoc' });
    if (p.address || p.pincode)
      account.push({ label: t('staff.profile.addressLabel', 'Address'), value: [p.address, p.pincode].filter(Boolean).join(', '), wide: true, key: 'address' });
    // 2026-12-05 (Operation Admin audit): a sub-user's own login is the account above; the account it works for is shown here.
    if (p.ownerUserId)
      account.push({
        // 2026-12-06 (Consultancy Operation Admin audit): a Master Admin named as its ID ("ConsultancyAdmin") is written once.
        label: t('staff.profile.ownerLabel', 'Works for'), value: p.ownerUserName || p.ownerUserId,
        sub: !p.ownerUserName || p.ownerUserName.trim().toLowerCase() === p.ownerUserId.trim().toLowerCase() ? undefined : p.ownerUserId, wide: true, key: 'owner',
      });
    else if (p.actingUserId)
      account.push({
        label: t('staff.profile.subUserLabel', 'Signed in as'), value: p.actingUserName || p.actingUserId, sub: p.actingUserId, wide: true, key: 'actingUser',
      });
    const cards: ProfileCard[] = [{ key: 'account', title: t('staff.profile.accountTitle', 'Account'), icon: 'person', cells: account }];

    if (p.organisation) {
      const o = p.organisation;
      cards.push({
        key: 'organisation', title: t('staff.profile.organisationTitle', 'Organisation'), icon: 'org', cells: [
          { label: LABELS[PORTAL_SYSTEM].agency, value: o.name || o.userId, sub: o.name ? o.userId : null, strong: true, wide: true, key: 'orgName' },
          { label: t('staff.profile.orgSpocLabel', 'SPOC'), value: o.spocName, key: 'orgSpoc' },
          { label: t('staff.profile.orgMobileLabel', 'Mobile'), value: o.mobileNo, key: 'orgMobile' },
          { label: t('staff.profile.orgEmailLabel', 'E-mail'), value: o.email, wide: true, key: 'orgEmail' },
        ],
      });
    }

    const all = t('staff.profile.all', 'All');
    const states = (list: string[]) => (list.length ? list.join(', ') : t('staff.profile.allStates', 'All states'));
    const sectors = (list: ProfileNicSector[]) =>
      list.length ? list.map((s) => (s.name ? `${s.code} – ${s.name}` : s.code)).join('; ') : t('staff.profile.allSectors', 'All NIC sectors');
    const activity = (a: string | null) => (a && a !== 'Both' ? a : t('staff.profile.activityBoth', 'Both (Manufacturing and Services)'));

    if (p.assessor) {
      const s = p.assessor;
      const cells: CaseCell[] = [];
      if (s.levels)
        cells.push({
          label: t('staff.profile.levelsLabel', 'Levels and modes'), wide: true, key: 'levels',
          value: s.levels.length ? s.levels.map((l) => `${l.name}: ${l.modes.join(', ')}`).join('; ') : t('staff.profile.noLevels', 'No level ticked yet'),
        });
      cells.push(
        { label: t('staff.profile.statesLabel', 'Applicable states'), value: states(s.states), wide: true, key: 'states' },
        { label: t('staff.profile.sectorsLabel', 'NIC sectors'), value: sectors(s.nicSectors), wide: true, key: 'sectors' },
        { label: t('staff.profile.activityLabel', 'Sector activity'), value: activity(s.sectorActivity), wide: true, key: 'activity' },
      );
      cards.push({
        key: 'scope', icon: 'scope', cells,
        title: PORTAL_SYSTEM === 'consultancy' ? t('staff.profile.scopeTitleConsultant', 'Where you may be allotted') : t('staff.profile.scopeTitle', 'What you may assess'),
      });
    }

    if (p.agency) {
      const a = p.agency;
      const types = [
        a.desktopVerification ? t('staff.profile.type.desktop', 'Desktop') : '',
        a.siteVerification ? t('staff.profile.type.site', 'Site') : '',
        a.financialVerification ? t('staff.profile.type.financial', 'Financial') : '',
      ].filter(Boolean);
      const cells: CaseCell[] = [{ label: t('staff.profile.typesLabel', 'Verification types'), value: types.join(', ') || t('staff.profile.none', 'None'), wide: true, key: 'types' }];
      if (a.levels) {
        const allowed = a.levels.filter((l) => l.allowed).map((l) => l.name);
        const stopped = a.levels.filter((l) => !l.allowed).map((l) => l.name);
        cells.push({
          label: t('staff.profile.agencyLevelsLabel', 'Levels'), wide: true, key: 'levels',
          value: stopped.length === 0 ? all + (allowed.length ? ` (${allowed.join(', ')})` : '') : allowed.join(', ') || t('staff.profile.none', 'None'),
          sub: stopped.length ? t('staff.profile.levelsStopped', 'Not allotted: {levels}', { levels: stopped.join(', ') }) : null,
        });
      }
      cells.push(
        { label: t('staff.profile.preferredStatesLabel', 'Preferred states'), value: states(a.states), wide: true, key: 'states' },
        { label: t('staff.profile.sectorsLabel', 'NIC sectors'), value: sectors(a.nicSectors), wide: true, key: 'sectors' },
        { label: t('staff.profile.activityLabel', 'Sector activity'), value: activity(a.sectorActivity), wide: true, key: 'activity' },
      );
      if (a.purchaseOrders.length)
        cells.push({
          label: t('staff.profile.poLabel', 'Purchase orders'), wide: true, key: 'po',
          value: a.purchaseOrders.map((po) => t('staff.profile.poLine', '{level}: {used} of {cases} cases used or in progress, {left} left', {
            level: po.name, used: po.used + po.inProgress, cases: po.cases, left: po.left,
          })).join('; '),
        });
      cards.push({ key: 'scope', title: t('staff.profile.agencyScopeTitle', 'What you may be allotted'), icon: 'scope', cells });
    }
    return cards;
  }
}
