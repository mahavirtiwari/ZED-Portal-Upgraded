import { HttpClient, HttpErrorResponse, HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, Injectable, computed, inject, input, signal } from '@angular/core';
import { firstValueFrom, tap } from 'rxjs';
import { TextPipe } from '../content/page-text';
import { withApiBase } from '../api-base';

/**
 * 2026-12-04 (multi-window protection: a case open in two windows, a stale save from the second turned an NC case into QC).
 * One editing window per case: the page takes the case's edit lease (POST {case}/lease) when it opens, renews it about every
 * minute and gives it back when it closes; every call of the case carries the window's token (X-Edit-Lease), so the server
 * refuses a save or a submit from a window without the lease (409 "lease"). A second window is read-only with the banner
 * "Edit here instead" (takeover). The saves carry the version of the answer the page shows (from the case's `versions`,
 * kept up to date from each save's answer), so a save over an answer changed since is refused (409 "stale") and the page
 * reloads; the final submit carries the digest of the summary its confirm step showed (409 "digest" with the new summary).
 * The versions and the digest are added here, for every page of the desktop, remote / onsite and handholding cases alike.
 */

export const EDIT_LEASE_HEADER = 'X-Edit-Lease';

/** What a final submit sends (Zed.Core SubmitSummary): the confirm step shows it, the submit sends its digest back. */
export interface SubmitSummary {
  requirements: number;
  conforming: number;
  notConforming: number;
  pending: number;
  checkpointsYes: number;
  checkpointsPartial: number;
  checkpointsNo: number;
  checkpointsOpen: number;
  productsNotVerified: number;
  evidencesNotVerified: number;
  nonConformities: number;
  /** NC, QC, CO (to the CO's review), Lead (a co-consultant's sections to the lead), Approved (the CO's final submit). */
  outcome: string;
  round: number;
  digest: string;
}

interface LeaseResponse { editing: boolean; token: string; heartbeatSeconds: number }

type Body = Record<string, unknown>;

const isObject = (v: unknown): v is Body => v !== null && typeof v === 'object' && !Array.isArray(v) && !(v instanceof FormData);

/** The error code of a 409 of the guards ("stale", "lease", "digest"), else null. */
export function conflictCode(err: unknown): string | null {
  if (!(err instanceof HttpErrorResponse) || err.status !== 409) return null;
  const code = (err.error as { code?: unknown } | null)?.code;
  return typeof code === 'string' ? code : null;
}

function newToken(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  const b = new Uint8Array(16);
  crypto.getRandomValues(b);
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = [...b].map((x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

function xsrfToken(): string | null {
  const m = /(?:^|;\s*)XSRF-TOKEN=([^;]*)/.exec(typeof document === 'undefined' ? '' : document.cookie);
  return m ? decodeURIComponent(m[1]) : null;
}

/** The edit guard of one case in this window. */
export class CaseGuard {
  /** False while another window edits the case (this one read-only); true until the lease's answer says otherwise. */
  readonly editing = signal(true);
  /** The page asked for the lease (the user may edit the case now). */
  readonly claimed = signal(false);
  /** The summary the confirm step shows (its digest goes with the submit). */
  readonly summary = signal<SubmitSummary | null>(null);
  readonly token: string;
  private versions = new Map<string, string>();
  private timer: ReturnType<typeof setInterval> | null = null;
  /** Set by close(): a claim still on its way then starts no heartbeat. */
  private closed = false;
  private readonly storageKey: string;
  private readonly onPageHide = () => this.hide();

  constructor(readonly base: string, private readonly http: HttpClient, private readonly changed: () => void) {
    // A reload of this window keeps its token; a duplicated tab (which copies the session storage) gets a new one.
    this.storageKey = 'zed-edit-lease:' + base;
    let kept: string | null = null;
    try {
      kept = sessionStorage.getItem(this.storageKey);
      sessionStorage.removeItem(this.storageKey);
    } catch { /* storage off */ }
    this.token = kept && /^[0-9a-f-]{36}$/i.test(kept) ? kept : newToken();
    if (typeof window !== 'undefined') window.addEventListener('pagehide', this.onPageHide);
  }

  /** After each load: takes the lease (and renews it every minute) while the user may edit, else gives it back. */
  start(canEdit: boolean): void {
    if (!canEdit) {
      if (this.claimed()) this.release();
      this.claimed.set(false);
      this.editing.set(true);
      this.stopTimer();
      return;
    }
    if (this.claimed()) return;
    this.claimed.set(true);
    void this.claim(false);
  }

  /** "Edit here instead": this window takes the case over; the other turns read-only on its next save or heartbeat. */
  async takeOver(): Promise<void> {
    await this.claim(true);
  }

  private async claim(takeover: boolean): Promise<void> {
    if (this.closed) return;
    const before = this.editing();
    try {
      const res = await firstValueFrom(this.http.post<LeaseResponse>(`${this.base}/lease`, { token: this.token, takeover }));
      // Closed while the claim was on its way (the page was left at once): no heartbeat, and the lease it got goes back.
      if (this.closed) {
        if (res.editing) this.release();
        return;
      }
      this.editing.set(res.editing);
      if (!this.timer) this.timer = setInterval(() => void this.claim(false), Math.max(15, res.heartbeatSeconds || 60) * 1000);
      // Editing again (taken over, or the other window closed): the page reloads what the other window may have changed.
      if (res.editing && (!before || takeover)) this.changed();
    } catch {
      // Not editable any more (submitted, re-allotted) or unreachable: the next load decides.
    }
  }

  private stopTimer(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
  }

  private release(): void {
    try {
      const xsrf = xsrfToken();
      void fetch(withApiBase(`${this.base}/lease/release`), {
        method: 'POST', keepalive: true, credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json', ...(xsrf ? { 'X-XSRF-TOKEN': xsrf } : {}) },
        body: JSON.stringify({ token: this.token }),
      }).catch(() => undefined);
    } catch { /* closing */ }
  }

  private hide(): void {
    try { sessionStorage.setItem(this.storageKey, this.token); } catch { /* storage off */ }
    if (this.claimed()) this.release();
  }

  /** The page closes (another route): the lease ends now. */
  close(): void {
    this.closed = true;
    this.stopTimer();
    if (typeof window !== 'undefined') window.removeEventListener('pagehide', this.onPageHide);
    if (this.claimed()) this.release();
    this.claimed.set(false);
  }

  version(key: string): string | undefined {
    return this.versions.get(key);
  }

  /** The request's body with the versions the page shows (and the submit's digest); fields the page set are kept. */
  withVersions(rest: string, body: unknown): unknown {
    const v = (key: string) => this.versions.get(key);
    const add = (extra: Body): unknown => {
      if (!isObject(body)) return body;
      const out: Body = { ...body };
      for (const [k, value] of Object.entries(extra)) if (value !== undefined && (out[k] === undefined || out[k] === null || out[k] === '')) out[k] = value;
      return out;
    };
    let m: RegExpExecArray | null;
    if ((m = /^\/requirements\/(\d+)\/checkpoints\/(\d+)$/.exec(rest))) return add({ version: v('C' + m[2]), requirementVersion: v('R' + m[1]) });
    if ((m = /^\/requirements\/(\d+)\/checkpoints$/.exec(rest))) {
      if (!isObject(body)) return body;
      const answers = Array.isArray(body['answers'])
        ? (body['answers'] as unknown[]).map((a) => (isObject(a) && !a['version'] && v('C' + String(a['id'])) ? { ...a, version: v('C' + String(a['id'])) } : a))
        : body['answers'];
      return { ...(add({ version: v('R' + m[1]) }) as Body), answers };
    }
    if ((m = /^\/requirements\/(\d+)(?:\/conformance|\/assessor-remarks)?$/.exec(rest))) return add({ version: v('R' + m[1]) });
    if ((m = /^\/products\/(\d+)\/validate$/.exec(rest))) return add({ version: v('P' + m[1]) });
    if ((m = /^\/evidences\/(\d+)\/validate$/.exec(rest))) {
      const version = v('E' + m[1]);
      if (!(body instanceof FormData) || !version || body.has('Version')) return body;
      const out = new FormData();
      body.forEach((value, key) => out.append(key, value));
      out.append('Version', version);
      return out;
    }
    if (/^(?:\/consultant)?\/final-submit$/.test(rest)) return add({ digest: this.summary()?.digest });
    return body;
  }

  /** A response of the case: the versions (the page's load, a save's answer) and a summary. */
  seen(method: string, rest: string, body: unknown): void {
    if (!isObject(body)) return;
    const versions = body['versions'];
    if (isObject(versions)) {
      if (method === 'GET' && rest === '') this.versions = new Map();
      for (const [k, value] of Object.entries(versions)) if (typeof value === 'string') this.versions.set(k, value);
    }
    if (isObject(body['summary']) && typeof body['summary']['digest'] === 'string') this.summary.set(body['summary'] as unknown as SubmitSummary);
    if (rest === '/final-submit/summary' && typeof body['digest'] === 'string') this.summary.set(body as unknown as SubmitSummary);
  }

  /** A refused call: another window holds the lease (read-only), an answer changed (reload), the answers changed since the summary. */
  failed(rest: string, err: unknown): void {
    if (rest === '/lease' || rest === '/lease/release') return;
    const code = conflictCode(err);
    if (code === 'lease') this.editing.set(false);
    else if (code === 'stale') this.changed();
    else if (code === 'digest') {
      const summary = ((err as HttpErrorResponse).error as { summary?: unknown } | null)?.summary;
      if (isObject(summary)) this.summary.set(summary as unknown as SubmitSummary);
    }
  }
}

/** The case guards open in this window, found by the address of a call. */
@Injectable({ providedIn: 'root' })
export class EditGuards {
  private readonly http = inject(HttpClient);
  private readonly open = new Map<string, CaseGuard>();

  attach(base: string, changed: () => void): CaseGuard {
    const key = withApiBase(base);
    this.open.get(key)?.close();
    const guard = new CaseGuard(key, this.http, changed);
    this.open.set(key, guard);
    return guard;
  }

  detach(guard: CaseGuard): void {
    guard.close();
    if (this.open.get(guard.base) === guard) this.open.delete(guard.base);
  }

  find(url: string): CaseGuard | null {
    const u = withApiBase(url);
    for (const [base, guard] of this.open) if (u === base || u.startsWith(base + '/') || u.startsWith(base + '?')) return guard;
    return null;
  }
}

/** Adds the window's lease token, the versions and the digest to a case's calls; reads its versions, summary and conflicts. */
export const editGuardInterceptor: HttpInterceptorFn = (req, next) => {
  const guard = inject(EditGuards).find(req.url);
  if (!guard) return next(req);
  const url = withApiBase(req.url.split('?')[0]);
  const rest = url.slice(guard.base.length);
  const body = req.method === 'POST' ? guard.withVersions(rest, req.body) : req.body;
  return next(req.clone({ setHeaders: { [EDIT_LEASE_HEADER]: guard.token }, body })).pipe(
    tap({
      next: (e) => { if (e instanceof HttpResponse) guard.seen(req.method, rest, e.body); },
      error: (err: unknown) => guard.failed(rest, err),
    }),
  );
};

/**
 * A page's edit guard: <c>attach</c> when the case is known, <c>start(canEdit)</c> after each load; closed with the page.
 * Call in an injection context (a field initialiser).
 */
export function pageEditGuard(changed: () => void) {
  const guards = inject(EditGuards);
  const current = signal<CaseGuard | null>(null);
  inject(DestroyRef).onDestroy(() => { const g = current(); if (g) guards.detach(g); });
  return {
    guard: current.asReadonly(),
    /** False while another window edits the case. */
    editing: computed(() => current()?.editing() ?? true),
    summary: computed(() => current()?.summary() ?? null),
    attach(base: string): void {
      if (current()?.base === withApiBase(base)) return;
      const old = current();
      if (old) guards.detach(old);
      current.set(guards.attach(base, changed));
    },
    start(canEdit: boolean): void {
      current()?.start(canEdit);
    },
  };
}

/** The banner of a read-only window: "This case is open for editing in another window" with "Edit here instead". */
@Component({
  selector: 'zed-edit-lease-banner',
  imports: [TextPipe],
  template: `
    @if (guard(); as g) {
      @if (g.claimed() && !g.editing()) {
        <div class="lease-banner" role="status">
          <span class="lease-text">{{ 'This case is open for editing in another window. This window is read-only.' | t: 'staff.editGuard.banner.text' }}</span>
          <button type="button" class="btn btn-primary lease-button" [disabled]="busy()" (click)="takeOver(g)">
            {{ 'Edit here instead' | t: 'staff.editGuard.banner.takeOverButton' }}
          </button>
        </div>
      }
    }
  `,
  styles: `
    .lease-banner { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; padding: .75rem 1rem; margin: 0 0 1rem;
      border: 1px solid #f0c36d; border-radius: 6px; background: #fff8e1; color: #5d4300; font-size: 14px; }
    .lease-text { flex: 1 1 18rem; overflow-wrap: anywhere; }
    .lease-button { white-space: normal; }
  `,
})
export class EditLeaseBanner {
  readonly guard = input<CaseGuard | null>(null);
  protected readonly busy = signal(false);

  protected async takeOver(g: CaseGuard): Promise<void> {
    this.busy.set(true);
    try { await g.takeOver(); } finally { this.busy.set(false); }
  }
}

/** The confirm step's summary: Yes / Partial / No, the requirements, the NC count and what the submit does. */
@Component({
  selector: 'zed-submit-summary',
  imports: [TextPipe],
  template: `
    @if (summary(); as s) {
      <div class="submit-summary" [class.nc]="s.outcome === 'NC'">
        <div class="summary-title">{{ 'Summary of what you submit' | t: 'staff.editGuard.summary.title' }}</div>
        <dl>
          <dt>{{ 'Requirements' | t: 'staff.editGuard.summary.requirementsLabel' }}</dt>
          <dd>{{ s.requirements }} ({{ 'conforming' | t: 'staff.editGuard.summary.conformingText' }} {{ s.conforming }}, {{ 'not conforming' | t: 'staff.editGuard.summary.notConformingText' }} {{ s.notConforming }}, {{ 'pending' | t: 'staff.editGuard.summary.pendingText' }} {{ s.pending }})</dd>
          <dt>{{ 'Checkpoints' | t: 'staff.editGuard.summary.checkpointsLabel' }}</dt>
          <dd>{{ 'Yes' | t: 'staff.editGuard.summary.yesText' }} {{ s.checkpointsYes }}, {{ 'Partial' | t: 'staff.editGuard.summary.partialText' }} {{ s.checkpointsPartial }}, {{ 'No' | t: 'staff.editGuard.summary.noText' }} {{ s.checkpointsNo }}, {{ 'not answered' | t: 'staff.editGuard.summary.openText' }} {{ s.checkpointsOpen }}</dd>
          @if (s.productsNotVerified > 0 || s.evidencesNotVerified > 0) {
            <dt>{{ 'Not verified' | t: 'staff.editGuard.summary.notVerifiedLabel' }}</dt>
            <dd>{{ 'products' | t: 'staff.editGuard.summary.productsText' }} {{ s.productsNotVerified }}, {{ 'evidences' | t: 'staff.editGuard.summary.evidencesText' }} {{ s.evidencesNotVerified }}</dd>
          }
          <dt>{{ 'Non-conformities' | t: 'staff.editGuard.summary.ncLabel' }}</dt>
          <dd>{{ s.nonConformities }}</dd>
        </dl>
        <div class="summary-outcome">
          @switch (s.outcome) {
            @case ('NC') { {{ 'Result: non-conformities will be raised to the MSME.' | t: 'staff.editGuard.summary.outcomeNc' }} }
            @case ('QC') { {{ 'Result: no non-conformity; the case goes to the quality check.' | t: 'staff.editGuard.summary.outcomeQc' }} }
            @case ('CO') { {{ 'Result: the milestone goes to the CO for review.' | t: 'staff.editGuard.summary.outcomeCo' }} }
            @case ('Lead') { {{ 'Result: your sections go to the lead consultant.' | t: 'staff.editGuard.summary.outcomeLead' }} }
            @case ('Approved') { {{ 'Result: the milestone is approved.' | t: 'staff.editGuard.summary.outcomeApproved' }} }
          }
        </div>
        <div class="summary-note">{{ 'If an answer changes before you submit, the submit is stopped and the new summary is shown.' | t: 'staff.editGuard.summary.note' }}</div>
      </div>
    }
  `,
  styles: `
    .submit-summary { border: 1px solid #b7d7d4; border-radius: 6px; padding: .75rem 1rem; margin: 0 0 1rem; font-size: 14px; background: #f4fbfa; }
    .submit-summary.nc { border-color: #e7a6a6; background: #fdf3f3; }
    .summary-title { font-weight: 600; margin-bottom: .5rem; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: .25rem 1rem; margin: 0 0 .5rem; }
    dt { font-weight: 600; }
    dd { margin: 0; overflow-wrap: anywhere; }
    .summary-outcome { font-weight: 600; }
    .summary-note { font-size: 12px; color: #555; margin-top: .25rem; }
  `,
})
export class SubmitSummaryPanel {
  readonly summary = input<SubmitSummary | null>(null);
}
