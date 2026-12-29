import { ApiError, NetworkError } from '../src/api/http';
import {
  backoffMs,
  GENERIC_SERVER_ERRORS,
  isStalled,
  isTransientFailure,
  MAX_TRANSIENT_FAILURES,
  STALLED_RETRY_MS,
  SYNC_TABLE,
  SyncQueue,
  type SyncJob,
} from '../src/sync/syncQueue';
import { memoryDb } from './helpers/sqljs';

async function setup() {
  const db = await memoryDb();
  let now = 1_000_000;
  const q = new SyncQueue(db, () => now);
  await q.ensureSchema();
  return { db, q, advance: (ms: number) => (now += ms) };
}

const job = (key: string, group = 'U1:Bronze') => ({ kind: 'evidence', key, group, userId: 'U1', label: key });

describe('SyncQueue', () => {
  it('sends pending jobs in insertion order and removes them when done', async () => {
    const { q } = await setup();
    const sent: string[] = [];
    q.register('evidence', async j => {
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a'));
    await q.enqueue(job('b'));
    await q.enqueue(job('c'));
    const summary = await q.run();
    expect(sent).toEqual(['a', 'b', 'c']);
    expect(summary.sent.map(s => s.key)).toEqual(['a', 'b', 'c']);
    expect(await q.pendingCount()).toBe(0);
  });

  it('never duplicates: re-queuing the same key keeps one job in its original place', async () => {
    const { q } = await setup();
    await q.enqueue(job('a'));
    await q.enqueue(job('b'));
    await q.enqueue({ ...job('a'), label: 'a again', group: 'g-new', payload: { v: 2 } });
    const list = await q.list();
    expect(list.map(j => j.key)).toEqual(['a', 'b']);
    expect(list[0]!.label).toBe('a again');
    expect(list[0]!.payload).toEqual({ v: 2 });
    expect(list[0]!.group).toBe('g-new'); // 2026-12-30: a waiting job moves to the group the app gives it now
  });

  it('keeps a job pending with back-off when the server cannot be reached, and stops the run', async () => {
    const { q, advance } = await setup();
    const calls: string[] = [];
    q.register('evidence', async j => {
      calls.push(j.key);
      throw new NetworkError('Network request failed');
    });
    await q.enqueue(job('a'));
    await q.enqueue(job('b', 'other group'));
    const s1 = await q.run();
    expect(s1.offline).toBe(true);
    expect(calls).toEqual(['a']); // stopped at the first network failure
    const a = (await q.get('a'))!;
    expect(a.status).toBe('pending');
    expect(a.attempts).toBe(1);
    expect(a.lastError).toBe('Network request failed');
    expect(a.nextAttemptAt).toBe(1_000_000 + backoffMs(1));

    // Before the back-off ends, an automatic run skips it; a forced run (Sync pressed) tries again.
    calls.length = 0;
    await q.run();
    expect(calls).toEqual(['b']);
    calls.length = 0;
    await q.run({ force: true });
    expect(calls[0]).toBe('a');
    advance(backoffMs(5));
  });

  it('marks a refused job failed, blocks later jobs of its group only, and retries on demand', async () => {
    const { q } = await setup();
    let refuse = true;
    const sent: string[] = [];
    q.register('evidence', async (j: SyncJob) => {
      if (j.key === 'a' && refuse) return { ok: false, error: 'Invalid Details.' };
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a', 'g1'));
    await q.enqueue(job('b', 'g1'));
    await q.enqueue(job('c', 'g2'));
    const s = await q.run();
    expect(s.failed.map(f => [f.key, f.lastError])).toEqual([['a', 'Invalid Details.']]);
    expect(sent).toEqual(['c']);
    expect((await q.list()).map(j => [j.key, j.status])).toEqual([
      ['a', 'failed'],
      ['b', 'pending'],
    ]);
    // A failed job is not retried automatically...
    await q.run();
    expect(sent).toEqual(['c']);
    // ...until the user retries it.
    refuse = false;
    await q.retry('a');
    await q.run();
    expect(sent).toEqual(['c', 'a', 'b']);
    expect(await q.pendingCount()).toBe(0);
  });

  it('survives a restart: jobs stay, and a job interrupted while running is pending again', async () => {
    const { db, q } = await setup();
    await q.enqueue(job('a'));
    await db.execute(`UPDATE ZedSyncQueue SET status = 'running'`);
    const q2 = new SyncQueue(db);
    await q2.ensureSchema();
    expect((await q2.list()).map(j => j.status)).toEqual(['pending']);
  });

  it('runs only the signed-in user\'s jobs when a user is given', async () => {
    const { q } = await setup();
    const sent: string[] = [];
    q.register('evidence', async j => {
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a'));
    await q.enqueue({ ...job('x'), userId: 'U2', group: 'U2:Bronze' });
    await q.run({ userId: 'U1' });
    expect(sent).toEqual(['a']);
    expect((await q.list()).map(j => j.userId)).toEqual(['U2']);
  });

  it('shares one run between concurrent callers', async () => {
    const { q } = await setup();
    let n = 0;
    q.register('evidence', async () => {
      n++;
      return { ok: true };
    });
    await q.enqueue(job('a'));
    await Promise.all([q.run(), q.run(), q.run()]);
    expect(n).toBe(1);
  });

  it('a handler without registration leaves the job pending', async () => {
    const { q } = await setup();
    await q.enqueue({ ...job('a'), kind: 'unknown' });
    const s = await q.run();
    expect(s.skipped).toBe(1);
    expect(await q.pendingCount()).toBe(1);
  });
});

// 2026-12-04 (audit H2): what the server could not take now is retried; a refusal stays failed with its message.
describe('SyncQueue: transient failures', () => {
  it('retries an HTTP 5xx (thrown or answered) with back-off and holds back its group meanwhile', async () => {
    const { q, advance } = await setup();
    let down = true;
    const sent: string[] = [];
    q.register('evidence', async j => {
      if (j.key === 'a' && down) throw new ApiError('HTTP 503 Service Unavailable', 503);
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a', 'g1'));
    await q.enqueue(job('b', 'g1'));
    await q.enqueue(job('c', 'g2'));
    const s = await q.run();
    expect(s.failed).toHaveLength(0);
    expect(s.retrying.map(j => [j.key, j.transientFailures])).toEqual([['a', 1]]);
    expect(sent).toEqual(['c']);
    const a = (await q.get('a'))!;
    expect(a).toMatchObject({ status: 'pending', transientFailures: 1, lastError: 'HTTP 503 Service Unavailable' });
    expect(a.nextAttemptAt).toBe(1_000_000 + backoffMs(1));
    down = false;
    advance(backoffMs(1));
    await q.run();
    expect(sent).toEqual(['c', 'a', 'b']);
    expect(await q.pendingCount()).toBe(0);
  });

  it('a refusal without a message, or the server\'s generic error text, is transient; a business refusal is not', async () => {
    expect(isTransientFailure('')).toBe(true);
    expect(isTransientFailure(GENERIC_SERVER_ERRORS[0])).toBe(true);
    expect(isTransientFailure('Invalid Details.')).toBe(false);
    expect(isTransientFailure(new ApiError('HTTP 502', 502))).toBe(true);
    expect(isTransientFailure(new ApiError('HTTP 429', 429))).toBe(true);
    expect(isTransientFailure(new ApiError('HTTP 400', 400))).toBe(false);
    expect(isTransientFailure(new ApiError('Empty response', 200))).toBe(true);

    const { q } = await setup();
    q.register('evidence', async j => (j.key === 'a' ? { ok: false, error: '' } : { ok: false, error: 'Invalid Details.' }));
    await q.enqueue(job('a', 'g1'));
    await q.enqueue(job('b', 'g2'));
    const s = await q.run();
    expect(s.retrying.map(j => j.key)).toEqual(['a']);
    expect(s.failed.map(j => [j.key, j.lastError])).toEqual([['b', 'Invalid Details.']]);
    expect((await q.get('a'))!.lastError).toBe(GENERIC_SERVER_ERRORS[0]);
  });

  it(`after ${MAX_TRANSIENT_FAILURES} transient failures the job shows failed, but its group goes on and it is tried again later`, async () => {
    const { q, advance } = await setup();
    let down = true;
    const sent: string[] = [];
    q.register('evidence', async j => {
      if (j.key === 'a' && down) return { ok: false, error: 'HTTP 500', transient: true };
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a', 'g1'));
    await q.enqueue(job('b', 'g1'));
    for (let i = 1; i < MAX_TRANSIENT_FAILURES; i++) {
      await q.run({ force: true });
      expect((await q.get('a'))!).toMatchObject({ status: 'pending', transientFailures: i });
    }
    expect(sent).toEqual([]);
    const s = await q.run({ force: true });
    expect(s.failed.map(j => j.key)).toEqual(['a']);
    const a = (await q.get('a'))!;
    expect(a).toMatchObject({ status: 'failed', transientFailures: MAX_TRANSIENT_FAILURES });
    expect(isStalled(a)).toBe(true);
    // The rest of its group is no longer held back by it.
    await q.run();
    expect(sent).toEqual(['b']);
    // Not before its wait; then on its own.
    down = false;
    await q.run();
    expect(sent).toEqual(['b']);
    advance(STALLED_RETRY_MS);
    await q.run();
    expect(sent).toEqual(['b', 'a']);
    expect(await q.pendingCount()).toBe(0);
  });

  it('retryFailed (Sync Now) tries the failed jobs again at once', async () => {
    const { q } = await setup();
    let refuse = true;
    q.register('evidence', async () => (refuse ? { ok: false, error: 'Invalid Details.' } : { ok: true }));
    await q.enqueue(job('a'));
    await q.run();
    expect((await q.get('a'))!.status).toBe('failed');
    refuse = false;
    await q.run();
    expect((await q.get('a'))!.status).toBe('failed');
    const s = await q.run({ retryFailed: true });
    expect(s.sent.map(j => j.key)).toEqual(['a']);
  });

  it('a job that cannot run now (waiting) keeps its status and attempts and holds back its group', async () => {
    const { q } = await setup();
    const sent: string[] = [];
    q.register('evidence', async j => {
      if (j.key === 'a') return { ok: false, error: '', waiting: true };
      sent.push(j.key);
      return { ok: true };
    });
    await q.enqueue(job('a', 'g1'));
    await q.enqueue(job('b', 'g1'));
    await q.enqueue(job('c', 'g2'));
    const s = await q.run();
    expect(s.failed).toHaveLength(0);
    expect(s.retrying).toHaveLength(0);
    expect(sent).toEqual(['c']);
    expect((await q.get('a'))!).toMatchObject({ status: 'pending', attempts: 0, transientFailures: 0 });
  });

  it('adds the transientFailures column to a queue created by an earlier version', async () => {
    const db = await memoryDb();
    await db.execute(
      `CREATE TABLE ${SYNC_TABLE} (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, dedupeKey TEXT NOT NULL UNIQUE, groupKey TEXT NOT NULL, userId TEXT NOT NULL, label TEXT NOT NULL, payload TEXT NOT NULL, status TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0, lastError TEXT, createdAt INTEGER NOT NULL, updatedAt INTEGER NOT NULL, nextAttemptAt INTEGER NOT NULL DEFAULT 0)`,
    );
    await db.execute(`INSERT INTO ${SYNC_TABLE} (kind, dedupeKey, groupKey, userId, label, payload, status, createdAt, updatedAt) VALUES ('evidence', 'old', 'g', 'U1', 'old', '{}', 'pending', 1, 1)`);
    const q = new SyncQueue(db);
    await q.ensureSchema();
    await q.ensureSchema();
    expect((await q.get('old'))!.transientFailures).toBe(0);
    q.register('evidence', async () => ({ ok: false, error: 'HTTP 503', transient: true }));
    await q.run();
    expect((await q.get('old'))!.transientFailures).toBe(1);
  });
});
