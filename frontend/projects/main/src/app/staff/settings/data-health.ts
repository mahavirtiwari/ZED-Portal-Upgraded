import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { SideDrawer } from '../side-drawer';
import { TestRecordTick } from './test-record-tick';
import { TextPipe, t } from '../../content/page-text';

export const DATA_HEALTH_API = '/api/staff/data-health';

/** DataHealthController.Item. */
export interface HealthItem {
  kind: 'login' | 'subuser' | 'po' | 'level' | 'unit' | 'document' | 'po-level';
  id: string;
  name: string;
  sub: string | null;
  problem: string;
  value: string | null;
  hint: string | null;
  fixRoute: string | null;
  fixBy: string | null;
  /** Null: the record cannot be ticked as a test record. */
  isTest: boolean | null;
  roleId: number | null;
}

export interface HealthCheck { key: string; count: number; items: HealthItem[]; more: boolean; error: boolean }

export interface HealthSummary { checks: HealthCheck[]; testLogins: number; testPos: number; checkedOn: string }

/** The unit's own details are corrected by the unit (DataHealthController.MsmeApp). */
export const MSME_APP = '@msme-app';

/** The checks' titles and what each looks for (Admin-editable wording). */
export function checkTitle(key: string): string {
  switch (key) {
    case 'assessors': return t('staff.dataHealth.check.assessors.title', 'Assessors without type or sector');
    case 'emails': return t('staff.dataHealth.check.emails.title', 'E-mail addresses that look wrong');
    case 'tat': return t('staff.dataHealth.check.tat.title', 'Levels without TAT days');
    case 'test-data': return t('staff.dataHealth.check.testData.title', 'Records that look like test data');
    case 'units': return t('staff.dataHealth.check.units.title', 'Units without plant state or district');
    case 'pos': return t('staff.dataHealth.check.pos.title', 'Purchase orders used up');
    default: return key;
  }
}

export function checkHelp(key: string): string {
  switch (key) {
    case 'assessors': return t('staff.dataHealth.check.assessors.help', 'Active assessors with no assessor type or no sector (Manufacturing / Services). Their agency sets them on the assessor form.');
    case 'emails': return t('staff.dataHealth.check.emails.help', 'Staff, agency, assessor and sub-user logins: a missing or badly formed address, a mistyped domain, a name typed with swapped letters, the same address on several logins.');
    case 'tat': return t('staff.dataHealth.check.tat.help', 'Enabled levels (Silver, Gold, ZED-X and the levels the Admin added) with a timed status that has no days in Administration → TAT.');
    case 'test-data': return t('staff.dataHealth.check.testData.help', 'Logins, purchase orders and documents named test / sample / dummy, keyboard strings such as "fsdvsdg", or a role name used as a name.');
    case 'units': return t('staff.dataHealth.check.units.help', 'Registered units whose plant state or district is blank.');
    case 'pos': return t('staff.dataHealth.check.pos.help', 'Agency purchase orders whose cases are all completed or in progress: allotment to the agency for that level has stopped.');
    default: return '';
  }
}

/** What looks wrong, in words. */
export function problemText(i: HealthItem): string {
  const v = { hint: i.hint ?? '', value: i.value ?? '' };
  switch (i.problem) {
    case 'noType': return t('staff.dataHealth.problem.noType', 'No assessor type');
    case 'noSector': return t('staff.dataHealth.problem.noSector', 'No sector (Manufacturing / Services)');
    case 'noTypeNoSector': return t('staff.dataHealth.problem.noTypeNoSector', 'No assessor type and no sector');
    case 'emailMissing': return t('staff.dataHealth.problem.emailMissing', 'No e-mail address');
    case 'emailFormat': return t('staff.dataHealth.problem.emailFormat', 'Not a valid e-mail address');
    case 'emailDomain': return t('staff.dataHealth.problem.emailDomain', 'The domain looks mistyped: did you mean {hint}?', v);
    case 'emailName': return t('staff.dataHealth.problem.emailName', 'Does not match the name: did you mean "{hint}"?', v);
    case 'emailDuplicate': return t('staff.dataHealth.problem.emailDuplicate', 'The same address as {hint}', v);
    case 'tatMissing': return t('staff.dataHealth.problem.tatMissing', '{value} status(es) without days', v);
    case 'testWord': return t('staff.dataHealth.problem.testWord', 'Named test / sample / dummy');
    case 'keyboard': return t('staff.dataHealth.problem.keyboard', 'Looks like keyboard typing');
    case 'noVowels': return t('staff.dataHealth.problem.noVowels', 'Looks like random letters');
    case 'repeated': return t('staff.dataHealth.problem.repeated', 'Repeated letters');
    case 'roleName': return t('staff.dataHealth.problem.roleName', 'A role name used as a name');
    case 'ticked': return t('staff.dataHealth.problem.ticked', 'Ticked as a test record');
    case 'noState': return t('staff.dataHealth.problem.noState', 'No plant state');
    case 'noDistrict': return t('staff.dataHealth.problem.noDistrict', 'No plant district');
    case 'noStateNoDistrict': return t('staff.dataHealth.problem.noStateNoDistrict', 'No plant state or district');
    case 'poUsedUp': return t('staff.dataHealth.problem.poUsedUp', 'Used up: {value} cases completed or in progress', v);
    default: return i.problem;
  }
}

/** The kind of record (a login by its role). */
export function kindText(i: HealthItem): string {
  if (i.kind === 'login' || i.kind === 'po-level') {
    switch (i.roleId) {
      case 2: return t('staff.dataHealth.kind.agency', 'Assessment agency');
      case 3: return t('staff.dataHealth.kind.assessor', 'Assessor');
      case 6: return t('staff.dataHealth.kind.dfo', 'MSME DFO');
      case 7: return t('staff.dataHealth.kind.masterAdmin', 'Master Admin');
      case 8: return t('staff.dataHealth.kind.ministry', 'Ministry');
      case 10: return t('staff.dataHealth.kind.dashboardAdmin', 'Dashboard Admin');
      default: return t('staff.dataHealth.kind.login', 'Login');
    }
  }
  switch (i.kind) {
    case 'subuser': return t('staff.dataHealth.kind.subUser', 'Sub-user / Operation Admin');
    case 'po': return t('staff.dataHealth.kind.po', 'Purchase order');
    case 'level': return t('staff.dataHealth.kind.level', 'Certification level');
    case 'unit': return t('staff.dataHealth.kind.unit', 'Unit');
    case 'document': return t('staff.dataHealth.kind.document', 'Document / video');
    default: return '';
  }
}

/** The kinds of record the tick applies to. */
export function tickKind(i: HealthItem): 'user' | 'po' | null {
  return i.isTest === null ? null : i.kind === 'login' ? 'user' : i.kind === 'po' ? 'po' : null;
}

/**
 * 2026-12-05 (after the Master Admin audit of 2026-12-04): Administration → Data health. The records that need attention, each check
 * with its count, the list in the right-hand side panel and where it is fixed (the Admin's screen, else the login that fixes it).
 * Logins and purchase orders can be ticked as test records here (also on User Management and the PO card). Main portal, Admin only.
 */
@Component({
  selector: 'zed-staff-data-health',
  imports: [DatePipe, FormsModule, RouterLink, SideDrawer, TestRecordTick, TextPipe],
  templateUrl: './data-health.html',
  styleUrl: './data-health.scss',
})
export class DataHealthPage {
  private readonly http = inject(HttpClient);

  protected readonly summary = signal<HealthSummary | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly openKey = signal<string | null>(null);
  protected readonly query = signal('');

  protected readonly open = computed(() => this.summary()?.checks.find((c) => c.key === this.openKey()) ?? null);
  protected readonly attention = computed(() => (this.summary()?.checks ?? []).reduce((n, c) => n + c.count, 0));
  protected readonly rows = computed(() => {
    const c = this.open();
    if (!c) return [];
    const q = this.query().trim().toLowerCase();
    if (!q) return c.items;
    return c.items.filter((i) => [i.id, i.name, i.sub, i.value, i.hint, i.fixBy, problemText(i), kindText(i)].some((s) => (s ?? '').toLowerCase().includes(q)));
  });

  protected readonly title = checkTitle;
  protected readonly help = checkHelp;
  protected readonly problem = problemText;
  protected readonly kind = kindText;
  protected readonly tick = tickKind;
  protected readonly msmeApp = MSME_APP;

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      this.summary.set(await firstValueFrom(this.http.get<HealthSummary>(DATA_HEALTH_API)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected show(key: string): void {
    this.query.set('');
    this.openKey.set(key);
  }

  protected close(): void {
    this.openKey.set(null);
  }

  /** A tick changed in the list: the item and the counts follow without reading everything again. */
  protected ticked(item: HealthItem, isTest: boolean): void {
    const s = this.summary();
    if (!s) return;
    const checks = s.checks.map((c) => {
      const items = c.items.map((i) => (i.kind === item.kind && i.id === item.id ? { ...i, isTest } : i));
      const counted = (i: HealthItem) => i.isTest !== true && i.problem !== 'ticked';
      const count = c.key === 'units' || c.key === 'tat' ? c.count : items.filter(counted).length;
      return { ...c, items, count };
    });
    const delta = isTest ? 1 : -1;
    this.summary.set({
      ...s, checks,
      testLogins: s.testLogins + (item.kind === 'login' ? delta : 0),
      testPos: s.testPos + (item.kind === 'po' ? delta : 0),
    });
  }

  protected countText(c: HealthCheck): string {
    if (c.error) return t('staff.dataHealth.card.error', 'Not checked');
    return c.count === 0 ? t('staff.dataHealth.card.clear', 'All clear') : t('staff.dataHealth.card.count', '{count} need attention', { count: c.count });
  }

  protected subtitle(c: HealthCheck): string {
    return c.more
      ? t('staff.dataHealth.drawer.more', '{count} in all; the latest {shown} are listed', { count: c.count, shown: c.items.length })
      : t('staff.dataHealth.drawer.count', '{count} need attention · {listed} listed', { count: c.count, listed: c.items.length });
  }
}
