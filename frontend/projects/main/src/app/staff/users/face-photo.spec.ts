import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FACE_PHOTO_MAX_BYTES, FacePhotoPanel, facePhotoProblem } from './face-photo';

describe('FacePhotoPanel', () => {
  let fixture: ComponentFixture<FacePhotoPanel>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(userId: string | null, editable: boolean) {
    await TestBed.configureTestingModule({
      imports: [FacePhotoPanel],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(FacePhotoPanel);
    fixture.componentRef.setInput('userId', userId);
    fixture.componentRef.setInput('editable', editable);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  function choose(file: File) {
    const input = el.querySelector('input[type=file]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  beforeAll(() => {
    URL.createObjectURL ??= () => 'blob:x';
    URL.revokeObjectURL ??= () => undefined;
  });

  afterEach(() => http?.verify());

  it('accepts JPEG and PNG up to 5 MB only', () => {
    expect(facePhotoProblem(new File(['x'], 'a.jpg', { type: 'image/jpeg' }))).toBeNull();
    expect(facePhotoProblem(new File(['x'], 'a.png', { type: 'image/png' }))).toBeNull();
    expect(facePhotoProblem(new File(['x'], 'a.pdf', { type: 'application/pdf' }))).toContain('JPEG or PNG');
    const big = new File(['x'], 'a.jpg', { type: 'image/jpeg' });
    Object.defineProperty(big, 'size', { value: FACE_PHOTO_MAX_BYTES + 1 });
    expect(facePhotoProblem(big)).toContain('5 MB');
  });

  it('shows the current photo, read only for a viewer', async () => {
    await create('ASR001', false);
    http.expectOne('/api/staff/face-photos/ASR001/info').flush({ url: '/api/staff/face-photos/ASR001?v=5', source: 'Upload', date: '2026-12-04T10:00:00' });
    await settle();
    expect(el.querySelector('img')?.getAttribute('src')).toBe('/api/staff/face-photos/ASR001?v=5');
    expect(el.querySelector('input[type=file]')).toBeNull();
  });

  it('uploads the first photo of a saved user at once and shows the refusal of a photo without a face', async () => {
    await create('ASR001', true);
    http.expectOne('/api/staff/face-photos/ASR001/info').flush({ url: null, source: null, date: null });
    await settle();
    expect(el.textContent).toContain('No photo');
    choose(new File(['jpeg'], 'me.jpg', { type: 'image/jpeg' }));
    (Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Save photo')) as HTMLButtonElement).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/face-photos/ASR001');
    expect((put.request.body as FormData).get('file')).toBeTruthy();
    put.flush({ title: 'No face was found in the photo.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('[role=alert]')).not.toBeNull();
  });

  it('offers no Replace once a photo is there (uploaded or from the training portal), and links the full picture', async () => {
    await create('ASR001', true);
    http.expectOne('/api/staff/face-photos/ASR001/info').flush({ url: 'https://training.zed.org.in/professional/x.jpg', source: 'Training', date: null });
    await settle();
    expect(el.querySelector('input[type=file]')).toBeNull();
    expect(el.textContent).not.toContain('Replace photo');
    expect(el.querySelector('a.fp-open')?.getAttribute('href')).toBe('https://training.zed.org.in/professional/x.jpg');
  });

  it('keeps the photo of a new user until the form is created', async () => {
    await create(null, true);
    http.expectNone(() => true);
    choose(new File(['jpeg'], 'me.jpg', { type: 'image/jpeg' }));
    expect(el.textContent).toContain('Saved when the form is created.');
    const panel = fixture.componentInstance;
    expect(panel.pending).toBe(true);
    const done = panel.uploadFor('ASR009');
    http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/face-photos/ASR009').flush({ message: 'Photo saved.' });
    await new Promise((r) => setTimeout(r));
    http.expectOne('/api/staff/face-photos/ASR009/info').flush({ url: '/api/staff/face-photos/ASR009?v=1', source: 'Upload', date: null });
    expect(await done).toBeNull();
    expect(panel.pending).toBe(false);
  });

  it('rejects a chosen file of another type on the page', async () => {
    await create(null, true);
    choose(new File(['%PDF'], 'a.pdf', { type: 'application/pdf' }));
    expect(el.querySelector('[role=alert]')?.textContent).toContain('JPEG or PNG');
    expect(fixture.componentInstance.pending).toBe(false);
  });
});
