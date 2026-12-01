import { APP_TOKEN_HEADER, AppTokenRefusedError, HttpClient, isAppTokenRefused, isNetworkError, isSessionExpired, SessionExpiredError } from '../src/api/http';
import { SESSION_EXPIRED_MESSAGE, takeAppToken } from '../src/api/legacy';
import { AppSession, AppTokenStore } from '../src/auth/appSession';
import { SyncQueue } from '../src/sync/syncQueue';
import { memoryDb } from './helpers/sqljs';

const answer = (body: unknown, status = 200) =>
  Promise.resolve({ ok: status < 300, status, statusText: '', text: () => Promise.resolve(JSON.stringify(body)) } as Response);

async function session() {
  const db = await memoryDb();
  const store = new AppTokenStore(db);
  await store.ensureSchema();
  return { store, session: new AppSession(store) };
}

describe('app sign-in token (audit C1)', () => {
  it('takes the token out of the login answer; none from an older server', () => {
    const r: { status: string; appToken?: string } = { status: '1', appToken: 'h1.abc' };
    expect(takeAppToken(r)).toBe('h1.abc');
    expect(r).toEqual({ status: '1' });
    expect(takeAppToken({ status: '1' })).toBeNull();
    expect(takeAppToken({ status: '1', appToken: ' ' })).toBeNull();
  });

  it('sends the header on JSON and multipart calls only while there is a token', async () => {
    const { session: s } = await session();
    const fetchImpl = jest.fn((_url: string, _init?: RequestInit) => answer({ status: '1' }));
    const c = new HttpClient({ fetchImpl });
    c.useSession(s);
    await c.postJson('https://h/x', {});
    await s.signedIn('U1', 'tok');
    await c.postJson('https://h/x', {});
    await c.postMultipart('https://h/x', [{ name: 'a', value: 'b' }]);
    const headers = fetchImpl.mock.calls.map(([, init]) => (init!.headers as Record<string, string>)[APP_TOKEN_HEADER]);
    expect(headers).toEqual([undefined, 'tok', 'tok']);
  });

  it('ends the session on the expired text, with status 200 or an HTTP error, and fails the call as unsent', async () => {
    for (const status of [200, 401]) {
      const { store, session: s } = await session();
      await s.signedIn('U1', 'tok');
      const c = new HttpClient({ fetchImpl: () => answer({ status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }, status) });
      c.useSession(s);
      const e = (await c.postJson('https://h/x', {}).catch(x => x)) as Error;
      expect(e).toBeInstanceOf(SessionExpiredError);
      expect(isSessionExpired(e)).toBe(true);
      // Kept like a call without an answer by the screens and the queue.
      expect(isNetworkError(e)).toBe(true);
      expect(e.message).toBe(SESSION_EXPIRED_MESSAGE);
      expect(s.expiredMessage).toBe(SESSION_EXPIRED_MESSAGE);
      expect(s.appToken).toBeNull();
      await new Promise(r => setTimeout(r, 0));
      expect(await store.get('U1')).toBeNull();
    }
  });

  it('keepSession: a refused token fails the call without ending the session (documents, reports; 2026-12-01)', async () => {
    for (const status of [200, 401]) {
      const { store, session: s } = await session();
      await s.signedIn('U1', 'tok');
      const c = new HttpClient({ fetchImpl: () => answer({ status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }, status) });
      c.useSession(s);
      const e = (await c.getJson('https://h/report', { keepSession: true }).catch(x => x)) as Error;
      expect(e).toBeInstanceOf(AppTokenRefusedError);
      expect(isAppTokenRefused(e)).toBe(true);
      expect(isSessionExpired(e)).toBe(false);
      expect(isNetworkError(e)).toBe(false);
      expect(s.expiredMessage).toBeNull();
      expect(s.appToken).toBe('tok');
      expect(await store.get('U1')).toBe('tok');
    }
  });

  it('a renewed token is kept and sent from then on; nothing without a signed-in user', async () => {
    const { store, session: s } = await session();
    await s.renewed('new');
    expect(s.appToken).toBeNull();
    await s.signedIn('U1', 'tok');
    const seen: Array<string | null> = [];
    s.subscribe(() => seen.push(s.appToken));
    await s.renewed('h2.new');
    expect(s.appToken).toBe('h2.new');
    expect(await store.get('U1')).toBe('h2.new');
    expect(seen).toEqual(['h2.new']);
  });

  // ----- 2026-12-01 ("tapping My Incentives signs me out"): sign out only when the sign-in itself has ended -----

  /** The portal's token refusal (MsmeAppToken.Refused): 401, the expired text and the reason header. */
  const refusal = (reason: string | null) =>
    Promise.resolve({
      ok: false,
      status: 401,
      statusText: 'Unauthorized',
      headers: { get: (n: string) => (n.toLowerCase() === APP_TOKEN_HEADER.toLowerCase() ? reason : null) },
      text: () => Promise.resolve(JSON.stringify({ status: '0', errorMessage: SESSION_EXPIRED_MESSAGE })),
    } as unknown as Response);

  it('a token the portal could not read is renewed once and the call made again with the new one, no sign-out', async () => {
    const { store, session: s } = await session();
    await s.signedIn('U1', 'h1.old');
    const sent: Array<string | undefined> = [];
    const fetchImpl = jest.fn((_url: string, init?: RequestInit) => {
      const token = (init!.headers as Record<string, string>)[APP_TOKEN_HEADER];
      sent.push(token);
      return token === 'h2.new' ? answer({ status: '1', dashboard: {} }) : refusal('Invalid');
    });
    const c = new HttpClient({ fetchImpl });
    c.useSession(s);
    const renewer = jest.fn(async () => {
      await s.renewed('h2.new');
      return true;
    });
    c.useTokenRenewal(renewer);
    // Two portal calls refused together share one renewal.
    const [a, b] = await Promise.all([c.getJson('https://h/Msme/AppIncentiveSchemes'), c.getJson('https://h/Msme/AppProfile')]);
    expect(a).toEqual({ status: '1', dashboard: {} });
    expect(b).toEqual({ status: '1', dashboard: {} });
    expect(renewer).toHaveBeenCalledTimes(1);
    expect(sent).toEqual(['h1.old', 'h1.old', 'h2.new', 'h2.new']);
    expect(s.expiredMessage).toBeNull();
    expect(await store.get('U1')).toBe('h2.new');
  });

  it('a token the portal could not read and that cannot be renewed fails the call, still signed in, renewal not asked again', async () => {
    const { store, session: s } = await session();
    await s.signedIn('U1', 'h1.old');
    const c = new HttpClient({ fetchImpl: () => refusal('Invalid') });
    c.useSession(s);
    const renewer = jest.fn(async () => false);
    c.useTokenRenewal(renewer);
    for (let i = 0; i < 2; i++) {
      const e = (await c.getJson('https://h/Msme/AppIncentiveSchemes').catch(x => x)) as AppTokenRefusedError;
      expect(isAppTokenRefused(e)).toBe(true);
      expect(e.unreadable).toBe(true);
      expect(isSessionExpired(e)).toBe(false);
      expect(isNetworkError(e)).toBe(false);
    }
    expect(renewer).toHaveBeenCalledTimes(1);
    expect(s.expiredMessage).toBeNull();
    expect(s.appToken).toBe('h1.old');
    expect(await store.get('U1')).toBe('h1.old');
    // Without a renewer (the other apps): the same, never a sign-out.
    const plain = new HttpClient({ fetchImpl: () => refusal('invalid') });
    plain.useSession(s);
    await expect(plain.postJson('https://h/x', {})).rejects.toBeInstanceOf(AppTokenRefusedError);
    expect(s.expiredMessage).toBeNull();
  });

  it('the renewal call itself never waits for a renewal', async () => {
    const { session: s } = await session();
    await s.signedIn('U1', 'h1.old');
    const c = new HttpClient({ fetchImpl: () => refusal('Invalid') });
    c.useSession(s);
    c.useTokenRenewal(async () => {
      await c.postJson('https://h/mobileapi/msme/RenewToken', {}, { noTokenRenewal: true }).catch(() => undefined);
      return false;
    });
    await expect(c.getJson('https://h/Msme/AppIncentiveSchemes')).rejects.toBeInstanceOf(AppTokenRefusedError);
  });

  it('an ended sign-in (Expired, Revoked) still signs out, without a renewal', async () => {
    for (const reason of ['Expired', 'Revoked', null]) {
      const { session: s } = await session();
      await s.signedIn('U1', 'tok');
      const c = new HttpClient({ fetchImpl: () => refusal(reason) });
      c.useSession(s);
      const renewer = jest.fn(async () => true);
      c.useTokenRenewal(renewer);
      await expect(c.getJson('https://h/Msme/AppIncentiveSchemes')).rejects.toBeInstanceOf(SessionExpiredError);
      expect(renewer).not.toHaveBeenCalled();
      expect(s.expiredMessage).toBe(SESSION_EXPIRED_MESSAGE);
    }
  });

  it("a feature endpoint's own 401 or 403 (no expired text) is the call's error, never a sign-out", async () => {
    for (const status of [401, 403]) {
      const { session: s } = await session();
      await s.signedIn('U1', 'tok');
      for (const body of [{ status: '0', errorMessage: 'You are not allowed to do this.' }, '']) {
        const c = new HttpClient({
          fetchImpl: () =>
            Promise.resolve({ ok: false, status, statusText: '', text: () => Promise.resolve(body === '' ? '' : JSON.stringify(body)) } as Response),
        });
        c.useSession(s);
        const e = (await c.getJson('https://h/x').catch(x => x)) as Error;
        expect(e.message).toBe(status === 401 ? 'HTTP 401 Unauthorized' : 'HTTP 403 Forbidden');
        expect(isSessionExpired(e)).toBe(false);
        expect(isAppTokenRefused(e)).toBe(false);
      }
      expect(s.expiredMessage).toBeNull();
      expect(s.appToken).toBe('tok');
    }
  });

  it('a refusal before sign-in does not show the expired page; other refusals are untouched', async () => {
    const { session: s } = await session();
    const c = new HttpClient({ fetchImpl: () => answer({ status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }) });
    c.useSession(s);
    await expect(c.getJson('https://h/x')).rejects.toBeInstanceOf(SessionExpiredError);
    expect(s.expiredMessage).toBeNull();
    const other = new HttpClient({ fetchImpl: () => answer({ status: '0', errorMessage: 'Invalid Details.' }) });
    other.useSession(s);
    expect(await other.postJson('https://h/x', {})).toEqual({ status: '0', errorMessage: 'Invalid Details.' });
  });

  it('logout keeps the stored token for an offline sign-in; the next sign-in clears the expired state', async () => {
    const { store, session: s } = await session();
    await s.signedIn('U1', 'tok');
    s.clear();
    expect(s.appToken).toBeNull();
    await s.resumed('U1');
    expect(s.appToken).toBe('tok');
    s.expire(SESSION_EXPIRED_MESSAGE);
    expect(s.expiredMessage).toBe(SESSION_EXPIRED_MESSAGE);
    await s.signedIn('U1', null);
    expect(s.expiredMessage).toBeNull();
    expect(await store.get('U1')).toBeNull();
  });

  it('the sync queue keeps a job pending, without back-off, when the sign-in has expired', async () => {
    const db = await memoryDb();
    const q = new SyncQueue(db, () => 1000);
    await q.ensureSchema();
    q.register('k', async () => {
      throw new SessionExpiredError();
    });
    await q.enqueue({ kind: 'k', key: 'a', group: 'g', userId: 'U1', label: 'A' });
    await q.enqueue({ kind: 'k', key: 'b', group: 'h', userId: 'U1', label: 'B' });
    const s = await q.run();
    expect(s.signedOut).toBe(true);
    expect(s.offline).toBe(false);
    const a = (await q.get('a'))!;
    expect(a).toMatchObject({ status: 'pending', attempts: 0, nextAttemptAt: 0, lastError: SESSION_EXPIRED_MESSAGE });
    // The run stopped at the first refusal.
    expect((await q.get('b'))!.attempts).toBe(0);
  });
});
