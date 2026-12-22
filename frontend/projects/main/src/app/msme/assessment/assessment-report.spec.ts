import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CertificationData } from '../certification/certification.api';
import { AssessmentReport, NcHelpReport, NonConformanceReport, NonConformanceRound } from './assessment.api';
import { playableVideo, trustedPlayer } from './nc-help';
import { BasicInfoPage, NonConformancesPage } from './assessment-report';

const F = (cert: string, source: string, path: string) => `/api/msme/assessment/${cert}/files/${source}/mobileapi/${path}`;

function unit(certification: string): CertificationData {
  return {
    certification,
    msme: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme Castings', EnterpriseType: 'Small', RegistrationType: 'UDYAM', PUnitName: 'Unit 1', PledgeOn: 'May 1, 2024' },
    basicInfo: { UdyogAadharNo: 'UDYAM-UP-29-0003915' },
    certStatus: {},
    status: {},
  };
}

function assessment(cert = 'Bronze'): AssessmentReport {
  return {
    certification: cert,
    assessment: { Certification: cert, NcCount: 2, AuditsConducted: 'Yes', DomesticCustomers: 'Tata Motors', RawMaterialImported: 'Yes', EnergySources: 'Solar, Grid', ManufacturingCapacityValue: 100, ManufacturingCapacityUnits: 'Tons' },
    products: [{ Id: 11, ProductName: 'Valve', Exported: 'No', PhotoUrl: F(cert, 'da', 'Photos/Z/B/BasicInfo/p1.jpg'), DescriptionType: 'pdf', DescriptionUrl: F(cert, 'da', 'Photos/Z/B/BasicInfo/d1.pdf') }],
    rawMaterials: [{ RawMaterialName: 'Steel', Percentage: 20, CountryName: 'Japan' }],
    sections: [{ SectionCode: '1', SectionName: 'Leadership', iButton: 'About leadership' }],
    requirements: [{ SectionCode: '1', RequirementCode: '1' }, { SectionCode: '1', RequirementCode: 2 }],
    options: [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Has a quality policy' }],
    subOptions: [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', SubOptionName: 'Written and displayed' }],
    evidences: [
      { SectionCode: '1', RequirementCode: '1', EvidenceName: 'Policy document', GeneratedTime: 'May 2, 2024', FileUrl: F(cert, 'da', 'Photos/Z/B/Evidences/E1.pdf') },
      { SectionCode: '1', RequirementCode: '1', EvidenceName: 'Training record', GeneratedTime: null, FileUrl: F(cert, 'da', 'Photos/Z/B/Evidences/E2.pdf') },
    ],
    photos: [
      { PhotoType: 'Selfie', TimeStamp: 'T1', CreatedDate: 'C1', UpdatedDate: 'U1', AssessorRemarks: 'Clear photo', FileUrl: F(cert, 'da', 'Photos/Z/B/Selfie/S1.jpg') },
      { PhotoType: 'SiteExteriorPhotos', TimeStamp: 'T2', CreatedDate: 'C2', UpdatedDate: 'U2', AssessorRemarks: 'Name board missing', FileUrl: F(cert, 'da', 'Photos/Z/B/SiteExteriorPhotos/X1.jpg') },
      { PhotoType: 'ProductPhotos', ProductId: 11, PhotoExtension: 'png', TimeStamp: 'T3', CreatedDate: 'C3', FileUrl: F(cert, 'da', 'Photos/Z/B/BasicInfo/P9.png') },
    ],
    esgCheckList: [
      { Code: '1', Question: 'Do you treat effluents?', Answer: 'Yes', IfYesQuestion: 'How?', IfYesAnswer: 'ETP', CheckListType: 'ESG' },
      { Code: 'S1', Question: 'Is PPE provided?', Answer: 'No', IfNoQuestion: 'Why?', IfNoAnswer: 'Planned', CheckListType: 'SOCIAL/OHS' },
    ],
  };
}

function round(n: number, cert = 'Bronze', source = `nc${n}`): NonConformanceRound {
  return {
    number: n,
    products: [{ Id: 20 + n, ProductName: 'Valve', ProductParentId: 11, PreviousAssessorRemarks: `Label unclear (NC${n})`, MsmeRemarks: 'New label', MsmeUpdatedDate: 'M' }],
    sections: [{ SectionCode: '1', SectionName: 'Leadership', iButton: '' }],
    requirements: [
      { SectionCode: '1', RequirementCode: '1', PreviousAssessorRemarks: `Policy not signed (NC${n})`, PreviousAssessorUpdatedDate: 'P', MsmeComments: 'Signed now', MsmeUpdatedDate: n === 1 ? 'June 1' : null },
    ],
    options: [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Has a quality policy' }],
    subOptions: [],
    evidences: [{ SectionCode: '1', RequirementCode: '1', EvidenceName: 'Policy v2', GeneratedTime: `G${n}`, FileUrl: F(cert, source, `Photos/Z/B/Evidences/N${n}.pdf`) }],
    photos: n === 1 ? [{ PhotoType: 'SiteExteriorPhotos', TimeStamp: 'T', CreatedDate: 'Reply date', MsmeRemarks: 'Board installed', FileUrl: F(cert, source, 'Photos/Z/B/SiteExteriorPhotos/R1.jpg') }] : [],
    productPhotos: cert === 'Bronze' ? [] : [{ ProductId: 20 + n, ProductParentId: 11, IsPdf: false, FileUrl: F(cert, source, `SaPhotos/Z/S/BasicInfo/R${n}.jpg`) }],
  };
}

describe('Assessment pages (MSME, read-only)', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BasicInfoPage, NonConformancesPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** 2026-12-04: the NC pages also ask for the help on the open NC (2026-12-15: Bronze too); answered empty unless given. */
  function flushHelp(cert: string, help?: NcHelpReport) {
    for (const r of http.match(`/api/msme/assessment/${cert}/nc-help`)) r.flush(help ?? { certification: cert, ncCount: 0, requirements: [] });
  }

  async function open<T>(page: Type<T>, route: string, api: string, body: object, cert: string, help?: NcHelpReport, extra: object[] = []) {
    const fixture = TestBed.createComponent(page);
    fixture.componentRef.setInput('certification', route);
    await settle(fixture);
    const req = http.expectOne(api);
    expect(req.request.method).toBe('GET');
    flushHelp(cert, help);
    // 2026-12-14: the answers to the Admin's own Basic Information fields.
    for (const r of http.match(`/api/msme/assessment/${cert}/app-form-values`)) r.flush(extra);
    req.flush(body);
    // 2026-12-14: the Basic information page has no facts strip and does not ask for the unit.
    if (api.endsWith('/basic-info')) http.expectNone(`/api/msme/certifications/${cert}`);
    else http.expectOne(`/api/msme/certifications/${cert}`).flush(unit(cert));
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    return { fixture, el, text: () => el.textContent!.replace(/\s+/g, ' ') };
  }

  const tab = (el: HTMLElement, label: string) =>
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-tabs .nav-link, .ar-rounds .ar-round')).find((b) => b.textContent!.trim() === label)!;

  /** No assessor/agency control of the old pages: nothing to fill in or submit. */
  function expectReadOnly(el: HTMLElement) {
    expect(el.querySelectorAll('form, input, textarea, select').length).toBe(0);
    const buttons = Array.from(el.querySelectorAll('button, a')).map((b) => b.textContent!.trim().toUpperCase());
    for (const label of ['VALIDATE', 'EDIT REMARKS', 'FINAL SUBMIT', 'SUBMIT', 'YES', 'NO', 'EXEMPT']) expect(buttons).not.toContain(label);
  }

  it('basic information: unit answers, photos and products through the files API', async () => {
    const { fixture, el, text } = await open(BasicInfoPage, 'bronze', '/api/msme/assessment/Bronze/basic-info', assessment(), 'Bronze');

    // 2026-12-14 (the user): no key facts strip on this page.
    expect(el.querySelector('zed-unit-facts')).toBeNull();
    expect(text()).toContain('Basic Information & Documents Upload');
    // 2026-12-14 (design v2): each answer a card titled with its own label; Yes / No as chips; "-" when empty.
    const card = (f: string) => el.querySelector<HTMLElement>(`.bi-card[data-field="${f}"]`)!;
    expect(card('domestic').querySelector('.bi-head')!.textContent!.trim()).toBe('Key Domestic Customers');
    expect(card('domestic').querySelector('.bi-val')!.textContent!.trim()).toBe('Tata Motors');
    // 2026-12-20: answers kept as points ("• point" per line) show a line each.
    expect(card('domestic').querySelector('.bi-val')!.classList).toContain('zed-lines');
    expect(card('capacity').querySelector('.bi-val')!.textContent!.trim()).toBe('100 Tons');
    expect(card('audits').querySelector('.bi-chip.bi-yes')!.textContent!.trim()).toBe('Yes');
    expect(card('international').querySelector('.bi-dash')!.textContent!.trim()).toBe('-');
    expect(card('utilization').querySelector('.bi-dash')).not.toBeNull();
    // The product picture only under "Product manufactured", not among the photo tiles.
    expect(card('products').querySelector('img')!.getAttribute('src')).toBe(F('Bronze', 'da', 'Photos/Z/B/BasicInfo/p1.jpg'));
    expect(Array.from(el.querySelectorAll('.bi-tile img')).map((i) => i.getAttribute('src')))
      .toEqual([F('Bronze', 'da', 'Photos/Z/B/Selfie/S1.jpg'), F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X1.jpg')]);
    expect(card('exterior').querySelector('figcaption')!.textContent).toContain('captured at T2');
    expect(el.querySelector('a[href="/msme/certification/bronze"]')).toBeTruthy();

    const images = Array.from(el.querySelectorAll('img')).map((i) => i.getAttribute('src'));
    expect(images).toContain(F('Bronze', 'da', 'Photos/Z/B/Selfie/S1.jpg'));
    expect(images).toContain(F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X1.jpg'));
    expect(images).toContain(F('Bronze', 'da', 'Photos/Z/B/BasicInfo/p1.jpg'));
    // Only the app's icons and the authorised files API, never the mobile app's public folders.
    expect(images.every((s) => s!.startsWith('/Images/') || s!.startsWith('/api/msme/assessment/'))).toBe(true);
    // Raw materials are listed because RawMaterialImported is Yes.
    expect(text()).toContain('Steel');

    // Product dialog: label PDF opens in a new tab, the photo in the preview.
    Array.from(el.querySelectorAll<HTMLButtonElement>('button')).filter((b) => b.textContent!.trim() === 'View')[2].click();
    await settle(fixture);
    const dialog = el.querySelector('.modal')!;
    expect(dialog.textContent).toContain('Valve');
    expect(dialog.querySelector('a')!.getAttribute('href')).toBe(F('Bronze', 'da', 'Photos/Z/B/BasicInfo/d1.pdf'));
    (dialog.querySelector('button.btn-primary') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelector('.preview-modal .modal-body img')!.getAttribute('src')).toBe(F('Bronze', 'da', 'Photos/Z/B/BasicInfo/p1.jpg'));
    // A product picture is not one of the page's photos: no arrows.
    expect(el.querySelector('.preview-modal .bi-nav')).toBeNull();
    expectReadOnly(el);
  });

  it('basic information: the Admin\'s own fields (an "MSME Selfie" photo field) as cards; no old selfie card without a photo', async () => {
    const data = assessment();
    data.photos = data.photos.filter((p) => p['PhotoType'] !== 'Selfie');
    const extra = [
      { key: 'cf_msme_selfie_2', label: 'MSME Selfie', type: 'photo', text: 'P1', photoUrls: ['/api/msme/assessment/Bronze/app-form-values/photos/P1'] },
      { key: 'cf_note', label: 'Note', type: 'text', text: 'Exports soon', photoUrls: [] },
    ];
    const { fixture, el } = await open(BasicInfoPage, 'Bronze', '/api/msme/assessment/Bronze/basic-info', data, 'Bronze', undefined, extra);
    expect(el.querySelector('.bi-card[data-field="selfie"]')).toBeNull();
    const selfie = el.querySelector<HTMLElement>('.bi-card[data-field="cf_msme_selfie_2"]')!;
    expect(selfie.querySelector('.bi-head')!.textContent!.trim()).toBe('MSME Selfie');
    expect(selfie.querySelector('img')!.getAttribute('src')).toBe('/api/msme/assessment/Bronze/app-form-values/photos/P1');
    expect(el.querySelector('.bi-card[data-field="cf_note"] .bi-val')!.textContent!.trim()).toBe('Exports soon');
    selfie.querySelector<HTMLButtonElement>('.btn')!.click();
    await settle(fixture);
    expect(el.querySelector('.bi-mf')!.textContent).not.toContain('captured at');
  });

  it('basic information: the preview moves between the selfie and site exterior photos, Esc closes it', async () => {
    const data = assessment();
    data.photos = [...data.photos, { PhotoType: 'SiteExteriorPhotos', TimeStamp: 'T4', CreatedDate: 'C4', FileUrl: F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X2.jpg') }];
    const { fixture, el } = await open(BasicInfoPage, 'Bronze', '/api/msme/assessment/Bronze/basic-info', data, 'Bronze');
    const shown = () => el.querySelector('.preview-modal .modal-body img')?.getAttribute('src');
    el.querySelector<HTMLButtonElement>('.bi-card[data-field="exterior"] .bi-tile .btn')!.click();
    await settle(fixture);
    expect(shown()).toBe(F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X1.jpg'));
    expect(el.querySelector('.bi-count')!.textContent!.trim()).toBe('2 / 3');
    expect(el.querySelector('.bi-mf')!.textContent).toContain('captured at T2');
    el.querySelector<HTMLButtonElement>('.bi-next')!.click();
    await settle(fixture);
    expect(shown()).toBe(F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X2.jpg'));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    await settle(fixture);
    expect(shown()).toBe(F('Bronze', 'da', 'Photos/Z/B/Selfie/S1.jpg'));
    el.querySelectorAll<HTMLButtonElement>('.bi-strip button')[2].click();
    await settle(fixture);
    expect(shown()).toBe(F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X2.jpg'));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(fixture);
    expect(el.querySelector('.preview-modal')).toBeNull();
  });

  it('parameters: the list of parameters and the selected one as requirement cards', async () => {
    const data = assessment();
    data.sections = [...data.sections, { SectionCode: '2', SectionName: 'Swachh Workplace', iButton: '' }];
    data.requirements = [...data.requirements, { SectionCode: '2', RequirementCode: '1' }];
    data.options = [...data.options, { SectionCode: '2', RequirementCode: '1', OptionCode: '1', OptionName: 'Work area is clean' }];
    const { fixture, el, text } = await open(BasicInfoPage, 'Bronze', '/api/msme/assessment/Bronze/basic-info', data, 'Bronze');
    tab(el, 'Parameters / Document Uploaded').click();
    await settle(fixture);
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['2 requirements', '1 requirements']);
    // The unit's report has no conformance: no status chips.
    expect(el.querySelector('.zp-nav .zp-chip')).toBeNull();
    expect(items[0].classList).toContain('active');
    expect(text()).toContain('Has a quality policy');

    items[1].click();
    await settle(fixture);
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Swachh Workplace');
    expect(Array.from(el.querySelectorAll('.zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['2.1']);
    expect(text()).toContain('Work area is clean');
    expect(text()).not.toContain('Has a quality policy');
    expect(text()).toContain('No Documents necessary');
    expectReadOnly(el);
  });

  it('basic information: ESG checklist and parameters with their evidence documents', async () => {
    const { fixture, el, text } = await open(BasicInfoPage, 'Bronze', '/api/msme/assessment/Bronze/basic-info', assessment(), 'Bronze');

    tab(el, 'ESG Checklist').click();
    await settle(fixture);
    // 2026-12-14 (design v2): one card per question, the answer as a chip, the follow-up underneath.
    const esg = el.querySelector<HTMLElement>('.bi-esg[data-list="esg"]')!;
    const social = el.querySelector<HTMLElement>('.bi-esg[data-list="social"]')!;
    expect(esg.querySelector('.bi-esg-head')!.textContent!.trim()).toBe('ESG Check List');
    expect(esg.textContent).toContain('Do you treat effluents?');
    expect(esg.textContent).not.toContain('Is PPE provided?');
    expect(esg.querySelector('.bi-fu span')!.textContent!.trim()).toBe('How?');
    expect(esg.querySelector('.bi-fu .bi-val')!.textContent!.trim()).toBe('ETP');
    expect(social.querySelector('.bi-qn')!.textContent!.trim()).toBe('S1');
    expect(social.querySelector('.bi-q > .bi-chip.bi-no')!.textContent!.trim()).toBe('No');
    expect(social.querySelector('.bi-fu')!.textContent).toContain('Planned');
    expect(el.querySelector('.tab-pane table')).toBeNull();

    tab(el, 'Parameters / Document Uploaded').click();
    await settle(fixture);
    // The parameter list and the first parameter's requirement cards.
    expect(Array.from(el.querySelectorAll('.zp-nav-item .zp-nav-name')).map((n) => n.textContent!.trim())).toEqual(['Leadership']);
    expect(el.querySelector('.zp-nav-item .zp-nav-meta')!.textContent!.trim()).toBe('2 requirements');
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Leadership');
    expect(Array.from(el.querySelectorAll('.zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['1.1', '1.2']);
    expect(text()).toContain('Has a quality policy');
    expect(text()).toContain('Written and displayed');
    expect(text()).toContain('Generated at May 2, 2024');
    // A requirement without documents.
    expect(text()).toContain('No Documents necessary');
    // 2026-12-14 (the user: "show only those evidence that are uploaded"): the one not generated yet is not listed.
    const docs = Array.from(el.querySelectorAll<HTMLElement>('.bi-doc'));
    expect(docs.map((d) => d.classList.contains('bi-doc-ok'))).toEqual([true]);
    expect(el.querySelector('.bi-chip.bi-no')).toBeNull();
    // The checkpoints are numbered.
    expect(Array.from(el.querySelectorAll('.zp-req')[0].querySelectorAll('.zp-cp-no')).map((n) => n.textContent!.trim())[0]).toBe('1');
    const view = Array.from(el.querySelectorAll<HTMLAnchorElement>('.bi-doc a'));
    expect(view.map((a) => a.getAttribute('href'))).toEqual([F('Bronze', 'da', 'Photos/Z/B/Evidences/E1.pdf')]);
    expect(view[0].target).toBe('_blank');

    // Opening a document no longer posts a "document opened" timestamp (Assessment/SaveTimestamp).
    view[0].addEventListener('click', (e) => e.preventDefault());
    view[0].click();
    expectReadOnly(el);
  });

  it('rejects certification types that have no assessment pages without calling the API', async () => {
    const fixture = TestBed.createComponent(BasicInfoPage);
    fixture.componentRef.setInput('certification', 'SilverMilestone1');
    await settle(fixture);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Invalid certification.');
  });

  it('shows the API message when no assessment exists yet', async () => {
    const fixture = TestBed.createComponent(NonConformancesPage);
    fixture.componentRef.setInput('certification', 'Gold');
    await settle(fixture);
    flushHelp('Gold');
    http.expectOne('/api/msme/assessment/Gold/non-conformances').flush(
      { title: 'No assessment details are available for this certification yet.' }, { status: 404, statusText: 'Not Found' });
    http.expectOne('/api/msme/certifications/Gold').flush(unit('Gold'));
    await settle(fixture);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No assessment details are available for this certification yet.');
  });

  // 2026-12-22 (approved design msme-web-nc-design.html): the page shows the ZED MSME app's NC screen, read-only.

  /** NC1 of 1.1 with three checkpoints; the assessor raised 2 (Partial) and 3 (No). */
  function treeRound(): NonConformanceRound {
    const r = round(1);
    r.requirements = [{ SectionCode: '1', RequirementCode: '1', RequirementName: 'Roles and responsibilities', PreviousAssessorRemarks: 'Org chart missing\nOrg chart missing', MsmeComments: 'Checkpoint 3: Office order issued', MsmeUpdatedDate: 'June 1' }];
    r.options = [
      { SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Has a quality policy' },
      { SectionCode: '1', RequirementCode: '1', OptionCode: '2', OptionName: 'Organisation chart is approved' },
      { SectionCode: '1', RequirementCode: '1', OptionCode: '3', OptionName: 'Parameter owners are named' },
    ];
    return r;
  }

  const treeHelp = (ncCount = 1): NcHelpReport => ({
    certification: 'Bronze',
    ncCount,
    requirements: [{
      sectionCode: '1', requirementCode: '1', requirementName: 'Roles and responsibilities', purpose: 'Responsibilities are communicated.',
      video: { kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' },
      checkpoints: [
        { optionCode: '2', text: 'Organisation chart is approved', answer: 'Partial', remarks: 'Chart not signed', whatToDo: ['Prepare the chart', 'Get it signed'],
          templates: [{ id: 71, name: 'Organisation chart', fileType: 'docx', fileName: 'Organisation chart.docx' }, { id: 72, name: 'Job description', fileType: 'pdf', fileName: 'Job description.pdf' }] },
        { optionCode: '3', text: 'Parameter owners are named', answer: 'No', remarks: 'No office order', whatToDo: ['Issue an office order'],
          templates: [{ id: 73, name: 'Office order', fileType: 'xlsx', fileName: 'Office order.xlsx' }] },
      ],
    }],
  });

  function treeReport(extra: Partial<NonConformanceReport> = {}): NonConformanceReport {
    return {
      certification: 'Bronze', variant: 'da', ncCount: 1, assessment: assessment(), rounds: [treeRound()], saEvidencePhotos: [],
      raisedCheckpoints: [
        { round: 1, sectionCode: '1', requirementCode: '1', optionCode: '2', answer: 'Partial', remarks: 'Chart not signed\nChart not signed' },
        { round: 1, sectionCode: '1', requirementCode: '1', optionCode: '3', answer: 'No', remarks: null },
      ],
      checkpointReplies: [{
        round: 1, sectionCode: '1', requirementCode: '1', optionCode: '3', comment: 'Office order issued', repliedOn: '2026-12-21T19:26:00',
        photos: [{ url: F('Bronze', 'nc1', 'Photos/Z/B/Evidences/CP1.jpg'), takenAt: 'Dec 21, 2026 7:20 PM' }, { url: F('Bronze', 'nc1', 'Photos/Z/B/Evidences/CP2.jpg'), takenAt: null }],
      }],
      ncDueDate: '2099-01-05',
      ...extra,
    };
  }

  const nodes = (el: HTMLElement) => Array.from(el.querySelectorAll<HTMLElement>('zed-msme-nc-requirement .ncr-node'));

  it('non-conformances: only the raised checkpoints hang under the requirement, each with its conformance, remark, help, templates and reply', async () => {
    const { fixture, el, text } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', treeReport(), 'Bronze', treeHelp());

    const card = el.querySelector<HTMLElement>('zed-msme-nc-requirement .ncr')!;
    expect(card.querySelector('.ncr-no')!.textContent!.trim()).toBe('1.1');
    expect(card.querySelector('.ncr-name')!.textContent).toContain('Roles and responsibilities');
    expect(card.querySelector('.ncr-purpose')!.textContent).toContain('Responsibilities are communicated.');
    expect(text()).toContain('Reply to each checkpoint in the ZED MSME app');

    // Only the raised checkpoints, numbered by their place in the requirement; checkpoint 1 is not listed.
    const cps = nodes(el);
    expect(cps.map((c) => c.querySelector('.ncr-label')!.textContent!.trim())).toEqual(['Checkpoint 2', 'Checkpoint 3']);
    expect(cps.map((c) => c.querySelector('.ncr-text')!.textContent!.trim())).toEqual(['Organisation chart is approved', 'Parameter owners are named']);
    expect(card.textContent).not.toContain('Has a quality policy');
    expect(cps.map((c) => c.querySelector('.ncr-answer')!.textContent!.trim())).toEqual(['Partial', 'No']);
    expect(cps.map((c) => c.querySelector('.ncr-answer')!.getAttribute('data-v'))).toEqual(['Partial', 'No']);
    expect(cps[0].querySelector('.ncr-conf')!.textContent).toContain('Conformance');
    expect(cps.map((c) => c.querySelector('.ncr-status')!.textContent!.trim())).toEqual(['Waiting for your reply', '✓ Replied']);

    // The assessor's remark once: repeated lines dropped; the checkpoint's own, else its help's.
    expect(cps.map((c) => c.querySelector('.ncr-remark')!.textContent!.trim())).toEqual(['Chart not signed', 'No office order']);

    // How to close it: open while waiting, folded once replied.
    const how = cps.map((c) => c.querySelector<HTMLDetailsElement>('details.ncr-how')!);
    expect(how.map((d) => d.open)).toEqual([true, false]);
    expect(Array.from(how[0].querySelectorAll('li')).map((l) => l.textContent!.trim())).toEqual(['Prepare the chart', 'Get it signed']);

    // Each checkpoint's own templates, with the file type's colour and a Download.
    const tpl = (c: HTMLElement) => Array.from(c.querySelectorAll<HTMLElement>('.ncr-tpl')).map((t) => t.getAttribute('data-template'));
    expect(tpl(cps[0])).toEqual(['71', '72']);
    expect(tpl(cps[1])).toEqual(['73']);
    expect(cps[0].textContent).toContain('Suggested templates (2)');
    expect(cps[1].textContent).toContain('Suggested template');
    expect(Array.from(card.querySelectorAll('.ncr-ft')).map((f) => [f.textContent!.trim(), f.className.includes('ft-doc') || f.className.includes('ft-pdf') || f.className.includes('ft-xls')])).toEqual([['DOCX', true], ['PDF', true], ['XLSX', true]]);
    const dl = cps[1].querySelector<HTMLAnchorElement>('a.ncr-dl')!;
    expect(dl.getAttribute('href')).toBe('/api/msme/assessment/Bronze/nc-help/samples/73');
    expect(dl.getAttribute('download')).toBe('Office order.xlsx');

    // The unit's reply: photos (open larger), comment, date; else where to reply in the app.
    expect(cps[0].querySelector('.ncr-reply')).toBeNull();
    expect(cps[0].querySelector('.ncr-wait')!.textContent).toContain('No reply yet. Open the ZED MSME app → Non-conformances → Checkpoint 2 → Reply.');
    const reply = cps[1].querySelector<HTMLElement>('.ncr-reply')!;
    expect(reply.querySelector('.ncr-said')!.textContent).toContain('Office order issued');
    expect(reply.querySelector('.ncr-h')!.textContent).toContain('21 Dec 2026, 07:26 PM');
    expect(Array.from(reply.querySelectorAll('.ncr-ph img')).map((i) => i.getAttribute('src'))).toEqual([F('Bronze', 'nc1', 'Photos/Z/B/Evidences/CP1.jpg'), F('Bronze', 'nc1', 'Photos/Z/B/Evidences/CP2.jpg')]);
    expect(reply.querySelector('.ncr-ph')!.getAttribute('title')).toBe('Taken Dec 21, 2026 7:20 PM');
    reply.querySelector<HTMLButtonElement>('.ncr-ph')!.click();
    await settle(fixture);
    expect(el.querySelector('.preview-modal .modal-body img')!.getAttribute('src')).toBe(F('Bronze', 'nc1', 'Photos/Z/B/Evidences/CP1.jpg'));
    el.querySelector<HTMLButtonElement>('.preview-modal .bi-x')!.click();
    await settle(fixture);

    // The video sits under the requirement (not in a checkpoint) and plays inside the page.
    const watch = card.querySelector<HTMLButtonElement>('.ncr-tools .ncr-watch')!;
    expect(watch.textContent).toContain('Watch the video for this requirement');
    expect(card.querySelector('.ncr-node .ncr-watch')).toBeNull();
    watch.click();
    await settle(fixture);
    expect(el.querySelector('.nch-video-modal iframe')!.getAttribute('src')).toContain('https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ');

    // The old blocks are gone: separate checkpoint list, the help block, the requirement's conversation.
    expect(el.querySelector('zed-msme-nc-help, .zp-checkpoints, .zp-chat, .zp-msg')).toBeNull();
    expect(text()).not.toContain('Help to close this NC');
    expect(text()).not.toContain('Non-conformance conversation');
    expectReadOnly(el);
  });

  it('non-conformances: the list counts the checkpoints replied per parameter, with the round\'s last day', async () => {
    const r1 = treeRound();
    r1.sections = [...r1.sections, { SectionCode: '2', SectionName: 'Safety', iButton: '' }, { SectionCode: '3', SectionName: 'Quiet', iButton: '' }];
    r1.requirements = [...r1.requirements, { SectionCode: '2', RequirementCode: '4', PreviousAssessorRemarks: 'No extinguisher', MsmeComments: null, MsmeUpdatedDate: null }];
    const { fixture, el, text } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', treeReport({ rounds: [r1] }), 'Bronze', treeHelp());

    // One round: no pills.
    expect(el.querySelector('.ar-rounds')).toBeNull();
    const head = el.querySelector('.zp-round .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim();
    expect(head).toContain('NC 1 · 1 of 3 checkpoints replied');
    expect(head).toMatch(/Due 05 Jan 2099 · \d+ days left/);
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-nav-name')!.textContent!.trim())).toEqual(['Leadership', 'Safety']);
    expect(items.map((i) => i.querySelector('.ar-prog')!.textContent!.trim())).toEqual(['1 of 2', '0 of 1']);
    expect(items.map((i) => i.querySelector('.ar-prog')!.getAttribute('data-v'))).toEqual(['Partial', 'Partial']);

    // A requirement without known raised checkpoints keeps one node, on the whole requirement.
    items[1].click();
    await settle(fixture);
    const only = nodes(el);
    expect(only).toHaveLength(1);
    expect(only[0].querySelector('.ncr-label')!.textContent!.trim()).toBe('The whole requirement');
    expect(only[0].querySelector('.ncr-remark')!.textContent!.trim()).toBe('No extinguisher');
    expect(only[0].querySelector('.ncr-wait')!.textContent).toContain('No reply yet. Open the ZED MSME app → Non-conformances → Reply.');
    expect(text()).not.toContain('Watch the video');
  });

  it('non-conformances: all checkpoints replied show a green count', async () => {
    const report = treeReport();
    report.checkpointReplies = [...report.checkpointReplies!, { round: 1, sectionCode: '1', requirementCode: '1', optionCode: '02', comment: 'Chart signed', repliedOn: '2026-12-22T10:00:00', photos: [] }];
    const { el } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', report, 'Bronze', treeHelp());
    expect(el.querySelector('.zp-round .zp-nav-head')!.textContent).toContain('NC 1 · 2 of 2 checkpoints replied');
    const chip = el.querySelector('.zp-round .zp-nav-item .ar-prog')!;
    expect([chip.textContent!.trim(), chip.getAttribute('data-v')]).toEqual(['2 of 2', 'Yes']);
    expect(nodes(el).map((c) => c.getAttribute('data-replied'))).toEqual(['true', 'true']);
  });

  it('non-conformances: an earlier round shows its raised checkpoints and replies read-only; the help is on the open round only', async () => {
    const r2 = treeRound();
    r2.number = 2;
    r2.requirements = [{ ...r2.requirements[0], MsmeComments: null, MsmeUpdatedDate: null }];
    const report = treeReport({
      ncCount: 2, rounds: [treeRound(), r2],
      raisedCheckpoints: [
        { round: 1, sectionCode: '1', requirementCode: '1', optionCode: '3', answer: 'No', remarks: 'No office order' },
        { round: 2, sectionCode: '1', requirementCode: '1', optionCode: '2', answer: 'Partial', remarks: 'Chart still unsigned' },
      ],
    });
    const { fixture, el } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', report, 'Bronze', treeHelp(2));

    expect(Array.from(el.querySelectorAll('.ar-rounds .ar-round')).map((b) => b.textContent!.trim())).toEqual(['NC1', 'NC2']);
    // NC1: checkpoint 3 with its reply; no how-to, templates or video (the help is the open round's), no last day.
    let cps = nodes(el);
    expect(cps.map((c) => c.querySelector('.ncr-label')!.textContent!.trim())).toEqual(['Checkpoint 3']);
    expect(cps[0].querySelector('.ncr-said')!.textContent).toContain('Office order issued');
    expect(el.querySelector('.ncr-how, .ncr-tpl, .ncr-watch')).toBeNull();
    expect(el.querySelector('.ar-due')).toBeNull();

    tab(el, 'NC2').click();
    await settle(fixture);
    cps = nodes(el);
    expect(cps.map((c) => c.querySelector('.ncr-label')!.textContent!.trim())).toEqual(['Checkpoint 2']);
    expect(cps[0].querySelector('.ncr-remark')!.textContent!.trim()).toBe('Chart still unsigned');
    expect(cps[0].querySelector('.ncr-status')!.textContent!.trim()).toBe('Waiting for your reply');
    expect(cps[0].querySelectorAll('.ncr-tpl')).toHaveLength(2);
    expect(el.querySelector('.ncr-watch')).not.toBeNull();
    expect(el.querySelector('.ar-due')).not.toBeNull();
    expectReadOnly(el);
  });

  it('non-conformances: a requirement an older app answered as a whole shows that reply once under its checkpoints', async () => {
    const report = treeReport({ checkpointReplies: [] });
    report.rounds[0].requirements[0]['MsmeComments'] = 'Signed now';
    const { el } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', report, 'Bronze', treeHelp());
    const cps = nodes(el);
    expect(cps.map((c) => c.querySelector('.ncr-status')!.textContent!.trim())).toEqual(['✓ Replied', '✓ Replied']);
    expect(cps.map((c) => c.querySelector('.ncr-covered')!.textContent!.trim())).toEqual(['Your reply covers the whole requirement (below).', 'Your reply covers the whole requirement (below).']);
    const whole = el.querySelector<HTMLElement>('.ncr-whole')!;
    expect(whole.textContent).toContain('Your reply to the whole requirement · June 1');
    expect(whole.querySelector('.ncr-said')!.textContent).toContain('Signed now');
    expect(whole.querySelector<HTMLAnchorElement>('a.ncr-file')!.getAttribute('href')).toBe(F('Bronze', 'nc1', 'Photos/Z/B/Evidences/N1.pdf'));
  });

  it('non-conformances: Site Exterior and Product photo NCs keep their own cards in the same look', async () => {
    const report: NonConformanceReport = { certification: 'Bronze', variant: 'da', ncCount: 1, assessment: assessment(), rounds: [round(1)], saEvidencePhotos: [] };
    const { fixture, el } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', report, 'Bronze');
    const exterior = el.querySelector<HTMLElement>('zed-msme-nc-photo-item .ncr-item[data-item="site-exterior"]')!;
    expect(exterior.querySelector('.ncr-item-title')!.textContent).toContain('Site Exterior Photos');
    expect(exterior.querySelector('.ncr-remark')!.textContent).toContain('Clear photo');
    expect(exterior.querySelector('.ncr-status')!.textContent!.trim()).toBe('✓ Replied');
    expect(Array.from(exterior.querySelectorAll('.ncr-ph img')).map((i) => i.getAttribute('src')))
      .toEqual([F('Bronze', 'da', 'Photos/Z/B/SiteExteriorPhotos/X1.jpg'), F('Bronze', 'nc1', 'Photos/Z/B/SiteExteriorPhotos/R1.jpg')]);
    expect(exterior.querySelector('.ncr-reply .ncr-said')!.textContent).toContain('Board installed');
    const product = el.querySelector<HTMLElement>('.ncr-item[data-item="product"]')!;
    expect(product.querySelector('.ncr-remark')!.textContent).toContain('Label unclear (NC1)');
    expect(product.querySelector('.ncr-ph img')!.getAttribute('src')).toBe(F('Bronze', 'da', 'Photos/Z/B/BasicInfo/P9.png'));
    expect(product.querySelector('.ncr-reply .ncr-said')!.textContent).toContain('New label');
    exterior.querySelectorAll<HTMLButtonElement>('.ncr-ph')[1].click();
    await settle(fixture);
    expect(el.querySelector('.preview-modal .modal-body img')!.getAttribute('src')).toBe(F('Bronze', 'nc1', 'Photos/Z/B/SiteExteriorPhotos/R1.jpg'));
  });

  it('Silver non-conformances: the product NC shows the previous round\'s and the reply\'s photos', async () => {
    const report: NonConformanceReport = {
      certification: 'Silver', variant: 'sa', ncCount: 2, assessment: assessment('Silver'), rounds: [round(1, 'Silver'), round(2, 'Silver')], saEvidencePhotos: [],
    };
    const { fixture, el } = await open(NonConformancesPage, 'silver', '/api/msme/assessment/Silver/non-conformances', report, 'Silver');
    const srcs = () => Array.from(el.querySelectorAll('.ncr-item[data-item="product"] img')).map((i) => i.getAttribute('src'));
    expect(srcs()).toContain(F('Silver', 'nc1', 'SaPhotos/Z/S/BasicInfo/R1.jpg'));
    tab(el, 'NC2').click();
    await settle(fixture);
    expect(srcs()).toEqual([F('Silver', 'nc1', 'SaPhotos/Z/S/BasicInfo/R1.jpg'), F('Silver', 'nc2', 'SaPhotos/Z/S/BasicInfo/R2.jpg')]);
    expectReadOnly(el);
  });

  it('nc help videos: only addresses that can be played inside the page', () => {
    expect(playableVideo({ kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' })).not.toBeNull();
    expect(playableVideo({ kind: 'youtube', src: 'https://www.youtube.com/watch?v=dQw4w9WgXcQ' })).toBeNull();
    expect(playableVideo({ kind: 'file', src: 'https://cdn.example.org/v.mp4' })).not.toBeNull();
    expect(playableVideo({ kind: 'page', src: 'http://example.org/v' })).toBeNull();
    expect(playableVideo({ kind: 'page', src: 'javascript:alert(1)' })).toBeNull();
    expect(playableVideo(null)).toBeNull();
    // 2026-12-19 (security audit L-11): never a page of the portal itself, and only known players keep same-origin rights.
    expect(playableVideo({ kind: 'page', src: 'https://zed.example.in/Consultancy/x' }, 'zed.example.in')).toBeNull();
    expect(playableVideo({ kind: 'page', src: `https://${location.host}/msme/dashboard` })).toBeNull();
    expect(playableVideo({ kind: 'page', src: 'https://player.vimeo.com/video/1' }, 'zed.example.in')).not.toBeNull();
    expect(trustedPlayer({ kind: 'page', src: 'https://player.vimeo.com/video/1' })).toBe(true);
    expect(trustedPlayer({ kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' })).toBe(true);
    expect(trustedPlayer({ kind: 'page', src: 'https://videos.example.org/watch/1' })).toBe(false);
  });

  it('refresh reloads the report', async () => {
    const report: NonConformanceReport = { certification: 'Bronze', variant: 'da', ncCount: 0, assessment: assessment(), rounds: [], saEvidencePhotos: [] };
    const { fixture, el, text } = await open(NonConformancesPage, 'Bronze', '/api/msme/assessment/Bronze/non-conformances', report, 'Bronze');
    expect(text()).toContain('No non-conformance has been raised.');

    (el.querySelector('.refresh-link') as HTMLButtonElement).click();
    await settle(fixture);
    http.expectOne('/api/msme/assessment/Bronze/non-conformances').flush({ ...report, ncCount: 1, rounds: [round(1)] });
    flushHelp('Bronze');
    http.expectOne('/api/msme/certifications/Bronze').flush(unit('Bronze'));
    await settle(fixture);
    expect(text()).toContain('Policy not signed (NC1)');
  });
});
