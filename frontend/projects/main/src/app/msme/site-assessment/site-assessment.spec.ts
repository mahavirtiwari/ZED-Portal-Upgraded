import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { setAllLevels } from '../shared/levels';
import { SiteAssessmentPage } from './site-assessment';
import { SiteAssessmentData, SitePhoto, SiteRequirement, canonicalSiteAssessment } from './site-assessment.api';

const PHOTOS = '/api/msme/site-assessment/photos/';

function photo(name: string, file: string, extra: Partial<SitePhoto> = {}): SitePhoto {
  return { name, src: `${PHOTOS}mobileapi/SaPhotos/ZEDMSME000001/Silver/${file}`, createdDate: null, ncCount: 0, ...extra };
}

function requirement(code: string, extra: Partial<SiteRequirement> = {}): SiteRequirement {
  return { requirementCode: code, milestone: {}, options: [], evidences: [], photos: [], surveillancePhotos: [], bullets: null, ...extra };
}

function assessment(overrides: Partial<SiteAssessmentData> = {}): SiteAssessmentData {
  return {
    certification: 'Silver',
    kind: 'assessment',
    msme: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme Castings', EnterpriseType: 'Small', RegistrationType: 'UDYAM', PUnitName: 'Unit 1', PledgeOn: 'May 1, 2024' },
    basicInfo: { UdyogAadharNo: 'UDYAM-UP-29-0003915' },
    assessment: {
      AuditsConducted: 'Yes', DomesticCustomers: 'Tata', SaDomesticCustomers: 'Tata, Mahindra', RawMaterialImported: 'Yes',
      SaRawMaterialImported: 'No', EnergySources: 'Electricity', SaEnergySources: 'Solar', AssessorRemarks: 'Well maintained unit',
    },
    products: [{
      productName: 'Castings', exported: 'No',
      productPhoto: `${PHOTOS}mobileapi/Photos/ZEDMSME000001/Silver/BasicInfo/p1.jpg`,
      productDescriptionPhoto: `${PHOTOS}mobileapi/Photos/ZEDMSME000001/Silver/BasicInfo/d1.pdf`,
      productDescriptionKind: 'pdf', productDescriptionOpened: false,
      photos: [photo('Product on site', 'BasicInfo/41.jpg')],
    }],
    rawMaterials: [{ RawMaterialName: 'Steel', Percentage: '20', CountryName: 'Japan' }],
    siteTourPhotos: [photo('Shop floor', 'SiteTour/9.jpg'), { name: 'Unavailable', src: null, createdDate: null, ncCount: 0 }],
    surveillancePhotos: [],
    sections: [
      {
        sectionCode: '1', sectionName: 'Leadership', iButton: 'About leadership', isAssessmentExcempted: null, ncCount: 0,
        requirements: [requirement('1', {
          options: [{ optionName: 'Vision displayed', subOptions: ['In local language'] }],
          evidences: [{ evidenceName: 'Vision statement', url: `${PHOTOS}mobileapi/Photos/ZEDMSME000001/Silver/Evidences/E55.pdf` }],
          photos: [photo('Vision board', 'SiteTour/31.jpg')],
        })],
      },
      {
        sectionCode: '2', sectionName: 'Swachh Workplace', iButton: 'About 5S', isAssessmentExcempted: 'Yes', ncCount: 0,
        requirements: [requirement('1', { photos: [photo('Hidden photo', 'SiteTour/40.jpg')] })],
      },
    ],
    siteExteriorPhotos: [],
    consultancyBasicInfo: [],
    ...overrides,
  };
}

function milestone(): SiteAssessmentData {
  return assessment({
    certification: 'SilverMilestone2',
    kind: 'milestone',
    assessment: { AssessorRemarks: null },
    products: [],
    rawMaterials: [],
    siteTourPhotos: [photo('Consultant tour', 'SiteTour/7.jpg', { ncCount: 1 })],
    siteExteriorPhotos: [{ ncCount: 1, photos: [photo('Site Exterior Photo', 'Site Exterior Photo_1.jpg', { createdDate: 'May 01, 2024 02:30 PM', ncCount: 1 })] }],
    consultancyBasicInfo: [{ NcCount: 1, NumOfAccedents: '0', TurnOver: '10 Cr' }, { NcCount: 2, NumOfAccedents: '1', TurnOver: '12 Cr' }],
    sections: [{
      sectionCode: '1', sectionName: 'Leadership', iButton: 'i', isAssessmentExcempted: 'No', ncCount: 2,
      requirements: [requirement('1', {
        milestone: {
          SaConformance: 'Partially', BaselineRemarks: 'Baseline ok', EstimatedTimeInDays: '30', HActionPlanRemarks: 'Plan ok',
          Intervention: 'Needs ERP', InterventionRemarks: 'Tech ok', IsProposedActivityCompleted: 'Yes', ProgressReviewRemarks: 'Done',
        },
        bullets: { baselineDiagnostic: ['Gap one'], handholdingActionPlan: ['Plan one'], technologyIntervention: ['ERP'] },
        photos: [
          photo('Baseline', 'BaselineDiagnosticStudy/8.jpg', { ncCount: 1, createdDate: 'May 02, 2024 10:00 AM' }),
          photo('Review', 'ProgressReview/9.jpg', { ncCount: 2 }),
        ],
      })],
    }],
  });
}

describe('SiteAssessmentPage', () => {
  let fixture: ComponentFixture<SiteAssessmentPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function open(route: string, data: SiteAssessmentData, expectedUrl: string) {
    fixture.componentRef.setInput('certification', route);
    await settle();
    http.expectOne(expectedUrl).flush(data);
    await settle();
  }

  /** Visible text with a space between elements (textContent runs cells together). */
  const text = () => {
    const parts: string[] = [];
    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) parts.push(walker.currentNode.textContent!);
    return parts.join(' ').replace(/\s+/g, ' ');
  };
  const buttons = (label: string) => Array.from(el.querySelectorAll<HTMLElement>('button, a, input[type=button]')).filter((b) => (b.textContent!.trim() || (b as HTMLInputElement).value) === label);
  async function tab(label: string) {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => b.textContent!.trim() === label)!.click();
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SiteAssessmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(SiteAssessmentPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  afterEach(() => http.verify());

  it('knows the certification types the page opens with', () => {
    expect(canonicalSiteAssessment('goldmilestone3')).toBe('GoldMilestone3');
    expect(canonicalSiteAssessment('SILVERSURVEILLANCE')).toBe('SilverSurveillance');
    // 2026-12-18 (the user: "whatever admin login said"): any level's own visit opens; the server answers by the case's flow.
    expect(canonicalSiteAssessment('Bronze')).toBe('Bronze');
    // A surveillance visit stays a site level's.
    expect(canonicalSiteAssessment('BronzeSurveillance')).toBeNull();
    setAllLevels([{ code: 'Bronze', name: 'Bronze', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 10 }]);
    try {
      expect(canonicalSiteAssessment('bronze')).toBe('Bronze');
    } finally {
      setAllLevels(null);
    }
    expect(canonicalSiteAssessment('../Silver')).toBeNull();
  });

  it('loads the canonical spelling and shows the unit summary and Basic Info tab', async () => {
    await open('silver', assessment(), '/api/msme/site-assessment/Silver');

    expect(text()).toContain('Acme Castings');
    expect(text()).toContain('UDYAM-UP-29-0003915');
    expect(el.querySelector('zed-unit-facts')).toBeTruthy();
    expect(text()).toContain('Site assessment information');
    expect(el.querySelector('.step-num')).toBeNull();   // 2026-11-14: the shared header, no step number
    expect(Array.from(el.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).toEqual(['Basic Info', 'Site Tour', 'Parameters']);

    expect(text()).toContain('Whether 3rd Party Financial Audits are conducted? Yes');
    expect(text()).toContain('1. Castings Exported: No');
    expect(text()).toContain('Key Domestic Customers DA Tata Site Assessment Tata, Mahindra');
    expect(text()).toContain('Energy Source(s) Used DA Electricity Site Assessment Solar');
    expect(text()).toContain('Steel 20 Japan');

    const description = buttons('View').find((b) => b.tagName === 'A')!;
    expect(description.getAttribute('href')).toBe(`${PHOTOS}mobileapi/Photos/ZEDMSME000001/Silver/BasicInfo/d1.pdf`);
    expect(description.getAttribute('target')).toBe('_blank');
  });

  it('hides the raw material list unless raw material is imported', async () => {
    await open('Gold', assessment({ certification: 'Gold', assessment: { RawMaterialImported: 'No' } }), '/api/msme/site-assessment/Gold');
    expect(text()).not.toContain('Raw Material Name');
  });

  it('shows site tour photos and the surveillance block only when there are surveillance photos', async () => {
    await open('Silver', assessment(), '/api/msme/site-assessment/Silver');
    await tab('Site Tour');

    expect(text()).toContain('SITE TOUR PHOTOS');
    expect(text()).not.toContain('SURVEILLANCE SITE TOUR PHOTOS');
    expect(el.querySelector<HTMLImageElement>('.evidence-img img')!.getAttribute('src')).toBe(`${PHOTOS}mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg`);
    expect(el.querySelectorAll('.evidence-img img').length).toBe(1);
    expect(text()).toContain('Unavailable');

    fixture.componentRef.setInput('certification', 'SilverSurveillance');
    await settle();
    http.expectOne('/api/msme/site-assessment/SilverSurveillance').flush(assessment({ surveillancePhotos: [photo('Surveillance tour', 'SiteTour/5.jpg')] }));
    await settle();
    await tab('Site Tour');
    expect(text()).toContain('SURVEILLANCE SITE TOUR PHOTOS');
    expect(text()).toContain('Surveillance tour');
  });

  it('lists parameters with DA evidence links and SA evidence previews', async () => {
    await open('Silver', assessment(), '/api/msme/site-assessment/Silver');
    await tab('Parameters');

    // The parameter list (no conformance in the unit's report: names and counts only) and the first parameter.
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-nav-name')!.textContent!.trim())).toEqual(['Leadership', 'Swachh Workplace']);
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['1 requirements', 'Exempted']);
    expect(items[1].querySelector('.zp-chip')!.textContent!.trim()).toBe('Exempt');
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Leadership');
    expect(el.querySelector('.tooltiptext')!.textContent).toBe('About leadership');
    expect(el.querySelector('.zp-code')!.textContent).toBe('1.1');
    expect(text()).toContain('Vision displayed In local language');
    expect(text()).toContain('Well maintained unit');

    const evidence = Array.from(el.querySelectorAll<HTMLAnchorElement>('.zp-evidences a'));
    expect(evidence.map((a) => a.getAttribute('href'))).toEqual([`${PHOTOS}mobileapi/Photos/ZEDMSME000001/Silver/Evidences/E55.pdf`]);
    expect(text()).toContain('Vision board');

    el.querySelector<HTMLButtonElement>('.zp-site-photos button')!.click();
    await settle();
    expect(el.querySelector<HTMLImageElement>('.modal .sa-preview img')!.getAttribute('src')).toBe(`${PHOTOS}mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/31.jpg`);
    el.querySelector<HTMLInputElement>('.modal-footer input')!.click();
    await settle();
    expect(el.querySelector('.modal')).toBeNull();

    el.querySelector<HTMLButtonElement>('.zp-site-photos button')!.click();
    await settle();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    expect(el.querySelector('.modal')).toBeNull();

    // Selecting the exempted parameter: its note, and no SA evidences.
    el.querySelectorAll<HTMLButtonElement>('.zp-nav-item')[1].click();
    await settle();
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Swachh Workplace');
    expect(text()).toContain('Exempted from assessment: Yes');
    expect(text()).not.toContain('Hidden photo');
    expect(el.querySelector('.zp-site-photos')).toBeNull();
    expect(text()).not.toContain('Vision displayed In local language');
  });

  it('numbers a parameter by the number it is shown as, else its code (2026-12-03)', async () => {
    // The sector-specific Leadership parameter coded 26 is shown as 1 (the server sends it first); its requirements 1.1, 1.2.
    const data = assessment();
    data.sections[0] = { ...data.sections[0], sectionCode: '26', shownAs: '1', requirements: [requirement('1'), requirement('2')] };
    await open('Silver', data, '/api/msme/site-assessment/Silver');
    await tab('Parameters');
    expect(Array.from(el.querySelectorAll('.zp-nav-item .zp-num')).map((n) => n.textContent!.trim())).toEqual(['1', '2']);
    expect(Array.from(el.querySelectorAll('.zp-code')).map((c) => c.textContent!.trim())).toEqual(['1.1', '1.2']);
    expect(text()).not.toContain('26.1');
  });

  it('has no assessor or agency controls and only links photos through the API', async () => {
    await open('Silver', assessment(), '/api/msme/site-assessment/Silver');
    for (const t of ['Basic Info', 'Site Tour', 'Parameters']) {
      await tab(t);
      for (const label of ['Validate', 'Edit Remarks', 'Final Submit', 'EDIT', 'UPDATE']) expect(buttons(label)).toEqual([]);
      expect(el.querySelectorAll('textarea, input:not([readonly]):not([disabled]):not([type=button])').length).toBe(0);
      for (const img of Array.from(el.querySelectorAll('img'))) {
        expect(img.getAttribute('src')!).toMatch(/^(\/api\/msme\/site-assessment\/photos\/|\/Images\/)/);
      }
    }
  });

  it('shows the handholding milestone pages', async () => {
    await open('SilverMilestone2', milestone(), '/api/msme/site-assessment/SilverMilestone2');

    expect(text()).toContain('Handholding support');
    expect(el.querySelector('.step-num')).toBeNull();
    expect(Array.from(el.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).toEqual(['Basic Information', 'Site Tour', 'Parameters']);

    // 2026-12-18 (the user: "make it similar to the logins design"): the staff milestone page's header card, white tab bar
    // and Basic Information (sections in a left panel, the chosen one with a Milestone 1 / 2 / 3 / Compare switch).
    expect(el.querySelector('zed-case-header')).toBeTruthy();
    expect(el.querySelector('zed-unit-facts')).toBeNull();
    expect(el.querySelector('.nav-tabs.uv-tabs')).toBeTruthy();
    expect(el.querySelector('[data-chip="result"]')!.textContent!.trim()).toBe('Silver milestone 2');
    expect(el.querySelector('zed-milestone-basic-info .bi-left')).toBeTruthy();
    expect(el.querySelector('.bi-li.on')!.getAttribute('data-bi-section')).toBe('photos');
    expect(el.querySelectorAll('[data-bi-photo-tiles] img').length).toBe(1);
    expect(text()).toContain('Occupational (Workplace) Safety');
    expect(text()).toContain('Financial Performance (Previous Financial Year)');
    // A section with two milestones opens on Compare, with the change since the first.
    const money = Array.from(el.querySelectorAll<HTMLButtonElement>('.bi-li')).find((b) => b.textContent!.includes('Financial Performance'))!;
    money.click();
    await settle();
    expect(el.querySelector('[data-bi-view="compare"]')!.classList).toContain('on');
    const turnover = Array.from(el.querySelectorAll('.info-table tbody tr')).find((r) => r.querySelector('th')?.textContent!.trim() === 'Turnover')!;
    expect(Array.from(turnover.querySelectorAll('td[data-field]')).map((c) => c.textContent!.trim())).toEqual(['10 Cr', '12 Cr']);
    expect(el.querySelectorAll('zed-milestone-basic-info input').length).toBe(0);

    await tab('Site Tour');
    expect(text()).toContain('Site tour pictures');
    // The staff page's site tour (no Admin section for the unit: one list of the pictures).
    expect(el.querySelector('zed-milestone-site-tour')).toBeTruthy();
    expect(el.querySelectorAll('zed-milestone-site-tour img').length).toBeGreaterThan(0);

    await tab('Parameters');
    // Milestones: the parameter list shows the basic diagnostic conformance as status.
    expect(el.querySelector('.zp-nav-item .zp-chip')!.textContent!.trim()).toBe('Partial');
    expect(el.querySelector('.zp-nav-item .zp-nav-meta')!.textContent!.trim()).toBe('0 of 1 requirements');
    expect(el.querySelector('.zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters · 0 of 1 complete');
    expect(el.querySelector('.zp-req .zp-req-status')!.textContent!.trim()).toBe('Partial');
    expect(text()).toContain('Milestone 1 : Baseline Diagnostic Study');
    expect(text()).toContain('Conformance Partially');
    expect(text()).toContain('GAPS IDENTIFIED Gap one');
    expect(text()).toContain('PLANNED ACTIVITIES Plan one');
    expect(text()).toContain('ESTIMATED TIME (IN DAYS) 30');
    expect(text()).toContain('SUGGESTED TENCHNOLOGY INTERVENTION ERP');
    expect(text()).toContain('RATIONALE FOR TENCHNOLOGY INTERVENTION Needs ERP');
    expect(text()).toContain('Generated at May 02, 2024 10:00 AM');
    expect(text()).toContain('Milestone 2 : Implementation & Progress Review 1');
    expect(text()).toContain('Is Proposed Activity Completed Yes');
    expect(text()).toContain('Done');
    expect(text()).not.toContain('Milestone 3 : Implementation & Progress Review 2');
  });

  it('rejects an unknown certification without calling the API', async () => {
    fixture.componentRef.setInput('certification', 'Platinum');
    await settle();
    expect(text()).toContain('Invalid certification.');
    http.expectNone((r) => r.url.startsWith('/api/msme/site-assessment'));
  });

  it('shows the API message when there is no assessment yet', async () => {
    fixture.componentRef.setInput('certification', 'Gold');
    await settle();
    http.expectOne('/api/msme/site-assessment/Gold').flush(
      { title: 'No site assessment details are available for this certification yet.', status: 404 },
      { status: 404, statusText: 'Not Found' },
    );
    await settle();
    expect(text()).toContain('No site assessment details are available for this certification yet.');
    expect(el.querySelector('.nav-tabs')).toBeNull();
  });
});
