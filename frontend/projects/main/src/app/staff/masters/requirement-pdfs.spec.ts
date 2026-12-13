import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmService } from '../confirm-dialog';
import { RequirementPdfRow, RequirementPdfs } from './requirement-pdfs';

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

const button = (el: HTMLElement, text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim().startsWith(text)) as HTMLButtonElement;

describe('RequirementPdfs', () => {
  let fixture: ComponentFixture<RequirementPdfs>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const url = '/api/staff/requirement-pdfs';
  const row: RequirementPdfRow = {
    id: 'abc123', title: 'Bronze food', fileName: 'Requirements_1.pdf', levels: ['Bronze', 'ZEDX'], nicSectors: ['10'],
    uploadedBy: 'ADMIN1', uploadedOn: '2026-12-03T10:00:00', fileFound: true,
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [RequirementPdfs], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(RequirementPdfs);
    fixture.componentRef.setInput('level', 'Bronze');
    fixture.componentRef.setInput('levelName', 'Bronze');
    fixture.componentRef.setInput('allLevels', [{ code: 'Bronze', name: 'Bronze', isEnabled: true }, { code: 'ZEDX', name: 'ZED-X', isEnabled: true }]);
    fixture.componentRef.setInput('sectorOptions', [{ value: '10', label: '10 - Food' }, { value: '20', label: '20 - Chemicals' }]);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne(url).flush([row]);
    await settle(fixture);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('lists the uploads with their levels and sectors, and a teal-headed table', () => {
    const cells = [...el.querySelectorAll('tbody tr td')].map((td) => td.textContent!.replace(/\s+/g, ' ').trim());
    expect(cells[0]).toBe('Bronze food');
    expect([...el.querySelectorAll('tbody tr td:nth-child(2) .zed-chip')].map((c) => c.textContent!.trim())).toEqual(['Bronze', 'ZED-X']);
    expect(cells[2]).toBe('10');
    expect(el.querySelectorAll('thead th').length).toBe(5);
  });

  it('asks for a title, a level and the file before uploading', async () => {
    button(el, 'Upload PDF').click();
    await settle(fixture);
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please give the PDF a title.');
    http.expectNone(url);
  });

  it('uploads the file with every level and sector chosen', async () => {
    const c = fixture.componentInstance as unknown as { title: string; levels: string[]; sectors: string[]; file: File | null };
    c.title = 'Silver chemicals';
    c.levels = ['Bronze', 'ZEDX'];
    c.sectors = ['20'];
    c.file = new File(['%PDF-1.7'], 'req.pdf', { type: 'application/pdf' });
    // 2026-12-13 (Admin audit follow-up): the file box is cleared after the upload (it kept the old file).
    const cleared = vi.fn();
    Object.defineProperty(el.querySelector('#rp-file')!, 'value', { configurable: true, get: () => 'C:\\fakepath\\req.pdf', set: cleared });
    button(el, 'Upload PDF').click();
    await settle(fixture);
    const req = http.expectOne((r) => r.url === url && r.method === 'POST');
    const form = req.request.body as FormData;
    expect([form.get('title'), form.getAll('levels'), form.getAll('nicSectors')]).toEqual(['Silver chemicals', ['Bronze', 'ZEDX'], ['20']]);
    req.flush({ message: 'PDF uploaded.' });
    await settle(fixture);
    http.expectOne(url).flush([row]);
    await settle(fixture);
    expect(el.querySelector('.alert-success')!.textContent).toContain('PDF uploaded.');
    expect(cleared).toHaveBeenCalledWith('');
  });

  it('edits the levels and sectors of an upload and removes one after asking', async () => {
    button(el, 'Edit').click();
    await settle(fixture);
    expect(el.querySelector('#rp-file')).toBeNull();
    button(el, 'Save changes').click();
    await settle(fixture);
    const put = http.expectOne(`${url}/abc123`);
    expect(put.request.body).toEqual({ title: 'Bronze food', levels: ['Bronze', 'ZEDX'], nicSectors: ['10'] });
    put.flush({ message: 'PDF saved.' });
    await settle(fixture);
    http.expectOne(url).flush([row]);
    await settle(fixture);

    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button(el, 'Remove').click();
    await settle(fixture);
    http.expectOne((r) => r.url === `${url}/abc123` && r.method === 'DELETE').flush({ message: 'PDF removed.' });
    await settle(fixture);
    http.expectOne(url).flush([]);
    await settle(fixture);
    expect(el.querySelector('tbody')!.textContent).toContain('No PDF uploaded yet');
  });

  it('downloads the designed PDF of the level for the sector chosen', async () => {
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x');
    (fixture.componentInstance as unknown as { designedSector: string }).designedSector = '10';
    button(el, 'Download designed PDF').click();
    await settle(fixture);
    http.expectOne('/api/staff/questionnaire/Bronze/all-requirements/pdf?sector=10').flush(new Blob(['%PDF']));
    await settle(fixture);
    expect(click).toHaveBeenCalled();
  });
});
