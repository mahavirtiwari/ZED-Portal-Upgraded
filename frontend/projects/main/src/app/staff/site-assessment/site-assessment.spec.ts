import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { ToastService } from '../toast';
import { RemoteAssessmentsPage } from './remote-assessments';
import { busyOn } from './sa-allot-actions';
import { SaAllotmentPage } from './sa-allotment';
import { Row, lastVisitDayIso, todayIso } from './site-assessment.api';
import { visitDateText } from './sa-allot-actions';

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

function choose(el: HTMLElement, selector: string, value: string) {
  const input = el.querySelector(selector) as HTMLInputElement | HTMLSelectElement;
  input.value = value;
  input.dispatchEvent(new Event(input.tagName === 'SELECT' ? 'change' : 'input'));
}

const button = (el: HTMLElement, label: string) =>
  [...el.querySelectorAll('button, a')].find((b) => b.textContent!.trim().startsWith(label)) as HTMLElement | undefined;

describe('SaAllotmentPage', () => {
  let fixture: ComponentFixture<SaAllotmentPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const units = [
    { ZedId: 'ZEDMSME000001', Certification: 'Silver', PUnitName: '<img src=x onerror=alert(1)>', UnitAddress: 'Plot 4', SiteAssessorId: null, ReasonForRejection: null },
    { ZedId: 'ZEDMSME000002', Certification: 'Gold', PUnitName: 'Beta', SiteAssessorId: 'ASR1', SaAssessorName: 'Lead One', ReasonForRejection: null, AssessmentMode: 'Onsite', ModeOfAssessment: null },
    { ZedId: 'ZEDMSME000003', Certification: 'Gold', PUnitName: 'Gamma', SiteAssessorId: null, ReasonForRejection: 'Rejected earlier' },
  ];
  const assessors = [{ userId: 'ASR1', userName: 'Lead One' }, { userId: 'ASR2', userName: 'Co Two' }];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SaAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(SaAllotmentPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne('/api/staff/site-assessment/allotments').flush({ units, assessors });
    await settle(fixture);
  });

  afterEach(() => http.verify());

  it('lists the units with Accept / Re-allot, as text', () => {
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(3);
    expect(rows[0].textContent).toContain('Accept');
    expect(rows[1].textContent).toContain('Re-allot');
    expect(rows[1].textContent).toContain('Lead One');
    expect(rows[2].querySelector('button.sa-act')).toBeNull();
    expect(el.querySelector('tbody img')).toBeNull();
    expect(rows[0].textContent).toContain('<img src=x onerror=alert(1)>');
  });

  // 2026-12-15 (zedv3): the mode by the unit's flow even without the allotted mode; the assessor's name with its ID under it.
  it('shows the mode by the flow and the assessor name apart from the login ID', () => {
    const row = el.querySelectorAll('tbody tr')[1];
    expect(row.querySelector('.chip.is-info')!.textContent).toContain('Onsite');
    const who = row.querySelector('[data-assessor]')!;
    expect(who.querySelector('zed-person-link')!.textContent).toContain('Lead One');
    expect(who.querySelector('.sub')!.textContent!.trim()).toBe('ASR1');
    expect(el.querySelectorAll('tbody tr')[0].textContent).toContain('Not allotted yet');
  });

  it('requires date, mode and lead assessor before calling the API', async () => {
    button(el, 'Accept')!.click();
    await settle(fixture);
    button(el.querySelector('.modal-footer') as HTMLElement, 'Allot')!.click();
    await settle(fixture);
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please select valid data.');
    http.expectNone('/api/staff/site-assessment/allotments');
  });

  // 2027-01-02 (rule 81): days taken by another onsite assessment, this agency's or (without its unit) another's.
  it('shows who is busy on the chosen date and does not allot them', async () => {
    button(el, 'Accept')!.click();
    await settle(fixture);
    const busy = [{ from: '2099-01-16', to: '2099-01-17' }, { from: '2099-02-01', to: '2099-02-01', zedId: 'ZEDMSME000001', certification: 'Silver' }];
    const a = assessors.map((x) => (x.userId === 'ASR1' ? { ...x, busy } : x));
    const unit = { ...units[0], AssessmentMode: 'Onsite', VisitDays: 2 } as unknown as Row;
    expect(busyOn(unit, a[0], '2099-01-14', false)).toBeNull();
    expect(busyOn(unit, a[0], '2099-01-15', false)).toBe(busy[0]);
    expect(busyOn(unit, a[0], '2099-01-17', false)).toBe(busy[0]);
    expect(busyOn(unit, a[0], '2099-01-18', false)).toBeNull();
    expect(busyOn(unit, a[0], '2099-02-01', false)).toBeNull(); // its own visit
    expect(busyOn({ ...unit, AssessmentMode: 'Remote' }, a[0], '2099-01-16', false)).toBeNull();
    expect(busyOn(unit, a[1], '2099-01-16', false)).toBeNull();
    button(el.querySelector('.modal') as HTMLElement, 'Cancel')?.click();
    await settle(fixture);

    button(el, 'Refresh')!.click();
    http.expectOne('/api/staff/site-assessment/allotments').flush({ units: [unit], assessors: a });
    await settle(fixture);
    button(el, 'Accept')!.click();
    await settle(fixture);
    choose(el, '#FinalSaDate', '2099-01-20');
    choose(el, '#ModeOfAssessment', 'Onsite Assessment');
    await settle(fixture);
    choose(el, '#SiteAssessorId', 'ASR1');
    choose(el, '#FinalSaDate', '2099-01-15');
    await settle(fixture);
    const option = [...el.querySelectorAll<HTMLOptionElement>('#SiteAssessorId option')].find((o) => o.value === 'ASR1')!;
    expect(option.disabled).toBe(true);
    expect(option.textContent).toBe('Lead One (busy 16 Jan 2099 to 17 Jan 2099)');
    button(el.querySelector('.modal-footer') as HTMLElement, 'Allot')!.click();
    await settle(fixture);
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Lead One has another onsite assessment on these days.');
    http.expectNone((r) => r.method === 'POST');
  });

  it('a tile filters the list; the chosen tile again shows every unit', async () => {
    const tile = [...el.querySelectorAll<HTMLButtonElement>('.lc-btn')].find((b) => b.textContent!.includes('Rejected'))!;
    tile.click();
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('tbody')!.textContent).toContain('ZEDMSME000003');
    tile.click();
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(3);
  });

  it('allots with the chosen assessors and reloads the list', async () => {
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    button(el, 'Accept')!.click();
    await settle(fixture);
    expect((el.querySelector('#FinalSaDate') as HTMLInputElement).min).toBe(todayIso());
    // 2027-01-02 (the user, rule 89): the calendar ends 2 months from today.
    expect((el.querySelector('#FinalSaDate') as HTMLInputElement).max).toBe(lastVisitDayIso());
    expect(lastVisitDayIso(new Date(2026, 11, 31))).toBe('2027-02-28');
    expect(lastVisitDayIso(new Date(2027, 0, 2))).toBe('2027-03-02');

    choose(el, '#FinalSaDate', lastVisitDayIso());
    choose(el, '#ModeOfAssessment', 'Onsite Assessment');
    await settle(fixture);
    choose(el, '#SiteAssessorId', 'ASR1');
    await settle(fixture);
    const coOptions = [...el.querySelectorAll('#CoAssessorId option')].map((o) => (o as HTMLOptionElement).value);
    expect(coOptions).toEqual(['', 'ASR2']);
    choose(el, '#CoAssessorId', 'ASR2');
    await settle(fixture);

    button(el.querySelector('.modal-footer') as HTMLElement, 'Allot')!.click();
    await settle(fixture);
    const req = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/site-assessment/allotments');
    expect(req.request.body).toEqual({
      zedId: 'ZEDMSME000001', certification: 'Silver', siteAssessorId: 'ASR1', coAssessorId: 'ASR2',
      assessmentDate: lastVisitDayIso(), modeOfAssessment: 'Onsite Assessment',
    });
    req.flush({ message: 'Unit allotted.' });
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/staff/site-assessment/allotments').flush({ units, assessors });
    await settle(fixture);
    expect(el.querySelector('.modal')).toBeNull();
    expect(toast).toHaveBeenCalledWith('ZEDMSME000001 allotted', 'To Lead One.');
  });

  it('opens RE-ALLOT with the current assessor selected', async () => {
    (el.querySelectorAll('tbody tr')[1].querySelector('button') as HTMLButtonElement).click();
    await settle(fixture);
    expect((el.querySelector('#SiteAssessorId') as HTMLSelectElement).value).toBe('ASR1');
    expect(el.querySelector('#MeetingLink')).toBeNull();
  });

  it('View details on every row (not again in its menu), with the profile and Reject in the menu (2026-11-18, 2026-12-10)', async () => {
    const links = [...el.querySelectorAll<HTMLAnchorElement>('tbody a.sa-view')];
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      '/staff/assessment/da-details/ZEDMSME000001/Silver', '/staff/assessment/da-details/ZEDMSME000002/Gold', '/staff/assessment/da-details/ZEDMSME000003/Gold',
    ]);
    expect(links[0].classList).toContain('btn-outline-primary');
    const menuOf = async (row: number) => {
      const tr = el.querySelectorAll('tbody tr')[row];
      (tr.querySelector('.rm-btn') as HTMLButtonElement).click();
      await settle(fixture);
      return [...tr.querySelectorAll<HTMLButtonElement>('.rm-item')];
    };
    const first = await menuOf(0);
    expect(first.map((b) => b.textContent!.trim())).toEqual(['View MSME profile', 'Reject']);
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    first.find((b) => b.textContent!.trim() === 'View MSME profile')!.click();
    await settle(fixture);
    expect(open).toHaveBeenCalledWith('/staff/msme-profile/ZEDMSME000001', '_blank', 'noopener');
    // Allotted to a site assessor, or rejected already: no Reject.
    expect((await menuOf(1)).map((b) => b.textContent!.trim())).toEqual(['View MSME profile']);
    expect((await menuOf(2)).map((b) => b.textContent!.trim())).toEqual(['View MSME profile']);
  });

  it('rejects a waiting unit with a reason of the list and remarks, then reloads with the server message (2026-11-19)', async () => {
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    (el.querySelector('tbody tr .rm-btn') as HTMLButtonElement).click();
    await settle(fixture);
    (el.querySelector('.rm-item.danger') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne('/api/staff/assessment/rejection-reasons').flush([
      { id: 'no-capacity', text: 'No assessor available', autoReallot: true },
      { id: 'sector', text: 'Outside our sector', autoReallot: false },
    ]);
    await settle(fixture);
    expect(el.querySelector('.modal h3')!.textContent).toContain('Reject assessment?');
    expect([...el.querySelectorAll('#saRejectReason-choice option')].map((o) => o.textContent!.trim())).toEqual(['--Select--', 'No assessor available', 'Outside our sector']);
    (el.querySelector('.modal .cd-ok') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('.modal .help-block')!.textContent).toContain('Please select the reason for rejection.');
    http.expectNone('/api/staff/site-assessment/allotments/reject');
    choose(el, '#saRejectReason-choice', 'no-capacity');
    await settle(fixture);
    expect(el.querySelector('.modal .cd-choice-note')).toBeNull(); // 2026-12-01: no note under the reason
    choose(el, '#saRejectReason', 'Assessors on leave');
    await settle(fixture);
    (el.querySelector('.modal .cd-ok') as HTMLButtonElement).click();
    const req = http.expectOne('/api/staff/site-assessment/allotments/reject');
    expect(req.request.body).toEqual({ zedId: 'ZEDMSME000001', certification: 'Silver', reasonId: 'no-capacity', remarks: 'Assessors on leave' });
    req.flush({ message: 'Unit rejected. It went to Agency Two.', reallotted: true });
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/staff/site-assessment/allotments').flush({ units, assessors });
    await settle(fixture);
    expect(toast).toHaveBeenCalledWith('ZEDMSME000001 rejected', 'Unit rejected. It went to Agency Two.');
    expect(el.querySelector('.modal')).toBeNull();
  });

  it('shows the API message when the allotment is refused', async () => {
    button(el, 'Accept')!.click();
    await settle(fixture);
    choose(el, '#FinalSaDate', lastVisitDayIso());
    choose(el, '#ModeOfAssessment', 'Onsite Assessment');
    choose(el, '#SiteAssessorId', 'ASR1');
    await settle(fixture);
    button(el.querySelector('.modal-footer') as HTMLElement, 'Allot')!.click();
    await settle(fixture);
    http.expectOne((r) => r.method === 'POST').flush({ title: 'Please select an assessor of your agency.' }, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please select an assessor of your agency.');
  });
});

// 2026-12-17 (certification test: the agency could not move an allotted visit): Change date until the opening meeting.
describe('SaAllotmentPage visit date', () => {
  let fixture: ComponentFixture<SaAllotmentPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const units = [
    { ZedId: 'ZEDMSME000002', Certification: 'Gold', PUnitName: 'Beta', SiteAssessorId: 'ASR1', CertificationStatus: 8, AssessmentDate: todayIso(), CanChangeDate: true },
    { ZedId: 'ZEDMSME000004', Certification: 'Silver', PUnitName: 'Delta', SiteAssessorId: 'ASR1', CertificationStatus: 9, AssessmentDate: '2099-01-12', CanChangeDate: true },
    { ZedId: 'ZEDMSME000005', Certification: 'Silver', PUnitName: 'Eps', SiteAssessorId: 'ASR1', CertificationStatus: 8, AssessmentDate: '2099-01-14', CanChangeDate: false },
  ];
  const assessors = [{ userId: 'ASR1', userName: 'Lead One' }];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SaAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(SaAllotmentPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne('/api/staff/site-assessment/allotments').flush({ units, assessors });
    await settle(fixture);
  });

  afterEach(() => http.verify());

  it('shows the visit date; Change date while it may move; no Re-allot or Accept once the parameters are allocated', () => {
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows[0].textContent).toContain(`Visit on ${visitDateText(todayIso())}`);
    expect(rows[0].querySelector('.sa-date-btn')).not.toBeNull();
    expect(rows[0].textContent).toContain('Re-allot');
    expect(rows[1].textContent).toContain('Parameters allocated');
    expect(rows[1].querySelector('.sa-date-btn')).not.toBeNull();
    expect(rows[1].textContent).not.toContain('Re-allot');
    expect(rows[1].textContent).not.toContain('Accept');
    expect(rows[2].querySelector('.sa-date-btn')).toBeNull();
  });

  it('changes the date with the reason, shows a refusal, then reloads with the server message', async () => {
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    (el.querySelectorAll('tbody tr')[0].querySelector('.sa-date-btn') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain(visitDateText(todayIso()));
    // The same date is refused on the page.
    choose(el, '#NewVisitDate', todayIso());
    await settle(fixture);
    (el.querySelector('.modal .vd-ok') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain('The visit is already on this date.');
    http.expectNone('/api/staff/site-assessment/visit-date');

    choose(el, '#NewVisitDate', '2099-01-20');
    await settle(fixture);
    (el.querySelector('.modal .vd-ok') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain('Please select a date within 2 months from today.');
    http.expectNone('/api/staff/site-assessment/visit-date');
    choose(el, '#NewVisitDate', lastVisitDayIso());
    choose(el, '#VisitDateReason', 'Unit closed');
    await settle(fixture);
    (el.querySelector('.modal .vd-ok') as HTMLButtonElement).click();
    let req = http.expectOne('/api/staff/site-assessment/visit-date');
    expect(req.request.body).toEqual({ zedId: 'ZEDMSME000002', certification: 'Gold', assessmentDate: lastVisitDayIso(), reason: 'Unit closed' });
    req.flush({ title: 'ASR1 already has the onsite assessment of ZEDMSME000777.' }, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain('ASR1 already has the onsite assessment of ZEDMSME000777.');

    (el.querySelector('.modal .vd-ok') as HTMLButtonElement).click();
    req = http.expectOne('/api/staff/site-assessment/visit-date');
    req.flush({ message: 'Visit date changed to January 20, 2099. The unit and the assessors have been mailed.' });
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/staff/site-assessment/allotments').flush({ units, assessors });
    await settle(fixture);
    expect(el.querySelector('.modal')).toBeNull();
    expect(toast).toHaveBeenCalledWith('ZEDMSME000002: visit date changed', 'Visit date changed to January 20, 2099. The unit and the assessors have been mailed.');
  });
});

describe('RemoteAssessmentsPage', () => {
  let fixture: ComponentFixture<RemoteAssessmentsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RemoteAssessmentsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(RemoteAssessmentsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
  });

  afterEach(() => http.verify());

  it('lists allotted assessments with links to the current portal', async () => {
    http.expectOne('/api/config').flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://old.example' });
    http.expectOne('/api/staff/site-assessment/remote-assessments').flush([
      { ZedId: 'ZEDMSME000001', Certification: 'Silver', EnterpriseName: 'Acme', ModeOfAssessment: 'Onsite Assessment', AssessmentDate: 'October 21, 2026', AgencyName: 'Agency A' },
      { ZedId: 'ZED&X', Certification: 'Gold', EnterpriseName: 'Beta', ModeOfAssessment: 'Remote Assessment' },
      { ZedId: 'ZEDMSME000003', Certification: 'Gold', EnterpriseName: 'Gamma', ModeOfAssessment: null },
    ]);
    await settle(fixture);

    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(3);
    expect((rows[0].querySelector('a') as HTMLAnchorElement).getAttribute('href')).toBe('/staff/assessment/sa-details/ZEDMSME000001/Silver');
    expect(rows[0].textContent).toContain('Onsite');
    // A router link (the router keeps '&' in a path segment).
    expect((rows[1].querySelector('a.assess') as HTMLAnchorElement).getAttribute('href')).toBe('/staff/remote/ZED&X/Gold');
    expect(rows[2].querySelector('a.assess')).toBeNull();
    expect(rows[2].textContent).toContain('Desktop');
    // 2026-12-03 (the user: "Applicant profile is missing"): every row opens the unit's profile, on its own second row.
    expect([...rows].map((r) => r.querySelector('a.ra-profile')?.getAttribute('href'))).toEqual([
      '/staff/msme-profile/ZEDMSME000001', '/staff/msme-profile/ZED&X', '/staff/msme-profile/ZEDMSME000003',
    ]);
    expect(rows[0].querySelectorAll('.ra-row').length).toBe(2);
  });

  it('gives an onsite row one details button, to the site assessment details page, whatever its status (2026-12-03, "One page")', async () => {
    http.expectOne('/api/config').flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    const onsite = (zedId: string, status: number) => ({ ZedId: zedId, Certification: 'Silver', EnterpriseName: 'Acme', ModeOfAssessment: 'Onsite Assessment', CertificationStatus: status });
    http.expectOne('/api/staff/site-assessment/remote-assessments').flush([onsite('ZEDMSME000011', 12), onsite('ZEDMSME000013', 13), onsite('ZEDMSME000014', 14)]);
    await settle(fixture);
    const rows = [...el.querySelectorAll('tbody tr')];
    const actions = rows.map((r) => [...r.querySelectorAll<HTMLAnchorElement>('.ra-row:first-child a')].map((a) => [a.textContent!.trim(), a.getAttribute('href')]));
    expect(actions).toEqual([
      [['View details', '/staff/assessment/sa-details/ZEDMSME000011/Silver']],
      [['Review & submit', '/staff/assessment/sa-details/ZEDMSME000013/Silver']],
      [['Review NC', '/staff/assessment/sa-details/ZEDMSME000014/Silver']],
    ]);
    expect(el.querySelector('a[href^="/staff/remote/"]')).toBeNull();
    // The Applicant profile row stays.
    expect(rows.every((r) => r.querySelector('a.ra-profile'))).toBe(true);
  });

  // 2026-12-22 (the user, the desktop assessor's list: "a filter for various statuses"): the same Status filter on the site list.
  it('filters by status with counts, together with the tiles and the mode (2026-12-22)', async () => {
    http.expectOne('/api/config').flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    const row = (zedId: string, mode: string, status: number) => ({ ZedId: zedId, Certification: 'Silver', EnterpriseName: 'Acme', ModeOfAssessment: mode, CertificationStatus: status });
    http.expectOne('/api/staff/site-assessment/remote-assessments').flush([
      row('ZEDMSME000001', 'Remote Assessment', 12), row('ZEDMSME000002', 'Onsite Assessment', 12),
      row('ZEDMSME000003', 'Onsite Assessment', 13), row('ZEDMSME000004', 'Onsite Assessment', 14), row('ZEDMSME000005', 'Remote Assessment', 12),
    ]);
    await settle(fixture);
    const options = () => [...(el.querySelector('[data-status-filter]') as HTMLSelectElement).options].map((o) => o.textContent!.trim());
    const ids = () => [...el.querySelectorAll('tbody tr .ra-id')].map((r) => r.textContent!.trim());
    expect(options()).toEqual(['All statuses', 'To assess (2)', 'Scheduled (1)', 'Meetings done: review (1)', 'NC answered: review (1)']);

    choose(el, '[data-status-filter]', 'To assess');
    await settle(fixture);
    expect(ids()).toEqual(['ZEDMSME000001', 'ZEDMSME000005']);

    // The Onsite mode chip: the counts follow it; the chosen status stays at 0.
    ([...el.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => b.textContent!.includes('Onsite')))!.click();
    await settle(fixture);
    expect(options()).toEqual(['All statuses', 'To assess (0)', 'Scheduled (1)', 'Meetings done: review (1)', 'NC answered: review (1)']);
    expect(ids()).toEqual([]);

    choose(el, '[data-status-filter]', 'NC answered: review');
    await settle(fixture);
    expect(ids()).toEqual(['ZEDMSME000004']);
  });

  it('says what the list holds when it is empty', async () => {
    http.expectOne('/api/config').flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    http.expectOne('/api/staff/site-assessment/remote-assessments').flush([]);
    await settle(fixture);
    expect(el.querySelector('.no-data')!.textContent).toContain('No assessment to show');
  });
});
