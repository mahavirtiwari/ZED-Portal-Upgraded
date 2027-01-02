import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { RegisteredMsmePage } from './registered-msme';
import { AdminPortalService } from '../admin-portal';
import { verifyHttp } from '../login-scope.testing';

describe('RegisteredMsmePage', () => {
  let fixture: ComponentFixture<RegisteredMsmePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const row = {
    RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationPhase: 'Certification', PUnitName: 'Acme',
    RegisteredDate: '2024-01-02T10:00:00', AssessmentStatus: 'SA Verification in progress', FirstSurveDueDate: null,
    UnitAddress: 'Plot 4', PStateName: 'ASSAM', CertificationStatus: 13,
  };

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(roleId: number, extra: Record<string, unknown> = {}, screens?: string[]) {
    TestBed.inject(AuthService).setUser({ userId: 'U1', userName: 'U1', roleId, role: 'x', subRoles: [], ...(screens ? { screens } : {}) });
    fixture = TestBed.createComponent(RegisteredMsmePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://old.example' });
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(req.request.params.get('pageNo')).toBe('1');
    expect(req.request.params.get('searchBy')).toBe('Zed Id');
    req.flush({ rows: [{ ...row, ...extra }], totalCounts: 31, pageNo: 1, pageSize: 10 });
    await settle();
  }

  const button = (label: string) => [...el.querySelectorAll('button, a')].find((b) => b.textContent!.trim().startsWith(label)) as HTMLElement | undefined;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RegisteredMsmePage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  afterEach(() => {
    verifyHttp(http);
    sessionStorage.removeItem('zed.adminPortal');
  });

  it('filters by status and duplicates, and highlights duplicate cases (2026-12-09)', async () => {
    await render(10, { SameUdyamAddress: 1, SamePanCount: 2 });
    const tr = el.querySelector('tbody tr')!;
    expect(tr.classList).toContain('rm-dup');
    expect(tr.querySelector('[data-duplicate]')!.textContent!.trim()).toBe('Duplicate');
    expect(tr.querySelector('[data-same-pan]')!.textContent!.trim()).toBe('2 other units with this PAN');

    const stage = el.querySelector('#stage') as HTMLSelectElement;
    expect([...stage.options].map((o) => o.textContent!.trim())).toContain('Certified');
    stage.value = 'certified';
    stage.dispatchEvent(new Event('change'));
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(req.request.params.get('status')).toBe('certified');
    expect(req.request.params.get('pageNo')).toBe('1');
    req.flush({ rows: [row], totalCounts: 1, pageNo: 1, pageSize: 10 });
    await settle();
    expect(el.querySelector('tbody tr')!.classList).not.toContain('rm-dup');

    const dup = el.querySelector('#duplicates') as HTMLSelectElement;
    dup.value = 'udyam';
    dup.dispatchEvent(new Event('change'));
    await settle();
    const dreq = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(dreq.request.params.get('duplicates')).toBe('udyam');
    expect(dreq.request.params.get('status')).toBe('certified');
    dreq.flush({ rows: [], totalCounts: 0, pageNo: 1, pageSize: 10 });
    await settle();
  });

  it('reloads the list from the page head Refresh with the same search and page (2026-12-01)', async () => {
    await render(10);
    const input = el.querySelector('#search') as HTMLInputElement;
    input.value = 'Acme';
    input.dispatchEvent(new Event('input'));
    (el.querySelector('#searchBy') as HTMLSelectElement).value = 'Unit Name';
    el.querySelector('#searchBy')!.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme').flush({ rows: [row], totalCounts: 31, pageNo: 1, pageSize: 10 });
    await settle();
    (el.querySelector('.zed-pager button[aria-label="Page 2"]') as HTMLButtonElement).click();
    await settle();
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme').flush({ rows: [row], totalCounts: 31, pageNo: 2, pageSize: 10 });
    await settle();

    const refresh = el.querySelector('zed-page-head .refresh-link') as HTMLButtonElement;
    expect(refresh.textContent!.trim()).toBe('Refresh');
    expect(refresh.querySelector('zed-dash-icon')).not.toBeNull();
    refresh.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(req.request.params.get('searchBy')).toBe('Unit Name');
    expect(req.request.params.get('search')).toBe('Acme');
    expect(req.request.params.get('pageNo')).toBe('2');
    req.flush({ rows: [{ ...row, PUnitName: 'Acme Renamed' }], totalCounts: 31, pageNo: 2, pageSize: 10 });
    await settle();
    expect(el.textContent).toContain('Acme Renamed');
  });

  it('shows QC users the list and current-portal links but no admin column or actions', async () => {
    await render(17);
    expect(el.textContent).toContain('Acme');
    expect(el.textContent).not.toContain('Assessment Agency');
    expect(button('Resend Details')).toBeUndefined();
    expect(button('IN-ACTIVE MSME')).toBeUndefined();
    expect(button('Assessment')!.getAttribute('href')).toBe('/staff/assessment/sa-details/ZEDMSME000001/Silver');
    expect([...el.querySelectorAll('.zed-pager button[aria-label^="Page "]')].length).toBe(4);
  });

  it('opens the customer history from the ZED ID for the logins that see it', async () => {
    await render(10);
    const zed = [...el.querySelectorAll('td a')].find((a) => a.textContent!.trim() === 'ZEDMSME000001')!;
    expect(zed.getAttribute('href')).toBe('/staff/history?zedId=ZEDMSME000001');
    expect(button('History')!.getAttribute('href')).toBe('/staff/history?zedId=ZEDMSME000001');
  });

  it('shows no history link to a Dashboard Admin whose ticked screens leave out History', async () => {
    await render(10, {}, ['main:registered-msme']);
    expect([...el.querySelectorAll('td a')].some((a) => a.textContent!.trim() === 'ZEDMSME000001')).toBe(false);
    expect(button('History')).toBeUndefined();
  });

  it('keeps the history links for a Dashboard Admin with History ticked', async () => {
    await render(10, {}, ['main:registered-msme', 'main:history']);
    expect(button('History')!.getAttribute('href')).toBe('/staff/history?zedId=ZEDMSME000001');
  });

  it('shows no history link to a Ministry login (it has no history access)', async () => {
    await render(8);
    expect([...el.querySelectorAll('td a')].some((a) => a.textContent!.trim() === 'ZEDMSME000001')).toBe(false);
    expect(button('History')).toBeUndefined();
  });

  it('lets SuperAdmin deactivate a unit with a reason', async () => {
    await render(10, { CertificationBodyUserId: 'AGENCY1', UserName: 'Agency One', UdyogAadharNo: 'UDYAM-UP-29-0003915' });
    expect(el.textContent).toContain('UDYAM-UP-29-0003915');

    button('IN-ACTIVE MSME')!.click();
    await settle();
    const submit = [...el.querySelectorAll('.modal button')].find((b) => b.textContent!.trim() === 'SUBMIT') as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    expect(el.querySelector('[data-checking]')).not.toBeNull();
    http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/running').flush({ cases: [], notChecked: [] });
    await settle();
    expect(el.querySelector('[data-checking]')).toBeNull();
    expect(el.querySelector('[data-running]')).toBeNull();

    const textarea = el.querySelector('#disableRemarks') as HTMLTextAreaElement;
    textarea.value = 'Duplicate unit';
    textarea.dispatchEvent(new Event('input'));
    await settle();
    expect(submit.disabled).toBe(false);
    submit.click();
    await settle();

    const req = http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/disable');
    expect(req.request.body).toEqual({ disableRemarks: 'Duplicate unit', confirmRunning: false });
    req.flush({ message: 'MSME deactivated.' });
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
    expect(el.textContent).toContain('DISABLED');
  });

  it('warns about a running handholding and deactivates only after the tick (2027-01-02, rule 110)', async () => {
    await render(10);
    button('IN-ACTIVE MSME')!.click();
    await settle();
    http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/running').flush({
      cases: [{ module: 'Handholding', level: 'Silver', milestone: 2, status: 'Consultants allotted', since: '2026-12-18T10:00:00' }], notChecked: ['Surveillance'],
    });
    await settle();
    const box = el.querySelector('[data-running]')!;
    expect(box.textContent).toContain('Handholding, Silver, Milestone 2: Consultants allotted');
    expect(box.textContent).toContain('since 18 Dec 2026');
    expect(box.textContent).toContain('Could not be checked now: Surveillance.');
    expect(box.textContent).toContain('cannot sign in');

    const textarea = el.querySelector('#disableRemarks') as HTMLTextAreaElement;
    textarea.value = 'Closed';
    textarea.dispatchEvent(new Event('input'));
    await settle();
    const submit = [...el.querySelectorAll('.modal button')].find((b) => b.textContent!.trim() === 'SUBMIT') as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    (el.querySelector('#confirmRunning') as HTMLInputElement).click();
    await settle();
    expect(submit.disabled).toBe(false);
    submit.click();
    await settle();
    const req = http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/disable');
    expect(req.request.body).toEqual({ disableRemarks: 'Closed', confirmRunning: true });
    req.flush({ message: 'MSME deactivated.' });
    await settle();
  });

  it('asks for the tick when the running cases cannot be read', async () => {
    await render(10);
    button('IN-ACTIVE MSME')!.click();
    await settle();
    http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/running').flush({}, { status: 500, statusText: 'x' });
    await settle();
    expect(el.querySelector('[data-running]')!.textContent).toContain('Certification, Handholding, Surveillance');
    expect(el.querySelector('#confirmRunning')).not.toBeNull();
  });

  it('blocks a certified unit that has shifted, with its new ZED ID, and never offers to deactivate it (2027-01-02, rules 103 / 110)', async () => {
    await render(10, { ...row, Kept: true });
    expect(button('IN-ACTIVE MSME')).toBeFalsy();
    (el.querySelector('[data-block]') as HTMLButtonElement).click();
    await settle();
    http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/running').flush({ cases: [], notChecked: [] });
    await settle();
    const dialog = el.querySelector('zed-block-unit')!;
    const set = async (id: string, value: string, event = 'input') => {
      const field = dialog.querySelector(id) as HTMLInputElement;
      field.value = value;
      field.dispatchEvent(new Event(event));
      await settle();
    };
    const submit = dialog.querySelector('#blockSubmit') as HTMLButtonElement;
    await set('#blockRemarks', 'Shifted in December');
    expect(submit.disabled).toBe(true);
    await set('#blockReason', 'SHIFTED', 'change');
    expect(submit.disabled).toBe(true);
    await set('#newZedId', 'ZEDMSME000002');
    (dialog.querySelector('.bu-find button') as HTMLButtonElement).click();
    await settle();
    const find = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme/ZEDMSME000001/new-unit');
    expect(find.request.params.get('newZedId')).toBe('ZEDMSME000002');
    find.flush({ zedId: 'ZEDMSME000002', unitName: 'Acme Unit 2', address: 'Plot 9', state: 'ASSAM' });
    await settle();
    expect(dialog.querySelector('[data-new-unit]')!.textContent).toContain('Acme Unit 2');
    expect(submit.disabled).toBe(false);
    submit.click();
    await settle();
    const req = http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/block');
    expect(req.request.body).toEqual({ reason: 'SHIFTED', remarks: 'Shifted in December', newZedId: 'ZEDMSME000002', confirmRunning: false });
    req.flush({ message: 'The unit is blocked.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme')
      .flush({ rows: [{ ...row, Kept: true, BlockedOn: '2027-01-02T10:00:00', BlockReason: 'SHIFTED', ShiftedToZedId: 'ZEDMSME000002' }], totalCounts: 1, pageNo: 1, pageSize: 10 });
    await settle();
    expect(el.querySelector('zed-block-unit')).toBeNull();
    expect(el.querySelector('[data-blocked]')!.textContent).toContain('Blocked: Shifted to new location (ZEDMSME000002)');
    expect(el.querySelector('[data-block]')!.textContent).toContain('Unblock');
  });

  it('unblocks a unit with a reason', async () => {
    await render(10, { ...row, Kept: true, BlockedOn: '2027-01-02T10:00:00', BlockReason: 'COMPLAINT', BlockRemarks: 'Fake bills', BlockedBy: 'SUPER1' });
    (el.querySelector('[data-block]') as HTMLButtonElement).click();
    await settle();
    const dialog = el.querySelector('zed-block-unit')!;
    expect(dialog.textContent).toContain('Fake bills');
    const area = dialog.querySelector('#blockRemarks') as HTMLTextAreaElement;
    area.value = 'Cleared';
    area.dispatchEvent(new Event('input'));
    await settle();
    (dialog.querySelector('#blockSubmit') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne('/api/staff/dashboard/registered-msme/ZEDMSME000001/unblock');
    expect(req.request.body).toEqual({ remarks: 'Cleared' });
    req.flush({ message: 'The unit is unblocked and can sign in again.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme').flush({ rows: [row], totalCounts: 1, pageNo: 1, pageSize: 10 });
    await settle();
    expect(el.textContent).toContain('can sign in again');
  });

  it('brings a deactivated unit back with a reason (2027-01-02, rule 110)', async () => {
    await render(10);
    (el.querySelector('[data-deactivated]') as HTMLButtonElement).click();
    await settle();
    const unit = { zedId: 'ZEDMSME000009', unitName: 'Beta', state: 'ASSAM', levels: 'Bronze, Silver', reason: 'Duplicate', deactivatedBy: 'SUPER1',
      deactivatedOn: '2026-12-18T10:00:00', complete: false, otherUnits: 'ZEDMSME000001' };
    const list = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme/deactivated');
    expect(list.request.params.get('pageNo')).toBe('1');
    list.flush({ rows: [unit], totalCounts: 1 });
    await settle();
    const card = el.querySelector('[data-unit="ZEDMSME000009"]')!;
    expect(card.textContent).toContain('18 Dec 2026');
    expect(card.querySelector('[data-other-units]')!.textContent).toContain('ZEDMSME000001');
    expect(card.querySelector('[data-incomplete]')).not.toBeNull();

    (card.querySelector('.du-head button') as HTMLButtonElement).click();
    await settle();
    const yes = card.querySelector('.du-actions .btn-primary') as HTMLButtonElement;
    expect(yes.disabled).toBe(true);
    const area = card.querySelector('#bringBackRemarks') as HTMLTextAreaElement;
    area.value = 'By mistake';
    area.dispatchEvent(new Event('input'));
    await settle();
    yes.click();
    await settle();
    const req = http.expectOne('/api/staff/dashboard/registered-msme/deactivated/ZEDMSME000009/bring-back');
    expect(req.request.body).toEqual({ remarks: 'By mistake' });
    req.flush({ message: 'The unit is active again.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme').flush({ rows: [row], totalCounts: 1, pageNo: 1, pageSize: 10 });
    http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme/deactivated').flush({ rows: [], totalCounts: 0 });
    await settle();
    expect(el.querySelector('zed-deactivated-units')!.textContent).toContain('ZEDMSME000009: The unit is active again.');
    expect(el.querySelector('zed-deactivated-units')!.textContent).toContain('No deactivated unit found.');
  });

  it('shows the surveillance date with no edit: it follows Administration → Certification Levels (2026-12-18)', async () => {
    await render(10, { Certification: 'Bronze', CertificationStatus: 6, FirstSurveDueDate: 'July 27, 2028' });
    expect(el.textContent).toContain('Surveillance date:');
    expect(el.textContent).toContain('July 27, 2028');
    expect(el.querySelector('[data-date-note]')).not.toBeNull();
    expect(el.querySelector('[data-edit-date]')).toBeNull();
  });

  it('a Dashboard Admin on Handholding gets the handholding columns and actions, not the certification ones (2026-11-26)', async () => {
    TestBed.inject(AdminPortalService).select('consultancy');
    await render(10, { Certification: 'Silver', CertificationPhase: null, MileStoneNo: 1, CertificationStatus: 2, CertificationBodyUserId: 'ZEDCO0207', UserName: 'abc1' });
    const heads = [...el.querySelectorAll('thead th')].map((h) => h.textContent!.trim());
    expect(heads).toContain('Milestone');
    expect(heads).not.toContain('Certification Phase');
    expect(heads.some((h) => h.includes('First Surveillance'))).toBe(false);
    expect(heads.some((h) => h.startsWith('Consultant Organisation'))).toBe(true);
    expect(button('Resend Details')).toBeUndefined();
    expect(button('Assessment')).toBeUndefined();
    expect(button('IN-ACTIVE MSME')).toBeDefined();
    // 2026-12-09 (the user: "hope same filter also added for other modules"): Handholding's own stages; only the same-PAN duplicates.
    const stages = [...(el.querySelector('#stage') as HTMLSelectElement).options].map((o) => o.textContent!.trim());
    expect(stages).toContain('Consultants allotted');
    expect(stages).not.toContain('Desktop verification in progress');
    expect([...(el.querySelector('#duplicates') as HTMLSelectElement).options].map((o) => o.value)).toEqual(['', 'pan']);
    // No lone "Applications" count card on any portal (2026-12-09).
    expect(el.querySelector('zed-list-counts')).toBeNull();
  });

  it('Handholding lists offer the milestone filter and send it; main has none (2026-12-10)', async () => {
    TestBed.inject(AdminPortalService).select('consultancy');
    await render(10, { MileStoneNo: 1 });
    const select = el.querySelector('#f-milestone') as HTMLSelectElement;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['Show All', 'Milestone 1', 'Milestone 2', 'Milestone 3']);
    select.value = '2';
    select.dispatchEvent(new Event('change'));
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(req.request.params.get('milestone')).toBe('2');
    expect(req.request.params.get('pageNo')).toBe('1');
    req.flush({ rows: [], totalCounts: 0, pageNo: 1, pageSize: 10 });
    await settle();
  });

  it('the main portal has no milestone filter', async () => {
    await render(10);
    expect(el.querySelector('#f-milestone')).toBeNull();
  });

  it('shows a dash for a unit that has not applied, and the surveillance date label only with a date', async () => {
    await render(10, { Certification: null, CertificationPhase: null, CertificationStatus: null });
    const level = el.querySelectorAll('tbody tr td')[1];
    expect(level.querySelector('span')!.textContent!.trim()).toBe('—');
    expect(level.querySelector('[data-phase]')!.textContent!.trim()).toBe('—');
    expect(el.textContent).not.toContain('Surveillance 1 date:');
  });

  it('says an Onsite only unit is with its agency, the site assessor to be allotted, with no desktop details link (2026-11-26)', async () => {
    await render(10, { Certification: 'Bronze', CertificationStatus: 6, AssessmentStatus: 'Agency Final submit done for DA', DesktopSkipped: 'Onsite', CaseFlow: 'Onsite' });
    expect(el.querySelector('[data-case-status]')!.textContent!.trim()).toBe('SA schedule is pending');
    expect(el.textContent).not.toContain('Agency Final submit done for DA');
    expect(button('Assessment')).toBeUndefined();
  });

  it('names the status by its code and the case flow (2026-12-08, STATUS-NAMESv2)', async () => {
    const names = async (row: Record<string, unknown>) => {
      await render(10, row);
      return el.querySelector('[data-case-status]')!.textContent!.trim();
    };
    expect(await names({ Certification: 'Bronze', CertificationStatus: 6, CaseFlow: 'Desktop', AssessmentStatus: 'x' })).toBe('Certified');
    expect(await names({ Certification: 'Silver', CertificationStatus: 6, CaseFlow: 'DesktopRemote', AssessmentStatus: 'x' })).toBe('QC Completed (DV) – RA schedule is pending');
    expect(await names({ Certification: 'Gold', CertificationStatus: 9, CaseFlow: 'DesktopOnsite', AssessmentStatus: 'x' })).toBe('SA in progress (parameter distributed)');
    expect(await names({ Certification: 'Silver', CertificationStatus: 2, CaseFlow: 'Remote', AssessmentStatus: 'x' })).toBe('Allocated to AA');
    expect(await names({ Certification: 'Bronze', CertificationStatus: null, AssessmentStatus: 'Payment Pending By MSME' })).toBe('Registered');
    expect(await names({ Certification: 'Bronze', CertificationStatus: null, AssessmentStatus: 'Payment done By MSME' })).toBe('Payment done');
  });

  it('searches by the chosen field from page 1', async () => {
    await render(11);
    (el.querySelector('#searchBy') as HTMLSelectElement).value = 'Unit Name';
    el.querySelector('#searchBy')!.dispatchEvent(new Event('change'));
    const input = el.querySelector('#search') as HTMLInputElement;
    input.value = 'Acme';
    input.dispatchEvent(new Event('input'));
    await settle();
    button('Search')!.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/registered-msme');
    expect(req.request.params.get('searchBy')).toBe('Unit Name');
    expect(req.request.params.get('search')).toBe('Acme');
    req.flush({ rows: [], totalCounts: 0, pageNo: 1, pageSize: 10 });
    await settle();
    expect(el.textContent).toContain('No unit to show for these filters.');
  });
});
