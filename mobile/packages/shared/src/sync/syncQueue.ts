import { ApiError, isNetworkError, isSessionExpired } from '../api/http';
import { textOf, type SqlDb, type SqlRow } from '../db/types';

/**
 * Offline sync queue.
 *
 * The legacy apps kept unsent work as statuses inside their local data (an evidence "COMPLETED" but not "SUBMITTED",
 * basic information not yet "SUBMITTED", ...) and the user had to press Sync/Submit while online. The queue keeps the
 * same local data as the source of truth and adds what was missing: every pending send is recorded, sent
 * automatically when the connection returns (and on demand), in order, with retries, without duplicates, and the
 * user can see what is pending and what failed.
 *
 * - A job names *what* to send (`kind` + `key`), never a copy of the data: the handler reads the current local data
 *   when it runs, so re-queuing the same item (same dedupe key) never sends it twice.
 * - Jobs run in insertion order. A job that fails stops later jobs of the same `group` (for example one unit and
 *   certification), because they may depend on it (basic information before evidences).
 * - No answer from the server (no network, timeout): the job stays pending, the run stops, and it is retried with
 *   back-off and whenever the connection returns.
 * - The server no longer accepts the app sign-in token (SessionExpiredError, audit C1): the job stays pending without
 *   back-off and the run stops; it is sent after the user signs in again.
 * - A refusal from the server (status "0" with its message): the job is marked failed with the server's message and is
 *   not retried automatically; the user retries it (or fixes the data first). It holds back the later jobs of its group.
 * - 2026-12-04 (audit H2): a failure that is not the job's fault (HTTP 5xx, 408 or 429, an empty or unreadable answer, or
 *   status "0" without a message of its own: the server's "An error has occurred" for an exception) is retried with
 *   back-off ({@link MAX_TRANSIENT_FAILURES} times in a row); the run goes on with the other groups. After that the job is
 *   shown failed, but it no longer holds back its group and is tried again on its own every {@link STALLED_RETRY_MS}.
 * - A handler may answer `waiting` (it cannot run yet, for example its case is not on the phone): the job stays pending,
 *   no attempt is counted, and its group waits for the next run.
 * - `retryFailed` (the user pressed Sync Now) makes the failed jobs pending again before the run.
 * - The table lives in the app's own database, so pending jobs survive restarts and app updates.
 */

export type SyncStatus = 'pending' | 'running' | 'failed' | 'done';

export type SyncJob = {
  id: number;
  kind: string;
  key: string;
  group: string;
  userId: string;
  label: string;
  payload: Record<string, unknown>;
  status: SyncStatus;
  attempts: number;
  lastError: string | null;
  createdAt: number;
  updatedAt: number;
  nextAttemptAt: number;
  /** Failures in a row that were not the job's fault (see {@link isTransientFailure}); reset by a refusal or a retry. */
  transientFailures: number;
};

/**
 * What a handler reports: done, or refused by the server with a message (`transient`: not the job's fault, retried with
 * back-off), or `waiting` (cannot run yet: stays pending without counting an attempt). Throwing a NetworkError means
 * "retry later"; throwing an HTTP 5xx error is a transient failure.
 */
export type HandlerResult = { ok: true; message?: string } | { ok: false; error: string; transient?: boolean; waiting?: boolean };

export type SyncHandler = (job: SyncJob) => Promise<HandlerResult>;

export type EnqueueInput = {
  kind: string;
  key: string;
  group: string;
  userId: string;
  label: string;
  payload?: Record<string, unknown>;
};

export type RunSummary = {
  sent: SyncJob[];
  failed: SyncJob[];
  /** Failed for a reason that was not the job's fault; tried again after a back-off. */
  retrying: SyncJob[];
  /** Stopped because the server could not be reached. */
  offline: boolean;
  /** Stopped because the server ended the sign-in (the jobs wait for the next one). */
  signedOut: boolean;
  skipped: number;
};

export type RunOptions = {
  userId?: string;
  force?: boolean;
  /** Only the jobs it accepts run (for example every case of the signed-in consultant). */
  filter?: (job: SyncJob) => boolean;
  /** The failed jobs (of `userId` / `filter`) are made pending again before the run: the user pressed Sync Now. */
  retryFailed?: boolean;
};

export const SYNC_TABLE = 'ZedSyncQueue';

const DDL = `CREATE TABLE IF NOT EXISTS ${SYNC_TABLE} (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  kind TEXT NOT NULL,
  dedupeKey TEXT NOT NULL UNIQUE,
  groupKey TEXT NOT NULL,
  userId TEXT NOT NULL,
  label TEXT NOT NULL,
  payload TEXT NOT NULL,
  status TEXT NOT NULL,
  attempts INTEGER NOT NULL DEFAULT 0,
  lastError TEXT,
  createdAt INTEGER NOT NULL,
  updatedAt INTEGER NOT NULL,
  nextAttemptAt INTEGER NOT NULL DEFAULT 0,
  transientFailures INTEGER NOT NULL DEFAULT 0
)`;

/** Transient failures in a row before a job is shown failed (it is still tried every {@link STALLED_RETRY_MS}). */
export const MAX_TRANSIENT_FAILURES = 5;

/** How often a job failed by transient failures alone is tried again on its own. */
export const STALLED_RETRY_MS = 60 * 60_000;

/** The servers' answer for an exception (status "0" with this text): not a refusal of the data. */
export const GENERIC_SERVER_ERRORS = ['An error has occurred, please try again later.'];

/**
 * 2026-12-04 (audit H2): a failure that is not the job's fault and may pass when tried again: an HTTP 5xx, 408 or 429
 * answer, an empty or unreadable answer (a proxy page), or a refusal without a message of its own.
 */
export function isTransientFailure(e: unknown): boolean {
  if (typeof e === 'string' || e == null) {
    const text = (e ?? '').trim();
    return text === '' || GENERIC_SERVER_ERRORS.some(g => g.toLowerCase() === text.toLowerCase());
  }
  if (e instanceof ApiError || (e instanceof Error && e.name === 'ApiError')) {
    const status = (e as ApiError).status;
    if (status != null && (status >= 500 || status === 408 || status === 429)) return true;
    return e.message === 'Empty response' || e.message === 'Invalid response from server';
  }
  return false;
}

/** Back-off after a network failure: 15 s, 30 s, 1 min, 2 min, ... capped at 15 minutes. */
export function backoffMs(attempts: number): number {
  return Math.min(15_000 * Math.pow(2, Math.max(0, attempts - 1)), 15 * 60_000);
}

function rowToJob(r: SqlRow): SyncJob {
  let payload: Record<string, unknown> = {};
  try {
    payload = JSON.parse(textOf(r.payload) ?? '{}');
  } catch {
    payload = {};
  }
  return {
    id: Number(r.id),
    kind: textOf(r.kind) ?? '',
    key: textOf(r.dedupeKey) ?? '',
    group: textOf(r.groupKey) ?? '',
    userId: textOf(r.userId) ?? '',
    label: textOf(r.label) ?? '',
    payload,
    status: (textOf(r.status) ?? 'pending') as SyncStatus,
    attempts: Number(r.attempts ?? 0),
    lastError: textOf(r.lastError),
    createdAt: Number(r.createdAt ?? 0),
    updatedAt: Number(r.updatedAt ?? 0),
    nextAttemptAt: Number(r.nextAttemptAt ?? 0),
    transientFailures: Number(r.transientFailures ?? 0),
  };
}

/** A failed job that failed by transient failures alone (it does not hold back its group). */
export const isStalled = (job: SyncJob) => job.status === 'failed' && job.transientFailures >= MAX_TRANSIENT_FAILURES;

export class SyncQueue {
  private readonly handlers = new Map<string, SyncHandler>();
  private readonly listeners = new Set<() => void>();
  private running: Promise<RunSummary> | null = null;

  constructor(private readonly db: SqlDb, private readonly now: () => number = Date.now) {}

  async ensureSchema(): Promise<void> {
    await this.db.execute(DDL);
    // 2026-12-04: the column added to queues created by earlier versions.
    const columns = await this.db.execute(`PRAGMA table_info(${SYNC_TABLE})`).catch(() => null);
    if (columns && !columns.rows.some(c => textOf(c.name) === 'transientFailures')) {
      await this.db.execute(`ALTER TABLE ${SYNC_TABLE} ADD COLUMN transientFailures INTEGER NOT NULL DEFAULT 0`).catch(() => undefined);
    }
    // A job left "running" by a crash or a killed app is pending again.
    await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'pending' WHERE status = 'running'`);
  }

  register(kind: string, handler: SyncHandler): void {
    this.handlers.set(kind, handler);
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  private notify(): void {
    for (const l of this.listeners) l();
  }

  /**
   * Adds a job, or, when a job with the same key exists and is not done, keeps its place in the queue and refreshes
   * its label/group/payload and makes it pending again (a failed job is retried with the new data).
   */
  async enqueue(input: EnqueueInput): Promise<SyncJob> {
    const t = this.now();
    const payload = JSON.stringify(input.payload ?? {});
    const existing = await this.db.execute(`SELECT * FROM ${SYNC_TABLE} WHERE dedupeKey = ?`, [input.key]);
    const row = existing.rows[0];
    if (row && textOf(row.status) !== 'done') {
      await this.db.execute(
        `UPDATE ${SYNC_TABLE} SET label = ?, groupKey = ?, payload = ?, status = 'pending', nextAttemptAt = 0, transientFailures = 0, updatedAt = ? WHERE id = ?`,
        [input.label, input.group, payload, t, Number(row.id)],
      );
    } else {
      if (row) await this.db.execute(`DELETE FROM ${SYNC_TABLE} WHERE id = ?`, [Number(row.id)]);
      await this.db.execute(
        `INSERT INTO ${SYNC_TABLE} (kind, dedupeKey, groupKey, userId, label, payload, status, attempts, lastError, createdAt, updatedAt, nextAttemptAt)
         VALUES (?, ?, ?, ?, ?, ?, 'pending', 0, NULL, ?, ?, 0)`,
        [input.kind, input.key, input.group, input.userId, input.label, payload, t, t],
      );
    }
    this.notify();
    return (await this.get(input.key))!;
  }

  async get(key: string): Promise<SyncJob | null> {
    const res = await this.db.execute(`SELECT * FROM ${SYNC_TABLE} WHERE dedupeKey = ?`, [key]);
    return res.rows[0] ? rowToJob(res.rows[0]) : null;
  }

  /** Pending and failed jobs (not done), in queue order; optionally for one user. */
  async list(userId?: string): Promise<SyncJob[]> {
    const res = userId
      ? await this.db.execute(`SELECT * FROM ${SYNC_TABLE} WHERE status != 'done' AND userId = ? ORDER BY id`, [userId])
      : await this.db.execute(`SELECT * FROM ${SYNC_TABLE} WHERE status != 'done' ORDER BY id`);
    return res.rows.map(rowToJob);
  }

  async pendingCount(userId?: string): Promise<number> {
    return (await this.list(userId)).length;
  }

  /** Removes a job without sending it (the local data itself is kept; it can be queued again from its screen). */
  async remove(key: string): Promise<void> {
    await this.db.execute(`DELETE FROM ${SYNC_TABLE} WHERE dedupeKey = ?`, [key]);
    this.notify();
  }

  /** Makes a failed job pending again. */
  async retry(key: string): Promise<void> {
    await this.db.execute(
      `UPDATE ${SYNC_TABLE} SET status = 'pending', nextAttemptAt = 0, transientFailures = 0, updatedAt = ? WHERE dedupeKey = ? AND status = 'failed'`,
      [this.now(), key],
    );
    this.notify();
  }

  async retryAllFailed(userId?: string): Promise<void> {
    if (userId) {
      await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'pending', nextAttemptAt = 0, transientFailures = 0 WHERE status = 'failed' AND userId = ?`, [userId]);
    } else {
      await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'pending', nextAttemptAt = 0, transientFailures = 0 WHERE status = 'failed'`);
    }
    this.notify();
  }

  /** Drops finished jobs (kept only for the run that sent them). */
  async purgeDone(): Promise<void> {
    await this.db.execute(`DELETE FROM ${SYNC_TABLE} WHERE status = 'done'`);
  }

  /**
   * Sends what is due. Concurrent calls share one run. `force` ignores back-off times (the user pressed Sync).
   * Only jobs of `userId` run when given (the signed-in user; other users' jobs wait for their next sign-in), and only
   * those `filter` accepts when given. `retryFailed` makes those jobs' failed ones pending again first (Sync Now).
   */
  run(options: RunOptions = {}): Promise<RunSummary> {
    if (!this.running) {
      this.running = this.runOnce(options).finally(() => {
        this.running = null;
      });
    }
    return this.running;
  }

  get isRunning(): boolean {
    return this.running != null;
  }

  private async runOnce({ userId, force = false, filter, retryFailed = false }: RunOptions): Promise<RunSummary> {
    const summary: RunSummary = { sent: [], failed: [], retrying: [], offline: false, signedOut: false, skipped: 0 };
    const blockedGroups = new Set<string>();
    let jobs = (await this.list(userId)).filter(j => !filter || filter(j));
    if (retryFailed && jobs.some(j => j.status === 'failed')) {
      for (const j of jobs.filter(x => x.status === 'failed')) {
        await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'pending', nextAttemptAt = 0, transientFailures = 0, updatedAt = ? WHERE id = ?`, [this.now(), j.id]);
      }
      jobs = (await this.list(userId)).filter(j => !filter || filter(j));
    }
    for (const job of jobs) {
      if (job.status === 'failed') {
        // A refusal holds back its group; a job failed by transient failures alone does not, and is tried again on its own
        // once its wait is over.
        if (!isStalled(job)) {
          blockedGroups.add(job.group);
          continue;
        }
        if (blockedGroups.has(job.group) || job.nextAttemptAt > this.now()) continue;
      }
      if (blockedGroups.has(job.group)) {
        summary.skipped++;
        continue;
      }
      if (!force && job.nextAttemptAt > this.now()) {
        blockedGroups.add(job.group);
        summary.skipped++;
        continue;
      }
      const handler = this.handlers.get(job.kind);
      if (!handler) {
        blockedGroups.add(job.group);
        summary.skipped++;
        continue;
      }
      await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'running', attempts = attempts + 1, updatedAt = ? WHERE id = ?`, [this.now(), job.id]);
      this.notify();
      let result: HandlerResult;
      try {
        result = await handler({ ...job, attempts: job.attempts + 1 });
      } catch (e) {
        if (isSessionExpired(e)) {
          // Not the job's fault: no attempt is counted and no back-off waits after the next sign-in.
          await this.db.execute(
            `UPDATE ${SYNC_TABLE} SET status = 'pending', attempts = ?, lastError = ?, nextAttemptAt = 0, updatedAt = ? WHERE id = ?`,
            [job.attempts, e.message, this.now(), job.id],
          );
          summary.signedOut = true;
          this.notify();
          break;
        }
        if (isNetworkError(e)) {
          const attempts = job.attempts + 1;
          await this.db.execute(
            `UPDATE ${SYNC_TABLE} SET status = 'pending', lastError = ?, nextAttemptAt = ?, updatedAt = ? WHERE id = ?`,
            [e instanceof Error ? e.message : String(e), this.now() + backoffMs(attempts), this.now(), job.id],
          );
          summary.offline = true;
          this.notify();
          break;
        }
        const message = e instanceof Error ? e.message : String(e);
        result = { ok: false, error: message, transient: isTransientFailure(e) };
      }
      if (result.ok) {
        await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'done', lastError = NULL, transientFailures = 0, updatedAt = ? WHERE id = ?`, [this.now(), job.id]);
        summary.sent.push({ ...job, status: 'done' });
      } else if (result.waiting) {
        // Not tried: no attempt counted; the group waits for the next run.
        await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = ?, attempts = ?, updatedAt = ? WHERE id = ?`, [job.status === 'failed' ? 'failed' : 'pending', job.attempts, this.now(), job.id]);
        blockedGroups.add(job.group);
        summary.skipped++;
      } else if (result.transient || isTransientFailure(result.error)) {
        const failures = job.transientFailures + 1;
        const error = result.error?.trim() ? result.error : GENERIC_SERVER_ERRORS[0]!;
        if (failures >= MAX_TRANSIENT_FAILURES) {
          // Shown failed; tried again on its own later, without holding back its group.
          await this.db.execute(
            `UPDATE ${SYNC_TABLE} SET status = 'failed', lastError = ?, transientFailures = ?, nextAttemptAt = ?, updatedAt = ? WHERE id = ?`,
            [error, failures, this.now() + STALLED_RETRY_MS, this.now(), job.id],
          );
          summary.failed.push({ ...job, status: 'failed', lastError: error, transientFailures: failures });
        } else {
          await this.db.execute(
            `UPDATE ${SYNC_TABLE} SET status = 'pending', lastError = ?, transientFailures = ?, nextAttemptAt = ?, updatedAt = ? WHERE id = ?`,
            [error, failures, this.now() + backoffMs(failures), this.now(), job.id],
          );
          summary.retrying.push({ ...job, status: 'pending', lastError: error, transientFailures: failures });
          blockedGroups.add(job.group);
        }
      } else {
        await this.db.execute(`UPDATE ${SYNC_TABLE} SET status = 'failed', lastError = ?, transientFailures = 0, nextAttemptAt = 0, updatedAt = ? WHERE id = ?`, [result.error, this.now(), job.id]);
        summary.failed.push({ ...job, status: 'failed', lastError: result.error, transientFailures: 0 });
        blockedGroups.add(job.group);
      }
      this.notify();
    }
    await this.purgeDone();
    this.notify();
    return summary;
  }
}
