import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ExemptionPanel, ExemptionProof, ExemptionProofInput, validExemptionFiles, validExemptionUrl } from './exemption-proof';

/** Sets a file input's files (jsdom has no DataTransfer) and reports the change. */
export function chooseFiles(input: HTMLInputElement, files: File[]): void {
  Object.defineProperty(input, 'files', { value: files, configurable: true });
  input.dispatchEvent(new Event('change'));
}

async function settle<T>(fixture: ComponentFixture<T>): Promise<void> {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

// 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot for the same").
describe('exemption proof', () => {
  it('accepts only http(s) verification URLs with a host, no spaces, at most 500 characters', () => {
    expect(validExemptionUrl('https://www.bis.gov.in/certificate/123')).toBe(true);
    expect(validExemptionUrl('  http://mca.gov.in/x?y=1  ')).toBe(true);
    for (const bad of ['', 'www.bis.gov.in', 'ftp://bis.gov.in/x', 'javascript:alert(1)', 'https://bis.gov.in/a b', 'https://bis.gov.in/' + 'a'.repeat(500)]) {
      expect(validExemptionUrl(bad)).toBe(false);
    }
  });

  it('accepts up to 5 PDF / JPG / PNG screenshots under 2 MB each', () => {
    const png = new File([new Uint8Array(10)], 'shot.png', { type: 'image/png' });
    expect(validExemptionFiles([png, new File(['%PDF'], 'c.pdf', { type: 'application/pdf' })])).toBe(true);
    expect(validExemptionFiles([new File(['x'], 'shot.gif', { type: 'image/gif' })])).toBe(false);
    expect(validExemptionFiles([new File([], 'empty.png', { type: 'image/png' })])).toBe(false);
    expect(validExemptionFiles([new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', { type: 'image/png' })])).toBe(false);
    expect(validExemptionFiles(Array.from({ length: 6 }, (_, i) => new File(['x'], `s${i}.png`, { type: 'image/png' })))).toBe(false);
  });

  describe('ExemptionPanel', () => {
    let fixture: ComponentFixture<ExemptionPanel>;
    let el: HTMLElement;
    let saved: ExemptionProofInput[];

    beforeEach(async () => {
      await TestBed.configureTestingModule({ imports: [ExemptionPanel] }).compileComponents();
      fixture = TestBed.createComponent(ExemptionPanel);
      fixture.componentRef.setInput('parameter', 'Leadership');
      saved = [];
      fixture.componentInstance.saved.subscribe((v) => saved.push(v));
      el = fixture.nativeElement;
      await settle(fixture);
    });

    function save() {
      el.querySelector<HTMLButtonElement>('[data-exemption-save]')!.click();
      fixture.detectChanges();
    }

    it('uses the proof already given for a document of the parameter (2026-12-30, rule 52)', async () => {
      fixture.componentRef.setInput('given', [{ id: '31', name: 'BIS licence', url: 'https://www.bis.gov.in/1' }]);
      await settle(fixture);
      expect(el.querySelector('#epUrl')).toBeNull();
      save();
      expect(saved).toEqual([{ url: 'https://www.bis.gov.in/1', remarks: '', files: [], fromEvidence: '31' }]);
      el.querySelectorAll<HTMLInputElement>('[data-given-proofs] input')[1].dispatchEvent(new Event('change'));
      await settle(fixture);
      save();
      expect(saved.length).toBe(1);
      expect(el.querySelector('#epUrl')).toBeTruthy();
      // The page hands over a new list at each refresh: the choice stays.
      fixture.componentRef.setInput('given', [{ id: '31', name: 'BIS licence', url: 'https://www.bis.gov.in/1' }]);
      await settle(fixture);
      expect(el.querySelector('#epUrl')).toBeTruthy();
    });

    it('is the right side panel with the parameter as its subtitle', () => {
      const drawer = el.querySelector('[data-drawer="exemption-panel"]')!;
      expect(drawer).toBeTruthy();
      expect(drawer.textContent).toContain('Exempt from remote / site assessment');
      expect(drawer.textContent).toContain('Leadership');
    });

    it('saves only with a valid URL and at least one screenshot', async () => {
      save();
      expect(el.querySelector('.ep-error')!.textContent).toContain('valid verification URL');
      const url = el.querySelector<HTMLInputElement>('#epUrl')!;
      url.value = 'bis.gov.in';
      url.dispatchEvent(new Event('input'));
      await settle(fixture);
      save();
      expect(el.querySelector('.ep-error')!.textContent).toContain('valid verification URL');

      url.value = 'https://www.bis.gov.in/c/1';
      url.dispatchEvent(new Event('input'));
      await settle(fixture);
      save();
      expect(el.querySelector('.ep-error')!.textContent).toContain('at least one screenshot');

      const files = el.querySelector<HTMLInputElement>('#epFiles')!;
      chooseFiles(files, [new File(['x'], 'shot.gif', { type: 'image/gif' })]);
      await settle(fixture);
      expect(el.querySelector('.ep-error')!.textContent).toContain('PDF / JPG / PNG');

      const shot = new File([new Uint8Array(10)], 'shot.png', { type: 'image/png' });
      chooseFiles(files, [shot]);
      const remarks = el.querySelector<HTMLTextAreaElement>('#epRemarks')!;
      remarks.value = ' Checked on BIS ';
      remarks.dispatchEvent(new Event('input'));
      await settle(fixture);
      expect(el.querySelector('.ep-files')!.textContent).toContain('shot.png');
      expect(saved).toEqual([]);
      save();
      expect(el.querySelector('.ep-error')).toBeNull();
      expect(saved).toEqual([{ url: 'https://www.bis.gov.in/c/1', remarks: 'Checked on BIS', files: [shot] }]);
    });

    it("shows the server's refusal", async () => {
      fixture.componentRef.setInput('error', 'Please upload valid document (PDF / JPG).');
      await settle(fixture);
      expect(el.querySelector('.ep-error')!.textContent).toContain('Please upload valid document');
    });
  });

  describe('ExemptionProof', () => {
    let fixture: ComponentFixture<ExemptionProof>;
    let el: HTMLElement;

    beforeEach(async () => {
      await TestBed.configureTestingModule({ imports: [ExemptionProof] }).compileComponents();
      fixture = TestBed.createComponent(ExemptionProof);
      el = fixture.nativeElement;
    });

    it('shows the URL as a link and the screenshots, which open in the side panel', async () => {
      fixture.componentRef.setInput('parameter', 'Leadership');
      fixture.componentRef.setInput('proof', {
        Url: 'https://www.bis.gov.in/c/1', Remarks: 'Checked', ExemptedBy: 'DAX1', ExemptedOn: '2026-12-09T10:10:00', Withdrawn: false,
        Screenshots: [{ Name: 's1.png', Url: '/api/staff/assessment/da/Z/Bronze/files/Uploads/DA/Z/Bronze/1.Exemption/s1.png' }, { Name: 's2.pdf', Url: '/x/s2.pdf', IsPdf: true }],
      });
      await settle(fixture);
      const link = el.querySelector<HTMLAnchorElement>('.xp-url')!;
      expect(link.href).toBe('https://www.bis.gov.in/c/1');
      expect(link.target).toBe('_blank');
      expect(el.textContent).toContain('Verified at');
      expect(el.textContent).toContain('Exempted by DAX1');
      const thumbs = el.querySelectorAll<HTMLButtonElement>('.xp-thumb');
      expect(thumbs.length).toBe(2);
      expect(el.querySelector('[data-drawer="exemption-shot"]')).toBeNull();
      thumbs[0].click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="exemption-shot"]')!;
      expect(drawer.querySelector<HTMLImageElement>('.xp-big')!.getAttribute('src')).toContain('/1.Exemption/s1.png');
      expect(el.querySelector('.xp-withdrawn')).toBeNull();
    });

    it('marks a withdrawn exemption and keeps its proof', async () => {
      fixture.componentRef.setInput('proof', { Url: 'https://www.bis.gov.in/c/1', Withdrawn: true, WithdrawnBy: 'MADMINX', WithdrawnOn: '2026-12-10T09:00:00', Screenshots: [] });
      await settle(fixture);
      expect(el.querySelector('.xp-withdrawn')).toBeTruthy();
      expect(el.textContent).toContain('Exemption withdrawn');
      expect(el.textContent).toContain('MADMINX');
      expect(el.querySelector('.xp-url')).toBeTruthy();
    });
  });
});
