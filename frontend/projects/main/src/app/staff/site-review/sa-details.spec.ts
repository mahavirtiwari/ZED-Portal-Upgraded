import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { By } from '@angular/platform-browser';
import { AuthService } from '@zed/shared';
import { QualityObservationsPanel } from '../quality/quality-observations-panel';
import { QoUnitView } from '../quality/quality.api';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { NO_REVIEW } from '../monitoring/review.api';
import { setAllLevels } from '../../msme/shared/levels';
import { SaDetailsPage } from './sa-details';
import { flushBasicInfo } from '../case-overview/basic-compare.testing';
import { SaDetails, SaOriginal } from './site-review.api';
import { Checkpoint } from '../assessment/checkpoint-dialog';
import { RemoteDetails } from '../remote/remote.api';
import { ToastService } from '../toast';

const API = '/api/staff/site-review/ZEDMSME000001/Silver';
const FILES = API + '/files/';
const REVIEW = '/api/staff/monitoring/review/ZEDMSME000001/Silver';

function photo(url: string | null, name = 'Photo') {
  return { id: 1, name, url, createdDate: 'May 01, 2024', isVerified: null, assessorRemarks: null };
}

function details(overrides: Partial<SaDetails> = {}): SaDetails {
  return {
    zedId: 'ZEDMSME000001',
    certification: 'Silver',
    role: 'Agency',
    msme: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit 1', CertificationStatus: 15, NcCount: 1, AgencyName: 'Agency SV', CertificationBodyUserId: 'AGENCYSV', SaAssessorRemarks: 'All good' },
    location: { Latitude: '28.6', Longitude: '77.2', SaLatitude: '28.7', SaLongitude: '77.3' },
    daSelfies: [],
    daSiteExterior: [photo(FILES + 'mobileapi/Photos/ZEDMSME000001/Silver/SiteExteriorPhotos/777.jpg')],
    saSelfies: [],
    saSiteExterior: [photo(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg', 'Site Exterior Photo')],
    products: [{ id: 21, source: 'da', productName: 'Bolt', exported: 'No', photoUrl: null, descriptionUrl: null, descriptionKind: null, isVerified: 'Yes', assessorRemarks: 'ok', isSaVerified: 'Yes', saAssessorRemarks: 'fine', photos: [photo(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/6.jpg')] }],
    rawMaterials: [],
    sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No', OfiComments: 'Improve docs' }],
    requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', SaConformance: 'Yes', SaAssessorRemarks: 'Seen on site', Photos: [] }],
    options: [{ SectionCode: '1', RequirementCode: '2', OptionCode: '1', OptionName: 'Has a quality policy' }],
    subOptions: [],
    evidences: [],
    evidencePhotos: [],
    siteTour: [photo(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg', 'Shop floor'), photo(null, 'Foreign')],
    openMeeting: { id: 71, comments: 'Opening done', photos: [], participants: [{ Name: 'Owner', Designation: 'MD' }] },
    closeMeeting: null,
    attendance: [],
    consultants: [],
    ncRounds: [{ ncCount: 1, products: [], oldProducts: [], sections: [], requirements: [], options: [], subOptions: [], evidences: [], photos: [], commentsId: 81, assessorComments: 'NC comments' }],
    permissions: { review: { editRemarks: true, finalSubmit: true, sendBack: true, reject: false, any: true }, canWithdrawExemption: false, assessorOnCurrentPortal: false },
    ...overrides,
  };
}

describe('SaDetailsPage', () => {
  let fixture: ComponentFixture<SaDetailsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function button(label: string): HTMLInputElement | HTMLButtonElement | undefined {
    return Array.from(el.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input[type=button], button')).find(
      (b) => (b instanceof HTMLInputElement ? b.value : b.textContent?.trim()) === label,
    );
  }

  function tab(label: string) {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => b.textContent?.trim() === label)!.click();
  }

  async function open(data: SaDetails, certification = 'silver') {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', certification);
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
    http.expectOne(API).flush(data);
    await settle();
    flushBasicInfo(http);
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SaDetailsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(SaDetailsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  // 2026-11-22: the summary's same-PAN count asks for the units of the PAN (answered here when a test does not).
  afterEach(() => {
    for (const r of http.match((q) => q.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    flushBasicInfo(http);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
  });

  // 2026-12-15 (the user, approved design): Observations in the header before Back and Refresh, as on the handholding page;
  // nothing of it left under the tabs.
  it('puts the Observations button in the header, before Back and Refresh, with the open count (2026-12-15)', async () => {
    await open(details());
    expect(el.querySelector('zed-qo-button')).toBeNull();
    const panel = fixture.debugElement.query(By.directive(QualityObservationsPanel)).componentInstance as QualityObservationsPanel;
    const view = (panel as unknown as { view: { set(v: QoUnitView): void } }).view;
    view.set({ canRaise: true, canRespond: false, canClose: false, reasons: [], items: [{ status: 'Open' }, { status: 'Closed' }] as unknown as QoUnitView['items'] });
    await settle();
    const qo = el.querySelector('zed-case-header zed-qo-button')!;
    expect(qo).not.toBeNull();
    expect(qo.querySelector('.qob-n')!.textContent!.trim()).toBe('1');
    const actions = [...el.querySelectorAll('zed-case-header button')].map((b) => b.textContent!.replace(/\s+/g, ' ').trim());
    expect(actions.slice(0, 3)).toEqual(['Observations 1', 'Back', 'Refresh']);
    expect(el.querySelector('.zed-tabs zed-qo-button, .uv-tabs .uv-qo')).toBeNull();
    view.set({ canRaise: true, canRespond: false, canClose: false, reasons: [], items: [] });
    await settle();
    expect(qo.querySelector('.qob-n')).toBeNull();
    qo.querySelector<HTMLButtonElement>('[data-qo-open]')!.click();
    await settle();
    expect(panel.open()).toBe(true);
  });

  // 2026-12-15 (the user: "keep this in closing meeting only with better design").
  it('shows the submission confirmations only on the Closing Meeting tab (2026-12-15)', async () => {
    await open(details());
    for (const label of ['Assessment Overview', 'Assessment Plan', 'Opening Meeting', 'Parameters']) {
      tab(label);
      await settle();
      expect(el.querySelector('zed-checklist-records'), label).toBeNull();
    }
    tab('Closing Meeting');
    await settle();
    expect(el.querySelector('[data-meeting="close"]')).not.toBeNull();
    expect(el.querySelector('zed-checklist-records')).not.toBeNull();
  });

  // 2026-12-11 (the user: "ESG section is also missing. The data captured during DA should be visible here").
  it('shows the desktop assessment\'s ESG and Social / OHS answers in the ESG compliance tab, read only', async () => {
    await open(details({ esgCheckList: [
      { Code: 'E1', Question: 'Is there a waste policy?', Answer: 'Yes', CheckListType: 'ESG' },
      { Code: 'S1', Question: 'Are workers given safety gear?', Answer: 'No', CheckListType: 'SOCIAL/OHS' },
    ] }));
    tab('ESG compliance');
    await settle();
    const pane = el.querySelector('[data-esg-tab]')!;
    expect(pane.querySelector('zed-esg-checklists')).not.toBeNull();
    expect(pane.textContent).toContain('Is there a waste policy?');
    expect(pane.textContent).toContain('Are workers given safety gear?');
    expect(pane.querySelector('input, textarea, select')).toBeNull();
    // 2026-12-16 (the user: "remove highlighted"): no filter chips.
    expect(pane.querySelector('.ze-chips')).toBeNull();
    fixture.destroy();
    fixture = TestBed.createComponent(SaDetailsPage);
    el = fixture.nativeElement;
    await open(details());
    tab('ESG compliance');
    await settle();
    expect(el.querySelector('[data-esg-tab]')!.textContent).toContain('No ESG answers were captured in the desktop assessment.');
  });

  it('shows the overview, the tabs of the old page and only authorised photo addresses', async () => {
    await open(details());
    const text = el.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('Agency SV');
    expect(text).toContain('AGENCYSV');
    expect(Array.from(el.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).toEqual([
      'Assessment Overview', 'Assessment Plan', 'Attendance', 'Opening Meeting', 'Basic Information', 'ESG compliance', 'Site Tour', 'Parameters', 'Closing Meeting', 'NC rounds',
    ]);
    tab('Site Tour');
    await settle();
    const images = Array.from(el.querySelectorAll<HTMLImageElement>('.tab-pane img'));
    expect(images.map((i) => i.getAttribute('src'))).toEqual([FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg']);
  });

  it('names the remote assessor and dates of a remote case, without a site location (2026-12-05, agency audit)', async () => {
    await open(details({ msme: { ...details().msme, ModeOfAssessment: 'Remote Assessment', SiteAssessorId: 'AS1', SiteAssessorName: 'Asha', AssessmentDate: '10 Nov 2026' } }));
    const text = el.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('Remote assessor');
    expect(text).toContain('Remote assessment date');
    expect(text).not.toContain('Site assessment location');
    expect(text).not.toContain('Site assessor Asha');
  });

  // 2026-11-30 (the owner, option A): an onsite assessment's site tour by Admin section, in order, then "Other photos".
  it('groups the site tour of an onsite assessment by section', async () => {
    const p = (id: number, name: string) => ({ ...photo(FILES + `mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/${id}.jpg`, name), id });
    await open(details({
      siteTour: [p(1, '2. Raw Material Inward & Store - 3'), p(2, '1. Unit Entrance & Signage - Gate'), p(3, 'Old photo')],
      siteTourSections: [
        { id: 'entrance', number: 1, title: 'Unit Entrance & Signage', min: 1, max: 2, photoIds: [2] },
        { id: 'inward', number: 2, title: 'Raw Material Inward & Store', min: 2, max: 3, photoIds: [1] },
        { id: 'lab', number: 3, title: 'Quality Lab', min: 1, max: 2, photoIds: [] },
      ],
    }));
    tab('Site Tour');
    await settle();
    const cards = [...el.querySelectorAll('.st-sec')];
    expect(cards.map((c) => c.querySelector('.st-title')!.textContent!.trim())).toEqual(['Unit Entrance & Signage', 'Raw Material Inward & Store', 'Quality Lab', 'Other photos']);
    expect(cards[0].querySelector('.st-r')!.textContent!.trim()).toBe('Gate');
    // 2026-12-16 (the user: "Remove the highlighted part"): no "N of min M" chip on the section head.
    expect(el.querySelector('.st-count')).toBeNull();
    expect(cards[2].querySelector('.st-empty')).not.toBeNull();
    expect(cards[3].querySelector('.st-r')!.textContent!.trim()).toBe('Old photo');
    expect(el.querySelector('.st-sec .st-del')).toBeNull();
    // 2026-12-11 (approved design v3): where and when each photo was taken is on the picture.
    expect(cards[0].querySelector('.st-ph [data-geo]')).not.toBeNull();

    // The section list: each section with the number of photos taken (2026-12-16: no minimum); choosing one shows that section alone.
    const items = [...el.querySelectorAll<HTMLButtonElement>('.st-si')];
    expect(items.map((c) => [...c.children].map((x) => x.textContent!.trim()).join(' ').trim())).toEqual(['All sections 3', '1 Unit Entrance & Signage 1', '2 Raw Material Inward & Store 1', '3 Quality Lab 0', '· Other photos 1']);
    expect(items[2].classList).not.toContain('short');
    el.querySelector<HTMLButtonElement>('[data-tour-chip="lab"]')!.click();
    await settle();
    expect([...el.querySelectorAll('.st-sec .st-title')].map((x) => x.textContent!.trim())).toEqual(['Quality Lab']);
    items[0].click();
    await settle();
    expect(el.querySelectorAll('.st-sec').length).toBe(4);
  });

  it('opens with the header card (chips, the site stage as a centred status line), the two summary cards and the NC rounds (2026-12-02)', async () => {
    await open(details({ msme: { ...details().msme, BasicInfoStatus: '01 Nov 2026', DesktopVerificationCompleted: '03 Nov 2026', AssessmentDate: '10 Nov 2026',
      CertificationStatus: 16, NcCount: 1, Nc1Raised: '11 Nov 2026', Nc1Submitted: '12 Nov 2026', CompletedOn: '14 Nov 2026', IsCertified: true, PlantAddress: 'Plot 4',
      SaSubmittedOn: 'November 10, 2026 05:40 PM', NcClosed: '13 Nov 2026', GetCertified: '14 Nov 2026' } }));
    expect(el.querySelector('zed-case-header h2 > span')!.textContent!.trim()).toBe('Unit 1');
    expect(el.querySelector('zed-case-header .zc-crumb .zc-lvl')!.textContent!.trim()).toBe('Silver');
    expect(el.querySelector('zed-case-header [data-chip="result"]')!.textContent!.trim()).toBe('Certified');
    expect(el.querySelector('zed-step-tracker, zed-page-head')).toBeNull();
    // 2026-12-06 (approved design): the facts strip in the header; the stages as the overview's timeline.
    // 2026-12-11 (the user): no facts strip and no status line in the header on main; the Assessment card has them.
    expect(el.querySelector('zed-case-header .zc-facts')).toBeNull();
    expect(el.querySelector('zed-case-header .zc-status')).toBeNull();
    const steps = Array.from(el.querySelectorAll('zed-case-summary .zc-tl li'));
    expect(steps.map((s) => s.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Documents submitted', 'Desktop verified', 'Site visit', 'NCs closed', 'Certified']);
    expect(steps.every((s) => s.classList.contains('zc-tl-done'))).toBe(true);
    const value = (key: string) => el.querySelector(`[data-cell="${key}"]`)!.textContent!.replace(/\s+/g, ' ').trim();
    expect(el.querySelector('[data-cell="agency"] zed-person-link')!.textContent!.trim()).toBe('Agency SV');
    expect(value('address')).toContain('Plot 4');
    // 2026-12-16: "Site assessment completed" is the day the site lead closed the NCs.
    expect(value('completed')).toBe('13 Nov 2026');
    expect(el.querySelector('[data-cell="same-pan"] zed-same-pan-count')).not.toBeNull();
    expect(el.querySelector('.locations')).toBeNull();
    // 2026-12-11 (the user, approved design): one card per mode, each with its result in the head and its own map (latitude and
    // longitude on it); the site map says how far it is from the unit location; no separate Location card, no Mode row.
    expect([...el.querySelectorAll('zed-case-summary [data-card] .zc-card-title')].map((x) => x.textContent!.trim()))
      .toEqual(['Unit', 'Desktop assessment', 'Onsite assessment', 'Timeline']);
    expect(el.querySelector('[data-card="location"]')).toBeNull();
    expect(el.querySelector('[data-cell="mode"]')).toBeNull();
    expect(el.querySelector('[data-card="desktop"] [data-badge]')!.textContent!.trim()).toBe('Verified');
    expect(el.querySelector('[data-card="site"] [data-badge]')!.textContent!.trim()).toBe('Certified');
    expect(el.querySelector('[data-card="desktop"] [data-cell="agency"]')).not.toBeNull();
    expect(el.querySelector('[data-card="site"] [data-cell="sa-date"]')).not.toBeNull();
    const maps = [...el.querySelectorAll('[data-place]')];
    expect(maps.length).toBe(2);
    expect(maps.every((m) => !!m.querySelector('iframe') && /\d+(\.\d+)?, \d+(\.\d+)?/.test(m.querySelector('[data-latlng] span')!.textContent!))).toBe(true);
    expect(el.querySelector('[data-card="site"] [data-distance]')!.textContent).toContain('from the unit location');
    // 2026-12-16 (the user, approved design): the card's rows are its timeline, in order (this user sees no assessor row); no
    // distance row (the map says it).
    expect([...el.querySelectorAll('[data-card="site"] [data-cell]')].map((c) => c.getAttribute('data-cell')))
      .toEqual(['sa-date', 'open-meeting', 'close-meeting', 'sa-submitted', 'nc1-raised', 'nc1-replied', 'completed', 'certificate']);
    expect(el.querySelector('[data-card="site"]')!.textContent).toContain('Site assessment scheduled on');
    expect(el.querySelector('[data-card="site"]')!.textContent).not.toContain('Distance from the unit location');
    expect(value('sa-submitted')).toContain('10 Nov 2026, 05:40 PM');
    expect(value('nc1-raised')).toContain('11 Nov 2026');
    expect(value('nc1-replied')).toContain('12 Nov 2026');
    expect(value('certificate')).toContain('14 Nov 2026');
    expect(el.querySelector('[data-cell="nc2-raised"]')).toBeNull();
    expect(el.querySelector('[data-cell="distance"]')).toBeNull();
    // 2026-12-16 (the user: "Remove this from bottom"): no Non-conformances card on the overview.
    expect(el.querySelector('[data-nc-card]')).toBeNull();
  });

  it('shows the Basic information as the App Forms questions, desktop and site side by side, without the selfies (2026-12-02)', async () => {
    await open(details({
      msme: { ...details().msme, BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', DomesticCustomers: 'Tata', SaDomesticCustomers: 'Tata Motors',
        AuditsConducted: 'Yes', SaAuditsConducted: 'yes', IsSaVerified: 'Yes' },
      daSelfies: [photo(FILES + 'mobileapi/Photos/ZEDMSME000001/Silver/Selfie/s.jpg')],
      products: [...details().products, { id: null, source: 'sa', productName: 'Nut', exported: 'No', photoUrl: null, descriptionUrl: null, descriptionKind: null,
        isVerified: null, assessorRemarks: null, isSaVerified: null, saAssessorRemarks: null, photos: [] }],
    }));
    tab('Basic Information');
    await settle();
    const card = el.querySelector('zed-basic-compare')!;
    expect([...card.querySelectorAll('.zb-side')].slice(0, 2).map((h) => h.textContent!.trim())).toEqual(['Desktop (DA) · ZED MSME app', 'Site (SA) · ZED SA app']);
    expect(card.querySelector('.zb-row .zb-qlabel')!.textContent!.trim()).toBe('Site Exterior Photos (max. 2 photos)');
    expect(el.textContent).not.toContain('Msme Representative Selfie');
    expect(el.querySelector('img[src$="Selfie/s.jpg"]')).toBeNull();
    expect(el.querySelector('.tab-pane zed-same-pan')).toBeNull();
    // 2026-12-03 (the user): no "Differs" badge.
    expect(el.querySelector('[data-differs]')).toBeNull();
    expect([...el.querySelectorAll('[data-q="productDetailsList"] .zb-sa tbody b')].map((b) => b.textContent!.trim())).toEqual(['Bolt', 'Nut']);
    expect(el.querySelector('[data-q="productDetailsList"] .zb-sa img')!.getAttribute('src')).toBe(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/6.jpg');
    // The site exterior photos and their site verdict and remarks, with Edit Remarks as before.
    expect(el.querySelector('[data-q="siteExteriorPhotos"] .zb-sa img')!.getAttribute('src')).toBe(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg');
    expect(el.querySelector('[data-q="siteExteriorPhotos"] .zb-sa')!.textContent).toContain('All good');
    expect(el.querySelector('[data-q="siteExteriorPhotos"] .zb-sa input[value="Edit Remarks"]')).not.toBeNull();
    // 2026-12-16 (the user: "remove the highlighted part"): no submitted / site dates line above the list.
    expect(el.querySelector('[data-basic-when]')).toBeNull();
    // 2026-12-03: no All / Differences filter.
    expect(el.querySelector('[data-filter="differs"]')).toBeNull();
    expect(el.querySelector('.bi-chips')).toBeNull();
    // The agency's check of the site assessor's "Validation required" answers stays under the questions.
    for (const r of http.match((q) => q.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('lists only the products captured at site, with each photo\'s latitude and longitude on it (2026-12-11)', async () => {
    const shot = (url: string, lat: string | null, lng: string | null) => ({ ...photo(url), latitude: lat, longitude: lng });
    await open(details({
      msme: { ...details().msme, BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', IsSaVerified: 'No' },
      location: { Latitude: '21.2131', Longitude: '72.8506' },
      saSiteExterior: [{ ...shot(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg', '21.2131', '72.8506'), notConfirmed: true }],
      products: [
        { id: 21, source: 'da', productName: 'Bottle', exported: 'Yes', photoUrl: FILES + 'p.jpg', descriptionUrl: null, descriptionKind: null, isVerified: 'Yes', assessorRemarks: 'ok',
          isSaVerified: null, saAssessorRemarks: null, photos: [] },
        { id: null, source: 'sa', productName: 'Dggg', exported: 'Yes', photoUrl: null, descriptionUrl: null, descriptionKind: null, isVerified: null, assessorRemarks: null,
          isSaVerified: null, saAssessorRemarks: null, photos: [shot(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/9.jpg', '21.2200', '72.8506')] },
      ],
    }));
    tab('Basic Information');
    await settle();
    const q = (k: string) => (k === 'productDetailsList' ? el.querySelector('[data-group="products"]') : el.querySelector(`[data-q="${k}"]`))!;
    expect([...q('productDetailsList').querySelectorAll('.zb-da tbody td:nth-child(2) > b')].map((b) => b.textContent!.trim())).toEqual(['Bottle']);
    expect([...q('productDetailsList').querySelectorAll('.zb-sa [data-products="sa"] tbody td:nth-child(2) > b')].map((b) => b.textContent!.trim())).toEqual(['Dggg']);
    // 2026-12-16 (approved Option 2): one block per side, its head naming the side; numbered rows; no caption over the table.
    expect([...q('productDetailsList').querySelectorAll('[data-side-block] .zb-blk-h')].map((c) => c.textContent!.trim()))
      .toEqual(['Desktop (DA) · ZED MSME app', 'Site (SA) · ZED SA app']);
    expect(q('productDetailsList').querySelector('[data-products-caption]')).toBeNull();
    expect(q('productDetailsList').querySelector('.zb-sa tbody td.zb-pno')!.textContent!.trim()).toBe('1');
    // The site photo: its latitude and longitude on it, and how far from the unit (about 770 m, amber).
    const geo = q('productDetailsList').querySelector('.zb-sa [data-geo]')!;
    expect(geo.textContent!.replace(/\s+/g, ' ')).toContain('21.2200, 72.8506');
    expect(geo.querySelector('.zb-far')).not.toBeNull();
    // The unit's desktop photo has no location; a missing label photo is a "No photo" box.
    expect(q('productDetailsList').querySelector('.zb-da [data-geo-none]')!.textContent!.trim()).toBe('Location not recorded');
    expect(q('productDetailsList').querySelector('.zb-sa .zb-nophoto')!.textContent!.trim()).toBe('No photo');
    const ext = q('siteExteriorPhotos').querySelector('.zb-sa [data-geo]')!;
    // 2026-12-30: the outside picture the app could not confirm as real is marked; the others are not.
    expect(ext.querySelector('[data-photo-unconfirmed]')!.textContent).toBe('Not confirmed as real');
    expect(el.querySelectorAll('[data-photo-unconfirmed]').length).toBe(1);
    expect(ext.querySelector('b')!.textContent!.trim()).toBe('21.2131, 72.8506');
    expect(ext.querySelector('span:not([data-photo-unconfirmed])')!.textContent!.trim()).toBe('0 m from the unit');
    // 2026-12-21: no site check under a desktop row; the declared product not photographed at site is listed in the Site view,
    // not checked yet, without Validate for a read-only role. The product captured at site is not in that list.
    expect(q('productDetailsList').querySelector('.zb-da [data-site-check]')).toBeNull();
    const un = q('productDetailsList').querySelector('.zb-sa [data-unphotographed]')!;
    expect([...un.querySelectorAll('tbody b')].map((b) => b.textContent!.trim())).toEqual(['Bottle']);
    expect(un.querySelector('[data-site-check]')!.textContent).toContain('Not checked at site yet');
    expect(q('productDetailsList').querySelector('.sa-validate-product')).toBeNull();
    for (const r of http.match((x) => x.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('puts the site description file in its own column and opens a PDF as a link (2026-12-15)', async () => {
    const shot = (url: string, pdf = false) => ({ ...photo(url), latitude: '21.2131', longitude: '72.8506', pdf });
    await open(details({
      msme: { ...details().msme, BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', IsSaVerified: 'No' },
      location: { Latitude: '21.2131', Longitude: '72.8506' },
      products: [
        { id: null, source: 'sa', productName: 'Gear', exported: 'Yes', photoUrl: null, descriptionUrl: null, descriptionKind: null, isVerified: null, assessorRemarks: null,
          isSaVerified: null, saAssessorRemarks: null, photos: [shot(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/9.jpg')],
          descriptionPhotos: [shot(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/10.pdf', true)] },
      ],
    }));
    tab('Basic Information');
    await settle();
    const sa = el.querySelector('[data-q="productDetailsList"] .zb-sa')!;
    expect(sa.querySelectorAll('[data-sa-files="photo"] img')).toHaveLength(1);
    expect(sa.querySelector('[data-sa-files="photo"] [data-sa-pdf]')).toBeNull();
    const pdf = sa.querySelector('[data-sa-files="description"] a[data-sa-pdf]') as HTMLAnchorElement;
    expect(pdf.getAttribute('href')).toBe(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/10.pdf');
    expect(pdf.querySelector('.pdf-tag')!.textContent!.trim()).toBe('PDF');
    expect(pdf.textContent).toContain('Product description');
    expect(sa.querySelector('[data-sa-files="description"] img')).toBeNull();
    // 2026-12-15 (the user: "Still pdf file I am not able to open"): a PDF not on the server says so instead of a tab of error text.
    const tab_ = { opener: {}, close: vi.fn(), location: { href: '' } };
    const opened = vi.spyOn(window, 'open').mockReturnValue(tab_ as never);
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404 }));
    pdf.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 }));
    await settle();
    expect(tab_.close).toHaveBeenCalled();
    expect(sa.querySelector('[data-sa-files="description"] [data-file-missing]')!.textContent).toContain('This file is not on the server');
    vi.unstubAllGlobals();
    opened.mockRestore();
    for (const r of http.match((x) => x.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('says so when no product was captured at site (2026-12-11)', async () => {
    await open(details({
      msme: { ...details().msme, BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', IsSaVerified: 'No' },
      products: [{ ...details().products[0], photos: [], isSaVerified: 'Yes', saAssessorRemarks: 'Seen' }],
    }));
    tab('Basic Information');
    await settle();
    const q = el.querySelector('[data-group="products"]')!;
    expect(q.querySelector('.zb-sa [data-products-none]')!.textContent!.trim()).toBe('No product captured during the onsite assessment');
    // 2026-12-21 (the user: "Why validate button is there for desktop picture during site?"): the Desktop view keeps only the
    // desktop assessor's verdict; the site check of the declared product moved to the Site view's own list, after the line.
    const da = q.querySelector('.zb-da')!;
    expect(da.querySelector('[data-site-check]')).toBeNull();
    expect(da.querySelector('.sa-validate-product')).toBeNull();
    expect(da.querySelector('input[value="Edit Remarks"]')).toBeNull();
    expect(da.textContent).not.toContain('Site verified');
    expect(da.textContent!.replace(/\s+/g, ' ')).toContain('Verified: Yes');
    const un = q.querySelector('.zb-sa [data-unphotographed]')!;
    expect(un.querySelector('.zb-sub-h')!.textContent!.trim()).toBe('Declared products not photographed at site');
    expect([...un.querySelectorAll('tbody b')].map((b) => b.textContent!.trim())).toEqual(['Bolt']);
    expect(un.querySelector('[data-site-check]')!.textContent!.replace(/\s+/g, ' ')).toContain('Site verified: Yes');
    expect(un.querySelector('[data-site-check]')!.textContent!.replace(/\s+/g, ' ')).toContain('Site remarks: Seen');
    expect(un.querySelector('input[value="Edit Remarks"]')).not.toBeNull();
    // The section's mark still counts the product's site check.
    expect(el.querySelector('[data-mark="ok"]')).not.toBeNull();
    for (const r of http.match((x) => x.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('keeps "Not captured yet" in the Site view before the visit, with no list of unphotographed products (2026-12-21)', async () => {
    await open(details({
      msme: { ...details().msme, SaAssessorRemarks: null },
      saSiteExterior: [],
      products: [{ ...details().products[0], photos: [], isSaVerified: null, saAssessorRemarks: null }],
    }));
    tab('Basic Information');
    await settle();
    const q = el.querySelector('[data-group="products"]')!;
    expect(q.querySelector('.zb-sa')!.textContent).toContain('Not captured yet');
    expect(q.querySelector('[data-unphotographed]')).toBeNull();
    expect(q.querySelector('[data-site-check]')).toBeNull();
    for (const r of http.match((x) => x.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('shows "Before you accept" with the same PAN units in the overview (2026-12-02)', async () => {
    await open(details());
    http.expectOne((r) => r.url.endsWith('/same-pan')).flush({ pan: 'ABCDE1234F', this: null, others: [{ unitName: 'Pump Two', address: 'Plot 2' }, { unitName: 'Pump Three', address: 'Plot 3' }] });
    await settle();
    const card = el.querySelector('[data-before-accept]')!;
    expect(card.querySelector('.zc-ba-head')!.textContent!.trim()).toBe('Before you accept · 1 check');
    expect(card.querySelectorAll('[data-check="same-pan"] li').length).toBe(2);
    // No photo validation on this page.
    expect(card.querySelector('[data-check="photos"]')).toBeNull();
  });

  // 2026-11-30 (zedv3, an Onsite only Bronze case at the agency's quality check stayed on "Desktop verified").
  it("follows the case's flow: no desktop step for an Onsite only case, the agency's quality check before Certified", async () => {
    await open(details({ msme: { ...details().msme, AssessmentFlow: 'Onsite', BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', CertificationStatus: 15, NcCount: 0 } }));
    const steps = Array.from(el.querySelectorAll('zed-case-summary .zc-tl li'));
    expect(steps.map((s) => s.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Documents submitted', 'Site visit', 'NCs closed', 'Agency quality check', 'Certified']);
    expect(steps.map((s) => s.classList.contains('zc-tl-done'))).toEqual([true, true, true, false, false]);
    expect(steps[2].textContent).toContain('None raised');
  });

  it('keeps the desktop step of a Desktop + Remote case, ticked once the case moved past it', async () => {
    await open(details({ msme: { ...details().msme, AssessmentFlow: 'DesktopRemote', BasicInfoStatus: '01 Nov 2026', AssessmentDate: '10 Nov 2026', CertificationStatus: 14, NcCount: 1 } }));
    const steps = Array.from(el.querySelectorAll('zed-case-summary .zc-tl li'));
    expect(steps.map((s) => s.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Documents submitted', 'Desktop verified', 'Remote assessment', 'NCs closed', 'Agency quality check', 'Certified']);
    expect(steps.map((s) => s.classList.contains('zc-tl-done'))).toEqual([true, true, true, false, false, false]);
  });

  it("shows each assessor's days with the selfies in a preview and where they were taken (2026-11-16)", async () => {
    const selfie = FILES + 'mobileapi/Attendance/ZEDMSME000001/Silver/55.jpg';
    await open(details({
      consultants: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'R Sharma' }, { ConsultantId: 'SA2', AssessorType: 'Co-Assessor' }],
      attendance: [{ ConsultantId: 'sa1', AssessorName: 'R Sharma', RowNumber: 1, TimeStamps: '14 Nov 2026', LoginTime: '09:42 AM', LogoutTime: null,
        NoOfHours: null, NoOfMinutes: null, LoginPhotoUrl: selfie, LogoutPhotoUrl: null, LoginLocation: '17.38,78.48', LogoutLocation: null }],
    }));
    tab('Attendance');
    await settle();
    const text = el.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('R Sharma');
    expect(text).toContain('SA1 · Lead Assessor');
    expect(el.querySelectorAll('[data-attendance-row]').length).toBe(1);
    expect(text).toContain('09:42 AM');
    expect(text).toContain('Not punched out');
    // The co-assessor has not punched in.
    expect(el.querySelectorAll('[data-attendance-empty]').length).toBe(1);
    expect(el.querySelector<HTMLAnchorElement>('[data-attendance-row] a')!.href).toBe('https://www.google.com/maps?q=17.38,78.48');
    expect(el.querySelector('[data-attendance-row] [data-latlng]')!.textContent).toContain('17.38, 78.48');
    el.querySelector<HTMLButtonElement>('[data-attendance-row] .ab-pics button')!.click();
    await settle();
    expect(Array.from(el.querySelectorAll<HTMLImageElement>('img')).filter((i) => i.getAttribute('src') === selfie).length).toBe(2);
  });

  it('lists every punch-in / punch-out of a day and totals them (2026-12-03)', async () => {
    const row = (session: number, inAt: string, outAt: string, h: number, m: number) => ({ ConsultantId: 'SA1', RowNumber: 1, Session: session, TimeStamps: '02 Dec 2026',
      LoginTime: inAt, LogoutTime: outAt, NoOfHours: h, NoOfMinutes: m, LoginPhotoUrl: null, LogoutPhotoUrl: null, LoginLocation: null, LogoutLocation: null });
    await open(details({
      consultants: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'R Sharma' }],
      attendance: [row(1, '09:00 AM', '12:40 PM', 3, 40), row(2, '01:30 PM', '05:00 PM', 3, 30)],
    }));
    tab('Attendance');
    await settle();
    expect(el.querySelectorAll('[data-attendance-row]').length).toBe(2);
    expect(el.querySelector('[data-attendance-total] b')!.textContent!.trim()).toBe('7 h 10 m');
    expect([...el.querySelectorAll('[data-attendance-pair-time]')].map((x) => x.textContent!.trim())).toEqual(['3 h 40 m', '3 h 30 m']);
    expect(el.querySelectorAll('[data-attendance-day]').length).toBe(1);
    expect(el.querySelector('[data-attendance-day] span')!.textContent!.trim()).toBe('7 h 10 m');
    expect(el.querySelector('[data-attendance-sum-total]')!.textContent!.trim()).toBe('7 h 10 m');
  });

  it('highlights a selfie the face check did not match: banner, summary, tab count, red pair with the registered photo (2026-12-11)', async () => {
    const ref = FILES + 'mobileapi/Reference/SA1.jpg';
    const selfie = FILES + 'mobileapi/Attendance/ZEDMSME000001/Silver/56.jpg';
    await open(details({
      location: { Latitude: '17.38', Longitude: '78.48' },
      consultants: [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'R Sharma', ReferencePhotoUrl: ref }],
      attendance: [{ ConsultantId: 'SA1', RowNumber: 2, TimeStamps: '08 Dec 2026', LoginTime: '09:58 AM', LogoutTime: '04:28 PM', NoOfHours: 6, NoOfMinutes: 30,
        LoginPhotoUrl: selfie, LogoutPhotoUrl: null, LoginLocation: '17.3856,78.4856', LogoutLocation: '17.38,78.48',
        LoginFaceStatus: 'Mismatch', LoginFaceAttempts: 3, LogoutFaceStatus: 'Match' }],
    }));
    expect(el.querySelector('[data-mismatch-count]')!.textContent!.trim()).toBe('1');
    expect(el.querySelector('[data-mismatch-count]')!.closest('.nav-link')!.textContent!.trim()).toBe('Attendance1');
    el.querySelector<HTMLButtonElement>('[data-mismatch-count]')!.closest<HTMLButtonElement>('.nav-link')!.click();
    await settle();
    expect(el.querySelector('[data-attendance-mismatch]')!.textContent!.replace(/\s+/g, ' ')).toContain('R Sharma, Day 2 · 08 Dec 2026: punch-in at 09:58 AM (3 retakes)');
    expect(el.querySelector('[data-attendance-sum-mismatch] b')!.textContent!.trim()).toBe('1');
    const pair = el.querySelector('[data-attendance-row]')!;
    expect(pair.classList).toContain('ab-flag');
    const pin = pair.querySelector('[data-punch="in"]')!;
    expect(pin.classList).toContain('ab-mis');
    expect([...pin.querySelectorAll('img')].map((i) => i.getAttribute('src'))).toEqual([ref, selfie]);
    expect(pin.querySelector('.ab-far')).not.toBeNull(); // about 800 m from the unit
    expect(pair.querySelector('[data-punch="out"]')!.classList).not.toContain('ab-mis');
  });

  it('adds the total hours of every assessor after their tables (2026-12-06)', async () => {
    const row = (id: string, day: number, h: number, m: number) => ({ ConsultantId: id, RowNumber: day, Session: 1, TimeStamps: '02 Dec 2026',
      LoginTime: '09:00 AM', LogoutTime: '05:00 PM', NoOfHours: h, NoOfMinutes: m, LoginPhotoUrl: null, LogoutPhotoUrl: null, LoginLocation: null, LogoutLocation: null });
    await open(details({
      consultants: [{ ConsultantId: 'SAX1', AssessorType: 'Lead Assessor', AssessorName: 'Lead' }, { ConsultantId: 'SAX2', AssessorType: 'Co-Assessor', AssessorName: 'Co' }],
      attendance: [row('SAX1', 1, 8, 22), row('SAX1', 2, 7, 55), row('SAX2', 1, 8, 10)],
    }));
    tab('Attendance');
    await settle();
    const grand = el.querySelector('[data-attendance-grand]')!;
    expect(grand.querySelector('b')!.textContent!.trim()).toBe('24 h 27 m');
    expect(grand.querySelector('small')!.textContent!.trim()).toBe('Lead 16 h 17 m · Co 8 h 10 m');
    expect([...el.querySelectorAll('[data-attendance-person-total]')].map((x) => x.textContent!.trim())).toEqual(['16 h 17 m', '8 h 10 m']);
  });

  it('shows a meeting as remarks, participants and the photo with its latitude and longitude, Edit only on the remarks (2026-12-03)', async () => {
    const shot = FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/Opening Meeting Photo_1.jpg';
    await open(details({
      openMeeting: { id: 71, comments: 'Opening done', photos: [{ ...photo(shot, 'Opening Meeting Photo'), createdDate: 'December 02, 2026 05:50 PM' }],
        participants: [{ Name: 'Owner', Designation: 'MD' }, { Name: 'R Sharma', Designation: 'Lead Assessor' }],
        heldOn: 'December 02, 2026 05:48 PM', latitude: '21.1702', longitude: '72.8311' },
    }));
    tab('Opening Meeting');
    await settle();
    const pane = el.querySelector('[data-meeting="open"]')!;
    const text = pane.textContent!.replace(/\s+/g, ' ');
    // 2026-12-16 (the user: "Remove the highlighted part"): no "Held on / participants" line.
    expect(pane.querySelector('[data-held]')).toBeNull();
    expect(pane.querySelector('[data-count]')).toBeNull();
    expect(pane.querySelector('[data-participants] .zm-box-h')!.textContent!.trim()).toBe('Participants (2)');
    // 2026-12-03 (the owner: "Make it in one line", "Captured on"): when and where on one line under the photo.
    expect(pane.querySelector('[data-photo-meta]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Captured on 02 Dec 2026, 05:50 PM · Location 21.17020, 72.83110 · 936 km from the unit');
    expect(pane.querySelector('[data-photo-meta] .pm-loc')).not.toBeNull();
    expect(text).toContain('Owner');
    expect(text).not.toContain('Open map');
    expect(pane.querySelectorAll('tbody tr').length).toBe(2);
  });

  // 2026-12-30 (the user): the assessor's site exterior picture is the default location; both times of a meeting; the hours on site.
  it('measures from the assessor\'s site exterior picture, marks a wrong picture time and a short visit', async () => {
    const shot = FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/Closing Meeting Photo_1.jpg';
    await open(details({
      msme: { ...details().msme, ModeOfAssessment: 'Onsite Assessment', DesktopAssessorId: 'DA1', DesktopVerificationCompleted: '01 Dec 2026' },
      location: { Latitude: '21.1700', Longitude: '72.8311' },
      saSiteExterior: [{ ...photo(shot, 'Site Interior Photo'), latitude: '10', longitude: '10' }, { ...photo(shot, 'Site Exterior Photo'), latitude: '21.1800', longitude: '72.8311' }],
      closeMeeting: { id: 72, comments: '', photos: [{ ...photo(shot, 'Closing Meeting Photo'), takenAt: 'Dec 30, 2026 7:00 PM', createdDate: 'December 30, 2026 16:00 PM' }],
        participants: [], heldOn: 'December 30, 2026 16:00 PM', latitude: '21.1804', longitude: '72.8311' },
      visit: { minutes: 360, days: 1, leastHours: 8, short: true },
    }));
    const cell = (key: string) => el.querySelector(`[data-card="site"] [data-cell="${key}"]`)!;
    expect(cell('close-meeting').textContent!.replace(/\s+/g, ' ').trim()).toBe('30 Dec 2026, 07:00 PM Time does not match: received on 30 Dec 2026, 04:00 PM');
    expect(cell('close-meeting').querySelector('.zc-warn')).not.toBeNull();
    expect(cell('site-hours').textContent!.replace(/\s+/g, ' ').trim()).toBe('6 h 0 m Shorter than the least 8 hours');
    tab('Closing Meeting');
    await settle();
    const pane = el.querySelector('[data-meeting="close"]')!;
    expect(pane.querySelector('[data-photo-far]')!.textContent!.trim()).toBe('44 m from the unit');
    expect(pane.querySelector('[data-photo-ahead]')).not.toBeNull();
  });

  it('says how far from the unit address a meeting photo was taken (2026-12-06)', async () => {
    const shot = FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/Opening Meeting Photo_1.jpg';
    await open(details({
      location: { Latitude: '21.1700', Longitude: '72.8311' },
      openMeeting: { id: 71, comments: '', photos: [photo(shot, 'Opening Meeting Photo')], participants: [], heldOn: 'December 02, 2026 05:48 PM', latitude: '21.1704', longitude: '72.8311' },
    }));
    tab('Opening Meeting');
    await settle();
    expect(el.querySelector('[data-meeting="open"] [data-photo-far]')!.textContent!.trim()).toBe('44 m from the unit');
  });

  it('lets the agency certify after the quality check confirmation; no OFI box under a parameter (2026-12-16)', async () => {
    await open(details());
    tab('Parameters');
    await settle();
    expect(el.textContent).toContain('Has a quality policy');
    expect(button('Reject')).toBeUndefined();
    // 2026-11-30: the final remarks box says whose remarks they are.
    expect(el.querySelector('.sa-final-remarks-head')!.textContent).toContain("Site assessor's final remarks");
    expect(el.querySelector('.sa-final-remarks-text')!.textContent).toContain('All good');
    // 2026-12-16 (the user): no OFI comments and no checkpoint-wise action items under the parameter.
    expect(el.querySelector('.zp-ofi, [data-ofi-points]')).toBeNull();
    expect(el.textContent).not.toContain('OFI comments');

    // Edit Remarks buttons: requirement, summary.
    const edits = Array.from(el.querySelectorAll<HTMLInputElement>('input[type=button]')).filter((b) => b.value === 'Edit Remarks');
    expect(edits.length).toBe(2);

    button('Final Submit')!.click();
    await settle();
    http.expectOne('/api/staff/submission-checklists/items/agency-qc?stage=Site').flush({ title: 'Agency quality check', items: [{ id: 'quality', text: 'Checked.' }] });
    await settle();
    expect(el.querySelector('[data-check="exemptions"]')).toBeNull();
    el.querySelector<HTMLInputElement>('[data-check="quality"]')!.click();
    await settle();
    Array.from(el.querySelectorAll<HTMLInputElement>('.modal input[type=button]')).find((b) => b.value === 'Submit')!.click();
    await settle();
    const req = http.expectOne(REVIEW + '/final-submit');
    expect(req.request.body).toEqual({ checklist: ['quality'] });
    req.flush({ message: 'Certification completed. The certificate has been mailed to the MSME.' });
    await settle();
    http.expectOne(API).flush(details({ permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: false } }));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('certificate has been mailed');
  });

  it('edits the meeting remarks and the NC assessor comments', async () => {
    await open(details());
    tab('Opening Meeting');
    await settle();
    expect(el.textContent).toContain('Owner');
    button('Edit Remarks')!.click();
    await settle();
    // The site page's pop-up is "Remarks" (SaDetails.cshtml #AgencyRemarks), not the desktop page's "Agency Remarks".
    expect(el.querySelector('#reviewRemarksTitle')!.textContent!.trim()).toBe('Remarks');
    expect(el.querySelector('label[for=reviewRemarksText]')!.textContent!.trim()).toBe('Remarks*');
    button('Update')!.click();
    await settle();
    const meeting = http.expectOne(REVIEW + '/remarks');
    expect(meeting.request.body).toEqual({ kind: 'meeting', id: 71, remarks: 'Opening done' });
    meeting.flush({ message: 'Remarks updated.' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();

    tab('NC rounds');
    await settle();
    expect(el.textContent).toContain('NC comments');
    button('Edit Remarks')!.click();
    await settle();
    button('Update')!.click();
    await settle();
    const nc = http.expectOne(REVIEW + '/remarks');
    expect(nc.request.body).toEqual({ kind: 'nc-comments', id: 81, remarks: 'NC comments' });
    nc.flush({ title: 'This action is not available for the assessment in its current status.' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('not available');
  });

  // 2026-12-14 (the user): the site assessor does not see who the desktop assessor is; the agency does.
  it('names the desktop assessor to the agency but not to the site assessor', async () => {
    const msme = { ...details().msme, DesktopAssessorId: 'DA9', DesktopAssessorName: 'Deepa', DesktopVerificationCompleted: '03 Nov 2026', SiteAssessorId: 'AS1', SiteAssessorName: 'Asha' };
    await open(details({ role: 'DesktopAssessor', msme, permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: true } }));
    expect(el.textContent).not.toContain('Deepa');
    expect(el.textContent).not.toContain('DA9');
    expect(el.textContent).toContain('Asha');
  });

  it('names the desktop assessor to the agency', async () => {
    const msme = { ...details().msme, DesktopAssessorId: 'DA9', DesktopAssessorName: 'Deepa', DesktopVerificationCompleted: '03 Nov 2026' };
    await open(details({ msme }));
    expect(el.textContent).toContain('Deepa');
  });

  it('shows read-only roles no actions; only a remote-mode case links its assessor to its assessment page (2026-12-03)', async () => {
    await open(details({ role: 'DesktopAssessor', permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: true } }));
    // "One page": no banner sending the assessor to a second page.
    expect(el.querySelector('a.open-site-assessment')).toBeNull();
    expect(el.textContent).not.toContain('are on the site assessment page');
    tab('Parameters');
    await settle();
    expect(button('Edit Remarks')).toBeUndefined();
    expect(button('Final Submit')).toBeUndefined();
  });

  it('keeps the link to the assessment page for a remote-mode case of the assessor', async () => {
    await open(details({ role: 'SiteAssessor', msme: { ...details().msme, ModeOfAssessment: 'Remote Assessment' },
      permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: true } }));
    expect(el.querySelector<HTMLAnchorElement>('a.open-site-assessment')!.getAttribute('href')).toBe('/staff/remote/ZEDMSME000001/Silver');
  });

  it('says "not allocated yet" for a parameter without an assessor, not exempted (2026-12-03, ZEDM000032)', async () => {
    await open(details({
      sections: [
        { Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No', AllotedAssessorId: null, AllotedAssessorName: null },
        { Id: 42, SectionCode: '2', SectionName: 'Safety', IsAssessmentExcempted: 'No', AllotedAssessorId: 'ZEDAS1', AllotedAssessorName: 'Lead One', AssessorRank: 'Lead Assessor' },
      ],
    }));
    tab('Assessment Plan');
    await settle();
    const rows = [...el.querySelectorAll('table[data-plan] tbody tr')];
    expect(rows[0].querySelector('[data-not-allocated]')!.textContent).toContain('Not allocated yet');
    expect(rows[0].textContent).not.toContain('Exempted');
    expect(rows[1].querySelector('[data-not-allocated]')).toBeNull();
    expect(rows[1].textContent).toContain('Lead One');
  });

  it('lets the master admin withdraw an exemption', async () => {
    await open(details({
      role: 'MasterAdmin',
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'Yes' }],
      permissions: { review: NO_REVIEW, canWithdrawExemption: true, assessorOnCurrentPortal: false },
    }));
    tab('Parameters');
    await settle();
    el.querySelector<HTMLInputElement>('input[name=saExempt41][value=No]')!.click();
    await settle();
    const req = http.expectOne('/api/staff/assessment/da/ZEDMSME000001/Silver/sections/41/exemption');
    // 2026-12-09: a multipart form (migration 0156); the withdrawal sends no proof (the server keeps it, marked withdrawn).
    expect((req.request.body as FormData).get('IsAssessmentExcempted')).toBe('No');
    expect((req.request.body as FormData).getAll('Files')).toEqual([]);
    req.flush({ message: 'Parameter not exempted from Remote/Site Assessment' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();
  });

  // 2026-12-15 (the user: "Please make it like a button"): the Master Admin's Observation on a requirement row is a full button.
  it('gives the Master Admin a full Observation button with a plus icon on each requirement row (2026-12-15)', async () => {
    (TestBed.inject(AuthService) as unknown as { user: { set(u: unknown): void } }).user.set({ roleId: 7 });
    await open(details({
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No' }],
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', RequirementName: 'All equipment is maintained clean', Conformance: 'Yes', SaConformance: 'Yes', Photos: [] }],
    }));
    for (const r of http.match((q) => q.url.startsWith('/api/staff/quality-observations'))) r.flush({ canRaise: true, canRespond: false, canClose: false, items: [], reasons: [] });
    tab('Parameters');
    await settle();
    const row = el.querySelector('.zp-main .zp-req .zp-req-title')!;
    const btn = row.querySelector<HTMLButtonElement>('[data-observe]')!;
    expect(btn.textContent!.trim()).toBe('Observation');
    expect(btn.querySelector('svg')).not.toBeNull();
    expect(btn.classList).toContain('qo-add');
    expect(['p-0', 'btn-link', 'btn-sm'].some((c) => btn.classList.contains(c))).toBe(false);
    // Right after the requirement's Yes chip.
    expect(btn.previousElementSibling!.classList).toContain('zp-req-status');
    btn.click();
    await settle();
    expect(fixture.debugElement.query(By.directive(QualityObservationsPanel)).componentInstance.open()).toBe(true);
    for (const r of http.match(() => true)) r.flush([]);
  });

  it('lists the parameters with their site status and shows the selected one as requirement cards', async () => {
    await open(details({
      sections: [
        { Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: 'No', OfiComments: 'Improve docs' },
        { Id: 42, SectionCode: '2', SectionName: 'Safety', IsAssessmentExcempted: 'No' },
        { Id: 43, SectionCode: '3', SectionName: 'Swachh', IsAssessmentExcempted: 'Yes' },
      ],
      requirements: [
        { Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: 'Yes', AssessorRemarks: 'Desk ok', SaConformance: 'Yes', SaAssessorRemarks: 'Seen on site', Photos: [photo(FILES + 'r/1.jpg', 'Policy board')] },
        { Id: 12, SectionCode: '2', RequirementCode: '1', Conformance: 'Yes', SaConformance: 'No', Photos: [] },
        { Id: 13, SectionCode: '2', RequirementCode: '2', SaConformance: null, Photos: [] },
        { Id: 14, SectionCode: '3', RequirementCode: '1', SaConformance: null, Photos: [] },
      ],
      evidences: [{ Id: 31, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Policy', SyncedDate: 'Apr 01, 2024', FileUrl: FILES + 'e/1.pdf' },
        // 2026-12-30 (rule 63): optional and not sent: not listed.
        { Id: 32, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Optional paper', SyncedDate: null, FileUrl: null, OptionalMissing: true }],
    }));
    tab('Parameters');
    await settle();
    expect(el.textContent).not.toContain('Optional paper');
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav .zp-nav-item'));
    expect(items.map((i) => i.querySelector(':scope > .zp-chip')!.textContent!.trim())).toEqual(['Yes', 'No', 'Exempt']);
    // 2026-12-11 (the user, approved Parameters design): no count cards, no D / S line, no "Differ" filter.
    expect(el.querySelector('[data-param-ds]')).toBeNull();
    expect(el.querySelector('[data-param-counts]')).toBeNull();
    expect(el.querySelector('[data-param-filter="differ"]')).toBeNull();
    expect(el.querySelector('.zp-layout.zp-v3')).not.toBeNull();
    el.querySelector<HTMLButtonElement>('[data-param-filter="pending"]')!.click();
    await settle();
    expect(el.querySelectorAll('.zp-nav .zp-nav-item').length).toBe(0);
    el.querySelector<HTMLButtonElement>('[data-param-filter="all"]')!.click();
    await settle();
    expect([...el.querySelectorAll('[data-param-head] > span')].map((x) => x.textContent!.trim())).toEqual(['Site', 'Yes']);
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['1 of 1 requirements', '1 of 2 requirements', 'Exempted']);
    expect(el.querySelector('.zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters · 2 of 3 complete');

    const card = el.querySelector('.zp-main .zp-req')!;
    expect(card.querySelector('.zp-code')!.textContent!.trim()).toBe('1.2');
    expect(card.querySelector('.zp-checkpoints')!.textContent).toContain('Has a quality policy');
    expect(card.querySelector<HTMLAnchorElement>('.zp-doc-list a')!.getAttribute('href')).toBe(FILES + 'e/1.pdf');
    expect(card.querySelector('.zp-site-photos img')!.getAttribute('src')).toBe(FILES + 'r/1.jpg');
    expect(card.querySelector('.zp-foot .zp-conf.zp-da .zp-chip')!.textContent!.trim()).toBe('Yes');
    expect(card.querySelector('.zp-foot .zp-conf.zp-sa .zp-chip')!.textContent!.trim()).toBe('Yes');
    expect(card.querySelector('.zp-foot .zp-remarks.zp-sa')!.textContent).toContain('Seen on site');
    // 2026-11-30 (option A): two halves, each with its header, its evidence and its own conformance and remarks.
    const da = card.querySelector('.zp-stage-da')!, sa = card.querySelector('.zp-stage-sa')!;
    expect(da.querySelector('.zp-stage-title')!.textContent!.trim()).toBe('Desktop assessment');
    expect(sa.querySelector('.zp-stage-title')!.textContent!.trim()).toBe('Site assessment');
    expect(da.querySelector('.zp-doc-list a')).not.toBeNull();
    expect(da.querySelector('.zp-site-photos')).toBeNull();
    expect(sa.querySelector('.zp-site-photos img')).not.toBeNull();
    expect(sa.querySelector('.zp-conf.zp-sa')).not.toBeNull();
    expect(da.querySelector('.zp-conf.zp-da')).not.toBeNull();

    // (The list was drawn again by the filters.)
    el.querySelectorAll<HTMLButtonElement>('.zp-nav .zp-nav-item')[1].click();
    await settle();
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Safety');
    expect([...el.querySelectorAll('[data-param-head] > span')].map((x) => x.textContent!.trim())).toEqual(['Site', 'No']);
    expect(el.querySelector('[data-req-differs]')).toBeNull();
    expect(Array.from(el.querySelectorAll('.zp-main .zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['2.1', '2.2']);
    expect(el.querySelector('.zp-main')!.textContent).not.toContain('Has a quality policy');
  });

  it('shows an NC round as its parameter list and requirement cards', async () => {
    const round = {
      ncCount: 1, products: [], oldProducts: [], photos: [], options: [], subOptions: [], commentsId: 81, assessorComments: 'NC comments',
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }, { Id: 42, SectionCode: '2', SectionName: 'Safety' }, { Id: 43, SectionCode: '3', SectionName: 'Quiet' }],
      requirements: [
        { Id: 211, SectionCode: '1', RequirementCode: '2', SaConformance: null, PreviousAssessorRemarks: 'Policy not signed', MsmeComments: 'Signed now' },
        { Id: 221, SectionCode: '2', RequirementCode: '1', SaConformance: 'Yes', SaAssessorRemarks: 'Fixed' },
      ],
      evidences: [
        { Id: 1, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Signed policy', NcCount: 1, SyncedDate: 'May 3', FileUrl: FILES + 'nc/1.pdf' },
        { Id: 2, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Notice board', NcCount: 1, SyncedDate: 'May 3', FileUrl: FILES + 'nc/2.jpg' },
      ],
    };
    await open(details({
      ncRounds: [round],
      evidencePhotos: [{ sectionCode: '1', requirementCode: '2', requirementId: null, name: 'Unsigned policy', url: FILES + 'sa/9.jpg', createdDate: null }],
    }));
    tab('NC rounds');
    await settle();
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-nav-name')!.textContent!.trim())).toEqual(['Leadership', 'Safety']);
    expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Open', 'Closed']);
    const card = el.querySelector('.zp-round .zp-req')!;
    expect(el.querySelector('.zp-round .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('NC 1 · 1 of 2 closed');
    // 2026-12-11 (approved NC design): no count cards; the list filters All / Open / Closed with their counts.
    expect(el.querySelector('[data-nc-summary]')).toBeNull();
    expect([...el.querySelectorAll('[data-nc-filter] b')].map((b) => b.textContent!.trim())).toEqual(['2', '1', '1']);
    el.querySelector<HTMLButtonElement>('[data-nc-filter="closed"]')!.click();
    await settle();
    expect([...el.querySelectorAll('.zp-round .zp-nav-item .zp-nav-name')].map((n) => n.textContent!.trim())).toEqual(['Safety']);
    el.querySelector<HTMLButtonElement>('[data-nc-filter="all"]')!.click();
    await settle();
    // 2026-12-15 (the user: "follow the original section's design"): no conversation box; as on the Parameters tab, the
    // requirement's foot holds what raised it, the unit's reply (its picture and PDF) and the assessor's remarks.
    expect(card.querySelector('.zp-chat')).toBeNull();
    expect(card.querySelector('[data-nc-raised]')!.textContent).toContain('Policy not signed');
    const reply = card.querySelector('[data-nc-reply]')!;
    expect(reply.textContent).toContain('Signed now');
    expect(reply.querySelector('.zp-pic img')!.getAttribute('src')).toBe(FILES + 'nc/2.jpg');
    expect(reply.querySelector<HTMLAnchorElement>('.zp-files a')!.getAttribute('href')).toBe(FILES + 'nc/1.pdf');
    expect(reply.querySelector('.zp-files a')!.textContent).toContain('Signed policy');
    reply.querySelector<HTMLButtonElement>('.zp-pic')!.click();
    await settle();
    expect(el.querySelector('.modal img')!.getAttribute('src')).toBe(FILES + 'nc/2.jpg');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item')[1].click();
    await settle();
    expect(el.querySelector('.zp-round .zp-head h5')!.textContent).toContain('Safety');
    expect(el.querySelector('.zp-round .zp-req .zp-code')!.textContent!.trim()).toBe('2.1');
    expect(el.querySelector('.zp-round .zp-foot .zp-remarks')!.textContent).toContain('Fixed');
    // Decided: the round's conformance in the foot (no checkpoints here).
    expect(el.querySelector('.zp-round .zp-conf .zp-chip')!.getAttribute('data-v')).toBe('Yes');
    // Edit Remarks of the requirement, then the round's NC comments.
    expect(Array.from(el.querySelectorAll<HTMLInputElement>('input[type=button]')).filter((b) => b.value === 'Edit Remarks').length).toBe(2);
  });

  // ------------------------------------------------------------------ 2026-12-03 ("One page"): the onsite assessor on this page

  const REMOTE = '/api/staff/remote/ZEDMSME000001/Silver';
  const ONSITE = { ...details().msme, CertificationStatus: 13, ModeOfAssessment: 'Onsite Assessment' };
  const ASSESSOR_PERMS = { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: true };
  const CHECKPOINTS: Checkpoint[] = [
    { id: 501, requirementId: 11, optionCode: '1', text: 'Quality policy', actions: ['Display the policy', 'Train the staff'], evidences: [],
      desktop: { value: 'Yes', actions: [], remarks: null }, site: null, baseline: null, review1: null, review2: null },
    { id: 502, requirementId: 11, optionCode: '2', text: 'Policy displayed', actions: ['Put it on the notice board'], evidences: [],
      desktop: { value: 'Partial', actions: ['Put it on the notice board'], remarks: null }, site: { value: 'No', actions: ['Put it on the notice board'], remarks: null },
      baseline: null, review1: null, review2: null },
  ];

  function onsite(overrides: Partial<SaDetails> = {}): SaDetails {
    return details({
      role: 'SiteAssessor', msme: ONSITE, permissions: ASSESSOR_PERMS,
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, SaAssessorRemarks: null, Photos: [] }],
      options: [
        { SectionCode: '1', RequirementCode: '2', OptionCode: '1', OptionName: 'Quality policy' },
        { SectionCode: '1', RequirementCode: '2', OptionCode: '2', OptionName: 'Policy displayed' },
      ],
      checkpoints: CHECKPOINTS,
      ...overrides,
    });
  }

  function remote(overrides: Partial<RemoteDetails> = {}): RemoteDetails {
    return {
      zedId: 'ZEDMSME000001', certification: 'Silver', msme: ONSITE, products: [], rawMaterials: [], sections: [], requirements: [], options: [], subOptions: [],
      evidences: [], daPhotos: [], location: null, siteExteriorPhotos: [], siteTourPhotos: [], openMeeting: null, closeMeeting: null, selfies: [],
      permissions: { isLeadAssessor: true, canAssess: true }, onsiteReview: true, basicFields: [], ...overrides,
    };
  }

  /** Opens the page as the case's assessor: the site details, then the site assessment API's view (null: refused). */
  async function openAssessor(data: SaDetails, a: RemoteDetails | null) {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'silver');
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
    http.expectOne(API).flush(data);
    await settle();
    const req = http.expectOne(REMOTE);
    if (a) req.flush(a);
    else req.flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    flushBasicInfo(http);
    await settle();
  }

  it('gives the lead assessor of an onsite case the checkpoint-wise Parameters on this page, with the OFI action items', async () => {
    await openAssessor(onsite(), remote());
    expect(el.querySelector('a.open-site-assessment')).toBeNull();
    expect(el.querySelector('.sa-final-submit')!.classList).toContain('btn-dark');
    tab('Parameters');
    await settle();
    const card = el.querySelector('.zp-main .zp-req')!;
    const rows = Array.from(card.querySelectorAll<HTMLElement>('[data-checkpoint]'));
    expect(rows.map((r) => r.getAttribute('data-checkpoint'))).toEqual(['501', '502']);
    // 2026-12-11 (approved design): each checkpoint a card numbered parameter.requirement.checkpoint. 2026-12-15 (the user:
    // "Checkpoint text is missing"): the checkpoint's own text even when it repeats the requirement's name, not "Checkpoint 1".
    expect(rows.map((r) => r.querySelector('.cpk-num')!.textContent!.trim())).toEqual(['1.2.1', '1.2.2']);
    expect(rows[0].querySelector('.cpk-head .cpk-text')!.textContent!.trim()).toBe('Quality policy');
    expect(rows[0].querySelector('.cpk-head .cpk-text')!.textContent).not.toContain('Checkpoint 1');
    expect(rows[1].querySelector('.cpk-head .cpk-text')!.textContent!.trim()).toBe('Policy displayed');
    // The desktop side read only (answer and action items); the site side as a segmented control with its action items.
    const desk = (r: HTMLElement) => r.querySelector('[data-side="desktop"]')!;
    const site = (r: HTMLElement) => r.querySelector('[data-side="site"]')!;
    expect(desk(rows[0]).querySelector('[data-answer-chip]')!.textContent!.trim()).toBe('Yes');
    expect(desk(rows[1]).querySelector('[data-action-items]')!.textContent).toContain('Put it on the notice board');
    expect(desk(rows[0]).querySelector('.cpk-seg')).toBeNull();
    expect(site(rows[0]).querySelector('.cpk-seg')).not.toBeNull();
    expect(site(rows[1]).querySelector('.cpk-opt.on')!.getAttribute('data-answer')).toBe('No');
    // No "Differs" anywhere (the user: "do not show differ").
    expect(card.textContent).not.toContain('Differs');
    // 2026-12-16 (the user): no OFI block under the parameter.
    expect(card.closest('.zp-section')!.querySelector('[data-ofi-points], .sa-edit-ofi')).toBeNull();

    // A Yes on the first checkpoint goes to the site assessment API; the page reloads.
    rows[0].querySelector<HTMLButtonElement>('[data-answer="Yes"]')!.click();
    await settle();
    const save = http.expectOne(REMOTE + '/requirements/11/checkpoints/501');
    expect(save.request.method).toBe('POST');
    expect(save.request.body).toEqual({ answer: 'Yes', actions: [], remarks: null });
    save.flush({ message: 'Saved', conformance: null });
    await settle();
    http.expectOne(API).flush(onsite({ checkpoints: [{ ...CHECKPOINTS[0], site: { value: 'Yes', actions: [], remarks: null } }, CHECKPOINTS[1]] }));
    await settle();
    http.expectOne(REMOTE).flush(remote());
    await settle();
    expect(el.querySelector('[data-checkpoint="501"] [data-side="site"] .cpk-opt.on')!.getAttribute('data-answer')).toBe('Yes');
  });

  // 2026-12-15 (the user: "Why in site assessment section uploaded by the unit picture is visible. And whenever I am clicking on
  // view, it is showing some script, not the picture").
  it('shows the unit documents on the desktop side only, and says so when a document is not on the server', async () => {
    await openAssessor(onsite({
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, SaAssessorRemarks: null,
        Photos: [photo(FILES + 'r/1.jpg', 'Quality policy board')] }],
      evidences: [{ Id: 31, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Quality policy', SyncedDate: 'Apr 01, 2024', FileUrl: FILES + 'e/338.pdf' }],
    }), remote());
    tab('Parameters');
    await settle();
    const row = el.querySelector<HTMLElement>('[data-checkpoint="501"]')!;
    const desk = row.querySelector('[data-side="desktop"]')!;
    const site = row.querySelector('[data-side="site"]')!;
    expect(desk.querySelectorAll('[data-evidence-row="doc"]')).toHaveLength(1);
    expect(site.querySelectorAll('[data-evidence-row="doc"]')).toHaveLength(0);
    expect(site.querySelectorAll('[data-evidence-row="photo"]')).toHaveLength(1);

    // The file is not on the server: no tab of error text, the row says so.
    const tab_ = { opener: {}, close: vi.fn(), location: { href: '' } };
    const open = vi.spyOn(window, 'open').mockReturnValue(tab_ as never);
    const fetchMock = vi.fn().mockResolvedValue({ ok: false, status: 404 });
    vi.stubGlobal('fetch', fetchMock);
    desk.querySelector<HTMLAnchorElement>('[data-evidence-row="doc"] a.cpk-view')!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 }));
    await settle();
    expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining(FILES + 'e/338.pdf'), expect.objectContaining({ headers: { Range: 'bytes=0-0' } }));
    expect(tab_.close).toHaveBeenCalled();
    expect(tab_.location.href).toBe('');
    expect(desk.querySelector('[data-file-missing]')!.textContent).toContain('This file is not on the server');

    // A file that is there opens in the tab.
    fetchMock.mockResolvedValue({ ok: true, status: 206 });
    const tab2 = { opener: {}, close: vi.fn(), location: { href: '' } };
    open.mockReturnValue(tab2 as never);
    desk.querySelector<HTMLAnchorElement>('[data-evidence-row="doc"] a.cpk-view')!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 }));
    await settle();
    expect(tab2.location.href).toContain(FILES + 'e/338.pdf');
    expect(tab2.opener).toBeNull();
    vi.unstubAllGlobals();
    open.mockRestore();
  });

  /** 2026-12-04 (migration 0133): the ZED SA app's No cannot be made Yes in the onsite review; its Yes can be lowered. */
  it('keeps Yes closed on a checkpoint the ZED SA app answered No', async () => {
    await openAssessor(onsite(), remote({ checkpoints: [{ ...CHECKPOINTS[0], siteApp: 'Yes' }, { ...CHECKPOINTS[1], siteApp: 'No' }] }));
    tab('Parameters');
    await settle();
    const [first, second] = Array.from(el.querySelectorAll<HTMLElement>('.zp-main .zp-req [data-checkpoint]'));
    expect(first.querySelector<HTMLButtonElement>('[data-answer="Yes"]')!.disabled).toBe(false);
    expect(first.querySelector('[data-answer="Yes"]')!.getAttribute('title')).toBeNull();
    expect(second.querySelector<HTMLButtonElement>('[data-answer="Yes"]')!.disabled).toBe(true);
    // 2026-12-11 (approved design): the reason on hovering Yes (no note line).
    expect(second.querySelector('[data-answer="Yes"]')!.getAttribute('title')).toBe('ZED SA app answer: No. It cannot be changed to Yes here.');
    expect(second.querySelector<HTMLButtonElement>('[data-answer="Partial"]')!.disabled).toBe(false);
  });

  it('shows the agency the same checkpoint rows read only, without asking the site assessment API', async () => {
    await open(details({
      requirements: onsite().requirements, options: onsite().options, checkpoints: CHECKPOINTS,
    }));
    tab('Parameters');
    await settle();
    const rows = Array.from(el.querySelectorAll<HTMLElement>('.zp-main [data-checkpoint]'));
    expect(rows.length).toBe(2);
    expect(el.querySelector('.cpk-seg')).toBeNull();
    expect(rows[1].querySelector('[data-side="site"] [data-answer-chip]')!.textContent!.trim()).toBe('No');
    expect(rows[1].querySelector('[data-side="site"] [data-action-items]')!.textContent).toContain('Put it on the notice board');
    expect(el.querySelector('.sa-final-submit, .sa-edit-ofi, .sa-validate-requirement')).toBeNull();
  });

  it('validates the site exterior from the Basic information tab through the site assessment API', async () => {
    await openAssessor(onsite(), remote());
    tab('Basic Information');
    await settle();
    // The lead assessor's own "Validation required" answers (kind remote), not the agency's.
    const checks = http.match((q) => q.url.endsWith('/form-checks'));
    expect(checks.map((c) => c.request.url)).toEqual([REMOTE + '/form-checks']);
    for (const c of checks) c.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    const validate = el.querySelector<HTMLButtonElement>('.sa-validate-exterior')!;
    expect(validate.classList).toContain('btn-dark');
    validate.click();
    await settle();
    el.querySelector<HTMLInputElement>('.modal input[name=choice][value=Yes]')!.click();
    await settle();
    el.querySelector<HTMLInputElement>('.modal .sa-choice-save')!.click();
    await settle();
    const req = http.expectOne(REMOTE + '/site-exterior/validate');
    expect(req.request.body).toEqual({ isVerified: 'Yes', remarks: 'All good' });
    req.flush({ message: 'Saved' });
    await settle();
    http.expectOne(API).flush(onsite());
    await settle();
    http.expectOne(REMOTE).flush(remote());
    await settle();
    for (const c of http.match((q) => q.url.endsWith('/form-checks'))) c.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    expect(el.querySelector('.modal')).toBeNull();
  });

  // 2026-12-21 (the user: "Why validate button is there for desktop picture during site?", chose "Move to Site column").
  it('validates a declared product not photographed at site from the Site view, never under the desktop row', async () => {
    const washer = { id: 22, source: 'da' as const, productName: 'Washer', exported: 'Yes', photoUrl: FILES + 'w.jpg', descriptionUrl: null, descriptionKind: null,
      isVerified: 'Yes', assessorRemarks: 'Desk ok', isSaVerified: null, saAssessorRemarks: null, photos: [] };
    await openAssessor(onsite({ products: [details().products[0], washer] }), remote());
    tab('Basic Information');
    await settle();
    for (const c of http.match((q) => q.url.endsWith('/form-checks'))) c.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    await settle();
    const g = el.querySelector('[data-group="products"]')!;
    // The Desktop view: both declared products with the desktop assessor's verdict only.
    const da = g.querySelector('.zb-da')!;
    expect([...da.querySelectorAll('tbody b')].map((b) => b.textContent!.trim())).toEqual(['Bolt', 'Washer']);
    expect(da.querySelector('.sa-validate-product')).toBeNull();
    expect(da.querySelector('[data-site-check]')).toBeNull();
    // The Site view: the photographed Bolt in the site table (its own Validate there), the Washer in the list below with Validate.
    const sa = g.querySelector('.zb-sa')!;
    expect([...sa.querySelectorAll('[data-products="sa"] tbody b')].map((b) => b.textContent!.trim())).toEqual(['Bolt']);
    const un = sa.querySelector('[data-unphotographed]')!;
    expect([...un.querySelectorAll('tbody b')].map((b) => b.textContent!.trim())).toEqual(['Washer']);
    const validate = un.querySelector<HTMLButtonElement>('.sa-validate-product')!;
    expect(validate.textContent!.trim()).toBe('Validate');
    expect(validate.classList).toContain('btn-dark');
    validate.click();
    await settle();
    expect(el.querySelector('.modal')!.textContent).toContain('Washer');
  });

  it('asks the server before the final submit and shows what is missing above the button', async () => {
    await openAssessor(onsite(), remote());
    tab('Parameters');
    await settle();
    el.querySelector<HTMLButtonElement>('.submit-bar .final-submit')!.click();
    await settle();
    http.expectOne(REMOTE + '/final-submit/check').flush({ allowed: false, message: 'Answer every checkpoint.', raisesNc: false });
    await settle();
    expect(el.querySelector('[data-submit-gate]')!.textContent).toContain('Answer every checkpoint.');
    el.querySelector<HTMLButtonElement>('.sa-final-submit')!.click();
    await settle();
    http.expectOne(REMOTE + '/final-submit/check').flush({ allowed: true, message: null, raisesNc: false, checklist: [] });
    await settle();
    expect(el.querySelector('.modal .submit')).not.toBeNull();

    // 2026-12-17 (certification test: no message after the NC 5 submit): the server's outcome shows as soon as it answers.
    const comments = el.querySelector<HTMLTextAreaElement>('#saFinalComments')!;
    comments.value = 'NC 5 reviewed';
    comments.dispatchEvent(new Event('input'));
    el.querySelector<HTMLInputElement>('#saFinalConfirm')!.click();
    await settle();
    el.querySelector<HTMLInputElement>('.modal .submit')!.click();
    await settle();
    const message = 'Assessment submitted. The NCs were not closed in NC 5, the last NC round: the case is partially rejected.';
    http.expectOne(REMOTE + '/final-submit').flush({ message });
    await settle();
    expect(TestBed.inject(ToastService).toasts().map((x) => x.title)).toContain(message);
    // The page reloads after the submit.
    http.expectOne(API).flush(onsite());
    await settle();
    for (const r of http.match((q) => q.url === REMOTE)) r.flush(remote());
    await settle();
    for (const c of http.match((q) => q.url.endsWith('/form-checks'))) c.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  // 2026-12-29 (the user): the co-assessor edits the own parameters and final submits them; the lead waits for that.
  const CO = { name: 'C Two', sections: ['1'], required: true, submitted: false, submittedOn: null, remarks: null };
  it('lets the co-assessor answer and submit the own parameters only', async () => {
    await openAssessor(onsite(), remote({ permissions: { isLeadAssessor: false, canAssess: true }, coAssessor: CO }));
    expect(el.querySelector('.co-part')!.textContent).toContain('1 parameter(s) are allotted to you');
    expect(el.querySelector('.sa-final-submit')).not.toBeNull();
    expect(el.querySelector('.sa-validate-exterior, .sa-edit-meeting, .sa-validate-product')).toBeNull();
    expect(fixture.componentInstance['assesses']({ SectionCode: '1' })).toBe(true);
    expect(fixture.componentInstance['assesses']({ SectionCode: '2' })).toBe(false);
  });

  it("shows the lead that the co-assessor's part is waited for, and keeps those parameters read only", async () => {
    await openAssessor(onsite(), remote({ coAssessor: CO }));
    expect(el.querySelector('.co-part')!.textContent).toContain('Waiting for co-assessor C Two to final submit');
    expect(fixture.componentInstance['assesses']({ SectionCode: '1' })).toBe(false);
    expect(fixture.componentInstance['assesses']({ SectionCode: '2' })).toBe(true);
  });

  it('offers "Edit my part again" after the co-assessor submitted', async () => {
    await openAssessor(onsite(), remote({ permissions: { isLeadAssessor: false, canAssess: false }, coAssessor: { ...CO, submitted: true, submittedOn: '29 Dec 2026, 10:00 AM', remarks: 'Mine done' } }));
    expect(el.querySelector('.co-part')!.textContent).toContain('Mine done');
    expect(el.querySelector('.sa-final-submit')).toBeNull();
    (el.querySelector('.co-reopen') as HTMLButtonElement).click();
    http.expectOne(REMOTE + '/final-submit/reopen').flush({ message: 'ok' });
    await settle();
    http.expectOne(API).flush(onsite());
    await settle();
    for (const r of http.match((q) => q.url === REMOTE)) r.flush(remote());
    await settle();
    for (const c of http.match((q) => q.url.endsWith('/form-checks'))) c.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
  });

  it('keeps a co-assessor without parameters read only, and the page read only when the site assessment API refuses', async () => {
    await openAssessor(onsite(), remote({ permissions: { isLeadAssessor: false, canAssess: false }, coAssessor: { ...CO, sections: [], required: false } }));
    expect(el.querySelector('.co-part')!.textContent).toContain('No parameter is allotted to you');
    expect(el.querySelector('.sa-final-submit')).toBeNull();
    fixture.destroy();
    fixture = TestBed.createComponent(SaDetailsPage);
    el = fixture.nativeElement;
    await openAssessor(onsite(), null);
    expect(el.querySelector('.sa-final-submit')).toBeNull();
    expect(el.querySelector('.sa-assessor-note')).toBeNull();
  });

  it('shows the NC rounds in one tab with a round switch (2026-12-06)', async () => {
    const round = (nc: number, req: string) => ({ ncCount: nc, products: [], oldProducts: [], photos: [], options: [], subOptions: [], evidences: [], commentsId: 80 + nc, assessorComments: null,
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: 200 + nc, SectionCode: '1', RequirementCode: req, SaConformance: null, PreviousAssessorRemarks: 'Open', MsmeComments: '' }] });
    await open(details({ msme: { ...details().msme, NcCount: 2 }, ncRounds: [round(1, '1'), round(2, '2')] as SaDetails['ncRounds'] }));
    expect(Array.from(el.querySelectorAll('.nav-link')).filter((b) => b.textContent!.includes('NC')).map((b) => b.textContent!.trim())).toEqual(['NC rounds']);
    tab('NC rounds');
    await settle();
    // The latest round first, the other a click away.
    expect(el.querySelector('.zc-round.on')!.textContent!.trim()).toBe('Round 2');
    // 2026-12-16: the heading is the tab's ("NC rounds"); the round is the chip.
    expect(el.querySelector('.tab-title h4')!.textContent!.trim()).toBe('NC rounds');
    el.querySelector<HTMLButtonElement>('[data-round="1"]')!.click();
    await settle();
    expect(el.querySelector('.zc-round.on')!.textContent!.trim()).toBe('Round 1');
    expect(el.querySelector('.tab-title .numberCircle')!.textContent!.trim()).toBe('10');
    expect([...el.querySelectorAll('[data-nc-filter] b')].map((b) => b.textContent!.trim())).toEqual(['1', '1', '0']);
  });

  it('shows the NC round checkpoints with the answer that raised them next to the review (2026-12-11)', async () => {
    const round = { ncCount: 1, products: [], oldProducts: [], photos: [], options: [], subOptions: [], commentsId: 81, assessorComments: null,
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: 211, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, PreviousAssessorRemarks: 'Not displayed', MsmeComments: 'Done' }],
      evidences: [{ Id: 1, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Notice board', NcCount: 1, SyncedDate: 'May 3', FileUrl: FILES + 'nc/2.pdf' }] };
    const cp = (id: number, req: number, site: Checkpoint['site'], optionCode = '1'): Checkpoint => ({ id, requirementId: req, optionCode, text: 'Policy displayed', actions: ['Put it on the notice board'], evidences: [],
      desktop: null, site, baseline: null, review1: null, review2: null });
    await open(details({
      msme: { ...details().msme, NcCount: 1, Nc1Raised: '2026-12-04', NcFinalClosureDt: '2027-02-02' },
      ncRounds: [round] as SaDetails['ncRounds'],
      checkpoints: [cp(603, 11, { value: 'Yes', actions: [], remarks: null }, '0'), cp(601, 11, { value: 'No', actions: ['Put it on the notice board'], remarks: null }),
        cp(604, 211, null, '0'), cp(602, 211, null)],
    }));
    tab('NC rounds');
    await settle();
    // 2026-12-16 (the user: "please remove highlighted part"): no dates line and no message under the round chips.
    expect(el.querySelector('[data-nc-strip]')).toBeNull();
    expect(el.querySelector('[data-nc-banner]')).toBeNull();
    // 2026-12-15 (the user: "in parameter section you have to remove the desktop"): only the round's review side, and only the
    // checkpoint that raised the NC (601 answered No at the site), with its number in the requirement.
    const cards = el.querySelectorAll('.zp-round [data-checkpoint]');
    expect(cards.length).toBe(1);
    const card = cards[0];
    expect(card.querySelector('.cpk-num')!.textContent!.trim()).toBe('1.2.2');
    // 2026-12-15 (approved NC design "step by step"): left the site assessment that raised it (green), right the round (amber).
    const raised = card.querySelector('[data-side="desktop"]')!;
    expect(raised.getAttribute('data-tone')).toBe('site');
    expect(raised.classList).toContain('cpk-sa');
    expect(raised.querySelector('.cpk-st-h')!.textContent).toContain('Site assessment');
    expect(raised.querySelector('[data-answer-chip]')!.textContent).toContain('No');
    const review = card.querySelector('[data-side="site"]')!;
    expect(review.classList).toContain('cpk-nc');
    expect(review.querySelector('.cpk-st-h')!.textContent).toContain('NC 1 reply and review');
    expect(review.querySelector('[data-evidence-row] .cpk-evn')!.textContent).toContain('Notice board');
    expect(review.querySelector('[data-side-comment]')!.textContent).toContain('Done');
    expect(review.querySelector('[data-not-answered]')).not.toBeNull();
    // The way through the rounds under the text: Site No, then NC 1.
    const hist = card.querySelector('[data-cp-history]')!.textContent!;
    expect(hist).toContain('Site');
    expect(hist).toContain('NC 1');
    // 2026-12-16 (the user: "If check point remark is already there then why summary is there in bottom. Please remove"): a
    // requirement with checkpoints has no foot (raised with, reply, assessor remarks); the checkpoint cards hold them.
    expect(el.querySelector('.zp-round .zp-foot')).toBeNull();
    expect(el.querySelector('.zp-round [data-nc-raised]')).toBeNull();
    expect(el.querySelector('.zp-round [data-nc-reply]')).toBeNull();
    // The requirement's conformance comes from its checkpoints: no conformance box under it.
    expect(el.querySelector('.zp-round .zp-conf')).toBeNull();
  });

  it('shows NC 2 waiting for the unit: the NC 1 review on the left, the answer locked, the rounds in the history (2026-12-15)', async () => {
    const req = (id: number) => ({ Id: id, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, PreviousAssessorRemarks: 'Not displayed', MsmeComments: id === 211 ? 'Put up' : null });
    const round = (nc: number, id: number) => ({ ncCount: nc, products: [], oldProducts: [], options: [], subOptions: [], commentsId: 80 + nc, assessorComments: null,
      photos: nc === 2 ? [{ id: 5, name: 'Ext', url: null, createdDate: null, isVerified: null, assessorRemarks: null }] : [],
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }], requirements: [req(id)],
      evidences: nc === 1 ? [{ Id: 1, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Notice board', NcCount: 1, SyncedDate: 'May 3', FileUrl: FILES + 'nc/2.pdf' }] : [] });
    const cp = (id: number, reqId: number, site: Checkpoint['site']): Checkpoint => ({ id, requirementId: reqId, optionCode: '1', text: 'Policy displayed', actions: ['Put it on the notice board'], evidences: [],
      desktop: null, site, baseline: null, review1: null, review2: null });
    await open(details({
      msme: { ...details().msme, CertificationStatus: 4, NcCount: 2, Nc1Raised: '2026-12-01', Nc1Submitted: '2026-12-05', Nc2Raised: '2026-12-08', NcFinalClosureDt: '2099-01-01' },
      ncRounds: [round(1, 211), round(2, 311)] as SaDetails['ncRounds'],
      checkpoints: [cp(601, 11, { value: 'No', actions: ['Put it on the notice board'], remarks: null }),
        cp(602, 211, { value: 'Partial', actions: ['Put it on the notice board'], remarks: 'Half done' }), cp(603, 311, null)],
    }));
    tab('NC rounds');
    await settle();
    el.querySelector<HTMLButtonElement>('.zc-round[data-round="2"]')!.click();
    await settle();
    // 2026-12-16 (the user: "Rest round should be visible only after they raised"): only the raised rounds have a chip.
    expect([...el.querySelectorAll('.zc-round')].map((c) => c.getAttribute('data-round'))).toEqual(['1', '2']);
    const card = el.querySelector('.zp-round [data-checkpoint]')!;
    const left = card.querySelector('[data-side="desktop"]')!;
    expect(left.getAttribute('data-tone')).toBe('nc-prev');
    expect(left.querySelector('.cpk-st-h')!.textContent).toContain('NC 1 review');
    expect(left.querySelector('[data-answer-chip]')!.textContent).toContain('Partial');
    expect(left.querySelector('[data-evidence-row] .cpk-evn')!.textContent).toContain('Notice board');
    expect(left.querySelector('[data-side-comment]')!.textContent).toContain('Put up');
    const right = card.querySelector('[data-side="site"]')!;
    expect(right.querySelector('[data-side-badge]')!.textContent).toContain('Waiting for the unit');
    expect(right.querySelector('[data-side-note]')!.textContent).toContain('Opens when the unit submits');
    expect(right.querySelectorAll('.cpk-opt[disabled]').length).toBe(3);
    expect(card.querySelector('[data-cp-status]')!.textContent).toContain('Waiting');
    // 2026-12-22 (approved NC review design): one row per round in the "Conformance by round" box.
    expect([...card.querySelectorAll('[data-cp-history] [data-cp-step]')].map((x) => x.querySelector('[data-step-name]')!.textContent!.trim() + ': '
      + x.querySelector('[data-step-value]')!.textContent!.trim())).toEqual(['Site assessment: No', 'NC 1: Partial', 'NC 2 · now: Waiting']);
    // Site exterior raised again but not sent yet: its row, with the NC 1 photos on the left.
    const items = el.querySelector('zed-basic-compare[data-round-items]')!;
    expect(items.querySelector('.zb-side')!.parentElement!.parentElement!.textContent).toContain('NC 1 reply');
    expect(items.querySelector('[data-nc-not-sent]')).not.toBeNull();
  });

  // 2026-12-21: the ZED MSME app replies per checkpoint (live photos and a comment); an older reply stays per requirement.
  it('shows a checkpoint\'s own NC reply on its card and on the next round\'s left side; others keep the requirement reply (2026-12-21)', async () => {
    const req = (id: number) => ({ Id: id, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, PreviousAssessorRemarks: 'Not displayed', MsmeComments: id === 211 ? 'Put up' : null });
    const round = (nc: number, id: number) => ({ ncCount: nc, products: [], oldProducts: [], options: [], subOptions: [], commentsId: 80 + nc, assessorComments: null, photos: [],
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }], requirements: [req(id)],
      evidences: nc === 1 ? [{ Id: 1, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Notice board', NcCount: 1, SyncedDate: 'May 3', FileUrl: FILES + 'nc/2.pdf' }] : [] });
    const cp = (id: number, reqId: number, optionCode: string, site: Checkpoint['site']): Checkpoint => ({ id, requirementId: reqId, optionCode, text: 'Policy displayed ' + optionCode,
      actions: [], evidences: [], desktop: null, site, baseline: null, review1: null, review2: null });
    const no = { value: 'No' as const, actions: [], remarks: null };
    const partial = { value: 'Partial' as const, actions: [], remarks: null };
    await open(details({
      msme: { ...details().msme, CertificationStatus: 4, NcCount: 2, Nc1Raised: '2026-12-01', Nc1Submitted: '2026-12-05', Nc2Raised: '2026-12-08', NcFinalClosureDt: '2099-01-01' },
      ncRounds: [round(1, 211), round(2, 311)] as SaDetails['ncRounds'],
      checkpoints: [cp(601, 11, '1', no), cp(605, 11, '2', no), cp(602, 211, '1', partial), cp(606, 211, '2', partial), cp(603, 311, '1', null), cp(607, 311, '2', null)],
      ncCheckpointReplies: [
        { ncCount: 1, sectionCode: '1', requirementCode: '02', optionCode: ' 1 ', comment: 'Board put up at the gate', repliedOn: '2026-12-05T09:00:00',
          photos: [{ url: FILES + 'nc/cp/1.jpg', takenAt: '2026-12-05T08:55:00', latitude: null, longitude: null }] },
        // Another round's reply of the same checkpoint: not round 1's.
        { ncCount: 3, sectionCode: '1', requirementCode: '2', optionCode: '2', comment: 'Later', repliedOn: null, photos: [] },
      ],
    }));
    tab('NC rounds');
    await settle();
    el.querySelector<HTMLButtonElement>('.zc-round[data-round="1"]')!.click();
    await settle();
    const names = (side: Element) => [...side.querySelectorAll('[data-evidence-row] .cpk-evn b')].map((b) => b.textContent!.trim());
    const own = el.querySelector('.zp-round [data-checkpoint="602"] [data-side="site"]')!;
    expect(names(own)).toEqual(['Photo 1', 'Notice board']);
    expect(own.querySelector('[data-evidence-row]')!.getAttribute('data-evidence-row')).toBe('photo');
    expect(own.querySelector('.cpk-tag')!.textContent!.trim()).toBe('All checkpoints of the requirement');
    expect(own.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Board put up at the gate');
    own.querySelector<HTMLButtonElement>('[data-evidence-row="photo"] .cpk-view')!.click();
    await settle();
    expect(el.querySelector<HTMLImageElement>('.preview-img')!.getAttribute('src')).toBe(FILES + 'nc/cp/1.jpg');
    el.querySelector<HTMLButtonElement>('.modal .btn-close')?.click();
    await settle();
    const old = el.querySelector('.zp-round [data-checkpoint="606"] [data-side="site"]')!;
    expect(names(old)).toEqual(['Notice board']);
    expect(old.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Put up');

    // NC 2: the left side is round 1's review with that checkpoint's own reply.
    el.querySelector<HTMLButtonElement>('.zc-round[data-round="2"]')!.click();
    await settle();
    const left = el.querySelector('.zp-round [data-checkpoint="603"] [data-side="desktop"]')!;
    expect(left.querySelector('.cpk-st-h')!.textContent).toContain('NC 1 review');
    expect(names(left)).toEqual(['Photo 1', 'Notice board']);
    expect(left.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Board put up at the gate');
    const leftOld = el.querySelector('.zp-round [data-checkpoint="607"] [data-side="desktop"]')!;
    expect(names(leftOld)).toEqual(['Notice board']);
    expect(leftOld.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Put up');
  });

  // 2026-12-15 (the user: "if the NC file is not closed by the applicant during the stipulated timeline, it will be rejected and go
  // to the partial rejection ... If agency or admin have not reviewed the case, it will be rejected after that stipulated time").
  const ncCase = (msme: Record<string, unknown>, extra: Partial<SaDetails> = {}) => {
    const round = (nc: number, id: number) => ({ ncCount: nc, products: [], oldProducts: [], options: [], subOptions: [], commentsId: 80 + nc, assessorComments: null, photos: [], evidences: [],
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: id, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, PreviousAssessorRemarks: 'Not displayed', MsmeComments: null }] });
    return details({ msme: { ...details().msme, Nc1Raised: '2026-12-01', Nc1Submitted: '2026-12-05', Nc2Raised: '2026-12-08', ...msme },
      ncRounds: [round(1, 211), round(2, 311)] as SaDetails['ncRounds'], ...extra });
  };

  it('uses the level\'s NC rounds: two chips, no message under them (2026-12-15, 2026-12-16)', async () => {
    await open(ncCase({ CertificationStatus: 14, NcCount: 2, NcFinalClosureDt: '2099-01-01' }, { ncRoundLimit: 2 }));
    tab('NC rounds');
    await settle();
    el.querySelector<HTMLButtonElement>('.zc-round[data-round="2"]')!.click();
    await settle();
    expect(el.querySelectorAll('.zc-round').length).toBe(2);
    expect(el.querySelector('[data-nc-banner]')).toBeNull();
    expect(el.querySelector('[data-partial-rejection]')).toBeNull();
  });

  it('shows a partial rejection with its review window over the review buttons (2026-12-15)', async () => {
    await open(ncCase({ CertificationStatus: 17, NcCount: 6, IsAutoReject: true, NcFinalClosureDt: '2020-01-01' },
      { partialRejection: { on: '2099-03-01T10:00:00', reviewBy: '2099-03-16T00:00:00', rejectsOn: '2099-03-17T00:00:00' } }));
    tab('NC rounds');
    await settle();
    el.querySelector<HTMLButtonElement>('.zc-round[data-round="2"]')!.click();
    await settle();
    const note = el.querySelector('[data-partial-rejection]')!.textContent!.replace(/\s+/g, ' ');
    expect(note).toContain('Partially rejected on');
    expect(note).toContain('sends the case back by');
    expect(note).toContain('the system rejects the case on');
    expect(note).toContain('mails the assessment report to the unit');
  });

  it('shows an NC never answered: the partial rejection in the header and overview, only the round raised, "Not answered by" (2026-12-17)', async () => {
    const empty = (nc: number) => ({ ncCount: nc, products: [], oldProducts: [], options: [], subOptions: [], commentsId: 0, assessorComments: null, photos: [], evidences: [], sections: [], requirements: [] });
    const r1 = { ...empty(1), sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: 211, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', SaConformance: null, PreviousAssessorRemarks: 'Not displayed', MsmeComments: null }] };
    await open(details({
      msme: { ...details().msme, CertificationStatus: 17, NcCount: 6, Nc1Status: 1, Nc1Raised: '2026-12-01', IsAutoReject: true },
      ncRounds: [r1, empty(2), empty(3), empty(4), empty(5)] as SaDetails['ncRounds'],
      partialRejection: { on: '2099-03-01T10:00:00', reviewBy: '2099-03-16T00:00:00', rejectsOn: '2099-03-17T00:00:00', ncDue: '2099-02-28T17:35:00' },
    }));
    expect(el.querySelector('zed-case-header [data-chip="result"]')!.textContent!.trim()).toBe('Partially rejected · review by 16 Mar 2099');
    expect(el.querySelector('[data-partial-rejection]')!.textContent).toContain('Partially rejected on 01 Mar 2099');
    tab('NC rounds');
    await settle();
    // NcCount 6 is the "past the rounds" marker: only round 1 was raised, and the tab opens on it (not an empty round 5).
    expect([...el.querySelectorAll('.zc-round')].map((c) => c.getAttribute('data-round'))).toEqual(['1']);
    // The NC's own date, as the mails and the app name it, not the day of the partial rejection.
    expect(el.querySelector('.zc-round.on')!.textContent).toContain('Not answered by 28 Feb 2099');
    expect(el.textContent).not.toContain('Reviewed');
  });

  it('lands the lead assessor on an answered NC round with its review actions', async () => {
    const round = {
      ncCount: 1, oldProducts: [], photos: [], options: [], subOptions: [], evidences: [], commentsId: 81, assessorComments: null,
      products: [{ id: 21, productName: 'Bolt', exported: 'No', photoUrl: null, descriptionUrl: null, descriptionKind: null, isSaVerified: null, saAssessorRemarks: 'Label missing', msmeRemarks: 'Added', ncCount: 1, productParentId: null }],
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', SaConformance: null, PreviousAssessorRemarks: 'Policy not displayed', MsmeComments: 'Displayed now' }],
    };
    await openAssessor(onsite({ msme: { ...ONSITE, CertificationStatus: 14 }, ncRounds: [round] as SaDetails['ncRounds'] }), remote({ nc: { round: 1, submitted: true } }));
    expect(el.querySelector('.tab-title h4')!.textContent!.trim()).toBe('NC rounds');
    expect(el.querySelector('.sa-review-nc')).toBeNull();
    expect(el.querySelector('.sa-nc-validate-product')).not.toBeNull();
    // 2026-12-15 (the user: "follow the original section's design"): the round's products as on the Basic information tab, one column.
    const items = el.querySelector('zed-basic-compare[data-round-items]')!;
    expect(items.querySelector('[data-q="productDetailsList"]')).not.toBeNull();
    expect(items.querySelector('[data-q="siteExteriorPhotos"]')).toBeNull();
    // 2026-12-16 (approved Option 2): the products in one block per side, the block's head naming it.
    expect(items.querySelector('.zb-stack')!.textContent).toContain('Raised at site assessment');
    expect(items.querySelector('.zb-stack')!.textContent).toContain('NC 1 reply');
    expect(items.querySelector('[data-nc-product-raised]')!.textContent).toContain('Bolt');
    expect(items.querySelector('[data-nc-product]')!.textContent).toContain('Label missing');
    expect(items.querySelector('[data-nc-product]')!.textContent).toContain('Added');
    expect(el.querySelector('.sa-nc-final-submit')!.classList).toContain('btn-dark');
    // 2026-12-11 (approved NC design): a requirement with checkpoints is answered on its checkpoint cards (the round's review side).
    expect(el.querySelector('.sa-nc-validate-requirement')).toBeNull();
    const review = el.querySelector('.zp-round [data-checkpoint] [data-side="site"]')!;
    expect(review.querySelector('.cpk-st-h')!.textContent).toContain('NC 1 reply and review');
    expect(review.querySelectorAll('[data-answer]').length).toBe(3);
    el.querySelector<HTMLButtonElement>('.sa-nc-validate-product')!.click();
    await settle();
    el.querySelector<HTMLInputElement>('.modal input[name=choice][value=Yes]')!.click();
    await settle();
    el.querySelector<HTMLInputElement>('.modal .sa-choice-save')!.click();
    await settle();
    const req = http.expectOne(REMOTE + '/products/21/validate');
    expect(req.request.body).toEqual({ isVerified: 'Yes', remarks: 'Label missing' });
    req.flush({ message: 'Saved' });
    await settle();
    http.expectOne(API).flush(onsite({ msme: { ...ONSITE, CertificationStatus: 14 }, ncRounds: [round] as SaDetails['ncRounds'] }));
    await settle();
    http.expectOne(REMOTE).flush(remote({ nc: { round: 1, submitted: true } }));
    await settle();
  });

  it('opens Bronze when the Admin gave it a remote or onsite visit', async () => {
    setAllLevels([
      { code: 'Bronze', name: 'Bronze', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 10 },
      { code: 'Silver', name: 'Silver', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 20 },
    ]);
    try {
      fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
      fixture.componentRef.setInput('certification', 'bronze');
      await settle();
      for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
      http.expectOne('/api/staff/site-review/ZEDMSME000001/Bronze');
    } finally {
      setAllLevels(null);
    }
  });

  it('does not call the API for an unknown level or a malformed ZED ID', async () => {
    // 2026-12-18: Bronze is not refused here any more (a Bronze case with a visit has one); the server decides by the case.
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Platinum');
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    http.expectNone((r) => r.url.startsWith('/api/staff/site-review'));
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Invalid request.');
  });

  it('explains a record that is not visible to the user', async () => {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Gold');
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    http.expectOne('/api/staff/site-review/ZEDMSME000001/Gold').flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('not allotted to you');
  });

  it('has no original certification tab on main', async () => {
    await open(details());
    expect(Array.from(el.querySelectorAll('.nav-link')).some((b) => b.textContent?.includes('Original'))).toBe(false);
  });
});

/** The Surveillance portal's page: the surveillance next to the original certification on main. */
describe('SaDetailsPage (surveillance)', () => {
  let fixture: ComponentFixture<SaDetailsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const tab = async (label: string) => {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => b.textContent?.trim() === label)!.click();
    await settle();
  };
  const panel = async (title: string) => {
    Array.from(el.querySelectorAll<HTMLElement>('.panel-black .panel-body')).find((b) => b.textContent?.trim().endsWith(title))!.click();
    await settle();
  };
  const panels = () => Array.from(el.querySelectorAll('.panel-black')).map((p) => p.textContent!.replace(/\s+/g, ' ').trim());
  /** Parameters tab: the names in the parameter list, and picking one. */
  const parameters = () => Array.from(el.querySelectorAll('.zp-nav-item')).map((i) => i.querySelector('.zp-num')!.textContent!.trim() + '. ' + i.querySelector('.zp-nav-name')!.textContent!.trim());
  const pick = async (name: string) => {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav-item')).find((i) => i.querySelector('.zp-nav-name')!.textContent!.trim() === name)!.click();
    await settle();
  };
  const edits = () => Array.from(el.querySelectorAll<HTMLInputElement>('input[type=button]')).filter((b) => b.value === 'Edit Remarks');
  /** Table rows as "header value" lines. */
  // 2026-12-02 (approved overview redesign): the overview's cells as "Label Value", one per cell (the old table's rows).
  // 2026-12-06 (approved design): the overview's record tables: each value after its label (an ID badge before the name).
  const rows = () => Array.from(el.querySelectorAll('zed-case-summary table.zc-kv td[data-cell]')).map((c) =>
    `${c.previousElementSibling!.textContent!.trim()} ${Array.from(c.childNodes).filter((n) => n.nodeType !== Node.COMMENT_NODE).map((n) => n.textContent!.replace(/\s+/g, ' ').trim()).filter(Boolean).join(' ')}`).join(' | ');

  /** Surveillance rows: requirement 11 is the surveillance copy of main's requirement R12 (section 1). */
  function surveillanceDetails(overrides: Partial<SaDetails> = {}): SaDetails {
    return details({
      msme: {
        ZedId: 'ZEDMSME000001', CertificationStatus: 15, NcCount: 1, AssessmentDate: 'September 1, 2026', CompletedOn: 'September 9, 2026',
        Nc1Raised: 'September 3, 2026', AgencyName: 'Agency SV', CertificationBodyUserId: 'AGENCYSV', SiteAssessorId: 'ASR1', SiteAssessorName: 'Lead One',
        SaAssessorRemarks: 'Surveillance summary',
      },
      location: { SurLatitude: '28.9', SurLongitude: '77.9' },
      saSelfies: [photo(FILES + 'surveillancemobileapi/SaPhotos/ZEDMSME000001/Silver/selfie.jpg', 'Msme Representative Selfie')],
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', IsAssessmentExcempted: null }],
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', RequirementId: 'R12', SaConformance: 'No', SaAssessorRemarks: 'Policy outdated', SaUpdatedDate: 'September 2, 2026', Photos: [] }],
      closeMeeting: { id: 72, comments: 'Closing remark', photos: [], participants: [] },
      surveillance: {
        meetingLink: 'https://meet.example.test/abc', recordingLinks: [{ url: 'https://rec.example.test/1', createdDate: 'May 01, 2026' }], hasOriginal: true,
        planSections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', AllotedAssessorId: 'ASR1', AllotedAssessorName: 'Lead One', AssessorRank: 'Lead Assessor' }],
      },
      ...overrides,
    });
  }

  function original(): SaOriginal {
    return {
      zedId: 'ZEDMSME000001', certification: 'Silver',
      msme: { ZedId: 'ZEDMSME000001', PUnitName: 'Original Unit', Certification: 'Silver', ModeOfAssessment: 'Onsite Assessment', AssessmentDate: 'May 5, 2025',
        CompletedOn: 'May 20, 2025', AgencyName: 'Original Agency', CertificationBodyUserId: 'AG0' },
      products: [], rawMaterials: [],
      sections: [
        { Id: 1, SectionCode: '1', SectionName: 'Leadership', SurveMandatories: 'Yes', IsAssessmentExcempted: 'No', AllotedAssessorId: 'ASR7', AllotedAssessorName: 'Original Lead', AssessorRank: 'Lead Assessor' },
        { Id: 2, SectionCode: '2', SectionName: 'Swachh Workplace', SurveMandatories: null, IsAssessmentExcempted: 'No' },
      ],
      requirements: [
        { Id: 101, SectionCode: '1', RequirementCode: '2', RequirementId: 'R12', SaConformance: 'Yes', SaAssessorRemarks: 'Original remark', SaUpdatedDate: 'May 6, 2025', Photos: [] },
        { Id: 102, SectionCode: '2', RequirementCode: '1', RequirementId: 'R21', SaConformance: 'Yes', SaAssessorRemarks: 'Clean', Photos: [] },
      ],
      options: [{ SectionCode: '1', RequirementCode: '2', OptionCode: '1', OptionName: 'Has a quality policy' }],
      subOptions: [], evidences: [],
      saSelfies: [photo(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/ASR7.jpg', 'Assessor Selfie')],
      saSiteExterior: [], siteTour: [photo(FILES + 'mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/3.jpg', 'Gate')],
      openMeeting: { id: 9, comments: 'Original opening', photos: [], participants: [] },
      closeMeeting: { id: 10, comments: 'Original closing', photos: [], participants: [] },
      location: { SaLatitude: '28.7', SaLongitude: '77.3' },
    };
  }

  async function open(data: SaDetails, withOriginal: SaOriginal | null = original()) {
    await TestBed.configureTestingModule({
      imports: [SaDetailsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: 'surveillance' }],
    }).compileComponents();
    fixture = TestBed.createComponent(SaDetailsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Silver');
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    http.expectOne(API).flush(data);
    await settle();
    if (withOriginal) {
      http.expectOne(API + '/original').flush(withOriginal);
      await settle();
    }
  }

  // 2026-11-22: the summary's same-PAN count asks for the units of the PAN (answered here when a test does not).
  afterEach(() => {
    for (const r of http.match((q) => q.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    flushBasicInfo(http);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
  });

  it('shows the agency the surveillance next to the original certification, without the original blocks', async () => {
    await open(surveillanceDetails({ saSiteExterior: [1, 2].map((n) => ({ ...photo(FILES + `surveillancemobileapi/SaPhotos/ZEDMSME000001/Silver/Site%20Exterior%20Photo%20${n}.jpg`, `Site Exterior Photo ${n}`), notConfirmed: n === 2 })) }));
    expect(Array.from(el.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).toEqual([
      'Assessment Overview', 'Assessment Plan', 'Attendance', 'Opening Meeting', 'Basic Information', 'Site Tour', 'Parameters', 'Closing Meeting', 'NC rounds',
    ]);
    const overview = rows();
    expect(overview).toContain('Unit Name Original Unit');
    expect(overview).toContain('Certification Date 20 May 2025');
    expect(overview).toContain('Mode of Assessment Remote Assessment');
    expect(overview).toContain('Surveillance Non-Conformance 1 Raised On 03 Sep 2026');
    expect(overview).toContain('Surveillance Agency Name AGENCYSV Agency SV');
    expect(overview).toContain('Surveillance Assessor Name ASR1 Lead One');
    expect(overview).not.toContain('Site Assessment Date');
    expect(overview).not.toContain('Original Agency');
    expect(el.querySelector<HTMLAnchorElement>('a[href="https://meet.example.test/abc"]')!.textContent).toContain('Click here to Join');
    expect(el.querySelector<HTMLAnchorElement>('a[href="https://www.google.com/maps?q=28.9,77.9"]')).not.toBeNull();

    await tab('Assessment Plan');
    expect(panels()).toEqual(['SURVEILLANCE ASSESSMENT PLAN']);
    expect(el.textContent).toContain('ASR1 Lead One');

    await tab('Basic Information');
    expect(el.querySelector('tr.site-assessment')).toBeNull();
    expect(el.querySelector('tr.surveillance-assessment')!.textContent).toContain('Msme Representative Selfie');
    // 2026-12-30: the assessor's two outside pictures, the second not confirmed as real.
    expect(Array.from(el.querySelectorAll('[data-photo-unconfirmed]')).map((c) => c.parentElement!.textContent)).toEqual(['Site Exterior Photo 2Not confirmed as real']);

    // Parameters: main's sections with SurveMandatories only; the first is shown, its status from the surveillance's result.
    await tab('Parameters');
    expect(parameters()).toEqual(['1. Leadership']);
    expect(el.querySelector('.zp-nav-item .zp-chip')!.textContent!.trim()).toBe('No');
    expect(el.textContent).toContain('Has a quality policy');
    expect(el.querySelector('.onsite-result')).toBeNull();
    const result = el.querySelector('.surveillance-result')!.textContent!.replace(/\s+/g, ' ');
    expect(result).toContain('Surveillance conformance');
    expect(result).toContain('Policy outdated');
    edits()[0].click();
    await settle();
    expect(el.querySelector<HTMLTextAreaElement>('#reviewRemarksText')!.value).toBe('Policy outdated');
    Array.from(el.querySelectorAll<HTMLInputElement>('input[type=button]')).find((b) => b.value === 'Update')!.click();
    await settle();
    const req = http.expectOne(REVIEW + '/remarks');
    expect(req.request.body).toEqual({ kind: 'requirement', id: 11, remarks: 'Policy outdated' });
    req.flush({ message: 'Remarks updated.' });
    await settle();
    http.expectOne(API).flush(surveillanceDetails());
    await settle();
    // A reload keeps the original certification.
    http.expectNone(API + '/original');
    expect(el.textContent).toContain('Surveillance summary');

    await tab('Closing Meeting');
    expect(panels()).toEqual(['SURVEILLANCE CLOSE MEETING']);
    expect(el.querySelector<HTMLAnchorElement>('a[href="https://rec.example.test/1"]')!.textContent).toContain('View Recording 1');
    expect(el.textContent).toContain('Closing remark');
    await panel('SURVEILLANCE CLOSE MEETING');
    expect(el.textContent).not.toContain('Closing remark');
  });

  it('shows MasterAdmin the ONSITE blocks and the site assessment of the original certification', async () => {
    await open(surveillanceDetails({ role: 'MasterAdmin', permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: false } }));
    const overview = rows();
    expect(overview).toContain('Site Assessment Date 05 May 2025');
    expect(overview).toContain('Agency Name AG0 Original Agency');
    expect(el.querySelector<HTMLAnchorElement>('a[href="https://www.google.com/maps?q=28.7,77.3"]')).not.toBeNull();

    await tab('Assessment Plan');
    expect(panels()).toEqual(['SURVEILLANCE ASSESSMENT PLAN', 'ONSITE ASSESSMENT PLAN']);
    expect(el.textContent).toContain('ASR7 Original Lead');
    await tab('Opening Meeting');
    expect(panels()).toEqual(['SURVEILLANCE OPEN MEETING', 'ONSITE OPEN MEETING']);
    expect(el.textContent).toContain('Original opening');
    await tab('Site Tour');
    expect(panels()).toEqual(['SURVEILLANCE SITE TOUR', 'ONSITE SITE TOUR']);
    await tab('Basic Information');
    expect(el.querySelector('tr.site-assessment')!.textContent).toContain('Assessor Selfie');
    await tab('Closing Meeting');
    expect(panels()).toEqual(['SURVEILLANCE CLOSE MEETING', 'CLOSE MEETING']);

    await tab('Parameters');
    expect(parameters()).toEqual(['1. Leadership', '2. Swachh Workplace']);
    expect(el.querySelector('.onsite-result')!.textContent).toContain('Original remark');
    expect(el.querySelector('.surveillance-result')!.textContent).toContain('Policy outdated');
    await pick('Swachh Workplace');
    // Main's requirement without a surveillance result: only the original's block; no surveillance result, so Pending.
    expect(el.querySelectorAll('.onsite-result').length).toBe(1);
    expect(el.querySelector('.onsite-result')!.textContent).toContain('Clean');
    expect(el.querySelectorAll('.surveillance-result').length).toBe(0);
    expect(Array.from(el.querySelectorAll('.zp-nav-item .zp-chip')).map((c) => c.textContent!.trim())).toEqual(['No', 'Pending']);
    expect(edits().length).toBe(0);
  });

  it('lists the surveillance sections for QC, without the original certification', async () => {
    await open(surveillanceDetails({ role: 'QC', permissions: { review: NO_REVIEW, canWithdrawExemption: false, assessorOnCurrentPortal: false } }), null);
    http.expectNone(API + '/original');
    await tab('Parameters');
    expect(parameters()).toEqual(['1. Leadership']);
    expect(el.querySelector('.surveillance-result')!.textContent).toContain('Policy outdated');
  });
});
