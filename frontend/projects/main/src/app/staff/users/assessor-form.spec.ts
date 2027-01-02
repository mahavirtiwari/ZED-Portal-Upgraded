import { blockHistoryItems } from './history-panel';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { StaffRole } from '../staff-menu';
import { ToastService } from '../toast';
import { AssessorFormPage } from './assessor-form';
import { blockUntilOf, blockedLabel } from './block-duration';

/** 2026-11-17 (approved staff redesign, staff-05): the assessor page's head actions, pop-ups, toasts and right rail. */
async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

const BASE = '/api/staff/users/assessors';
const options = {
  states: ['DELHI', 'MAHARASHTRA'],
  sectors: [{ sectorCode: '24', sectorName: 'Basic metals' }, { sectorCode: '10', sectorName: 'Food products' }],
  areasOfKnowledge: ['Quality', 'Safety'],
  verification: { mode: 'Off', needsPan: true },
};
/** Extra options of one test (the levels and modes main's agencies tick). */
let extraOptions: Record<string, unknown> = {};
const assessor = {
  userId: 'ZEDAS0001', userName: 'Asha Rao', emailId: 'asha@zed.test', mobileNo: '9000000001', address: 'Street', pinCode: '560001',
  assessorType: 'Assessor', certificateNo: 'AS1', idProofType: 'Aadhaar Card', idProofNumberMasked: 'XXXXXXXX9012', states: ['DELHI'],
  nicSectors: ['10', '24'], areasOfKnowledge: ['Quality'], reasonForRejection: null, isActive: true, agencyUserId: 'AGENCY1', canEdit: false,
  sectorActivity: 'Manufacturing', panNo: null as string | null, locked: [] as string[], officer: false,
};

describe('AssessorFormPage (staff-05 redesign)', () => {
  let fixture: ComponentFixture<AssessorFormPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let toast: ToastService;

  async function open(roleId: number, userId: string | null, details: Partial<typeof assessor> = {}, open: number | null = 3) {
    await TestBed.configureTestingModule({
      imports: [AssessorFormPage],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap(userId ? { userId } : {}) } } },
      ],
    }).compileComponents();
    TestBed.inject(AuthService).setUser({
      userId: roleId === StaffRole.Agency ? 'AGENCY1' : 'MASTER1', userName: roleId === StaffRole.Agency ? 'Acme Agency' : 'Master', roleId, role: 'x', subRoles: [],
    });
    toast = TestBed.inject(ToastService);
    vi.spyOn(toast, 'success');
    fixture = TestBed.createComponent(AssessorFormPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne(`${BASE}/options`).flush({ ...options, ...extraOptions });
    await settle(fixture);
    if (!userId) {
      http.expectOne(`${BASE}/agency-sector-activity`).flush({ message: 'Both' });
      await settle(fixture);
      return;
    }
    http.expectOne(`${BASE}/${userId}`).flush({ ...assessor, canEdit: roleId === StaffRole.Agency, ...details });
    await settle(fixture);
    http.expectOne(`${BASE}/${userId}/open-assessments`).flush({ count: open });
    // 2026-11-18: the Master Admin's agencies, for the agency's name on the rail.
    http.match((r) => r.url === '/api/staff/users/agencies').forEach((r) => r.flush([{ UserId: 'AGENCY1', UserName: 'Mahavir Agency' }]));
    // The registered mobile card of the Master Admin (assessor-mobile.spec.ts).
    http.match((r) => r.url.startsWith('/api/staff/assessor-mobile/')).forEach((r) => r.flush({ userId, device: null, signIns: [] }));
    // 2026-12-04: the registered photo of the punch selfie face check (face-photo.spec.ts).
    await settle(fixture);
    http.match((r) => r.url.startsWith('/api/staff/face-photos/')).forEach((r) => r.flush({ url: null, source: null, date: null }));
    await settle(fixture);
  }

  afterEach(() => {
    extraOptions = {};
    http.verify();
  });

  const head = () => el.querySelector('zed-page-head')!;
  const act = (name: string) => el.querySelector(`[data-act="${name}"]`) as HTMLButtonElement | null;
  const dialog = () => el.querySelector('zed-confirm-dialog') as HTMLElement | null;

  /** <code>period</code>: the block pop-up's duration choice (0 = 7 days … 7 = lifetime), picked with the reason when not yet chosen. */
  async function confirm(reason?: string, period = 7) {
    if (reason !== undefined) {
      const box = dialog()!.querySelector('textarea') as HTMLTextAreaElement;
      box.value = reason;
      box.dispatchEvent(new Event('input', { bubbles: true }));
      const options = dialog()!.querySelectorAll<HTMLInputElement>('.bd-opt input');
      if (options.length && !dialog()!.querySelector('.bd-opt.is-on')) options[period].click();
      await settle(fixture);
    }
    dialog()!.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle(fixture);
  }

  it('shows the crumbs, the View only tag, the actions in the identity card and the right rail to the Master Admin, with the contact details in full', async () => {
    await open(StaffRole.MasterAdmin, 'ZEDAS0001', { panNo: 'ABCDE1234F' });
    expect([...head().querySelectorAll('.ph-crumb a, .ph-crumb span:not(.ph-sep)')].map((c) => c.textContent!.trim())).toEqual(['Home', 'Assessors', 'ZEDAS0001']);
    expect(head().querySelector('.ph-title')!.textContent).toContain('Assessor details');
    // 2026-11-18 (staff-05): only Back in the title row; the pills and actions sit in the identity card.
    expect([...head().querySelectorAll('.ph-actions .btn')].map((b) => b.textContent!.trim())).toEqual(['Back']);
    const card = el.querySelector('.af-profile')!;
    expect(card.querySelector('.af-view-only')!.textContent!.trim()).toBe('View only');
    expect([...card.querySelectorAll('.af-acts .btn')].map((b) => b.textContent!.trim())).toEqual(['Block', 'Reset link', 'History']);
    // 2026-11-18 (the user): PAN, e-mail and mobile in full (never masked); no edit fields in the view.
    expect(card.querySelector('.af-id')!.textContent).toContain('PAN ABCDE1234F');
    expect(el.querySelector('#emailId')).toBeNull();
    expect(el.querySelector('[data-view="email"]')!.textContent!.trim()).toBe('asha@zed.test');
    expect(el.querySelector('[data-view="email"]')!.getAttribute('title')).toBe('asha@zed.test');
    expect(el.querySelector('[data-view="mobile"]')!.textContent!.trim()).toBe('9000000001');
    expect(el.querySelector('[data-view="id-proof"]')!.textContent!.trim()).toBe('Aadhaar card · •••••9012');

    const agency = el.querySelector('[data-rail="agency"]')!;
    expect(agency.textContent).toContain('Assessment agency');
    expect(agency.querySelector('.af-name')!.textContent!.trim()).toBe('Mahavir Agency');
    expect(agency.textContent).toContain('AGENCY1');
    expect(agency.querySelector('a')!.getAttribute('href')).toBe('/staff/users/agencies/AGENCY1');

    const coverage = el.querySelector('[data-rail="coverage"]')!;
    const values = () => [...coverage.querySelectorAll('dd')].map((d) => d.textContent!.replace(/\s+/g, ' ').trim());
    expect(values()).toEqual(['1 of 2 selected', '10-Food products +1 more', 'Quality']);
    (coverage.querySelector('button') as HTMLButtonElement).click();
    await settle(fixture);
    expect(values()[1]).toContain('10-Food products, 24-Basic metals');
    expect(coverage.querySelector('button')!.textContent!.trim()).toBe('Show less');

    expect(el.querySelector('[data-rail="open"]')!.textContent).toContain('3 assessments allotted and not certified yet.');
  });

  it('blocks with a required reason, stating the open assessments, then shows a toast and the Blocked status', async () => {
    await open(StaffRole.MasterAdmin, 'ZEDAS0001');
    act('block')!.click();
    await settle(fixture);
    expect(dialog()!.querySelector('h3')!.textContent!.trim()).toBe('Block Asha Rao?');
    expect(dialog()!.textContent).toContain('3 assessments allotted to this assessor are still open; the agency will need to re-allot them.');
    expect(dialog()!.querySelector('.cd-ok')!.textContent!.trim()).toBe('Block assessor');
    expect(dialog()!.querySelector('.cd-ok')!.classList).toContain('btn-danger');
    // The reason is required.
    await confirm();
    expect(dialog()!.textContent).toContain('Please enter the reason for blocking.');
    http.expectNone(`${BASE}/ZEDAS0001/block`);

    await confirm('Left the agency', 0);
    const req = http.expectOne(`${BASE}/ZEDAS0001/block`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ reason: 'Left the agency', period: '7d', until: null });
    req.flush({ message: 'User blocked successfully.' });
    await settle(fixture);
    expect(dialog()).toBeNull();
    expect(toast.success).toHaveBeenCalledWith('Assessor blocked', 'User blocked successfully.');
    // 2026-12-10: the chip says until when (7 days from today).
    expect(el.querySelector('.af-profile .status-badge')!.textContent!.trim()).toBe(blockedLabel(blockUntilOf({ period: '7d', until: null })));
    expect(act('block')).toBeNull();
    expect(act('unblock')).not.toBeNull();
    expect(el.querySelector('[data-view="block-reason"]')!.textContent!.trim()).toBe('Left the agency');
  });

  it("keeps the pop-up open with the server's refusal; without a known count the pop-up and the rail say nothing about open assessments", async () => {
    await open(StaffRole.Agency, 'ZEDAS0001', {}, null);
    expect(el.querySelector('[data-rail="open"]')).toBeNull();
    act('block')!.click();
    await settle(fixture);
    expect(dialog()!.textContent).not.toContain('still open');
    await confirm('Reason');
    http.expectOne(`${BASE}/ZEDAS0001/block`).flush({ title: 'Not allowed.' }, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);
    expect(dialog()!.querySelector('[role=alert]')).not.toBeNull();
    expect(toast.success).not.toHaveBeenCalled();
  });

  it('sends a reset link after the confirmation and names the address in the toast', async () => {
    await open(StaffRole.MasterAdmin, 'ZEDAS0001');
    act('reset')!.click();
    await settle(fixture);
    expect(dialog()!.querySelector('h3')!.textContent!.trim()).toBe('Send password reset link?');
    expect(dialog()!.querySelector('.cd-person')!.textContent).toContain('Assessor · ZEDAS0001');
    expect(dialog()!.querySelector('.cd-person')!.textContent).toContain('asha@zed.test');
    expect(dialog()!.querySelector('.cd-person .status-badge')!.classList).toContain('is-active');
    expect(dialog()!.querySelector('textarea')).toBeNull();
    await confirm();
    const req = http.expectOne(`${BASE}/ZEDAS0001/password-reset`);
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'A link to set a new password was e-mailed (asha@zed.test).' });
    await settle(fixture);
    expect(toast.success).toHaveBeenCalledWith('Reset link sent', 'E-mailed to asha@zed.test');
    expect(dialog()).toBeNull();
  });

  it('unblocks a blocked assessor through the reason pop-up', async () => {
    await open(StaffRole.MasterAdmin, 'ZEDAS0001', { isActive: false });
    expect(act('block')).toBeNull();
    // 2026-12-21: no reset link for a blocked login (its pop-up said ACTIVE), as on the lists.
    expect(act('reset')).toBeNull();
    act('unblock')!.click();
    await settle(fixture);
    expect(el.querySelector('zed-reason-dialog')).not.toBeNull();
    await confirm('Back with the agency');
    const req = http.expectOne(`${BASE}/ZEDAS0001/unblock`);
    expect(req.request.body).toEqual({ reason: 'Back with the agency' });
    req.flush({ message: 'User unblocked successfully.' });
    await settle(fixture);
    expect(toast.success).toHaveBeenCalledWith('Assessor unblocked', 'User unblocked successfully.');
    expect(el.querySelector('zed-reason-dialog')).toBeNull();
    expect(el.querySelector('.af-profile .status-badge')!.textContent!.trim()).toBe('Active');
  });

  it('opens the block / unblock history in the side panel', async () => {
    await open(StaffRole.MasterAdmin, 'ZEDAS0001');
    act('history')!.click();
    await settle(fixture);
    const panel = el.querySelector('zed-user-history')!;
    expect(panel.textContent).toContain('Asha Rao · ZEDAS0001');
    expect(panel.textContent).toContain('Loading');
    http.expectOne(`${BASE}/ZEDAS0001/history`).flush([
      { action: 'Blocked', reason: 'Left', actionBy: 'Master', actionByRole: 7, actionDate: '2026-11-10T10:00:00' },
    ]);
    await settle(fixture);
    expect(panel.textContent).toContain('Blocked');
    expect(panel.textContent).toContain('By Master (Master Admin) · Reason: Left');
    (panel.querySelector('.hp-x') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('zed-user-history')).toBeNull();
  });

  it("the agency: its own name on the agency card (no Open link), no View only tag, and a toast after Update", async () => {
    await open(StaffRole.Agency, 'ZEDAS0001');
    expect(el.querySelector('.af-view-only')).toBeNull();
    // The agency edits: the full values stay in its edit fields.
    expect((el.querySelector('#emailId') as HTMLInputElement).value).toBe('asha@zed.test');
    expect((el.querySelector('#mobileNo') as HTMLInputElement).value).toBe('9000000001');
    expect([...head().querySelectorAll('.ph-crumb a')].map((a) => a.getAttribute('href'))).toEqual(['/staff', '/staff/users/my-assessors']);
    const agency = el.querySelector('[data-rail="agency"]')!;
    expect(agency.querySelector('.af-name')!.textContent!.trim()).toBe('Acme Agency');
    expect(agency.querySelector('.af-id')!.textContent!.trim()).toBe('AGENCY1');
    expect(agency.querySelector('a')).toBeNull();
    act('block')!.click();
    await settle(fixture);
    expect(dialog()!.textContent).toContain('you will need to re-allot them.');
    dialog()!.querySelector<HTMLButtonElement>('.btn-default')!.click();
    await settle(fixture);
    expect(dialog()).toBeNull();

    (el.querySelector('form.af-form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    http.expectOne(`${BASE}/ZEDAS0001`).flush({ message: 'User updated successfully.' });
    await settle(fixture);
    expect(toast.success).toHaveBeenCalledWith('Assessor updated', 'User updated successfully.');
    expect(el.querySelector('.alert-success')).toBeNull();
  });

  it('editing an assessor without a type: its levels and modes are required before it is saved (2026-12-05)', async () => {
    extraOptions = { levels: [{ code: 'Silver', name: 'Silver', modes: ['Desktop', 'Onsite'] }] };
    await open(StaffRole.Agency, 'ZEDAS0001', { assessorType: '' });
    expect(el.querySelector('.af-section .af-head .req')).toBeTruthy();
    expect(el.querySelector('[data-scope-required]')).toBeNull();
    (el.querySelector('form.af-form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    expect(el.querySelector('[data-scope-required]')!.textContent).toContain('Please tick at least one level and mode.');
    expect(el.textContent).toContain('Please tick at least one certification level and mode the assessor may assess.');
    // No PUT went out (afterEach: http.verify()).
  });

  it('adding an assessor: no actions, no rail and no open assessments request', async () => {
    await open(StaffRole.Agency, null);
    expect(act('block')).toBeNull();
    expect(act('reset')).toBeNull();
    expect(act('history')).toBeNull();
    expect(el.querySelector('.af-rail')).toBeNull();
    expect(head().querySelector('[aria-current]')!.textContent!.trim()).toBe('Add');
    http.expectNone((r) => r.url.endsWith('/open-assessments'));
  });

  // ---- 2027-01-02 (rule 80): the page follows the Admin's Professional Verification ----

  const lvl = { levels: [{ code: 'Silver', name: 'Silver', modes: ['Desktop', 'Remote'] }] };
  const field = (id: string) => el.querySelector(`#${id}`) as HTMLInputElement | null;
  const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement | undefined;
  async function fill(id: string, value: string) {
    const input = field(id)!;
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    await settle(fixture);
  }
  async function tickSilver() {
    (el.querySelector('.af-scope input[type=checkbox], table input[type=checkbox]') as HTMLInputElement).click();
    await settle(fixture);
  }

  it('off: everything is typed and no search is offered', async () => {
    extraOptions = lvl;
    await open(StaffRole.Agency, null);
    await tickSilver();
    expect(button('Search')).toBeUndefined();
    expect(['certificateNo', 'pan', 'userName', 'emailId', 'mobileNo'].map((id) => field(id)!.readOnly)).toEqual([false, false, false, false, false]);
  });

  for (const c of [
    { mode: 'TrainingPortal', second: 'professionalEmail', value: 'pro@zed.test', body: { email: 'pro@zed.test' }, other: 'pan' },
    { mode: 'Api', second: 'pan', value: 'ABCDE1234F', body: { pan: 'ABCDE1234F' }, other: 'professionalEmail' },
  ]) {
    it(`${c.mode}: the details come from the search, cannot be typed, and a new certificate number needs a new search`, async () => {
      extraOptions = { ...lvl, verification: { mode: c.mode, needsPan: c.mode === 'Api' } };
      await open(StaffRole.Agency, null);
      await tickSilver();
      expect(field(c.other)).toBeNull();
      expect(['userName', 'emailId', 'mobileNo'].map((id) => field(id)!.readOnly)).toEqual([true, true, true]);
      expect(button('Create')!.disabled).toBe(true);
      await fill('certificateNo', 'AS1234');
      await fill(c.second, c.value);
      button('Search')!.click();
      await settle(fixture);
      const lookup = http.expectOne(`${BASE}/lookup`);
      expect(lookup.request.body).toEqual({ assessorType: 'Assessor', certificateNo: 'AS1234', ...c.body, verification: c.mode });
      lookup.flush({ name: 'Real Pro', email: 'real@zed.test', mobileNo: '9111111111', address: null, pinCode: null, selfieUrl: null });
      await settle(fixture);
      expect(['userName', 'emailId', 'mobileNo'].map((id) => field(id)!.value)).toEqual(['Real Pro', 'real@zed.test', '9111111111']);
      expect(button('Create')!.disabled).toBe(false);
      await fill('certificateNo', 'AS9999');
      expect(button('Create')!.disabled).toBe(true);
    });
  }

  it('the Admin changed the setting while the form was open: the form takes the new choice at once', async () => {
    extraOptions = { ...lvl, verification: { mode: 'TrainingPortal', needsPan: false } };
    await open(StaffRole.Agency, null);
    await tickSilver();
    await fill('certificateNo', 'AS1234');
    await fill('professionalEmail', 'pro@zed.test');
    button('Search')!.click();
    await settle(fixture);
    http.expectOne(`${BASE}/lookup`).flush({ title: 'The way professionals are checked has just been changed. Please enter the certificate details again.' }, { status: 409, statusText: 'Conflict' });
    await settle(fixture);
    http.expectOne(`${BASE}/options`).flush({ ...options, ...lvl, verification: { mode: 'Api', needsPan: true } });
    await settle(fixture);
    expect(el.textContent).toContain('has just been changed');
    expect(field('pan')).not.toBeNull();
    expect(field('professionalEmail')).toBeNull();
  });

  it('with a check on, the mobile number of a saved assessor is not typed: it is read from the register, then saved', async () => {
    extraOptions = { verification: { mode: 'TrainingPortal', needsPan: false } };
    await open(StaffRole.Agency, 'ZEDAS0001', { locked: ['certificateNo', 'name', 'email', 'mobile'] });
    expect(field('mobileNo')!.readOnly).toBe(true);
    (el.querySelector('[data-act="fetch-mobile"]') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne((r) => r.method === 'POST' && r.url === `${BASE}/ZEDAS0001/registered-mobile`).flush({ mobileNo: '9123456780' });
    await settle(fixture);
    expect(field('mobileNo')!.value).toBe('9123456780');
    expect(el.textContent).toContain('New number found. Press Update to save it.');
  });

  it('with the check off, the mobile number of a saved assessor is typed', async () => {
    await open(StaffRole.Agency, 'ZEDAS0001');
    expect(field('mobileNo')!.readOnly).toBe(false);
    expect(el.querySelector('[data-act="fetch-mobile"]')).toBeNull();
  });

  // ---- 2027-01-02 (rule 90): editing follows the same setting ----

  const IDENTITY = ['certificateNo', 'pan', 'userName', 'emailId', 'mobileNo'];
  const save = async () => {
    (el.querySelector('form.af-form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
  };
  const put = () => http.expectOne((r) => r.method === 'PUT' && r.url === `${BASE}/ZEDAS0001`);

  it('check off: every detail of a saved assessor is typed, none may be emptied', async () => {
    await open(StaffRole.Agency, 'ZEDAS0001', { panNo: 'ABCDE1234F' });
    expect(IDENTITY.map((id) => field(id)!.readOnly)).toEqual([false, false, false, false, false]);
    expect(el.querySelector('[data-locked-note]')).toBeNull();
    for (const [id, message] of [['userName', 'name'], ['emailId', 'Email ID'], ['certificateNo', 'certificate number'], ['pan', 'valid PAN']]) {
      const was = field(id)!.value;
      await fill(id, '');
      await save();
      expect(el.querySelector('.alert-danger')!.textContent).toContain(message);
      await fill(id, was);
    }
    await fill('userName', 'Asha R. Rao');
    await fill('emailId', 'new@zed.test');
    await fill('pan', 'fghij5678k');
    await save();
    const req = put();
    expect(req.request.body).toMatchObject({ userName: 'Asha R. Rao', emailId: 'new@zed.test', certificateNo: 'AS1', pan: 'FGHIJ5678K', mobileNo: '9000000001' });
    req.flush({ message: 'User updated successfully.' });
    await settle(fixture);
  });

  it('check on: the fetched details are locked and not sent; those the agency typed stay open', async () => {
    extraOptions = { verification: { mode: 'TrainingPortal', needsPan: false } };
    await open(StaffRole.Agency, 'ZEDAS0001', { locked: ['certificateNo', 'name', 'email', 'mobile'] });
    expect(IDENTITY.map((id) => field(id)!.readOnly)).toEqual([true, false, true, true, true]);
    expect(el.querySelector('[data-locked-note]')!.textContent).toContain('training portal');
    await fill('address', 'New Street');
    await save();
    const req = put();
    expect(Object.keys(req.request.body).filter((k) => ['userName', 'emailId', 'certificateNo'].includes(k))).toEqual([]);
    expect(req.request.body).toMatchObject({ address: 'New Street', mobileNo: '9000000001' });
    req.flush({ message: 'User updated successfully.' });
    await settle(fixture);
  });

  it('a check switched on while the page was open: the refused save locks the details and brings the saved ones back', async () => {
    await open(StaffRole.Agency, 'ZEDAS0001');
    await fill('userName', 'Somebody Else');
    await fill('address', 'New Street');
    await save();
    put().flush({ title: 'The name comes from the other portal and cannot be changed or removed here.' }, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);
    http.expectOne(`${BASE}/ZEDAS0001`).flush({ ...assessor, canEdit: true, locked: IDENTITY_KEYS });
    await settle(fixture);
    http.expectOne(`${BASE}/options`).flush({ ...options, verification: { mode: 'Api', needsPan: true } });
    await settle(fixture);
    expect(el.querySelector('.alert-danger')!.textContent).toContain('comes from the other portal');
    expect([field('userName')!.value, field('userName')!.readOnly]).toEqual(['Asha Rao', true]);
    expect(field('address')!.value).toBe('New Street');
  });
  const IDENTITY_KEYS = ['certificateNo', 'pan', 'name', 'email', 'mobile'];

  it('the Master Admin edits after pressing Edit, and is back on the view after Cancel or Update', async () => {
    const reload = async (name: string) => {
      http.expectOne(`${BASE}/options`).flush(options);
      await settle(fixture);
      http.expectOne(`${BASE}/ZEDAS0001`).flush({ ...assessor, canEdit: true, userName: name });
      await settle(fixture);
      http.match(() => true).forEach((r) => r.flush(r.request.url.endsWith('/agencies') ? [] : { count: 0 }));
      await settle(fixture);
    };
    await open(StaffRole.MasterAdmin, 'ZEDAS0001', { canEdit: true });
    expect(field('userName')).toBeNull();
    act('edit')!.click();
    await settle(fixture);
    expect(head().querySelector('.ph-title')!.textContent).toContain('Update Assessor details');
    await fill('userName', 'Not kept');
    act('cancel-edit')!.click();
    await settle(fixture);
    await reload('Asha Rao');
    expect(field('userName')).toBeNull();
    expect(el.querySelector('.af-name')!.textContent!.trim()).toBe('Asha Rao');

    act('edit')!.click();
    await settle(fixture);
    await fill('userName', 'Asha R. Rao');
    await save();
    const req = put();
    expect(req.request.body).toMatchObject({ userName: 'Asha R. Rao' });
    req.flush({ message: 'User updated successfully.' });
    await settle(fixture);
    await reload('Asha R. Rao');
    expect(toast.success).toHaveBeenCalledWith('Assessor updated', 'User updated successfully.');
    expect(field('userName')).toBeNull();
  });
});

describe('block history lines (audit item 5)', () => {
  it('names who did it when the name is known, else keeps the login ID', () => {
    const items = blockHistoryItems([
      { action: 'Blocked', reason: 'Left', actionBy: 'ZEDV4MA01', actionByRole: 7, actionDate: '2026-11-10T10:00:00', actionByName: 'A. Kumar' },
      { action: 'Unblocked', reason: null, actionBy: 'ZEDV4AG01', actionByRole: 2, actionDate: '2026-11-11T10:00:00', actionByName: null },
    ]);
    expect(items.map((i) => i.detail)).toEqual(['By A. Kumar (Master Admin) · Reason: Left', 'By ZEDV4AG01 (agency)']);
  });
});
