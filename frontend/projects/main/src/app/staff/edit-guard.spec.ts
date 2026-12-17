import { vi } from 'vitest';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { CaseGuard, EDIT_LEASE_HEADER, EditGuards, EditLeaseBanner, SubmitSummary, conflictCode, editGuardInterceptor } from './edit-guard';
import { SubmitSummaryPanel, submitButtonLabel } from './submit-summary';

const BASE = '/api/staff/assessment/da/ZEDMSME000001/Bronze';

const summary = (outcome: string, digest: string): SubmitSummary => ({
  requirements: 1, conforming: 0, notConforming: 1, pending: 0, checkpointsYes: 1, checkpointsPartial: 0, checkpointsNo: 1, checkpointsOpen: 0,
  productsNotVerified: 0, evidencesNotVerified: 0, nonConformities: 1, outcome, round: 0, digest,
});

describe('Edit guard (2026-12-04: one editing window per case, stale saves, submit digest)', () => {
  let http: HttpClient;
  let mock: HttpTestingController;
  let guard: CaseGuard;
  let changed: number;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([editGuardInterceptor])), provideHttpClientTesting()] });
    http = TestBed.inject(HttpClient);
    mock = TestBed.inject(HttpTestingController);
    changed = 0;
    guard = TestBed.inject(EditGuards).attach(BASE, () => changed++);
  });

  afterEach(() => {
    TestBed.inject(EditGuards).detach(guard);
    mock.verify();
  });

  async function load(versions: Record<string, string>): Promise<void> {
    const done = firstValueFrom(http.get(BASE));
    mock.expectOne(BASE).flush({ versions });
    await done;
  }

  it('sends the window token with every call of the case, and none elsewhere', async () => {
    const done = firstValueFrom(http.get(BASE));
    const req = mock.expectOne(BASE);
    expect(req.request.headers.get(EDIT_LEASE_HEADER)).toBe(guard.token);
    req.flush({});
    await done;
    const other = firstValueFrom(http.get('/api/staff/assessment/da/ZEDMSME000002/Bronze'));
    const o = mock.expectOne('/api/staff/assessment/da/ZEDMSME000002/Bronze');
    expect(o.request.headers.has(EDIT_LEASE_HEADER)).toBe(false);
    o.flush({});
    await other;
  });

  it('adds the versions the page shows to the saves and keeps the versions a save answers', async () => {
    await load({ R11: 'R-1', C501: 'C-1', C502: 'C-2', P21: 'P-1', E31: 'E-1' });

    let save = firstValueFrom(http.post(`${BASE}/requirements/11/checkpoints/501`, { answer: 'No' }));
    let req = mock.expectOne(`${BASE}/requirements/11/checkpoints/501`);
    expect(req.request.body).toEqual({ answer: 'No', version: 'C-1', requirementVersion: 'R-1' });
    req.flush({ message: 'Data Updated', versions: { R11: 'R-2', C501: 'C-9' } });
    await save;
    expect(guard.version('C501')).toBe('C-9');

    save = firstValueFrom(http.post(`${BASE}/requirements/11/checkpoints`, { answers: [{ id: 501, answer: 'Yes' }, { id: 502, answer: 'No' }] }));
    req = mock.expectOne(`${BASE}/requirements/11/checkpoints`);
    expect(req.request.body).toEqual({ answers: [{ id: 501, answer: 'Yes', version: 'C-9' }, { id: 502, answer: 'No', version: 'C-2' }], version: 'R-2' });
    req.flush({});
    await save;

    save = firstValueFrom(http.post(`${BASE}/products/21/validate`, { isVerified: 'Yes' }));
    req = mock.expectOne(`${BASE}/products/21/validate`);
    expect(req.request.body).toEqual({ isVerified: 'Yes', version: 'P-1' });
    req.flush({});
    await save;

    const form = new FormData();
    form.append('IsVerified', 'Yes');
    save = firstValueFrom(http.post(`${BASE}/evidences/31/validate`, form));
    req = mock.expectOne(`${BASE}/evidences/31/validate`);
    expect((req.request.body as FormData).get('Version')).toBe('E-1');
    expect((req.request.body as FormData).get('IsVerified')).toBe('Yes');
    req.flush({});
    await save;
  });

  it('marks the window read-only on a lease refusal and reloads on a stale answer', async () => {
    await load({ R11: 'R-1' });
    let save = firstValueFrom(http.post(`${BASE}/requirements/11/conformance`, { conformance: 'Yes' })).catch((e: unknown) => e);
    mock.expectOne(`${BASE}/requirements/11/conformance`).flush({ title: 'open in another window', code: 'lease' }, { status: 409, statusText: 'Conflict' });
    expect(conflictCode(await save)).toBe('lease');
    expect(guard.editing()).toBe(false);

    save = firstValueFrom(http.post(`${BASE}/requirements/11/conformance`, { conformance: 'Yes' })).catch((e: unknown) => e);
    mock.expectOne(`${BASE}/requirements/11/conformance`).flush({ title: 'changed', code: 'stale' }, { status: 409, statusText: 'Conflict' });
    expect(conflictCode(await save)).toBe('stale');
    expect(changed).toBe(1);
  });

  it('sends the digest of the summary shown and takes the new summary of a refused submit', async () => {
    const check = firstValueFrom(http.post(`${BASE}/final-submit/check`, {}));
    mock.expectOne(`${BASE}/final-submit/check`).flush({ allowed: true, summary: summary('QC', 'D1') });
    await check;
    expect(guard.summary()?.outcome).toBe('QC');

    const submit = firstValueFrom(http.post(`${BASE}/final-submit`, { remarks: 'ok' })).catch((e: unknown) => e);
    const req = mock.expectOne(`${BASE}/final-submit`);
    expect(req.request.body).toEqual({ remarks: 'ok', digest: 'D1' });
    req.flush({ title: 'changed', code: 'digest', summary: summary('NC', 'D2') }, { status: 409, statusText: 'Conflict' });
    expect(conflictCode(await submit)).toBe('digest');
    expect(guard.summary()?.outcome).toBe('NC');
    expect(guard.summary()?.digest).toBe('D2');
  });

  it('takes the lease when the page may edit, and "Edit here instead" takes it over and reloads', async () => {
    guard.start(true);
    let req = mock.expectOne(`${BASE}/lease`);
    expect(req.request.body).toEqual({ token: guard.token, takeover: false });
    req.flush({ editing: false, token: guard.token, heartbeatSeconds: 60 });
    await new Promise((r) => setTimeout(r));
    expect(guard.editing()).toBe(false);

    const fixture = TestBed.createComponent(EditLeaseBanner);
    fixture.componentRef.setInput('guard', guard);
    fixture.detectChanges();
    const button = (fixture.nativeElement as HTMLElement).querySelector('button.btn-primary') as HTMLButtonElement;
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('open for editing in another window');
    button.click();
    req = mock.expectOne(`${BASE}/lease`);
    expect(req.request.body).toEqual({ token: guard.token, takeover: true });
    req.flush({ editing: true, token: guard.token, heartbeatSeconds: 60 });
    await new Promise((r) => setTimeout(r));
    fixture.detectChanges();
    expect(guard.editing()).toBe(true);
    expect(changed).toBe(1);
    expect((fixture.nativeElement as HTMLElement).querySelector('.lease-banner')).toBeNull();
  });

  it('starts no heartbeat when the page closed while its first claim was on its way, and gives the lease back', async () => {
    // 2026-12-13 (code review): leaving a case page at once left a heartbeat running for the life of the tab.
    vi.useFakeTimers();
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null));
    try {
      guard.start(true);
      const req = mock.expectOne(`${BASE}/lease`);
      guard.close();
      fetchSpy.mockClear();
      req.flush({ editing: true, token: guard.token, heartbeatSeconds: 15 });
      await vi.advanceTimersByTimeAsync(0);
      expect(fetchSpy).toHaveBeenCalledTimes(1);
      expect(String(fetchSpy.mock.calls[0][0])).toContain('/lease/release');
      await vi.advanceTimersByTimeAsync(60_000);
      mock.expectNone(`${BASE}/lease`);
      expect(changed).toBe(0);
    } finally {
      fetchSpy.mockRestore();
      vi.useRealTimers();
    }
  });
});

// 2026-12-14 (the user, approved design; main + surveillance): what happens first, the count tiles, the button's words.
describe('Final submit summary cards', () => {
  const base: SubmitSummary = {
    requirements: 4, conforming: 1, notConforming: 3, pending: 0, checkpointsYes: 4, checkpointsPartial: 3, checkpointsNo: 2,
    checkpointsOpen: 0, productsNotVerified: 0, evidencesNotVerified: 0, nonConformities: 3, outcome: 'QC', round: 0, digest: 'd',
  };
  const render = (s: SubmitSummary, design: 'cards' | 'classic' = 'cards') => {
    const f = TestBed.createComponent(SubmitSummaryPanel);
    f.componentRef.setInput('summary', s);
    f.componentRef.setInput('design', design);
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  };

  it('explains a QC outcome with gaps instead of "no non-conformity"', () => {
    const el = render(base);
    const text = el.querySelector('[data-outcome]')!.textContent!;
    expect(el.querySelector('[data-outcome]')!.getAttribute('data-outcome')).toBe('QC');
    expect(text).toContain('3 requirement(s) do not conform');
    expect(text).toContain('not raised to the unit at this stage');
    expect(el.textContent).not.toContain('no non-conformity');
    expect([...el.querySelectorAll('.ss-tile-value')].map((v) => v.textContent!.trim())).toEqual(['4', '9', '0', '0']);
    expect(el.textContent).toContain('Nothing pending');
    expect(el.textContent).toContain('All accepted');
  });

  // 2026-12-15 (the user, approved design): photos / products not accepted are counted apart from the requirements, not as "to do".
  it('counts the basic information not accepted in its own tile, and shows the path', () => {
    const f = TestBed.createComponent(SubmitSummaryPanel);
    f.componentRef.setInput('summary', { ...base, productsNotVerified: 1, nonConformities: 4 });
    f.componentRef.setInput('design', 'cards');
    f.componentRef.setInput('photosNotAccepted', 1);
    f.componentRef.setInput('path', ['Desktop verification', 'Agency quality check', 'Site assessment']);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('[data-outcome]')!.textContent).toContain('3 requirement(s) and 2 basic information item(s) are not accepted');
    expect([...el.querySelectorAll('.ss-tile-value')].map((v) => v.textContent!.trim())).toEqual(['4', '9', '2', '0']);
    expect(el.querySelector('[data-basic-tile]')!.textContent).toContain('1 product(s) not accepted');
    expect([...el.querySelectorAll('[data-path] .ss-step')].map((p) => p.textContent!.trim())).toEqual(['Desktop verification', 'Agency quality check', 'Site assessment']);
    expect(el.querySelector('[data-path] .ss-step.now')!.textContent!.trim()).toBe('Desktop verification');
  });

  it('says NCs are raised on an NC outcome, and keeps the classic layout for consultancy', () => {
    expect(render({ ...base, outcome: 'NC' }).querySelector('[data-outcome]')!.textContent).toContain('3 non-conformity(ies) will be raised to the unit.');
    const classic = render(base, 'classic');
    expect(classic.querySelector('[data-summary-cards]')).toBeNull();
    expect(classic.textContent).toContain('Summary of what you submit');
  });

  // 2026-12-17 (handholding test: the CO's milestone 3 dialog said "pending 3 / not answered 3" in milestone 1's words).
  it('counts the requirements reviewed at a progress review, and those done before apart', () => {
    const f = TestBed.createComponent(SubmitSummaryPanel);
    f.componentRef.setInput('summary', { ...base, requirements: 3, conforming: 1, notConforming: 1, pending: 1, checkpointsYes: 0,
      checkpointsPartial: 0, checkpointsNo: 0, nonConformities: 1, carried: 2 });
    f.componentRef.setInput('design', 'classic');
    f.componentRef.setInput('review', true);
    f.detectChanges();
    const text = (f.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('Requirements reviewed');
    expect(text).toContain('3 (activity completed 1, partly or not completed 1, not answered 1)');
    expect(text).toContain('Done at an earlier stage');
    expect(text).toContain('2 requirement(s), not asked again');
    expect(text).not.toContain('Checkpoints');
  });

  it('names where the case goes on the button', () => {
    expect(submitButtonLabel({ ...base, outcome: 'NC' }, 'Submit')).toBe('Submit and raise 3 NC(s)');
    expect(submitButtonLabel(base, 'Submit')).toBe('Submit to quality check');
    expect(submitButtonLabel({ ...base, outcome: 'Partial' }, 'Submit')).toBe('Submit (partial rejection)');
    expect(submitButtonLabel(null, 'Submit')).toBe('Submit');
  });

  // 2026-12-17 (certification test, NC 5 of Bronze ZEDMSME998371): the last NC round said "not raised to the unit ... the agency's
  // quality check" while the case went to partial rejection.
  it('says the last NC round goes to partial rejection, with the review days', () => {
    const el = render({ ...base, outcome: 'Partial', round: 5, reviewDays: 15 });
    const text = el.querySelector('[data-outcome]')!.textContent!.replace(/\s+/g, ' ');
    expect(el.querySelector('[data-outcome]')!.getAttribute('data-outcome')).toBe('Partial');
    expect(text).toContain('3 item(s) still do not conform after NC 5, the last NC round.');
    expect(text).toContain('the agency reviews it within 15 day(s); if it does not, the case is rejected automatically.');
    expect(text).not.toContain('quality check');
    expect(render({ ...base, outcome: 'Partial', round: 5 }).querySelector('[data-outcome]')!.textContent)
      .toContain('The case goes to partial rejection and the agency reviews it.');
    expect(render({ ...base, outcome: 'Partial', round: 5 }, 'classic').textContent).toContain('goes to partial rejection');
  });
});
