import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { PRINT_PAGE, ReportPageView } from './report-page';
import { sampleDetail } from '../milestone-report/milestone-report.sample';
import { ReportPage, reportApiUrl, reportRoute } from './report.api';

const base: ReportPage = {
  kind: 'assessment',
  title: 'Assessment Report',
  zedId: 'ZEDMSME000001',
  recordId: 'ZEDMSME000001',
  level: 'Silver',
  levelName: 'Silver',
  badge: null,
  draft: false,
  rejected: false,
  footer: 'ZEDMSME000001 / ASSESSMENT REPORT',
  fileName: 'ZEDMSME000001_Silver_Assessment_Report',
  unit: {
    name: 'Shree Precision Components', place: 'Pune, Maharashtra', udyam: 'UDYAM-MH-26-0000000', enterpriseType: 'Small', nic: '28',
    address: 'Plot 12, MIDC Bhosari', latitude: '18.6298', longitude: '73.8478', mapImage: null,
  },
  result: { tone: 'ok', heading: 'Certified: ZED Silver', detail: 'Certificate ZED/S/2026/000123 · valid till November 13, 2029' },
  facts: [
    { value: '3', label: 'Requirements assessed', tone: '' },
    { value: '2', label: 'Conformed', tone: 'g' },
    { value: '1', label: 'NCs raised', tone: 'r' },
    { value: '1', label: 'NC rounds', tone: 'a' },
  ],
  journey: [{ label: 'Certification date', value: 'November 14, 2026' }],
  sectionResults: [
    { code: '1', name: 'Leadership', conformed: 2, total: 2, exempted: false },
    { code: '2', name: 'Quality Management', conformed: 0, total: 1, exempted: false },
    { code: '3', name: 'Supplier quality', conformed: 0, total: 0, exempted: true },
  ],
  sitePhotos: [{ url: '/api/report-pages/photo?t=abc', caption: 'Site Exterior Picture' }],
  products: [{ name: 'CNC shafts', exported: 'Yes', photo: '/api/report-pages/photo?t=p1', descriptionPhoto: null, descriptionNote: null, verified: 'Yes', tone: 'y', remarks: '' }],
  unitInfo: [{ label: 'Energy sources', value: 'Grid, Solar' }],
  rawMaterials: [],
  findings: [
    {
      code: '2', name: 'Quality Management', exempted: false, ofi: 'Move the calibration register to the ERP.',
      requirements: [{
        code: '2.1', name: 'Calibration of measuring instruments', result: 'NC raised', tone: 'n', remarks: 'Two calipers past due date.',
        checkpoints: [
          { code: '1', text: 'Calibration list kept', subOptions: [], answer: 'Yes', desktop: 'Yes', visit: 'Yes' },
          { code: '2', text: 'Due dates tracked', subOptions: [], answer: 'No', desktop: 'Yes', visit: 'No', note: 'Two calipers overdue' },
        ],
        desktopRemarks: 'List uploaded.', visitRemarks: 'Two calipers past due date.',
      }],
    },
  ],
  ncRounds: [{ round: 1, products: [], items: [{ code: '2.1', requirement: 'Calibration of measuring instruments', remarks: 'Calibrated.', status: 'Closed', tone: 'y', unitResponse: 'Both calipers calibrated; certificates uploaded.' }] }],
  ncClosed: true,
  milestone: null,
  wayForward: ['Apply for the ZED Gold level when ready.'],
  disclaimer: ['This is an electronically generated report.'],
  verify: { url: 'https://loginzed.msme.gov.in/Verify/SC/AB12', qrImage: 'data:image/png;base64,AAAA' },
  storedPdf: null,
  dated: { label: 'Certified on', value: 'November 14, 2026' },
  flow: { code: 'DesktopOnsite', label: 'Desktop + Onsite assessment', steps: ['Desktop', 'Onsite'] },
  profile: { activity: 'Manufacturing', enterpriseType: 'Small', nic: [
    { digits: '2-digit', name: 'Division', code: '28', description: 'Manufacture of machinery and equipment n.e.c.' },
    { digits: '4-digit', name: 'Class', code: '2819', description: 'Manufacture of other general-purpose machinery' },
    { digits: '5-digit', name: 'Sub-class', code: '28199', description: '' },
  ] },
  basicInfo: [
    { label: 'Key Domestic Customers', unit: 'Tata Motors', assessor: 'Tata Motors, Mahindra' },
    { label: 'Energy Source(s) used', unit: 'Electricity, Solar', assessor: 'Solar, Electricity' },
  ],
  productDetails: [
    { no: 1, name: 'CNC shafts', inUnit: true, inVisit: true, rows: [{ label: 'Monthly manufacturing capacity', unit: '500 Metric Ton', assessor: '450 Metric Ton' }] },
    { no: 2, name: 'Pump cover', inUnit: true, inVisit: false, rows: [{ label: 'Monthly manufacturing capacity', unit: '2000 Number', assessor: null }] },
  ],
  steps: [
    { kind: 'submitted', date: 'October 1, 2026', who: '', round: 0, tone: '' },
    { kind: 'Desktop', date: 'October 9, 2026', who: 'A. Desk', round: 0, tone: '' },
    { kind: 'Onsite', date: 'October 20, 2026', who: 'L. Lead', round: 0, tone: '' },
    { kind: 'nc', date: '', who: '', round: 1, tone: 'y' },
    { kind: 'certified', date: 'November 14, 2026', who: 'ZED/S/2026/000123', round: 0, tone: 'y' },
  ],
  team: [{ label: 'agency', value: 'Sample Agency' }, { label: 'Desktop', value: 'A. Desk' }, { label: 'Onsite', value: 'L. Lead' }, { label: 'surveillanceDue', value: 'May 14, 2028' }],
  finalRemarks: [{ step: 'Desktop', text: 'Documents adequate.' }, { step: 'Onsite', text: '' }],
  certificate: { number: 'ZED/S/2026/000123', date: 'November 14, 2026', validTill: 'November 13, 2029', surveillanceDue: 'May 14, 2028' },
};

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('Report page', () => {
  let printed: number;
  /** The document title while the print dialog was open (the PDF's suggested file name). */
  let titles: string[];

  async function open(inputs: Record<string, string | undefined>) {
    printed = 0;
    titles = [];
    await TestBed.configureTestingModule({
      imports: [ReportPageView],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: PRINT_PAGE, useValue: () => { printed++; titles.push(document.title); } }],
    }).compileComponents();
    const fixture = TestBed.createComponent(ReportPageView);
    for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
    const http = TestBed.inject(HttpTestingController);
    await settle(fixture);
    return { fixture, http, el: fixture.nativeElement as HTMLElement };
  }

  it('opens when the router sets the inputs the address does not carry to undefined', async () => {
    // withComponentInputBinding: /msme/report/assessment/Bronze has no t, zedId, record or milestone.
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Bronze', t: undefined, zedId: undefined, record: undefined, milestone: undefined });
    http.expectOne('/api/msme/certification-documents/Bronze/report/page').flush(base);
    await settle(fixture);
    expect(el.textContent).not.toContain('This report address is not valid.');
    expect(el.querySelectorAll('.rv-page').length).toBeGreaterThan(0);
  });

  it('names ZED-X once in the title, never "ZED ZED-X"', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'ZEDX' });
    http.expectOne('/api/msme/certification-documents/ZEDX/report/page').flush({ ...base, level: 'ZEDX', levelName: 'ZED-X' });
    await settle(fixture);
    expect(el.querySelector('.rp-title')!.textContent).toContain('Assessment Report · ZED-X');
    expect(el.textContent).not.toContain('ZED ZED-X');
  });

  it('lays the assessment report out by the case\'s own flow (2026-12-01, v3): cover, about, unit profile, summary, basic information, parameters', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Silver' });
    http.expectOne('/api/msme/certification-documents/Silver/report/page').flush(base);
    await settle(fixture);
    // 2026-12-29: the details of each product, the unit's beside the assessor's.
    expect([...el.querySelectorAll('.rv-pd .rv-pd-h')].map((x) => x.textContent!.trim())).toEqual(['Product 1: CNC shafts', 'Product 2: Pump cover']);
    expect([...el.querySelectorAll('.rv-pd tbody tr:last-child td')].map((x) => x.textContent!.trim())).toEqual(
      ['Monthly manufacturing capacity', '500 Metric Ton', '450 Metric Ton', 'Monthly manufacturing capacity', '2000 Number', 'Not captured at the site']);

    expect(el.querySelector('.rp-title')!.textContent).toContain('Assessment Report · ZED Silver');
    expect([...el.querySelectorAll('.rp-toc button')].map((b) => b.textContent!.trim()))
      .toEqual(['Cover', 'About', 'Unit details', 'Summary', 'Basic information', 'Findings', 'Non-conformances', 'Way forward']);
    expect(el.querySelector('.rv-cover')).not.toBeNull();
    expect([...el.querySelectorAll('.rv-page')].map((p) => p.id)).toEqual(['rv-about', 'rv-unit', 'rv-summary', 'rv-basic', 'rv-findings', 'rv-nc', 'rv-way']);
    // Cover: the flow and only the assessors the case had.
    const cover = el.querySelector('.rv-cover')!.textContent!;
    expect(cover).toContain('Desktop + Onsite assessment');
    expect(cover).toContain('Onsite assessor (lead)');
    expect(cover).not.toContain('Next surveillance due');
    // Unit profile: Manufacturing / Service and the NIC chain 2 → 4 → 5 digits.
    expect(el.querySelector('.rv-tag')!.textContent!.trim()).toBe('Manufacturing');
    expect([...el.querySelectorAll('.rv-nic-c')].map((c) => c.textContent!.trim())).toEqual(['28', '2819', '28199']);
    expect(el.querySelectorAll('.rv-nic-s')[2].textContent).toContain('Description not saved');
    // Summary: the journey by the flow, the score ring.
    expect([...el.querySelectorAll('.rv-journey b')].map((b) => b.textContent!.trim()))
      .toEqual(['Application submitted', 'Desktop assessment', 'Onsite assessment', 'NC round 1', 'Certified']);
    expect(el.querySelector('.rv-donut text')!.textContent!.trim()).toBe('67%');
    // Basic information: the unit's answer next to the onsite assessor's; the order of several answers does not matter.
    const rows = [...el.querySelectorAll('#rv-basic tbody tr')];
    expect(rows[0].classList).toContain('rv-diff');
    expect(rows[0].textContent).toContain('Differs');
    expect(rows[1].textContent).toContain('Same');
    expect(el.querySelector('#rv-basic thead')!.textContent).toContain('Onsite assessor');
    // Parameters: a card per parameter, a column per step, the checkpoint note, the remarks labelled by step, the OFI.
    expect([...el.querySelectorAll('.rv-cp thead th')].map((t) => t.textContent!.trim())).toEqual(['Checkpoint', 'Desktop', 'Onsite']);
    const second = el.querySelectorAll('.rv-cp tbody tr')[1];
    expect([...second.querySelectorAll('.rv-pill')].map((p) => p.textContent!.trim())).toEqual(['Yes', 'No']);
    expect(second.querySelector('.rv-cp-note')!.textContent).toContain('Two calipers overdue');
    expect([...el.querySelectorAll('.rv-rq .rv-rbox small')].map((x) => x.textContent!.trim()))
      .toEqual(['Desktop assessor’s remark', 'Onsite assessor’s remark']);
    expect(el.querySelector('.rv-pc-h')!.textContent).toContain('0 of 1 conformed');
    expect(el.querySelector('.rv-ofi')!.textContent).toContain('Move the calibration register');
    expect(el.querySelector('#rv-findings')!.textContent).toContain('No remark given');
    // NC round: the finding, the unit's corrective action, the assessor's review.
    const nc = [...el.querySelectorAll('.rv-nci .rv-rbox')].map((b) => b.textContent!.trim());
    expect(nc[0]).toContain('Two calipers past due date.');
    expect(nc[1]).toContain('Both calipers calibrated');
    expect(nc[2]).toContain('Calibrated.');
    expect(el.querySelector('.rv-allclosed')!.textContent).toContain('All non-conformances closed');
    expect((el.querySelector('.rv-photos img') as HTMLImageElement).getAttribute('src')).toBe('/api/report-pages/photo?t=abc');
    expect((el.querySelector('.rv-verify img') as HTMLImageElement).getAttribute('src')).toBe('data:image/png;base64,AAAA');
    // The printed pages' running header and footer.
    const style = document.getElementById('zed-report-print')!.textContent!;
    expect(style).toContain('ZEDMSME000001  ·  Assessment Report  ·  ZED Silver');
    expect(style).toContain('Shree Precision Components');
    expect(el.querySelector('.zed-report')!.classList).not.toContain('is-draft');
    fixture.destroy();
    expect(document.getElementById('zed-report-print')).toBeNull();
    http.verify();
  });

  it('raises a later NC round with the review of the round before, not round 1\'s finding again (2026-12-17)', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Silver' });
    http.expectOne('/api/msme/certification-documents/Silver/report/page').flush({
      ...base,
      ncRounds: [
        { round: 1, products: [], items: [{ code: '2.1', requirement: 'Calibration of measuring instruments', remarks: 'Still open', status: 'Open', tone: 'r', unitResponse: 'One caliper sent for calibration.' }] },
        { round: 2, products: [], items: [{ code: '2.1', requirement: 'Calibration of measuring instruments', remarks: 'Calibrated.', status: 'Closed', tone: 'y', unitResponse: 'Both calipers calibrated.' }] },
      ],
    });
    await settle(fixture);
    const raised = [...el.querySelectorAll('.rv-ncr')].map((round) => round.querySelector('.rv-rbox.rv-warn')!.textContent!);
    expect(raised[0]).toContain('Two calipers past due date.');
    expect(raised[1]).toContain('Still open');
    expect(raised[1]).not.toContain('Two calipers past due date.');
    http.verify();
  });

  it('says why a rejected case was rejected and does not look like a certificate (2026-12-17)', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Bronze', record: 'ZEDMSME998371_D_48' });
    http.expectOne('/api/msme/certification-documents/Bronze/report/page?record=ZEDMSME998371_D_48').flush({
      ...base, level: 'Bronze', levelName: 'Bronze', rejected: true, badge: '/Images/bronze.png', verify: null,
      result: { tone: 'rej', heading: 'Rejected: ZED Bronze', detail: 'Rejected on December 17, 2026' },
      steps: [
        { kind: 'nc', date: 'December 17, 2026', who: '', round: 1, tone: 'n' },
        { kind: 'partial', date: 'December 17, 2026', who: '', round: 0, tone: 'n' },
        { kind: 'rejected', date: 'December 17, 2026', who: '', round: 0, tone: 'n' },
      ],
      ncRounds: [{ round: 1, products: [], items: [{ code: '2.1', requirement: 'Calibration of measuring instruments', remarks: '', status: 'Not answered by December 16, 2026', tone: 'n' }] }],
      ncClosed: false,
      rejection: { cause: 'notAnswered', round: 1, answerBy: 'December 16, 2026', partialOn: 'December 17, 2026', decision: 'system', reviewDays: 15, rejectedOn: 'December 17, 2026' },
    });
    await settle(fixture);
    const why = el.querySelector('.rv-hero-why')!.textContent!;
    expect(why).toContain('The unit did not answer NC round 1 by December 16, 2026.');
    expect(why).toContain('did not review the partial rejection within 15 days');
    expect([...el.querySelectorAll('.rv-journey b')].map((b) => b.textContent!.trim())).toEqual(['NC round 1', 'Partially rejected', 'Rejected']);
    // The level's mark greyed on the cover and the summary; the legend and the NC section say what failed.
    expect(el.querySelectorAll('.rv-mark-off').length).toBe(2);
    expect(el.querySelector('.rv-legend')!.textContent).toContain('Not conformed');
    expect(el.querySelector('.rv-legend')!.textContent).not.toContain('at first');
    expect(el.querySelector('#rv-nc')!.textContent).toContain('the application was rejected before they were closed');
    expect(el.querySelector('.rv-nci .rv-pill')!.textContent).toContain('Not answered by December 16, 2026');
    http.verify();
  });

  it('says the ZED team confirmed a rejection the Master Admin decided', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Bronze', record: 'ZEDMSME998371_D_48' });
    http.expectOne('/api/msme/certification-documents/Bronze/report/page?record=ZEDMSME998371_D_48').flush({
      ...base, level: 'Bronze', levelName: 'Bronze', rejected: true, badge: '/Images/bronze.png', verify: null,
      result: { tone: 'rej', heading: 'Rejected: ZED Bronze', detail: 'Rejected on January 2, 2027' }, steps: [], ncRounds: [], ncClosed: false,
      rejection: { cause: 'stillOpen', round: 5, answerBy: '', partialOn: 'January 1, 2027', decision: 'masterAdmin', reviewDays: 0, rejectedOn: 'January 2, 2027' },
    });
    await settle(fixture);
    expect(el.querySelector('.rv-hero-why')!.textContent).toContain('The ZED team confirmed the rejection.');
    http.verify();
  });

  it('shows a desktop-only case with one answer column, no assessor comparison and no site assessors', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Bronze' });
    http.expectOne('/api/msme/certification-documents/Bronze/report/page').flush({
      ...base, level: 'Bronze', levelName: 'Bronze', flow: { code: 'Desktop', label: 'Desktop assessment only', steps: ['Desktop'] },
      basicInfo: [{ label: 'Key Domestic Customers', unit: 'Wtc', assessor: null }],
      team: [{ label: 'Desktop', value: 'Bronze Assessor' }], finalRemarks: [{ step: 'Desktop', text: '' }], ncRounds: [], ncClosed: false,
      steps: [{ kind: 'Desktop', date: 'October 9, 2026', who: 'Bronze Assessor', round: 0, tone: '' }, { kind: 'certified', date: 'November 14, 2026', who: '', round: 0, tone: 'y' }],
      profile: { activity: 'Service', enterpriseType: 'Micro', nic: [{ digits: '2-digit', name: 'Division', code: '52', description: 'Warehousing' }] },
    });
    await settle(fixture);
    expect(el.querySelector('.rv-cover')!.textContent).toContain('Desktop assessment only');
    expect(el.querySelector('.rv-tag')!.textContent!.trim()).toBe('Service');
    expect([...el.querySelectorAll('.rv-cp thead th')].map((t) => t.textContent!.trim())).toEqual(['Checkpoint', 'Desktop']);
    expect(el.querySelector('#rv-basic thead')!.textContent).toContain('Input (checked at the desktop assessment)');
    expect(el.querySelector('#rv-basic table .rv-pill')).toBeNull();
    // 2026-12-29: the details of each product; at a desktop assessment only the unit's.
    expect([...el.querySelectorAll('.rv-pd [data-product="1"] tr:last-child td')].map((x) => x.textContent!.trim())).toEqual(['Monthly manufacturing capacity', '500 Metric Ton']);
    expect([...el.querySelectorAll('.rv-rq .rv-rbox small')].map((x) => x.textContent!.trim())).toEqual(['Desktop assessor’s remark']);
    expect(el.querySelector('#rv-nc')).toBeNull();
    expect(el.textContent).not.toContain('Onsite');
  });

  // 2026-12-02 (the user: assessor remarks "in bullets"): remarks stored one point per line print as a list; one point stays text.
  it('prints an assessor remark of several points as a list', async () => {
    const { http, el, fixture } = await open({ kind: 'assessment', level: 'Bronze' });
    const req = { ...base.findings[0].requirements[0], desktopRemarks: 'Roles chart displayed\n• Owner signature missing', visitRemarks: null };
    http.expectOne('/api/msme/certification-documents/Bronze/report/page').flush({
      ...base, level: 'Bronze', levelName: 'Bronze', flow: { code: 'Desktop', label: 'Desktop assessment only', steps: ['Desktop'] },
      findings: [{ ...base.findings[0], requirements: [req] }], ncRounds: [], ncClosed: false,
    });
    await settle(fixture);
    const box = el.querySelector('.rv-rq .rv-rbox')!;
    expect([...box.querySelectorAll('.rv-pts li')].map((li) => li.textContent!.trim())).toEqual(['Roles chart displayed', 'Owner signature missing']);
  });

  it('prints, and downloads the PDF through the print dialog under the report file name', async () => {
    const { fixture, http, el } = await open({ kind: 'assessment', level: 'Silver' });
    http.expectOne('/api/msme/certification-documents/Silver/report/page').flush(base);
    await settle(fixture);
    const title = TestBed.inject(Title);

    const buttons = [...el.querySelectorAll('.rp-toolbar button')] as HTMLButtonElement[];
    expect(buttons.map((b) => b.textContent!.trim())).toEqual(['Print', '⬇ Download PDF']);
    expect(buttons[1].getAttribute('title')).toBe("Choose 'Save as PDF'");
    buttons[0].click();
    buttons[1].click();
    expect(printed).toBe(2);
    expect(titles).toEqual(['ZED | Assessment Report', 'ZEDMSME000001_Silver_Assessment_Report']);
    expect(title.getTitle()).toBe('ZED | Assessment Report');
  });

  it('marks a staff preview as DRAFT and asks the staff API of the record', async () => {
    const { fixture, http, el } = await open({ kind: 'surveillance', level: 'gold', zedId: 'ZEDMSME000001' });
    http.expectOne('/api/staff/certification-documents/ZEDMSME000001/gold/report/page').flush({
      ...base, kind: 'surveillance', title: 'Surveillance Assessment Report', level: 'Gold', levelName: 'Gold', draft: true,
      result: { tone: 'draft', heading: 'DRAFT: not yet final', detail: '' }, verify: null, dated: null, ncRounds: [], ncClosed: false,
    });
    await settle(fixture);
    expect(el.querySelector('.zed-report')!.classList).toContain('is-draft');
    expect(el.querySelector('.rp-title')!.textContent).toContain('Surveillance Report · ZED Gold');
    expect(el.querySelector('.rv-hero-draft')).not.toBeNull();
    expect(el.querySelector('.rv-cover h1')!.textContent).toContain('Surveillance Report');
    expect(el.querySelector('.rv-verify img')).toBeNull();
    expect(el.querySelector('#rv-way')!.textContent).toContain('Not final');
  });

  it('opens an app link with its token, and says when it has expired', async () => {
    const { fixture, http, el } = await open({ t: 'tok/en' });
    // 2026-12-19 (security audit L-10): the token goes in a header, never in the API address.
    const req = http.expectOne('/api/report-pages/link');
    expect(req.request.headers.get('X-Zed-Link-Token')).toBe('tok/en');
    req.flush(null, { status: 404, statusText: 'Not Found' });
    await settle(fixture);
    expect(el.textContent).toContain('This report link has expired or is not valid.');
    expect(el.querySelector('.rv')).toBeNull();
  });

  it('shows the handholding milestone report on its own pages, with the chips of the parts it has', async () => {
    const { fixture, http, el } = await open({ kind: 'milestone', level: 'Gold', milestone: '1' });
    http.expectOne('/api/msme/certification-documents/Gold/report/page?milestone=1').flush({
      ...base, kind: 'milestone', title: 'Handholding Report', level: 'Gold', levelName: 'Gold', findings: [], ncRounds: [], products: [],
      sectionResults: [], journey: [], verify: null,
      milestone: {
        number: 1, existing: 'Silver', target: 'Gold', consultant: 'A. Deshmukh', dates: '', steps: [], facts: [], gaps: [], progress: null, meetings: [],
        detail: sampleDetail(1),
      },
    });
    await settle(fixture);
    expect(el.querySelector('.rp-title')!.textContent).toContain('Handholding Report · Milestone 1 (Baseline Diagnostic Study and Handholding Action Plan)');
    expect([...el.querySelectorAll('.rp-toc button')].map((b) => b.textContent!.trim()))
      .toEqual(['Cover', 'Disclaimer', 'Unit overview', 'Visit and meetings', 'Results at a glance', 'Baseline study and action plan', 'Way forward']);
    expect(el.querySelector('zed-milestone-report #ms-cover h2')!.textContent).toBe('Shree Precision Components');
    expect(el.querySelector('.rv')).toBeNull();
  });

  it('links an earlier milestone stored as a PDF instead of drawing it', async () => {
    const { fixture, http, el } = await open({ kind: 'milestone', level: 'Silver', zedId: 'ZEDMSME000001', milestone: '1' });
    http.expectOne('/api/staff/certification-documents/ZEDMSME000001/Silver/report/page?milestone=1').flush({
      ...base, kind: 'milestone', storedPdf: '/api/staff/certification-documents/ZEDMSME000001/Silver/report?milestone=1',
      milestone: { number: 1, existing: '', target: 'Silver', consultant: '', dates: '', steps: [], facts: [], gaps: [], progress: null, meetings: [] },
    });
    await settle(fixture);
    expect(el.querySelector('.rp-sheet')).toBeNull();
    expect(el.querySelector('.rp-note')!.textContent).toContain('saved as a PDF when the milestone was completed');
    expect(el.querySelector('.rp-note a')!.getAttribute('href')).toBe('/api/staff/certification-documents/ZEDMSME000001/Silver/report?milestone=1');
    expect(el.querySelector('.rp-toolbar button')).toBeNull();
  });

  it('refuses an address that is not a report', async () => {
    const { http, el } = await open({ kind: 'certificate', level: 'Silver' });
    http.expectNone(() => true);
    expect(el.textContent).toContain('This report address is not valid.');
  });

  it('builds the routes and API addresses of each report', () => {
    expect(reportRoute({ kind: 'assessment', level: 'Bronze', record: 'ZEDMSME000001_D_45' })).toBe('/msme/report/assessment/Bronze?record=ZEDMSME000001_D_45');
    expect(reportRoute({ kind: 'milestone', level: 'Gold', zedId: 'ZEDMSME000001', milestone: 3 })).toBe('/staff/report/milestone/Gold/ZEDMSME000001?milestone=3');
    expect(reportApiUrl({ kind: 'surveillance', level: 'Silver' })).toBe('/api/msme/certification-documents/SilverSurveillance/report/page');
    expect(reportApiUrl({ kind: 'surveillance', level: 'Silver', zedId: 'Z1' })).toBe('/api/staff/certification-documents/Z1/Silver/report/page');
    expect(reportApiUrl({ kind: 'assessment', level: 'Bronze', record: 'Z1_D_4' })).toBe('/api/msme/certification-documents/Bronze/report/page?record=Z1_D_4');
  });
});
