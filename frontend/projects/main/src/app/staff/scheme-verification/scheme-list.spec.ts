import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { ToastService } from '../toast';
import { SchemeListPage } from './scheme-list';

describe('SchemeListPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let el: HTMLElement;

  const row = (id: number, status: string, extra: Record<string, unknown> = {}) => ({
    id, zedId: `ZEDMSME0000${id}`, unitName: `Unit ${id}`, state: 'UTTAR PRADESH', schemeCode: 'TU_DIRECT', schemeName: 'Technology Upgradation (direct)',
    level: 'Bronze', levelName: 'Bronze', status, claimAmount: 70000, eligibleAmount: null, approvedAmount: null, submittedOn: '2026-11-18T10:00:00',
    decidedOn: null, correctionRound: 0, correctionDueOn: null, holdReason: null, agency: null, agencyName: null, assessor: null, assessorName: null,
    allotmentType: null, reasonForRejection: null, agencyRemarks: null, assessorAcceptedOn: null, ...extra,
  });

  const text = (b: Element) => b.textContent!.replace(/\s+/g, ' ').trim();
  const button = (label: string) => [...el.querySelectorAll('button, a')].filter((b) => text(b) === label) as HTMLElement[];

  async function settle() {
    harness.detectChanges();
    await new Promise((r) => setTimeout(r));
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  async function open(url: string) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'applications', data: { mode: 'admin' }, component: SchemeListPage },
          { path: 'allotment', data: { mode: 'allotment' }, component: SchemeListPage },
        ]),
        provideHttpClient(), provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, SchemeListPage);
    el = harness.routeNativeElement!;
    await settle();
  }

  afterEach(() => http.verify());

  it('shows the Master Admin every application with counts, filters and the allot pop-up', async () => {
    await open('/applications');
    const list = http.expectOne((r) => r.url === '/api/staff/scheme-applications');
    expect(list.request.params.keys().length).toBe(0);
    list.flush({
      rows: [row(11, 'Submitted'), row(12, 'OnHold', { holdReason: 'Certificate B-1 SUSPENDED (was Verifying)', agency: 'AG1', agencyName: 'Agency One' })],
      counts: { Submitted: 1, OnHold: 1, Paid: 3 }, schemes: [{ code: 'TU_DIRECT', name: 'Technology Upgradation (direct)' }], states: ['UTTAR PRADESH'],
    });
    await settle();

    expect(el.textContent).toContain('Scheme Applications');
    expect(el.textContent).toContain('Waiting for allotment');
    expect(el.textContent).toContain('On hold');
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    expect(button('Allot').length).toBe(1);
    expect(button('Resume').length).toBe(1);

    // A count tile filters by its status.
    const tile = [...el.querySelectorAll('.lc-btn')].find((b) => text(b).includes('Paid')) as HTMLElement;
    tile.click();
    await settle();
    const filtered = http.expectOne((r) => r.url === '/api/staff/scheme-applications');
    expect(filtered.request.params.get('status')).toBe('Paid');
    filtered.flush({ rows: [], counts: {}, schemes: [], states: [] });
    await settle();
    expect(el.textContent).toContain('No application here.');
  });

  it('the Master Admin filters by the desktop or onsite verification agency (2026-12-11)', async () => {
    await open('/applications');
    http.expectOne((r) => r.url === '/api/staff/scheme-applications').flush({
      rows: [row(12, 'WithAgency', { agency: 'AG1', agencyName: 'Agency One' })], counts: { WithAgency: 1 }, schemes: [], states: [],
      agencies: [{ code: 'AG1', name: 'Agency One' }, { code: 'OA2', name: 'Onsite Two' }],
    });
    await settle();
    const select = el.querySelector('select[aria-label="Verification agency"]') as HTMLSelectElement;
    expect([...select.options].map((o) => o.text.trim())).toEqual(['All agencies', 'Agency One (AG1)', 'Onsite Two (OA2)']);
    select.value = 'OA2';
    select.dispatchEvent(new Event('change'));
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/scheme-applications');
    expect(req.request.params.get('agency')).toBe('OA2');
    req.flush({ rows: [], counts: {}, schemes: [], states: [], agencies: [{ code: 'AG1', name: 'Agency One' }, { code: 'OA2', name: 'Onsite Two' }] });
  });

  // 2027-01-02 (rule 78, the user): re-allotted until the final submission of the verification officer or a correction asked from the unit.
  it('re-allots an application that is with its verification officer: the Master Admin', async () => {
    await open('/applications');
    http.expectOne('/api/staff/scheme-applications').flush({
      rows: ['WithAssessor', 'Verifying', 'OnsiteWithAssessor', 'OnsiteVisit', 'Correction', 'Qc'].map((s, i) => row(20 + i, s)), counts: {}, schemes: [], states: [] });
    await settle();
    expect([...el.querySelectorAll('tbody tr')].map((tr) => [...tr.querySelectorAll('button, a')].some((b) => text(b).startsWith('Re-allot')))).toEqual([true, true, true, true, false, false]);
    button('Re-allot')[0].click();
    await settle();
    http.expectOne('/api/staff/scheme-applications/20/agencies').flush([{ userId: 'AG1', userName: 'Agency One', rejectedBefore: false }]);
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('What is already checked is kept.');
  });

  it('re-allots an application that is with its verification officer: the agency', async () => {
    await open('/allotment');
    http.expectOne((r) => r.url === '/api/staff/scheme-verification/agency').flush({
      rows: [row(21, 'Verifying'), row(22, 'Correction'), row(23, 'Qc')], counts: {}, schemes: [], states: [] });
    await settle();
    expect(button('Re-allot').length).toBe(1);
    button('Re-allot')[0].click();
    await settle();
    http.expectOne('/api/staff/scheme-verification/agency/21/assessors').flush([{ userId: 'DA2', userName: 'Officer Two' }]);
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('Re-allot to another verification officer');
    const select = el.querySelector('zed-confirm-dialog select') as HTMLSelectElement;
    select.value = 'DA2';
    select.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const accept = http.expectOne('/api/staff/scheme-verification/agency/21/accept');
    expect(accept.request.body).toEqual({ assessorUserId: 'DA2' });
    accept.flush({ message: 'Application re-allotted.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/scheme-verification/agency').flush({ rows: [], counts: {}, schemes: [], states: [] });
  });

  // 2027-01-02 (rule 92, the user): the Master Admin rejects an application until the agency approves it.
  it('offers the Master Admin Reject until the application is approved', async () => {
    await open('/applications');
    const all = ['Submitted', 'WithAgency', 'WithAssessor', 'Verifying', 'Correction', 'OnsiteAllot', 'OnsiteVisit', 'Qc', 'OnHold', 'Approved', 'Paid', 'Rejected'];
    http.expectOne('/api/staff/scheme-applications').flush({ rows: [], counts: {}, schemes: [], states: [] });
    const page = harness.routeDebugElement!.componentInstance as unknown as { actions(r: unknown): { key: string }[] };
    expect(all.filter((s) => page.actions(row(1, s)).some((a) => a.key === 'adminReject'))).toEqual(all.slice(0, 9));
    expect(all.every((s) => page.actions(row(1, s))[0].key !== 'adminReject')).toBe(true);
  });

  it('allots a submitted application to an agency', async () => {
    await open('/applications');
    http.expectOne('/api/staff/scheme-applications').flush({ rows: [row(11, 'Submitted')], counts: { Submitted: 1 }, schemes: [], states: [] });
    await settle();
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');

    button('Allot')[0].click();
    await settle();
    http.expectOne('/api/staff/scheme-applications/11/agencies').flush([
      { userId: 'AG1', userName: 'Agency One', rejectedBefore: false },
      { userId: 'AG2', userName: 'Agency Two', rejectedBefore: true },
    ]);
    await settle();
    const select = el.querySelector('zed-confirm-dialog select') as HTMLSelectElement;
    expect(select.options.length).toBe(3);
    select.value = 'AG2';
    select.dispatchEvent(new Event('change'));
    await settle();
    expect(el.textContent).toContain('This agency returned the application before.');
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const allot = http.expectOne('/api/staff/scheme-applications/11/allot');
    expect(allot.request.body).toEqual({ agencyUserId: 'AG2' });
    allot.flush({ message: 'Application allotted.' });
    await settle();
    http.expectOne('/api/staff/scheme-applications').flush({ rows: [], counts: {}, schemes: [], states: [] });
    await settle();
    expect(toast).toHaveBeenCalledWith('Application allotted.');
    expect(el.querySelector('zed-confirm-dialog')).toBeNull();
  });

  it('lets the agency accept with an assessor and reject with a listed reason', async () => {
    await open('/allotment');
    const list = http.expectOne((r) => r.url === '/api/staff/scheme-verification/agency');
    expect(list.request.params.get('status')).toBe('WithAgency');
    list.flush({ rows: [row(21, 'WithAgency', { agency: 'AG1' })], counts: { WithAgency: 1 }, schemes: [], states: [] });
    await settle();
    expect(el.textContent).toContain('Scheme Allotment');

    button('Accept')[0].click();
    await settle();
    http.expectOne('/api/staff/scheme-verification/agency/21/assessors').flush([{ userId: 'DA1', userName: 'Assessor One' }]);
    await settle();
    // Nothing chosen: the pop-up says so and sends nothing.
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('Please select a verification officer.');
    const select = el.querySelector('zed-confirm-dialog select') as HTMLSelectElement;
    select.value = 'DA1';
    select.dispatchEvent(new Event('change'));
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const accept = http.expectOne('/api/staff/scheme-verification/agency/21/accept');
    expect(accept.request.body).toEqual({ assessorUserId: 'DA1' });
    accept.flush({ message: 'Application accepted.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/scheme-verification/agency').flush({ rows: [row(21, 'WithAgency', { agency: 'AG1' })], counts: {}, schemes: [], states: [] });
    await settle();

    // Reject: in the ⋮ menu, with a reason of the Admin's list and optional remarks.
    (el.querySelector('tbody .rm-btn') as HTMLButtonElement).click();
    await settle();
    ([...el.querySelectorAll('.rm-item')].find((b) => text(b) === 'Reject') as HTMLButtonElement).click();
    await settle();
    http.expectOne('/api/staff/scheme-verification/agency/rejection-reasons').flush([
      { id: 'conflict', text: 'Conflict of interest with the unit', action: 'Auto', active: true },
      { id: 'other', text: 'Other', action: 'MasterAdmin', active: true },
    ]);
    await settle();
    const reason = el.querySelector('zed-confirm-dialog select') as HTMLSelectElement;
    reason.value = 'other';
    reason.dispatchEvent(new Event('change'));
    await settle();
    expect(el.textContent).toContain('goes back to the ZED team');
    const remarks = el.querySelector('zed-confirm-dialog textarea') as HTMLTextAreaElement;
    remarks.value = 'Wrong address';
    remarks.dispatchEvent(new Event('input'));
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const reject = http.expectOne('/api/staff/scheme-verification/agency/21/reject');
    expect(reject.request.body).toEqual({ reasonId: 'other', remarks: 'Wrong address' });
    reject.flush({ message: 'Application rejected. It goes back to the ZED team for allotment.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/scheme-verification/agency').flush({ rows: [], counts: {}, schemes: [], states: [] });
    await settle();
  });
});
