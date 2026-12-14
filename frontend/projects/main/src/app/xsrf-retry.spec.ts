import { HttpClient, HttpXsrfTokenExtractor, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { IssuedXsrfTokenExtractor, resetIssuedXsrfToken, xsrfRetryInterceptor } from './xsrf-retry';

describe('xsrfRetryInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let token: string | null;
  const refused = { title: 'Your session token has expired. Please refresh the page and try again.' };

  beforeEach(() => {
    token = 'fresh';
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([xsrfRetryInterceptor])), provideHttpClientTesting(),
        { provide: HttpXsrfTokenExtractor, useValue: { getToken: () => token } },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    resetIssuedXsrfToken();
  });

  it('fetches a fresh token and sends a refused sign-in once more with it', async () => {
    const call = firstValueFrom(http.post<{ ok: boolean }>('/api/auth/login', { userId: 'ZEDCC0207' }));
    backend.expectOne('/api/auth/login').flush(refused, { status: 400, statusText: 'Bad Request' });
    backend.expectOne((r) => r.method === 'GET' && r.url === '/api/auth/me').flush(null);
    const again = backend.expectOne('/api/auth/login');
    expect(again.request.headers.get('X-XSRF-TOKEN')).toBe('fresh');
    expect(again.request.body).toEqual({ userId: 'ZEDCC0207' });
    again.flush({ ok: true });
    expect(await call).toEqual({ ok: true });
  });

  it('sends the token the API issued in its answer, not a same-named cookie of another portal', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([xsrfRetryInterceptor])), provideHttpClientTesting(),
        { provide: HttpXsrfTokenExtractor, useClass: IssuedXsrfTokenExtractor },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    document.cookie = 'XSRF-TOKEN=mains; path=/';
    const extractor = TestBed.inject(HttpXsrfTokenExtractor);
    expect(extractor.getToken()).toBe('mains');   // before any answer: the cookie

    const read = firstValueFrom(http.get('/api/auth/me'));
    backend.expectOne('/api/auth/me').flush(null, { headers: { 'X-XSRF-TOKEN': 'own' } });
    await read;
    expect(extractor.getToken()).toBe('own');

    // A refusal's retry uses the token named by the GET's answer.
    const call = firstValueFrom(http.post('/api/staff/auth/login', {}));
    backend.expectOne('/api/staff/auth/login').flush(refused, { status: 400, statusText: 'Bad Request' });
    backend.expectOne('/api/auth/me').flush(null, { headers: { 'X-XSRF-TOKEN': 'renewed' } });
    const again = backend.expectOne('/api/staff/auth/login');
    expect(again.request.headers.get('X-XSRF-TOKEN')).toBe('renewed');
    again.flush({});
    await call;
    document.cookie = 'XSRF-TOKEN=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT';
  });

  it('tries only once: a second refusal reaches the page', async () => {
    const call = firstValueFrom(http.post('/api/auth/login', {})).then(() => 'ok', (e) => e.status);
    backend.expectOne('/api/auth/login').flush(refused, { status: 400, statusText: 'Bad Request' });
    backend.expectOne('/api/auth/me').flush(null);
    backend.expectOne('/api/auth/login').flush(refused, { status: 400, statusText: 'Bad Request' });
    expect(await call).toBe(400);
  });

  it('leaves other errors, reads and the other portals alone', async () => {
    const other = firstValueFrom(http.post('/api/staff/x', {})).catch((e) => e.status);
    backend.expectOne('/api/staff/x').flush({ title: 'The user ID is wrong.' }, { status: 400, statusText: 'Bad Request' });
    expect(await other).toBe(400);

    const read = firstValueFrom(http.get('/api/staff/y')).catch((e) => e.status);
    backend.expectOne('/api/staff/y').flush(refused, { status: 400, statusText: 'Bad Request' });
    expect(await read).toBe(400);

    const switched = firstValueFrom(http.post('/Consultancy/api/staff/z', {})).catch((e) => e.status);
    backend.expectOne('/Consultancy/api/staff/z').flush(refused, { status: 400, statusText: 'Bad Request' });
    expect(await switched).toBe(400);
  });
});
