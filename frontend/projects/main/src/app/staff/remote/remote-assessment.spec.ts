import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { PortalSystem } from '../../portal-system';
import { RemoteAssessmentPage } from './remote-assessment';
import { ToastService } from '../toast';
import { RemoteDetails } from './remote.api';

const BASE = '/api/staff/remote/ZEDMSME000001/Silver';

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

function details(canAssess = true): RemoteDetails {
  return {
    zedId: 'ZEDMSME000001',
    certification: 'Silver',
    msme: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme <b>Steel</b>', CertificationStatus: 9, SaAuditsConducted: 'Yes', AuditsConducted: 'No' },
    products: [{ Id: 31, ProductName: 'Valve', Exported: 'No', IsSaVerified: null, RemotePhotos: [] }],
    rawMaterials: [],
    sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No', OfiComments: null }],
    requirements: [{ Id: 51, SectionCode: '1', RequirementCode: '1', Conformance: 'Yes', SaConformance: null, RemotePhotos: [] }],
    options: [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: '<img src=x onerror=alert(1)>' }],
    subOptions: [],
    evidences: [],
    daPhotos: [],
    location: { Latitude: '26.1', Longitude: '80.2' },
    siteExteriorPhotos: [{ id: 61, name: 'Front', url: BASE + '/files/SaPhotos/ZEDMSME000001/Silver/a.jpg' }],
    siteTourPhotos: [{ id: 85, name: 'Shop floor', url: BASE + '/files/SaPhotos/ZEDMSME000001/Silver/t.jpg' }],
    openMeeting: { id: 71, comments: 'Introductions', participants: [{ Name: 'R Sharma', Designation: 'Owner' }], photos: [] },
    closeMeeting: { id: 72, comments: null, participants: [], photos: [] },
    selfies: [],
    permissions: { isLeadAssessor: canAssess, canAssess },
  };
}

describe('RemoteAssessmentPage', () => {
  let fixture: ComponentFixture<RemoteAssessmentPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  /** 2026-12-03 ("One page"): main sends an onsite case to its site assessment details page; the surveillance portal keeps
   *  this page for its onsite visits, so the onsite review tests run there. */
  async function create(data: RemoteDetails, system: PortalSystem = data.onsiteReview ? 'surveillance' : 'main') {
    await TestBed.configureTestingModule({
      imports: [RemoteAssessmentPage],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ASSESSMENT_SYSTEM, useValue: system },
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ zedId: 'ZEDMSME000001', certification: 'Silver' }) } } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(RemoteAssessmentPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne(BASE).flush(data);
    await settle(fixture);
  }

  function button(text: string): HTMLButtonElement {
    return [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  }

  async function openTab(title: string) {
    button(title).click();
    await settle(fixture);
  }

  async function reload(data = details()) {
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === BASE).flush(data);
    await settle(fixture);
  }

  afterEach(() => {
    // The "to validate" panel (App Forms, migration 0080) asks for its checks.
    for (const r of http.match((req) => req.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    for (const r of http.match((req) => req.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    // 2026-11-28: the App Forms answers (Basic Information and the Remote Assessment form) under the basic information.
    for (const r of http.match((req) => req.url.startsWith('/api/staff/app-form-values/'))) r.flush([]);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
    vi.restoreAllMocks();
  });

  it('starts the assessment when the lead assessor clicks Join meeting, once (2026-11-16)', async () => {
    await create({ ...details(), meetingLink: 'https://meet.example.test/abc' });
    const link = el.querySelector<HTMLAnchorElement>('a.top-join')!;
    link.addEventListener('click', (e) => e.preventDefault());
    link.click();
    link.click();
    const req = http.expectOne(BASE + '/joined');
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'Remote assessment started.' });
  });

  // 2026-12-29 (the user, old-versus-new rule 33): "Start Assessment", and what the unit has sent from its app.
  const LABELS = ['Representative Name', 'Representative Selfie', 'Site Exterior Photo'];
  const start = (started: boolean, ...received: boolean[]) => ({ started, details: LABELS.map((label, i) => ({ key: 'd' + i, label, received: received[i] ?? false })) });
  const arrivals = () => [...el.querySelectorAll('#remoteStart li')].map((li) => [...li.children].map((c) => c.textContent!.trim()).join(' '));

  it('the lead starts the assessment with one button, then waits for the unit', async () => {
    await create({ ...details(), start: start(false) });
    expect(el.querySelector('#remoteStart')!.textContent).toContain('Start the assessment before you answer anything.');
    expect(arrivals()).toEqual([]);
    const b = button('Start Assessment');
    expect(b.classList).toContain('btn-dark');
    b.click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/start');
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'x' });
    await reload({ ...details(), start: start(true) });
    expect(button('Start Assessment')).toBeUndefined();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Assessment started. The unit can now proceed in the ZED MSME app.');
    expect(arrivals()).toEqual(LABELS.map((l) => l + ' Not yet'));
  });

  it('the co-assessor has no Start button and is told who starts it', async () => {
    await create({ ...details(), permissions: { isLeadAssessor: false, canAssess: true }, start: start(false) });
    expect(button('Start Assessment')).toBeUndefined();
    expect(el.querySelector('#remoteStart')!.textContent).toContain('The lead assessor starts it.');
  });

  it('a window that is read-only cannot start it', async () => {
    await create({ ...details(), start: start(false) });
    expect(button('Start Assessment').disabled).toBe(false);
    const lease = http.match((req) => req.url.endsWith('/lease'));
    expect(lease.length).toBeGreaterThan(0);
    for (const r of lease) r.flush({ editing: false, token: 'x', heartbeatSeconds: 60 });
    await settle(fixture);
    expect(button('Start Assessment').disabled).toBe(true);
  });

  it('a case without a start (onsite, surveillance, an NC round) shows none', async () => {
    await create(details());
    expect(el.querySelector('#remoteStart')).toBeNull();
  });

  it("Join meeting shows the assessment as started", async () => {
    await create({ ...details(), meetingLink: 'https://meet.example.test/abc', start: start(false) });
    const link = el.querySelector<HTMLAnchorElement>('a.top-join')!;
    link.addEventListener('click', (e) => e.preventDefault());
    link.click();
    http.expectOne(BASE + '/joined').flush({ message: 'Remote assessment started.' });
    await settle(fixture);
    expect(button('Start Assessment')).toBeUndefined();
    expect(arrivals().length).toBe(3);
  });

  it('asks for the unit\'s details again by itself until all have arrived, without reloading the page', async () => {
    const timers: (() => void)[] = [];
    const set = vi.spyOn(globalThis, 'setInterval').mockImplementation(((fn: () => void, ms: number) => { if (ms === 20000) timers.push(fn); return 0; }) as never);
    await create({ ...details(), start: start(true) });
    set.mockRestore();
    expect(timers.length).toBe(1);
    timers[0]();
    timers[0]();   // one question at a time
    http.expectOne(BASE + '/unit').flush({ start: start(true, true, true), selfies: [{ url: BASE + '/files/s.jpg', representativeName: 'R Sharma', designation: 'Owner' }] });
    await settle(fixture);
    expect(arrivals()).toEqual([LABELS[0] + ' Received', LABELS[1] + ' Received', LABELS[2] + ' Not yet']);
    timers[0]();
    http.expectOne(BASE + '/unit').flush({ start: start(true, true, true, true), selfies: [] });
    await settle(fixture);
    expect(el.querySelector('#remoteStart')!.textContent).toContain("The unit's details have arrived.");
    timers[0]();
    http.expectNone(BASE + '/unit');
  });

  it('sends nothing when the read-only co-assessor clicks Join meeting', async () => {
    await create({ ...details(false), meetingLink: 'https://meet.example.test/abc' });
    const link = el.querySelector<HTMLAnchorElement>('a.top-join')!;
    link.addEventListener('click', (e) => e.preventDefault());
    link.click();
    http.expectNone(BASE + '/joined');
  });

  it('shows the overview as text and a map link', async () => {
    await create(details());
    expect(el.textContent).toContain('Acme <b>Steel</b>');
    expect(el.querySelector('table b')).toBeNull();
    expect(el.querySelector('a.map-link')!.getAttribute('href')).toBe('https://www.google.com/maps?q=26.1,80.2');
  });

  it('shows the unit coordinates beside the map link (2026-12-01, ZEDM000023)', async () => {
    await create({ ...details(), location: { Latitude: '28.6139', Longitude: '77.2090' } });
    const card = el.querySelector('[data-unit-location]')!;
    expect(Array.from(card.querySelectorAll('dl.coords dd')).map((d) => d.textContent!.trim())).toEqual(['28.6139', '77.2090']);
    expect(card.querySelector('a.map-link')!.getAttribute('href')).toBe('https://www.google.com/maps?q=28.6139,77.209');
  });

  it('says plainly that no location was recorded instead of a map link (2026-12-01)', async () => {
    await create({ ...details(), location: null });
    const card = el.querySelector('[data-unit-location]')!;
    expect(card.querySelector('a.map-link')).toBeNull();
    expect(card.querySelector('dl.coords')).toBeNull();
    expect(card.textContent).toContain('No location recorded.');
  });

  it("shows the assessors' punch-in / punch-out on the Attendance tab (2026-11-16)", async () => {
    await create({
      ...details(),
      attendanceAssessors: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'R Sharma' }],
      attendance: [{ ConsultantId: 'SA1', RowNumber: 1, TimeStamps: '14 Nov 2026', LoginTime: '09:42 AM', LogoutTime: '05:55 PM', NoOfHours: 8, NoOfMinutes: 13,
        LoginPhotoUrl: '/api/staff/site-review/ZEDMSME000001/Silver/files/mobileapi/Attendance/ZEDMSME000001/Silver/p1.jpg', LogoutPhotoUrl: null, LoginLocation: null, LogoutLocation: null }],
    });
    await openTab('Attendance');
    const text = el.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('R Sharma');
    expect(text).toContain('SA1 · Lead Assessor');
    expect(text).toContain('8 h 13 m');
    expect(el.querySelectorAll('[data-attendance-row] img').length).toBe(1);
  });

  it('lets the lead assessor punch in, then out, on the Attendance tab (2026-12-01)', async () => {
    await create({ ...details(), attendanceAssessors: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'R Sharma' }], attendance: [] });
    await openTab('Attendance');
    expect(el.querySelector('[data-punch-out]')).toBeNull();
    el.querySelector<HTMLButtonElement>('[data-punch-in]')!.click();
    const req = http.expectOne(BASE + '/attendance');
    expect(req.request.body).toEqual({ type: 'LOGIN' });
    req.flush({ message: 'Punched in.' });
    await settle(fixture);
    const now = new Date();
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const today = `${String(now.getDate()).padStart(2, '0')} ${months[now.getMonth()]} ${now.getFullYear()}`;
    await reload({ ...details(), attendanceAssessors: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor' }],
      attendance: [{ ConsultantId: 'SA1', RowNumber: 1, TimeStamps: today, LoginTime: '09:42 AM', LogoutTime: null }] });
    expect(el.querySelector('[data-punch-in]')).toBeNull();
    expect(el.querySelector('[data-punch-out]')).not.toBeNull();
  });

  it('shows no punch buttons to the co-assessor (2026-12-01)', async () => {
    await create(details(false));
    await openTab('Attendance');
    expect(el.querySelector('[data-punch]')).toBeNull();
  });

  it('is read-only for the co-assessor', async () => {
    await create(details(false));
    expect(el.querySelector('.alert-info')!.textContent).toContain('not open');
    await openTab('Parameters');
    expect(el.querySelector('.validate-requirement')).toBeNull();
    expect(el.querySelector('.final-submit')).toBeNull();
    expect(el.querySelector('.zp-req.requirement img')).toBeNull(); // option text is not HTML
    expect(el.querySelector('.zp-req.requirement')!.textContent).toContain('<img src=x onerror=alert(1)>');
  });

  // 2026-12-01 (the owner: "After giving conformance, still showing Not checked").
  it('lists the parameters with their status and shows the selected one as requirement cards', async () => {
    const data = details();
    data.sections = [
      { Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No', OfiComments: 'Improve' },
      { Id: 42, SectionCode: '2', SectionName: 'Safety', IsAssessmentExcempted: 'No', OfiComments: null },
      { Id: 43, SectionCode: '3', SectionName: 'Swachh', IsAssessmentExcempted: 'Yes', OfiComments: null },
    ];
    data.requirements = [
      { Id: 51, SectionCode: '1', RequirementCode: '1', Conformance: 'Yes', AssessorRemarks: 'Desk ok', SaConformance: 'Yes', SaAssessorRemarks: 'Seen', RemotePhotos: [] },
      { Id: 52, SectionCode: '2', RequirementCode: '1', Conformance: 'No', SaConformance: null, RemotePhotos: [] },
      { Id: 53, SectionCode: '2', RequirementCode: '2', Conformance: 'Yes', SaConformance: 'No', SaAssessorRemarks: 'Drill not held', RemotePhotos: [] },
      { Id: 54, SectionCode: '3', RequirementCode: '1', Conformance: 'Yes', SaConformance: null, RemotePhotos: [] },
    ];
    data.evidences = [{ Id: 91, SectionCode: '1', RequirementCode: '1', EvidenceName: 'Policy', IsVerified: 'Yes', FileUrl: BASE + '/files/e.pdf' }];
    await create(data);
    await openTab('Parameters');
    const items = [...el.querySelectorAll<HTMLButtonElement>('.zp-nav-item')];
    expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Yes', 'No', 'Exempt']);
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['1 of 1 requirements', '1 of 2 requirements', 'Exempted']);
    expect(el.querySelector('.zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters · 2 of 3 complete');
    const card = el.querySelector('.zp-main .zp-req')!;
    // 2026-12-02: the documents as PDF chips, no Verified column.
    expect(card.querySelector('.zp-doc-list a.evidence-file')!.textContent).toContain('Policy');
    expect(card.querySelector('.zp-ev-verified, .zp-ev-table')).toBeNull();
    expect([...card.querySelectorAll('.zp-remarks [data-remark-points] li')].map((li) => li.textContent!.trim())).toEqual(['Desk ok', 'Seen']);
    expect(card.querySelector('.zp-foot .zp-conf.zp-da .zp-chip')!.textContent!.trim()).toBe('Yes');
    expect(card.querySelector('.zp-foot .zp-conf.zp-sa .validate-requirement')!.textContent!.trim()).toBe('Edit');
    expect(el.querySelector('.zp-ofi .edit-ofi')!.textContent!.trim()).toBe('Edit');

    items[1].click();
    await settle(fixture);
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Safety');
    expect([...el.querySelectorAll('.zp-main .zp-req .zp-code')].map((c) => c.textContent!.trim())).toEqual(['2.1', '2.2']);
    items[2].click();
    await settle(fixture);
    // Exempted: no remote conformance, photos or OFI comments.
    expect(el.querySelector('.validate-requirement')).toBeNull();
    expect(el.querySelector('.zp-site-photos')).toBeNull();
    expect(el.querySelector('.edit-ofi')).toBeNull();
  });

  it('records conformance and reloads', async () => {
    await create(details());
    await openTab('Parameters');
    (el.querySelector('.validate-requirement') as HTMLButtonElement).click();
    await settle(fixture);
    const no = el.querySelector('.modal input[value=No]') as HTMLInputElement;
    no.click();
    no.dispatchEvent(new Event('change'));
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please enter remarks.');
    const remarks = el.querySelector('#choiceRemarks') as HTMLTextAreaElement;
    remarks.value = 'Not seen';
    remarks.dispatchEvent(new Event('input'));
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    const req = http.expectOne(BASE + '/requirements/51/conformance');
    expect(req.request.body).toEqual({ conformance: 'No', remarks: 'Not seen' });
    req.flush({ message: 'Data Updated' });
    await reload();
    expect(el.querySelector('.modal')).toBeNull();
  });

  // 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform").
  it('answers each checkpoint on its card beside the desktop answer; the site conformance follows, no requirement remarks', async () => {
    const checkpoint = {
      id: 701, requirementId: 51, optionCode: '1', text: 'Policy on display', actions: ['Display the policy'], evidences: [],
      desktop: { value: 'Yes' as const, actions: [], remarks: null }, site: null, baseline: null, review1: null, review2: null,
    };
    await create({ ...details(), checkpoints: [checkpoint] });
    await openTab('Parameters');
    const card = () => el.querySelector('.zp-main .zp-req')!;
    // 2026-12-19 (approved assessor pages design): only the site assessor's own part; the desktop answer is not shown or linked.
    expect(card().querySelector('[data-checkpoint="701"] [data-side="desktop"]')).toBeNull();
    expect(card().querySelector('[data-checkpoint="701"] [data-side="site"] .cpk-st-t')!.textContent!.trim()).toBe('Onsite assessment');
    expect(card().querySelector('[data-checkpoint="701"] [data-side="site"] .cpk-st-s')!.textContent!.trim()).toBe('Seen at the unit by you');
    expect(el.querySelector('[data-assessor-note]')).not.toBeNull();
    expect(card().querySelector('.validate-requirement')).toBeNull();
    expect(card().querySelector('[data-req-status]')!.textContent!.trim()).toBe('Pending');
    card().querySelector<HTMLButtonElement>('[data-side="site"] [data-answer="Partial"]')!.click();
    await settle(fixture);
    card().querySelector<HTMLInputElement>('[data-side="site"] [data-actions-box] input[type=checkbox]')!.click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/requirements/51/checkpoints/701');
    expect(req.request.body).toEqual({ answer: 'Partial', actions: ['Display the policy'], remarks: null });
    req.flush({ message: 'Data Updated', conformance: 'No' });
    const decided = { ...details(), checkpoints: [{ ...checkpoint, site: { value: 'Partial' as const, actions: ['Display the policy'], remarks: null } }] };
    decided.requirements = decided.requirements.map((r) => (r['Id'] === 51 ? { ...r, SaConformance: 'No', SaAssessorRemarks: null } : r));
    await reload(decided);
    expect(card().querySelector('[data-req-status]')!.textContent!.trim()).toBe('Does not conform');
    // 2026-12-11 (the user: "Drop the remarks check"): no requirement remarks box for a requirement with checkpoints.
    expect(card().querySelector('[data-remarks], [data-remarks-required]')).toBeNull();
  });

  // 2026-12-30 (rule 59, the user's approved design): the evidences get their pictures from the unit's site tour.
  describe('a case under the evidence rule', () => {
    const checkpoint = {
      id: 701, requirementId: 51, optionCode: '1', text: 'Policy on display', actions: ['Display the policy'],
      evidences: [{ id: 81, name: 'Safety policy', mandatory: true, uploaded: true, verified: 'Yes', captured: false, photoIds: [] as string[] }],
      desktop: null, site: null, baseline: null, review1: null, review2: null, yesNeeds: { remark: true, picture: true, ncRound: false, pictures: 0 },
    };
    const photo = (id: number, name: string) => ({ id, name, url: `${BASE}/files/SaPhotos/ZEDMSME000001/Silver/SiteTour/${id}.jpg` });
    const underRule = (more: Partial<RemoteDetails> = {}): RemoteDetails => ({
      ...details(), checkpoints: [checkpoint], siteTourPhotos: [photo(85, '1. Entrance - Policy board'), photo(86, 'Loose picture')],
      siteTourSections: [{ id: 'gate', number: 1, title: 'Entrance', min: 2, max: 3, photoIds: [85] }] as unknown as RemoteDetails['siteTourSections'],
      evidenceRule: { fromTour: true, maxPerEvidence: 3, maxExtra: 5, pictures: [] }, ...more,
    });
    const slot = (key: string) => el.querySelector<HTMLElement>(`[data-slot="${key}"]`)!;
    const press = async (q: string, root: ParentNode = el) => {
      root.querySelector<HTMLButtonElement>(q)!.click();
      await settle(fixture);
    };

    it('gives the evidence its picture, then Yes is saved with a remark', async () => {
      await create(underRule());
      await openTab('Parameters');
      expect(slot('81').querySelector('[data-slot-state]')!.textContent!.trim()).toBe('Picture needed');
      expect(slot('81').querySelector<HTMLButtonElement>('[data-slot-view]')!.disabled).toBe(true);
      expect(slot('more').textContent).toContain('Additional pictures');
      await press('[data-side="site"] [data-answer="Yes"]');
      expect(el.querySelector('[data-yes-note]')!.textContent).toBe('To save Yes: add a picture for Safety policy and write at least one remark.');

      await press('[data-slot-choose]', slot('81'));
      await reload(underRule());   // the unit may have sent more pictures
      expect(el.querySelector('#tourPickTitle')!.textContent).toBe('Pictures for: Safety policy');
      await press('[data-tour-photo="85"]');
      expect(el.querySelector('[data-picked]')!.textContent).toBe('1 picture selected');
      await press('[data-use-pictures]');
      const req = http.expectOne(BASE + '/requirements/51/checkpoints/701/pictures');
      expect(req.request.body).toEqual({ evidenceId: 81, photoIds: [85] });
      const given = { ...checkpoint, evidences: [{ ...checkpoint.evidences[0], captured: true, photoIds: ['T85'] }], yesNeeds: { ...checkpoint.yesNeeds, pictures: 1 } };
      const pictures = [{ id: 'T85', optionCode: '1', requirementId: 51, name: '1. Entrance - Policy board', url: photo(85, '').url }];
      req.flush({ checkpoint: given, pictures });
      await reload(underRule({ checkpoints: [given], evidenceRule: { fromTour: true, maxPerEvidence: 3, maxExtra: 5, pictures } }));
      expect(el.querySelector('zed-tour-picker')).toBeNull();
      expect(slot('81').querySelector('[data-slot-state]')!.textContent!.trim()).toBe('Picture added');
      expect(slot('81').querySelector('[data-slot-choose]')!.textContent!.trim()).toBe('Change');
      expect(slot('81').querySelector('[data-slot-picture]')!.textContent).toContain('Policy board');

      expect(el.querySelector('[data-yes-note]')!.textContent).toBe('To save Yes: write at least one remark.');
      const ta = el.querySelector<HTMLTextAreaElement>('[data-side="site"] textarea')!;
      ta.value = 'Seen at the gate';
      ta.dispatchEvent(new Event('input'));
      await settle(fixture);
      await press('[data-side="site"] [data-save-remark]');
      const saved = http.expectOne(BASE + '/requirements/51/checkpoints/701');
      expect(saved.request.body).toEqual({ answer: 'Yes', actions: [], remarks: 'Seen at the gate' });
      saved.flush({ message: 'Data Updated', conformance: 'Yes' });
      await reload();
    });

    it('names the sections still short of pictures on the Site Tour tab', async () => {
      await create(underRule());
      await openTab('Site Tour');
      expect(el.querySelector('[data-tour-short]')!.textContent).toBe('Still needed for the final submit: "Entrance" (1 of 2)');
      expect(el.querySelector('[data-add-tour]')).not.toBeNull();
    });

    it('a requirement without checkpoints keeps its photo section', async () => {
      await create(underRule({ checkpoints: [] }));
      await openTab('Parameters');
      expect(el.querySelector('.zp-site-photos')).not.toBeNull();
      expect(el.querySelector('[data-slot]')).toBeNull();
    });

    it('is read-only for who may not assess', async () => {
      await create(underRule({ permissions: { isLeadAssessor: false, canAssess: false } }));
      await openTab('Parameters');
      expect(slot('81')).not.toBeNull();
      expect(el.querySelector('[data-slot-choose]')).toBeNull();
      expect(el.querySelector('.zp-site-photos')).toBeNull();
    });

    // 2026-12-30 (rule 63): "if assessor has not uploaded this, please do not show".
    it('shows an optional evidence without a picture only while the assessor answers', async () => {
      const both = { ...checkpoint, evidences: [checkpoint.evidences[0], { ...checkpoint.evidences[0], id: 82, name: 'Notice board', mandatory: false }, { ...checkpoint.evidences[0], id: 83, name: 'Gate', mandatory: false, photoIds: ['T85'] }] };
      const pictures = [{ id: 'T85', optionCode: '1', requirementId: 51, name: '1. Entrance - Policy board', url: photo(85, '').url }];
      const more = { checkpoints: [both], evidenceRule: { fromTour: true, maxPerEvidence: 3, maxExtra: 5, pictures } };
      await create(underRule(more));
      await openTab('Parameters');
      expect(slot('82').textContent).toContain('Optional');
      expect(slot('82').querySelector('[data-slot-choose]')).not.toBeNull();
      TestBed.resetTestingModule();
      await create(underRule({ ...more, permissions: { isLeadAssessor: false, canAssess: false } }));
      await openTab('Parameters');
      expect([...el.querySelectorAll('[data-slot]')].map((s) => s.getAttribute('data-slot'))).toEqual(['81', '83']);
      expect(el.textContent).not.toContain('Notice board');
    });

    it('leaves out an optional document the unit did not send', async () => {
      const row = { SectionCode: '1', RequirementCode: '1', FileUrl: null };
      const d = underRule({ checkpoints: [] });
      const r = d.requirements[0];
      const at = { ...row, SectionCode: r['SectionCode'], RequirementCode: r['RequirementCode'] };
      await create({ ...d, evidences: [{ ...at, Id: 91, EvidenceName: 'Mandatory paper' }, { ...at, Id: 92, EvidenceName: 'Optional paper', OptionalMissing: true }] });
      await openTab('Parameters');
      expect(el.querySelector('.zp-evidences')!.textContent).toContain('Mandatory paper');
      expect(el.textContent).not.toContain('Optional paper');
    });

    it('a case paid before the rule has no picture rows', async () => {
      await create({ ...details(), checkpoints: [{ ...checkpoint, yesNeeds: null }] });
      await openTab('Parameters');
      expect(el.querySelector('[data-slot]')).toBeNull();
      expect(el.querySelector('.zp-site-photos')).not.toBeNull();
    });
  });

  it('takes only a JPEG upload and saves it under the name given', async () => {
    await create(details());
    await openTab('Site Tour');
    const input = el.querySelector('label.capture input[type=file]') as HTMLInputElement;
    expect(input.getAttribute('accept')).toBe('image/jpeg');
    const pick = async (file: File) => {
      Object.defineProperty(input, 'files', { value: [file], configurable: true });
      input.dispatchEvent(new Event('change'));
      await settle(fixture);
      await new Promise((r) => setTimeout(r, 20)); // FileReader
      await settle(fixture);
    };
    await pick(new File(['x'], 'a.png', { type: 'image/png' }));
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please upload a JPEG photo of at most 5 MB.');
    expect(el.querySelector('.modal')).toBeNull();

    await pick(new File(['x'], 'a.jpg', { type: 'image/jpeg' }));
    const capture = (fixture.componentInstance as unknown as { capture: WritableSignal<{ image: string; name: string } | null> }).capture;
    expect(capture()!.image).toMatch(/^data:image\/jpeg;base64,/);
    expect(capture()!.name).toBe('Site Tour');
    capture.set({ ...capture()!, image: 'data:image/jpeg;base64,/9j/4AAQ', name: 'Boiler' });
    await settle(fixture);
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    const req = http.expectOne(BASE + '/photos');
    expect(req.request.body).toEqual({ target: 'SiteTour', targetId: null, name: 'Boiler', image: 'data:image/jpeg;base64,/9j/4AAQ' });
    req.flush({ photos: [] });
    await reload();
  });

  // 2026-12-03 (the owner: "restrict evidence Name maximum by 100 character everywhere").
  it('takes a photo name of at most 100 characters, with a live count', async () => {
    await create(details());
    await openTab('Site Tour');
    const capture = (fixture.componentInstance as unknown as { capture: WritableSignal<{ target: string; targetId: null; image: string; name: string; fixedName: boolean } | null> }).capture;
    capture.set({ target: 'SiteTour', targetId: null, image: 'data:image/jpeg;base64,/9j/4AAQ', name: 'Boiler', fixedName: false });
    await settle(fixture);
    const input = el.querySelector('.modal input.photo-name') as HTMLInputElement;
    expect(input.getAttribute('maxlength')).toBe('100');
    expect(el.querySelector('.photo-name-count')!.textContent!.trim()).toBe('6/100 characters');
    capture.set({ ...capture()!, name: 'x'.repeat(101) });
    await settle(fixture);
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle(fixture);
    http.expectNone(BASE + '/photos');
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('The photo name can be at most 100 characters.');
  });

  it('shows a long stored photo name cut at 100 characters with "more", and when and where it was taken on one line', async () => {
    const long = 'Vdbsnbsbz bxbdndnn vxbdk check '.repeat(8).trim();
    await create({ ...details(), siteTourPhotos: [{ id: 1, name: long, url: '/p/1.jpg', createdDate: 'December 02, 2026 05:57 PM', latitude: '28.5685772', longitude: '77.2198576' }] });
    await openTab('Site Tour');
    const heading = el.querySelector('.photo-grid.tour .sub-heading')!;
    expect(heading.querySelector('.pn')!.textContent).toBe(long.slice(0, 100).trimEnd());
    expect(heading.querySelector('.pn')!.getAttribute('title')).toBe(long);
    expect(heading.textContent).not.toContain('…');
    (heading.querySelector('.pn-more') as HTMLButtonElement).click();
    await settle(fixture);
    expect(heading.querySelector('.pn')!.textContent).toBe(long);
    expect(heading.querySelector('.pn-more')!.getAttribute('aria-expanded')).toBe('true');
    const meta = el.querySelector('.photo-grid.tour [data-photo-meta]')!;
    expect(meta.textContent!.replace(/\s+/g, ' ').trim()).toBe('Captured on 02 Dec 2026, 05:57 PM · Location 28.56858, 77.21986');
  });

  it('reuses a site tour photo for a parameter and offers no photo removal', async () => {
    await create(details());
    await openTab('Parameters');
    (el.querySelector('.from-tour') as HTMLButtonElement).click();
    await settle(fixture);
    (el.querySelector('.select-tour') as HTMLButtonElement).click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/photos');
    expect(req.request.body).toEqual({ target: 'Requirement', targetId: 51, fromPhotoId: 85 });
    req.flush({ photos: [] });
    await reload();

    // 2026-12-14 (the user): no photo is deleted from a web login.
    for (const tab of ['Site Tour', 'Basic Info', 'Parameters']) {
      await openTab(tab);
      expect(el.querySelector('[aria-label="Remove photo"]')).toBeNull();
      expect(el.querySelector('.st-del')).toBeNull();
    }
  });

  it('checks before the final submit and needs the confirmation', async () => {
    await create(details());
    await openTab('Parameters');
    (el.querySelector('.final-submit') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne(BASE + '/final-submit/check').flush({ allowed: false, message: 'You may have missed one or more OFI comments. Please review.', raisesNc: false });
    await settle(fixture);
    // 2026-12-02: a toast and the message right above the Final Submit button.
    expect(TestBed.inject(ToastService).toasts().at(-1)).toMatchObject({ tone: 'error', title: 'Final submit not possible' });
    expect(el.querySelector('[data-submit-gate]')!.textContent).toContain('OFI comments');

    (el.querySelector('.final-submit') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne(BASE + '/final-submit/check').flush({ allowed: true, message: null, raisesNc: true, checklist: [{ id: 'meetings', text: 'Attendance complete.' }] });
    await settle(fixture);
    expect(el.querySelector('.modal')!.textContent).toContain('Non-conformance(s) will be raised');
    const submit = el.querySelector('.modal .submit') as HTMLInputElement;
    expect(submit.disabled).toBe(true);
    const comments = el.querySelector('#finalComments') as HTMLTextAreaElement;
    comments.value = 'Assessment done';
    comments.dispatchEvent(new Event('input'));
    expect(el.querySelector('label[for="finalConfirm"] [data-key="staff.assessment.remote.fairConfirm.checkbox"]')).not.toBeNull();
    const confirm = el.querySelector('#finalConfirm') as HTMLInputElement;
    confirm.click();
    await settle(fixture);
    // 2026-11-17 (approved): every item of the Admin's checklist as well.
    expect(submit.disabled).toBe(true);
    (el.querySelector('[data-check="meetings"]') as HTMLInputElement).click();
    await settle(fixture);
    expect(submit.disabled).toBe(false);
    submit.click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/final-submit');
    expect(req.request.body).toEqual({ comments: 'Assessment done', checklist: ['meetings'] });
    req.flush({ message: 'Assessment submitted.' });
    await reload();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Assessment submitted.');
  });

  it('sends the assessor of an onsite case on main to the site assessment details page (2026-12-03, "One page")', async () => {
    const navigate = vi.spyOn(Router.prototype, 'navigate').mockResolvedValue(true);
    await create({ ...details(), onsiteReview: true }, 'main');
    expect(navigate).toHaveBeenCalledWith(['/staff/assessment/sa-details', 'ZEDMSME000001', 'Silver'], { replaceUrl: true });
    expect(el.querySelector('.final-submit')).toBeNull();
  });

  it('keeps a remote case on main on this page', async () => {
    const navigate = vi.spyOn(Router.prototype, 'navigate').mockResolvedValue(true);
    await create(details(), 'main');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('numbers each tab by its place in the row (2026-12-03, assessor UI check)', async () => {
    await create(details());
    const titles = [...el.querySelectorAll<HTMLButtonElement>('.nav-tabs .nav-link')].map((b) => b.textContent!.trim());
    for (const [i, title] of titles.entries()) {
      await openTab(title);
      expect(el.querySelector('.tab-title .numberCircle')!.textContent!.trim()).toBe(String(i + 1));
      expect(el.querySelector('.tab-title h4')!.textContent!.trim()).toBe(title);
    }
  });

  it('reviews an onsite unit after the SA app without the video call', async () => {
    await create({ ...details(), onsiteReview: true });
    expect(el.querySelector('#onsiteReview')!.textContent).toContain('Assessed onsite with the SA app');
  });

  // 2026-12-02 (the user): an onsite case says "Onsite", not "Remote", on its Parameters and Basic Info tabs.
  it('says Onsite instead of Remote on an onsite case', async () => {
    await create({ ...details(), onsiteReview: true });
    await openTab('Parameters');
    const labels = [...el.querySelectorAll('.zp-label, .zp-block-head')].map((x) => x.textContent!.trim());
    expect(labels).toContain('Onsite conformance');
    expect(labels).toContain('Photos (onsite assessment)');
    expect(labels).toContain('Onsite assessor remarks');
    expect(labels.some((l) => l.startsWith('Remote'))).toBe(false);
    await openTab('Basic Info');
    expect(el.querySelector('thead')!.textContent).toContain('Onsite answer');
  });

  it('keeps Remote on a case held on a meeting link', async () => {
    await create({ ...details(), meetingLink: 'https://meet.example.test/abc' });
    await openTab('Parameters');
    const labels = [...el.querySelectorAll('.zp-label')].map((x) => x.textContent!.trim());
    expect(labels).toContain('Remote conformance');
    expect(labels).toContain('Remote assessor remarks');
  });

  // 2026-11-30 (the owner): the onsite review changes no evidence: no participant added, no photo uploaded, in any section.
  it('offers no evidence upload or participant add in an onsite review', async () => {
    await create({ ...details(), onsiteReview: true });
    for (const title of ['Opening Meeting', 'Basic Info', 'Site Tour', 'Parameters', 'Closing Meeting']) {
      await openTab(title);
      expect(el.querySelector('label.capture')).toBeNull();
      expect(el.querySelector('.add-participant')).toBeNull();
      expect(el.querySelector('.from-tour')).toBeNull();
    }
  });

  // 2026-11-30 (the owner, option A): the onsite review's site tour by Admin section, in order, then "Other photos".
  it('groups the site tour of an onsite review by section', async () => {
    const photo = (id: number, name: string) => ({ id, name, url: `/p/${id}.jpg` });
    await create({
      ...details(),
      onsiteReview: true,
      siteTourPhotos: [photo(1, '2. Raw Material Inward & Store - 3'), photo(2, '1. Unit Entrance & Signage'), photo(3, 'Hh'), photo(4, '2. Raw Material Inward & Store - 1')],
      siteTourSections: [
        { id: 'entrance', number: 1, title: 'Unit Entrance & Signage', min: 1, max: 2, photoIds: [2] },
        { id: 'inward', number: 2, title: 'Raw Material Inward & Store', min: 3, max: 3, photoIds: [1, 4] },
        { id: 'lab', number: 3, title: 'Quality Lab', min: 1, max: 2, photoIds: [] },
      ],
    });
    await openTab('Site Tour');
    const cards = [...el.querySelectorAll('.st-sec')];
    expect(cards.map((c) => c.querySelector('.st-title')!.textContent!.trim())).toEqual(['Unit Entrance & Signage', 'Raw Material Inward & Store', 'Quality Lab', 'Other photos']);
    expect(el.querySelector('.st-count')).toBeNull();
    expect([...cards[1].querySelectorAll('.st-r')].map((p) => p.textContent!.trim())).toEqual(['3', '1']);
    expect(cards[2].querySelector('.st-empty')!.textContent).toContain('No photo taken for this section');
    expect(cards[3].querySelector('.st-count')).toBeNull();
    expect(cards[3].querySelector('.st-r')!.textContent!.trim()).toBe('Hh');
  });

  it('keeps the flat site tour list without sections', async () => {
    await create({ ...details(), siteTourPhotos: [{ id: 1, name: 'Site Tour', url: '/p/1.jpg' }] });
    await openTab('Site Tour');
    expect(el.querySelector('.st-sec')).toBeNull();
    expect(el.querySelector('.photo-grid.tour .sub-heading')!.textContent).toContain('Site Tour');
  });

  it('offers evidence upload in a remote assessment', async () => {
    await create(details());
    await openTab('Site Tour');
    expect(el.querySelector('label.capture')).not.toBeNull();
  });

  it('has no video call: full-width tabs and the refresh link on main', async () => {
    await create(details());
    expect(el.querySelector('.zed-tabs')!.classList).toContain('col-lg-12');
    expect(el.querySelector('.video-panel')).toBeNull();
    expect(el.querySelector('#output')).toBeNull();
    expect(button('Start Assessment')).toBeUndefined();
    expect(el.querySelector('.refresh-link')).not.toBeNull();
    expect(el.querySelector('a.assessment-report')).toBeNull();
  });

  it('shows the saved opened state of product descriptions and records opened evidence (SaveTimestamp)', async () => {
    const data = details();
    data.products = [
      { Id: 31, ProductName: 'Valve', Exported: 'No', DescriptionKind: 'pdf', DescriptionUrl: '/files/d.pdf', RemotePhotos: [] },
      { Id: 32, ProductName: 'Pump', Exported: 'No', DescriptionKind: 'pdf', DescriptionUrl: '/files/e.pdf', ProductDescOpenedTime: '2024-01-01', RemotePhotos: [] },
    ];
    data.evidences = [{ Id: 91, SectionCode: '1', RequirementCode: '1', EvidenceName: 'Policy', FileUrl: '/files/p.pdf' }];
    await create(data);
    await openTab('Basic Info');
    // 2026-11-12: a "PDF" chip (the old icon pictures did not exist), tinted once opened.
    const chips = () => [...el.querySelectorAll('a.product-description .pdf-chip')].map((c) => c.classList.contains('opened'));
    expect(chips()).toEqual([false, true]);

    // The legacy remote page never recorded product descriptions (its UpdateTimestamp2 did not exist): nothing is sent.
    const link = el.querySelector('a.product-description') as HTMLAnchorElement;
    link.addEventListener('click', (e) => e.preventDefault());
    link.click();
    await settle(fixture);
    expect(http.match('/api/staff/assessment/da/ZEDMSME000001/Silver/opened').length).toBe(0);

    await openTab('Parameters');
    const evidence = el.querySelector('a.evidence-file') as HTMLAnchorElement;
    evidence.addEventListener('click', (e) => e.preventDefault());
    evidence.click();
    await settle(fixture);
    http.expectOne('/api/staff/assessment/da/ZEDMSME000001/Silver/opened').flush({ message: 'Saved' });
    expect(http.match(BASE).length).toBe(0);
  });

  it('does not record opened documents for the read-only co-assessor', async () => {
    const data = details(false);
    data.evidences = [{ Id: 91, SectionCode: '1', RequirementCode: '1', EvidenceName: 'Policy', FileUrl: '/files/p.pdf' }];
    await create(data);
    await openTab('Parameters');
    const evidence = el.querySelector('a.evidence-file') as HTMLAnchorElement;
    evidence.addEventListener('click', (e) => e.preventDefault());
    evidence.click();
    await settle(fixture);
    http.expectNone('/api/staff/assessment/da/ZEDMSME000001/Silver/opened');
  });

  it('lists the sub-options of each option in the final-submit pop-up', async () => {
    const data = details();
    data.requirements = [{ Id: 51, SectionCode: '1', RequirementCode: '1', Conformance: 'Yes', SaConformance: 'No', SaAssessorRemarks: 'Missing', RemotePhotos: [] }];
    data.options = [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Policy exists' }];
    data.subOptions = [
      { SectionCode: '1', RequirementCode: '1', OptionCode: '1', SubOptionCode: '1', SubOptionName: 'Signed by owner' },
      { SectionCode: '1', RequirementCode: '1', OptionCode: '2', SubOptionCode: '1', SubOptionName: 'Other option' },
    ];
    await create(data);
    await openTab('Parameters');
    (el.querySelector('.final-submit') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne(BASE + '/final-submit/check').flush({ allowed: true, message: null, raisesNc: true });
    await settle(fixture);
    const items = [...el.querySelectorAll('.modal li')].map((li) => li.textContent!.trim());
    expect(items).toEqual(['Signed by owner']);
    expect(el.querySelector('.modal')!.textContent).toContain('Policy exists');
  });
  describe('NC round', () => {
    const SITE = '/api/staff/site-review/ZEDMSME000001/Silver';
    const round = {
      ncCount: 1,
      products: [{ id: 32, productName: 'Valve', exported: 'No', ncCount: 1, productParentId: null, photoUrl: null, descriptionUrl: null, descriptionKind: null, isSaVerified: null, saAssessorRemarks: null, msmeRemarks: 'New label' }],
      oldProducts: [],
      sections: [{ Id: 42, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: 52, SectionCode: '1', RequirementCode: '1', SaConformance: null, SaAssessorRemarks: null, MsmeComments: 'Policy signed', PreviousAssessorRemarks: 'Policy not signed' }],
      options: [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Policy exists' }],
      subOptions: [],
      evidences: [{ Id: 93, SectionCode: '1', RequirementCode: '1', EvidenceName: 'NC1', FileUrl: '/files/nc1.pdf' }],
      photos: [],
      commentsId: null,
      assessorComments: null,
    };

    function ncDetails(submitted: boolean): RemoteDetails {
      return { ...details(), msme: { ...details().msme, CertificationStatus: 14, NcCount: 1 }, nc: { round: 1, submitted } };
    }

    async function createNc(data: RemoteDetails) {
      await create(data);
      http.expectOne(SITE).flush({ ncRounds: [round] });
      await settle(fixture);
    }

    it('opens on the NC tab and waits for the MSME before anything can be assessed', async () => {
      await createNc(ncDetails(false));
      expect(el.querySelector('#ncState')!.textContent).toContain('NC 1 has been raised to the MSME');
      expect(el.querySelector('.nav-link.active')!.textContent!.trim()).toBe('NC 1');
      expect(el.querySelector('.nc-waiting')).not.toBeNull();
      expect(el.querySelector('.nc-final-submit')).toBeNull();
    });

    it('shows the MSME answers, validates the round rows and keeps the first assessment read-only', async () => {
      await createNc(ncDetails(true));
      expect(el.querySelector('table.nc-products')!.textContent).toContain('New label');
      const requirement = el.querySelector('.zp-req.nc-requirement')!.textContent!;
      expect(requirement).toContain('Policy not signed');
      expect(requirement).toContain('Policy signed');
      expect(el.querySelector('a.nc-evidence')!.getAttribute('href')).toBe('/files/nc1.pdf');
      // The conversation: the assessor's NC, then the unit's reply with its files.
      const messages = [...el.querySelectorAll<HTMLElement>('.nc-requirement [data-nc-log] .zp-nc-entry')];
      expect(messages.map((m) => m.getAttribute('data-from'))).toEqual(['assessor', 'msme']);
      expect(messages[0].textContent).toContain('Policy not signed');
      expect(messages[1].textContent).toContain('Policy signed');
      expect(messages[1].querySelector('a.nc-evidence')).not.toBeNull();

      (el.querySelector('.nc-validate-product') as HTMLButtonElement).click();
      await settle(fixture);
      const yes = el.querySelector('.modal input[value=Yes]') as HTMLInputElement;
      yes.click();
      yes.dispatchEvent(new Event('change'));
      (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      await settle(fixture);
      const req = http.expectOne(BASE + '/products/32/validate');
      expect(req.request.body).toEqual({ isVerified: 'Yes', remarks: '' });
      req.flush({ message: 'Data Updated' });
      await reload(ncDetails(true));
      http.expectOne(SITE).flush({ ncRounds: [round] });
      await settle(fixture);

      (el.querySelector('.nc-validate-requirement') as HTMLButtonElement).click();
      await settle(fixture);
      expect(el.querySelector('.modal-title')!.textContent).toContain('Conformance');

      (el.querySelector('.modal .btn-close') as HTMLButtonElement).click();
      await settle(fixture);
      await openTab('Parameters');
      expect(el.querySelector('.validate-requirement')).toBeNull();
      expect(el.querySelector('.final-submit')).toBeNull();
    });

    it('lists the round parameters with their status and shows the selected one', async () => {
      await create(ncDetails(true));
      http.expectOne(SITE).flush({
        ncRounds: [{
          ...round,
          sections: [...round.sections, { Id: 43, SectionCode: '2', SectionName: 'Safety' }, { Id: 44, SectionCode: '3', SectionName: 'Quiet' }],
          requirements: [...round.requirements, { Id: 53, SectionCode: '2', RequirementCode: '4', SaConformance: 'No', SaAssessorRemarks: 'Still open', MsmeComments: null }],
        }],
      });
      await settle(fixture);
      const items = [...el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item')];
      expect(items.map((i) => i.querySelector('.zp-nav-name')!.textContent!.trim())).toEqual(['Leadership', 'Safety']);
      expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Pending', 'No']);
      expect(el.querySelector('.zp-round .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('NC 1 · 1 of 2 closed');
      items[1].click();
      await settle(fixture);
      expect(el.querySelector('.zp-round .zp-head h5')!.textContent).toContain('Safety');
      expect([...el.querySelectorAll('.zp-round .zp-req .zp-code')].map((c) => c.textContent!.trim())).toEqual(['2.4']);
      expect(el.querySelector('.zp-round .zp-foot .zp-remarks')!.textContent).toContain('Still open');
      expect(el.querySelector('.zp-round .zp-foot .nc-validate-requirement')!.textContent!.trim()).toBe('Edit');
    });

    it('shows the unit reply with a picture and a PDF after the assessor NC', async () => {
      await create(ncDetails(true));
      http.expectOne(SITE).flush({
        ncRounds: [{
          ...round,
          requirements: [{ ...round.requirements[0], SaConformance: 'Yes', SaAssessorRemarks: 'Signed copy seen' }],
          evidences: [...round.evidences, { Id: 94, SectionCode: '1', RequirementCode: '1', EvidenceName: 'Board', FileUrl: '/files/nc1-board.jpg', SyncedDate: 'June 2' }],
        }],
      });
      await settle(fixture);
      const messages = [...el.querySelectorAll<HTMLElement>('.nc-requirement [data-nc-log] .zp-nc-entry')];
      expect(messages.map((m) => m.getAttribute('data-from'))).toEqual(['assessor', 'msme', 'assessor']);
      expect(messages[0].textContent).toContain('Policy not signed');
      expect(messages[1].getAttribute('data-from')).toBe('msme');
      expect(messages[1].querySelector('.zp-label')!.textContent).toContain('June 2');
      expect(messages[1].querySelector('.zp-pics img')!.getAttribute('src')).toBe('/files/nc1-board.jpg');
      expect(messages[1].querySelector('a.nc-evidence')!.getAttribute('href')).toBe('/files/nc1.pdf');
      expect(messages[2].textContent).toContain('Signed copy seen');
      expect(messages[2].querySelector('.zp-chip')!.getAttribute('data-v')).toBe('Yes');
      messages[1].querySelector<HTMLButtonElement>('.zp-pic')!.click();
      await settle(fixture);
      expect(el.querySelector('.modal img')!.getAttribute('src')).toBe('/files/nc1-board.jpg');
    });

    // 2026-12-19 (the user: "Today's design change for parameter section is also implemented in NC round sections").
    it('shows the NC checkpoints as checkpoint rows: the site assessment that raised them, then the round reply answered on its row', async () => {
      const cp = (id: number, requirementId: number, optionCode: string, site: { value: 'Yes' | 'Partial' | 'No'; actions: string[]; remarks: string | null } | null) => ({
        id, requirementId, optionCode, text: optionCode === '1' ? 'Policy on display' : 'Staff know the policy', actions: ['Display the policy'], evidences: [],
        desktop: { value: 'Partial' as const, actions: ['Display the policy'], remarks: 'Desktop remark' }, site, baseline: null, review1: null, review2: null,
      });
      const checkpoints = (answer: Parameters<typeof cp>[3]) => [
        cp(701, 51, '1', { value: 'No', actions: ['Display the policy'], remarks: 'Not displayed' }), cp(702, 51, '2', { value: 'Yes', actions: [], remarks: null }),
        cp(801, 52, '1', answer), cp(802, 52, '2', null),
      ];
      await createNc({ ...ncDetails(true), checkpoints: checkpoints(null) });
      const req = el.querySelector('.zp-req.nc-requirement')!;
      expect(req.querySelector('.zp-cps-label')!.textContent!.trim()).toBe('NC checkpoints');
      expect(req.querySelector('[data-nc-log]')).toBeNull();
      expect(req.querySelector('.zp-foot')).toBeNull();
      // Only the checkpoint that raised the NC (the server does not ask the others again).
      expect([...req.querySelectorAll('[data-checkpoint]')].map((c) => c.getAttribute('data-checkpoint'))).toEqual(['801']);
      const row = req.querySelector('[data-checkpoint="801"]')!;
      expect(row.querySelector('.cpk-num')!.textContent!.trim()).toBe('1.1.1');
      // First the site assessment (blue) with its answer and remarks; the desktop answer is never shown here.
      const site = row.querySelector('[data-tone="site"]')!;
      expect(site.querySelector('[data-answer-chip]')!.textContent!.trim()).toBe('No');
      expect(site.querySelector('[data-remarks-row]')!.textContent).toContain('Not displayed');
      expect(row.querySelector('[data-tone="desktop"]')).toBeNull();
      expect(row.textContent).not.toContain('Desktop remark');
      // Then the round's reply and review: the unit's file and comment, answered on the row.
      const nc = row.querySelector('[data-tone="nc"]')!;
      expect(nc.querySelector('.cpk-st-t')!.textContent!.trim()).toBe('NC 1 reply and review');
      expect(nc.querySelector('[data-side-badge]')!.textContent!.trim()).toBe('Replied · to review');
      expect(nc.querySelector('a.cpk-view')!.getAttribute('href')).toBe('/files/nc1.pdf');
      expect(nc.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Policy signed');
      expect([...row.querySelectorAll('[data-cp-history] [data-cp-step]')].map((x) => x.querySelector('[data-step-name]')!.textContent!.trim() + ': '
        + x.querySelector('[data-step-value]')!.textContent!.trim())).toEqual(['Site assessment: No', 'NC 1 · now: To review']);

      nc.querySelector<HTMLButtonElement>('[data-answer="Yes"]')!.click();
      await settle(fixture);
      const save = http.expectOne(BASE + '/requirements/52/checkpoints/801');
      expect(save.request.body).toEqual({ answer: 'Yes', actions: [], remarks: null });
      save.flush({ message: 'Data Updated', conformance: 'Yes' });
      await reload({ ...ncDetails(true), checkpoints: checkpoints({ value: 'Yes', actions: [], remarks: null }) });
      http.expectOne(SITE).flush({ ncRounds: [{ ...round, requirements: [{ ...round.requirements[0], SaConformance: 'Yes' }] }] });
      await settle(fixture);
      expect(el.querySelector('[data-checkpoint="801"] [data-cp-status]')!.textContent!.trim()).toBe('Closed');
      expect(el.querySelector('[data-checkpoint="801"] [data-tone="nc"] [data-side-badge]')!.textContent!.trim()).toBe('Reviewed');
    });

    it('final-submits the round and shows the server message', async () => {
      await createNc(ncDetails(true));
      (el.querySelector('.nc-final-submit') as HTMLButtonElement).click();
      await settle(fixture);
      http.expectOne(BASE + '/final-submit/check').flush({ allowed: true, message: null, raisesNc: false });
      await settle(fixture);
      (el.querySelector('#finalComments') as HTMLTextAreaElement).value = 'NCs closed';
      el.querySelector('#finalComments')!.dispatchEvent(new Event('input'));
      const confirm = el.querySelector('#finalConfirm') as HTMLInputElement;
      confirm.click();
      confirm.dispatchEvent(new Event('change'));
      await settle(fixture);
      (el.querySelector('.modal .submit') as HTMLInputElement).click();
      await settle(fixture);
      http.expectOne(BASE + '/final-submit').flush({ message: 'Assessment submitted. The NCs are closed and the assessment goes to the agency.' });
      // The onsite unit is no longer open here (404): only the outcome and the way back stay.
      await settle(fixture);
      http.expectOne((r) => r.method === 'GET' && r.url === BASE).flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
      await settle(fixture);
      expect(el.querySelector('.alert-success')!.textContent).toContain('The NCs are closed');
      expect(el.querySelector('.alert-danger')).toBeNull();
      expect(el.querySelector('a.back-to-list')).not.toBeNull();
      expect(el.querySelector('.nav-tabs')).toBeNull();
    });
  });
});
