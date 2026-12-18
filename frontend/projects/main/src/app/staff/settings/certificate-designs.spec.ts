import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CertificateDesigns, DesignItem, DesignsResponse } from './certificate-designs';
import { ToastService } from '../toast';

describe('CertificateDesigns (2026-12-02: a certificate design per assessment flow)', () => {
  let fixture: ComponentFixture<CertificateDesigns>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const api = '/api/staff/settings/levels/Gold/designs';
  const item = (flow: DesignItem['flow'], extra: Partial<DesignItem> = {}): DesignItem => ({
    flow, source: 'builtin', layout: 'site', width: 2482, height: 3508, uploadedOn: null, current: false, ...extra,
  });
  const answer = (onsite: Partial<DesignItem> = {}): DesignsResponse => ({
    code: 'Gold', name: 'Gold', maxBytes: 2 * 1024 * 1024,
    flows: [item('Desktop'), item('Remote'), item('Onsite'), item('DesktopRemote'), item('DesktopOnsite', { current: true, ...onsite })],
  });
  const png = () => new Blob([new Uint8Array([137, 80, 78, 71])], { type: 'image/png' });

  beforeEach(async () => {
    URL.createObjectURL = vi.fn(() => 'blob:x');
    URL.revokeObjectURL = vi.fn();
    await TestBed.configureTestingModule({ imports: [CertificateDesigns], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(CertificateDesigns);
    fixture.componentRef.setInput('code', 'Gold');
    fixture.componentRef.setInput('name', 'Gold');
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  afterEach(() => http.verify());

  async function settle() {
    fixture.detectChanges();
    for (let i = 0; i < 3; i++) {
      await new Promise((r) => setTimeout(r));
      await fixture.whenStable();
    }
    fixture.detectChanges();
  }

  /** The list, then a thumbnail for each flow that has a design. */
  async function load(response = answer()) {
    fixture.detectChanges();
    http.expectOne(api).flush(response);
    await settle();
    for (const f of response.flows.filter((x) => x.source !== 'none')) http.expectOne(`${api}/${f.flow}?thumb=true`).flush(png());
    await settle();
  }

  const row = (flow: string) => el.querySelector(`[data-design-flow="${flow}"]`) as HTMLElement;
  const button = (scope: Element, label: string) => [...scope.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement;
  const choose = (flow: string, file: File) => {
    const input = row(flow).querySelector('input[type=file]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };

  it('lists every flow in the side panel with its source, the required size and the level’s flow', async () => {
    await load(answer({ source: 'flow', uploadedOn: '2026-12-02T05:30:00Z' }));
    expect(el.querySelector('[data-drawer="cert-designs"]')).not.toBeNull();
    expect(el.textContent).toContain('Certificate designs');
    const flows = [...el.querySelectorAll('[data-design-flow]')].map((r) => r.getAttribute('data-design-flow'));
    expect(flows).toEqual(['Desktop', 'Remote', 'Onsite', 'DesktopRemote', 'DesktopOnsite']);
    expect(row('Desktop').textContent).toContain('Desktop only');
    expect(row('DesktopOnsite').textContent).toContain('Desktop + Onsite');
    expect(row('Remote').querySelector('[data-design-source]')!.textContent).toContain('Built-in design');
    expect(row('DesktopOnsite').querySelector('[data-design-source]')!.textContent).toContain('Uploaded for this flow');
    expect(row('DesktopOnsite').textContent).toContain('Level’s flow now');
    expect(row('Remote').textContent).toContain('Required size 2482 × 3508 px, JPG or PNG up to 2 MB');
    expect(row('Remote').textContent).toContain('Site certificate layout');
    // Use built-in only where the flow has its own upload.
    expect(button(row('DesktopOnsite'), 'Use built-in')).toBeTruthy();
    expect(button(row('Remote'), 'Use built-in')).toBeUndefined();
    expect(button(row('DesktopOnsite'), 'Replace')).toBeUndefined(); // a label, not a button
    expect(row('DesktopOnsite').textContent).toContain('Replace');
    expect(row('Remote').textContent).toContain('Upload');
    expect(el.querySelectorAll('.cdz-thumb img').length).toBe(5);
  });

  it('2026-12-18: shows the new ZED design as built-in and flags an old upload that is not used', async () => {
    const zed = (flow: DesignItem['flow'], extra: Partial<DesignItem> = {}) => item(flow, { layout: 'zed', width: 2481, height: 3509, ...extra });
    await load({
      code: 'Gold', name: 'Gold', maxBytes: 2 * 1024 * 1024,
      flows: [zed('Desktop'), zed('Remote', { ignoredUploadOn: '2026-12-02T05:30:00Z' }), zed('Onsite'), zed('DesktopRemote'), zed('DesktopOnsite', { current: true })],
    });
    expect(row('Desktop').querySelector('[data-design-source]')!.textContent).toContain('Built-in: the new ZED certificate design');
    expect(row('Desktop').textContent).toContain('New ZED certificate design (two QR codes)');
    expect(row('Desktop').textContent).toContain('Required size 2481 × 3509 px');
    expect(row('Desktop').querySelector('[data-design-ignored]')).toBeNull();
    expect(row('Remote').querySelector('[data-design-ignored]')!.textContent).toContain('An old design uploaded on 2 Dec 2026 is not used');
    // The old upload can be removed with Use built-in.
    expect(button(row('Remote'), 'Use built-in')).toBeTruthy();
    expect(button(row('Desktop'), 'Use built-in')).toBeUndefined();
  });

  it('previews a chosen picture with sample texts before saving it, then saves it', async () => {
    await load();
    choose('Onsite', new File([new Uint8Array(2048)], 'gold-onsite.png', { type: 'image/png' }));
    expect(row('Onsite').querySelector('[data-design-pending]')!.textContent).toContain('Chosen: gold-onsite.png (2 KB). Not saved yet.');

    button(row('Onsite'), 'Preview certificate').click();
    const preview = http.expectOne(`${api}/Onsite/preview`);
    expect(preview.request.method).toBe('POST');
    expect((preview.request.body as FormData).get('file')).toBeInstanceOf(File);
    preview.flush(png());
    await settle();
    expect(el.querySelector('[data-designs-view]')!.textContent).toContain('Onsite only · Sample certificate');
    expect(el.querySelector('[data-designs-image]')).not.toBeNull();

    (el.querySelector('[data-designs-view] [data-designs-save]') as HTMLButtonElement).click();
    const save = http.expectOne(`${api}/Onsite`);
    expect(save.request.method).toBe('POST');
    save.flush({ message: 'Certificate design saved.' });
    await settle();
    expect(TestBed.inject(ToastService).toasts().at(-1)?.title).toBe('Certificate design saved.');
    await load(answer());
    expect(el.querySelector('[data-designs-view]')).toBeNull();
    expect(row('Onsite').querySelector('[data-design-pending]')).toBeNull();
  });

  it('shows the server’s refusal of a picture of another size in the flow’s row', async () => {
    await load();
    choose('Remote', new File([new Uint8Array(10)], 'small.jpg', { type: 'image/jpeg' }));
    button(row('Remote'), 'Save design').click();
    http.expectOne(`${api}/Remote`).flush({ title: 'The certificate design must be 2482 x 3508 pixels; this picture is 1200 x 1700 pixels.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(row('Remote').querySelector('[role=alert]')!.textContent).toContain('must be 2482 x 3508 pixels');
    expect(row('Remote').querySelector('[data-design-pending]')).not.toBeNull(); // kept, to choose another
  });

  it('refuses a file that is not a JPG or PNG of up to 2 MB without sending it', async () => {
    await load();
    choose('Desktop', new File([new Uint8Array(10)], 'design.pdf', { type: 'application/pdf' }));
    expect(row('Desktop').querySelector('[role=alert]')!.textContent).toContain('Please choose a JPG or PNG image of up to 2 MB.');
    choose('Desktop', new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', { type: 'image/png' }));
    expect(row('Desktop').querySelector('[data-design-pending]')).toBeNull();
  });

  it('previews the design in force, and Use built-in removes the upload after a confirmation', async () => {
    await load(answer({ source: 'flow' }));
    button(row('Remote'), 'Preview certificate').click();
    const preview = http.expectOne(`${api}/Remote/preview`);
    expect(preview.request.method).toBe('GET');
    preview.flush(png());
    await settle();
    expect(el.querySelector('[data-designs-view] [data-designs-save]')).toBeNull();
    button(el.querySelector('[data-designs-view]')!, '← Back to the designs').click();
    fixture.detectChanges();

    button(row('DesktopOnsite'), 'Use built-in').click();
    fixture.detectChanges();
    expect(row('DesktopOnsite').querySelector('[data-design-confirm]')!.textContent).toContain('Remove the uploaded design of Desktop + Onsite?');
    (row('DesktopOnsite').querySelector('[data-designs-remove-yes]') as HTMLButtonElement).click();
    const removal = http.expectOne(`${api}/DesktopOnsite`);
    expect(removal.request.method).toBe('DELETE');
    removal.flush({ message: 'The built-in design applies again.' });
    await settle();
    await load(answer());
    expect(row('DesktopOnsite').querySelector('[data-design-source]')!.textContent).toContain('Built-in design');
  });

  it('a level without any design asks for an upload and offers no view or preview', async () => {
    const none = answer();
    none.flows = none.flows.map((f) => ({ ...f, source: 'none' as const }));
    await load(none);
    expect(row('Onsite').textContent).toContain('No design yet: please upload one');
    expect(button(row('Onsite'), 'Preview certificate')).toBeUndefined();
    expect(button(row('Onsite'), 'Download')).toBeUndefined();
  });

  it('Esc closes the panel', async () => {
    await load();
    let closed = false;
    fixture.componentInstance.closed.subscribe(() => (closed = true));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toBe(true);
  });
});
