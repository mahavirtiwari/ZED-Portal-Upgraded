import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { AllotPage } from './allot';
import { AssessmentResultsPage, searchKind } from './assessment-results';
import { ClientPager } from '../pager';
import { ToastService } from '../toast';
import { TableExport } from '../table-export';
import { DaAllotmentPage } from './da-allotment';
import { DaVerificationPage } from './da-verification';
import { NonConformancesPage } from './non-conformances';
import { verifyHttp } from '../login-scope.testing';

describe('assessment list pages', () => {
  let http: HttpTestingController;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function flushConfig() {
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
  }

  function buttons(el: HTMLElement, label: string): HTMLElement[] {
    return Array.from(el.querySelectorAll<HTMLElement>('button, input[type=button]')).filter(
      (b) => (b instanceof HTMLInputElement ? b.value : b.textContent?.trim()) === label,
    );
  }

  /** 2026-12-11: opens the "Select agency" drop-down of the allot side panel. */
  async function openMenu(fixture: ComponentFixture<unknown>, el: HTMLElement) {
    if (!el.querySelector('[data-menu]')) el.querySelector<HTMLButtonElement>('[data-drawer="allot-drawer"] [data-select]')!.click();
    await settle(fixture);
  }

  /** Picks the first agency that can be allotted from the drop-down. */
  async function chooseFirst(fixture: ComponentFixture<unknown>, el: HTMLElement) {
    await openMenu(fixture, el);
    el.querySelector<HTMLElement>('[data-menu] [data-option]')!.click();
    await settle(fixture);
  }

  async function create<T>(type: Type<T>) {
    const fixture = TestBed.createComponent(type);
    await settle(fixture);
    flushConfig();
    return fixture;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  /** 2026-11-18: Completed / Rejected also ask for their count cards (not checked by every test). */
  const noCounts = { total: 0, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null };
  afterEach(() => {
    for (const r of http.match((r) => r.url.endsWith('/counts'))) r.flush(noCounts);
    verifyHttp(http);
  });

  /** An ISO date `days` before today (the API's PaidOn). */
  function daysAgo(days: number): string {
    const d = new Date();
    d.setDate(d.getDate() - days);
    return d.toISOString();
  }

  function flushAttention() {
    for (const r of http.match((r) => r.url === '/api/staff/attention')) r.flush({ total: 0, items: [] });
  }

  const allotRows = () => [
    { ZedId: 'ZEDMSME000001', Certification: 'Bronze', PUnitName: 'Unit 1', CertificationStatus: 2, PaidOn: daysAgo(3), PDistrictName: 'Pune', PStateName: 'Maharashtra', EnterpriseTypee: 'Small' },
    { ZedId: 'ZEDMSME000002', Certification: 'Silver', PUnitName: 'Unit 2', CertificationStatus: 3, CertificationBodyUserId: 'AGENCY1', AgencyName: 'Agency One', ReasonForRejection: 'Busy', RejectionRemarks: 'No assessor free this month' },
    { ZedId: 'ZEDMSME000003', Certification: 'Gold', PUnitName: 'Unit 3', CertificationStatus: 2, PaidOn: daysAgo(10), UnitAddress: 'Plot 4, Kanpur' },
  ];

  const chip = (el: HTMLElement, label: string) => [...el.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => b.textContent!.includes(label))!;

  it('Allot: an agency whose PO for the level is used up is shown stopped and cannot be chosen (2026-11-18)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: allotRows() });
    await settle(fixture);
    (el.querySelectorAll('tbody tr')[1].querySelector('.al-act') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne((r) => r.url === '/api/staff/assessment/allot/agencies').flush([
      { userId: 'AGENCY1', userName: 'Agency One', poStopped: true, poMessage: 'Allotment to Agency One for Bronze has stopped.', poLeft: 0 },
      { userId: 'AGENCY2', userName: 'Agency Two', poStopped: false, poLeft: 4 },
    ]);
    await settle(fixture);
    // 2026-12-12 (the user: "Only show the active agency in drop down"): the stopped agency is not listed at all; a note says why.
    const panel = el.querySelector<HTMLElement>('[data-drawer="allot-drawer"]')!;
    expect(panel.querySelector('[data-note]')!.textContent).toContain('1 can be allotted');
    expect(panel.querySelector('[data-hidden-note]')!.textContent).toContain('Agencies without a purchase order for this level are not listed.');
    expect((buttons(el, 'Allot to agency')[0] as HTMLButtonElement).disabled).toBe(true);
    await openMenu(fixture, el);
    const opts = [...panel.querySelectorAll<HTMLElement>('[data-option]')];
    expect(opts.length).toBe(1);
    expect(opts[0].textContent).toContain('Agency Two');
    expect(opts[0].textContent).toContain('PO: 4 left');
    expect(panel.textContent).not.toContain('Agency One');
    expect(panel.querySelector('[data-chosen]')).toBeNull();
    // Search narrows the list and marks the match; Enter picks the highlighted agency.
    const box = panel.querySelector<HTMLInputElement>('#adSearch')!;
    box.value = 'two';
    box.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(panel.querySelectorAll('[data-option]').length).toBe(1);
    expect(panel.querySelector('[data-option] mark')!.textContent).toBe('Two');
    expect(panel.querySelector('[data-menu]')!.textContent).toContain('1 of 1 match');
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    await settle(fixture);
    expect(panel.querySelector('[data-menu]')).toBeNull();
    expect(buttons(el, 'Allot to Agency Two').length).toBe(1);
    expect(panel.querySelector('[data-chosen]')!.textContent).toContain('The unit moves to the allotment list of the agency.');
  });

  it('Allot: when no agency has a purchase order the panel says so and offers no list (2026-12-12)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: allotRows() });
    await settle(fixture);
    (el.querySelectorAll('tbody tr')[1].querySelector('.al-act') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne((r) => r.url === '/api/staff/assessment/allot/agencies').flush([
      { userId: 'AGENCY1', userName: 'Agency One', poStopped: true, poMessage: 'No purchase order for Bronze.', poLeft: null },
    ]);
    await settle(fixture);
    const panel = el.querySelector<HTMLElement>('[data-drawer="allot-drawer"]')!;
    expect(panel.querySelector('[data-note]')!.textContent!.trim()).toBe('0 can be allotted');
    expect(panel.querySelector('[data-empty]')!.textContent).toContain('No agency may take this unit.');
    expect(panel.querySelector('[data-empty]')!.textContent).toContain('Expenditure → Purchase orders');
    expect(panel.querySelector('[data-select]')).toBeNull();
    expect(panel.textContent).not.toContain('Agency One');
    expect((buttons(el, 'Allot to agency')[0] as HTMLButtonElement).disabled).toBe(true);
  });

  it('Allot: two tabs with counts, oldest payment first, the eligible agencies and the single allotment', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: allotRows() });
    await settle(fixture);
    expect(chip(el, 'To allot').textContent!.replace(/\s+/g, ' ').trim()).toBe('To allot 2');
    expect(chip(el, 'To re-allot').textContent!.replace(/\s+/g, ' ').trim()).toBe('To re-allot 1');
    let rows = el.querySelectorAll('tbody tr');
    // Waiting longest first; district and state, else the address.
    expect(rows[0].textContent).toContain('ZEDMSME000003');
    expect(rows[0].textContent).toContain('10 days');
    expect(rows[0].textContent).toContain('Plot 4, Kanpur');
    expect(rows[1].textContent).toContain('Pune, Maharashtra');
    expect(rows[1].textContent).toContain('3 days');
    // 2026-12-14 (the user): no Size column.
    expect(rows[1].textContent).not.toContain('Small');
    expect(el.textContent).toContain('Allotment Pending');
    const page = fixture.componentInstance as unknown as { href(s: object, k: string): string };
    expect(page.href(allotRows()[0], 'profile')).toBe('/staff/msme-profile/ZEDMSME000001');
    expect(page.href(allotRows()[0], 'details')).toBe('/staff/assessment/da-details/ZEDMSME000001/Bronze');

    (rows[1].querySelector('.al-act') as HTMLButtonElement).click();
    await settle(fixture);
    const agencies = http.expectOne((r) => r.url === '/api/staff/assessment/allot/agencies');
    expect(agencies.request.params.get('zedId')).toBe('ZEDMSME000001');
    expect(agencies.request.params.get('certification')).toBe('Bronze');
    agencies.flush([{ userId: 'AGENCY1', userName: 'Agency One' }]);
    await settle(fixture);
    expect(el.querySelector('[data-drawer="allot-drawer"]')!.textContent).toContain('Pune, Maharashtra');
    await chooseFirst(fixture, el);
    await settle(fixture);
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    buttons(el, 'Allot to Agency One')[0].click();
    await settle(fixture);
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/assessment/allot');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze', agencyUserId: 'AGENCY1' });
    post.flush({ message: 'Assessment allotted.' });
    await settle(fixture);
    flushAttention();
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: allotRows() });
    await settle(fixture);
    expect(toast).toHaveBeenCalled();
    expect(el.querySelector('[data-drawer="allot-drawer"]')).toBeNull();

    // The re-allot tab: the agency, its rejection and the reason.
    chip(el, 'To re-allot').click();
    await settle(fixture);
    rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('Rejected by the agency');
    expect(rows[0].textContent).toContain('Busy');
    // 2026-11-19 (rejection reasons): the agency's remarks under its reason.
    expect(rows[0].querySelector('.al-reason .al-remarks')!.textContent!.trim()).toBe('No assessor free this month');
    expect(rows[0].querySelector('.al-act')!.textContent!.trim()).toBe('Re-allot');
  });

  it('Allot: To re-allot shows "Allotted on" and counts Waiting from the allotment, To allot keeps "Paid on" (2026-12-10)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [
      { ZedId: 'ZEDM000018', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0083', AgencyName: 'WTC Agency', PaidOn: daysAgo(14), AllottedOn: daysAgo(7) },
      { ZedId: 'ZEDM000014', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0081', AgencyName: 'QCI', PaidOn: daysAgo(10), AllottedOn: null },
      { ZedId: 'ZEDM000030', Certification: 'Bronze', CertificationStatus: 1, PaidOn: daysAgo(4) },
    ] });
    await settle(fixture);
    const heads = () => [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads()).toContain('Paid on');
    chip(el, 'To re-allot').click();
    await settle(fixture);
    expect(heads()).toContain('Allotted on');
    expect(heads()).not.toContain('Paid on');
    const rows = [...el.querySelectorAll('tbody tr')];
    const row = (id: string) => rows.find((r) => r.textContent!.includes(id))!;
    expect(row('ZEDM000018').querySelector('[data-waiting]')!.textContent!.trim()).toBe('7 days');
    expect(row('ZEDM000018').textContent).not.toContain('14 days');
    expect(row('ZEDM000018').querySelector('[data-stage]')!.textContent!.trim()).toBe('Waiting for the agency to accept');
    expect(row('ZEDM000014').textContent).toContain('Not recorded');
  });

  it('Allot: a case whose desktop assessment is done waits at its agency for the site assessor, to re-allot (zedv3 ZEDM000005)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    const waiting = { ZedId: 'ZEDM000005', Certification: 'Silver', PUnitName: 'Pump Engineers', CertificationBodyUserId: 'ZEDAA0080', AgencyName: 'Mahavir Agency',
      DesktopAssessorId: 'DA1', CertificationStatus: 6, SitePending: 'Onsite' };
    const remote = { ...waiting, ZedId: 'ZEDM000006', SitePending: 'Remote' };
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [waiting, remote] });
    await settle(fixture);
    expect(chip(el, 'To re-allot').textContent!.replace(/\s+/g, ' ').trim()).toBe('To re-allot 2');
    chip(el, 'To re-allot').click();
    await settle(fixture);
    const rows = [...el.querySelectorAll('tbody tr')];
    const row = (id: string) => rows.find((r) => r.textContent!.includes(id))!;
    expect(row('ZEDM000005').textContent).toContain('Desktop done · site assessor to be allotted');
    expect(row('ZEDM000005').textContent).not.toContain('Accepted by the agency');
    expect(row('ZEDM000006').textContent).toContain('Desktop done · remote assessor to be allotted');
    expect(row('ZEDM000005').querySelector('.al-act')!.textContent!.trim()).toBe('Re-allot');
  });

  it('Allot: a case its assessor has not accepted yet stays on To re-allot, "Assessor yet to accept" (2026-12-14, zedv3 ZEDM000041)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [
      { ZedId: 'ZEDM000041', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0080', AgencyName: 'Mahavir Agency',
        DesktopAssessorId: 'DA1', DesktopAccepted: null },
    ] });
    await settle(fixture);
    chip(el, 'To re-allot').click();
    await settle(fixture);
    const row = el.querySelector('tbody tr')!;
    expect(row.querySelector('[data-stage]')!.textContent!.trim()).toBe('Assessor yet to accept');
    expect(row.querySelector('.al-act')!.textContent!.trim()).toBe('Re-allot');
  });

  it('Allot: a desktop assessor\'s rejection is a rejection, with its reason; no 72-hour chip (2026-12-11, zedv3 ZEDM000033)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [
      { ZedId: 'ZEDM000033', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0081', AgencyName: 'QCI',
        DesktopAssessorId: 'DA1', DesktopReasonForRejection: 'DONT WANT TO DO,', TimeDuration: 'Reallot', AssessmentFlow: 'DesktopRemote' },
      { ZedId: 'ZEDM000040', Certification: 'Silver', CertificationStatus: 6, CertificationBodyUserId: 'ZEDAA0080', AgencyName: 'Mahavir Agency',
        DesktopAssessorId: 'DA2', ReasonForRejection: 'No site assessor', AssessmentFlow: 'DesktopOnsite' },
    ] });
    await settle(fixture);
    chip(el, 'To re-allot').click();
    await settle(fixture);
    const rows = [...el.querySelectorAll('tbody tr')];
    const row = (id: string) => rows.find((r) => r.textContent!.includes(id))!;
    expect(row('ZEDM000033').querySelector('[data-stage]')!.textContent!.trim()).toBe('Rejected by the desktop assessor');
    expect(row('ZEDM000033').querySelector('.al-reason')!.textContent).toContain('DONT WANT TO DO,');
    expect(row('ZEDM000033').classList).toContain('al-flag');
    expect(row('ZEDM000040').querySelector('[data-stage]')!.textContent!.trim()).toBe('Rejected by the agency');
    expect(el.textContent).not.toContain('Accepted by the agency');
    expect(el.textContent).not.toContain('No answer in 72 hours');
  });

  it('Allot: "Mode of assessment" column and the Status filter of To re-allot (2026-12-11)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [
      { ZedId: 'ZEDM000024', Certification: 'Bronze', CertificationStatus: 6, CertificationBodyUserId: 'ZEDAA0083', AgencyName: 'WTC Agency',
        DesktopAssessorId: 'DA1', SitePending: 'Remote', AssessmentFlow: 'DesktopRemote' },
      { ZedId: 'ZEDM000028', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0080', AgencyName: 'Mahavir Agency', AssessmentFlow: 'Desktop' },
      { ZedId: 'ZEDM000025', Certification: 'Bronze', CertificationStatus: 2, CertificationBodyUserId: 'ZEDAA0081', AgencyName: 'QCI', AssessmentFlow: 'Onsite' },
      { ZedId: 'ZEDM000030', Certification: 'Gold', CertificationStatus: 2, AssessmentFlow: 'DesktopOnsite' },
    ] });
    await settle(fixture);
    // 2026-12-14 (the user approved the design): no Size column; the mode under the level, Waiting under the date.
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads).not.toContain('Size');
    expect(heads).not.toContain('Mode of assessment');
    expect(heads).not.toContain('Waiting');
    expect(el.querySelector('tbody tr td zed-level-medal')!.parentElement!.querySelector('[data-mode]')!.textContent!.trim()).toBe('Desktop + Onsite');
    expect(el.querySelector('#allotStatus')).toBeNull();
    chip(el, 'To re-allot').click();
    await settle(fixture);
    const select = el.querySelector<HTMLSelectElement>('#allotStatus')!;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['All statuses', 'Waiting for the agency to accept', 'Desktop done · remote assessor to be allotted']);
    expect(el.querySelectorAll('tbody tr').length).toBe(3);
    select.value = 'waiting';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const ids = () => [...el.querySelectorAll('tbody tr')].map((r) => r.querySelector('.al-id')!.textContent!.trim()).sort();
    expect(ids()).toEqual(['ZEDM000025', 'ZEDM000028']);
    expect([...el.querySelectorAll('[data-mode]')].map((m) => m.textContent!.trim()).sort()).toEqual(['Desktop only', 'Onsite only']);
    // The tab counts stay whole; leaving the tab clears the filter.
    expect(chip(el, 'To re-allot').textContent!.replace(/\s+/g, ' ').trim()).toBe('To re-allot 3');
    chip(el, 'To allot').click();
    await settle(fixture);
    chip(el, 'To re-allot').click();
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(3);
  });

  it('Allot: the side panel shows the unit, its mode and current agency, the SPOC e-mail on its own line (2026-12-11)', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [
      { ZedId: 'ZEDM000024', Certification: 'Bronze', PUnitName: 'SRI LAKSHMI METAL FINISHERS', CertificationStatus: 6, CertificationBodyUserId: 'ZEDAA0083',
        AgencyName: 'WTC Agency', DesktopAssessorId: 'DA1', SitePending: 'Remote', AssessmentFlow: 'DesktopRemote', PDistrictName: 'Bengaluru Urban',
        PStateName: 'Karnataka', EnterpriseTypee: 'Micro', UnitSpocName: 'Owner', UnitSpocMobileNo: '9800000010', UnitSpocEmailId: 'owner.mail@example.com',
        AllottedOn: daysAgo(11) },
    ] });
    await settle(fixture);
    chip(el, 'To re-allot').click();
    await settle(fixture);
    // 2026-12-11 (legacy comparison): the SPOC column as the old Allot page showed it, in full.
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).toContain('SPOC details');
    const spoc = el.querySelector<HTMLElement>('tbody tr [data-spoc-cell]')!;
    expect([...spoc.querySelectorAll('b, span')].map((x) => x.textContent!.trim())).toEqual(['Owner', '9800000010', 'owner.mail@example.com']);
    (el.querySelector('tbody tr .al-act') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne((r) => r.url === '/api/staff/assessment/allot/agencies').flush([
      { userId: 'ZEDAA0083', userName: 'WTC Agency', poStopped: true, poMessage: 'The purchase order is used up.', poLeft: 0 },
      { userId: 'ZEDAA0080', userName: 'Mahavir Agency', poStopped: true, poMessage: 'No purchase order for Bronze.', poLeft: null },
      { userId: 'ZEDAA0081', userName: 'QCI', poStopped: false, poLeft: 40 },
    ]);
    await settle(fixture);
    const panel = el.querySelector<HTMLElement>('[data-drawer="allot-drawer"]')!;
    expect(panel.querySelector('h3')!.textContent!.trim()).toBe('Re-allot assessment');
    expect(panel.querySelector('.sd-head small')!.textContent).toContain('Current agency: WTC Agency (ZEDAA0083) · Desktop done · remote assessor to be allotted');
    expect(panel.querySelector('[data-flow]')!.textContent!.trim()).toBe('Desktop + Remote');
    expect(panel.querySelector('[data-wait]')!.textContent!.trim()).toBe('11 days');
    expect([...panel.querySelectorAll('[data-spoc] span')].map((s) => s.textContent!.trim())).toContain('owner.mail@example.com');
    expect(panel.querySelector('[data-note]')!.textContent!.trim()).toBe('1 can be allotted');
    await openMenu(fixture, el);
    // 2026-12-12: only the agency with a purchase order is offered (no greyed-out rows).
    expect([...panel.querySelectorAll<HTMLElement>('[data-option]')].map((o) => o.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['QCIZEDAA0081PO: 40 left']);
    expect(panel.querySelector('[data-menu]')!.textContent).not.toContain('Mahavir Agency');
    expect(panel.textContent).not.toContain('Covers Karnataka');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(fixture);
    expect(panel.querySelector('[data-menu]')).toBeNull();
    expect(el.querySelector('[data-drawer="allot-drawer"]')).not.toBeNull();
    await chooseFirst(fixture, el);
    expect(panel.querySelector('[data-select]')!.textContent).toContain('QCI');
    expect(panel.querySelector('[data-chosen]')!.textContent).toContain('PO: 40 cases left');
    expect(buttons(el, 'Allot to QCI').length).toBe(1);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(fixture);
    expect(el.querySelector('[data-drawer="allot-drawer"]')).toBeNull();
  });

  it('Allot: bulk allotment of the ticked units to one agency, with the refused ones and their reason', async () => {
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: allotRows() });
    await settle(fixture);
    expect(el.querySelector('.al-bar')).toBeNull();
    for (const box of el.querySelectorAll<HTMLInputElement>('tbody input[type=checkbox]')) box.click();
    await settle(fixture);
    expect(el.querySelector('.al-bar')!.textContent).toContain('2 units selected');
    buttons(el, 'Allot 2 units')[0].click();
    await settle(fixture);
    const lists = http.match((r) => r.url === '/api/staff/assessment/allot/agencies');
    expect(lists.length).toBe(2);
    lists[0].flush([{ userId: 'AG1', userName: 'Agency One' }, { userId: 'AG2', userName: 'Agency Two' }]);
    lists[1].flush([{ userId: 'AG1', userName: 'Agency One' }]);
    await settle(fixture);
    await openMenu(fixture, el);
    const options = [...el.querySelectorAll('[data-option]')].map((o) => o.textContent!.replace(/\s+/g, ' ').trim());
    expect(options[0]).toContain('May take 2 of 2');
    expect(options[1]).toContain('May take 1 of 2');
    await chooseFirst(fixture, el);
    await settle(fixture);
    buttons(el, 'Allot to Agency One')[0].click();
    await settle(fixture);
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/assessment/allot/bulk');
    expect(post.request.body).toEqual({
      units: [{ zedId: 'ZEDMSME000003', certification: 'Gold' }, { zedId: 'ZEDMSME000001', certification: 'Bronze' }],
      agencyUserId: 'AG1',
    });
    post.flush({
      allotted: 1, refused: 1,
      results: [
        { zedId: 'ZEDMSME000003', certification: 'Gold', allotted: false, message: 'This assessment can no longer be allotted.' },
        { zedId: 'ZEDMSME000001', certification: 'Bronze', allotted: true, message: 'Assessment allotted.' },
      ],
    });
    await settle(fixture);
    flushAttention();
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(fixture);
    expect(el.querySelector('[data-drawer="allot-drawer"]')!.textContent).toContain('This assessment can no longer be allotted.');
    expect(el.querySelector('.al-bar')).toBeNull();
    buttons(el, 'Close')[0].click();
    await settle(fixture);
    expect(el.querySelector('[data-drawer="allot-drawer"]')).toBeNull();
  });

  it('DA Allotment: offers Bronze assessors for Bronze records and posts the choice', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze', PUnitName: 'Unit 1' }],
      assessors: [{ userId: 'ASSESSOR9', userName: 'Silver assessor' }],
      bronzeAssessors: [{ userId: 'ASSESSOR1', userName: 'Bronze assessor' }],
    });
    await settle(fixture);
    buttons(el, 'Accept')[0].click();
    await settle(fixture);
    const select = el.querySelector<HTMLSelectElement>('#daAssessor')!;
    expect(Array.from(select.options).map((o) => o.textContent?.trim())).toEqual(['--Select--', 'Bronze assessor']);
    select.value = select.options[1].value;
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    buttons(el, 'Allot to assessor')[0].click();
    await settle(fixture);
    const post = http.expectOne('/api/staff/assessment/da-allotment/allot');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze', desktopAssessorId: 'ASSESSOR1' });
    post.flush({ message: 'ok' });
    await settle(fixture);
    http.expectOne('/api/staff/assessment/da-allotment').flush({ rows: [], assessors: [], bronzeAssessors: [] });
    expect(toast).toHaveBeenCalledWith('ZEDMSME000001 allotted', 'To Bronze assessor.');
  });

  it('DA Allotment: the tiles filter the list and the SPOC contact is shown in full (2026-11-18, nothing masked)', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', UnitSpocMobileNo: '9876543210', UnitSpocEmailId: 'spoc@unit.in' },
        { ZedId: 'ZEDMSME000002', Certification: 'Bronze', DesktopAssessorId: 'AS1', DesktopReasonForRejection: 'Busy' },
      ],
      assessors: [], bronzeAssessors: [],
    });
    await settle(fixture);
    expect(el.querySelector('tbody')!.textContent).toContain('9876543210');
    expect(el.querySelector('tbody')!.textContent).toContain('spoc@unit.in');
    expect(el.querySelector('tbody')!.textContent).not.toContain('•');
    const tile = [...el.querySelectorAll<HTMLButtonElement>('.lc-btn')].find((b) => b.textContent!.includes('Rejected by the assessor'))!;
    tile.click();
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('tbody')!.textContent).toContain('ZEDMSME000002');
    expect(tile.getAttribute('aria-pressed')).toBe('true');
  });

  it('DA Allotment (approved design 2026-12-14): toned tiles, status chips, the SPOC name in its own case, the actions block', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', UnitSpocName: 'SHRI RAM KUMAR', UnitAddress: 'Flat 1, '.repeat(20) },
        { ZedId: 'ZEDMSME000002', Certification: 'Bronze', DesktopAssessorId: 'AS1', DaAssessorName: 'Asha', DesktopReasonForRejection: 'Busy' },
      ],
      assessors: [], bronzeAssessors: [],
    });
    await settle(fixture);
    expect([...el.querySelectorAll('.da-tiles .lc-item')].map((t) => t.getAttribute('data-tone'))).toEqual(['warn', 'good', 'bad']);
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows.map((r) => r.querySelector('.al-stage')!.getAttribute('data-tone'))).toEqual(['warn', 'bad']);
    expect(rows[0].querySelector('.al-spoc b')!.textContent!.trim()).toBe('Shri Ram Kumar');
    expect(rows[0].querySelector('.da-addr .da-more')).not.toBeNull();
    expect([...rows[0].querySelectorAll('.da-acts > *')].map((x) => x.className.includes('da-main') ? 'main' : x.tagName.toLowerCase()))
      .toEqual(['main', 'a', 'zed-row-menu']);
    expect(rows[1].querySelector('.da-acts .re-allot.da-main')).not.toBeNull();
    expect(rows[0].querySelectorAll('.da-none').length).toBe(2);
  });

  /** 2026-11-19 (rejection reasons, approved): the Admin's reasons for the Reject pop-up. */
  const rejectionReasons = [
    { id: 'no-capacity', text: 'No assessor available', autoReallot: true },
    { id: 'conflict', text: 'Conflict of interest', autoReallot: false },
  ];

  async function openDaReject(el: HTMLElement, fixture: ComponentFixture<unknown>) {
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze' }], assessors: [], bronzeAssessors: [],
    });
    await settle(fixture);
    (el.querySelector('tbody .rm-btn') as HTMLButtonElement).click();
    await settle(fixture);
    expect([...el.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).toEqual(['View MSME profile', 'Reject']);
    ([...el.querySelectorAll<HTMLButtonElement>('.rm-item')].find((b) => b.textContent!.trim() === 'Reject')!).click();
    await settle(fixture);
    http.expectOne('/api/staff/assessment/rejection-reasons').flush(rejectionReasons);
    await settle(fixture);
    expect(el.querySelector('.modal h3')!.textContent).toContain('Reject assessment?');
  }

  async function pickReason(el: HTMLElement, fixture: ComponentFixture<unknown>, id: string) {
    const select = el.querySelector<HTMLSelectElement>('#daRejectReason-choice')!;
    select.value = id;
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
  }

  it('DA Allotment: Reject asks for a reason of the list (required) and optional remarks, and shows the API message when refused', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    await openDaReject(el, fixture);
    const options = [...el.querySelectorAll<HTMLOptionElement>('#daRejectReason-choice option')].map((o) => o.textContent!.trim());
    expect(options).toEqual(['--Select--', 'No assessor available', 'Conflict of interest']);
    expect(el.querySelector('.modal')!.textContent).toContain('Remarks');
    el.querySelector<HTMLButtonElement>('.modal .cd-ok')!.click();
    await settle(fixture);
    expect(el.querySelector('.modal .help-block')!.textContent).toContain('Please select the reason for rejection.');
    http.expectNone('/api/staff/assessment/da-allotment/reject');
    await pickReason(el, fixture, 'conflict');
    expect(el.querySelector('.modal .cd-choice-note')).toBeNull(); // 2026-12-01: no note under the reason
    await pickReason(el, fixture, 'no-capacity');
    expect(el.querySelector('.modal .cd-choice-note')).toBeNull(); // 2026-12-01: no note under the reason
    const remarks = el.querySelector<HTMLTextAreaElement>('#daRejectReason')!;
    expect(remarks.maxLength).toBe(1000);
    remarks.value = ' No capacity ';
    remarks.dispatchEvent(new Event('input'));
    await settle(fixture);
    el.querySelector<HTMLButtonElement>('.modal .cd-ok')!.click();
    await settle(fixture);
    const post = http.expectOne('/api/staff/assessment/da-allotment/reject');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze', reasonId: 'no-capacity', remarks: 'No capacity' });
    post.flush({ title: 'This assessment is not allotted to your agency or can no longer be rejected.' }, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);
    expect(el.querySelector('.modal .help-block')!.textContent).toContain('can no longer be rejected');
  });

  it('DA Allotment: Reject without remarks sends null and the toast shows the server message', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    await openDaReject(el, fixture);
    await pickReason(el, fixture, 'conflict');
    el.querySelector<HTMLButtonElement>('.modal .cd-ok')!.click();
    await settle(fixture);
    const post = http.expectOne('/api/staff/assessment/da-allotment/reject');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze', reasonId: 'conflict', remarks: null });
    post.flush({ message: 'Assessment rejected. It goes back to the ZED team for allotment.', reallotted: false });
    await settle(fixture);
    expect(toast).toHaveBeenCalledWith('ZEDMSME000001 rejected', 'Assessment rejected. It goes back to the ZED team for allotment.');
    expect(el.querySelector('.modal')).toBeNull();
    http.expectOne('/api/staff/assessment/da-allotment').flush({ rows: [], assessors: [], bronzeAssessors: [] });
    await settle(fixture);
  });

  it('DA Allotment: View details on the row (not again in its menu) opens the assessment details of the unit and level (2026-11-18, 2026-12-10)', async () => {
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', PUnitName: 'Unit 1' },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', DesktopAssessorId: 'AS1' },
      ],
      assessors: [], bronzeAssessors: [],
    });
    await settle(fixture);
    const links = [...el.querySelectorAll<HTMLAnchorElement>('tbody a.da-view')];
    expect(links.map((a) => a.textContent!.trim())).toEqual(['View details', 'View details']);
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/staff/assessment/da-details/ZEDMSME000001/Bronze', '/staff/assessment/da-details/ZEDMSME000002/Silver']);
    expect(links[0].classList).toContain('btn-outline-primary');
    // Beside Accept, before the row menu.
    const cell = links[0].closest('td')!;
    expect([...cell.querySelectorAll('button, a')].map((b) => b.textContent!.trim()).slice(0, 2)).toEqual(['Accept', 'View details']);

    // 2026-12-10 (the user: "Why two view details are there?"): the row menu no longer repeats it.
    (el.querySelector('tbody .rm-btn') as HTMLButtonElement).click();
    await settle(fixture);
    expect([...el.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).not.toContain('View details');
    // 2026-12-01 (the user: open details in a new tab): the row's link too.
    expect(links[0].getAttribute('target')).toBe('_blank');
  });

  it('Desktop Verification: accept before assess', async () => {
    const fixture = await create(DaVerificationPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-verification').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', DesktopAccepted: null },
        { ZedId: 'ZEDMSME000002', Certification: 'Bronze', DesktopAccepted: true },
      ],
    });
    await settle(fixture);
    expect(el.querySelectorAll('a[href^="/staff/assessment/da-details/"]').length).toBe(1);
    buttons(el, 'Accept')[0].click();
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain('Accept assessment?');
    el.querySelector<HTMLButtonElement>('.modal .dv-ok')!.click();
    await settle(fixture);
    const post = http.expectOne('/api/staff/assessment/da-verification/accept');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze' });
    post.flush({ message: 'Unit accepted.' });
    await settle(fixture);
    http.expectOne('/api/staff/assessment/da-verification').flush({ rows: [] });
  });

  // 2026-12-02 (the user: "Assessment is in progress but it is still showing to assess").
  it('Desktop Verification: a begun assessment shows In progress, still under To assess', async () => {
    const fixture = await create(DaVerificationPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-verification').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', DesktopAccepted: true, DesktopStarted: true },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', DesktopAccepted: true, DesktopStarted: false },
      ],
    });
    await settle(fixture);
    const rows = [...el.querySelectorAll('tbody tr')].map((r) => r.textContent ?? '');
    expect(rows[0]).toContain('In progress');
    expect(rows[0]).not.toContain('To assess');
    expect(rows[1]).toContain('To assess');
    expect(el.textContent).toContain('2');
    // 2026-12-14 (the user): no "Rejected by me" tile (the rejected cases are under Rejected Certification).
    expect(el.textContent).not.toContain('Rejected by me');
  });

  // 2026-12-14 (the user: the desktop assessor could not see the agency's comment when a case was sent back).
  it("Desktop Verification: a case sent back shows the agency's comment on its row", async () => {
    const fixture = await create(DaVerificationPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-verification').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', DesktopAccepted: true, DesktopStarted: true,
          SentBackBy: 'Agency One (AGENCY1)', SentBackOn: '2026-12-14T10:30:00', SentBackRemarks: 'Recheck 2.3', SentBackFromRejection: false },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', DesktopAccepted: true },
      ],
    });
    await settle(fixture);
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows[0].textContent).toContain('Sent back by the agency');
    expect(rows[0].querySelector('[data-sent-back]')!.textContent).not.toContain('Recheck 2.3');
    expect(rows[1].querySelector('[data-sent-back]')).toBeNull();
  });

  // 2026-12-15 (approved redesign; the user: "show only those mode allocated to assessor").
  it('Desktop Verification: short location, only the modes allotted to this assessor, chips and level filter', async () => {
    const fixture = await create(DaVerificationPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-verification').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', DesktopAccepted: true, ModeOfAssessment: 'Onsite Assessment', OwnSite: false,
          PCity: 'DELHI', PDistrictName: 'SOUTH WEST', PStateName: 'DELHI', PPin: '110002', EnterpriseType: 'Small', UnitSpocName: 'SHRI A KUMAR', UnitSpocMobileNo: '9450239133' },
        { ZedId: 'ZEDMSME000002', Certification: 'Gold', DesktopAccepted: true, DesktopStarted: true, ModeOfAssessment: 'Remote Assessment', OwnSite: true },
        { ZedId: 'ZEDMSME000003', Certification: 'Bronze', DesktopAccepted: null },
      ],
    });
    await settle(fixture);
    const row = (z: string) => el.querySelector(`tr[data-zed="${z}"]`) as HTMLElement;
    expect(row('ZEDMSME000001').textContent).toContain('Delhi, South West, Delhi – 110002');
    expect(row('ZEDMSME000001').textContent).toContain('Shri A Kumar');
    expect(row('ZEDMSME000001').querySelector('a[href="tel:9450239133"]')).not.toBeNull();
    // The site step is another assessor's: Desktop only; this assessor's own remote step: Desktop + Remote.
    expect(row('ZEDMSME000001').querySelector('[data-mode]')!.textContent!.trim()).toBe('Desktop');
    expect(row('ZEDMSME000002').querySelector('[data-mode]')!.textContent!.trim()).toBe('Desktop + Remote');
    expect(row('ZEDMSME000002').textContent).toContain('Continue');
    expect(row('ZEDMSME000003').classList).toContain('dv-wait');
    expect([...el.querySelectorAll('.cf-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['All 3', 'To accept 1', 'To assess 2']);
    const level = el.querySelector('[data-level-filter]') as HTMLSelectElement;
    level.value = 'Gold';
    level.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr[data-zed]').length).toBe(1);
  });

  // 2026-12-22 (the user: "this is an assessor login. Please introduce a filter for various statuses").
  it('Desktop Verification: the Status filter offers the statuses in view with counts, combines with the chips, level and search, back to page 1', async () => {
    const fixture = await create(DaVerificationPage);
    const el: HTMLElement = fixture.nativeElement;
    const page = fixture.componentInstance as unknown as { view: { pageNo: () => number; goTo: (p: number) => void } };
    const extra = Array.from({ length: 10 }, (_, i) => ({ ZedId: `ZEDMSME0001${String(i).padStart(2, '0')}`, Certification: 'Bronze', DesktopAccepted: true }));
    http.expectOne('/api/staff/assessment/da-verification').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', DesktopAccepted: null },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', DesktopAccepted: true },
        { ZedId: 'ZEDMSME000003', Certification: 'Silver', DesktopAccepted: true, DesktopStarted: true },
        { ZedId: 'ZEDMSME000004', Certification: 'Gold', DesktopAccepted: true, DesktopStarted: true },
        { ZedId: 'ZEDMSME000005', Certification: 'Silver', DesktopAccepted: true, DesktopStarted: true,
          SentBackBy: 'Agency One (AGENCY1)', SentBackOn: '2026-12-14T10:30:00', SentBackRemarks: 'Recheck 2.3', SentBackFromRejection: false },
        ...extra,
      ],
    });
    await settle(fixture);
    const status = () => el.querySelector('[data-status-filter]') as HTMLSelectElement;
    const options = () => [...status().options].map((o) => o.textContent!.trim());
    const shown = () => el.querySelectorAll('tbody tr[data-zed]').length;
    const pick = async (selector: string, value: string) => {
      const s = el.querySelector(selector) as HTMLSelectElement;
      s.value = value;
      s.dispatchEvent(new Event('change'));
      await settle(fixture);
    };
    // Only the statuses that occur, in the order a case goes through them, with the labels of the Status column.
    expect(options()).toEqual(['All statuses', 'To accept (1)', 'To assess (11)', 'In progress (2)', 'Sent back by the agency (1)']);
    expect(shown()).toBe(10);

    // A new status goes back to page 1.
    page.view.goTo(2);
    await settle(fixture);
    expect(page.view.pageNo()).toBe(2);
    await pick('[data-status-filter]', 'In progress');
    expect(page.view.pageNo()).toBe(1);
    expect([...el.querySelectorAll('tbody tr[data-zed]')].map((r) => r.getAttribute('data-zed'))).toEqual(['ZEDMSME000003', 'ZEDMSME000004']);

    // With the level: the counts are of the level's units; the list is both.
    await pick('[data-level-filter]', 'Gold');
    expect(options()).toEqual(['All statuses', 'In progress (1)']);
    expect(shown()).toBe(1);
    await pick('[data-level-filter]', '');

    // With a chip: the chosen status stays offered at 0, the list is empty.
    chip(el, 'To accept').click();
    await settle(fixture);
    expect(options()).toEqual(['All statuses', 'To accept (1)', 'In progress (0)']);
    expect(shown()).toBe(0);
    chip(el, 'All').click();
    await settle(fixture);

    // With the search.
    const q = el.querySelector('#da-ver-search') as HTMLInputElement;
    q.value = 'ZEDMSME000004';
    q.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(options()).toEqual(['All statuses', 'In progress (1)']);
    expect(shown()).toBe(1);
    q.value = '';
    q.dispatchEvent(new Event('input'));
    await settle(fixture);

    // "All statuses" shows every unit again.
    await pick('[data-status-filter]', '');
    expect(page.view.pageNo()).toBe(1);
    expect(el.querySelector('.pager, zed-pager')!.textContent).toContain('15');
  });

  // 2026-12-18 (Admin review): by the round's stage (4 desktop, 14 site), not the level's name.
  it('Non-Conformances: a desktop round opens the desktop page, a site round the site page, whatever the level; filters reload', async () => {
    const fixture = await create(NonConformancesPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/non-conformances').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', DesktopAccepted: true, NcStatus: 2, CertificationStatus: 4, RowNumber: 1 },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', DesktopAccepted: true, ModeOfAssessment: 'Onsite Assessment', CertificationStatus: 14, RowNumber: 2 },
        // 2026-12-01: a round raised at the remote assessment opens the site assessment page for its site assessor.
        { ZedId: 'ZEDMSME000003', Certification: 'Bronze', DesktopAccepted: true, ModeOfAssessment: 'Remote Assessment', CertificationStatus: 14, SiteNcLink: true, RowNumber: 3 },
        { ZedId: 'ZEDMSME000004', Certification: 'Bronze', DesktopAccepted: true, ModeOfAssessment: 'Remote Assessment', CertificationStatus: 14, SiteNcLink: false, RowNumber: 4 },
      ],
    });
    await settle(fixture);
    expect(el.querySelector('a[href="/staff/assessment/da-details/ZEDMSME000001/Bronze"]')).toBeTruthy();
    expect(el.querySelector('a[href="/staff/assessment/sa-details/ZEDMSME000002/Silver"]')).toBeTruthy();
    expect(el.querySelector('a[href="/staff/remote/ZEDMSME000003/Bronze"]')).toBeTruthy();
    expect(el.querySelector('a[href="/staff/assessment/sa-details/ZEDMSME000004/Bronze"]')).toBeTruthy();
    expect(el.querySelector('tr.is-answered')).toBeTruthy();
    expect(el.textContent).toContain('Onsite');
    // 2026-12-25 (approved): cards on a phone.
    expect(el.querySelector('.list-card')!.classList).toContain('phone-cards');
    expect([...el.querySelectorAll('tbody tr:first-child td[data-label]')].map((c) => c.getAttribute('data-label'))).toEqual(['Level', 'Unit SPOC', 'Agency', 'Mode']);

    const level = el.querySelector<HTMLSelectElement>('#ncLevel')!;
    level.value = 'Gold';
    level.dispatchEvent(new Event('change'));
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/non-conformances');
    expect(req.request.params.get('certification')).toBe('Gold');
    req.flush({ rows: [] });
  });

  it('Completed: pages on the server and hides columns by role', async () => {
    TestBed.inject(AuthService).setUser({ userId: 'ASSESSOR1', userName: 'A', roleId: 3, role: 'DesktopAssessor', subRoles: ['DesktopVerification'] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    flushConfig();
    const el: HTMLElement = fixture.nativeElement;
    const first = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(first.request.params.get('pageNo')).toBe('1');
    expect(first.request.params.get('pageSize')).toBe('10');
    const row = { RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Bronze', DeskAssessment: 'D', DocVerifiAllot: 'May 1, 2024', DesktopVerificationCompleted: null, CompletedOn: null, CertificationStatusDate: 'November 14, 2026' };
    first.flush({ rows: [row], totalCount: 45, pageNo: 1, pageSize: 20 });
    await settle(fixture);
    const heads = [...el.querySelectorAll('thead th')].map((h) => h.textContent!.trim());
    expect(heads).toContain('Assessment allocated on');
    expect(heads).not.toContain('Assessor');
    // 2026-12-11 (legacy comparison): Rows per page goes up to 200, as the old Completed / Rejected pages.
    expect([...el.querySelectorAll<HTMLOptionElement>('.zp-size select option')].map((o) => o.value)).toEqual(['10', '20', '50', '100', '200']);
    expect(el.textContent).toContain('01 May 2024');
    // 2026-11-21 (Assessor UI audit): a certified Bronze unit's completion falls back to the date it was certified, and the
    // assessor opens its own unit read-only from the row menu.
    const cells = [...el.querySelectorAll('tbody tr td')].map((td) => td.textContent!.replace(/\s+/g, ' ').trim());
    // 2026-12-01 (4be7baa4): each date line starts with its part (DA / SA).
    expect(cells.some((c) => c.includes('DA') && c.includes('14 Nov 2026'))).toBe(true);
    // 2026-12-03 (the user): no Assessment details, no actions column, no duplicates column or tile for an assessor.
    expect(heads).not.toContain('Actions');
    expect(heads).not.toContain('Dup.');
    expect(el.querySelector('tbody tr .rm-btn')).toBeNull();
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush({ ...noCounts, total: 45, certifiedThisMonth: 1, surveillanceDue90: 0, duplicates: 3 });
    await settle(fixture);
    expect([...el.querySelectorAll('.lc-item')].map((x) => x.textContent!).join(' ')).not.toContain('Duplicates flagged');
    // The export has the page's columns only (no other assessors, surveillance due, duplicates or rejection reason).
    const sheet = (fixture.componentInstance as unknown as { sheet(rows: object[]): { columns: string[]; rows: string[][] } }).sheet([row]);
    expect(sheet.columns).toEqual(['ZED ID', 'Unit', 'District / State', 'Level', 'Status', 'Mode', 'Completed as', 'Agency', 'Agency ID',
      'DA allocated on', 'SA allocated on', 'DA completed on', 'SA completed on']);
    expect(sheet.rows[0][4]).toBe('Completed');
    expect(sheet.rows[0][9]).toBe('May 1, 2024');
    const page = fixture.componentInstance as unknown as { href(s: object, k: string): string; assessedOn(s: object, part: string): string };
    expect(page.href({ ...row, CertificationStatus: 16, Certification: 'Silver' }, 'details')).toBe('/staff/assessment/da-details/ZEDMSME000001/Silver');
    // A Silver unit's desktop line does not take the certification date (that comes after the site assessment).
    expect(page.assessedOn({ ...row, Certification: 'Silver' }, 'desk')).toBe('');
    expect(page.assessedOn({ ...row, Certification: 'Silver', CompletedOn: 'November 10, 2026' }, 'site')).toBe('November 10, 2026');
    expect(page.assessedOn({ ...row, DesktopVerificationCompleted: 'November 9, 2026' }, 'desk')).toBe('November 9, 2026');

    (el.querySelector('.zed-pager button[aria-label="Page 3"]') as HTMLButtonElement).click();
    await settle(fixture);
    const last = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(last.request.params.get('pageNo')).toBe('3');
    last.flush({ rows: [], totalCount: 45, pageNo: 3, pageSize: 20 });
  });

  it('Completed: the master admin has the five actions in the row menu, district and state, the surveillance due flag', async () => {
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    flushConfig();
    const el: HTMLElement = fixture.nativeElement;
    const due = new Date();
    due.setDate(due.getDate() + 22);
    const row = {
      ZedId: 'ZEDMSME000008', Certification: 'Gold', CertificationStatus: 16, PUnitName: 'Lakshmi', PDistrictName: 'Chennai', PStateName: 'Tamil Nadu',
      UnitAddress: 'Plot 9, Guindy, Chennai', FirstSurveDueDate: due.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' }),
      ModeOfAssessment: 'Onsite Assessment', CertificationPhase: 'ACTIVE', SameUdyamAddress: 1,
    };
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [row], totalCount: 1, pageNo: 1, pageSize: 20 });
    await settle(fixture);
    const tr = el.querySelector('tbody tr')!;
    expect(tr.textContent).toContain('Chennai, Tamil Nadu');
    expect(tr.textContent).not.toContain('Guindy');
    expect(tr.textContent).toContain('In 22 days');
    expect(tr.textContent).toContain('Onsite');
    (tr.querySelector('.rm-btn') as HTMLButtonElement).click();
    await settle(fixture);
    expect([...el.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim()))
      .toEqual(['Assessment details', 'View MSME profile', 'Pledge certificate', 'Download certificate', 'View report']);
    const page = fixture.componentInstance as unknown as { href(s: object, k: string): string };
    expect(page.href(row, 'details')).toBe('/staff/assessment/sa-details/ZEDMSME000008/Gold');
    expect(page.href(row, 'pledge')).toBe('/staff/pledge-certificate/ZEDMSME000008');
    expect(page.href(row, 'certificate')).toContain('/api/staff/certification-documents/ZEDMSME000008/Gold/certificate');
  });

  it('Completed: Export reads every page of the filter (200 at a time) into one workbook', async () => {
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const exporter = vi.spyOn(TestBed.inject(TableExport), 'xlsx').mockResolvedValue();
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    flushConfig();
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [{ ZedId: 'Z1', Certification: 'Bronze' }], totalCount: 201, pageNo: 1, pageSize: 20 });
    await settle(fixture);
    buttons(el, 'Export')[0].click();
    await settle(fixture);
    const p1 = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(p1.request.params.get('pageSize')).toBe('200');
    p1.flush({ rows: Array.from({ length: 200 }, (_, i) => ({ ZedId: 'Z' + i, Certification: 'Bronze' })), totalCount: 201, pageNo: 1, pageSize: 200 });
    await settle(fixture);
    const p2 = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(p2.request.params.get('pageNo')).toBe('2');
    p2.flush({ rows: [{ ZedId: 'Z200', Certification: 'Bronze' }], totalCount: 201, pageNo: 2, pageSize: 200 });
    await settle(fixture);
    expect(exporter).toHaveBeenCalledTimes(1);
    const [name, sheets] = exporter.mock.calls[exporter.mock.calls.length - 1];
    expect(name).toBe('completed-assessment');
    expect(sheets[0].rows.length).toBe(201);
    expect(sheets[0].columns[0]).toBe('ZED ID');
  });

  it('Rejected: the reason column, the rejected copy of a Bronze record, Re-allot when the unit is on the Allot list', async () => {
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'rejected');
    await settle(fixture);
    flushConfig();
    const el: HTMLElement = fixture.nativeElement;
    const rejected = { RowNumber: 1, ZedId: 'ZEDMSME000001', RejectedZedId: 'ZEDMSME000001_D_45', Certification: 'Bronze', ReasonForRejection: 'NCs not closed in time' };
    http.expectOne((r) => r.url === '/api/staff/assessment/rejected').flush({
      rows: [rejected, { ZedId: 'ZEDMSME000002', Certification: 'Silver', ReasonForRejection: 'Documents incomplete' }], totalCount: 2, pageNo: 1, pageSize: 20,
    });
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze', PUnitName: 'Unit 1', CertificationBodyUserId: 'AG1' }],
    });
    await settle(fixture);
    expect(el.querySelector('h2')!.textContent).toContain('Rejected Certification');
    expect(el.querySelector('thead')!.textContent).toContain('Reason for rejection');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('NCs not closed in time');
    const page = fixture.componentInstance as unknown as { href(s: object, k: string): string };
    expect(page.href(rejected, 'details')).toBe('/staff/assessment/da-details/ZEDMSME000001_D_45/Bronze');
    expect(buttons(rows[1] as HTMLElement, 'Re-allot').length).toBe(0);

    buttons(rows[0] as HTMLElement, 'Re-allot')[0].click();
    await settle(fixture);
    const agencies = http.expectOne((r) => r.url === '/api/staff/assessment/allot/agencies');
    expect(agencies.request.params.get('zedId')).toBe('ZEDMSME000001');
    agencies.flush([{ userId: 'AG2', userName: 'Agency Two' }]);
    await settle(fixture);
    await chooseFirst(fixture, el);
    await settle(fixture);
    buttons(el, 'Allot to Agency Two')[0].click();
    await settle(fixture);
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/assessment/allot');
    expect(post.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Bronze', agencyUserId: 'AG2' });
    post.flush({ message: 'Assessment allotted.' });
    await settle(fixture);
    flushAttention();
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(fixture);
    expect(el.querySelector('[data-drawer="allot-drawer"]')).toBeNull();
    expect(buttons(el, 'Re-allot').length).toBe(0);
  });

  // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-11's four and staff-12's three count cards.
  it('Completed and Rejected: the count cards of the filter', async () => {
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    flushConfig();
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [], totalCount: 9, pageNo: 1, pageSize: 10 });
    const counts = http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts');
    expect(counts.request.params.has('pageNo')).toBe(false);
    counts.flush({ ...noCounts, total: 9, certifiedThisMonth: 4, surveillanceDue90: 2, duplicates: 1 });
    await settle(fixture);
    const tiles = () => [...el.querySelectorAll('.lc-item')].map((t) => t.textContent!.replace(/\s+/g, ' ').trim());
    expect(tiles()).toEqual(['9 Completed', '4 Certified this month', '2 Surveillance due in 90 days', '1 Duplicates flagged']);
    expect(el.querySelector('#resSearch')!.getAttribute('placeholder')).toBe('e.g. ZEDM000005');

    fixture.componentRef.setInput('kind', 'rejected');
    await settle(fixture);
    http.expectOne((r) => r.url === '/api/staff/assessment/rejected').flush({ rows: [], totalCount: 5, pageNo: 1, pageSize: 10 });
    http.expectOne((r) => r.url === '/api/staff/assessment/rejected/counts').flush({ ...noCounts, total: 5, waitingReallot: 2, reallotted: 3 });
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(fixture);
    expect(tiles()).toEqual(['5 Rejected', '2 Waiting to be re-allotted', '3 Re-allotted']);
    // staff-12's own filter row: no labels but the date range's (2026-12-15), no Search button.
    expect([...el.querySelectorAll('.rs-filters .form-label')].map((l) => l.textContent!.trim())).toEqual(['Rejected between']);
    expect(buttons(el, 'Search').length).toBe(0);
  });

  it('Rejected: the one search box picks ZED ID, Udyam number or unit name', () => {
    expect(searchKind('ZEDM000005')).toBe('Zed Id');
    expect(searchKind('UC3250522285')).toBe('Zed Id');
    expect(searchKind('UDYAM-MH-01-0000001')).toBe('Udyam Number');
    expect(searchKind('Pump Engineers')).toBe('Unit Name');
  });

  it('ClientPager searches any shown value and pages', () => {
    const pager = new ClientPager();
    pager.set(Array.from({ length: 25 }, (_, i) => ({ ZedId: `ZEDMSME${String(i).padStart(6, '0')}` })));
    expect(pager.lastPage()).toBe(3);
    pager.go('last');
    expect(pager.page().length).toBe(5);
    pager.setSearch('000024');
    expect(pager.page().map((r) => r['ZedId'])).toEqual(['ZEDMSME000024']);
    expect(pager.pageNo()).toBe(1);
  });
});
