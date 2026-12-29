import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DocumentsPage, documentLevelName, shortDate } from './documents';
import { MyDocuments } from './documents.api';

describe('DocumentsPage', () => {
  let fixture: ComponentFixture<DocumentsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const rows = () =>
    [...el.querySelectorAll('.doc-row')].map((d) => ({
      text: d.querySelector('.doc-title')!.textContent!.replace(/\s+/g, ' ').trim(),
      href: d.querySelector('a')?.getAttribute('href') ?? null,
      target: d.querySelector('a')?.getAttribute('target') ?? null,
    }));

  const chips = () => [...el.querySelectorAll('.dchip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim());
  const locked = () => el.querySelector('.dlocked');
  const titles = () => rows().map((r) => r.text);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DocumentsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(DocumentsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  });

  afterEach(() => http.verify());

  it('lists guidelines, every certificate held and invoices with links to the files API', async () => {
    const docs: MyDocuments = {
      Guidelines: [
        { DocumentName: 'ZED Guidelines', DocumentPath: '/api/msme/files/Uploads/Documents/Guide.pdf' },
        { DocumentName: 'Checklist', DocumentPath: '/api/msme/files/Uploads/Documents/Checklist.docx' },
      ],
      Certificates: [
        {
          Pledge: '/api/msme/files/Certificates/ZEDMSME000001/Pledge.pdf',
          Bronze: '/api/msme/files/Certificates/DA/ZEDMSME000001/Bronze.pdf',
          Silver: '/api/msme/files/Certificates/SA/ZEDMSME000001/Silver.pdf',
          Gold: null,
        },
      ],
      Invoices: [
        { TadaInvoiceNo: 'I1', InvoicePath: '/api/msme/files/ReceiptInvoice/I1_ZEDMSME000001_Invoice.pdf', DocumentType: 'Invoice', ModuleName: 'HANDHOLDING', Certification: 'Silver', SubModuleName: null, MileStoneNo: '2' },
        { TadaInvoiceNo: 'I2', InvoicePath: null, DocumentType: 'Receipt', ModuleName: 'ZED', Certification: 'Bronze', SubModuleName: 'Assessment', MileStoneNo: null },
      ],
    };
    http.expectOne('/api/msme/documents').flush(docs);
    await settle();

    expect(el.querySelector('.loadingdiv')).toBeNull();
    expect(rows()).toEqual([
      // The pledge certificate page (drawn when opened, never stored).
      { text: 'Pledge Certificate', href: '/msme/pledge-certificate', target: '_blank' },
      { text: 'Silver Certificate', href: '/api/msme/files/Certificates/SA/ZEDMSME000001/Silver.pdf', target: '_blank' },
      // 2026-11-15: the level's report page beside its certificate.
      { text: 'Silver Assessment Report', href: '/msme/report/assessment/Silver', target: '_blank' },
      // 2026-12-17 (the user: a lower certificate's data stays once a higher level is certified): Bronze is kept.
      { text: 'Bronze Certificate', href: '/api/msme/files/Certificates/DA/ZEDMSME000001/Bronze.pdf', target: '_blank' },
      { text: 'Bronze Assessment Report', href: '/msme/report/assessment/Bronze', target: '_blank' },
      { text: 'HANDHOLDING - Silver milestone 2 Invoice', href: '/api/msme/files/ReceiptInvoice/I1_ZEDMSME000001_Invoice.pdf', target: '_blank' },
      { text: 'ZED - Bronze Assessment Receipt', href: null, target: null },
      // 2026-11-14 (approved design): the guidelines last.
      { text: 'ZED Guidelines', href: '/api/msme/files/Uploads/Documents/Guide.pdf', target: '_blank' },
      { text: 'Checklist', href: '/api/msme/files/Uploads/Documents/Checklist.docx', target: null },
    ]);
  });

  it('always offers the pledge certificate page, even with nothing else listed', async () => {
    http.expectOne('/api/msme/documents').flush({ Guidelines: [], Certificates: [], Invoices: [] });
    await settle();

    expect(rows()).toEqual([{ text: 'Pledge Certificate', href: '/msme/pledge-certificate', target: '_blank' }]);
    expect(el.textContent).not.toContain('Guidelines');
    expect(el.textContent).not.toContain('Invoices');
    // 2026-11-17 (the user's design): only the All and Certificates chips; a locked card for Bronze.
    expect(chips()).toEqual(['All 1', 'Certificates 1']);
    expect(locked()!.textContent).toContain('Unlocks after Bronze certification');
    expect(locked()!.querySelector('a')!.getAttribute('href')).toBe('/msme/certification/Bronze');
  });

  it('filters by chip and search, and offers the next level after the one held', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [
        { DocumentName: 'ZED Certification Guidelines for MSMEs', DocumentPath: '/api/msme/files/Uploads/Documents/Guide.pdf', Description: 'The scheme guidelines' },
        { DocumentName: 'How to complete Basic Information', DocumentPath: null, VideoUrl: 'https://videos.example/basic', Description: '4 min walkthrough' },
      ],
      Certificates: [{ Pledge: null, Bronze: '/api/msme/files/Certificates/DA/ZEDMSME000001/Bronze.pdf', Silver: null, Gold: null }],
      Invoices: [],
    } satisfies MyDocuments);
    await settle();

    expect(chips()).toEqual(['All 5', 'Certificates 2', 'Reports 1', 'Guidelines 2']);
    expect(el.querySelector('.t-bronze .doc-title')!.textContent).toContain('Bronze Certificate');
    expect(locked()!.textContent).toContain('Silver Certificate');
    expect(locked()!.querySelector('a')!.getAttribute('href')).toBe('/msme/certification/Silver');
    // The video row: VIDEO badge and Watch in a new tab.
    const video = [...el.querySelectorAll('.doc-row')].find((r) => r.textContent!.includes('Basic Information'))!;
    expect(video.querySelector('.dtag')!.textContent!.trim()).toBe('VIDEO');
    expect(video.querySelector('a')!.textContent).toContain('Watch');

    (el.querySelectorAll('.dchip')[2] as HTMLButtonElement).click();
    await settle();
    expect(titles()).toEqual(['Bronze Assessment Report']);
    expect(locked()).toBeNull();

    (el.querySelectorAll('.dchip')[3] as HTMLButtonElement).click();
    await settle();
    expect(titles()).toEqual(['ZED Certification Guidelines for MSMEs', 'How to complete Basic Information']);

    (el.querySelectorAll('.dchip')[0] as HTMLButtonElement).click();
    const search = el.querySelector('.dsearch input') as HTMLInputElement;
    search.value = 'walkthrough';
    search.dispatchEvent(new Event('input'));
    await settle();
    expect(titles()).toEqual(['How to complete Basic Information']);
    expect(locked()).toBeNull();

    search.value = 'nothing like this';
    search.dispatchEvent(new Event('input'));
    await settle();
    expect(rows()).toEqual([]);
    expect(el.querySelector('.dempty')!.textContent).toContain('No documents match');
  });

  it('lists the current certificate only, every level\'s report, and a renewed level\'s report from its kept record (2026-12-29)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Unit: [{ ZedId: 'ZEDMSME000001', PledgeOn: null }],
      Certificates: [{ Pledge: null, Bronze: null, Silver: null, Gold: '/api/msme/files/Certificates/SA/ZEDMSME000001/Gold.pdf' }],
      Invoices: [],
      Certified: [
        { Level: 'Silver', CertifiedOn: '2026-11-17', ValidTill: '2029-11-16', RecordId: 'ZEDMSME000001', Phase: 'UPGRADED', Status: 'UPGRADED' },
        { Level: 'Gold', CertifiedOn: '2024-05-17', ValidTill: '2027-05-16', RecordId: 'ZEDMSME000001_R_44', Phase: 'ACTIVE' },
      ],
    } satisfies MyDocuments);
    await settle();

    expect(titles()).toEqual(['Pledge Certificate', 'Gold Certificate', 'Gold Assessment Report', 'Silver Assessment Report']);
    expect(rows().find((r) => r.text === 'Gold Assessment Report')?.href).toBe('/msme/report/assessment/Gold?record=ZEDMSME000001_R_44');
    expect(rows().find((r) => r.text === 'Silver Assessment Report')?.href).toBe('/msme/report/assessment/Silver');
    // 2026-12-29 (the user's rule 31): the replaced level's report says what became of its certificate.
    const card = (title: string) => [...el.querySelectorAll('.dcard')].find((c) => c.querySelector('.doc-title')?.textContent?.includes(title))!;
    expect(card('Silver Assessment Report').querySelector('.dvalid')!.textContent!.trim()).toBe('Upgraded');
    expect(card('Gold Assessment Report').querySelector('.dvalid')).toBeNull();
  });

  it('shows the server\'s status: WITHDRAWN, SUSPENDED and EXPIRED badges instead of VALID (2026-12-18, Admin review V1)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Unit: [{ ZedId: 'ZEDMSME000001', PledgeOn: null }],
      Certificates: [{ Pledge: null, Bronze: '/api/msme/files/Certificates/DA/ZEDMSME000001/Bronze.pdf', Silver: '/api/msme/files/Certificates/SA/ZEDMSME000001/Silver.pdf',
        Gold: '/api/msme/files/Certificates/SA/ZEDMSME000001/Gold.pdf' }],
      Invoices: [],
      Certified: [
        { Level: 'Bronze', CertifiedOn: '2020-11-17', ValidTill: '2023-11-17', Phase: 'EXPIRED', Status: 'EXPIRED' },
        { Level: 'Silver', CertifiedOn: '2026-01-17', ValidTill: '2999-01-17', Phase: 'WITHDRAWN', Status: 'WITHDRAWN' },
        { Level: 'Gold', CertifiedOn: '2026-11-17', ValidTill: '2999-11-17', Phase: 'SUSPENDED', Status: 'SUSPENDED' },
      ],
    } satisfies MyDocuments);
    await settle();

    const badges = Array.from(el.querySelectorAll('.dcard')).map((c) => c.querySelector('.dvalid')?.textContent?.trim() ?? '');
    expect(badges.filter((b) => b)).toEqual(['Suspended', 'Withdrawn', 'Expired']);
  });

  it('offers no locked card once Gold and ZED-X are held', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: null, Silver: null, Gold: '/api/msme/files/Certificates/SA/ZEDMSME000001/Gold.pdf', ZEDX: '/api/msme/files/Certificates/SA/ZEDMSME000001/ZEDX.pdf' }],
      Invoices: [],
    } satisfies MyDocuments);
    await settle();

    expect(titles()).toEqual(['Pledge Certificate', 'Gold Certificate', 'Gold Assessment Report', 'ZED-X Certificate', 'ZED-X Assessment Report']);
    expect(el.querySelector('.t-zedx')).not.toBeNull();
    expect(locked()).toBeNull();
  });

  it('offers no level below the highest valid certificate the portal names, even with its file missing (2026-12-17)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: '/api/msme/files/Certifications/DA/ZEDM000007/Bronze.pdf', Silver: null, Gold: null }],
      Invoices: [],
      Highest: [{ Level: 'ZEDX' }],
    } satisfies MyDocuments);
    await settle();

    expect(locked()).toBeNull();
  });

  it('offers the level after the highest valid certificate (Gold held: ZED-X)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: null, Silver: '/api/msme/files/Certificates/SA/ZEDM000008/Silver.pdf', Gold: null }],
      Invoices: [],
      Highest: [{ Level: 'Gold' }],
    } satisfies MyDocuments);
    await settle();

    expect(locked()!.textContent).toContain('ZED-X');
  });

  it('keeps only a lower level\'s report once ZED-X is held, and offers no lower level (2026-12-29)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: null, Silver: null, Gold: null, ZEDX: '/api/msme/files/Certificates/SA/ZEDM000006/ZEDX.pdf' }],
      Invoices: [],
      Certified: [
        { Level: 'Bronze', CertifiedOn: '2026-11-17', ValidTill: '2999-11-17' },
        { Level: 'ZEDX', CertifiedOn: '2026-12-17', ValidTill: '2999-12-17' },
      ],
    } satisfies MyDocuments);
    await settle();

    expect(titles()).toEqual(['Pledge Certificate', 'ZED-X Certificate', 'ZED-X Assessment Report', 'Bronze Assessment Report']);
    const cards = [...el.querySelectorAll('.dcard.doc-row')];
    expect(cards.map((c) => !!c.querySelector('.dvalid'))).toEqual([false, true, false, false]);
    expect(cards[3].querySelector('a')!.getAttribute('href')).toBe('/msme/report/assessment/Bronze');
    expect(locked()).toBeNull();
  });

  it('shows the issue, validity and generated dates, the VALID badge and "ZED ID" for the Admin’s ZedId level', async () => {
    // 2026-11-18 (the user's applicant designs): the third line of each card and the VALID badge of a certificate in validity.
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{
        Pledge: null, Bronze: '/api/msme/files/Certificates/DA/ZEDM000005/Bronze.pdf', Silver: null, Gold: null,
        ZedId: '/api/msme/files/Certificates/SA/ZEDM000005/ZedId.pdf',
      }],
      Invoices: [],
      Unit: [{ ZedId: 'ZEDM000005', PledgeOn: '2026-11-13' }],
      Certified: [
        { Level: 'Bronze', CertifiedOn: '2026-11-14', ValidTill: '2999-11-14' },
        { Level: 'ZedId', CertifiedOn: '2026-11-15', ValidTill: '2000-01-01' },
      ],
    } satisfies MyDocuments);
    await settle();

    expect(titles()).toEqual(['Pledge Certificate', 'Bronze Certificate', 'Bronze Assessment Report', 'ZED ID Certificate', 'ZED ID Assessment Report']);
    const cards = [...el.querySelectorAll('.dcard.doc-row')];
    const meta = cards.map((c) => c.querySelector('.dmeta')?.textContent!.trim() ?? '');
    expect(meta).toEqual(['Issued 13 Nov 2026', 'Valid till 14 Nov 2999', 'Generated 14 Nov 2026', 'ZEDM000005', 'Generated 15 Nov 2026']);
    // Only the Bronze certificate is within its validity.
    expect(cards.map((c) => !!c.querySelector('.dvalid'))).toEqual([false, true, false, false, false]);
    expect(cards[1].querySelector('.dvalid')!.textContent!.trim()).toBe('Valid');
    expect(cards[3].classList).toContain('t-teal');
    // The buttons are the MSME skin's: solid primary on the cards.
    expect(cards[1].querySelector('a')!.classList).toContain('btn-primary');
  });

  it('words each report by its own case: a Bronze certified at its visit is an assessment report, a Silver taken as Desktop only a desktop one (2026-12-18)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: '/api/msme/files/Certificates/SA/ZEDM000007/Bronze.pdf', Silver: '/api/msme/files/Certificates/DA/ZEDM000007/Silver.pdf', Gold: null }],
      Invoices: [],
      Certified: [
        { Level: 'Bronze', CertifiedOn: '2026-11-17', ValidTill: '2999-11-17', Desktop: false },
        { Level: 'Silver', CertifiedOn: '2026-12-17', ValidTill: '2999-12-17', Desktop: true },
      ],
    } satisfies MyDocuments);
    await settle();

    const report = (level: string) => [...el.querySelectorAll('.dcard.doc-row')].find((c) => c.textContent!.includes(`${level} Assessment Report`))!;
    expect(report('Bronze').querySelector('p')!.textContent!.trim()).toBe('Assessment report');
    expect(report('Silver').querySelector('p')!.textContent!.trim()).toBe('Desktop verification report');
  });

  it('shows no card for the procedure\'s own ZedId column (the unit\'s ZED ID, not a file)', async () => {
    // 2026-12-13 (code review): SP_MSME_GET_MY_DOCUMENTS always returns "ZedId" = the unit's ZED ID in the certificates row.
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: '/api/msme/files/Certificates/DA/ZEDM000005/Bronze.pdf', Silver: null, Gold: null, ZedId: 'ZEDM000005' }],
      Invoices: [],
      Unit: [{ ZedId: 'ZEDM000005', PledgeOn: '2026-11-13' }],
      Certified: [{ Level: 'Bronze', CertifiedOn: '2026-11-14', ValidTill: '2999-11-14' }],
    } satisfies MyDocuments);
    await settle();

    expect(titles()).toEqual(['Pledge Certificate', 'Bronze Certificate', 'Bronze Assessment Report']);
  });

  it('lists each rejected application\'s report, by its record, after the certified ones (2026-12-17)', async () => {
    http.expectOne('/api/msme/documents').flush({
      Guidelines: [],
      Certificates: [{ Pledge: null, Bronze: null, Silver: null, Gold: null }],
      Invoices: [],
      Rejected: [{ RecordId: 'ZEDMSME998371_D_47', Level: 'Bronze', RejectedOn: '2026-12-17' }],
    } satisfies MyDocuments);
    await settle();

    const row = rows().find((r) => r.href?.includes('record='));
    expect(row).toEqual({ text: 'Bronze Assessment Report', href: '/msme/report/assessment/Bronze?record=ZEDMSME998371_D_47', target: '_blank' });
    const card = [...el.querySelectorAll('.doc-row')].find((c) => c.querySelector('a')?.getAttribute('href')?.includes('record='))!;
    expect(card.textContent).toContain('Application not certified (rejected)');
    expect(card.textContent).toContain('Rejected 17 Dec 2026');
    expect(chips()).toContain('Reports 1');
  });

  it('writes dates as d MMM yyyy and the ZedId level as ZED ID', () => {
    http.expectOne('/api/msme/documents').flush({ Guidelines: [], Certificates: [], Invoices: [] });
    expect(shortDate('2026-11-13')).toBe('13 Nov 2026');
    expect(shortDate('2031-01-05T00:00:00')).toBe('5 Jan 2031');
    expect(shortDate(null)).toBe('');
    expect(shortDate('November 13, 2026')).toBe('');
    expect(documentLevelName('ZedId')).toBe('ZED ID');
    expect(documentLevelName('ZEDX')).toBe('ZED-X');
    expect(documentLevelName('Bronze')).toBe('Bronze');
  });

  it('shows the API error', async () => {
    http.expectOne('/api/msme/documents').flush({ title: 'Something failed' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Something failed');
  });
});
